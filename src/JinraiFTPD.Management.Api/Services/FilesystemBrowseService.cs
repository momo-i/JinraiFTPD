// ============================================================================
// ファイル名 : FilesystemBrowseService.cs
// 機能概要   : 管理 UI の VFS フォルダ参照向けサーバー側ドライブ・サブディレクトリ列挙サービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-30
// ============================================================================

using System.Security;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [FilesystemBrowseResult] サーバー側フォルダ参照処理の HTTP ステータスおよび応答・エラー結果を保持するレコードです。
/// </summary>
/// <param name="StatusCode">対応する HTTP ステータスコード。</param>
/// <param name="Response">成功時の参照結果 DTO（失敗時は <see langword="null"/>）。</param>
/// <param name="ErrorMessage">エラー時の日本語メッセージ（成功時は <see langword="null"/>）。</param>
public sealed record FilesystemBrowseResult(
    int StatusCode,
    FilesystemBrowseResponse? Response,
    string? ErrorMessage);

/// <summary>
/// [FilesystemBrowseService] サーバー上のドライブ一覧および指定ディレクトリ直下のサブディレクトリを安全に列挙する静的サービスです。
/// </summary>
public static class FilesystemBrowseService
{
    /// <summary>
    /// [DriveEntrySnapshot] テスト差し替え可能なドライブ情報スナップショットです。
    /// </summary>
    internal sealed record DriveEntrySnapshot(
        string Name,
        DriveType DriveType,
        bool IsReady,
        string? VolumeLabel);

    /// <summary>
    /// [Browse] 指定パスのドライブ一覧（未指定・空時）または直下のサブディレクトリ一覧を取得します。
    /// </summary>
    /// <param name="path">参照対象の物理ディレクトリパス（未指定または空文字の場合はルートドライブ一覧）。</param>
    /// <param name="excludeSystemDirs">true の場合は OS の重要システム領域を一覧から除外し直接参照を拒否します。</param>
    /// <returns>列挙結果またはエラー内容を保持する <see cref="FilesystemBrowseResult"/>。</returns>
    /// <remarks>
    /// 注意点：セキュリティと視認性のためファイル一覧は返却せず、アクセス不能な個別サブフォルダやシステム隠しフォルダはスキップします。
    /// </remarks>
    public static FilesystemBrowseResult Browse(string? path, bool excludeSystemDirs = false)
        => BrowseCore(path, enumerateDirectories: null, excludeSystemDirs: excludeSystemDirs);

    /// <summary>
    /// [Browse] SMB 接続情報および登録済みネットワーク共有候補を含めてフォルダ参照を実行します。
    /// </summary>
    /// <param name="path">参照対象の物理ディレクトリパス（UNC パス対応）。</param>
    /// <param name="excludeSystemDirs">true の場合は OS の重要システム領域を除外します。</param>
    /// <param name="smbConnector">マップドドライブの接続先 UNC 解決に用いるコネクタ（任意）。</param>
    /// <param name="registeredSmbShares">ルート一覧へ表示する登録済み SMB ネットワーク共有（任意）。</param>
    /// <param name="virtualDriveResolver">仮想ドライブレターを UNC パスへ透過解決するリゾルバー（任意）。</param>
    /// <returns>列挙結果またはエラー内容。</returns>
    public static FilesystemBrowseResult Browse(
        string? path,
        bool excludeSystemDirs,
        ISmbNetworkConnector? smbConnector,
        IReadOnlyList<SmbShareDto>? registeredSmbShares,
        ISmbVirtualDrivePathResolver? virtualDriveResolver = null)
        => BrowseCore(path, enumerateDirectories: null, excludeSystemDirs, smbConnector, registeredSmbShares, virtualDriveResolver);

