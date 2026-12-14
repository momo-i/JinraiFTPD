// ============================================================================
// ファイル名 : InputSanitizer.cs
// 機能概要   : 管理 API 入力値に対する制御文字検査・トリム整形・POSIX 仮想パス検証ユーティリティ
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Management.Api.Validation;

/// <summary>
/// [InputSanitizer] ユーザー入力文字列のサニタイズおよび仮想パス形式検証を提供する静的クラスです。
/// </summary>
public static class InputSanitizer
{
    /// <summary>
    /// [ContainsControlCharacters] 指定された文字列に ASCII 制御文字（0x00〜0x1F または 0x7F）が含まれているかを判定します。
    /// </summary>
    /// <param name="value">検査対象の文字列（null 可）。</param>
    /// <returns>制御文字を含む場合は true、null・空文字または制御文字を含まない場合は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static bool ContainsControlCharacters(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c <= 0x1F || c == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [TrimText] 文字列の前後の空白を除去して返します。null または空白のみの場合は空文字列を返します。
    /// </summary>
    /// <param name="value">トリム対象の文字列（null 可）。</param>
    /// <returns>トリム後の文字列、または string.Empty。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static string TrimText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    /// <summary>
    /// [IsValidVirtualPath] 文字列が '/' で始まる有効な POSIX 仮想パスであるかを検証します。
    /// </summary>
    /// <param name="value">検証対象の仮想パス文字列（null 可）。</param>
    /// <returns>有効な仮想パスであれば true、空白・制御文字・バックスラッシュ・'.' や '..' セグメントを含む場合は false。</returns>
    /// <remarks>
    /// 注意点：パストラバーサル防止のため "." および ".." セグメント、ならびに '\' 文字を禁止しています。
    /// </remarks>
    public static bool IsValidVirtualPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (ContainsControlCharacters(trimmed) || !trimmed.StartsWith('/'))
        {
            return false;
        }

        if (trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        foreach (string segment in trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }
}

