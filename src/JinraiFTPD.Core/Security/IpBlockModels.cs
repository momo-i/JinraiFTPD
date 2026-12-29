// ============================================================================
// ファイル名 : IpBlockModels.cs
// 機能概要   : 自動・手動 IP ブロック機能(ブルートフォース対策)の契約・IP/CIDR 正規化・判定ヘルパー定義
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Net.Sockets;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [IpBlockLoginSource] ログイン失敗の監視対象経路を表します。
/// </summary>
public enum IpBlockLoginSource
{
    Ftp,
    Management,
}

/// <summary>
/// [IpBlockTypes] IP ブロックエントリの種別定数を定義します。
/// </summary>
public static class IpBlockTypes
{
    public const string Auto = "Auto";
    public const string Manual = "Manual";
}

/// <summary>
/// [IpBlockPolicyConfiguration] 自動 IP ブロック判定およびホワイトリストのランタイム設定スナップショットです。
/// </summary>
/// <param name="Enabled">自動 IP ブロックを有効にするか(既定 <see langword="true"/>)。</param>
/// <param name="MaxFailedAttempts">ブロック発動までの失敗回数しきい値(1〜100、既定 5)。</param>
/// <param name="WindowMinutes">失敗回数を集計する監視時間幅(1〜1440 分、既定 10)。</param>
/// <param name="BlockDurationMinutes">自動ブロック継続期間(分、0 は手動解除まで無期限、既定 30)。</param>
/// <param name="MonitorFtpLogin">FTP/FTPS ログイン失敗を監視対象に含めるか。</param>
/// <param name="MonitorManagementLogin">管理画面ログイン失敗を監視対象に含めるか。</param>
/// <param name="WhitelistEntries">ブロック対象外とする IP / CIDR ホワイトリスト。</param>
/// <param name="PasswordSprayProtectionEnabled">異ユーザー名連続失敗(パスワードスプレー)対策を有効にするか(既定 <see langword="true"/>)。</param>
/// <param name="PasswordSprayUniqueUsersThreshold">同一 IP からの異ユーザー名失敗しきい値(2〜100、既定 5)。</param>
/// <param name="PasswordSprayWindowMinutes">パスワードスプレー監視ウィンドウ(1〜1440 分、既定 10)。</param>
/// <param name="PasswordSprayDistributedThreshold">複数 IP にまたがる分散攻撃アラートの異ユーザー数しきい値(5〜1000、既定 20)。</param>
public sealed record IpBlockPolicyConfiguration(
    bool Enabled = true,
    int MaxFailedAttempts = 5,
    int WindowMinutes = 10,
    int BlockDurationMinutes = 30,
    bool MonitorFtpLogin = true,
    bool MonitorManagementLogin = true,
    IReadOnlyList<string>? WhitelistEntries = null,
    bool PasswordSprayProtectionEnabled = true,
    int PasswordSprayUniqueUsersThreshold = 5,
    int PasswordSprayWindowMinutes = 10,
    int PasswordSprayDistributedThreshold = 20);

/// <summary>
/// [IpBlockEntry] 現在アクティブな IP ブロックエントリの状態を表します。
/// </summary>
/// <param name="Id">エントリの一意識別子。</param>
/// <param name="IpAddress">正規化済み IP アドレス文字列。</param>
/// <param name="BlockType">ブロック種別(<c>Auto</c> / <c>Manual</c>)。</param>
/// <param name="Source">契機となった経路(<c>Ftp</c> / <c>Management</c> / <c>Manual</c>)。</param>
/// <param name="Reason">ブロック理由の日本語説明。</param>
/// <param name="FailureCount">検出された連続失敗回数(手動時は 0)。</param>
/// <param name="BlockedAtUtc">ブロック開始日時(UTC)。</param>
/// <param name="ExpiresAtUtc">ブロック解除予定日時(UTC、無期限の場合は <see langword="null"/>)。</param>
/// <param name="CreatedBy">登録した管理者識別子またはシステム識別子。</param>
public sealed record IpBlockEntry(
    Guid Id,
    string IpAddress,
    string BlockType,
    string Source,
    string Reason,
    int FailureCount,
    DateTimeOffset BlockedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    string? CreatedBy = null);

/// <summary>
/// [IpBlockCheckResult] 指定 IP に対するブロック判定結果を表します。
/// </summary>
/// <param name="IsBlocked">現在ブロック対象である場合は <see langword="true"/>。</param>
/// <param name="Entry">ブロック中の場合は該当 <see cref="IpBlockEntry"/>。</param>
public sealed record IpBlockCheckResult(bool IsBlocked, IpBlockEntry? Entry = null);

