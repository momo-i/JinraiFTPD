// ============================================================================
// ファイル名 : SmbShareModels.cs
// 機能概要   : Windows サービス (SYSTEM / Session 0) 向け SMB/UNC ネットワーク共有定義モデル・UNC 正規化・Win32 エラー日本語化ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-30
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
/// [SmbCredentialProfileRecord] 複数の SMB 共有から再利用できる共通資格情報プロファイルの永続化レコードです。
/// </summary>
/// <param name="Id">プロファイルの一意識別子（GUID "D" 形式文字列）。</param>
/// <param name="Name">プロファイル表示名（一意・必須）。</param>
/// <param name="Username">認証ユーザー名（必須・<c>DOMAIN\user</c> または <c>user</c>）。</param>
/// <param name="PasswordEncrypted">AES-256-GCM で暗号化保存されたパスワード（未設定時は null または空文字）。</param>
/// <param name="Memo">任意の説明メモ。</param>
/// <param name="CreatedAtUtc">作成日時（UTC）。</param>
/// <param name="UpdatedAtUtc">最終更新日時（UTC）。</param>
public sealed record SmbCredentialProfileRecord(
    string Id,
    string Name,
    string Username,
    string? PasswordEncrypted,
    string? Memo = null,
    DateTimeOffset CreatedAtUtc = default,
    DateTimeOffset UpdatedAtUtc = default);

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
/// <param name="CredentialProfileId">参照する共通 SMB 資格情報プロファイル ID（任意、指定時は個別資格情報より優先）。</param>
/// <param name="VirtualDriveLetter">JinraiFTPD 内部の仮想ドライブレター（任意、正規化形式 <c>"E:"</c>）。</param>
public sealed record SmbShareConnectionRecord(
    Guid Id,
    string DisplayName,
    string UncPath,
    string? Username,
    string? PasswordEncrypted,
    bool Enabled = true,
    bool AutoConnectOnStartup = true,
    DateTimeOffset CreatedAtUtc = default,
    DateTimeOffset UpdatedAtUtc = default,
    string? CredentialProfileId = null,
    string? VirtualDriveLetter = null);

/// <summary>
/// [SmbShareStorageDocument] <c>settings</c> テーブルの <see cref="SmbShareSettingKeys.Config"/> に保存されるルート JSON ドキュメントです。
/// </summary>
/// <param name="Shares">登録済み SMB ネットワーク共有定義の一覧。</param>
/// <param name="CredentialProfiles">登録済み SMB 共通資格情報プロファイルの一覧（旧形式互換のため null 許容）。</param>
public sealed record SmbShareStorageDocument(
    IReadOnlyList<SmbShareConnectionRecord> Shares,
    IReadOnlyList<SmbCredentialProfileRecord>? CredentialProfiles = null)
{
    /// <summary>空のドキュメントインスタンス。</summary>
    public static SmbShareStorageDocument Empty { get; } = new([], []);
}

/// <summary>
/// [SmbVirtualDriveResolutionResult] 仮想ドライブレターから内部 UNC パスへの透過変換結果を表します。
/// </summary>
/// <param name="IsVirtualDrivePath">入力が仮想ドライブ（または無効・削除済み仮想ドライブ）として解釈された場合は true。</param>
/// <param name="Succeeded">安全に解決完了した場合は true。</param>
/// <param name="ResolvedPath">解決後の実効パス（仮想ドライブ一致時は正規化済み UNC パス、非仮想ドライブ時は元パス）。</param>
/// <param name="DisplayPath">ユーザー向けの仮想ドライブ表記パス（仮想ドライブ時のみ設定）。</param>
/// <param name="VirtualDriveLetter">正規化済み仮想ドライブレター（例: <c>"E:"</c>）。</param>
/// <param name="ShareId">対応する SMB 共有 ID（存在する場合）。</param>
/// <param name="ShareUncRoot">対応する SMB 共有のベース UNC パス（例: <c>\\server\share</c>）。</param>
/// <param name="ErrorMessage">解決失敗時の日本語エラーメッセージ。</param>
public sealed record SmbVirtualDriveResolutionResult(
    bool IsVirtualDrivePath,
    bool Succeeded,
    string ResolvedPath,
    string? DisplayPath = null,
    string? VirtualDriveLetter = null,
    Guid? ShareId = null,
    string? ShareUncRoot = null,
    string? ErrorMessage = null);

