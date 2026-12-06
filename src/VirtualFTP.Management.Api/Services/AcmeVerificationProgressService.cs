// ============================================================================
// ファイル名 : AcmeVerificationProgressService.cs
// 機能概要   : ACME 検証バックグラウンドジョブの実行制御・リアルタイム進捗および診断ログ状態管理サービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using VirtualFTP.Application.Telemetry;
using VirtualFTP.Core;
using VirtualFTP.Management.Api.Models;

namespace VirtualFTP.Management.Api.Services;

/// <summary>
/// [AcmeBackgroundJobResult] バックグラウンド ACME 検証・発行ジョブの完了結果を表します。
/// </summary>
/// <param name="IsSuccess">検証・発行に成功した場合は <see langword="true"/>。</param>
/// <param name="SummaryMessage">日本語の完了サマリーメッセージ。</param>
/// <param name="ErrorDetails">失敗時の構造化エラー詳細（存在する場合）。</param>
public sealed record AcmeBackgroundJobResult(
    bool IsSuccess,
    string? SummaryMessage,
    AcmeOperationErrorResponse? ErrorDetails = null);

/// <summary>
/// [AcmeVerificationProgressService] 実行中および直近完了した ACME 検証ジョブの進捗状態（最大 180 秒ポーリング・ログ・重複防止・キャンセル）を管理するシングルトンサービスです。
/// </summary>
public sealed class AcmeVerificationProgressService
{
    private readonly Lock _sync = new();
    private readonly TimeProvider _timeProvider;
    private readonly IDashboardTelemetryService? _telemetry;
    private JobState? _currentJob;

    /// <summary>
    /// [AcmeVerificationProgressService] 時刻プロバイダおよびテレメトリサービスを受け取って初期化します。
    /// </summary>
    /// <param name="timeProvider">UTC 現在時刻プロバイダ。</param>
    /// <param name="telemetry">ダッシュボードテレメトリサービス（任意）。</param>
    public AcmeVerificationProgressService(
        TimeProvider? timeProvider = null,
        IDashboardTelemetryService? telemetry = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _telemetry = telemetry;
    }

    /// <summary>
    /// [GetProgress] 現在の進捗スナップショット（未存在時は <c>HasProgress = false</c>）を返却します。
    /// </summary>
    /// <returns>進捗応答 DTO。</returns>
    public AcmeVerificationProgressResponse GetProgress()
    {
        lock (_sync)
        {
            return _currentJob is null
                ? new AcmeVerificationProgressResponse(HasProgress: false)
                : BuildSnapshotLocked(_currentJob, alreadyRunning: false);
        }
    }

