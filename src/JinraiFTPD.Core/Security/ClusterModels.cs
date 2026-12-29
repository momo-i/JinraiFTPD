// ============================================================================
// ファイル名 : ClusterModels.cs
// 機能概要   : サーバー間設定同期・暗号化分散通知の定数・設定モデル・状態モデル・変更通知契約
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-30
// ============================================================================

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [ClusterRoles] クラスタノードの役割定数と正規化・検証ヘルパーを提供します。
/// </summary>
public static class ClusterRoles
{
    public const string Standalone = "standalone";
    public const string Primary = "primary";
    public const string Replica = "replica";

    /// <summary>
    /// [Normalize] 入力文字列を正規化されたクラスタ役割定数へ変換します。
    /// </summary>
    /// <param name="role">入力文字列。</param>
    /// <returns>正規化後の役割。無効または空の場合は <c>standalone</c>。</returns>
    public static string Normalize(string? role) => (role ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Primary => Primary,
        Replica => Replica,
        _ => Standalone,
    };

    /// <summary>
    /// [IsValid] 指定文字列が有効なクラスタ役割かを判定します。
    /// </summary>
    /// <param name="role">検証対象の役割文字列。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public static bool IsValid(string? role) =>
        (role ?? string.Empty).Trim().ToLowerInvariant() is Standalone or Primary or Replica;

    /// <summary>
    /// [IsValidPeerRole] ピアとして登録可能な役割 (<c>primary</c> または <c>replica</c>) かを判定します。
    /// </summary>
    /// <param name="role">検証対象の役割文字列。</param>
    /// <returns>有効なピア役割の場合は <see langword="true"/>。</returns>
    public static bool IsValidPeerRole(string? role) =>
        (role ?? string.Empty).Trim().ToLowerInvariant() is Primary or Replica;
}

/// <summary>
/// [ClusterPeerStatuses] ピアノードの接続・同期状態定数を定義します。
/// </summary>
public static class ClusterPeerStatuses
{
    public const string Unknown = "unknown";
    public const string Healthy = "healthy";
    public const string Syncing = "syncing";
    public const string Error = "error";
}

/// <summary>
/// [ClusterSyncDirections] 同期・分散通知ログの通信方向定数を定義します。
/// </summary>
public static class ClusterSyncDirections
{
    public const string PushNotify = "push_notify";
    public const string PullSync = "pull_sync";
    public const string ServeSnapshot = "serve_snapshot";
    public const string Heartbeat = "heartbeat";
}

/// <summary>
/// [ClusterSyncTriggers] 同期・分散通知ログの起動契機定数を定義します。
/// </summary>
public static class ClusterSyncTriggers
{
    public const string Scheduled = "scheduled";
    public const string Push = "push";
    public const string Manual = "manual";
    public const string Startup = "startup";
}

/// <summary>
/// [ClusterNotifyEventTypes] Primary から Replica へ送信する暗号化分散通知のイベント種別を定義します。
/// </summary>
public static class ClusterNotifyEventTypes
{
    public const string ConfigUpdated = "config_updated";
    public const string IpBlockUpdated = "ip_block_updated";
    public const string ManualPush = "manual_push";
}

/// <summary>
/// [ClusterSettingKeys] <c>settings</c> テーブルへ永続化するクラスタ設定・状態キーを定義します。
/// </summary>
public static class ClusterSettingKeys
{
    public const string Config = "cluster.config";
    public const string State = "cluster.state";
}

/// <summary>
/// [ClusterSyncScope] サーバー間同期の対象カテゴリを選択するフラグ集合です。
/// </summary>
/// <param name="SyncServerSettings">ノード固有項目を除いたサーバー全体設定を同期するか。</param>
/// <param name="SyncUsersAndGroups">FTP ユーザー・グループ・SSH 公開鍵を同期するか。</param>
/// <param name="SyncVfsAndAcl">VFS マウント・ACL・クォータを同期するか。</param>
/// <param name="SyncCertificatesAndHostKeys">TLS 証明書および SSH ホスト鍵を同期するか。</param>
/// <param name="SyncIpBlocks">自動・手動 IP ブロック情報を同期するか。</param>
/// <param name="SyncShareLinks">セキュア共有リンク定義を同期するか。</param>
public sealed record ClusterSyncScope(
    bool SyncServerSettings = true,
    bool SyncUsersAndGroups = true,
    bool SyncVfsAndAcl = true,
    bool SyncCertificatesAndHostKeys = true,
    bool SyncIpBlocks = true,
    bool SyncShareLinks = true);

