// ============================================================================
// ファイル名 : HolidayCalendarService.cs
// 機能概要   : 3 層ハイブリッド日本祝日カレンダーの DB 永続化・CSV 取り込み・内閣府手動取得・キャッシュ管理サービス
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [HolidayCalendarFetchOptions] 内閣府公式 <c>syukujitsu.csv</c> 手動取得時の接続オプションです。
/// </summary>
public sealed record HolidayCalendarFetchOptions(
    string CabinetOfficeCsvUrl = HolidayCalendarService.DefaultCabinetOfficeCsvUrl,
    int TimeoutSeconds = 15,
    int MaxBytes = SyukujitsuCsvParser.MaxCsvBytes,
    HttpMessageHandler? HttpMessageHandler = null);

/// <summary>
/// [HolidayCalendarService] 祝日カレンダー設定のメモリキャッシュ・DB 永続化・監査ログ記録を一元管理します。
/// </summary>
/// <remarks>
/// 注意点：不変の <see cref="JapaneseHolidayEngine"/> を <see cref="Volatile"/> 参照で差し替えるため、
/// 認証時の <see cref="CheckDate(DateOnly)"/> 呼び出しはロックフリーかつスレッドセーフです。
/// 外部 HTTP 通信は管理者が明示実行した <see cref="FetchCabinetOfficeCsvAsync"/> のみで行います。
/// </remarks>
public sealed class HolidayCalendarService : IHolidayCalendarProvider
{
    /// <summary>内閣府公式祝日 CSV の既定 URL。</summary>
    public const string DefaultCabinetOfficeCsvUrl = "https://www8.cao.go.jp/chosei/shukujitsu/syukujitsu.csv";

    /// <summary>プレビュー API が受け付ける最小西暦年。</summary>
    public const int MinPreviewYear = 1980;

    /// <summary>プレビュー API が受け付ける最大西暦年。</summary>
    public const int MaxPreviewYear = 2099;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly HolidayCalendarFetchOptions _fetchOptions;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private JapaneseHolidayEngine _engine = JapaneseHolidayEngine.Default;

