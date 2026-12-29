// ============================================================================
// ファイル名 : SmbShareModels.cs
// 機能概要   : Windows サービス (SYSTEM / Session 0) 向け SMB/UNC ネットワーク共有定義モデル・UNC 正規化・Win32 エラー日本語化ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [SmbShareSettingKeys] SMB ネットワーク共有定義の <c>settings</c> テーブル格納キーを定義します。
/// </summary>
public static class SmbShareSettingKeys
{
    /// <summary>SMB 共有定義一覧 JSON を格納するキー名。</summary>
    public const string Config = "storage.smb_shares";
}

/// <summary>
/// [SmbShareConnectionRecord] データベースへ永続化する単一 SMB/UNC ネットワーク共有接続定義です。
/// </summary>
/// <param name="Id">共有定義の一意識別子。</param>
/// <param name="DisplayName">管理画面・フォルダ参照で表示する名称。</param>
/// <param name="UncPath">正規化済みの UNC パス（<c>\\server\share</c> または <c>\\server\share\subpath</c>）。</param>
/// <param name="Username">認証ユーザー名（<c>DOMAIN\user</c> または <c>user</c>、未指定時は null）。</param>
/// <param name="PasswordEncrypted">AES-256-GCM で暗号化保存されたパスワード（未設定時は null または空文字）。</param>
/// <param name="Enabled">共有設定を有効にするかどうか。</param>
/// <param name="AutoConnectOnStartup">ホスト起動時に自動接続を試行するかどうか。</param>
/// <param name="CreatedAtUtc">作成日時（UTC）。</param>
/// <param name="UpdatedAtUtc">最終更新日時（UTC）。</param>
public sealed record SmbShareConnectionRecord(
    Guid Id,
    string DisplayName,
    string UncPath,
    string? Username,
    string? PasswordEncrypted,
    bool Enabled = true,
    bool AutoConnectOnStartup = true,
    DateTimeOffset CreatedAtUtc = default,
    DateTimeOffset UpdatedAtUtc = default);

/// <summary>
/// [SmbShareStorageDocument] <c>settings</c> テーブルの <see cref="SmbShareSettingKeys.Config"/> に保存されるルート JSON ドキュメントです。
/// </summary>
/// <param name="Shares">登録済み SMB ネットワーク共有定義の一覧。</param>
public sealed record SmbShareStorageDocument(
    IReadOnlyList<SmbShareConnectionRecord> Shares)
{
    /// <summary>空のドキュメントインスタンス。</summary>
    public static SmbShareStorageDocument Empty { get; } = new([]);
}

/// <summary>
/// [SmbSharePathHelper] Windows UNC パスの検証・正規化・共有ルート抽出および Win32 ネットワークエラーの日本語変換を提供します。
/// </summary>
public static class SmbSharePathHelper
{
    /// <summary>UNC パスとして許可する最大文字数。</summary>
    public const int MaxUncPathLength = 512;

    /// <summary>表示名として許可する最大文字数。</summary>
    public const int MaxDisplayNameLength = 128;

    /// <summary>ユーザー名として許可する最大文字数。</summary>
    public const int MaxUsernameLength = 256;

    /// <summary>パスワードとして許可する最大文字数。</summary>
    public const int MaxPasswordLength = 256;

    private static readonly char[] InvalidSegmentChars = ['<', '>', '"', '|', '?', '*', ':'];

    /// <summary>
    /// [IsUncPath] 文字列が標準 UNC パス形式（<c>\\server\...</c> または <c>//server/...</c>、デバイスパス除く）で始まるかを判定します。
    /// </summary>
    /// <param name="path">判定対象のパス文字列。</param>
    /// <returns>UNC パス形式であれば true。</returns>
    public static bool IsUncPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path.Trim();
        if (trimmed.Length < 3)
        {
            return false;
        }

        bool doubleBackslash = trimmed[0] == '\\' && trimmed[1] == '\\';
        bool doubleSlash = trimmed[0] == '/' && trimmed[1] == '/';
        if (!doubleBackslash && !doubleSlash)
        {
            return false;
        }