/// <summary>
/// [ClusterLocalPathMapping] レプリカ側でローカル VFS マウントの物理パスを透過置換する 1 件のプレフィックス対応表です。
/// </summary>
/// <param name="SourcePrefix">プライマリ側由来の元プレフィックス (例: <c>D:\ftp</c>)。</param>
/// <param name="TargetPrefix">自ノード上の置換先プレフィックス (例: <c>C:\JinraiData\ftp</c> または <c>/srv/ftp</c>)。</param>
/// <param name="Note">運用メモ (任意・最大 200 文字)。</param>
public sealed record ClusterLocalPathMapping(
    string SourcePrefix,
    string TargetPrefix,
    string? Note = null);

/// <summary>
/// [ClusterMissingVfsPathInfo] 同期後またはマップ変更後の検査で欠損が確認されたローカル VFS マウント情報です。
/// </summary>
/// <param name="VirtualPath">マウントの仮想パス。</param>
/// <param name="OriginalPhysicalPath">DB に保存されているプライマリ由来の原本物理パス。</param>
/// <param name="ResolvedPhysicalPath">物理パス置換マップ適用後の実効物理パス。</param>
/// <param name="Reason">欠損理由の日本語説明。</param>
public sealed record ClusterMissingVfsPathInfo(
    string VirtualPath,
    string OriginalPhysicalPath,
    string ResolvedPhysicalPath,
    string Reason);

/// <summary>
/// [ILocalVfsPathResolver] ローカル VFS マウントの物理パスを自ノード固有の置換マップに従って透過解決する契約です。
/// </summary>
public interface ILocalVfsPathResolver
{
    /// <summary>
    /// [ResolvePhysicalPath] DB 上のローカル物理パスを実行ノード上の実効物理パスへ変換します。
    /// </summary>
    /// <param name="configuredPhysicalPath">DB に保存されている原本物理パス。</param>
    /// <returns>レプリカかつ一致ルールがある場合は置換後パス、それ以外は元のパス。</returns>
    string ResolvePhysicalPath(string configuredPhysicalPath);

    /// <summary>
    /// [TryResolvePhysicalPath] DB 上の物理パスをクラスタ置換マップおよび仮想ドライブ定義に従って安全に解決します。
    /// </summary>
    /// <param name="configuredPhysicalPath">DB に保存されている原本物理パス。</param>
    /// <param name="resolvedPath">解決成功時の実効物理パス。</param>
    /// <param name="errorMessage">解決失敗時の日本語エラーメッセージ。</param>
    /// <returns>解決成功時は true、無効化・削除済み仮想ドライブやトラバーサル等で拒否された場合は false。</returns>
    bool TryResolvePhysicalPath(string configuredPhysicalPath, out string resolvedPath, out string? errorMessage)
    {
        resolvedPath = ResolvePhysicalPath(configuredPhysicalPath);
        errorMessage = null;
        return true;
    }
}