/// <summary>
/// [IpBlockMutationResult] 手動ブロック追加・解除操作の処理結果を表します。
/// </summary>
/// <param name="Success">操作に成功した場合は <see langword="true"/>。</param>
/// <param name="StatusCode">対応する HTTP ステータスコード。</param>
/// <param name="Message">日本語の結果またはエラーメッセージ。</param>
/// <param name="Entry">登録されたエントリ(追加成功時)。</param>
public sealed record IpBlockMutationResult(
    bool Success,
    int StatusCode,
    string Message,
    IpBlockEntry? Entry = null);

/// <summary>
/// [IIpBlockService] ブルートフォース対策の自動・手動 IP ブロック判定、DB 永続化、解除を司るサービス契約です。
/// </summary>
public interface IIpBlockService
{
    /// <summary>
    /// [UpdatePolicy] 最新の自動 IP ブロック設定をメモリ上の判定エンジンへ即時反映します。
    /// </summary>
    /// <param name="policy">適用する <see cref="IpBlockPolicyConfiguration"/>。</param>
    void UpdatePolicy(IpBlockPolicyConfiguration policy);

    /// <summary>
    /// [GetPolicy] 現在適用中の自動 IP ブロック設定を取得します。
    /// </summary>
    /// <returns>現在の <see cref="IpBlockPolicyConfiguration"/>。</returns>
    IpBlockPolicyConfiguration GetPolicy();

    /// <summary>
    /// [InitializeFromDatabaseAsync] DB から有効期限内のブロックエントリをメモリキャッシュへ読み込み、期限切れを削除します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>初期化完了を表すタスク。</returns>
    Task InitializeFromDatabaseAsync(CancellationToken ct = default);

    /// <summary>
    /// [CheckBlocked] 指定 IP アドレスが現在ブロック対象かメモリキャッシュ上で高速判定します。
    /// </summary>
    /// <param name="ipAddress">判定対象の接続元 IP アドレス。</param>
    /// <returns>判定結果を含む <see cref="IpBlockCheckResult"/>。</returns>
    IpBlockCheckResult CheckBlocked(string? ipAddress);

    /// <summary>
    /// [RecordLoginFailureAsync] ログイン失敗を記録し、監視時間内でしきい値へ到達した場合は自動ブロックを発動します。
    /// </summary>
    /// <param name="ipAddress">接続元 IP アドレス。</param>
    /// <param name="source">認証経路(<see cref="IpBlockLoginSource.Ftp"/> または <see cref="IpBlockLoginSource.Management"/>)。</param>
    /// <param name="username">試行されたユーザー名(監査・通知補助用、null 可)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>失敗記録後のブロック状態。</returns>
    Task<IpBlockCheckResult> RecordLoginFailureAsync(
        string? ipAddress,
        IpBlockLoginSource source,
        string? username,
        CancellationToken ct = default);

    /// <summary>
    /// [ResetFailures] ログイン成功時に対象 IP の直近失敗回数カウンターをリセットします。
    /// </summary>
    /// <param name="ipAddress">接続元 IP アドレス。</param>
    void ResetFailures(string? ipAddress);

    /// <summary>
    /// [GetActiveBlocksAsync] 期限切れを自動整理したうえで現在ブロック中の IP 一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ブロック開始日時の降順に並んだ有効ブロック一覧。</returns>
    Task<IReadOnlyList<IpBlockEntry>> GetActiveBlocksAsync(CancellationToken ct = default);

    /// <summary>
    /// [GetActiveBlockCount] 現在メモリキャッシュ上で有効期限内の IP ブロック件数をノンブロッキングに取得します。
    /// </summary>
    /// <returns>現在有効な IP ブロック件数。</returns>
    int GetActiveBlockCount() => 0;

    /// <summary>
    /// [AddManualBlockAsync] 指定された単一 IP アドレスを安全ガード検証のうえ手動ブロック一覧へ追加します。
    /// </summary>
    /// <param name="ipAddress">ブロック対象の IP アドレス。</param>
    /// <param name="reason">任意のブロック理由。</param>
    /// <param name="durationMinutes">ブロック継続時間(分、0 で手動解除まで無期限)。</param>
    /// <param name="actorId">操作した管理者 ID。</param>
    /// <param name="actorClientIp">操作した管理者自身の接続元 IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>追加結果と日本語メッセージ。</returns>
    Task<IpBlockMutationResult> AddManualBlockAsync(
        string ipAddress,
        string? reason,
        int durationMinutes,
        string actorId,
        string? actorClientIp,
        CancellationToken ct = default);