        // \\?\ および \\.\ デバイス名前空間は通常 UNC と区別して拒否対象とする
        char third = trimmed[2];
        return third is not ('?' or '.' or '\\' or '/');
    }

    /// <summary>
    /// [TryNormalizeUncPath] 入力文字列を厳密に検証し、正規化済みの UNC パス（<c>\\server\share</c> または <c>\\server\share\subpath</c>）へ変換します。
    /// </summary>
    /// <param name="raw">検証・正規化対象の UNC パス文字列。</param>
    /// <param name="normalized">正規化成功時の UNC パス（末尾スラッシュ除去・バックスラッシュ統一）。</param>
    /// <param name="error">失敗時の日本語エラーメッセージ。</param>
    /// <returns>有効な UNC パスであれば true。</returns>
    public static bool TryNormalizeUncPath(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "UNC パスを入力してください。";
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length > MaxUncPathLength)
        {
            error = $"UNC パスは {MaxUncPathLength} 文字以内で入力してください。";
            return false;
        }

        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
            {
                error = "UNC パスに制御文字を含めることはできません。";
                return false;
            }
        }

        string unified = trimmed.Replace('/', '\\');
        if (unified.StartsWith(@"\\?\", StringComparison.Ordinal)
            || unified.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            error = @"デバイス名前空間パス (\\?\ や \\.\) は指定できません。\\server\share 形式で入力してください。";
            return false;
        }

        if (!unified.StartsWith(@"\\", StringComparison.Ordinal)
            || unified.Length <= 2
            || unified[2] == '\\')
        {
            error = @"UNC パスは \\server\share 形式で入力してください。";
            return false;
        }

        string remainder = unified[2..];
        string[] rawSegments = remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (rawSegments.Length < 2)
        {
            error = @"UNC パスにはサーバー名と共有名の両方を \\server\share 形式で指定してください。";
            return false;
        }

        var cleanSegments = new List<string>(rawSegments.Length);
        for (int i = 0; i < rawSegments.Length; i++)
        {
            string seg = rawSegments[i];
            if (seg == "." || seg == "..")
            {
                error = "UNC パスに '.' または '..' による相対指定を含めることはできません。";
                return false;
            }

            if (seg.IndexOfAny(InvalidSegmentChars) >= 0)
            {
                error = "UNC パスに使用できない文字 (< > \" | ? * :) が含まれています。";
                return false;
            }

            if (i == 0 && (string.IsNullOrWhiteSpace(seg) || seg.EndsWith('.')))
            {
                error = "UNC パスのサーバー名が不正です。";
                return false;
            }

            if (i == 1 && string.IsNullOrWhiteSpace(seg))
            {
                error = "UNC パスの共有名が不正です。";
                return false;
            }

            cleanSegments.Add(seg);
        }

        normalized = @"\\" + string.Join('\\', cleanSegments);
        error = null;
        return true;
    }

    /// <summary>
    /// [ExtractShareRoot] 正規化済み UNC パスから共有ルート部分（<c>\\server\share</c>）を抽出します。
    /// </summary>
    /// <param name="normalizedUncPath">検証・正規化済みの UNC パス。</param>
    /// <returns><c>\\server\share</c> 形式の共有ルート文字列。</returns>
    public static string ExtractShareRoot(string normalizedUncPath)
    {
        if (!TryNormalizeUncPath(normalizedUncPath, out string normalized, out _))
        {
            return normalizedUncPath;
        }

        string[] segments = normalized[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 ? $@"\\{segments[0]}\{segments[1]}" : normalized;
    }

    /// <summary>
    /// [MapWin32NetworkErrorMessage] <c>mpr.dll</c> の Win32 エラーコードを運用者向けの日本語メッセージへ変換します。
    /// </summary>
    /// <param name="win32ErrorCode">Win32 エラーコード。</param>
    /// <returns>日本語の説明メッセージ。</returns>
    public static string MapWin32NetworkErrorMessage(int win32ErrorCode) => win32ErrorCode switch
    {
        0 => "ネットワーク共有へ正常に接続しました。",
        5 => "アクセスが拒否されました (Win32 Error 5): 共有権限および資格情報を確認してください。",
        53 => "ネットワークパスが見つかりません (Win32 Error 53): サーバー名・名前解決・ファイアウォール (TCP 445) を確認してください。",
        67 => "ネットワーク共有名が見つかりません (Win32 Error 67): 共有名が正しいか確認してください。",
        85 => "ローカルデバイス名は既に使用されています (Win32 Error 85)",
        86 => "指定されたネットワークパスワードが正しくありません (Win32 Error 86)",
        1202 => "指定されたネットワーク接続は既に記憶されています (Win32 Error 1202)",
        1203 => "指定されたパスを受理できるネットワークプロバイダが見つかりません (Win32 Error 1203)",
        1219 => "同一サーバーへの別の資格情報による既存接続と競合しています (Win32 Error 1219): 既存接続を切断するか、同一アカウントを指定してください。",
        1222 => "ネットワークが利用できないか起動していません (Win32 Error 1222)",
        1326 => "ユーザー名またはパスワードが正しくありません (Win32 Error 1326): ログオンに失敗しました。",
        2250 => "指定されたネットワーク接続は存在しません (Win32 Error 2250)",
        2401 => "使用中のファイルまたはハンドルが残っているため切断できませんでした (Win32 Error 2401)",
        _ => $"ネットワーク共有の操作に失敗しました (Win32 Error {win32ErrorCode})",
    };
}