    /// <summary>
    /// [ToHttpResult] <see cref="FilesystemBrowseResult"/> を HTTP レスポンス（<see cref="IResult"/>）へ変換します。
    /// </summary>
    /// <param name="result">フォルダ参照処理の結果オブジェクト。</param>
    /// <returns>200 / 400 / 403 / 404 等に対応する <see cref="IResult"/>。</returns>
    /// <remarks>
    /// 注意点：200 OK 時は <see cref="FilesystemBrowseResponse"/>、エラー時は <c>{ error = ... }</c> JSON を返却します。
    /// </remarks>
    public static IResult ToHttpResult(FilesystemBrowseResult result) => result.StatusCode switch
    {
        StatusCodes.Status200OK => Results.Ok(result.Response),
        StatusCodes.Status400BadRequest => Results.BadRequest(new { error = result.ErrorMessage ?? "リクエストされたパスが不正です。" }),
        StatusCodes.Status403Forbidden => Results.Json(
            new { error = result.ErrorMessage ?? "フォルダへのアクセス権限がありません。" },
            statusCode: StatusCodes.Status403Forbidden),
        StatusCodes.Status404NotFound => Results.NotFound(new { error = result.ErrorMessage ?? "指定されたフォルダが見つかりません。" }),
        _ => Results.Json(
            new { error = result.ErrorMessage ?? "サーバー側フォルダの参照に失敗しました。" },
            statusCode: result.StatusCode),
    };

    /// <summary>
    /// [BrowseCore] 列挙デリゲート差し替え対応のフォルダ参照コア実装を実行します（単体テスト用フック付き）。
    /// </summary>
    /// <param name="path">参照対象の物理ディレクトリパス。</param>
    /// <param name="enumerateDirectories">サブディレクトリ列挙を差し替える場合のテスト用デリゲート。</param>
    /// <param name="excludeSystemDirs">true の場合は OS の重要システム領域を一覧から除外し直接参照を拒否します。</param>
    /// <returns>列挙結果またはエラー内容を保持する <see cref="FilesystemBrowseResult"/>。</returns>
    /// <remarks>
    /// 注意点：対象フォルダ自体のアクセス拒否は 403 Forbidden、存在しないパスやファイルパス指定は 404 Not Found を返却します。
    /// </remarks>
    public static FilesystemBrowseResult BrowseCore(
        string? path,
        Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? enumerateDirectories,
        bool excludeSystemDirs = false,
        ISmbNetworkConnector? smbConnector = null,
        IReadOnlyList<SmbShareDto>? registeredSmbShares = null,
        ISmbVirtualDrivePathResolver? virtualDriveResolver = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            IReadOnlyList<FilesystemBrowseEntry> drives = ListRootDrives(smbConnector, registeredSmbShares);
            return new FilesystemBrowseResult(
                StatusCodes.Status200OK,
                new FilesystemBrowseResponse(CurrentPath: null, ParentPath: null, Entries: drives),
                ErrorMessage: null);
        }

