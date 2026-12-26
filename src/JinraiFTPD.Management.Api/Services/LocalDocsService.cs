// ============================================================================
// ファイル名 : LocalDocsService.cs
// 機能概要   : オフライン版 MkDocs マニュアルの配置検出および安全なファイルパス解決を行うサービス
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Runtime.InteropServices;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [LocalDocsResolution] ローカルドキュメントの検出結果および公開 URL 情報を保持します。
/// </summary>
/// <param name="Available">ローカルマニュアル（<c>index.html</c>）が利用可能な場合は <c>true</c>。</param>
/// <param name="DocsDirectory">検出された <c>docs</c> ルートディレクトリ絶対パス（未検出時は <c>null</c>）。</param>
/// <param name="LocalDocsUrl">管理 API 経由のローカルマニュアル URL（利用可能時のみ <c>/docs/index.html</c>）。</param>
/// <param name="OnlineDocsUrl">GitHub Pages オンラインマニュアル URL。</param>
/// <param name="GlossaryUrl">オンライン用語集 URL。</param>
public sealed record LocalDocsResolution(
    bool Available,
    string? DocsDirectory,
    string? LocalDocsUrl,
    string OnlineDocsUrl,
    string GlossaryUrl);

/// <summary>
/// [LocalDocsService] データディレクトリおよび実行ディレクトリ配下のオフラインマニュアルを安全に検出・解決します。
/// </summary>
public static class LocalDocsService
{
    public const string OnlineDocsUrl = "https://momo-i.github.io/JinraiFTPD/";
    public const string GlossaryUrl = "https://momo-i.github.io/JinraiFTPD/glossary/";
    public const string LocalDocsRoutePrefix = "/docs";
    public const string LocalDocsEntryUrl = "/docs/index.html";
    public const string EntryFileName = "index.html";

