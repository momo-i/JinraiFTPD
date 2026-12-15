// ============================================================================
// ファイル名 : AppVersionInfo.cs
// 機能概要   : アセンブリメタデータから JinraiFTPD の統一バージョン文字列を取得する共通ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-15
// 更新日     : 2026-12-15
// ============================================================================

using System.Reflection;

namespace JinraiFTPD.Core;

/// <summary>
/// [AppVersionInfo] リポジトリルートの VERSION からビルド時注入されるアプリケーションバージョンを一元解決します。
/// </summary>
public static class AppVersionInfo
{
    /// <summary>
    /// アセンブリ属性からバージョンが取得できない場合のみ使用されるフォールバック値。
    /// </summary>
    public const string UnknownVersionFallback = "0.0.0";

    /// <summary>
    /// [Current] 現在のプロセス（<see cref="AppVersionInfo"/> アセンブリ）のクリーンなバージョン文字列を取得します。
    /// </summary>
    public static string Current { get; } = Resolve(typeof(AppVersionInfo).Assembly);

    /// <summary>
    /// [Resolve] 指定されたアセンブリからビルドメタデータ（<c>+commitHash</c>）を除いた表示用バージョン文字列を取得します。
    /// </summary>
    /// <param name="assembly">対象アセンブリ（<see langword="null"/> 可）。</param>
    /// <param name="fallback">取得できない場合のフォールバックバージョン文字列。</param>
    /// <returns>クリーンなバージョン文字列。</returns>
    public static string Resolve(Assembly? assembly, string fallback = UnknownVersionFallback)
    {
        if (assembly is null)
        {
            return fallback;
        }

        string? infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            string clean = (plusIdx > 0 ? infoVer[..plusIdx] : infoVer).Trim();
            if (!string.IsNullOrWhiteSpace(clean))
            {
                return clean;
            }
        }

        return assembly.GetName().Version?.ToString(3) ?? fallback;
    }
}