    /// <summary>
    /// [StartOrAttachJob] バックグラウンドで ACME 検証ジョブを開始します。既に <c>Running</c> 中のジョブがある場合は二重実行せず既存ジョブへアタッチします。
    /// </summary>
    /// <param name="operationType">操作種別（<c>Dns01Complete</c> / <c>AcmeOrder</c> / <c>AcmeReissue</c>）。</param>
    /// <param name="certificateId">対象証明書 ID（任意）。</param>
    /// <param name="targetDomain">対象ドメイン名（任意）。</param>
    /// <param name="expectedTxtRecordName">期待 TXT レコード名（任意）。</param>
    /// <param name="expectedTxtValue">期待 TXT レコード値（任意）。</param>
    /// <param name="timeoutSeconds">タイムアウト上限秒数（規定 180 秒）。</param>
    /// <param name="work">非同期ジョブ本体。</param>
    /// <returns>新規開始可否と現在進捗スナップショットのタプル。</returns>
    public (bool Started, AcmeVerificationProgressResponse Progress) StartOrAttachJob(
        string operationType,
        Guid? certificateId,
        string? targetDomain,
        string? expectedTxtRecordName,
        string? expectedTxtValue,
        int timeoutSeconds,
        Func<AcmeProgressReporter, CancellationToken, Task<AcmeBackgroundJobResult>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        JobState job;
        AcmeVerificationProgressResponse snapshot;
        lock (_sync)
        {
            if (_currentJob is { Status: "Running" } existing)
            {
                return (false, BuildSnapshotLocked(existing, alreadyRunning: true));
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            int resolvedTimeout = timeoutSeconds > 0
                ? timeoutSeconds
                : AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds;

            job = new JobState(
                JobId: Guid.CreateVersion7().ToString("N"),
                OperationType: operationType,
                CertificateId: certificateId,
                StartedAtUtc: now,
                TimeoutSeconds: resolvedTimeout,
                Cts: new CancellationTokenSource())
            {
                UpdatedAtUtc = now,
                TargetDomain = targetDomain,
                ExpectedTxtRecordName = expectedTxtRecordName,
                ExpectedTxtValue = expectedTxtValue,
                SummaryMessage = "バックグラウンドで ACME 検証を実行中です...",
            };
            job.Logs.Add($"[{now:HH:mm:ss}Z] バックグラウンド検証ジョブを開始しました (op={operationType}, timeout={resolvedTimeout}s)");
            _currentJob = job;
            snapshot = BuildSnapshotLocked(job, alreadyRunning: false);
        }

        var reporter = new AcmeProgressReporter(this, job.JobId);
        _ = Task.Run(() => ExecuteJobAsync(job, reporter, work));
        return (true, snapshot);
    }

    /// <summary>
    /// [ClearAndCancelIfRunning] 保持している進捗状態をクリアし、実行中のジョブがあれば安全にキャンセルします。
    /// </summary>
    /// <returns>クリア対象の進捗状態が存在した場合は <see langword="true"/>。</returns>
    public bool ClearAndCancelIfRunning()
    {
        CancellationTokenSource? ctsToCancel = null;
        bool hadProgress;
        lock (_sync)
        {
            hadProgress = _currentJob is not null;
            if (_currentJob is { Status: "Running" } running)
            {
                running.Status = "Cancelled";
                running.UpdatedAtUtc = _timeProvider.GetUtcNow();
                ctsToCancel = running.Cts;
            }

            _currentJob = null;
        }

        if (ctsToCancel is not null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions
            }
        }

        return hadProgress;
    }

    /// <summary>
    /// [AppendLog] 指定ジョブが現在もアクティブな場合に時系列ログ 1 行を追記します。
    /// </summary>
    internal void AppendLog(string jobId, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        lock (_sync)
        {
            if (_currentJob is null || _currentJob.JobId != jobId) return;
            _currentJob.UpdatedAtUtc = _timeProvider.GetUtcNow();
            AddLogUniqueLocked(_currentJob, message);
        }
    }

    /// <summary>
    /// [ReportAttempt] ポーリング試行回数・対象ドメイン・最新 ACME ステータスを更新します。
    /// </summary>
    internal void ReportAttempt(string jobId, int attempt, string? domain, string? acmeStatus)
    {
        lock (_sync)
        {
            if (_currentJob is null || _currentJob.JobId != jobId) return;
            _currentJob.UpdatedAtUtc = _timeProvider.GetUtcNow();
            if (attempt > _currentJob.CurrentAttempt)
            {
                _currentJob.CurrentAttempt = attempt;
            }
            if (!string.IsNullOrWhiteSpace(domain))
            {
                _currentJob.TargetDomain = domain;
            }
            if (!string.IsNullOrWhiteSpace(acmeStatus))
            {
                _currentJob.LastAcmeStatus = acmeStatus;
            }
        }
    }

    /// <summary>
    /// [SetTargetInfo] 対象ドメインおよび期待 TXT レコード情報を更新します。
    /// </summary>
    internal void SetTargetInfo(string jobId, string? domain, string? txtRecordName, string? txtValue)
    {
        lock (_sync)
        {
            if (_currentJob is null || _currentJob.JobId != jobId) return;
            _currentJob.UpdatedAtUtc = _timeProvider.GetUtcNow();
            if (!string.IsNullOrWhiteSpace(domain)) _currentJob.TargetDomain = domain;
            if (!string.IsNullOrWhiteSpace(txtRecordName)) _currentJob.ExpectedTxtRecordName = txtRecordName;
            if (!string.IsNullOrWhiteSpace(txtValue)) _currentJob.ExpectedTxtValue = txtValue;
        }
    }

