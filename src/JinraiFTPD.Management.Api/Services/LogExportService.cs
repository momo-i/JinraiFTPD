// ============================================================================
// ファイル名 : LogExportService.cs
// 機能概要   : SCR-043 監査ログエクスポート(UTF-8 BOM 付き CSV / JSON)およびアクセスログ・システムログファイル一覧/ダウンロード機能
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2027-01-02
// ============================================================================

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ExportFileResult] エクスポートまたはダウンロード対象のバイト列・MIME 種別・ファイル名を表すレコードです。
/// </summary>
public sealed record ExportFileResult(
    byte[] ContentBytes,
    string ContentType,
    string FileName,
    int ExportedCount);

/// <summary>
/// [LogExportService] 監査ログの CSV/JSON エクスポートおよびログディレクトリ内ファイルの一覧・安全なダウンロードを提供します。
/// </summary>
public sealed class LogExportService(
    IDashboardTelemetryService? telemetry = null,
    TimeProvider? timeProvider = null,
    ManagementHostRuntimeInfo? runtimeInfo = null)
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
    };

    public const int DefaultTailLines = 500;
    public const int MinTailLines = 50;
    public const int MaxTailLines = 2000;
    public const long MaxDecompressedReadBytes = 32L * 1024L * 1024L;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [ExportAuditLogsAsync] 指定された期間・形式で監査ログをエクスポートします。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="format">出力形式(<c>csv</c> または <c>json</c>)。</param>
    /// <param name="rawFrom">開始日または開始日時文字列(任意)。</param>
    /// <param name="rawTo">終了日または終了日時文字列(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>エクスポート結果(成功時はファイル内容、不正入力時は HTTP 400 エラー)。</returns>
    /// <remarks>
    /// 注意点：CSV 出力時は Excel 文字化け防止のため UTF-8 BOM 付きで出力し、日時はサーバーの <c>displayTimeZone</c> 設定基準で整形します。
    /// </remarks>
    public async Task<AdminOperationResult<ExportFileResult>> ExportAuditLogsAsync(
        JinraiFtpdDbContext db,
        string? format,
        string? rawFrom,
        string? rawTo,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        string normalizedFormat = string.IsNullOrWhiteSpace(format)
            ? "csv"
            : format.Trim().ToLowerInvariant();
        if (normalizedFormat is not ("csv" or "json"))
        {
            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status400BadRequest,
                null,
                ["出力形式は CSV または JSON を指定してください。"]);
        }

        string displayTimeZone = await LoadDisplayTimeZoneAsync(db, ct);

        if (!TryParseDateBoundary(rawFrom, displayTimeZone, isEndBoundary: false, out DateTimeOffset? fromUtc, out string? fromErr))
        {
            return new AdminOperationResult<ExportFileResult>(StatusCodes.Status400BadRequest, null, [fromErr!]);
        }

        if (!TryParseDateBoundary(rawTo, displayTimeZone, isEndBoundary: true, out DateTimeOffset? toUtc, out string? toErr))
        {
            return new AdminOperationResult<ExportFileResult>(StatusCodes.Status400BadRequest, null, [toErr!]);
        }

        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status400BadRequest,
                null,
                ["開始日は終了日以前を指定してください。"]);
        }

        IQueryable<AuditLogEntity> query = db.AuditLogs.AsNoTracking();
        if (fromUtc.HasValue)
        {
            DateTimeOffset f = fromUtc.Value.ToUniversalTime();
            query = query.Where(x => x.OccurredAt >= f);
        }

        if (toUtc.HasValue)
        {
            DateTimeOffset t = toUtc.Value.ToUniversalTime();
            query = query.Where(x => x.OccurredAt <= t);
        }

        List<AuditLogEntity> entities = await query
            .OrderByDescending(x => x.OccurredAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        IReadOnlyDictionary<string, string> actorNameMap = await AuditLogQueryService.ResolveActorDisplayNamesAsync(db, entities, ct);
        string stamp = _time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        if (normalizedFormat == "csv")
        {
            var sb = new StringBuilder();
            sb.Append("日時,ID,操作者種別,操作者ID,接続元IP,アクション,対象リソース,結果,詳細JSON,直前ハッシュ,エントリハッシュ,操作者名\r\n");
            foreach (AuditLogEntity l in entities)
            {
                string displayTime = DisplayTimeZoneHelper.FormatTimestamp(l.OccurredAt, displayTimeZone);
                string entryHash = AuditLogService.ComputeEntryHash(l);
                string actorDisplayName = AuditLogQueryService.ResolveActorDisplayName(l, actorNameMap);
                sb.Append(EscapeCsvCell(displayTime)).Append(',')
                    .Append(EscapeCsvCell(l.Id.ToString("D"))).Append(',')
                    .Append(EscapeCsvCell(l.ActorType)).Append(',')
                    .Append(EscapeCsvCell(l.ActorId)).Append(',')
                    .Append(EscapeCsvCell(l.SourceIp)).Append(',')
                    .Append(EscapeCsvCell(l.Action)).Append(',')
                    .Append(EscapeCsvCell(l.TargetResource)).Append(',')
                    .Append(EscapeCsvCell(l.Result)).Append(',')
                    .Append(EscapeCsvCell(l.DetailJson)).Append(',')
                    .Append(EscapeCsvCell(l.PrevHash)).Append(',')
                    .Append(EscapeCsvCell(entryHash)).Append(',')
                    .Append(EscapeCsvCell(actorDisplayName)).Append("\r\n");
            }

            byte[] preamble = Encoding.UTF8.GetPreamble();
            byte[] csvBody = Encoding.UTF8.GetBytes(sb.ToString());
            byte[] bomUtf8 = new byte[preamble.Length + csvBody.Length];
            Buffer.BlockCopy(preamble, 0, bomUtf8, 0, preamble.Length);
            Buffer.BlockCopy(csvBody, 0, bomUtf8, preamble.Length, csvBody.Length);
            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status200OK,
                new ExportFileResult(bomUtf8, "text/csv; charset=utf-8", $"jinraiftpd-audit-logs-{stamp}.csv", entities.Count),
                []);
        }

        var payload = new
        {
            exportedAtUtc = _time.GetUtcNow(),
            displayTimeZone,
            fromUtc,
            toUtc,
            totalCount = entities.Count,
            items = entities.Select(l => new
            {
                id = l.Id,
                occurredAtUtc = l.OccurredAt,
                occurredAtDisplay = DisplayTimeZoneHelper.FormatTimestamp(l.OccurredAt, displayTimeZone),
                actorType = l.ActorType,
                actorId = l.ActorId,
                actorDisplayName = AuditLogQueryService.ResolveActorDisplayName(l, actorNameMap),
                sourceIp = l.SourceIp,
                action = l.Action,
                targetResource = l.TargetResource,
                result = l.Result,
                detailJson = l.DetailJson,
                prevHash = l.PrevHash,
                entryHash = AuditLogService.ComputeEntryHash(l),
            }),
        };

        byte[] jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, PrettyJsonOptions));
        return new AdminOperationResult<ExportFileResult>(
            StatusCodes.Status200OK,
            new ExportFileResult(jsonBytes, "application/json; charset=utf-8", $"jinraiftpd-audit-logs-{stamp}.json", entities.Count),
            []);
    }

    /// <summary>
    /// [ListLogFilesAsync] ログ出力先ディレクトリ内のアクセスログ・システムログファイル(.log / .gz)一覧を取得します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ログファイル一覧レスポンス。</returns>
    /// <remarks>
    /// 注意点：出力先ディレクトリが未作成の場合でもエラーとせず空の一覧を返却します。
    /// </remarks>
    public async Task<LogFileListResponse> ListLogFilesAsync(JinraiFtpdDbContext db, CancellationToken ct = default)
    {
        string logDir = await ResolveLogDirectoryAsync(db, ct);
        if (!Directory.Exists(logDir))
        {
            return new LogFileListResponse(logDir, []);
        }

        List<LogFileItemDto> files = [];
        foreach (string fullPath in Directory.EnumerateFiles(logDir, "*", SearchOption.TopDirectoryOnly))
        {
            string fileName = Path.GetFileName(fullPath);
            if (!IsAllowedLogFileName(fileName))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(fullPath);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null)
                {
                    continue;
                }

                (string category, string categoryDisplay) = ClassifyLogCategory(fileName);
                bool isCompressed = fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
                files.Add(new LogFileItemDto(
                    FileName: fileName,
                    Category: category,
                    CategoryDisplay: categoryDisplay,
                    LastModifiedUtc: new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                    SizeBytes: info.Length,
                    IsCompressed: isCompressed));
            }
            catch
            {
                // Skip transiently locked or disappearing files cleanly
            }
        }

        List<LogFileItemDto> ordered = files
            .OrderByDescending(f => f.LastModifiedUtc)
            .ThenByDescending(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new LogFileListResponse(logDir, ordered);
    }

    /// <summary>
    /// [ReadLogFileForDownloadAsync] 指定されたログファイルをパストラバーサル検証付きで読み込み、ダウンロード用データを返却します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="fileName">ダウンロード対象の単一ファイル名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ファイル内容(不正ファイル名は HTTP 400、存在しない場合は HTTP 404)。</returns>
    /// <remarks>
    /// 注意点：<see cref="FileShare.ReadWrite"/> および <see cref="FileShare.Delete"/> を許可して開くため、書き込み中の当日ログも安全に取得できます。
    /// </remarks>
    public async Task<AdminOperationResult<ExportFileResult>> ReadLogFileForDownloadAsync(
        JinraiFtpdDbContext db,
        string? fileName,
        CancellationToken ct = default)
    {
        string logDir = await ResolveLogDirectoryAsync(db, ct);
        if (!TryResolveLogFilePath(logDir, fileName, out string fullPath, out string? errorMessage, out bool notFound))
        {
            int status = notFound ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
            return new AdminOperationResult<ExportFileResult>(status, null, [errorMessage!]);
        }

        await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        await fs.CopyToAsync(ms, ct);
        string safeName = Path.GetFileName(fullPath);
        string contentType = safeName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? "application/gzip"
            : "text/plain; charset=utf-8";

        return new AdminOperationResult<ExportFileResult>(
            StatusCodes.Status200OK,
            new ExportFileResult(ms.ToArray(), contentType, safeName, 1),
            []);
    }

    /// <summary>
    /// [ReadLogFileContentAsync] 指定されたログファイル(.log / .gz)を透過展開・ストリーム読み取りし、
    /// 検索絞り込み後の末尾 N 行プレビューを返却します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="fileName">プレビュー対象の単一ファイル名。</param>
    /// <param name="tailLines">取得する末尾行数(既定 500、50〜2000 にクランプ)。</param>
    /// <param name="query">行絞り込み用キーワード(任意・大文字小文字非区別)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="maxReadBytesOverride">単体テスト用の展開読み取り上限バイト数上書き(任意)。</param>
    /// <returns>ログファイル内容プレビュー結果。</returns>
    /// <remarks>
    /// 注意点：Zip Bomb / 巨大ファイル対策として展開後の読み取りバイト数に安全上限(既定 32 MB)を設け、
    /// 上限到達時は <see cref="LogFileContentResponse.Truncated"/> を true として安全に打ち切ります。
    /// </remarks>
    public async Task<AdminOperationResult<LogFileContentResponse>> ReadLogFileContentAsync(
        JinraiFtpdDbContext db,
        string? fileName,
        int? tailLines = null,
        string? query = null,
        CancellationToken ct = default,
        long? maxReadBytesOverride = null)
    {
        string logDir = await ResolveLogDirectoryAsync(db, ct);
        if (!TryResolveLogFilePath(logDir, fileName, out string fullPath, out string? errorMessage, out bool notFound))
        {
            int status = notFound ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
            return new AdminOperationResult<LogFileContentResponse>(status, null, [errorMessage!]);
        }

        int effectiveTailLines = Math.Clamp(tailLines ?? DefaultTailLines, MinTailLines, MaxTailLines);
        string? filter = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        long maxReadBytes = maxReadBytesOverride is > 0 ? maxReadBytesOverride.Value : MaxDecompressedReadBytes;

        var info = new FileInfo(fullPath);
        string safeName = Path.GetFileName(fullPath);
        bool isCompressed = safeName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
        long fileSizeBytes = info.Length;
        var lastModifiedAtUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);

        var ring = new Queue<string>(Math.Min(effectiveTailLines + 1, 2001));
        int totalMatched = 0;
        bool truncated = false;

        try
        {
            await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            await using Stream sourceStream = isCompressed
                ? new GZipStream(fs, CompressionMode.Decompress, leaveOpen: true)
                : fs;
            await using var bounded = new BoundedReadStream(sourceStream, maxReadBytes);
            using var reader = new StreamReader(bounded, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 16384, leaveOpen: true);

            while (true)
            {
                string? line = await reader.ReadLineAsync(ct);
                if (line is null)
                {
                    break;
                }

                if (filter is not null && !line.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                totalMatched++;
                ring.Enqueue(line);
                if (ring.Count > effectiveTailLines)
                {
                    ring.Dequeue();
                }
            }

            truncated = bounded.LimitExceeded;
        }
        catch (InvalidDataException) when (isCompressed)
        {
            return new AdminOperationResult<LogFileContentResponse>(
                StatusCodes.Status400BadRequest,
                null,
                ["圧縮ログファイルの展開に失敗しました。ファイルが破損している可能性があります。"]);
        }

        string[] lines = ring.ToArray();
        return new AdminOperationResult<LogFileContentResponse>(
            StatusCodes.Status200OK,
            new LogFileContentResponse(
                FileName: safeName,
                IsCompressed: isCompressed,
                FileSizeBytes: fileSizeBytes,
                LastModifiedAtUtc: lastModifiedAtUtc,
                ReturnedLineCount: lines.Length,
                TotalMatchedLineCount: totalMatched,
                Truncated: truncated,
                Lines: lines),
            []);
    }

    /// <summary>
    /// [TryResolveLogFilePath] 指定ファイル名に対してディレクトリトラバーサル検証を行い、安全な実体パスを解決します。
    /// </summary>
    /// <param name="baseDirectory">許可するログ基底ディレクトリ。</param>
    /// <param name="requestedFileName">検証対象のファイル名。</param>
    /// <param name="resolvedFullPath">解決された絶対パス。</param>
    /// <param name="errorMessage">失敗時の日本語エラーメッセージ。</param>
    /// <param name="notFound">構文は正当だがファイルが存在しない場合は true。</param>
    /// <returns>安全に実ファイルを解決できた場合は true。</returns>
    /// <remarks>
    /// 注意点：スラッシュ・バックスラッシュ・<c>..</c>・制御文字・許可拡張子以外のファイル名はすべて拒否します。
    /// </remarks>
    public static bool TryResolveLogFilePath(
        string baseDirectory,
        string? requestedFileName,
        out string resolvedFullPath,
        out string? errorMessage,
        out bool notFound)
    {
        resolvedFullPath = string.Empty;
        errorMessage = null;
        notFound = false;

        if (string.IsNullOrWhiteSpace(requestedFileName))
        {
            errorMessage = "ログファイル名を指定してください。";
            return false;
        }

        string trimmed = requestedFileName.Trim();
        string probe = trimmed;
        for (int pass = 0; pass < 3; pass++)
        {
            if (ContainsUnsafePathSegment(probe))
            {
                errorMessage = "不正なファイル名が指定されました。";
                return false;
            }

            if (!probe.Contains('%', StringComparison.Ordinal))
            {
                break;
            }

            try
            {
                string decoded = Uri.UnescapeDataString(probe);
                if (string.Equals(decoded, probe, StringComparison.Ordinal))
                {
                    break;
                }
                probe = decoded;
            }
            catch
            {
                errorMessage = "不正なファイル名が指定されました。";
                return false;
            }
        }

        if (ContainsUnsafePathSegment(probe)
            || trimmed.Contains('%', StringComparison.Ordinal)
            || probe.Contains('%', StringComparison.Ordinal)
            || !string.Equals(Path.GetFileName(trimmed), trimmed, StringComparison.Ordinal)
            || !IsAllowedLogFileName(trimmed))
        {
            errorMessage = "不正なファイル名が指定されました。";
            return false;
        }

        string baseFull = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(Path.Combine(baseFull, trimmed));
        string expectedPrefix = baseFull + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "許可されていないパスへのアクセスが拒否されました。";
            return false;
        }

        if (!File.Exists(candidate))
        {
            notFound = true;
            errorMessage = "指定されたログファイルが見つかりません。";
            return false;
        }

        try
        {
            var candidateInfo = new FileInfo(candidate);
            if ((candidateInfo.Attributes & FileAttributes.ReparsePoint) != 0 || candidateInfo.LinkTarget is not null)
            {
                errorMessage = "シンボリックリンクのログファイルはダウンロードできません。";
                return false;
            }
        }
        catch
        {
            errorMessage = "許可されていないパスへのアクセスが拒否されました。";
            return false;
        }

        resolvedFullPath = candidate;
        return true;
    }

    /// <summary>
    /// [ResolveEffectiveLogDirectory] DB 設定値およびホストランタイム情報・テレメトリ設定から実効ログディレクトリ(絶対パス)を解決します。
    /// </summary>
    /// <param name="configuredLogDir">DB 設定または入力上のログディレクトリ文字列(未指定時は null)。</param>
    /// <param name="runtimeInfo">ホスト起動時に解決された既定ログディレクトリ情報。</param>
    /// <param name="telemetry">テレメトリサービス(ホスト情報未注入時のフォールバック用)。</param>
    /// <returns>正規化された絶対ログディレクトリパス。</returns>
    /// <remarks>
    /// 注意点：Windows サービス起動時はカレントディレクトリが <c>System32</c> となるため、<c>Directory.GetCurrentDirectory()</c> は一切使用せず
    /// <see cref="ManagementHostRuntimeInfo.DefaultLogDirectory"/> または <see cref="AppContext.BaseDirectory"/> を基準に解決します。
    /// </remarks>
    public static string ResolveEffectiveLogDirectory(
        string? configuredLogDir,
        ManagementHostRuntimeInfo? runtimeInfo,
        IDashboardTelemetryService? telemetry = null)
    {
        if (runtimeInfo?.HasExplicitLogDirectoryOverride == true && !string.IsNullOrWhiteSpace(runtimeInfo.DefaultLogDirectory))
        {
            return Path.GetFullPath(runtimeInfo.DefaultLogDirectory.Trim());
        }

        string? telemetryDir = telemetry?.GetConfiguredLogDirectory();
        string fallbackLogDir;
        if (!string.IsNullOrWhiteSpace(runtimeInfo?.DefaultLogDirectory))
        {
            fallbackLogDir = Path.GetFullPath(runtimeInfo.DefaultLogDirectory.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(telemetryDir) && Path.IsPathRooted(telemetryDir.Trim()))
        {
            fallbackLogDir = Path.GetFullPath(telemetryDir.Trim());
        }
        else
        {
            fallbackLogDir = Path.GetFullPath("logs", AppContext.BaseDirectory);
        }

        if (string.IsNullOrWhiteSpace(configuredLogDir))
        {
            return fallbackLogDir;
        }

        string trimmed = configuredLogDir.Trim();
        if (string.Equals(trimmed, "logs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "./logs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, @".\logs", StringComparison.OrdinalIgnoreCase))
        {
            return fallbackLogDir;
        }

        if (Path.IsPathRooted(trimmed))
        {
            return Path.GetFullPath(trimmed);
        }

        string parentBase = Path.GetDirectoryName(fallbackLogDir) ?? AppContext.BaseDirectory;
        return Path.GetFullPath(trimmed, parentBase);
    }

    /// <summary>
    /// [ResolveLogDirectoryAsync] DB 設定・ホストランタイム情報・テレメトリ設定からログ出力ディレクトリの絶対パスを決定します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>正規化された絶対ディレクトリパス。</returns>
    private async Task<string> ResolveLogDirectoryAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        string? dbLogDirectory = null;
        SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        if (setting is not null && !string.IsNullOrWhiteSpace(setting.Value))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(setting.Value);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, "logDirectory", StringComparison.OrdinalIgnoreCase)
                            && prop.Value.ValueKind == JsonValueKind.String
                            && !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                        {
                            dbLogDirectory = prop.Value.GetString()!.Trim();
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Fallback to runtime info / telemetry / base directory
            }
        }

        if (!string.IsNullOrWhiteSpace(dbLogDirectory))
        {
            return ResolveEffectiveLogDirectory(dbLogDirectory, runtimeInfo, telemetry);
        }

        return ResolveEffectiveLogDirectory(telemetry?.GetConfiguredLogDirectory(), runtimeInfo, telemetry);
    }

    /// <summary>
    /// [LoadDisplayTimeZoneAsync] 現在の設定 JSON から UI 表示用タイムゾーン識別子を取得します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>正規化されたタイムゾーン識別子。</returns>
    private static async Task<string> LoadDisplayTimeZoneAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        if (setting is not null && !string.IsNullOrWhiteSpace(setting.Value))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(setting.Value);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, "displayTimeZone", StringComparison.OrdinalIgnoreCase)
                            && prop.Value.ValueKind == JsonValueKind.String)
                        {
                            return DisplayTimeZoneHelper.Normalize(prop.Value.GetString());
                        }
                    }
                }
            }
            catch
            {
                // Use auto timezone if settings JSON is unreadable
            }
        }

        return DisplayTimeZoneHelper.Auto;
    }

    /// <summary>
    /// [TryParseDateBoundary] 日付(YYYY-MM-DD)または ISO 8601 日時文字列を UTC 境界時刻へ変換します。
    /// </summary>
    /// <param name="raw">入力文字列。</param>
    /// <param name="displayTimeZone">YYYY-MM-DD 解釈時に使用するタイムゾーン識別子。</param>
    /// <param name="isEndBoundary">終了境界(23:59:59.9999999)として解釈する場合は true。</param>
    /// <param name="utcResult">変換後の UTC 日時。</param>
    /// <param name="errorMessage">失敗時のエラーメッセージ。</param>
    /// <returns>有効または未指定の場合は true。</returns>
    private static bool TryParseDateBoundary(
        string? raw,
        string displayTimeZone,
        bool isEndBoundary,
        out DateTimeOffset? utcResult,
        out string? errorMessage)
    {
        utcResult = null;
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        string trimmed = raw.Trim();
        if (DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly dateOnly))
        {
            TimeZoneInfo tz = DisplayTimeZoneHelper.ResolveTimeZone(displayTimeZone);
            DateTime localWallClock = isEndBoundary
                ? dateOnly.ToDateTime(new TimeOnly(23, 59, 59, 999).Add(TimeSpan.FromTicks(9_999)))
                : dateOnly.ToDateTime(TimeOnly.MinValue);

            TimeSpan offset = tz.GetUtcOffset(localWallClock);
            utcResult = new DateTimeOffset(localWallClock, offset).ToUniversalTime();
            return true;
        }

        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset dto))
        {
            utcResult = dto.ToUniversalTime();
            return true;
        }

        errorMessage = isEndBoundary
            ? "終了日の形式が正しくありません。YYYY-MM-DD または ISO 8601 形式で指定してください。"
            : "開始日の形式が正しくありません。YYYY-MM-DD または ISO 8601 形式で指定してください。";
        return false;
    }

    /// <summary>
    /// [IsAllowedLogFileName] ログファイルとして一覧表示・ダウンロードを許可する拡張子かどうかを判定します。
    /// </summary>
    /// <param name="fileName">判定対象のファイル名。</param>
    /// <returns>.log または .gz(.tmp 除く)の場合は true。</returns>
    private static bool IsAllowedLogFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// [ContainsUnsafePathSegment] パストラバーサルや制御文字等の危険なパス文字列を含むかどうかを判定します。
    /// </summary>
    /// <param name="value">検査対象の文字列。</param>
    /// <returns>危険な文字列を含む場合は true。</returns>
    private static bool ContainsUnsafePathSegment(string value) =>
        value.Contains('/')
        || value.Contains('\\')
        || value.Contains("..")
        || value.Contains(':')
        || value.IndexOf('\0') >= 0
        || value.Any(char.IsControl);

    /// <summary>
    /// [ClassifyLogCategory] ファイル名からアクセスログまたはシステムログの種別を判定します。
    /// </summary>
    /// <param name="fileName">ログファイル名。</param>
    /// <returns>英語種別キーと日本語表示名のタプル。</returns>
    private static (string Category, string CategoryDisplay) ClassifyLogCategory(string fileName)
    {
        if (fileName.StartsWith("jinraiftpd-access-", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("access-", StringComparison.OrdinalIgnoreCase))
        {
            return ("Access", "アクセス");
        }

        return ("System", "システム");
    }

    /// <summary>
    /// [EscapeCsvCell] RFC 4180 に準拠して CSV セル文字列をエスケープします。
    /// </summary>
    /// <param name="value">元の文字列。</param>
    /// <returns>必要に応じてダブルクォートで囲まれた CSV セル文字列。</returns>
    private static string EscapeCsvCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    /// <summary>
    /// [BoundedReadStream] ストリームの最大読み取りバイト数を強制し、Zip Bomb や巨大ファイルの無制限展開を防止します。
    /// </summary>
    private sealed class BoundedReadStream(Stream inner, long maxBytes) : Stream
    {
        private long _bytesRead;

        /// <summary>読み取り上限バイト数を超過し、未読データが残っていた場合に true を返します。</summary>
        public bool LimitExceeded { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _bytesRead;
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>
        /// [Read] 上限バイト数の範囲内で基になるストリームからデータを読み込みます。
        /// </summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count == 0 || LimitExceeded)
            {
                return 0;
            }

            long remaining = maxBytes - _bytesRead;
            if (remaining <= 0)
            {
                byte[] probe = new byte[1];
                if (inner.Read(probe, 0, 1) > 0)
                {
                    LimitExceeded = true;
                }
                return 0;
            }

            int allowed = (int)Math.Min(count, remaining);
            int read = inner.Read(buffer, offset, allowed);
            _bytesRead += read;
            return read;
        }

        /// <summary>
        /// [ReadAsync] 上限バイト数の範囲内で基になるストリームから非同期にデータを読み込みます。
        /// </summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0 || LimitExceeded)
            {
                return 0;
            }

            long remaining = maxBytes - _bytesRead;
            if (remaining <= 0)
            {
                byte[] probe = new byte[1];
                if (await inner.ReadAsync(probe.AsMemory(0, 1), cancellationToken) > 0)
                {
                    LimitExceeded = true;
                }
                return 0;
            }

            int allowed = (int)Math.Min(buffer.Length, remaining);
            int read = await inner.ReadAsync(buffer[..allowed], cancellationToken);
            _bytesRead += read;
            return read;
        }
    }
}
