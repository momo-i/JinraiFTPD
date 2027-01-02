// ============================================================================
// ファイル名 : IDailyRollupStatsRecorder.cs
// 機能概要   : 日次ロールアップ統計 (daily_rollup_stats) のカテゴリ定数・ディメンション符号化・記録インターフェース定義
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Globalization;

namespace JinraiFTPD.Application.Telemetry;

/// <summary>
/// [DailyRollupCategories] <c>daily_rollup_stats</c> のカテゴリ定数およびディメンション文字列の共通正規化ヘルパーです。
/// </summary>
public static class DailyRollupCategories
{
    public const string Transfer = "Transfer";
    public const string Access = "Access";
    public const string System = "System";

    public const int MaxDimensionKeyLength = 256;
    public const int MaxDimensionSubLength = 128;

    /// <summary>
    /// [FormatUtcDateKey] UTC 日時を <c>yyyy-MM-dd</c> 形式の日付キーへ変換します。
    /// </summary>
    public static string FormatUtcDateKey(DateTimeOffset occurredAtUtc) =>
        occurredAtUtc.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// [EncodeTransferSub] プロトコルとグループ名を <c>protocol|group</c> 形式で安全に連結します。
    /// </summary>
    public static string EncodeTransferSub(string? protocol, string? groupName)
    {
        string proto = NormalizeProtocol(protocol);
        string grp = NormalizeGroup(groupName);
        return Truncate($"{proto}|{grp}", MaxDimensionSubLength);
    }

    /// <summary>
    /// [DecodeTransferSub] <c>dimension_sub</c> からプロトコル名とグループ名を復元します。
    /// </summary>
    public static (string Protocol, string GroupName) DecodeTransferSub(string? dimensionSub)
    {
        if (string.IsNullOrWhiteSpace(dimensionSub))
        {
            return ("FTPS", "-");
        }

        int sep = dimensionSub.IndexOf('|');
        if (sep < 0)
        {
            return (NormalizeProtocol(dimensionSub), "-");
        }

        string proto = NormalizeProtocol(dimensionSub[..sep]);
        string grp = NormalizeGroup(dimensionSub[(sep + 1)..]);
        return (proto, grp);
    }

    /// <summary>
    /// [EncodeAccessKey] アクセスイベント種別と対象 IP / パスを <c>eventType|target</c> 形式で連結します。
    /// </summary>
    public static string EncodeAccessKey(string eventType, string? targetIpOrPath)
    {
        string ev = string.IsNullOrWhiteSpace(eventType) ? "OTHER" : eventType.Trim().ToUpperInvariant();
        string target = string.IsNullOrWhiteSpace(targetIpOrPath) ? "-" : targetIpOrPath.Trim();
        return Truncate($"{ev}|{target}", MaxDimensionKeyLength);
    }

    /// <summary>
    /// [DecodeAccessKey] <c>dimension_key</c> からイベント種別と対象文字列を復元します。
    /// </summary>
    public static (string EventType, string Target) DecodeAccessKey(string? dimensionKey)
    {
        if (string.IsNullOrWhiteSpace(dimensionKey))
        {
            return ("OTHER", "-");
        }

        int sep = dimensionKey.IndexOf('|');
        if (sep < 0)
        {
            return (dimensionKey.Trim().ToUpperInvariant(), "-");
        }

        return (dimensionKey[..sep].Trim().ToUpperInvariant(), dimensionKey[(sep + 1)..].Trim());
    }

    /// <summary>
    /// [NormalizeUsername] 転送統計のユーザー名キーを正規化します。
    /// </summary>
    public static string NormalizeUsername(string? username) =>
        string.IsNullOrWhiteSpace(username) ? "(unknown)" : Truncate(username.Trim(), MaxDimensionKeyLength);

    /// <summary>
    /// [NormalizeProtocol] プロトコル文字列を大文字表記へ正規化します。
    /// </summary>
    public static string NormalizeProtocol(string? protocol)
    {
        if (string.IsNullOrWhiteSpace(protocol))
        {
            return "FTPS";
        }

        string p = protocol.Trim().ToUpperInvariant();
        return p.Replace('|', '/');
    }

    /// <summary>
    /// [NormalizeGroup] グループ表示文字列を正規化します。
    /// </summary>
    public static string NormalizeGroup(string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
        {
            return "-";
        }

        return groupName.Trim().Replace('|', '/');
    }

    /// <summary>
    /// [NormalizeComponent] コンポーネント / カテゴリ文字列を正規化します。
    /// </summary>
    public static string NormalizeComponent(string? component, bool uppercase = false)
    {
        if (string.IsNullOrWhiteSpace(component))
        {
            return uppercase ? "SYSTEM" : "System";
        }

        string trimmed = component.Trim();
        return Truncate(uppercase ? trimmed.ToUpperInvariant() : trimmed, MaxDimensionSubLength);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}

/// <summary>
/// [IDailyRollupStatsRecorder] 転送完了・アクセスイベント・システムログを <c>daily_rollup_stats</c> へ非同期蓄積する契約です。
/// </summary>
public interface IDailyRollupStatsRecorder
{
    /// <summary>
    /// [RecordTransfer] ファイル転送の完了または失敗・中断を日次ロールアップバッファへ加算します。
    /// </summary>
    void RecordTransfer(
        string? username,
        string? groupName,
        string? protocol,
        bool isDownload,
        long bytes,
        bool succeeded,
        DateTimeOffset? occurredAtUtc = null);

    /// <summary>
    /// [RecordAccessEvent] ログイン成否・IP ブロック発火・ACL 拒否などのアクセスイベントを加算します。
    /// </summary>
    void RecordAccessEvent(
        string eventType,
        string? targetIpOrPath,
        string? component,
        bool isError = false,
        DateTimeOffset? occurredAtUtc = null);

    /// <summary>
    /// [RecordSystemLog] システムログのレベル別件数を加算します。
    /// </summary>
    void RecordSystemLog(
        JinraiFtpdLogLevel level,
        string? component,
        DateTimeOffset? occurredAtUtc = null);

    /// <summary>
    /// [FlushAsync] メモリ内に滞留しているロールアップ差分をデータベースへ原子的に反映します。
    /// </summary>
    Task FlushAsync(CancellationToken ct = default);
}

