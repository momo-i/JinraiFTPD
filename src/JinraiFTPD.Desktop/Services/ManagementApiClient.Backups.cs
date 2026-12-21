// ============================================================================
// ファイル名 : ManagementApiClient.Backups.cs
// 機能概要   : 手動/自動バックアップ・プレビュー・リストア・世代管理 API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（バックアップ・リストア領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [ExportBackupAsync] 指定カテゴリを暗号化バックアップ(.jfbak)としてエクスポートします。
    /// </summary>
    public Task<DesktopBackupExportResult?> ExportBackupAsync(
        string mode,
        IReadOnlyList<string> categories,
        string passphrase,
        string confirmPassphrase,
        CancellationToken ct = default) =>
        SendTextDownloadAsync(
            HttpMethod.Post,
            "/api/v1/backup/export",
            new { mode, categories, passphrase, confirmPassphrase },
            "jinraiftpd-backup.jfbak",
            ct: ct);

    /// <summary>
    /// [PreviewBackupAsync] 選択された .jfbak ファイルとパスフレーズを検証し、プレビュー情報を取得します。
    /// </summary>
    public Task<DesktopBackupPreview?> PreviewBackupAsync(
        string backupFileContent,
        string passphrase,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupPreview>(
            HttpMethod.Post,
            "/api/v1/backup/preview",
            new { backupFileContent, passphrase },
            ct: ct);

    /// <summary>
    /// [RestoreBackupAsync] 選択されたカテゴリのリストアを実行します。
    /// </summary>
    public Task<DesktopBackupRestoreResult?> RestoreBackupAsync(
        string backupFileContent,
        string passphrase,
        string mode,
        IReadOnlyList<string> categories,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupRestoreResult>(
            HttpMethod.Post,
            "/api/v1/backup/restore",
            new { backupFileContent, passphrase, mode, categories },
            ct: ct);

    /// <summary>
    /// [GetAutoBackupSettingsAsync] 定期自動バックアップ設定およびドライブ容量状況を取得します。
    /// </summary>
    public Task<DesktopAutoBackupSettings?> GetAutoBackupSettingsAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopAutoBackupSettings>(
            HttpMethod.Get,
            "/api/v1/backup/auto/settings",
            ct: ct);

    /// <summary>
    /// [UpdateAutoBackupSettingsAsync] 定期自動バックアップ設定を保存します。
    /// </summary>
    public Task<DesktopAutoBackupSettings?> UpdateAutoBackupSettingsAsync(
        DesktopAutoBackupSettingsUpdate req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopAutoBackupSettings>(
            HttpMethod.Put,
            "/api/v1/backup/auto/settings",
            req,
            ct: ct);

    /// <summary>
    /// [RunAutoBackupNowAsync] 現在の定期バックアップ設定で即時バックアップを実行します。
    /// </summary>
    public Task<DesktopAutoBackupRunResult?> RunAutoBackupNowAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopAutoBackupRunResult>(
            HttpMethod.Post,
            "/api/v1/backup/auto/run",
            ct: ct);

    /// <summary>
    /// [GetBackupFilesAsync] サーバー内バックアップ一覧を指定ページ・件数で取得します。
    /// </summary>
    public Task<DesktopBackupFileList?> GetBackupFilesAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupFileList>(
            HttpMethod.Get,
            $"/api/v1/backup/files?page={Math.Max(1, page)}&pageSize={Math.Clamp(pageSize, 1, 100)}",
            ct: ct);

    /// <summary>
    /// [PruneBackupFilesAsync] 指定日数より古いサーバー内バックアップを手動一括削除します。
    /// </summary>
    public Task<DesktopBackupFilesPruneResult?> PruneBackupFilesAsync(
        int olderThanDays,
        bool keepAtLeastOne,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupFilesPruneResult>(
            HttpMethod.Post,
            "/api/v1/backup/files/prune",
            new { olderThanDays, keepAtLeastOne },
            ct: ct);

    /// <summary>
    /// [DownloadServerBackupFileAsync] サーバー内バックアップファイルの UTF-8 本文をダウンロードします。
    /// </summary>
    public Task<DesktopBackupExportResult?> DownloadServerBackupFileAsync(
        string fileName,
        CancellationToken ct = default) =>
        SendTextDownloadAsync(
            HttpMethod.Get,
            $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}/download",
            requestBody: null,
            defaultFileName: fileName,
            ct: ct);

    /// <summary>
    /// [DeleteServerBackupFileAsync] サーバー内バックアップファイルを個別削除します。
    /// </summary>
    public Task<DesktopBackupFileDeleteResult?> DeleteServerBackupFileAsync(
        string fileName,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupFileDeleteResult>(
            HttpMethod.Delete,
            $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}",
            ct: ct);

    /// <summary>
    /// [PreviewServerBackupFileAsync] サーバー内バックアップファイルをプレビューします。
    /// </summary>
    public Task<DesktopBackupPreview?> PreviewServerBackupFileAsync(
        string fileName,
        string? passphrase,
        bool useStoredPassphrase,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupPreview>(
            HttpMethod.Post,
            $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}/preview",
            new { passphrase, useStoredPassphrase },
            ct: ct);

    /// <summary>
    /// [RestoreServerBackupFileAsync] サーバー内バックアップファイルからリストアを実行します。
    /// </summary>
    public Task<DesktopBackupRestoreResult?> RestoreServerBackupFileAsync(
        string fileName,
        string? passphrase,
        bool useStoredPassphrase,
        string mode,
        IReadOnlyList<string> categories,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopBackupRestoreResult>(
            HttpMethod.Post,
            $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}/restore",
            new { passphrase, useStoredPassphrase, mode, categories },
            ct: ct);
}