/// <summary>
/// [ClusterNodeConfiguration] 自ノード固有のクラスタ構成設定です (ノード間同期スナップショットからは常に除外されます)。
/// </summary>
/// <param name="ClusterRole">自ノードの役割 (<c>standalone</c> / <c>primary</c> / <c>replica</c>)。</param>
/// <param name="ClusterNodeId">初回自動生成・永続化されるノード識別子 (GUID 文字列)。</param>
/// <param name="ClusterNodeName">ノード表示名 (既定はホスト名・最大 128 文字)。</param>
/// <param name="ClusterSyncIntervalSeconds">Replica の定期フォールバック同期間隔 (秒: 30 〜 86400)。</param>
/// <param name="ClusterPushNotificationsEnabled">Primary 変更時の暗号化 Push 通知を有効化するか。</param>
/// <param name="ClusterSyncScope">同期対象カテゴリフラグ。</param>
/// <param name="LocalPathMappings">レプリカ固有のローカル VFS 物理パス置換マップ (最大 64 件)。</param>
/// <param name="AutoCreateMissingVfsSubdirectories">ルートが存在する場合に未作成のローカル VFS サブフォルダを自動作成するか (既定無効)。</param>
public sealed record ClusterNodeConfiguration(
    string ClusterRole = ClusterRoles.Standalone,
    string ClusterNodeId = "",
    string ClusterNodeName = "",
    int ClusterSyncIntervalSeconds = 300,
    bool ClusterPushNotificationsEnabled = true,
    ClusterSyncScope? ClusterSyncScope = null,
    IReadOnlyList<ClusterLocalPathMapping>? LocalPathMappings = null,
    bool AutoCreateMissingVfsSubdirectories = false)
{
    public const int MinSyncIntervalSeconds = 30;
    public const int MaxSyncIntervalSeconds = 86400;
    public const int DefaultSyncIntervalSeconds = 300;
    public const int MaxNodeNameLength = 128;
    public const int MaxLocalPathMappings = 64;
    public const int MaxLocalPathPrefixLength = 512;
    public const int MaxLocalPathMappingNoteLength = 200;

    /// <summary>
    /// [EffectiveScope] null の場合に既定値で補完した <see cref="Security.ClusterSyncScope"/> を返します。
    /// </summary>
    public ClusterSyncScope EffectiveScope => ClusterSyncScope ?? new ClusterSyncScope();

    /// <summary>
    /// [EffectiveLocalPathMappings] null の場合に空リストへ補完した物理パス置換マップを返します。
    /// </summary>
    public IReadOnlyList<ClusterLocalPathMapping> EffectiveLocalPathMappings => LocalPathMappings ?? [];

    /// <summary>
    /// [Normalize] 役割・間隔・ノード名・パス置換マップを安全な範囲へ正規化します。
    /// </summary>
    public ClusterNodeConfiguration Normalize()
    {
        string role = ClusterRoles.Normalize(ClusterRole);
        int interval = Math.Clamp(
            ClusterSyncIntervalSeconds <= 0 ? DefaultSyncIntervalSeconds : ClusterSyncIntervalSeconds,
            MinSyncIntervalSeconds,
            MaxSyncIntervalSeconds);
        string nodeName = (ClusterNodeName ?? string.Empty).Trim();
        if (nodeName.Length > MaxNodeNameLength)
        {
            nodeName = nodeName[..MaxNodeNameLength];
        }

        return this with
        {
            ClusterRole = role,
            ClusterNodeName = nodeName,
            ClusterSyncIntervalSeconds = interval,
            ClusterSyncScope = EffectiveScope,
            LocalPathMappings = EffectiveLocalPathMappings,
            AutoCreateMissingVfsSubdirectories = AutoCreateMissingVfsSubdirectories,
        };
    }
}

/// <summary>
/// [ClusterNodeState] 自ノードの現在同期リビジョンおよび直近スナップショットハッシュ状態です。
/// </summary>
/// <param name="SyncRevision">単調増加する同期リビジョン番号。</param>
/// <param name="LastSnapshotHash">直近スナップショットの SHA-256 ハッシュ (小文字 Hex)。</param>
/// <param name="LastSyncedAtUtc">直近同期完了日時 (UTC)。</param>
public sealed record ClusterNodeState(
    long SyncRevision = 0,
    string? LastSnapshotHash = null,
    DateTimeOffset? LastSyncedAtUtc = null);

/// <summary>
/// [IClusterChangeNotifier] 設定・リソース変更をクラスタ分散通知ワーカーへ非ブロッキングで通知するインターフェースです。
/// </summary>
public interface IClusterChangeNotifier
{
    /// <summary>
    /// [NotifyChangeAsync] Primary 側で同期対象リソースが変更されたことを通知します。
    /// </summary>
    /// <param name="reason">変更理由の簡潔な識別子。</param>
    /// <param name="eventType">Push 通知イベント種別。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>通知投入を表すタスク。</returns>
    Task NotifyChangeAsync(
        string reason,
        string eventType = ClusterNotifyEventTypes.ConfigUpdated,
        CancellationToken ct = default);
}

