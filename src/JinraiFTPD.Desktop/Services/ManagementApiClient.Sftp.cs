// ============================================================================
// ファイル名 : ManagementApiClient.Sftp.cs
// 機能概要   : SFTP SSH ホスト鍵管理および FTP ユーザー別 SSH 公開鍵 CRUD API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-30
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（SFTP SSH ホスト鍵・ユーザー別 SSH 公開鍵領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetSshHostKeysAsync] アクティブな SSH ホスト鍵一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>SSH ホスト鍵の公開情報一覧。</returns>
    public async Task<IReadOnlyList<DesktopSshHostKey>> GetSshHostKeysAsync(CancellationToken ct = default) =>
        await SendJsonAsync<List<DesktopSshHostKey>>(
            HttpMethod.Get,
            "/api/v1/sftp/host-keys",
            ct: ct) ?? [];

    /// <summary>
    /// [RotateSshHostKeyAsync] SSH ホスト鍵をローテーションし、新しく有効化された鍵情報を返します（SuperAdmin 専用）。
    /// </summary>
    /// <param name="algorithm">再生成するアルゴリズム（省略時は <c>ssh-ed25519</c>）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>ローテーション後の SSH ホスト鍵情報。失敗時は <see langword="null"/>。</returns>
    public Task<DesktopSshHostKey?> RotateSshHostKeyAsync(string? algorithm = null, CancellationToken ct = default) =>
        SendJsonAsync<DesktopSshHostKey>(
            HttpMethod.Post,
            "/api/v1/sftp/host-keys/rotate",
            new { algorithm = string.IsNullOrWhiteSpace(algorithm) ? "ssh-ed25519" : algorithm.Trim() },
            ct: ct);

    /// <summary>
    /// [GetFtpUserSshKeysAsync] 指定 FTP ユーザーに登録されている SSH 公開鍵一覧を取得します。
    /// </summary>
    /// <param name="userId">FTP ユーザー ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>SSH 公開鍵一覧。</returns>
    public async Task<IReadOnlyList<DesktopFtpUserSshKey>> GetFtpUserSshKeysAsync(Guid userId, CancellationToken ct = default) =>
        await SendJsonAsync<List<DesktopFtpUserSshKey>>(
            HttpMethod.Get,
            $"/api/v1/ftp-users/{userId:D}/ssh-keys",
            ct: ct) ?? [];

    /// <summary>
    /// [AddFtpUserSshKeyAsync] 指定 FTP ユーザーへ新しい OpenSSH 形式の公開鍵を登録します。
    /// </summary>
    /// <param name="userId">FTP ユーザー ID。</param>
    /// <param name="label">任意の表示ラベル。</param>
    /// <param name="publicKeyOpenSsh">OpenSSH 1 行形式の公開鍵。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>登録された SSH 公開鍵情報。失敗時は <see langword="null"/>。</returns>
    public Task<DesktopFtpUserSshKey?> AddFtpUserSshKeyAsync(
        Guid userId,
        string? label,
        string publicKeyOpenSsh,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopFtpUserSshKey>(
            HttpMethod.Post,
            $"/api/v1/ftp-users/{userId:D}/ssh-keys",
            new
            {
                label = string.IsNullOrWhiteSpace(label) ? null : label.Trim(),
                publicKeyOpenSsh,
            },
            ct: ct);

    /// <summary>
    /// [DeleteFtpUserSshKeyAsync] 指定 FTP ユーザーから SSH 公開鍵を削除します。
    /// </summary>
    /// <param name="userId">FTP ユーザー ID。</param>
    /// <param name="keyId">削除対象の SSH 公開鍵 ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>削除成功時は <see langword="true"/>。</returns>
    public Task<bool> DeleteFtpUserSshKeyAsync(Guid userId, Guid keyId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/ftp-users/{userId:D}/ssh-keys/{keyId:D}",
            ct: ct);
}