        if (path.Any(char.IsControl))
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status400BadRequest,
                Response: null,
                ErrorMessage: "パスに不正な制御文字が含まれています。");
        }

        string candidate = path.Trim();
        SmbVirtualDriveResolutionResult? virtualResolution = null;
        if (virtualDriveResolver is not null)
        {
            SmbVirtualDriveResolutionResult vRes = virtualDriveResolver.ResolvePath(candidate);
            if (vRes.IsVirtualDrivePath)
            {
                if (!vRes.Succeeded)
                {
                    return new FilesystemBrowseResult(
                        StatusCodes.Status400BadRequest,
                        Response: null,
                        ErrorMessage: vRes.ErrorMessage ?? "仮想ドライブパスを解決できませんでした。");
                }

                virtualResolution = vRes;
                candidate = vRes.ResolvedPath;
            }
        }

        bool isVirtualMapped = virtualResolution is not null;
        bool isUncInput = (OperatingSystem.IsWindows() || isVirtualMapped) && SmbSharePathHelper.IsUncPath(candidate);
        if (isUncInput)
        {
            if (!SmbSharePathHelper.TryNormalizeUncPath(candidate, out string normalizedUnc, out string? uncErr))
            {
                return new FilesystemBrowseResult(
                    StatusCodes.Status400BadRequest,
                    Response: null,
                    ErrorMessage: uncErr ?? $"指定された UNC パス形式が不正です: {candidate}");
            }

            candidate = normalizedUnc;
        }
        else if (OperatingSystem.IsWindows() &&
            candidate.Length == 2 &&
            char.IsAsciiLetter(candidate[0]) &&
            candidate[1] == ':')
        {
            candidate += "\\";
        }

        string fullPath;
        try
        {
            fullPath = isUncInput ? candidate : Path.GetFullPath(candidate);
        }
        catch (SecurityException)
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status403Forbidden,
                Response: null,
                ErrorMessage: $"フォルダへのアクセス権限がありません: {candidate}");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status400BadRequest,
                Response: null,
                ErrorMessage: $"指定されたパス形式が不正です: {candidate}");
        }

        if (excludeSystemDirs && RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(fullPath))
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status400BadRequest,
                Response: null,
                ErrorMessage: "OS の重要システム領域は参照・選択できません。");
        }

        if (File.Exists(fullPath))
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status404NotFound,
                Response: null,
                ErrorMessage: $"指定されたパスはフォルダではありません: {fullPath}");
        }

        var dirInfo = new DirectoryInfo(fullPath);
        if (!dirInfo.Exists)
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status404NotFound,
                Response: null,
                ErrorMessage: $"指定されたフォルダが見つかりません: {fullPath}");
        }

        string displayCurrent = isVirtualMapped
            ? virtualResolution!.DisplayPath!
            : (isUncInput ? dirInfo.FullName.TrimEnd('\\') : dirInfo.FullName);

        var entries = new List<FilesystemBrowseEntry>();
        try
        {
            IEnumerable<DirectoryInfo> subdirs = enumerateDirectories is not null
                ? enumerateDirectories(dirInfo)
                : dirInfo.EnumerateDirectories("*", new EnumerationOptions
                {
                    IgnoreInaccessible = false,
                    RecurseSubdirectories = false,
                    ReturnSpecialDirectories = false,
                    AttributesToSkip = FileAttributes.System,
                });

            foreach (DirectoryInfo sub in subdirs)
            {
                try
                {
                    FileAttributes attrs = sub.Attributes;
                    bool isSystemHidden = (attrs & (FileAttributes.System | FileAttributes.Hidden)) ==
                                          (FileAttributes.System | FileAttributes.Hidden);
                    if (isSystemHidden)
                    {
                        continue;
                    }

                    if (excludeSystemDirs && RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(sub.FullName))
                    {
                        continue;
                    }

                    string entryFullPath = isVirtualMapped
                        ? (displayCurrent.EndsWith('\\') ? $"{displayCurrent}{sub.Name}" : $@"{displayCurrent}\{sub.Name}")
                        : sub.FullName;

                    entries.Add(new FilesystemBrowseEntry(
                        Name: sub.Name,
                        FullPath: entryFullPath,
                        Kind: "Directory",
                        Label: sub.Name));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                {
                    // 個別サブフォルダの属性取得失敗時はスキップして継続
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status403Forbidden,
                Response: null,
                ErrorMessage: $"フォルダへのアクセス権限がありません: {displayCurrent}");
        }
        catch (DirectoryNotFoundException)
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status404NotFound,
                Response: null,
                ErrorMessage: $"指定されたフォルダが見つかりません: {displayCurrent}");
        }
        catch (IOException ex)
        {
            return new FilesystemBrowseResult(
                StatusCodes.Status403Forbidden,
                Response: null,
                ErrorMessage: $"フォルダを読み取れません ({ex.Message}): {displayCurrent}");
        }

        entries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        string? parentPath;
        if (isVirtualMapped)
        {
            string baseRel = displayCurrent.Length <= 3 ? string.Empty : displayCurrent[3..].Trim('\\');
            if (string.IsNullOrEmpty(baseRel))
            {
                parentPath = null;
            }
            else
            {
                int lastSep = baseRel.LastIndexOf('\\');
                string parentRel = lastSep >= 0 ? baseRel[..lastSep] : string.Empty;
                parentPath = SmbSharePathHelper.FormatVirtualDriveDisplayPath(virtualResolution!.VirtualDriveLetter!, parentRel);
            }
        }
        else if (isUncInput)
        {
            string shareRoot = SmbSharePathHelper.ExtractShareRoot(dirInfo.FullName);
            string normalizedCurrent = dirInfo.FullName.TrimEnd('\\');
            parentPath = string.Equals(normalizedCurrent, shareRoot, StringComparison.OrdinalIgnoreCase)
                ? null
                : dirInfo.Parent?.FullName;
        }
        else
        {
            parentPath = dirInfo.Parent?.FullName;
        }

        return new FilesystemBrowseResult(
            StatusCodes.Status200OK,
            new FilesystemBrowseResponse(
                CurrentPath: displayCurrent,
                ParentPath: parentPath,
                Entries: entries),
            ErrorMessage: null);
    }

    /// <summary>
    /// [ListRootDrivesCore] 差し替え可能なドライブ情報と登録済み SMB 共有からルートエントリ一覧を構築します。
    /// </summary>
    internal static IReadOnlyList<FilesystemBrowseEntry> ListRootDrivesCore(
        IEnumerable<DriveEntrySnapshot> drives,
        bool isWindows,
        ISmbNetworkConnector? smbConnector = null,
        IReadOnlyList<SmbShareDto>? registeredSmbShares = null)
    {
        var result = new List<FilesystemBrowseEntry>();
        if (!isWindows)
        {
            result.Add(new FilesystemBrowseEntry(
                Name: "/",
                FullPath: "/",
                Kind: "Drive",
                Label: "ルートディレクトリ (/)"));
        }
        else
        {
            foreach (DriveEntrySnapshot drive in drives)
            {
                if (drive.DriveType is DriveType.NoRootDirectory or DriveType.Unknown)
                {
                    continue;
                }

                if (!drive.IsReady && drive.DriveType is DriveType.CDRom or DriveType.Removable)
                {
                    continue;
                }

                string shortName = drive.Name.TrimEnd('\\');
                string typeDisplay = FormatDriveTypeLabel(drive.DriveType);
                string? remoteUnc = drive.DriveType == DriveType.Network
                    ? smbConnector?.TryGetMappedDriveUnc(shortName)
                    : null;

                string displayLabel;
                if (drive.DriveType == DriveType.Network)
                {
                    string statusSuffix = drive.IsReady ? string.Empty : " [未接続]";
                    if (!string.IsNullOrWhiteSpace(remoteUnc))
                    {
                        displayLabel = $"{typeDisplay} ({shortName}) - {remoteUnc}{statusSuffix}";
                    }
                    else if (!string.IsNullOrWhiteSpace(drive.VolumeLabel))
                    {
                        displayLabel = $"{drive.VolumeLabel.Trim()} ({shortName}) [{typeDisplay}]{statusSuffix}";
                    }
                    else
                    {
                        displayLabel = $"{typeDisplay} ({shortName}){statusSuffix}";
                    }
                }
                else
                {
                    displayLabel = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? $"{typeDisplay} ({shortName})"
                        : $"{drive.VolumeLabel.Trim()} ({shortName}) [{typeDisplay}]";
                }

                result.Add(new FilesystemBrowseEntry(
                    Name: drive.Name,
                    FullPath: drive.Name,
                    Kind: "Drive",
                    Label: displayLabel));
            }

            result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        }

        if (registeredSmbShares is { Count: > 0 })
        {
            var shareEntries = new List<FilesystemBrowseEntry>();
            foreach (SmbShareDto share in registeredSmbShares)
            {
                if (!share.Enabled || string.IsNullOrWhiteSpace(share.UncPath))
                {
                    continue;
                }

                string stateLabel = share.IsConnected ? "接続済み" : "未接続";
                if (!string.IsNullOrWhiteSpace(share.VirtualDriveLetter))
                {
                    string driveRoot = SmbSharePathHelper.FormatVirtualDriveDisplayPath(share.VirtualDriveLetter, string.Empty);
                    string vLabel = $"{driveRoot} ({share.UncPath}) - {share.DisplayName} [{stateLabel}]";
                    shareEntries.Add(new FilesystemBrowseEntry(
                        Name: driveRoot,
                        FullPath: driveRoot,
                        Kind: "NetworkShare",
                        Label: vLabel));
                }
                else
                {
                    string label = $"{share.DisplayName} ({share.UncPath}) [{stateLabel}]";
                    shareEntries.Add(new FilesystemBrowseEntry(
                        Name: share.DisplayName,
                        FullPath: share.UncPath,
                        Kind: "NetworkShare",
                        Label: label));
                }
            }

            shareEntries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            result.AddRange(shareEntries);
        }

        return result;
    }

    /// <summary>
    /// [ListRootDrives] 実行環境（Windows ドライブまたは Linux 等ルート）に応じたルートエントリ一覧を取得します。
    /// </summary>
    /// <param name="smbConnector">ネットワークドライブ UNC 解決コネクタ（任意）。</param>
    /// <param name="registeredSmbShares">登録済み SMB 共有一覧（任意）。</param>
    /// <returns>ルートドライブまたはルートディレクトリを表す <see cref="FilesystemBrowseEntry"/> の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：切断済みネットワークドライブやメディア未挿入ドライブによる例外は個別捕捉し、他のドライブ一覧返却を継続します。
    /// </remarks>
    private static IReadOnlyList<FilesystemBrowseEntry> ListRootDrives(
        ISmbNetworkConnector? smbConnector,
        IReadOnlyList<SmbShareDto>? registeredSmbShares)
    {
        if (!OperatingSystem.IsWindows())
        {
            return ListRootDrivesCore([], isWindows: false, smbConnector, registeredSmbShares);
        }

        var snapshots = new List<DriveEntrySnapshot>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return ListRootDrivesCore(snapshots, isWindows: true, smbConnector, registeredSmbShares);
        }

        foreach (DriveInfo drive in drives)
        {
            try
            {
                DriveType driveType = drive.DriveType;
                if (driveType is DriveType.NoRootDirectory or DriveType.Unknown)
                {
                    continue;
                }

                bool isReady;
                try
                {
                    isReady = drive.IsReady;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                {
                    isReady = false;
                }

                if (!isReady && driveType is DriveType.CDRom or DriveType.Removable)
                {
                    continue;
                }

                string? volumeLabel = null;
                try
                {
                    if (isReady)
                    {
                        volumeLabel = drive.VolumeLabel;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException)
                {
                    volumeLabel = null;
                }

                snapshots.Add(new DriveEntrySnapshot(drive.Name, driveType, isReady, volumeLabel));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                // 単一ドライブの読み取り例外はスキップして他ドライブを継続
            }
        }

        return ListRootDrivesCore(snapshots, isWindows: true, smbConnector, registeredSmbShares);
    }

    /// <summary>
    /// [FormatDriveTypeLabel] <see cref="DriveType"/> 列挙値を日本語の表示名へ変換します。
    /// </summary>
    /// <param name="driveType">ドライブ種別。</param>
    /// <returns>日本語のドライブ種別ラベル。</returns>
    /// <remarks>
    /// 注意点：既知種別以外は「ドライブ」を返却します。
    /// </remarks>
    private static string FormatDriveTypeLabel(DriveType driveType) => driveType switch
    {
        DriveType.Fixed => "ローカル ディスク",
        DriveType.Network => "ネットワーク ドライブ",
        DriveType.Removable => "リムーバブル ディスク",
        DriveType.CDRom => "光学ドライブ",
        DriveType.Ram => "RAM ディスク",
        _ => "ドライブ",
    };
}

