// ============================================================================
// ファイル名 : AdminPasswordPolicy.cs
// 機能概要   : 管理者アカウント作成・パスワード変更で共通使用するパスワードポリシー検証およびロール日本語表記ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Core;

/// <summary>
/// [AdminPasswordPolicy] 管理者アカウントのパスワード要件（長さ・文字種・空白・ユーザー名一致禁止）を検証します。
/// </summary>
public static class AdminPasswordPolicy
{
    /// <summary>管理者パスワードの最小文字数（12 文字）。</summary>
    public const int MinLength = 12;

    /// <summary>管理者パスワードの最大文字数（128 文字）。</summary>
    public const int MaxLength = 128;

    /// <summary>画面上に事前表示するパスワードポリシーの要約メッセージです。</summary>
    public const string PolicySummaryText =
        "パスワード要件: 12 文字以上、英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。空白文字やユーザー名と同じ文字列は使用できません。";

    /// <summary>
    /// [CountCharacterClasses] パスワードに含まれる文字種（英大文字・英小文字・数字・記号）の種類数を数えます。
    /// </summary>
    /// <param name="password">検証対象のパスワード文字列。</param>
    /// <returns>含まれている文字種の数（0 〜 4）。</returns>
    public static int CountCharacterClasses(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return 0;
        }

        bool hasUpper = false;
        bool hasLower = false;
        bool hasDigit = false;
        bool hasSymbol = false;

        foreach (char c in password)
        {
            if (c is >= 'A' and <= 'Z')
            {
                hasUpper = true;
            }
            else if (c is >= 'a' and <= 'z')
            {
                hasLower = true;
            }
            else if (c is >= '0' and <= '9')
            {
                hasDigit = true;
            }
            else if (!char.IsWhiteSpace(c))
            {
                hasSymbol = true;
            }
        }

        int classes = 0;
        if (hasUpper) classes++;
        if (hasLower) classes++;
        if (hasDigit) classes++;
        if (hasSymbol) classes++;
        return classes;
    }

    /// <summary>
    /// [Validate] 管理者パスワードが全ポリシー要件を満たしているかを検証し、違反理由の日本語メッセージ一覧を返します。
    /// </summary>
    /// <param name="password">検証対象のパスワード文字列。</param>
    /// <param name="username">対象管理者のユーザー名（同一文字列の禁止判定に使用）。</param>
    /// <returns>違反メッセージ一覧。すべて適合する場合は空のリストを返します。</returns>
    public static IReadOnlyList<string> Validate(string? password, string? username)
    {
        if (string.IsNullOrEmpty(password))
        {
            return ["パスワードを入力してください。"];
        }

        var errors = new List<string>();
        if (ContainsControlCharacter(password))
        {
            errors.Add("パスワードに制御文字は使用できません。");
        }

        if (password.Any(char.IsWhiteSpace))
        {
            errors.Add("パスワードに空白文字は使用できません。");
        }

        if (password.Length < MinLength)
        {
            errors.Add("パスワードは 12 文字以上で入力してください。");
        }
        else if (password.Length > MaxLength)
        {
            errors.Add("パスワードは 128 文字以内で入力してください。");
        }

        if (CountCharacterClasses(password) < 3)
        {
            errors.Add("パスワードには英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。");
        }

        if (!string.IsNullOrWhiteSpace(username) &&
            string.Equals(password, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("パスワードにユーザー名と同じ文字列は設定できません。");
        }

        return errors;
    }

    /// <summary>
    /// [ContainsControlCharacter] 文字列内に ASCII 制御文字（0x00..0x1F, 0x7F）が含まれているかを判定します。
    /// </summary>
    /// <param name="text">判定対象の文字列。</param>
    /// <returns>制御文字を含む場合は <see langword="true"/>。</returns>
    private static bool ContainsControlCharacter(string text)
    {
        foreach (char c in text)
        {
            if ((c >= '\x00' && c <= '\x1F') || c == '\x7F')
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// [AdminRoleHelper] 管理者ロール識別子（SuperAdmin / Operator / Auditor）の検証および日本語表示名変換を行います。
/// </summary>
public static class AdminRoleHelper
{
    /// <summary>
    /// [ToDisplayName] 内部ロール識別子を画面表示用の日本語ロール名へ変換します。
    /// </summary>
    /// <param name="role">内部ロール識別子（SuperAdmin / Operator / Auditor）。</param>
    /// <returns>日本語ロール表示名。</returns>
    public static string ToDisplayName(string? role)
    {
        string normalized = (role ?? string.Empty).Trim();
        if (string.Equals(normalized, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
        {
            return "最高管理者";
        }

        if (string.Equals(normalized, "Operator", StringComparison.OrdinalIgnoreCase))
        {
            return "運用管理者";
        }

        if (string.Equals(normalized, "Auditor", StringComparison.OrdinalIgnoreCase))
        {
            return "監査閲覧者";
        }

        return normalized;
    }

    /// <summary>
    /// [IsValidRole] 内部ロール識別子が定義済みロールのいずれかであるかを判定します。
    /// </summary>
    /// <param name="role">検証対象のロール文字列。</param>
    /// <returns>定義済みロールに一致する場合は <see langword="true"/>。</returns>
    public static bool IsValidRole(string? role) =>
        (role ?? string.Empty).Trim() is "SuperAdmin" or "Operator" or "Auditor";
}

