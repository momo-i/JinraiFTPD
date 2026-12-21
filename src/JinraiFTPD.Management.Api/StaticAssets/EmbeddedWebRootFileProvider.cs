// ============================================================================
// ファイル名 : EmbeddedWebRootFileProvider.cs
// 機能概要   : wwwroot 配下の埋め込みリソースをゼロ依存・正規化済みパスで配信する IFileProvider 実装
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace JinraiFTPD.Management.Api.StaticAssets;

/// <summary>
/// [EmbeddedWebRootFileProvider] アセンブリに埋め込まれた <c>wwwroot/</c> 静的アセットを、
/// 外部 NuGet パッケージ不要で安全に読み取り配信する <see cref="IFileProvider"/> 実装です。
/// </summary>
public sealed class EmbeddedWebRootFileProvider : IFileProvider
{
    private readonly Assembly _assembly;
    private readonly string _normalizedPrefix;
    private readonly DateTimeOffset _lastModified;
    private readonly FrozenDictionary<string, EmbeddedAssetEntry> _entries;

    /// <summary>
    /// [EmbeddedWebRootFileProvider] 指定アセンブリから <paramref name="resourcePrefix"/> 配下の埋め込みリソースを列挙し、
    /// 大文字小文字を区別しない <see cref="FrozenDictionary{TKey,TValue}"/> へ登録します。
    /// </summary>
    /// <param name="assembly">埋め込みリソースを保持する対象アセンブリ。</param>
    /// <param name="resourcePrefix">リソース論理名のプレフィックス（既定：<c>wwwroot</c>）。</param>
    /// <param name="lastModifiedUtc">応答 <c>Last-Modified</c> に使用する固定 UTC 日時（省略時はアセンブリ更新時刻または起動時刻）。</param>
    /// <remarks>
    /// 注意点：Windows / Linux 間の区切り文字差（<c>\</c> と <c>/</c>）はすべて <c>/</c> へ正規化して登録します。
    /// </remarks>
    public EmbeddedWebRootFileProvider(
        Assembly assembly,
        string resourcePrefix = "wwwroot",
        DateTimeOffset? lastModifiedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        _assembly = assembly;
        _normalizedPrefix = NormalizePrefix(resourcePrefix);
        _lastModified = TruncateToWholeSeconds(lastModifiedUtc ?? ResolveAssemblyLastModifiedUtc(assembly));

        var map = new Dictionary<string, EmbeddedAssetEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (string manifestName in assembly.GetManifestResourceNames())
        {
            if (!TryExtractRelativeAssetPath(manifestName, _normalizedPrefix, out string relativePath))
            {
                continue;
            }

            long length = 0;
            using (Stream? stream = assembly.GetManifestResourceStream(manifestName))
            {
                if (stream is null)
                {
                    continue;
                }

                length = stream.Length;
            }

            string fileName = relativePath;
            int lastSlash = relativePath.LastIndexOf('/');
            if (lastSlash >= 0)
            {
                fileName = relativePath[(lastSlash + 1)..];
            }

            map[relativePath] = new EmbeddedAssetEntry(manifestName, relativePath, fileName, length);
        }

        _entries = map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 登録済みの埋め込みアセット相対パス一覧（<c>/</c> 区切り・先頭スラッシュなし）を取得します。
    /// </summary>
    public IReadOnlyCollection<string> ResourcePaths => _entries.Keys;

    /// <summary>
    /// [GetFileInfo] 指定された相対パスの埋め込みファイル情報を取得します。
    /// </summary>
    /// <param name="subpath">リクエストされた静的ファイルパス（例：<c>/index.html</c>、<c>css/app.css</c>）。</param>
    /// <returns>存在する場合は <see cref="EmbeddedAssetFileInfo"/>、不正または未存在の場合は <see cref="NotFoundFileInfo"/>。</returns>
    /// <remarks>
    /// 注意点：<c>..</c>、<c>.</c> セグメント、NUL・制御文字、バックスラッシュ、コロン、先頭の連続スラッシュを含むパスはすべて拒否します。
    /// </remarks>
    public IFileInfo GetFileInfo(string subpath)
    {
        if (!TryNormalizeSubpath(subpath, allowEmpty: false, out string normalized))
        {
            return new NotFoundFileInfo(subpath ?? string.Empty);
        }

        if (_entries.TryGetValue(normalized, out EmbeddedAssetEntry? entry))
        {
            return new EmbeddedAssetFileInfo(_assembly, entry, _lastModified);
        }

        return new NotFoundFileInfo(subpath);
    }

    /// <summary>
    /// [GetDirectoryContents] 指定ディレクトリ直下の埋め込みファイルおよび仮想サブディレクトリ一覧を返します。
    /// </summary>
    /// <param name="subpath">ディレクトリ相対パス（ルートは <c>""</c> または <c>"/"</c>）。</param>
    /// <returns>配下要素が存在する場合は一覧、不正または未存在の場合は <see cref="NotFoundDirectoryContents.Singleton"/>。</returns>
    /// <remarks>
    /// 注意点：ディレクトリ走査時もパストラバーサルおよび不正文字を厳格に拒否します。
    /// </remarks>
    public IDirectoryContents GetDirectoryContents(string subpath)
    {
        if (!TryNormalizeSubpath(subpath, allowEmpty: true, out string normalized))
        {
            return NotFoundDirectoryContents.Singleton;
        }

        string dirPrefix = normalized.Length == 0 ? string.Empty : normalized + "/";
        var children = new Dictionary<string, IFileInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (EmbeddedAssetEntry entry in _entries.Values)
        {
            if (dirPrefix.Length > 0 && !entry.RelativePath.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string remainder = entry.RelativePath[dirPrefix.Length..];
            int slashIndex = remainder.IndexOf('/');
            if (slashIndex < 0)
            {
                children[entry.Name] = new EmbeddedAssetFileInfo(_assembly, entry, _lastModified);
            }
            else
            {
                string childDirName = remainder[..slashIndex];
                if (!children.ContainsKey(childDirName))
                {
                    children[childDirName] = new VirtualDirectoryFileInfo(childDirName, _lastModified);
                }
            }
        }

        if (normalized.Length > 0 && children.Count == 0)
        {
            return NotFoundDirectoryContents.Singleton;
        }

        return new EnumerableDirectoryContents(children.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>
    /// [Watch] 埋め込みリソースは実行中に変化しないため、常に <see cref="NullChangeToken.Singleton"/> を返します。
    /// </summary>
    /// <param name="filter">監視対象フィルタ（未使用）。</param>
    /// <returns><see cref="NullChangeToken.Singleton"/>。</returns>
    /// <remarks>
    /// 注意点：開発時の物理ファイル監視は <see cref="CompositeFileProvider"/> 側の <see cref="PhysicalFileProvider"/> が担います。
    /// </remarks>
    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

    /// <summary>
    /// [TryExtractRelativeAssetPath] マニフェストリソース名から区切り文字を正規化し、プレフィックス以降の相対パスを抽出します。
    /// </summary>
    /// <param name="manifestResourceName">アセンブリ内のマニフェストリソース名。</param>
    /// <param name="normalizedPrefix">末尾スラッシュ付きの正規化済みプレフィックス（例：<c>wwwroot/</c>）。</param>
    /// <param name="relativePath">抽出された正規化済み相対パス。</param>
    /// <returns>プレフィックスに一致し安全な相対パスである場合は <c>true</c>。</returns>
    /// <remarks>
    /// 注意点：単体テストから Windows / Linux 区切り混在の正規化ロジックを直接検証できるよう <c>internal</c> で公開します。
    /// </remarks>
    internal static bool TryExtractRelativeAssetPath(
        string manifestResourceName,
        string normalizedPrefix,
        out string relativePath)
    {
        relativePath = string.Empty;
        if (string.IsNullOrWhiteSpace(manifestResourceName))
        {
            return false;
        }

        string normalized = manifestResourceName.Replace('\\', '/');
        if (!normalized.StartsWith(normalizedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string candidate = normalized[normalizedPrefix.Length..];
        if (!TryNormalizeSubpath(candidate, allowEmpty: false, out relativePath))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// [TryNormalizeSubpath] リクエストされた相対パスを検証・正規化します。
    /// </summary>
    /// <param name="subpath">入力パス。</param>
    /// <param name="allowEmpty">ルートディレクトリ表現（空文字列または <c>"/"</c>）を許可する場合は <c>true</c>。</param>
    /// <param name="normalized">正規化済みパス（先頭スラッシュなし・<c>/</c> 区切り）。</param>
    /// <returns>安全なパスの場合は <c>true</c>、拒否対象の場合は <c>false</c>。</returns>
    /// <remarks>
    /// 注意点：制御文字・NUL・バックスラッシュ・コロン・連続スラッシュ・<c>.</c>/<c>..</c> セグメント・末尾スラッシュを拒否します。
    /// </remarks>
    private static bool TryNormalizeSubpath(string? subpath, bool allowEmpty, out string normalized)
    {
        normalized = string.Empty;
        if (subpath is null)
        {
            return false;
        }

        if (subpath.Length == 0 || subpath == "/")
        {
            return allowEmpty;
        }

        foreach (char c in subpath)
        {
            if (c == '\0' || char.IsControl(c) || c == '\\' || c == ':')
            {
                return false;
            }
        }

        if (subpath.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        string trimmed = subpath.StartsWith('/') ? subpath[1..] : subpath;
        if (trimmed.Length == 0)
        {
            return allowEmpty;
        }

        if (trimmed.EndsWith('/'))
        {
            if (!allowEmpty)
            {
                return false;
            }

            trimmed = trimmed[..^1];
            if (trimmed.Length == 0)
            {
                return true;
            }
        }

        string[] segments = trimmed.Split('/');
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                return false;
            }
        }

        normalized = trimmed;
        return true;
    }

    /// <summary>
    /// [NormalizePrefix] リソースプレフィックスを末尾 <c>/</c> 付きへ正規化します。
    /// </summary>
    /// <param name="resourcePrefix">入力プレフィックス。</param>
    /// <returns>正規化済みプレフィックス。</returns>
    /// <remarks>
    /// 注意点：空や空白のみは <see cref="ArgumentException"/> を送出します。
    /// </remarks>
    private static string NormalizePrefix(string resourcePrefix)
    {
        if (string.IsNullOrWhiteSpace(resourcePrefix))
        {
            throw new ArgumentException("リソースプレフィックスを空にすることはできません。", nameof(resourcePrefix));
        }

        string normalized = resourcePrefix.Trim().Replace('\\', '/').Trim('/');
        if (normalized.Length == 0)
        {
            throw new ArgumentException("リソースプレフィックスに有効なパス文字が含まれていません。", nameof(resourcePrefix));
        }

        return normalized + "/";
    }

    /// <summary>
    /// [ResolveAssemblyLastModifiedUtc] アセンブリまたは実行ファイルの最終更新時刻（UTC）を取得します。
    /// </summary>
    /// <param name="assembly">対象アセンブリ。</param>
    /// <returns>解決された UTC 日時（取得不能時は現在 UTC 時刻）。</returns>
    /// <remarks>
    /// 注意点：単一実行ファイル発行時は <c>assembly.Location</c> が空文字になるため <c>Environment.ProcessPath</c> へフォールバックします。
    /// </remarks>
    private static DateTimeOffset ResolveAssemblyLastModifiedUtc(Assembly assembly)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(assembly.Location) && File.Exists(assembly.Location))
            {
                return new DateTimeOffset(File.GetLastWriteTimeUtc(assembly.Location), TimeSpan.Zero);
            }

            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
            {
                return new DateTimeOffset(File.GetLastWriteTimeUtc(processPath), TimeSpan.Zero);
            }
        }
        catch
        {
            // ファイル時刻取得に失敗した場合は現在 UTC 時刻へフォールバック
        }

        return DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// [TruncateToWholeSeconds] HTTP の <c>Last-Modified</c> / <c>If-Modified-Since</c> 比較と整合させるためミリ秒以下を切り捨てます。
    /// </summary>
    /// <param name="value">元の <see cref="DateTimeOffset"/>。</param>
    /// <returns>秒単位に切り捨てられた UTC の <see cref="DateTimeOffset"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static DateTimeOffset TruncateToWholeSeconds(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        long ticks = utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond);
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    private sealed record EmbeddedAssetEntry(
        string ManifestName,
        string RelativePath,
        string Name,
        long Length);

    private sealed class EmbeddedAssetFileInfo(
        Assembly assembly,
        EmbeddedAssetEntry entry,
        DateTimeOffset lastModified) : IFileInfo
    {
        public bool Exists => true;
        public long Length => entry.Length;
        public string? PhysicalPath => null;
        public string Name => entry.Name;
        public DateTimeOffset LastModified => lastModified;
        public bool IsDirectory => false;

        /// <summary>
        /// [CreateReadStream] 呼び出しごとに独立した埋め込みリソース読み取りストリームを返します。
        /// </summary>
        /// <returns>新しい読み取り専用 <see cref="Stream"/>。</returns>
        /// <remarks>
        /// 注意点：ストリームの破棄責任は呼び出し元にあります。
        /// </remarks>
        public Stream CreateReadStream()
        {
            Stream? stream = assembly.GetManifestResourceStream(entry.ManifestName);
            return stream ?? throw new FileNotFoundException(
                $"埋め込みリソース '{entry.ManifestName}' を取得できませんでした。",
                entry.RelativePath);
        }
    }

    private sealed class VirtualDirectoryFileInfo(string name, DateTimeOffset lastModified) : IFileInfo
    {
        public bool Exists => true;
        public long Length => -1;
        public string? PhysicalPath => null;
        public string Name => name;
        public DateTimeOffset LastModified => lastModified;
        public bool IsDirectory => true;

        /// <summary>
        /// [CreateReadStream] 仮想ディレクトリのため常に例外を送出します。
        /// </summary>
        /// <returns>戻り値なし（常に例外送出）。</returns>
        /// <remarks>
        /// 注意点：呼び出し前に <see cref="IsDirectory"/> を確認してください。
        /// </remarks>
        public Stream CreateReadStream() =>
            throw new InvalidOperationException("ディレクトリに対して読み取りストリームは作成できません。");
    }

    private sealed class EnumerableDirectoryContents(IReadOnlyList<IFileInfo> entries) : IDirectoryContents
    {
        public bool Exists => true;

        /// <summary>
        /// [GetEnumerator] ディレクトリ直下の <see cref="IFileInfo"/> 列挙子を返します。
        /// </summary>
        /// <returns>ファイル情報の列挙子。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public IEnumerator<IFileInfo> GetEnumerator() => entries.GetEnumerator();

        /// <summary>
        /// [GetEnumerator] 非ジェネリックの列挙子を返します。
        /// </summary>
        /// <returns>非ジェネリック列挙子。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