/// <summary>
/// [ISmbVirtualDrivePathResolver] JinraiFTPD 内部の仮想ドライブレター（<c>A:</c>〜<c>Z:</c>）を登録済み SMB 共有の UNC パスへ透過解決する契約です。
/// </summary>
public interface ISmbVirtualDrivePathResolver
{
    /// <summary>
    /// [ResolvePath] 入力パスが仮想ドライブ表記であれば UNC パスへ安全に展開し、非仮想ドライブであればそのまま通過させます。
    /// </summary>
    /// <param name="inputPath">解決対象のパス（例: <c>E:\opt\data</c>、<c>e:/certs/fullchain.pem</c>、<c>\\server\share\a</c> 等）。</param>
    /// <returns>変換結果およびエラー情報を格納した <see cref="SmbVirtualDriveResolutionResult"/>。</returns>
    SmbVirtualDriveResolutionResult ResolvePath(string? inputPath);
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

    /// <summary>資格情報プロファイル名として許可する最大文字数。</summary>
    public const int MaxCredentialProfileNameLength = 128;

    /// <summary>資格情報プロファイルメモとして許可する最大文字数。</summary>
    public const int MaxCredentialProfileMemoLength = 500;

    private static readonly char[] InvalidSegmentChars = ['<', '>', '"', '|', '?', '*', ':'];

