// ============================================================================
// ファイル名 : AcmeVerificationProgressService.cs
// 機能概要   : ACME 検証バックグラウンドジョブの実行制御・リアルタイム進捗および診断ログ状態管理サービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AcmeBackgroundJobResult] バックグラウンド ACME 検証・発行ジョブの完了結果を表します。
/// </summary>
/// <param name="IsSuccess">検証・発行に成功した場合は <see langword="true"/>。</param>
/// <param name="SummaryMessage">日本語の完了サマリーメッセージ。</param>
/// <param name="ErrorDetails">失敗時の構造化エラー詳細（存在する場合）。</param>
/// <param name="CertificateId">処理結果に関連付けられた証明書 ID（存在する場合）。</param>
public sealed record AcmeBackgroundJobResult(
    bool IsSuccess,
    string? SummaryMessage,
    AcmeOperationErrorResponse? ErrorDetails = null,
    Guid? CertificateId = null);

/// <summary>
/// [AcmeVerificationProgressService] 実行中および証明書 ID ごとの ACME 検証ジョブ進捗状態（最大 180 秒ポーリング・ログ・重複防止・キャンセル）を管理するシングルトンサービスです。
/// </summary>
public sealed class AcmeVerificationProgressService
{
    private readonly Lock _sync = new();
    private readonly TimeProvider _timeProvider;
    private readonly IDashboardTelemetryService? _telemetry;
    private readonly Dictionary<Guid, JobState> _jobsByCertificateId = [];
    private JobState? _runningJob;
    private JobState? _latestJob;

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
    /// [GetProgress] 指定された証明書 ID（省略時は直近ジョブ）の進捗スナップショット（未存在時は <c>HasProgress = false</c>）を返却します。
    /// </summary>
    /// <param name="certificateId">取得対象の証明書 ID（省略時は直近ジョブ）。</param>
    /// <returns>進捗応答 DTO。</returns>
    public AcmeVerificationProgressResponse GetProgress(Guid? certificateId = null)
    {
        lock (_sync)
        {
            if (certificateId is { } cid)
            {
                return _jobsByCertificateId.TryGetValue(cid, out JobState? certJob) && !certJob.IsCleared
                    ? BuildSnapshotLocked(certJob, alreadyRunning: false)
                    : new AcmeVerificationProgressResponse(HasProgress: false, CertificateId: cid);
            }

            return _latestJob is null || _latestJob.IsCleared
                ? new AcmeVerificationProgressResponse(HasProgress: false)
                : BuildSnapshotLocked(_latestJob, alreadyRunning: false);
        }
    }

    /// <summary>
    /// [GetAllCertificateProgressSummaries] 証明書一覧 DTO 付与用に証明書 ID ごとの最新検証進捗ステータス辞書を返却します。
    /// </summary>
    /// <returns>証明書 ID をキー、進捗ステータス文字列（Running / Succeeded / Failed / Cancelled）を値とする辞書。</returns>
    public IReadOnlyDictionary<Guid, string> GetAllCertificateProgressSummaries()
    {
        lock (_sync)
        {
            var map = new Dictionary<Guid, string>(_jobsByCertificateId.Count);
            foreach ((Guid certId, JobState job) in _jobsByCertificateId)
            {
                if (!job.IsCleared)
                {
                    map[certId] = job.Status;
                }
            }

            return map;
        }
    }

