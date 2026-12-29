// ============================================================================
// ファイル名 : CertificateFileBrowseService.cs
// 機能概要   : TLS 証明書ファイル監視向けサーバーファイルブラウザー（仮想ドライブ透過・種別拡張子ホワイトリスト）
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Security;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [CertificateFileBrowseResult] 証明書用サーバーファイルブラウザー処理の結果レコードです。
/// </summary>
/// <param name="StatusCode">対応する HTTP ステータスコード。</param>
/// <param name="Response">成功時の応答 DTO（失敗時は null）。</param>
/// <param name="ErrorMessage">失敗時の日本語エラーメッセージ（成功時は null）。</param>
public sealed record CertificateFileBrowseResult(
    int StatusCode,
    CertificateFileBrowseResponse? Response,
    string? ErrorMessage);

/// <summary>
/// [CertificateFileBrowseService] TLS 証明書・秘密鍵のファイル監視パス選択向けに、拡張子ホワイトリスト付きでサーバー上のフォルダおよびファイルを安全に列挙します。
/// </summary>
public static class CertificateFileBrowseService
{
    private static readonly string[] CertAllowedExtensions = [".pem", ".crt", ".cer"];
    private static readonly string[] KeyAllowedExtensions = [".key", ".pem"];

    /// <summary>
    /// [TryResolveFilterKind] <c>kind</c> クエリパラメータを検証し、許可拡張子ホワイトリストへ変換します。
    /// </summary>
    /// <param name="rawKind">クエリ文字列（空または <c>cert</c> / <c>key</c>）。</param>
    /// <param name="normalizedKind">正規化済み種別（<c>"cert"</c> または <c>"key"</c>）。</param>
    /// <param name="allowedExtensions">大文字・小文字無視で許可する拡張子一覧。</param>
    /// <param name="errorMessage">不正値時の日本語エラーメッセージ。</param>
    /// <returns>有効であれば true。</returns>
    public static bool TryResolveFilterKind(
        string? rawKind,
        out string normalizedKind,
        out IReadOnlyList<string> allowedExtensions,
        out string? errorMessage)
    {
        string trimmed = string.IsNullOrWhiteSpace(rawKind) ? "cert" : rawKind.Trim().ToLowerInvariant();
        switch (trimmed)
        {
            case "cert":
                normalizedKind = "cert";
                allowedExtensions = CertAllowedExtensions;
                errorMessage = null;
                return true;
            case "key":
                normalizedKind = "key";
                allowedExtensions = KeyAllowedExtensions;
                errorMessage = null;
                return true;
            default:
                normalizedKind = string.Empty;
                allowedExtensions = [];
                errorMessage = $"不正なファイル種別 (kind='{rawKind}') が指定されました。'cert' または 'key' を指定してください。";
                return false;
        }
    }

