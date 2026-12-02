// ============================================================================
// ファイル名 : VirtualPath.cs
// 機能概要   : 仮想ファイルシステム上の正規化済み仮想パス値型を定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Core;

/// <summary>
/// 先頭スラッシュ付き・末尾スラッシュなし（ルート "/" を除く）の正規化済み仮想パスを表す値型。
/// </summary>
public readonly record struct VirtualPath
{
    public static readonly VirtualPath Root = new("/");

    public string Value { get; }

    /// <summary>
    /// [VirtualPath] 指定されたパス文字列を正規化して <see cref="VirtualPath"/> を初期化します。
    /// </summary>
    /// <param name="value">元の仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：null または空白文字のみの場合はルートパス "/" として初期化します。バックスラッシュは "/" に変換されます。
    /// </remarks>
    public VirtualPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Value = "/";
            return;
        }

        string normalized = value.Replace('\\', '/');
        if (!normalized.StartsWith('/'))
        {
            normalized = "/" + normalized;
        }

        if (normalized.Length > 1 && normalized.EndsWith('/'))
        {
            normalized = normalized.TrimEnd('/');
        }

        Value = normalized;
    }

    public bool IsRoot => Value == "/";

    public string FileName
    {
        get
        {
            if (IsRoot)
            {
                return string.Empty;
            }

            int idx = Value.LastIndexOf('/');
            return idx >= 0 ? Value[(idx + 1)..] : Value;
        }
    }

    public VirtualPath Parent
    {
        get
        {
            if (IsRoot)
            {
                return Root;
            }

            int idx = Value.LastIndexOf('/');
            return idx <= 0 ? Root : new VirtualPath(Value[..idx]);
        }
    }

    /// <summary>
    /// [GetAncestorPaths] ルートから現在の仮想パス自身までを含む祖先パスの一覧を階層順に取得します。
    /// </summary>
    /// <returns>ルート "/" から現在のパスまでの文字列リスト。</returns>
    /// <remarks>
    /// 注意点：ACL 継承評価などで使用するため、浅い階層から順に返却します。
    /// </remarks>
    public IReadOnlyList<string> GetAncestorPaths()
    {
        if (IsRoot)
        {
            return ["/"];
        }

        var ancestors = new List<string> { "/" };
        int index = 1;
        while (index < Value.Length)
        {
            int nextSlash = Value.IndexOf('/', index);
            if (nextSlash < 0)
            {
                ancestors.Add(Value);
                break;
            }

            ancestors.Add(Value[..nextSlash]);
            index = nextSlash + 1;
        }

        return ancestors;
    }

    /// <summary>
    /// [ToString] 正規化済みの仮想パス文字列を返します。
    /// </summary>
    /// <returns>仮想パス文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override string ToString() => Value;
}