    /// <summary>
    /// [RemoveBlockAsync] 指定された IP アドレスのブロックを即時解除します。
    /// </summary>
    /// <param name="ipAddress">解除対象の IP アドレス。</param>
    /// <param name="actorId">操作した管理者 ID。</param>
    /// <param name="sourceIp">操作元の接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>解除結果と日本語メッセージ。</returns>
    Task<IpBlockMutationResult> RemoveBlockAsync(
        string ipAddress,
        string actorId,
        string sourceIp,
        CancellationToken ct = default);

    /// <summary>
    /// [ClearAllBlocksAsync] 現在ブロック中の全 IP アドレスおよび失敗カウンターを一括解除します。
    /// </summary>
    /// <param name="actorId">操作した管理者 ID。</param>
    /// <param name="sourceIp">操作元の接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>解除されたブロック件数。</returns>
    Task<int> ClearAllBlocksAsync(string actorId, string sourceIp, CancellationToken ct = default);
}

/// <summary>
/// [IpAddressCidrHelper] IPv4 / IPv6 / IPv4 射影 IPv6 の正規化・ループバック判定・CIDR 照合ヘルパーを提供します。
/// </summary>
public static class IpAddressCidrHelper
{
    /// <summary>既定の保護ホワイトリスト(ループバック)。</summary>
    public static readonly IReadOnlyList<string> DefaultWhitelist = ["127.0.0.1", "::1"];