    /// <summary>
    /// [HolidayCalendarService] 祝日カレンダーサービスを初期化します。
    /// </summary>
    /// <param name="scopeFactory">DB および監査ログサービスを解決するスコープファクトリー。</param>
    /// <param name="timeProvider">現在時刻プロバイダー (省略時はシステム時刻)。</param>
    /// <param name="fetchOptions">内閣府 CSV 取得オプション (省略時は既定設定)。</param>
    public HolidayCalendarService(
        IServiceScopeFactory scopeFactory,
        TimeProvider? timeProvider = null,
        HolidayCalendarFetchOptions? fetchOptions = null)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fetchOptions = fetchOptions ?? new HolidayCalendarFetchOptions();
    }

    /// <summary>
    /// [InitializeFromDatabaseAsync] データベースから祝日カレンダー設定を読み込み、メモリ上の判定エンジンを再構築します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>完了を表すタスク。</returns>
    public async Task InitializeFromDatabaseAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        SettingEntity? row = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);

        HolidayCalendarData data = row is null
            ? HolidayCalendarData.Empty
            : JapaneseHolidayEngine.Deserialize(row.Value);
        Volatile.Write(ref _engine, new JapaneseHolidayEngine(data));
    }

    /// <inheritdoc />
    public HolidayCheckResult CheckDate(DateOnly date) =>
        Volatile.Read(ref _engine).CheckDate(date);

    /// <inheritdoc />
    public IReadOnlyList<HolidayCalendarEntry> GetYearPreview(int year) =>
        Volatile.Read(ref _engine).GetYearPreview(year);

    /// <inheritdoc />
    public HolidayCalendarData GetCurrentData() =>
        Volatile.Read(ref _engine).GetCurrentData();

    /// <summary>
    /// [GetSummary] 現在の祝日カレンダー設定サマリー DTO を構築して返します。
    /// </summary>
    /// <returns>サマリー DTO。</returns>
    public HolidayCalendarSummaryDto GetSummary()
    {
        JapaneseHolidayEngine current = Volatile.Read(ref _engine);
        return BuildSummary(current, _fetchOptions.CabinetOfficeCsvUrl);
    }

    /// <summary>
    /// [GetPreview] 指定年の適用済み祝日一覧プレビューを返します。
    /// </summary>
    /// <param name="year">対象西暦年 (1980〜2099)。</param>
    /// <returns>プレビュー応答または 400 エラー。</returns>
    public AdminOperationResult<HolidayCalendarPreviewResponse> GetPreview(int year)
    {
        if (year is < MinPreviewYear or > MaxPreviewYear)
        {
            return new AdminOperationResult<HolidayCalendarPreviewResponse>(
                StatusCodes.Status400BadRequest,
                null,
                [$"プレビュー対象の年は {MinPreviewYear}〜{MaxPreviewYear} の範囲で指定してください。"]);
        }

        IReadOnlyList<HolidayCalendarEntry> entries = GetYearPreview(year);
        HolidayCalendarPreviewItemDto[] items = entries
            .Select(static e => new HolidayCalendarPreviewItemDto(
                e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                e.Name,
                e.Source,
                e.IsHoliday))
            .ToArray();

        return new AdminOperationResult<HolidayCalendarPreviewResponse>(
            StatusCodes.Status200OK,
            new HolidayCalendarPreviewResponse(year, items),
            []);
    }

    /// <summary>
    /// [UpdateCustomAndExcludedAsync] カスタム休日および祝日除外日一覧を検証・保存し、監査ログを記録します。
    /// </summary>
    /// <param name="req">更新リクエスト。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後のサマリー DTO。</returns>
    public async Task<AdminOperationResult<HolidayCalendarSummaryDto>> UpdateCustomAndExcludedAsync(
        HolidayCalendarUpdateRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        HolidayCustomValidationResult validation = JapaneseHolidayEngine.ValidateCustomAndExcluded(
            req.CustomHolidays,
            req.ExcludedDates);
        if (!validation.IsValid)
        {
            return new AdminOperationResult<HolidayCalendarSummaryDto>(
                StatusCodes.Status400BadRequest,
                null,
                validation.Errors);
        }

        await _writeGate.WaitAsync(ct);
        try
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            HolidayCalendarData existing = await LoadCurrentDataFromDbAsync(ct);
            HolidayCalendarData next = existing with
            {
                CustomHolidays = validation.CustomHolidays,
                ExcludedDates = validation.ExcludedDates,
                UpdatedAtUtc = now,
            };

            JapaneseHolidayEngine updatedEngine = await SaveAndReloadAsync(
                next,
                actorId,
                sourceIp,
                "HOLIDAY_CALENDAR_UPDATED",
                "Success",
                new
                {
                    customCount = validation.CustomHolidays.Count,
                    excludedCount = validation.ExcludedDates.Count,
                },
                ct);

            return new AdminOperationResult<HolidayCalendarSummaryDto>(
                StatusCodes.Status200OK,
                BuildSummary(updatedEngine, _fetchOptions.CabinetOfficeCsvUrl),
                []);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// [ImportCsvAsync] 内閣府形式 CSV バイト列を解析・保存し、判定エンジンを即時更新します。
    /// </summary>
    /// <param name="csvBytes">CSV 生バイト列。</param>
    /// <param name="sourceLabel">取り込みソースラベル。</param>
    /// <param name="auditAction">記録する監査アクション名。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取り込み結果応答。</returns>
    public async Task<AdminOperationResult<HolidayCalendarCsvImportResponse>> ImportCsvAsync(
        byte[] csvBytes,
        string sourceLabel,
        string auditAction,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        SyukujitsuCsvParseResult parsed = SyukujitsuCsvParser.Parse(csvBytes);
        if (!parsed.IsSuccess)
        {
            await RecordAuditSafeAsync(
                actorId,
                sourceIp,
                auditAction,
                "Failure",
                new { source = sourceLabel, reason = parsed.ErrorMessage },
                ct);
            return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                StatusCodes.Status400BadRequest,
                null,
                [parsed.ErrorMessage ?? "CSV の解析に失敗しました。"]);
        }

        await _writeGate.WaitAsync(ct);
        try
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            HolidayCalendarData existing = await LoadCurrentDataFromDbAsync(ct);
            HolidayCalendarData next = existing with
            {
                OfficialCsvHolidays = parsed.Entries,
                OfficialCsvImportedAtUtc = now,
                OfficialCsvSource = sourceLabel,
                UpdatedAtUtc = now,
            };

            JapaneseHolidayEngine updatedEngine = await SaveAndReloadAsync(
                next,
                actorId,
                sourceIp,
                auditAction,
                "Success",
                new
                {
                    source = sourceLabel,
                    encoding = parsed.DetectedEncoding,
                    count = parsed.Entries.Count,
                },
                ct);

            HolidayCalendarSummaryDto summary = BuildSummary(updatedEngine, _fetchOptions.CabinetOfficeCsvUrl);
            string msg = $"内閣府祝日 CSV ({parsed.Entries.Count} 件 / 文字コード: {parsed.DetectedEncoding}) を取り込みました。";
            return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                StatusCodes.Status200OK,
                new HolidayCalendarCsvImportResponse(summary, parsed.DetectedEncoding ?? "UTF-8", parsed.Entries.Count, msg),
                []);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// [FetchCabinetOfficeCsvAsync] 内閣府公式 HTTPS URL から手動で祝日 CSV を取得して取り込みます。
    /// </summary>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得および取り込み結果。</returns>
    public async Task<AdminOperationResult<HolidayCalendarCsvImportResponse>> FetchCabinetOfficeCsvAsync(
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(_fetchOptions.CabinetOfficeCsvUrl, UriKind.Absolute, out Uri? targetUri)
            || !string.Equals(targetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                StatusCodes.Status400BadRequest,
                null,
                ["内閣府 CSV 取得 URL は HTTPS である必要があります。"]);
        }

        int maxBytes = Math.Clamp(_fetchOptions.MaxBytes, 1024, SyukujitsuCsvParser.MaxCsvBytes);
        int timeoutSec = Math.Clamp(_fetchOptions.TimeoutSeconds, 1, 60);

        byte[] downloaded;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));

            using var client = _fetchOptions.HttpMessageHandler is not null
                ? new HttpClient(_fetchOptions.HttpMessageHandler, disposeHandler: false)
                : new HttpClient();
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("JinraiFTPD-HolidayCalendar/1.0");

            using HttpResponseMessage response = await client.GetAsync(
                targetUri,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token);

            if (!response.IsSuccessStatusCode)
            {
                string errMsg = $"内閣府 CSV の取得に失敗しました: HTTP {(int)response.StatusCode}";
                await RecordAuditSafeAsync(
                    actorId,
                    sourceIp,
                    "HOLIDAY_CALENDAR_CAO_FETCHED",
                    "Failure",
                    new { url = targetUri.ToString(), statusCode = (int)response.StatusCode },
                    ct);
                return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                    StatusCodes.Status502BadGateway,
                    null,
                    [errMsg]);
            }

            if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxBytes)
            {
                string sizeErr = $"取得した CSV ファイルサイズが上限 ({maxBytes / 1024} KB) を超えています。";
                await RecordAuditSafeAsync(
                    actorId,
                    sourceIp,
                    "HOLIDAY_CALENDAR_CAO_FETCHED",
                    "Failure",
                    new { url = targetUri.ToString(), reason = "content_length_exceeded", contentLength },
                    ct);
                return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [sizeErr]);
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            (bool exceeded, byte[] bytes) = await ReadBoundedBytesAsync(stream, maxBytes, timeoutCts.Token);
            if (exceeded)
            {
                string sizeErr = $"取得した CSV ファイルサイズが上限 ({maxBytes / 1024} KB) を超えています。";
                await RecordAuditSafeAsync(
                    actorId,
                    sourceIp,
                    "HOLIDAY_CALENDAR_CAO_FETCHED",
                    "Failure",
                    new { url = targetUri.ToString(), reason = "payload_exceeded" },
                    ct);
                return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [sizeErr]);
            }

            downloaded = bytes;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await RecordAuditSafeAsync(
                actorId,
                sourceIp,
                "HOLIDAY_CALENDAR_CAO_FETCHED",
                "Failure",
                new { url = targetUri.ToString(), reason = "timeout" },
                ct);
            return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                StatusCodes.Status504GatewayTimeout,
                null,
                [$"内閣府 CSV の取得が {timeoutSec} 秒でタイムアウトしました。"]);
        }
        catch (HttpRequestException ex)
        {
            await RecordAuditSafeAsync(
                actorId,
                sourceIp,
                "HOLIDAY_CALENDAR_CAO_FETCHED",
                "Failure",
                new { url = targetUri.ToString(), reason = ex.Message },
                ct);
            return new AdminOperationResult<HolidayCalendarCsvImportResponse>(
                StatusCodes.Status502BadGateway,
                null,
                [$"内閣府 CSV の取得中に通信エラーが発生しました: {ex.Message}"]);
        }

        return await ImportCsvAsync(
            downloaded,
            "cao-official",
            "HOLIDAY_CALENDAR_CAO_FETCHED",
            actorId,
            sourceIp,
            ct);
    }

    /// <summary>
    /// [ClearCsvAsync] 取り込み済みの内閣府 CSV データを削除し、オフライン自動計算へ戻します (カスタム休日・除外日は保持)。
    /// </summary>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>クリア後のサマリー DTO。</returns>
    public async Task<AdminOperationResult<HolidayCalendarSummaryDto>> ClearCsvAsync(
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct);
        try
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            HolidayCalendarData existing = await LoadCurrentDataFromDbAsync(ct);
            int removedCount = existing.OfficialCsvHolidays?.Count ?? 0;
            HolidayCalendarData next = existing with
            {
                OfficialCsvHolidays = [],
                OfficialCsvImportedAtUtc = null,
                OfficialCsvSource = null,
                UpdatedAtUtc = now,
            };

            JapaneseHolidayEngine updatedEngine = await SaveAndReloadAsync(
                next,
                actorId,
                sourceIp,
                "HOLIDAY_CALENDAR_CSV_CLEARED",
                "Success",
                new { removedCount },
                ct);

            return new AdminOperationResult<HolidayCalendarSummaryDto>(
                StatusCodes.Status200OK,
                BuildSummary(updatedEngine, _fetchOptions.CabinetOfficeCsvUrl),
                []);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// [ReadBoundedBytesAsync] ストリームから上限バイト数まで安全に読み込みます (超過時はフラグを返して打ち切り)。
    /// </summary>
    /// <param name="stream">入力ストリーム。</param>
    /// <param name="maxBytes">最大許容バイト数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>超過有無と読み込んだバイト配列。</returns>
    internal static async Task<(bool Exceeded, byte[] Bytes)> ReadBoundedBytesAsync(
        Stream stream,
        int maxBytes,
        CancellationToken ct)
    {
        using var ms = new MemoryStream(Math.Min(maxBytes, 64 * 1024));
        byte[] buffer = new byte[16 * 1024];
        int totalRead = 0;

        while (true)
        {
            int toRead = Math.Min(buffer.Length, (maxBytes - totalRead) + 1);
            int read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct);
            if (read <= 0)
            {
                return (false, ms.ToArray());
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                return (true, []);
            }

            ms.Write(buffer, 0, read);
        }
    }

    private async Task<HolidayCalendarData> LoadCurrentDataFromDbAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        SettingEntity? row = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);
        return row is null ? HolidayCalendarData.Empty : JapaneseHolidayEngine.Deserialize(row.Value);
    }

    private async Task<JapaneseHolidayEngine> SaveAndReloadAsync(
        HolidayCalendarData data,
        string actorId,
        string sourceIp,
        string auditAction,
        string auditResult,
        object auditDetail,
        CancellationToken ct)
    {
        string serialized = JapaneseHolidayEngine.Serialize(data);
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        SettingEntity? existing = await db.Settings.FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);
        if (existing is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = HolidayCalendarSettingKeys.Config,
                Value = serialized,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            existing.Value = serialized;
            existing.Generation++;
            existing.RequiresRestart = false;
        }

        await db.SaveChangesAsync(ct);

        var updatedEngine = new JapaneseHolidayEngine(data);
        Volatile.Write(ref _engine, updatedEngine);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    auditAction,
                    "settings:holiday-calendar",
                    auditResult,
                    JsonSerializer.Serialize(auditDetail)),
                ct);
        }

        return updatedEngine;
    }

    private async Task RecordAuditSafeAsync(
        string actorId,
        string sourceIp,
        string auditAction,
        string auditResult,
        object auditDetail,
        CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            var audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is not null)
            {
                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Admin",
                        actorId,
                        sourceIp,
                        auditAction,
                        "settings:holiday-calendar",
                        auditResult,
                        JsonSerializer.Serialize(auditDetail)),
                    ct);
            }
        }
        catch
        {
            // 失敗監査ログ保存時の二次例外で元の検証エラーを隠さない
        }
    }

    private static HolidayCalendarSummaryDto BuildSummary(JapaneseHolidayEngine engine, string caoUrl)
    {
        HolidayCalendarData data = engine.GetCurrentData();
        IReadOnlyList<int> years = engine.OfficialCsvYears;
        return new HolidayCalendarSummaryDto(
            HasOfficialCsv: data.OfficialCsvHolidays.Count > 0,
            OfficialCsvCount: data.OfficialCsvHolidays.Count,
            OfficialCsvMinYear: years.Count > 0 ? years[0] : null,
            OfficialCsvMaxYear: years.Count > 0 ? years[^1] : null,
            OfficialCsvImportedAtUtc: data.OfficialCsvImportedAtUtc,
            OfficialCsvSource: data.OfficialCsvSource,
            CustomHolidays: data.CustomHolidays ?? [],
            ExcludedDates: data.ExcludedDates ?? [],
            UpdatedAtUtc: data.UpdatedAtUtc,
            CabinetOfficeCsvUrl: caoUrl);
    }
}