    /// <summary>
    /// [StartOrAttachJob] バックグラウンドで ACME 検証ジョブを開始します。既に <c>Running</c> 中のジョブがある場合は二重実行せず既存ジョブへアタッチします。
    /// </summary>
    /// <param name="operationType">操作種別（<c>Dns01Complete</c> / <c>AcmeRecheck</c> / <c>AcmeOrder</c> / <c>AcmeReissue</c>）。</param>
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
            if (_runningJob is { Status: "Running", IsCleared: false } existing)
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
                StartedAtUtc: now,
                TimeoutSeconds: resolvedTimeout,
                Cts: new CancellationTokenSource())
            {
                CertificateId = certificateId,
                UpdatedAtUtc = now,
                TargetDomain = targetDomain,
                ExpectedTxtRecordName = expectedTxtRecordName,
                ExpectedTxtValue = expectedTxtValue,
                SummaryMessage = "バックグラウンドで ACME 検証を実行中です...",
            };
            job.Logs.Add($"[{now:HH:mm:ss}Z] バックグラウンド検証ジョブを開始しました (op={operationType}, timeout={resolvedTimeout}s)");
            _runningJob = job;
            _latestJob = job;
            if (certificateId is { } cid)
            {
                _jobsByCertificateId[cid] = job;
            }
            snapshot = BuildSnapshotLocked(job, alreadyRunning: false);
        }

        var reporter = new AcmeProgressReporter(this, job.JobId);
        _ = Task.Run(() => ExecuteJobAsync(job, reporter, work));
        return (true, snapshot);
    }

    /// <summary>
    /// [ClearAndCancelIfRunning] 保持している進捗状態をクリアし、実行中の対象ジョブがあれば安全にキャンセルします。
    /// </summary>
    /// <param name="certificateId">特定証明書の進捗のみ削除する場合は対象証明書 ID、全消去する場合は <see langword="null"/>。</param>
    /// <returns>クリア対象の進捗状態が存在した場合は <see langword="true"/>。</returns>
    public bool ClearAndCancelIfRunning(Guid? certificateId = null)
    {
        CancellationTokenSource? ctsToCancel = null;
        bool hadProgress;
        lock (_sync)
        {
            if (certificateId is { } cid)
            {
                hadProgress = _jobsByCertificateId.Remove(cid, out JobState? removed);
                if (removed is not null)
                {
                    removed.IsCleared = true;
                    if (string.Equals(removed.Status, "Running", StringComparison.OrdinalIgnoreCase))
                    {
                        removed.Status = "Cancelled";
                        removed.UpdatedAtUtc = _timeProvider.GetUtcNow();
                        ctsToCancel = removed.Cts;
                    }

                    if (ReferenceEquals(_runningJob, removed))
                    {
                        _runningJob = null;
                    }
                }

                if (_latestJob is not null && (_latestJob.IsCleared || _latestJob.CertificateId == cid))
                {
                    _latestJob = _jobsByCertificateId.Values
                        .OrderByDescending(j => j.UpdatedAtUtc)
                        .FirstOrDefault();
                }
            }
            else
            {
                hadProgress = _latestJob is not null || _runningJob is not null || _jobsByCertificateId.Count > 0;
                if (_runningJob is { Status: "Running" } running)
                {
                    running.IsCleared = true;
                    running.Status = "Cancelled";
                    running.UpdatedAtUtc = _timeProvider.GetUtcNow();
                    ctsToCancel = running.Cts;
                }

                if (_latestJob is not null)
                {
                    _latestJob.IsCleared = true;
                }

                foreach (JobState item in _jobsByCertificateId.Values)
                {
                    item.IsCleared = true;
                    if (string.Equals(item.Status, "Running", StringComparison.OrdinalIgnoreCase) && ctsToCancel is null)
                    {
                        item.Status = "Cancelled";
                        item.UpdatedAtUtc = _timeProvider.GetUtcNow();
                        ctsToCancel = item.Cts;
                    }
                }

                _jobsByCertificateId.Clear();
                _runningJob = null;
                _latestJob = null;
            }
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
    /// [FindJobByIdLocked] 指定されたジョブ ID に対応し、まだクリアされていない <see cref="JobState"/> を検索します。
    /// </summary>
    private JobState? FindActiveJobByIdLocked(string jobId)
    {
        if (_runningJob is not null && _runningJob.JobId == jobId && !_runningJob.IsCleared)
        {
            return _runningJob;
        }

        if (_latestJob is not null && _latestJob.JobId == jobId && !_latestJob.IsCleared)
        {
            return _latestJob;
        }

        foreach (JobState candidate in _jobsByCertificateId.Values)
        {
            if (candidate.JobId == jobId && !candidate.IsCleared)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// [SetCertificateId] 実行中ジョブが対象とする証明書 ID を後から関連付けます。
    /// </summary>
    internal void SetCertificateId(string jobId, Guid certificateId)
    {
        lock (_sync)
        {
            JobState? job = FindActiveJobByIdLocked(jobId);
            if (job is null) return;
            job.CertificateId = certificateId;
            job.UpdatedAtUtc = _timeProvider.GetUtcNow();
            _jobsByCertificateId[certificateId] = job;
        }
    }

    /// <summary>
    /// [AppendLog] 指定ジョブが現在もアクティブな場合に時系列ログ 1 行を追記します。
    /// </summary>
    internal void AppendLog(string jobId, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        lock (_sync)
        {
            JobState? job = FindActiveJobByIdLocked(jobId);
            if (job is null) return;
            job.UpdatedAtUtc = _timeProvider.GetUtcNow();
            AddLogUniqueLocked(job, message);
        }
    }

    /// <summary>
    /// [ReportAttempt] ポーリング試行回数・対象ドメイン・最新 ACME ステータスを更新します。
    /// </summary>
    internal void ReportAttempt(string jobId, int attempt, string? domain, string? acmeStatus)
    {
        lock (_sync)
        {
            JobState? job = FindActiveJobByIdLocked(jobId);
            if (job is null) return;
            job.UpdatedAtUtc = _timeProvider.GetUtcNow();
            if (attempt > job.CurrentAttempt)
            {
                job.CurrentAttempt = attempt;
            }
            if (!string.IsNullOrWhiteSpace(domain))
            {
                job.TargetDomain = domain;
            }
            if (!string.IsNullOrWhiteSpace(acmeStatus))
            {
                job.LastAcmeStatus = acmeStatus;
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
            JobState? job = FindActiveJobByIdLocked(jobId);
            if (job is null) return;
            job.UpdatedAtUtc = _timeProvider.GetUtcNow();
            if (!string.IsNullOrWhiteSpace(domain)) job.TargetDomain = domain;
            if (!string.IsNullOrWhiteSpace(txtRecordName)) job.ExpectedTxtRecordName = txtRecordName;
            if (!string.IsNullOrWhiteSpace(txtValue)) job.ExpectedTxtValue = txtValue;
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
                if (job.IsCleared || job.Cts.IsCancellationRequested)
                {
                    if (ReferenceEquals(_runningJob, job)) _runningJob = null;
                    return;
                }

                if (result.CertificateId is { } resCertId && job.CertificateId is null)
                {
                    job.CertificateId = resCertId;
                }

                if (job.CertificateId is { } indexedCertId)
                {
                    _jobsByCertificateId[indexedCertId] = job;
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

                if (ReferenceEquals(_runningJob, job)) _runningJob = null;
                _latestJob = job;
            }
        }
        catch (OperationCanceledException) when (job.Cts.IsCancellationRequested)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            lock (_sync)
            {
                if (ReferenceEquals(_runningJob, job)) _runningJob = null;
                if (job.IsCleared) return;
                job.Status = "Cancelled";
                job.UpdatedAtUtc = now;
                job.CompletedAtUtc = now;
                job.SummaryMessage = "検証ジョブが中止されました。";
                AddLogUniqueLocked(job, $"[{now:HH:mm:ss}Z] {job.SummaryMessage}");
                _latestJob = job;
            }
        }
        catch (Exception ex)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            _telemetry?.AppendLog(JinraiFtpdLogLevel.Error, "TLS", $"バックグラウンド ACME 検証ジョブで例外発生: {ex.Message}");
            lock (_sync)
            {
                if (ReferenceEquals(_runningJob, job)) _runningJob = null;
                if (job.IsCleared) return;
                job.Status = "Failed";
                job.UpdatedAtUtc = now;
                job.CompletedAtUtc = now;
                job.ErrorSummary = $"ACME 検証ジョブ実行中にエラーが発生しました: {ex.Message}";
                job.SummaryMessage = job.ErrorSummary;
                job.AcmeErrorType = $"local:{ex.GetType().Name}";
                job.AcmeErrorDetail = ex.Message;
                AddLogUniqueLocked(job, $"[{now:HH:mm:ss}Z] 予期しない例外: {ex.GetType().Name}: {ex.Message}");
                _latestJob = job;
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
        DateTimeOffset StartedAtUtc,
        int TimeoutSeconds,
        CancellationTokenSource Cts)
    {
        public string JobId { get; } = JobId;
        public string OperationType { get; } = OperationType;
        public Guid? CertificateId { get; set; }
        public DateTimeOffset StartedAtUtc { get; } = StartedAtUtc;
        public int TimeoutSeconds { get; } = TimeoutSeconds;
        public CancellationTokenSource Cts { get; } = Cts;
        public bool IsCleared { get; set; }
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

    /// <summary>ジョブへ対象証明書 ID を関連付けます。</summary>
    public void SetCertificateId(Guid certificateId) => _owner.SetCertificateId(_jobId, certificateId);

    /// <summary>ポーリング試行回数と対象ドメイン・ACME ステータスを更新します。</summary>
    public void ReportAttempt(int attempt, string? domain, string? acmeStatus)
        => _owner.ReportAttempt(_jobId, attempt, domain, acmeStatus);

    /// <summary>検証対象ドメインおよび期待 TXT レコード情報を更新します。</summary>
    public void SetTargetInfo(string? domain, string? txtRecordName, string? txtValue)
        => _owner.SetTargetInfo(_jobId, domain, txtRecordName, txtValue);
}

