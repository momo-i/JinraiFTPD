// ============================================================================
// ファイル名 : SmbNetworkConnector.cs
// 機能概要   : Windows API (mpr.dll) による Session 0 向け SMB/UNC 資格情報接続・切断・UNC 解決の純 C# P/Invoke ラッパー
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-30
// ============================================================================

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [SmbNativeOperationResult] SMB 共有の接続・切断ネイティブ操作結果です。
/// </summary>
/// <param name="Succeeded">成功した場合は true。</param>
/// <param name="ErrorCode">Win32 エラーコード（成功時は 0、非 Windows 未対応時は null）。</param>
/// <param name="Message">日本語の結果・エラーメッセージ。</param>
public sealed record SmbNativeOperationResult(
    bool Succeeded,
    int? ErrorCode,
    string Message);

/// <summary>
/// [ISmbNetworkConnector] Windows SMB/UNC ネットワーク共有の接続・切断・ドライブ UNC 解決を抽象化します。
/// </summary>
public interface ISmbNetworkConnector
{
    /// <summary>現在の実行環境で SMB ネイティブ接続管理（<c>mpr.dll</c>）がサポートされているかどうか。</summary>
    bool IsSupported { get; }

    /// <summary>
    /// [Connect] 指定された共有ルート（<c>\\server\share</c>）へドライブ文字なしの UNC 接続を確立します。
    /// </summary>
    /// <param name="shareRootUnc">共有ルート UNC パス。</param>
    /// <param name="username">ユーザー名（任意）。</param>
    /// <param name="password">パスワード（任意）。</param>
    /// <returns>操作結果。</returns>
    SmbNativeOperationResult Connect(string shareRootUnc, string? username, string? password);

    /// <summary>
    /// [Disconnect] 指定された共有ルート（<c>\\server\share</c>）の UNC 接続を解除します。
    /// </summary>
    /// <param name="shareRootUnc">共有ルート UNC パス。</param>
    /// <param name="force">使用中ハンドルがあっても強制切断する場合は true。</param>
    /// <returns>操作結果。</returns>
    SmbNativeOperationResult Disconnect(string shareRootUnc, bool force = true);

    /// <summary>
    /// [TryGetMappedDriveUnc] ローカルのネットワークドライブ文字（例: <c>Z:</c>）から接続先 UNC パスを取得します。
    /// </summary>
    /// <param name="localDriveName">ドライブ名（例: <c>Z:</c> または <c>Z:\</c>）。</param>
    /// <returns>取得できた UNC パス。未取得または非 Windows の場合は null。</returns>
    string? TryGetMappedDriveUnc(string localDriveName);

    /// <summary>
    /// [DirectoryExists] 指定された UNC またはローカルパスへ到達可能（ディレクトリ存在）かを判定します。
    /// </summary>
    /// <param name="path">確認対象のディレクトリパス。</param>
    /// <returns>存在する場合は true。</returns>
    bool DirectoryExists(string path);

    /// <summary>
    /// [GetLocalPhysicalDriveLetters] サーバー上に存在するローカル物理ドライブ文字（<c>Fixed</c>/<c>Removable</c>/<c>CDRom</c>/<c>Ram</c>）一覧を返します。
    /// </summary>
    /// <returns>大文字 <c>"C:"</c> 形式のドライブ文字一覧（<c>DriveType.Network</c> は除外）。</returns>
    IReadOnlyCollection<string> GetLocalPhysicalDriveLetters() => [];
}

/// <summary>
/// [WindowsSmbNetworkConnector] <c>mpr.dll</c> の <c>WNetAddConnection2W</c> / <c>WNetCancelConnection2W</c> / <c>WNetGetConnectionW</c> を用いる実装です。
/// </summary>
public sealed class WindowsSmbNetworkConnector : ISmbNetworkConnector
{
    private const uint ResourceTypeDisk = 0x00000001;
    private const int ErrorSuccess = 0;
    private const int ErrorMoreData = 234;
    private const int ErrorNotConnected = 2250;

    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsWindows();

