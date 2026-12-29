// ============================================================================
// ファイル名 : ManagementResourceEndpoints.HolidayCalendar.cs
// 機能概要   : 日本の祝日カレンダー設定・内閣府 CSV 取り込み/取得・年間プレビュー管理 API エンドポイント
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Text;
using System.Text.Json;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

public static partial class ManagementResourceEndpoints
{
    private static readonly JsonSerializerOptions HolidayRequestJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [MapHolidayCalendarEndpoints] 祝日カレンダー管理 API エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapHolidayCalendarEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/settings/holiday-calendar", (
            HttpContext http,
            HolidayCalendarService holidayService) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(holidayService.GetSummary());
        });

        group.MapPut("/settings/holiday-calendar", async (
            HolidayCalendarUpdateRequest req,
            HolidayCalendarService holidayService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string actorId = GetActorId(http);
            string sourceIp = ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress);
            AdminOperationResult<HolidayCalendarSummaryDto> result =
                await holidayService.UpdateCustomAndExcludedAsync(req, actorId, sourceIp, ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapPost("/settings/holiday-calendar/import-csv", async (
            HolidayCalendarService holidayService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            (bool ok, byte[] bytes, string sourceLabel, string? readError) =
                await ReadHolidayCsvUploadAsync(http, ct);
            if (!ok)
            {
                return Results.BadRequest(new { error = readError ?? "CSV データの読み込みに失敗しました。" });
            }

            string actorId = GetActorId(http);
            string sourceIp = ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress);
            AdminOperationResult<HolidayCalendarCsvImportResponse> result =
                await holidayService.ImportCsvAsync(
                    bytes,
                    sourceLabel,
                    "HOLIDAY_CALENDAR_CSV_IMPORTED",
                    actorId,
                    sourceIp,
                    ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapPost("/settings/holiday-calendar/fetch-cao", async (
            HolidayCalendarService holidayService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string actorId = GetActorId(http);
            string sourceIp = ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress);
            AdminOperationResult<HolidayCalendarCsvImportResponse> result =
                await holidayService.FetchCabinetOfficeCsvAsync(actorId, sourceIp, ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapDelete("/settings/holiday-calendar/csv", async (
            HolidayCalendarService holidayService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string actorId = GetActorId(http);
            string sourceIp = ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress);
            AdminOperationResult<HolidayCalendarSummaryDto> result =
                await holidayService.ClearCsvAsync(actorId, sourceIp, ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapGet("/settings/holiday-calendar/preview", (
            int? year,
            HttpContext http,
            HolidayCalendarService holidayService,
            TimeProvider timeProvider) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            int targetYear = year ?? timeProvider.GetLocalNow().Year;
            AdminOperationResult<HolidayCalendarPreviewResponse> result = holidayService.GetPreview(targetYear);
            return ToAdminOperationResult(result, Results.Ok);
        });
    }

    /// <summary>
    /// [ReadHolidayCsvUploadAsync] multipart/form-data・JSON・raw CSV のいずれの形式からもサイズ上限付きで CSV バイト列を読み取ります。
    /// </summary>
    /// <param name="http">HTTP コンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成否・バイト列・ソース識別ラベル・エラーメッセージ。</returns>
    private static async Task<(bool Ok, byte[] Bytes, string SourceLabel, string? Error)> ReadHolidayCsvUploadAsync(
        HttpContext http,
        CancellationToken ct)
    {
        if (http.Request.HasFormContentType)
        {
            IFormCollection form = await http.Request.ReadFormAsync(ct);
            IFormFile? file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null)
            {
                return (false, [], string.Empty, "アップロードする CSV ファイルを選択してください。");
            }

            if (file.Length > SyukujitsuCsvParser.MaxCsvBytes)
            {
                return (false, [], string.Empty, $"CSV ファイルサイズが上限 ({SyukujitsuCsvParser.MaxCsvBytes / 1024} KB) を超えています。");
            }

            await using Stream stream = file.OpenReadStream();
            (bool exceeded, byte[] bytes) = await HolidayCalendarService.ReadBoundedBytesAsync(
                stream,
                SyukujitsuCsvParser.MaxCsvBytes,
                ct);
            if (exceeded)
            {
                return (false, [], string.Empty, $"CSV ファイルサイズが上限 ({SyukujitsuCsvParser.MaxCsvBytes / 1024} KB) を超えています。");
            }

            string fileName = string.IsNullOrWhiteSpace(file.FileName) ? "upload.csv" : Path.GetFileName(file.FileName);
            return (true, bytes, $"upload:{fileName}", null);
        }

        string mediaType = http.Request.ContentType ?? string.Empty;
        if (mediaType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            const int maxJsonBytes = SyukujitsuCsvParser.MaxCsvBytes * 2;
            (bool exceeded, byte[] jsonBytes) = await HolidayCalendarService.ReadBoundedBytesAsync(
                http.Request.Body,
                maxJsonBytes,
                ct);
            if (exceeded)
            {
                return (false, [], string.Empty, $"リクエストサイズが上限 ({maxJsonBytes / 1024} KB) を超えています。");
            }

            HolidayCalendarCsvImportRequest? req;
            try
            {
                req = JsonSerializer.Deserialize<HolidayCalendarCsvImportRequest>(jsonBytes, HolidayRequestJsonOpts);
            }
            catch (JsonException)
            {
                return (false, [], string.Empty, "リクエスト JSON の形式が不正です。");
            }

            if (req is null)
            {
                return (false, [], string.Empty, "CSV データが指定されていません。");
            }

            string source = string.IsNullOrWhiteSpace(req.SourceLabel) ? "upload" : req.SourceLabel.Trim();
            if (source.Length > 64)
            {
                source = source[..64];
            }

            if (!string.IsNullOrWhiteSpace(req.CsvBase64))
            {
                try
                {
                    byte[] decoded = Convert.FromBase64String(req.CsvBase64.Trim());
                    return (true, decoded, source, null);
                }
                catch (FormatException)
                {
                    return (false, [], string.Empty, "CSV の Base64 形式が不正です。");
                }
            }

            if (!string.IsNullOrEmpty(req.CsvContent))
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(req.CsvContent);
                return (true, utf8, source, null);
            }

            return (false, [], string.Empty, "CSV データが指定されていません。");
        }

        (bool rawExceeded, byte[] rawBytes) = await HolidayCalendarService.ReadBoundedBytesAsync(
            http.Request.Body,
            SyukujitsuCsvParser.MaxCsvBytes,
            ct);
        if (rawExceeded)
        {
            return (false, [], string.Empty, $"CSV ファイルサイズが上限 ({SyukujitsuCsvParser.MaxCsvBytes / 1024} KB) を超えています。");
        }

        return (true, rawBytes, "upload", null);
    }
}

