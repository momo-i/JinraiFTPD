// ============================================================================
// ファイル名 : AcmeChallengeStore.cs
// 機能概要   : HTTP-01 チャレンジ検証中の一時トークンおよび鍵認可文字列を保持するスレッドセーフストア
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Collections.Concurrent;

namespace VirtualFTP.Management.Api.Services;

/// <summary>
/// [AcmeChallengeStore] ACME HTTP-01 チャレンジで使用する token → keyAuthorization マッピングを一時保持します。
/// </summary>
public sealed class AcmeChallengeStore
{
    private readonly ConcurrentDictionary<string, string> _tokens = new(StringComparer.Ordinal);

    /// <summary>
    /// [Set] 指定されたチャレンジトークンと鍵認可文字列を登録します。
    /// </summary>
    /// <param name="token">ACME HTTP-01 トークン。</param>
    /// <param name="keyAuthorization">応答すべき鍵認可文字列（<c>{token}.{thumbprint}</c>）。</param>
    public void Set(string token, string keyAuthorization)
    {
        if (!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(keyAuthorization))
        {
            _tokens[token.Trim()] = keyAuthorization;
        }
    }

    /// <summary>
    /// [TryGet] 指定されたトークンに対応する鍵認可文字列を取得します。
    /// </summary>
    /// <param name="token">ACME HTTP-01 トークン。</param>
    /// <param name="keyAuthorization">出力：登録済みの鍵認可文字列。</param>
    /// <returns>該当トークンが現在待機中である場合は <see langword="true"/>。</returns>
    public bool TryGet(string? token, out string keyAuthorization)
    {
        keyAuthorization = string.Empty;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return _tokens.TryGetValue(token.Trim(), out keyAuthorization!);
    }

    /// <summary>
    /// [Remove] 検証完了またはクリーンアップ時にチャレンジトークンを削除します。
    /// </summary>
    /// <param name="token">削除対象の ACME HTTP-01 トークン。</param>
    public void Remove(string? token)
    {
        if (!string.IsNullOrWhiteSpace(token))
        {
            _tokens.TryRemove(token.Trim(), out _);
        }
    }
}

