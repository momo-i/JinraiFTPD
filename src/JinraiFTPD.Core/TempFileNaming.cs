// ============================================================================
// ファイル名 : TempFileNaming.cs
// 機能概要   : アップロード中の一時ファイル名の生成および判定ユーティリティを提供します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Core;

/// <summary>
/// 転送中の一時ファイル（.vftp.part.&lt;transferId&gt;.tmp）の命名規則を扱う静的ヘルパークラス。
/// </summary>
public static class TempFileNaming
{
    public const string Prefix = ".vftp.part.";
    public const string Suffix = ".tmp";

    /// <summary>
    /// [CreateTempFileName] 指定された転送 ID に対応する一時ファイル名を生成します。
    /// </summary>
    /// <param name="transferId">転送を識別する一意の ID 文字列。</param>
    /// <returns>命名規則に従った一時ファイル名。</returns>
    /// <remarks>
    /// 注意点：<paramref name="transferId"/> が null、空文字、または空白のみの場合は <see cref="ArgumentException"/>（または <see cref="ArgumentNullException"/>）を送出します。
    /// </remarks>
    public static string CreateTempFileName(string transferId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transferId);
        return string.Concat(Prefix, transferId, Suffix);
    }

    /// <summary>
    /// [IsTempFileName] 指定されたファイル名が一時ファイルの命名規則に一致するかを判定します。
    /// </summary>
    /// <param name="fileName">判定対象のファイル名。</param>
    /// <returns>一時ファイル名である場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せずに接頭辞および接尾辞を判定します。
    /// </remarks>
    public static bool IsTempFileName(ReadOnlySpan<char> fileName)
    {
        return fileName.Length > Prefix.Length + Suffix.Length
            && fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);
    }
}

