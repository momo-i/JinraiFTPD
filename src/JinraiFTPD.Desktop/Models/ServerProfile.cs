// ============================================================================
// ファイル名 : ServerProfile.cs
// 機能概要   : 管理対象サーバーの接続プロファイル定義とローカル JSON 永続化ストア
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Text.Json;

namespace JinraiFTPD.Desktop.Models;

/// <summary>
/// 管理コンソールが接続するサーバープロファイル情報を保持するレコードです。
/// </summary>
public sealed record ServerProfile(
    Guid Id,
    string Name,
    string BaseUrl,
    string Username,
    string KeyIdentifier,
    bool IsLocalLoopback)
{
    /// <summary>
    /// [IsValidHttpsUrl] 指定された文字列が有効な HTTPS スキームの絶対 URI であるかを検証します。
    /// </summary>
    /// <param name="url">検証対象の URL 文字列。</param>
    /// <returns>有効な HTTPS の絶対 URI であれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：null または空文字列が渡された場合は false を返します。
    /// </remarks>
    public static bool IsValidHttpsUrl(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// サーバープロファイル一覧をローカル JSON ファイルへ読み書きする永続化ストアクラスです。
/// </summary>
public sealed class ProfileStore
{
    private readonly string _filePath;

    /// <summary>
    /// [ProfileStore] 保存先ファイルパスを指定してストアを初期化します。
    /// </summary>
    /// <param name="filePath">プロファイル JSON の保存先パス。省略時は LocalApplicationData 配下の既定パスを使用します。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public ProfileStore(string? filePath = null)
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _filePath = filePath ?? Path.Combine(appData, "JinraiFTPD", "profiles.json");
    }

    /// <summary>
    /// [LoadAsync] 保存済みプロファイル一覧を JSON ファイルから非同期で読み込みます。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>読み込んだプロファイル一覧。ファイルが存在しない場合は空のリストを返します。</returns>
    /// <remarks>
    /// 注意点：JSON デシリアライズ失敗時は JsonException が発生する可能性があります。
    /// </remarks>
    public async Task<IReadOnlyList<ServerProfile>> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        await using FileStream fs = File.OpenRead(_filePath);
        List<ServerProfile>? list = await JsonSerializer.DeserializeAsync<List<ServerProfile>>(fs, cancellationToken: ct);
        return list ?? [];
    }

    /// <summary>
    /// [SaveAsync] プロファイル一覧を JSON 形式でファイルへ非同期保存します。
    /// </summary>
    /// <param name="profiles">保存するプロファイルの一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期保存処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：親ディレクトリが存在しない場合は自動作成し、既存ファイルは上書きします。
    /// </remarks>
    public async Task SaveAsync(IReadOnlyList<ServerProfile> profiles, CancellationToken ct = default)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using FileStream fs = File.Create(_filePath);
        await JsonSerializer.SerializeAsync(fs, profiles, cancellationToken: ct);
    }
}

