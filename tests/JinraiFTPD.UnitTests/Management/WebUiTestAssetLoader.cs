// ============================================================================
// ファイル名 : WebUiTestAssetLoader.cs
// 機能概要   : 単一/複数ファイル構成の Web 管理 UI アセット（HTML/CSS/JS）を統一取得するテスト共通ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-28
// ============================================================================

using System.Text;
using System.Text.RegularExpressions;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [WebUiTestAssetLoader] <c>src/JinraiFTPD.Management.Api/wwwroot</c> 配下の HTML・CSS・JS アセットを
/// HTML 読み込み順またはファイル単位で取得するテスト共通ヘルパーです。
/// </summary>
public static partial class WebUiTestAssetLoader
{
    /// <summary>
    /// [FindRepoRoot] 実行ディレクトリから上位へ辿り <c>JinraiFTPD.slnx</c> を含むリポジトリルートを解決します。
    /// </summary>
    /// <returns>リポジトリルートの絶対パス。</returns>
    /// <remarks>
    /// 注意点：ソリューションファイルが見つからない場合は <see cref="Directory.GetCurrentDirectory"/> を返します。
    /// </remarks>
    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Directory.GetCurrentDirectory());
    }

    /// <summary>
    /// [FindWebRootDirectory] <c>src/JinraiFTPD.Management.Api/wwwroot</c> ディレクトリの絶対パスを返します。
    /// </summary>
    /// <returns><c>wwwroot</c> ディレクトリの絶対パス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static string FindWebRootDirectory() =>
        Path.Combine(FindRepoRoot(), "src", "JinraiFTPD.Management.Api", "wwwroot");

    /// <summary>
    /// [FindIndexHtmlPath] <c>wwwroot/index.html</c> の絶対パスを返します。
    /// </summary>
    /// <returns><c>index.html</c> の絶対パス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static string FindIndexHtmlPath() =>
        Path.Combine(FindWebRootDirectory(), "index.html");

    /// <summary>
    /// [LoadIndexHtml] <c>wwwroot/index.html</c> の生テキストを UTF-8 で読み込みます。
    /// </summary>
    /// <returns><c>index.html</c> の全文。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static string LoadIndexHtml() =>
        File.ReadAllText(FindIndexHtmlPath(), Encoding.UTF8);

    /// <summary>
    /// [ExtractLocalStylesheetLinks] HTML 内のローカル <c>&lt;link rel="stylesheet" href="..."&gt;</c> 参照一覧を出現順で抽出します。
    /// </summary>
    /// <param name="html">解析対象の HTML テキスト。</param>
    /// <returns>クエリ文字列・先頭スラッシュを除いたローカル相対パス一覧。</returns>
    /// <remarks>
    /// 注意点：外部 URL（<c>http://</c> / <c>https://</c> / <c>//</c>）は除外します。
    /// </remarks>
    public static IReadOnlyList<string> ExtractLocalStylesheetLinks(string html)
    {
        var result = new List<string>();
        foreach (Match match in LinkTagRegex().Matches(html))
        {
            string attrs = match.Groups["attrs"].Value;
            Match relMatch = RelAttrRegex().Match(attrs);
            if (!relMatch.Success ||
                !relMatch.Groups["value"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Any(v => string.Equals(v, "stylesheet", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Match hrefMatch = HrefAttrRegex().Match(attrs);
            if (!hrefMatch.Success)
            {
                continue;
            }

            if (TryNormalizeLocalAssetHref(hrefMatch.Groups["value"].Value, out string relativePath))
            {
                result.Add(relativePath);
            }
        }

        return result;
    }

    /// <summary>
    /// [ExtractLocalScriptLinks] HTML 内のローカル <c>&lt;script src="..."&gt;</c> 参照一覧を出現順で抽出します。
    /// </summary>
    /// <param name="html">解析対象の HTML テキスト。</param>
    /// <returns>クエリ文字列・先頭スラッシュを除いたローカル相対パス一覧。</returns>
    /// <remarks>
    /// 注意点：外部 URL（<c>http://</c> / <c>https://</c> / <c>//</c>）は除外します。
    /// </remarks>
    public static IReadOnlyList<string> ExtractLocalScriptLinks(string html)
    {
        var result = new List<string>();
        foreach (Match match in ScriptTagRegex().Matches(html))
        {
            Match srcMatch = SrcAttrRegex().Match(match.Groups["attrs"].Value);
            if (!srcMatch.Success)
            {
                continue;
            }

            if (TryNormalizeLocalAssetHref(srcMatch.Groups["value"].Value, out string relativePath))
            {
                result.Add(relativePath);
            }
        }

        return result;
    }

    /// <summary>
    /// [ExtractInlineStyleBlocks] HTML 内のインライン <c>&lt;style&gt;...&lt;/style&gt;</c> ブロック群を抽出します。
    /// </summary>
    /// <param name="html">解析対象の HTML テキスト。</param>
    /// <returns>開始行番号付きスタイルブロック一覧。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static IReadOnlyList<WebUiInlineBlock> ExtractInlineStyleBlocks(string html)
    {
        var result = new List<WebUiInlineBlock>();
        foreach (Match match in StyleTagRegex().Matches(html))
        {
            string before = html[..match.Groups["body"].Index];
            int startLine = 1 + before.Count(c => c == '\n');
            result.Add(new WebUiInlineBlock(match.Groups["body"].Value, startLine));
        }

        return result;
    }

    /// <summary>
    /// [ExtractInlineScriptBlocks] HTML 内のインライン <c>&lt;script&gt;...&lt;/script&gt;</c> ブロック群を抽出します。
    /// </summary>
    /// <param name="html">解析対象の HTML テキスト。</param>
    /// <returns>開始行番号付きインラインスクリプトブロック一覧。</returns>
    /// <remarks>
    /// 注意点：<c>src</c> 属性を持つ外部スクリプトタグは除外します。
    /// </remarks>
    public static IReadOnlyList<WebUiInlineBlock> ExtractInlineScriptBlocks(string html)
    {
        var result = new List<WebUiInlineBlock>();
        foreach (Match match in ScriptTagRegex().Matches(html))
        {
            if (SrcAttrRegex().IsMatch(match.Groups["attrs"].Value))
            {
                continue;
            }

            string before = html[..match.Groups["body"].Index];
            int startLine = 1 + before.Count(c => c == '\n');
            result.Add(new WebUiInlineBlock(match.Groups["body"].Value, startLine));
        }

        return result;
    }

    /// <summary>
    /// [LoadExternalCssFiles] <c>wwwroot/css/</c> 配下の全 <c>.css</c> ファイルをファイル単位で読み込みます。
    /// </summary>
    /// <returns>相対パス昇順の外部 CSS ファイル一覧。</returns>
    /// <remarks>
    /// 注意点：<c>wwwroot/css</c> ディレクトリが未作成の場合は空リストを返します。
    /// </remarks>
    public static IReadOnlyList<WebUiAssetFile> LoadExternalCssFiles() =>
        LoadExternalFilesUnder("css", "*.css");

    /// <summary>
    /// [LoadExternalJsFiles] <c>wwwroot/js/</c> 配下の全 <c>.js</c> ファイルをファイル単位で読み込みます。
    /// </summary>
    /// <returns>相対パス昇順の外部 JS ファイル一覧。</returns>
    /// <remarks>
    /// 注意点：<c>wwwroot/js</c> ディレクトリが未作成の場合は空リストを返します。
    /// </remarks>
    public static IReadOnlyList<WebUiAssetFile> LoadExternalJsFiles() =>
        LoadExternalFilesUnder("js", "*.js");

    /// <summary>
    /// [LoadScriptSegmentsInHtmlOrder] <c>index.html</c> 内のインライン <c>&lt;script&gt;</c> と
    /// <c>&lt;script src="/js/..."&gt;</c> 参照ファイルを HTML 内の出現順に読み込んで返します。
    /// </summary>
    /// <returns>HTML 読み込み順のスクリプトセグメント一覧。</returns>
    /// <remarks>
    /// 注意点：参照された外部 JS ファイルが物理ディスクに存在しない場合は <see cref="FileNotFoundException"/> を送出します。
    /// </remarks>
    public static IReadOnlyList<WebUiScriptSegment> LoadScriptSegmentsInHtmlOrder()
    {
        string webRoot = FindWebRootDirectory();
        string html = LoadIndexHtml();
        var segments = new List<WebUiScriptSegment>();

        foreach (Match match in ScriptTagRegex().Matches(html))
        {
            string attrs = match.Groups["attrs"].Value;
            Match srcMatch = SrcAttrRegex().Match(attrs);
            if (srcMatch.Success)
            {
                if (!TryNormalizeLocalAssetHref(srcMatch.Groups["value"].Value, out string relativePath))
                {
                    continue;
                }

                string fullPath = ResolveSafePhysicalPath(webRoot, relativePath);
                if (!File.Exists(fullPath))
                {
                    throw new FileNotFoundException(
                        $"index.html が参照している外部スクリプト '{relativePath}' が見つかりません。",
                        fullPath);
                }

                segments.Add(new WebUiScriptSegment(
                    relativePath,
                    File.ReadAllText(fullPath, Encoding.UTF8),
                    StartLineInSource: 1,
                    IsInline: false));
                continue;
            }

            string before = html[..match.Groups["body"].Index];
            int startLine = 1 + before.Count(c => c == '\n');
            segments.Add(new WebUiScriptSegment(
                "index.html",
                match.Groups["body"].Value,
                startLine,
                IsInline: true));
        }

        return segments;
    }

    /// <summary>
    /// [LoadAllCss] <c>wwwroot/css/*.css</c> および <c>index.html</c> 内のインライン <c>&lt;style&gt;</c> を結合して返します。
    /// </summary>
    /// <returns>結合された CSS テキスト。</returns>
    /// <remarks>
    /// 注意点：HTML の <c>&lt;link rel="stylesheet"&gt;</c> 読み込み順を優先し、未参照の CSS ファイルも末尾に結合します。
    /// </remarks>
    public static string LoadAllCss()
    {
        string webRoot = FindWebRootDirectory();
        string html = LoadIndexHtml();
        var parts = new List<string>();
        var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string relPath in ExtractLocalStylesheetLinks(html))
        {
            string fullPath = ResolveSafePhysicalPath(webRoot, relPath);
            if (File.Exists(fullPath) && loadedPaths.Add(relPath))
            {
                parts.Add(File.ReadAllText(fullPath, Encoding.UTF8));
            }
        }

        foreach (WebUiAssetFile cssFile in LoadExternalCssFiles())
        {
            if (loadedPaths.Add(cssFile.RelativePath))
            {
                parts.Add(cssFile.Content);
            }
        }

        foreach (WebUiInlineBlock styleBlock in ExtractInlineStyleBlocks(html))
        {
            parts.Add(styleBlock.Content);
        }

        return string.Join("\n", parts);
    }

    /// <summary>
    /// [LoadAllJs] <c>index.html</c> 内のインライン <c>&lt;script&gt;</c> と <c>&lt;script src="/js/..."&gt;</c> で参照される
    /// 外部 JS ファイルを HTML 読み込み順に結合して返します。
    /// </summary>
    /// <returns>結合された JavaScript テキスト。</returns>
    /// <remarks>
    /// 注意点：結合結果に対して構文チェックを行うことで、ファイル間のトップレベル二重宣言も検知できます。
    /// </remarks>
    public static string LoadAllJs() =>
        string.Join("\n", LoadScriptSegmentsInHtmlOrder().Select(s => s.Content));

    /// <summary>
    /// [LoadCombinedWebUiSource] HTML（<c>index.html</c>）と外部 CSS・外部 JS をすべて結合した全体ソースを返します。
    /// </summary>
    /// <returns>HTML・CSS・JS を結合したテキスト。</returns>
    /// <remarks>
    /// 注意点：インライン <c>&lt;style&gt;</c> / <c>&lt;script&gt;</c> は <c>index.html</c> に含まれるため重複なく取得されます。
    /// </remarks>
    public static string LoadCombinedWebUiSource()
    {
        var sb = new StringBuilder();
        sb.AppendLine(LoadIndexHtml());

        foreach (WebUiAssetFile cssFile in LoadExternalCssFiles())
        {
            sb.AppendLine(cssFile.Content);
        }

        foreach (WebUiScriptSegment segment in LoadScriptSegmentsInHtmlOrder())
        {
            if (!segment.IsInline)
            {
                sb.AppendLine(segment.Content);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// [EnumerateTextAssetPaths] 改行コード（CRLF）検査対象となる <c>wwwroot</c> 配下の全テキストアセット（HTML / CSS / JS）パスを列挙します。
    /// </summary>
    /// <returns>絶対パス一覧（昇順）。</returns>
    /// <remarks>
    /// 注意点：バイナリアセット（<c>.ico</c> / <c>.png</c>）は対象外です。
    /// </remarks>
    public static IReadOnlyList<string> EnumerateTextAssetPaths()
    {
        string webRoot = FindWebRootDirectory();
        var paths = new List<string> { FindIndexHtmlPath() };

        if (Directory.Exists(webRoot))
        {
            foreach (string ext in new[] { "*.html", "*.css", "*.js" })
            {
                paths.AddRange(Directory.EnumerateFiles(webRoot, ext, SearchOption.AllDirectories));
            }
        }

        return paths
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// [ResolveSafePhysicalPath] <c>wwwroot</c> ルート外への脱出を防ぎつつ物理ファイルパスを解決します。
    /// </summary>
    /// <param name="webRoot"><c>wwwroot</c> ルートディレクトリの絶対パス。</param>
    /// <param name="relativePath">正規化済み相対パス。</param>
    /// <returns>安全な絶対パス。</returns>
    /// <remarks>
    /// 注意点：<c>wwwroot</c> 外を指すパスは <see cref="InvalidOperationException"/> を送出します。
    /// </remarks>
    public static string ResolveSafePhysicalPath(string webRoot, string relativePath)
    {
        string rootFull = Path.GetFullPath(webRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(Path.Combine(rootFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"wwwroot 外のパス参照は許可されていません: {relativePath}");
        }

        return candidate;
    }

    private static IReadOnlyList<WebUiAssetFile> LoadExternalFilesUnder(string subFolder, string searchPattern)
    {
        string webRoot = FindWebRootDirectory();
        string targetDir = Path.Combine(webRoot, subFolder);
        if (!Directory.Exists(targetDir))
        {
            return Array.Empty<WebUiAssetFile>();
        }

        return Directory.EnumerateFiles(targetDir, searchPattern, SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(fullPath =>
            {
                string relPath = Path.GetRelativePath(webRoot, fullPath).Replace('\\', '/');
                return new WebUiAssetFile(relPath, fullPath, File.ReadAllText(fullPath, Encoding.UTF8));
            })
            .ToArray();
    }

    private static bool TryNormalizeLocalAssetHref(string rawHref, out string relativePath)
    {
        relativePath = string.Empty;
        string trimmed = rawHref.Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int qIdx = trimmed.IndexOf('?');
        if (qIdx >= 0)
        {
            trimmed = trimmed[..qIdx];
        }

        int hIdx = trimmed.IndexOf('#');
        if (hIdx >= 0)
        {
            trimmed = trimmed[..hIdx];
        }

        trimmed = trimmed.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        relativePath = trimmed;
        return true;
    }

    [GeneratedRegex(@"<script(?<attrs>[^>]*)>(?<body>[\s\S]*?)</script>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTagRegex();

    [GeneratedRegex(@"<style(?<attrs>[^>]*)>(?<body>[\s\S]*?)</style>", RegexOptions.IgnoreCase)]
    private static partial Regex StyleTagRegex();

    [GeneratedRegex(@"<link\b(?<attrs>[^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTagRegex();

    [GeneratedRegex(@"\brel\s*=\s*[""'](?<value>[^""']*)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex RelAttrRegex();

    [GeneratedRegex(@"\bhref\s*=\s*[""'](?<value>[^""']*)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex HrefAttrRegex();

    [GeneratedRegex(@"\bsrc\s*=\s*[""'](?<value>[^""']*)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex SrcAttrRegex();
}

/// <summary>
/// [WebUiInlineBlock] HTML 内のインライン <c>&lt;script&gt;</c> または <c>&lt;style&gt;</c> ブロック情報を保持します。
/// </summary>
public sealed record WebUiInlineBlock(string Content, int StartLineInHtml);

/// <summary>
/// [WebUiAssetFile] <c>wwwroot</c> 配下に存在する外部 CSS / JS ファイル情報を保持します。
/// </summary>
public sealed record WebUiAssetFile(string RelativePath, string FullPath, string Content);

/// <summary>
/// [WebUiScriptSegment] HTML 読み込み順の単一 JavaScript セグメント（インラインまたは外部ファイル）情報を保持します。
/// </summary>
public sealed record WebUiScriptSegment(string SourceName, string Content, int StartLineInSource, bool IsInline);