    /// <inheritdoc />
    public SmbNativeOperationResult Connect(string shareRootUnc, string? username, string? password)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new SmbNativeOperationResult(
                false,
                null,
                "SMB/UNC 資格情報接続管理は Windows 環境でのみ利用できます。Linux では OS の mount.cifs / systemd mount を使用してください。");
        }

        return ConnectWindows(shareRootUnc, username, password);
    }

    /// <inheritdoc />
    public SmbNativeOperationResult Disconnect(string shareRootUnc, bool force = true)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new SmbNativeOperationResult(
                false,
                null,
                "SMB/UNC 資格情報接続管理は Windows 環境でのみ利用できます。");
        }

        return DisconnectWindows(shareRootUnc, force);
    }

    /// <inheritdoc />
    public string? TryGetMappedDriveUnc(string localDriveName)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(localDriveName))
        {
            return null;
        }

        string normalized = localDriveName.Trim().TrimEnd('\\');
        if (normalized.Length != 2 || !char.IsAsciiLetter(normalized[0]) || normalized[1] != ':')
        {
            return null;
        }

        return TryGetMappedDriveUncWindows(normalized);
    }

    /// <inheritdoc />
    public bool DirectoryExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> GetLocalPhysicalDriveLetters()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        return GetLocalPhysicalDriveLettersWindows();
    }

    /// <summary>
    /// [GetLocalPhysicalDriveLettersWindows] Windows の物理ドライブ（ネットワークドライブ除く）の文字一覧を安全に収集します。
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static HashSet<string> GetLocalPhysicalDriveLettersWindows()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            return result;
        }

        foreach (DriveInfo drive in drives)
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
                {
                    continue;
                }

                string shortName = drive.Name.Trim().TrimEnd('\\');
                if (shortName.Length == 2 && char.IsAsciiLetter(shortName[0]) && shortName[1] == ':')
                {
                    result.Add($"{char.ToUpperInvariant(shortName[0])}:");
                }
            }
            catch
            {
                // 単一ドライブの照会例外は無視して継続
            }
        }

        return result;
    }

    /// <summary>
    /// [ConnectWindows] Windows の <c>WNetAddConnection2W</c> を呼び出してドライブ文字なしの UNC 接続を行います。
    /// </summary>
    /// <param name="shareRootUnc">共有ルート UNC パス。</param>
    /// <param name="username">ユーザー名（null または空文字は現アカウント接続）。</param>
    /// <param name="password">パスワード（null または空文字は匿名／現アカウント接続）。</param>
    /// <returns>接続結果。</returns>
    [SupportedOSPlatform("windows")]
    private static SmbNativeOperationResult ConnectWindows(string shareRootUnc, string? username, string? password)
    {
        var netResource = new NetResource
        {
            Scope = 0,
            Type = ResourceTypeDisk,
            DisplayType = 0,
            Usage = 0,
            LocalName = null,
            RemoteName = shareRootUnc,
            Comment = null,
            Provider = null,
        };

        string? effectiveUser = string.IsNullOrWhiteSpace(username) ? null : username.Trim();
        string? effectivePassword = string.IsNullOrEmpty(password) ? null : password;

        int code = WNetAddConnection2W(ref netResource, effectivePassword, effectiveUser, 0);
        if (code == ErrorSuccess)
        {
            return new SmbNativeOperationResult(true, 0, SmbSharePathHelper.MapWin32NetworkErrorMessage(0));
        }

        return new SmbNativeOperationResult(false, code, SmbSharePathHelper.MapWin32NetworkErrorMessage(code));
    }

    /// <summary>
    /// [DisconnectWindows] Windows の <c>WNetCancelConnection2W</c> を呼び出して UNC 接続を切断します。
    /// </summary>
    /// <param name="shareRootUnc">共有ルート UNC パス。</param>
    /// <param name="force">強制切断を行うかどうか。</param>
    /// <returns>切断結果（<c>ERROR_NOT_CONNECTED</c> もクリーン状態として成功扱い）。</returns>
    [SupportedOSPlatform("windows")]
    private static SmbNativeOperationResult DisconnectWindows(string shareRootUnc, bool force)
    {
        int code = WNetCancelConnection2W(shareRootUnc, 0, force);
        if (code is ErrorSuccess or ErrorNotConnected)
        {
            return new SmbNativeOperationResult(true, code, "ネットワーク共有を切断しました。");
        }

        return new SmbNativeOperationResult(false, code, SmbSharePathHelper.MapWin32NetworkErrorMessage(code));
    }

    /// <summary>
    /// [TryGetMappedDriveUncWindows] <c>WNetGetConnectionW</c> でマップドドライブの接続先 UNC を取得します。
    /// </summary>
    /// <param name="driveName">ドライブ名（例: <c>Z:</c>）。</param>
    /// <returns>解決された UNC パス。失敗時は null。</returns>
    [SupportedOSPlatform("windows")]
    private static string? TryGetMappedDriveUncWindows(string driveName)
    {
        int length = 512;
        char[] buffer = new char[length];
        int code = WNetGetConnectionW(driveName, buffer, ref length);
        if (code == ErrorMoreData && length > 0 && length <= 4096)
        {
            buffer = new char[length];
            code = WNetGetConnectionW(driveName, buffer, ref length);
        }

        if (code != ErrorSuccess)
        {
            return null;
        }

        int nullIdx = Array.IndexOf(buffer, '\0');
        string result = nullIdx >= 0 ? new string(buffer, 0, nullIdx) : new string(buffer);
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    /// <summary>
    /// <c>mpr.dll</c> の <c>NETRESOURCEW</c> 構造体定義です。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public uint Scope;
        public uint Type;
        public uint DisplayType;
        public uint Usage;
        public string? LocalName;
        public string? RemoteName;
        public string? Comment;
        public string? Provider;
    }

    /// <summary>
    /// [WNetAddConnection2W] 指定した資格情報でネットワークリソースへ接続します。
    /// </summary>
    [SupportedOSPlatform("windows")]
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetAddConnection2W(
        ref NetResource lpNetResource,
        string? lpPassword,
        string? lpUserName,
        uint dwFlags);

    /// <summary>
    /// [WNetCancelConnection2W] 既存のネットワーク接続を解除します。
    /// </summary>
    [SupportedOSPlatform("windows")]
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetCancelConnection2W(
        string lpName,
        uint dwFlags,
        [MarshalAs(UnmanagedType.Bool)] bool fForce);

    /// <summary>
    /// [WNetGetConnectionW] ローカルドライブに割り当てられたネットワークリソースの UNC パスを取得します。
    /// </summary>
    [SupportedOSPlatform("windows")]
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetGetConnectionW(
        string lpLocalName,
        [Out] char[] lpRemoteName,
        ref int lpnLength);
}