    /// <summary>
    /// [TryNormalizeIp] 文字列から IP アドレスを解析し、IPv4 射影 IPv6(<c>::ffff:x.x.x.x</c>)を IPv4 へ正規化します。
    /// </summary>
    /// <param name="raw">生の IP アドレス文字列(角括弧や %ZoneId 付き可)。</param>
    /// <param name="parsed">正規化済み <see cref="IPAddress"/>。</param>
    /// <param name="normalized">正規化済み文字列表現。</param>
    /// <returns>有効な IP アドレスとして解釈できた場合は <see langword="true"/>。</returns>
    public static bool TryNormalizeIp(string? raw, out IPAddress? parsed, out string normalized)
    {
        parsed = null;
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Any(char.IsControl))
        {
            return false;
        }

        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1].Trim();
        }

        int zoneIdx = trimmed.IndexOf('%');
        if (zoneIdx > 0)
        {
            trimmed = trimmed[..zoneIdx];
        }

        if (!IPAddress.TryParse(trimmed, out IPAddress? rawIp))
        {
            return false;
        }

        IPAddress canonical = NormalizeIpObject(rawIp);
        parsed = canonical;
        normalized = canonical.ToString();
        return true;
    }

    /// <summary>
    /// [NormalizeIpObject] <see cref="IPAddress"/> が IPv4 射影 IPv6 の場合に IPv4 へマップし、ScopeId を除去して返します。
    /// </summary>
    /// <param name="ip">正規化対象の <see cref="IPAddress"/>。</param>
    /// <returns>正規化済み <see cref="IPAddress"/>。</returns>
    public static IPAddress NormalizeIpObject(IPAddress ip)
    {
        ArgumentNullException.ThrowIfNull(ip);
        IPAddress clean = ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.ScopeId != 0
            ? new IPAddress(ip.GetAddressBytes())
            : ip;
        return clean.IsIPv4MappedToIPv6 ? clean.MapToIPv4() : clean;
    }

    /// <summary>
    /// [IsLoopback] IPv4 ループバック(127.0.0.0/8)・IPv6 ループバック(::1)・射影表記を含めループバックか判定します。
    /// </summary>
    /// <param name="ip">判定対象 IP アドレス。</param>
    /// <returns>ループバックアドレスの場合は <see langword="true"/>。</returns>
    public static bool IsLoopback(IPAddress ip)
    {
        IPAddress norm = NormalizeIpObject(ip);
        return IPAddress.IsLoopback(norm);
    }

    /// <summary>
    /// [ParseWhitelistEntries] カンマ・セミコロン・改行区切りのホワイトリスト文字列を重複排除した配列へ分割します。
    /// </summary>
    /// <param name="raw">生文字列。</param>
    /// <returns>正規化済みエントリ一覧。</returns>
    public static IReadOnlyList<string> ParseWhitelistEntries(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return NormalizeWhitelistEntries(
            raw.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// [NormalizeWhitelistEntries] ホワイトリスト候補一覧をトリム・正規化・重複排除します。
    /// </summary>
    /// <param name="entries">候補コレクション。</param>
    /// <returns>重複排除済みエントリ配列。</returns>
    public static string[] NormalizeWhitelistEntries(IEnumerable<string>? entries)
    {
        if (entries is null)
        {
            return [.. DefaultWhitelist];
        }

        return entries
            .Select(e => e?.Trim() ?? string.Empty)
            .Where(e => !string.IsNullOrEmpty(e))
            .Select(e => TryNormalizeIp(e, out _, out string singleIp) ? singleIp : e)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// [IsValidIpOrCidrEntry] 単一 IP または CIDR 表記(IPv4 /0〜/32、IPv6 /0〜/128)が構文上有効か検証します。
    /// </summary>
    /// <param name="raw">検証対象エントリ文字列。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public static bool IsValidIpOrCidrEntry(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Any(char.IsControl))
        {
            return false;
        }

        string entry = raw.Trim();
        int slash = entry.IndexOf('/');
        if (slash < 0)
        {
            return TryNormalizeIp(entry, out _, out _);
        }

        if (slash != entry.LastIndexOf('/'))
        {
            return false;
        }

        string addrPart = entry[..slash];
        string prefixPart = entry[(slash + 1)..];
        if (!TryNormalizeIp(addrPart, out IPAddress? netIp, out _) || netIp is null)
        {
            return false;
        }

        if (!int.TryParse(prefixPart, out int prefixLen))
        {
            return false;
        }

        int maxPrefix = netIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        return prefixLen >= 0 && prefixLen <= maxPrefix;
    }

    /// <summary>
    /// [MatchesIpOrCidr] 判定対象 IP が指定された単一 IP または CIDR 範囲に含まれるか評価します。
    /// </summary>
    /// <param name="candidate">評価対象 IP アドレス。</param>
    /// <param name="entry">比較する単一 IP または CIDR 文字列。</param>
    /// <returns>一致する場合は <see langword="true"/>。</returns>
    public static bool MatchesIpOrCidr(IPAddress candidate, string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return false;
        }

        IPAddress normCandidate = NormalizeIpObject(candidate);
        string trimmed = entry.Trim();
        int slash = trimmed.IndexOf('/');
        if (slash < 0)
        {
            return TryNormalizeIp(trimmed, out IPAddress? singleIp, out _)
                && singleIp is not null
                && normCandidate.Equals(singleIp);
        }

        if (slash != trimmed.LastIndexOf('/'))
        {
            return false;
        }

        if (!TryNormalizeIp(trimmed[..slash], out IPAddress? networkIp, out _) || networkIp is null)
        {
            return false;
        }

        if (!int.TryParse(trimmed[(slash + 1)..], out int prefixLen))
        {
            return false;
        }

        if (normCandidate.AddressFamily != networkIp.AddressFamily)
        {
            return false;
        }

        byte[] candidateBytes = normCandidate.GetAddressBytes();
        byte[] networkBytes = networkIp.GetAddressBytes();
        int maxBits = candidateBytes.Length * 8;
        if (prefixLen < 0 || prefixLen > maxBits)
        {
            return false;
        }

        int fullBytes = prefixLen / 8;
        int remBits = prefixLen % 8;

        for (int i = 0; i < fullBytes; i++)
        {
            if (candidateBytes[i] != networkBytes[i])
            {
                return false;
            }
        }

        if (remBits > 0)
        {
            byte mask = (byte)(0xFF << (8 - remBits));
            if ((candidateBytes[fullBytes] & mask) != (networkBytes[fullBytes] & mask))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// [IsWhitelisted] ループバック常時保護を含め、候補 IP がホワイトリストに該当するか判定します。
    /// </summary>
    /// <param name="candidate">評価対象 IP アドレス。</param>
    /// <param name="whitelistEntries">ホワイトリストの IP / CIDR 一覧。</param>
    /// <returns>ループバックまたはホワイトリスト一致時は <see langword="true"/>。</returns>
    public static bool IsWhitelisted(IPAddress candidate, IReadOnlyList<string>? whitelistEntries)
    {
        if (IsLoopback(candidate))
        {
            return true;
        }

        if (whitelistEntries is null || whitelistEntries.Count == 0)
        {
            return false;
        }

        foreach (string entry in whitelistEntries)
        {
            if (MatchesIpOrCidr(candidate, entry))
            {
                return true;
            }
        }

        return false;
    }
}

