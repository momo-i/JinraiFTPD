// ============================================================================
// ファイル名 : DesktopSettingsStore.cs
// 機能概要   : Desktop 管理アプリの接続先サーバー URL 履歴およびローカル設定を JSON 永続化するストアサービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json;
using JinraiFTPD.Core.Configuration;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// [DesktopSettingsData] ローカル設定ファイル（<c>desktop-settings.json</c>）へ永続化する設定モデルです。
/// </summary>
/// <param name="ServerUrlHistory">接続成功順に保持される管理サーバー URL 履歴一覧。</param>
/// <param name="LastConnectedServerUrl">最後に接続成功した管理サーバー URL。</param>
/// <param name="WindowPlacement">最後に保存されたメインウィンドウのサイズ・位置・最大化状態（未保存時は null）。</param>
public sealed record DesktopSettingsData(
    IReadOnlyList<string> ServerUrlHistory,
    string? LastConnectedServerUrl = null,
    DesktopWindowPlacement? WindowPlacement = null);

/// <summary>
/// [DesktopSettingsStore] Desktop アプリの接続先サーバー URL 履歴の正規化・最大件数制限・重複先頭移動・個別削除・JSON 永続化を担うクラスです。
/// </summary>
public sealed class DesktopSettingsStore
{
    /// <summary>履歴が空のときに使用する既定の管理サーバー URL。</summary>
    public const string DefaultServerUrl = "https://127.0.0.1:8443";

    /// <summary>接続先サーバー URL 履歴の最大保持件数。</summary>
    public const int MaxHistoryCount = 20;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _filePath;
    private readonly IReadOnlyList<string> _serverConfigCandidatePaths;
    private readonly object _sync = new();

