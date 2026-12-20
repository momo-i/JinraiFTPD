// ============================================================================
// ファイル名 : DeterministicExternalUserId.cs
// 機能概要   : 外部認証プロバイダ ID と外部識別子から決定論的な RFC 4122 UUID を導出するヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Security.Cryptography;
using System.Text;

namespace JinraiFTPD.Host.Auth;

/// <summary>
/// [DeterministicExternalUserId] 外部ユーザーの <c>ProviderId</c> と <c>ExternalSubjectId</c> から安定した <see cref="Guid"/> を生成します。
/// </summary>
/// <remarks>
/// 注意点：DB の <c>FtpUsers</c> テーブルへ行を増殖させずに、再ログイン時も同一のセッション・ACL・監査用ユーザー ID を維持するために使用します。
/// </remarks>
internal static class DeterministicExternalUserId
{
    private const string NamespacePrefix = "jinraiftpd:ext-user:v1";

    /// <summary>
    /// [Create] 正規化されたプロバイダ ID と外部サブジェクト ID から SHA-256 ベースの決定論的 RFC 4122 互換 UUID を生成します。
    /// </summary>
    /// <param name="providerId">外部認証プロバイダ識別子。</param>
    /// <param name="externalSubjectId">外部ディレクトリ上の不変識別子（DN や objectGUID 等）。</param>
    /// <returns>バージョン 5 ビットおよび RFC 4122 バリアントビットを設定した決定論的 <see cref="Guid"/>。</returns>
    /// <exception cref="ArgumentException"><paramref name="providerId"/> または <paramref name="externalSubjectId"/> が空白の場合に送出されます。</exception>
    public static Guid Create(string providerId, string externalSubjectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalSubjectId);

        string canonical = $"{NamespacePrefix}\0{providerId.Trim().ToLowerInvariant()}\0{externalSubjectId.Trim().ToLowerInvariant()}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        Span<byte> guidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guidBytes);

        // RFC 4122 version 5 (name-based) and variant 10xx
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);

        return new Guid(guidBytes, bigEndian: true);
    }
}