    /// <summary>
    /// [ExecuteJobAsync] バックグラウンドスレッドで ACME ジョブを実行し、完了／失敗／キャンセル結果を安全に反映します。
    /// </summary>
    private async Task ExecuteJobAsync(
        JobState job,
        AcmeProgressReporter reporter,
        Func<AcmeProgressReporter, CancellationToken, Task<AcmeBackgroundJobResult>> work)
    {
        try
        {
            AcmeBackgroundJobResult result = await work(reporter, job.Cts.Token);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            lock (_sync)
            {
                if (_currentJob is null || _currentJob.JobId != job.JobId || job.Cts.IsCancellationRequested)
                {
                    return;
                }

                job.UpdatedAtUtc = now;
                job.CompletedAtUtc = now;
                if (result.IsSuccess)
                {
                    job.Status = "Succeeded";
                    job.LastAcmeStatus = "valid";
                    job.SummaryMessage = result.SummaryMessage ?? "ACME 検証および証明書発行が完了しました。";
                    AddLogUniqueLocked(job, $"[{now:HH:mm:ss}Z] {job.SummaryMessage}");
                }
                else
                {
                    AcmeOperationErrorResponse? err = result.ErrorDetails;
                    job.Status = "Failed";
                    job.ErrorSummary = err?.Message ?? result.SummaryMessage ?? "ACME 検証に失敗しました。";
                    job.SummaryMessage = job.ErrorSummary;
                    job.AcmeErrorType = err?.AcmeErrorType;
                    job.AcmeErrorDetail = err?.AcmeErrorDetail;
                    if (!string.IsNullOrWhiteSpace(err?.AcmeStatus)) job.LastAcmeStatus = err.AcmeStatus;
                    if (!string.IsNullOrWhiteSpace(err?.TargetDomain)) job.TargetDomain = err.TargetDomain;
                    if (!string.IsNullOrWhiteSpace(err?.ExpectedTxtRecordName)) job.ExpectedTxtRecordName = err.ExpectedTxtRecordName;
                    if (!string.IsNullOrWhiteSpace(err?.ExpectedTxtValue)) job.ExpectedTxtValue = err.ExpectedTxtValue;
                    if (err?.DiagnosticLogs is { Count: > 0 })
                    {
                        foreach (string line in err.DiagnosticLogs)
                        {
                            AddLogUniqueLocked(job, line);
                        }
                    }
                    AddLogUniqueLocked(job, $"[{now:HH:mm:ss}Z] 検証ジョブが失敗しました: {job.ErrorSummary}");
                }
            }
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            lock (_sync)
            {
                if (_currentJob is null || _currentJob.JobId != job.JobId) return;
                job.Status = "Cancelled";
                job.UpdatedAtUtc = now;
                job.CompletedAtUtc = now;
                job.SummaryMessage = "検証ジョブが中止されました。";
                AddLogUniqueLocked(job, $"[{now:HH:mm:ss}Z] {job.SummaryMessage}");
            }
        }
        catch (Exception ex)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            _telemetry?.AppendLog(VirtualFtpLogLevel.Error, "TLS", $"バックグラウンド ACME 検証ジョブで例外発生: {ex.Message}");
            lock (_sync)
            {
                if (_currentJob is null || _currentJob.JobId != job.JobId) return;
                job.Status = "Failed";
                job.UpdatedAtUtc = now;
                job.CompletedAtUtc = now;
                job.ErrorSummary = $"ACME 検証ジョブ実行中にエラーが発生しました: {ex.Message}";
                job.SummaryMessage = job.ErrorSummary;
                job.AcmeErrorType = $"local:{ex.GetType().Name}";
                job.AcmeErrorDetail = ex.Message;
                AddLogUniqueLocked(job, $"[{now:HH:mm:ss}Z] 予期しない例外: {ex.GetType().Name}: {ex.Message}");
            }
        }
        finally
        {
            job.Cts.Dispose();
        }
    }

    private AcmeVerificationProgressResponse BuildSnapshotLocked(JobState job, bool alreadyRunning)
    {
        DateTimeOffset endRef = job.Status == "Running"
            ? _timeProvider.GetUtcNow()
            : (job.CompletedAtUtc ?? job.UpdatedAtUtc);
        int elapsed = Math.Max(0, (int)Math.Floor((endRef - job.StartedAtUtc).TotalSeconds));
        return new AcmeVerificationProgressResponse(
            HasProgress: true,
            JobId: job.JobId,
            Status: job.Status,
            OperationType: job.OperationType,
            CertificateId: job.CertificateId,
            StartedAtUtc: job.StartedAtUtc,
            UpdatedAtUtc: job.UpdatedAtUtc,
            ElapsedSeconds: elapsed,
            TimeoutSeconds: job.TimeoutSeconds,
            CurrentAttempt: job.CurrentAttempt,
            LastAcmeStatus: job.LastAcmeStatus,
            TargetDomain: job.TargetDomain,
            ExpectedTxtRecordName: job.ExpectedTxtRecordName,
            ExpectedTxtValue: job.ExpectedTxtValue,
            SummaryMessage: job.SummaryMessage,
            ErrorSummary: job.ErrorSummary,
            AcmeErrorType: job.AcmeErrorType,
            AcmeErrorDetail: job.AcmeErrorDetail,
            DiagnosticLogs: job.Logs.ToArray(),
            AlreadyRunning: alreadyRunning);
    }

    private static void AddLogUniqueLocked(JobState job, string line)
    {
        if (job.Logs.Count == 0 || !string.Equals(job.Logs[^1], line, StringComparison.Ordinal))
        {
            if (!job.Logs.Contains(line, StringComparer.Ordinal))
            {
                job.Logs.Add(line);
            }
        }
    }

    private sealed class JobState(
        string JobId,
        string OperationType,
        Guid? CertificateId,
        DateTimeOffset StartedAtUtc,
        int TimeoutSeconds,
        CancellationTokenSource Cts)
    {
        public string JobId { get; } = JobId;
        public string OperationType { get; } = OperationType;
        public Guid? CertificateId { get; } = CertificateId;
        public DateTimeOffset StartedAtUtc { get; } = StartedAtUtc;
        public int TimeoutSeconds { get; } = TimeoutSeconds;
        public CancellationTokenSource Cts { get; } = Cts;
        public string Status { get; set; } = "Running";
        public DateTimeOffset UpdatedAtUtc { get; set; } = StartedAtUtc;
        public DateTimeOffset? CompletedAtUtc { get; set; }
        public int CurrentAttempt { get; set; }
        public string? LastAcmeStatus { get; set; }
        public string? TargetDomain { get; set; }
        public string? ExpectedTxtRecordName { get; set; }
        public string? ExpectedTxtValue { get; set; }
        public string? SummaryMessage { get; set; }
        public string? ErrorSummary { get; set; }
        public string? AcmeErrorType { get; set; }
        public string? AcmeErrorDetail { get; set; }
        public List<string> Logs { get; } = [];
    }
}

/// <summary>
/// [AcmeProgressReporter] 単一のバックグラウンド ACME ジョブへスレッドセーフに進捗・試行回数・診断ログを書き込むレポーターです。
/// </summary>
public sealed class AcmeProgressReporter
{
    private readonly AcmeVerificationProgressService _owner;
    private readonly string _jobId;

    internal AcmeProgressReporter(AcmeVerificationProgressService owner, string jobId)
    {
        _owner = owner;
        _jobId = jobId;
    }

    /// <summary>時系列ログ 1 行をジョブの進捗ログへ追記します。</summary>
    public void AppendLog(string message) => _owner.AppendLog(_jobId, message);

    /// <summary>ポーリング試行回数と対象ドメイン・ACME ステータスを更新します。</summary>
    public void ReportAttempt(int attempt, string? domain, string? acmeStatus)
        => _owner.ReportAttempt(_jobId, attempt, domain, acmeStatus);

    /// <summary>検証対象ドメインおよび期待 TXT レコード情報を更新します。</summary>
    public void SetTargetInfo(string? domain, string? txtRecordName, string? txtValue)
        => _owner.SetTargetInfo(_jobId, domain, txtRecordName, txtValue);
}