    /// <summary>
    /// [DesktopSettingsStore] 指定された保存先ファイルパス（省略時は既定の LocalApplicationData 配下）でストアを初期化します。
    /// </summary>
    /// <param name="filePath">設定ファイル <c>desktop-settings.json</c> のパス（null の場合は <c>%LOCALAPPDATA%/JinraiFTPD/desktop-settings.json</c>）。</param>
    /// <param name="serverConfigCandidatePaths">ローカルサーバーの既定管理ポート解決に参照する <c>server-config.json</c> 候補パス一覧（null の場合は標準候補を使用）。</param>
    /// <remarks>
    /// 注意点：設定ファイルへの読み書き失敗時も例外でアプリを停止させない設計となっています。
    /// </remarks>
    public DesktopSettingsStore(string? filePath = null, IEnumerable<string>? serverConfigCandidatePaths = null)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            _filePath = filePath;
            _serverConfigCandidatePaths = serverConfigCandidatePaths is not null
                ? serverConfigCandidatePaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray()
                : [Path.Combine(Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty, ServerPortConfigStore.FileName)];
        }
        else
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _filePath = Path.Combine(localAppData, "JinraiFTPD", "desktop-settings.json");
            _serverConfigCandidatePaths = serverConfigCandidatePaths is not null
                ? serverConfigCandidatePaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray()
                : GetDefaultServerConfigCandidatePaths();
        }
    }

    /// <summary>
    /// [GetDefaultServerConfigCandidatePaths] ローカル環境に保存された <c>server-config.json</c> の標準探索候補パス一覧を返します。
    /// </summary>
    /// <returns>探索順の候補ファイルパス一覧。</returns>
    public static IReadOnlyList<string> GetDefaultServerConfigCandidatePaths()
    {
        string commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return
        [
            Path.Combine(Directory.GetCurrentDirectory(), "data", ServerPortConfigStore.FileName),
            Path.Combine(AppContext.BaseDirectory, "data", ServerPortConfigStore.FileName),
            Path.Combine(commonAppData, "JinraiFTPD", "data", ServerPortConfigStore.FileName),
            ServerPortConfigStore.LinuxDefaultConfigPath,
            Path.Combine("/var/lib/jinraiftpd", ServerPortConfigStore.FileName),
        ];
    }

    /// <summary>
    /// [ResolveDefaultLocalServerUrl] 候補パスから <c>server-config.json</c> を探索し、<c>ManagementPort</c> に追従したローカル接続 URL を返します。
    /// </summary>
    /// <param name="candidateConfigPaths">探索する <c>server-config.json</c> 候補パス（省略時は標準候補を使用）。</param>
    /// <returns>設定が存在する場合は <c>https://localhost:&lt;ManagementPort&gt;</c>、存在しない場合は <see cref="DefaultServerUrl"/>。</returns>
    public static string ResolveDefaultLocalServerUrl(IEnumerable<string>? candidateConfigPaths = null)
    {
        IEnumerable<string> candidates = candidateConfigPaths ?? GetDefaultServerConfigCandidatePaths();
        foreach (string candidate in candidates)
        {
            if (ServerPortConfigStore.TryLoad(candidate, out ServerPortConfig? cfg)
                && cfg is not null
                && cfg.ManagementPort is >= 1 and <= 65_535)
            {
                return $"https://localhost:{cfg.ManagementPort}";
            }
        }

        return DefaultServerUrl;
    }

    /// <summary>
    /// [GetDefaultLocalServerUrl] このストアに構成された <c>server-config.json</c> 探索候補に基づき既定ローカル接続 URL を返します。
    /// </summary>
    /// <returns>ローカル接続先の既定 URL。</returns>
    public string GetDefaultLocalServerUrl() => ResolveDefaultLocalServerUrl(_serverConfigCandidatePaths);

    /// <summary>
    /// [FilePath] 現在使用している設定ファイルパスを取得します。
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// [NormalizeServerUrl] 入力されたサーバー URL の前後空白および末尾スラッシュを正規化し、絶対 URI はスキーム・ホストを小文字統一します。
    /// </summary>
    /// <param name="rawUrl">正規化対象の URL 文字列。</param>
    /// <returns>正規化後の URL 文字列。空白のみ・null の場合は空文字列。</returns>
    /// <remarks>
    /// 注意点：パスなしのルート指定（<c>https://host:8443/</c>）も末尾スラッシュなしの標準形へ揃えます。
    /// </remarks>
    public static string NormalizeServerUrl(string? rawUrl)
    {
        string trimmed = (rawUrl ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
            !string.IsNullOrWhiteSpace(uri.Scheme) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            string normalized = uri
                .GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.Unescaped)
                .TrimEnd('/');
            return string.IsNullOrEmpty(normalized) ? trimmed.TrimEnd('/') : normalized;
        }

        return trimmed.TrimEnd('/');
    }

    /// <summary>
    /// [ContainsUrl] 指定した履歴コレクション内に正規化後一致する URL が存在するかを判定します。
    /// </summary>
    /// <param name="history">保存済みの URL 履歴一覧。</param>
    /// <param name="candidateUrl">判定対象の URL 文字列。</param>
    /// <returns>一致するエントリが存在する場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：空白のみまたは無効入力時は <see langword="false"/> を返却します。
    /// </remarks>
    public static bool ContainsUrl(IEnumerable<string> history, string? candidateUrl)
    {
        ArgumentNullException.ThrowIfNull(history);
        string normalizedCandidate = NormalizeServerUrl(candidateUrl);
        if (string.IsNullOrEmpty(normalizedCandidate))
        {
            return false;
        }

        foreach (string item in history)
        {
            if (string.Equals(NormalizeServerUrl(item), normalizedCandidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [LoadDataCore] <c>desktop-settings.json</c> 全体を読み込みます。未存在・破損・I/O 失敗時は null を返します。
    /// </summary>
    /// <returns>読み込みに成功した設定データ、失敗または未存在時は null。</returns>
    private DesktopSettingsData? LoadDataCore()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return null;
            }

            string json = File.ReadAllText(_filePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JsonSerializer.Deserialize<DesktopSettingsData>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [SaveDataCore] 指定された設定データ全体を JSON ファイルへ安全に書き込みます。
    /// </summary>
    /// <param name="data">保存対象の設定データ。</param>
    /// <returns>書き込み成功時は true、I/O 失敗時は false。</returns>
    private bool SaveDataCore(DesktopSettingsData data)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(data, JsonOpts);
            File.WriteAllText(_filePath, json);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [Load] <c>desktop-settings.json</c> から接続先サーバー URL 履歴を安全に読み込みます。
    /// </summary>
    /// <returns>正規化・重複排除・件数制限済みの履歴一覧。未存在や破損・例外発生時は空リスト。</returns>
    /// <remarks>
    /// 注意点：JSON 破損や I/O 権限エラーが発生しても例外を外へ投げず、空リストへ安全にフォールバックします。
    /// </remarks>
    public IReadOnlyList<string> Load()
    {
        lock (_sync)
        {
            DesktopSettingsData? data = LoadDataCore();
            if (data?.ServerUrlHistory is null)
            {
                return [];
            }

            return NormalizeHistoryList(data.ServerUrlHistory);
        }
    }

    /// <summary>
    /// [Save] 指定された履歴一覧を正規化・件数制限の上で <c>desktop-settings.json</c> へ保存します。
    /// </summary>
    /// <param name="history">保存対象のサーバー URL 履歴一覧。</param>
    /// <returns>書き込みに成功した場合は <see langword="true"/>、I/O 例外等で失敗した場合は <see langword="false"/>。</returns>
    /// <remarks>
    /// 注意点：既存のウィンドウ配置情報（WindowPlacement）を保持したまま履歴のみを更新します。
    /// </remarks>
    public bool Save(IEnumerable<string> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        IReadOnlyList<string> normalized = NormalizeHistoryList(history);
        lock (_sync)
        {
            DesktopSettingsData? existing = LoadDataCore();
            var data = new DesktopSettingsData(
                ServerUrlHistory: normalized,
                LastConnectedServerUrl: normalized.Count > 0 ? normalized[0] : null,
                WindowPlacement: existing?.WindowPlacement);
            return SaveDataCore(data);
        }
    }

    /// <summary>
    /// [LoadWindowPlacement] <c>desktop-settings.json</c> から保存済みウィンドウ配置を安全に読み込みます。
    /// </summary>
    /// <returns>有効な配置情報が存在する場合は <see cref="DesktopWindowPlacement"/>、未保存・破損・異常値の場合は null。</returns>
    /// <remarks>
    /// 注意点：JSON 破損や I/O 失敗時は例外を送出せず null を返します。WindowState は Normal / Maximized へ正規化されます。
    /// </remarks>
    public DesktopWindowPlacement? LoadWindowPlacement()
    {
        lock (_sync)
        {
            DesktopWindowPlacement? wp = LoadDataCore()?.WindowPlacement;
            if (wp is null
                || double.IsNaN(wp.Width) || double.IsInfinity(wp.Width) || wp.Width <= 0
                || double.IsNaN(wp.Height) || double.IsInfinity(wp.Height) || wp.Height <= 0)
            {
                return null;
            }

            return wp with
            {
                WindowState = DesktopWindowPlacementHelper.NormalizeWindowStateForSave(wp.WindowState),
            };
        }
    }

    /// <summary>
    /// [SaveWindowPlacement] 既存の接続先 URL 履歴を保持しつつ、ウィンドウサイズ・位置・最大化状態を保存します。
    /// </summary>
    /// <param name="placement">保存するウィンドウ配置情報。</param>
    /// <returns>書き込みに成功した場合は true、無効値や I/O 例外で失敗した場合は false。</returns>
    /// <remarks>
    /// 注意点：Minimized 状態は Normal に正規化して保存します。例外は外部へ送出しません。
    /// </remarks>
    public bool SaveWindowPlacement(DesktopWindowPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        if (double.IsNaN(placement.Width) || double.IsInfinity(placement.Width) || placement.Width <= 0
            || double.IsNaN(placement.Height) || double.IsInfinity(placement.Height) || placement.Height <= 0)
        {
            return false;
        }

        var normalizedPlacement = placement with
        {
            WindowState = DesktopWindowPlacementHelper.NormalizeWindowStateForSave(placement.WindowState),
        };

        lock (_sync)
        {
            DesktopSettingsData? existing = LoadDataCore();
            IReadOnlyList<string> history = existing?.ServerUrlHistory is not null
                ? NormalizeHistoryList(existing.ServerUrlHistory)
                : [];
            var data = new DesktopSettingsData(
                ServerUrlHistory: history,
                LastConnectedServerUrl: existing?.LastConnectedServerUrl ?? (history.Count > 0 ? history[0] : null),
                WindowPlacement: normalizedPlacement);
            return SaveDataCore(data);
        }
    }

    /// <summary>
    /// [RecordSuccessfulConnection] 接続に成功した URL を正規化し、既存重複を除去した上で先頭へ追加して永続化します。
    /// </summary>
    /// <param name="currentHistory">現在のメモリ上履歴一覧。</param>
    /// <param name="rawUrl">接続に成功したサーバー URL。</param>
    /// <returns>更新・保存後の履歴一覧。</returns>
    /// <remarks>
    /// 注意点：履歴件数は最大 <see cref="MaxHistoryCount"/>（20 件）に制限されます。
    /// </remarks>
    public IReadOnlyList<string> RecordSuccessfulConnection(IEnumerable<string> currentHistory, string? rawUrl)
    {
        ArgumentNullException.ThrowIfNull(currentHistory);
        string normalized = NormalizeServerUrl(rawUrl);
        if (string.IsNullOrEmpty(normalized))
        {
            return NormalizeHistoryList(currentHistory);
        }

        var updated = new List<string> { normalized };
        foreach (string item in currentHistory)
        {
            string existing = NormalizeServerUrl(item);
            if (!string.IsNullOrEmpty(existing) &&
                !string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
            {
                updated.Add(existing);
            }

            if (updated.Count >= MaxHistoryCount)
            {
                break;
            }
        }

        Save(updated);
        return updated;
    }

    /// <summary>
    /// [RemoveFromHistory] 指定 URL（正規化比較）と一致する項目のみを履歴から削除し永続化します。
    /// </summary>
    /// <param name="currentHistory">現在の履歴一覧。</param>
    /// <param name="rawUrl">削除対象の URL 文字列。</param>
    /// <returns>削除有無、正規化後の削除 URL、および更新後履歴一覧のタプル。</returns>
    /// <remarks>
    /// 注意点：一致する項目が存在しない場合はファイルを書き換えません。
    /// </remarks>
    public (bool Removed, string RemovedUrl, IReadOnlyList<string> UpdatedHistory) RemoveFromHistory(
        IEnumerable<string> currentHistory,
        string? rawUrl)
    {
        ArgumentNullException.ThrowIfNull(currentHistory);
        IReadOnlyList<string> existing = NormalizeHistoryList(currentHistory);
        string target = NormalizeServerUrl(rawUrl);
        if (string.IsNullOrEmpty(target))
        {
            return (false, string.Empty, existing);
        }

        var filtered = new List<string>(existing.Count);
        bool removed = false;
        foreach (string item in existing)
        {
            if (string.Equals(item, target, StringComparison.OrdinalIgnoreCase))
            {
                removed = true;
                continue;
            }

            filtered.Add(item);
        }

        if (removed)
        {
            Save(filtered);
        }

        return (removed, target, filtered);
    }

    /// <summary>
    /// [NormalizeHistoryList] 任意の文字列シーケンスを正規化・重複排除し最大 <see cref="MaxHistoryCount"/> 件に丸めます。
    /// </summary>
    /// <param name="raw">元の文字列列挙。</param>
    /// <returns>正規化済みリスト。</returns>
    private static IReadOnlyList<string> NormalizeHistoryList(IEnumerable<string> raw)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string entry in raw)
        {
            string norm = NormalizeServerUrl(entry);
            if (string.IsNullOrEmpty(norm) || !seen.Add(norm))
            {
                continue;
            }

            result.Add(norm);
            if (result.Count >= MaxHistoryCount)
            {
                break;
            }
        }

        return result;
    }
}