    private static readonly Dictionary<string, string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".htm"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".txt"] = "text/plain; charset=utf-8",
        [".xml"] = "application/xml; charset=utf-8",
        [".map"] = "application/json; charset=utf-8",
    };

    /// <summary>
    /// [Resolve] データディレクトリ優先、続けてアプリケーション実行ディレクトリの順でローカルマニュアルを検出します。
    /// </summary>
    /// <param name="dataDirectory">Host データディレクトリ絶対パス。</param>
    /// <param name="appBaseDirectory">Host アプリケーション実行ディレクトリ（省略時は <see cref="AppContext.BaseDirectory"/>）。</param>
    /// <returns>検出結果を格納した <see cref="LocalDocsResolution"/>。</returns>
    /// <remarks>
    /// 注意点：シンボリックリンク・ジャンクション等のリパースポイントを含む <c>docs</c> ディレクトリおよび <c>index.html</c> は安全のため拒否します。
    /// </remarks>
    public static LocalDocsResolution Resolve(string? dataDirectory, string? appBaseDirectory = null)
    {
        string[] candidateRoots = BuildCandidateRoots(dataDirectory, appBaseDirectory ?? AppContext.BaseDirectory);
        foreach (string candidateRoot in candidateRoots)
        {
            if (IsSafeDocsRoot(candidateRoot))
            {
                string fullRoot = Path.GetFullPath(candidateRoot);
                return new LocalDocsResolution(
                    Available: true,
                    DocsDirectory: fullRoot,
                    LocalDocsUrl: LocalDocsEntryUrl,
                    OnlineDocsUrl: OnlineDocsUrl,
                    GlossaryUrl: GlossaryUrl);
            }
        }

        return new LocalDocsResolution(
            Available: false,
            DocsDirectory: null,
            LocalDocsUrl: null,
            OnlineDocsUrl: OnlineDocsUrl,
            GlossaryUrl: GlossaryUrl);
    }

    /// <summary>
    /// [ContainsEncodedTraversal] 生リクエストパスにパストラバーサルに悪用可能な文字・エスケープが含まれるかを判定します。
    /// </summary>
    /// <param name="rawPath">生の URL パスまたはターゲット文字列。</param>
    /// <returns>危険なシーケンスを含む場合は <c>true</c>。</returns>
    public static bool ContainsEncodedTraversal(string? rawPath)
    {
        if (string.IsNullOrEmpty(rawPath))
        {
            return false;
        }

        int queryIdx = rawPath.IndexOf('?');
        string pathOnly = queryIdx >= 0 ? rawPath[..queryIdx] : rawPath;
        return pathOnly.Contains("..", StringComparison.Ordinal)
            || pathOnly.Contains("%2e", StringComparison.OrdinalIgnoreCase)
            || pathOnly.Contains("%5c", StringComparison.OrdinalIgnoreCase)
            || pathOnly.Contains('\\')
            || pathOnly.Contains('\0');
    }

    /// <summary>
    /// [TryResolveSafeDocFilePath] 要求された相対パスを <paramref name="docsRoot"/> 配下の安全な通常ファイルおよび許可 MIME 型へ解決します。
    /// </summary>
    /// <param name="docsRoot">検証済みの <c>docs</c> ルートディレクトリパス。</param>
    /// <param name="requestSubPath">ルートからの相対リクエストパス。</param>
    /// <param name="fullPath">解決されたファイル絶対パス。</param>
    /// <param name="contentType">応答へ設定する許可済み MIME Content-Type。</param>
    /// <returns>安全なファイルかつ許可された拡張子の場合は <c>true</c>。</returns>
    /// <remarks>
    /// 注意点：<c>..</c>・バックスラッシュ・コロン・制御文字・NUL・シンボリックリンク（<see cref="FileAttributes.ReparsePoint"/>）・未許可拡張子をすべて拒否します。
    /// </remarks>
    public static bool TryResolveSafeDocFilePath(
        string? docsRoot,
        string? requestSubPath,
        out string fullPath,
        out string contentType)
    {
        fullPath = string.Empty;
        contentType = string.Empty;

        if (string.IsNullOrWhiteSpace(docsRoot))
        {
            return false;
        }

        string normalizedSub = string.IsNullOrWhiteSpace(requestSubPath)
            ? EntryFileName
            : requestSubPath.TrimStart('/');

        if (string.IsNullOrWhiteSpace(normalizedSub))
        {
            normalizedSub = EntryFileName;
        }

        if (normalizedSub.EndsWith('/'))
        {
            normalizedSub += EntryFileName;
        }

        if (!IsSafeRelativeSubPath(normalizedSub))
        {
            return false;
        }

        string canonicalRoot;
        try
        {
            canonicalRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(docsRoot));
        }
        catch (Exception)
        {
            return false;
        }

        if (!Directory.Exists(canonicalRoot) || IsReparsePoint(canonicalRoot))
        {
            return false;
        }

        string[] segments = normalizedSub.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        string candidate = canonicalRoot;
        foreach (string seg in segments)
        {
            if (seg == "." || seg == ".." || seg.Contains('\\') || seg.Contains(':') || seg.Contains('\0'))
            {
                return false;
            }

            candidate = Path.Combine(candidate, seg);
        }

        string canonicalCandidate;
        try
        {
            canonicalCandidate = Path.GetFullPath(candidate);
        }
        catch (Exception)
        {
            return false;
        }

        StringComparison comparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string rootWithSeparator = canonicalRoot + Path.DirectorySeparatorChar;
        if (!canonicalCandidate.StartsWith(rootWithSeparator, comparison))
        {
            return false;
        }

        if (HasReparsePointInRelativePath(canonicalRoot, segments))
        {
            return false;
        }

        if (!File.Exists(canonicalCandidate))
        {
            return false;
        }

        string ext = Path.GetExtension(canonicalCandidate);
        if (string.IsNullOrEmpty(ext) || !AllowedMimeTypes.TryGetValue(ext, out string? mime))
        {
            return false;
        }

        fullPath = canonicalCandidate;
        contentType = mime;
        return true;
    }

    /// <summary>
    /// [BuildCandidateRoots] 検出対象の候補 <c>docs</c> ディレクトリ一覧を優先順位順に生成します。
    /// </summary>
    /// <param name="dataDirectory">データディレクトリパス。</param>
    /// <param name="appBaseDirectory">実行ディレクトリパス。</param>
    /// <returns>候補パスの配列。</returns>
    private static string[] BuildCandidateRoots(string? dataDirectory, string? appBaseDirectory)
    {
        var list = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            list.Add(Path.Combine(dataDirectory, "docs"));
        }

        if (!string.IsNullOrWhiteSpace(appBaseDirectory))
        {
            string appDocs = Path.Combine(appBaseDirectory, "docs");
            if (!list.Contains(appDocs, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(appDocs);
            }
        }

        return [.. list];
    }

    /// <summary>
    /// [IsSafeDocsRoot] 候補ディレクトリが実ディレクトリかつ通常ファイル <c>index.html</c> を保持しているかを検証します。
    /// </summary>
    /// <param name="docsRoot">候補ディレクトリパス。</param>
    /// <returns>安全に利用可能な場合は <c>true</c>。</returns>
    private static bool IsSafeDocsRoot(string docsRoot)
    {
        try
        {
            string fullRoot = Path.GetFullPath(docsRoot);
            if (!Directory.Exists(fullRoot) || IsReparsePoint(fullRoot))
            {
                return false;
            }

            string indexPath = Path.Combine(fullRoot, EntryFileName);
            return File.Exists(indexPath) && !IsReparsePoint(indexPath);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// [IsSafeRelativeSubPath] 相対サブパスに禁止文字（<c>\</c>・<c>:</c>・制御文字・NUL・<c>..</c>）が含まれていないか検証します。
    /// </summary>
    /// <param name="relativeSubPath">先頭スラッシュ除去済みの相対パス。</param>
    /// <returns>安全な場合は <c>true</c>。</returns>
    private static bool IsSafeRelativeSubPath(string relativeSubPath)
    {
        if (relativeSubPath.Contains('\\')
            || relativeSubPath.Contains(':')
            || relativeSubPath.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char ch in relativeSubPath)
        {
            if (char.IsControl(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// [HasReparsePointInRelativePath] <paramref name="canonicalRoot"/> から対象ファイルまでの各階層にリパースポイントがないか検証します。
    /// </summary>
    /// <param name="canonicalRoot">正規化済みのルートディレクトリパス。</param>
    /// <param name="segments">検証対象のパスセグメント配列。</param>
    /// <returns>いずれかの階層がリパースポイントの場合は <c>true</c>。</returns>
    private static bool HasReparsePointInRelativePath(string canonicalRoot, string[] segments)
    {
        string current = canonicalRoot;
        foreach (string seg in segments)
        {
            current = Path.Combine(current, seg);
            if (IsReparsePoint(current))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsReparsePoint] 指定パスがシンボリックリンクやジャンクション等のリパースポイントかを判定します。
    /// </summary>
    /// <param name="path">判定対象パス。</param>
    /// <returns>リパースポイントの場合は <c>true</c>。</returns>
    private static bool IsReparsePoint(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