    /// <summary>
    /// [TryNormalizeVirtualDriveLetter] 仮想ドライブレター入力（<c>E</c> / <c>e:</c> 等）を検証し、大文字 <c>E:</c> 形式へ正規化します。
    /// </summary>
    /// <param name="raw">入力文字列（空文字または null の場合は未割り当てとして成功）。</param>
    /// <param name="normalized">正規化後のドライブレター（未割り当て時は null）。</param>
    /// <param name="error">不正形式時の日本語エラーメッセージ。</param>
    /// <returns>有効または未指定の場合は true。</returns>
    public static bool TryNormalizeVirtualDriveLetter(string? raw, out string? normalized, out string? error)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = null;
            error = null;
            return true;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            trimmed = trimmed[..1];
        }

        if (trimmed.Length != 1 || !char.IsAsciiLetter(trimmed[0]))
        {
            normalized = null;
            error = "仮想ドライブレターは A〜Z の単一英字 (例: E または E:) で指定してください。";
            return false;
        }

        normalized = $"{char.ToUpperInvariant(trimmed[0])}:";
        error = null;
        return true;
    }

    /// <summary>
    /// [IsDriveLetterPath] 文字列がドライブレター形式（<c>E:</c> / <c>E:\...</c> / <c>e:/...</c>）で始まるかを判定します。
    /// </summary>
    /// <param name="path">判定対象のパス文字列。</param>
    /// <returns>ドライブレター形式で始まる場合は true。</returns>
    public static bool IsDriveLetterPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path.Trim();
        if (trimmed.Length < 2 || !char.IsAsciiLetter(trimmed[0]) || trimmed[1] != ':')
        {
            return false;
        }

        return trimmed.Length == 2 || trimmed[2] is '\\' or '/';
    }

    /// <summary>
    /// [TryParseDriveLetterPath] ドライブレターパスをドライブ部分（<c>E:</c>）と相対パス部分へ分解検証します。
    /// </summary>
    /// <param name="path">解析対象のパス。</param>
    /// <param name="driveLetter">正規化済み大文字ドライブレター（例: <c>E:</c>）。</param>
    /// <param name="remainder">ドライブルート直下からの相対パス部分（区切り文字 <c>\</c> 統一・先頭末尾除去前）。</param>
    /// <param name="error">不正形式時の日本語エラーメッセージ。</param>
    /// <returns>有効なドライブレター形式であれば true。</returns>
    public static bool TryParseDriveLetterPath(
        string? path,
        out string driveLetter,
        out string remainder,
        out string? error)
    {
        driveLetter = string.Empty;
        remainder = string.Empty;

        if (string.IsNullOrWhiteSpace(path))
        {
            error = "パスが指定されていません。";
            return false;
        }

        string trimmed = path.Trim();
        if (trimmed.Any(char.IsControl))
        {
            error = "パスに制御文字を含めることはできません。";
            return false;
        }

        if (trimmed.Length < 2 || !char.IsAsciiLetter(trimmed[0]) || trimmed[1] != ':')
        {
            error = "ドライブレター形式ではありません。";
            return false;
        }

        if (trimmed.Length > 2 && trimmed[2] is not ('\\' or '/'))
        {
            error = $"ドライブ相対パス '{trimmed}' は指定できません。'{char.ToUpperInvariant(trimmed[0])}:\\' の形式で指定してください。";
            return false;
        }

        driveLetter = $"{char.ToUpperInvariant(trimmed[0])}:";
        remainder = trimmed.Length <= 3 ? string.Empty : trimmed[3..].Replace('/', '\\');
        error = null;
        return true;
    }

    /// <summary>
    /// [TryCombineShareAndRelativePath] 仮想ドライブのベース UNC パスと相対パスを厳密に結合し、パストラバーサルを拒否します。
    /// </summary>
    /// <param name="shareUncPath">登録済み SMB 共有の正規化済み UNC パス。</param>
    /// <param name="remainder">仮想ドライブルートからの相対パス部分。</param>
    /// <param name="resolvedUnc">結合・検証後の正規化済み UNC パス。</param>
    /// <param name="normalizedDisplayRelative">表示用の正規化済み相対パス（空文字または <c>a\b</c>）。</param>
    /// <param name="error">検証失敗時の日本語エラーメッセージ。</param>
    /// <returns>安全に結合できた場合は true。</returns>
    public static bool TryCombineShareAndRelativePath(
        string shareUncPath,
        string? remainder,
        out string resolvedUnc,
        out string normalizedDisplayRelative,
        out string? error)
    {
        resolvedUnc = string.Empty;
        normalizedDisplayRelative = string.Empty;

        if (!TryNormalizeUncPath(shareUncPath, out string normalizedBase, out string? baseErr))
        {
            error = baseErr ?? "仮想ドライブの参照先 UNC パスが不正です。";
            return false;
        }

        string rel = (remainder ?? string.Empty).Replace('/', '\\');
        if (rel.Any(char.IsControl))
        {
            error = "パスに制御文字を含めることはできません。";
            return false;
        }

        string[] rawSegments = rel.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var cleanSegments = new List<string>(rawSegments.Length);
        foreach (string seg in rawSegments)
        {
            if (seg == "." || seg == "..")
            {
                error = "仮想ドライブパスに '.' または '..' による相対指定・親ディレクトリ参照は含められません。";
                return false;
            }

            if (seg.IndexOfAny(InvalidSegmentChars) >= 0)
            {
                error = "パスに使用できない文字 (< > \" | ? * :) が含まれています。";
                return false;
            }

            cleanSegments.Add(seg);
        }

        normalizedDisplayRelative = string.Join('\\', cleanSegments);
        string candidateUnc = cleanSegments.Count == 0
            ? normalizedBase
            : $@"{normalizedBase}\{normalizedDisplayRelative}";

        if (!candidateUnc.Equals(normalizedBase, StringComparison.OrdinalIgnoreCase)
            && !candidateUnc.StartsWith(normalizedBase + "\\", StringComparison.OrdinalIgnoreCase))
        {
            error = "解決後のパスが仮想ドライブの共有ルート外を指しているため拒否しました。";
            return false;
        }

        if (candidateUnc.Length > MaxUncPathLength)
        {
            error = $"解決後の UNC パスが最大長 ({MaxUncPathLength} 文字) を超えています。";
            return false;
        }

        resolvedUnc = candidateUnc;
        error = null;
        return true;
    }

    /// <summary>
    /// [FormatVirtualDriveDisplayPath] 仮想ドライブレターと相対パスから表示用パス（<c>E:\</c> または <c>E:\opt\data</c>）を生成します。
    /// </summary>
    /// <param name="driveLetter">正規化済み仮想ドライブレター（例: <c>E:</c>）。</param>
    /// <param name="relativePath">正規化済み相対パス（空文字または <c>opt\data</c>）。</param>
    /// <returns>表示用の仮想ドライブパス。</returns>
    public static string FormatVirtualDriveDisplayPath(string driveLetter, string? relativePath)
    {
        string letter = driveLetter.Trim().TrimEnd('\\');
        string rel = (relativePath ?? string.Empty).Replace('/', '\\').Trim('\\');
        return string.IsNullOrEmpty(rel) ? $@"{letter}\" : $@"{letter}\{rel}";
    }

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