    /// <summary>
    /// [Browse] 指定されたパス（空時はルート一覧）および種別（<c>cert</c> / <c>key</c>）でディレクトリと許可拡張子ファイルを列挙します。
    /// </summary>
    /// <param name="path">参照対象パス（仮想ドライブ・UNC・ローカル絶対パス）。</param>
    /// <param name="kind">フィルタ種別（<c>cert</c> 既定または <c>key</c>）。</param>
    /// <param name="smbConnector">ネットワークドライブ UNC 解決コネクタ（任意）。</param>
    /// <param name="registeredSmbShares">登録済み SMB 共有一覧（任意）。</param>
    /// <param name="virtualDriveResolver">仮想ドライブレター透過リゾルバー（任意）。</param>
    /// <returns>列挙結果またはエラー情報。</returns>
    public static CertificateFileBrowseResult Browse(
        string? path,
        string? kind,
        ISmbNetworkConnector? smbConnector = null,
        IReadOnlyList<SmbShareDto>? registeredSmbShares = null,
        ISmbVirtualDrivePathResolver? virtualDriveResolver = null)
    {
        if (!TryResolveFilterKind(kind, out string filterKind, out IReadOnlyList<string> allowedExtensions, out string? kindErr))
        {
            return new CertificateFileBrowseResult(StatusCodes.Status400BadRequest, null, kindErr);
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            FilesystemBrowseResult rootResult = FilesystemBrowseService.Browse(
                path: null,
                excludeSystemDirs: false,
                smbConnector: smbConnector,
                registeredSmbShares: registeredSmbShares);
            if (rootResult.StatusCode != StatusCodes.Status200OK || rootResult.Response is null)
            {
                return new CertificateFileBrowseResult(rootResult.StatusCode, null, rootResult.ErrorMessage);
            }

            CertificateFileBrowseEntry[] rootEntries = rootResult.Response.Entries
                .Select(e => new CertificateFileBrowseEntry(
                    Name: e.Name,
                    FullPath: e.FullPath,
                    Kind: e.Kind,
                    Label: e.Label))
                .ToArray();

            return new CertificateFileBrowseResult(
                StatusCodes.Status200OK,
                new CertificateFileBrowseResponse(
                    CurrentPath: null,
                    ParentPath: null,
                    FilterKind: filterKind,
                    AllowedExtensions: allowedExtensions,
                    Entries: rootEntries),
                ErrorMessage: null);
        }

        if (path.Any(char.IsControl))
        {
            return new CertificateFileBrowseResult(
                StatusCodes.Status400BadRequest,
                null,
                "パスに不正な制御文字が含まれています。");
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
                    return new CertificateFileBrowseResult(
                        StatusCodes.Status400BadRequest,
                        null,
                        vRes.ErrorMessage ?? "仮想ドライブパスを解決できませんでした。");
                }

                virtualResolution = vRes;
                candidate = vRes.ResolvedPath;
            }
        }

        bool isVirtualMapped = virtualResolution is not null;
        bool isUncInput = (OperatingSystem.IsWindows() || isVirtualMapped) && SmbSharePathHelper.IsUncPath(candidate);

        string fullPath;
        if (isUncInput)
        {
            if (!SmbSharePathHelper.TryNormalizeUncPath(candidate, out string normalizedUnc, out string? uncErr))
            {
                return new CertificateFileBrowseResult(
                    StatusCodes.Status400BadRequest,
                    null,
                    uncErr ?? $"指定された UNC パス形式が不正です: {candidate}");
            }

            fullPath = normalizedUnc;
        }
        else
        {
            if (candidate.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Any(s => s == ".."))
            {
                return new CertificateFileBrowseResult(
                    StatusCodes.Status400BadRequest,
                    null,
                    "パスに親ディレクトリ参照 (..) を含めることはできません。");
            }

            if (OperatingSystem.IsWindows()
                && candidate.Length == 2
                && char.IsAsciiLetter(candidate[0])
                && candidate[1] == ':')
            {
                candidate += "\\";
            }

            try
            {
                fullPath = Path.GetFullPath(candidate);
            }
            catch (SecurityException)
            {
                return new CertificateFileBrowseResult(
                    StatusCodes.Status403Forbidden,
                    null,
                    $"フォルダへのアクセス権限がありません: {candidate}");
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return new CertificateFileBrowseResult(
                    StatusCodes.Status400BadRequest,
                    null,
                    $"指定されたパス形式が不正です: {candidate}");
            }
        }

        if (File.Exists(fullPath))
        {
            return new CertificateFileBrowseResult(
                StatusCodes.Status404NotFound,
                null,
                $"指定されたパスはフォルダではありません: {fullPath}");
        }

        var dirInfo = new DirectoryInfo(fullPath);
        if (!dirInfo.Exists)
        {
            string displayMissing = isVirtualMapped ? virtualResolution!.DisplayPath ?? fullPath : fullPath;
            return new CertificateFileBrowseResult(
                StatusCodes.Status404NotFound,
                null,
                $"指定されたフォルダが見つかりません: {displayMissing}");
        }

        var allowedSet = new HashSet<string>(allowedExtensions, StringComparer.OrdinalIgnoreCase);
        var dirEntries = new List<CertificateFileBrowseEntry>();
        var fileEntries = new List<CertificateFileBrowseEntry>();

        string displayCurrent;
        string? displayParent;
        if (isVirtualMapped)
        {
            displayCurrent = virtualResolution!.DisplayPath!;
            string baseRel = displayCurrent.Length <= 3 ? string.Empty : displayCurrent[3..].Trim('\\');
            if (string.IsNullOrEmpty(baseRel))
            {
                displayParent = null;
            }
            else
            {
                int lastSep = baseRel.LastIndexOf('\\');
                string parentRel = lastSep >= 0 ? baseRel[..lastSep] : string.Empty;
                displayParent = SmbSharePathHelper.FormatVirtualDriveDisplayPath(virtualResolution.VirtualDriveLetter!, parentRel);
            }
        }
        else if (isUncInput)
        {
            string shareRoot = SmbSharePathHelper.ExtractShareRoot(dirInfo.FullName);
            string normalizedCurrent = dirInfo.FullName.TrimEnd('\\');
            displayCurrent = normalizedCurrent;
            displayParent = string.Equals(normalizedCurrent, shareRoot, StringComparison.OrdinalIgnoreCase)
                ? null
                : dirInfo.Parent?.FullName;
        }
        else
        {
            displayCurrent = dirInfo.FullName;
            displayParent = dirInfo.Parent?.FullName;
        }

        try
        {
            var enumOptions = new EnumerationOptions
            {
                IgnoreInaccessible = false,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
                AttributesToSkip = FileAttributes.System,
            };

            foreach (DirectoryInfo sub in dirInfo.EnumerateDirectories("*", enumOptions))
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

                    string entryPath = isVirtualMapped
                        ? CombineDisplayChild(displayCurrent, sub.Name)
                        : sub.FullName;
                    dirEntries.Add(new CertificateFileBrowseEntry(
                        Name: sub.Name,
                        FullPath: entryPath,
                        Kind: "Directory",
                        Label: sub.Name));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                {
                    // 個別サブフォルダの属性取得失敗はスキップ
                }
            }

            foreach (FileInfo file in dirInfo.EnumerateFiles("*", enumOptions))
            {
                try
                {
                    if (!allowedSet.Contains(file.Extension))
                    {
                        continue;
                    }

                    string entryPath = isVirtualMapped
                        ? CombineDisplayChild(displayCurrent, file.Name)
                        : file.FullName;
                    fileEntries.Add(new CertificateFileBrowseEntry(
                        Name: file.Name,
                        FullPath: entryPath,
                        Kind: "File",
                        Label: file.Name,
                        SizeBytes: file.Length,
                        LastWriteTimeUtc: new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
                {
                    // 個別ファイルの属性取得失敗はスキップ
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            return new CertificateFileBrowseResult(
                StatusCodes.Status403Forbidden,
                null,
                $"フォルダへのアクセス権限がありません: {displayCurrent}");
        }
        catch (DirectoryNotFoundException)
        {
            return new CertificateFileBrowseResult(
                StatusCodes.Status404NotFound,
                null,
                $"指定されたフォルダが見つかりません: {displayCurrent}");
        }
        catch (IOException ex)
        {
            return new CertificateFileBrowseResult(
                StatusCodes.Status403Forbidden,
                null,
                $"フォルダを読み取れません ({ex.Message}): {displayCurrent}");
        }

        dirEntries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        fileEntries.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

        var combined = new List<CertificateFileBrowseEntry>(dirEntries.Count + fileEntries.Count);
        combined.AddRange(dirEntries);
        combined.AddRange(fileEntries);

        return new CertificateFileBrowseResult(
            StatusCodes.Status200OK,
            new CertificateFileBrowseResponse(
                CurrentPath: displayCurrent,
                ParentPath: displayParent,
                FilterKind: filterKind,
                AllowedExtensions: allowedExtensions,
                Entries: combined),
            ErrorMessage: null);
    }

    /// <summary>
    /// [ToHttpResult] <see cref="CertificateFileBrowseResult"/> を HTTP レスポンスへ変換します。
    /// </summary>
    /// <param name="result">ファイルブラウザー処理結果。</param>
    /// <returns>HTTP レスポンス結果。</returns>
    public static IResult ToHttpResult(CertificateFileBrowseResult result) => result.StatusCode switch
    {
        StatusCodes.Status200OK => Results.Ok(result.Response),
        StatusCodes.Status400BadRequest => Results.BadRequest(new { error = result.ErrorMessage ?? "リクエストされたパスまたは種別が不正です。" }),
        StatusCodes.Status403Forbidden => Results.Json(
            new { error = result.ErrorMessage ?? "フォルダへのアクセス権限がありません。" },
            statusCode: StatusCodes.Status403Forbidden),
        StatusCodes.Status404NotFound => Results.NotFound(new { error = result.ErrorMessage ?? "指定されたフォルダが見つかりません。" }),
        _ => Results.Json(
            new { error = result.ErrorMessage ?? "ファイル一覧の取得に失敗しました。" },
            statusCode: result.StatusCode),
    };

    /// <summary>
    /// [CombineDisplayChild] 仮想ドライブ表示パス配下へ子エントリ名を連結します。
    /// </summary>
    private static string CombineDisplayChild(string currentDisplayPath, string childName)
    {
        return currentDisplayPath.EndsWith('\\')
            ? $"{currentDisplayPath}{childName}"
            : $@"{currentDisplayPath}\{childName}";
    }
}

