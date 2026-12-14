// ============================================================================
// ファイル名 : AccountLockoutPolicyService.cs
// 機能概要   : 管理画面（Admin）および FTPS 接続ユーザーのアカウントロック閾値・解除期間をライブ保持するポリシーサービス
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [AccountLockoutPolicySnapshot] 管理画面および FTPS 接続に対するアカウントロック設定の不変スナップショットです。
/// </summary>
public sealed record AccountLockoutPolicySnapshot(
    bool AdminLockoutEnabled,
    int AdminMaxFailedAttempts,
    int AdminLockoutDurationHours,
    bool FtpLockoutEnabled,
    int FtpMaxFailedAttempts,
    int FtpLockoutDurationHours);

/// <summary>
/// [AccountLockoutPolicyService] 現在のアカウントロック設定をインメモリで保持し、再起動不要で即時更新・判定補助を行うサービスです。
/// </summary>
public sealed class AccountLockoutPolicyService
{
    private volatile AccountLockoutPolicySnapshot _current = new(
        AdminLockoutEnabled: true,
        AdminMaxFailedAttempts: 5,
        AdminLockoutDurationHours: 0,
        FtpLockoutEnabled: true,
        FtpMaxFailedAttempts: 5,
        FtpLockoutDurationHours: 0);

    /// <summary>現在有効なアカウントロックポリシーを取得します。</summary>
    public AccountLockoutPolicySnapshot Current => _current;

    /// <summary>
    /// [Update] 管理画面および FTPS 接続用のアカウントロックポリシーを即座に更新します。
    /// </summary>
    /// <param name="adminLockoutEnabled">管理画面アカウントロック有効化フラグ。</param>
    /// <param name="adminMaxFailedAttempts">管理画面ロック閾値（1以上）。</param>
    /// <param name="adminLockoutDurationHours">管理画面ロック期間（時間、0=無期限）。</param>
    /// <param name="ftpLockoutEnabled">FTPS アカウントロック有効化フラグ。</param>
    /// <param name="ftpMaxFailedAttempts">FTPS ロック閾値（1以上）。</param>
    /// <param name="ftpLockoutDurationHours">FTPS ロック期間（時間、0=無期限）。</param>
    public void Update(
        bool adminLockoutEnabled,
        int adminMaxFailedAttempts,
        int adminLockoutDurationHours,
        bool ftpLockoutEnabled,
        int ftpMaxFailedAttempts,
        int ftpLockoutDurationHours)
    {
        _current = new AccountLockoutPolicySnapshot(
            AdminLockoutEnabled: adminLockoutEnabled,
            AdminMaxFailedAttempts: Math.Max(1, adminMaxFailedAttempts),
            AdminLockoutDurationHours: Math.Max(0, adminLockoutDurationHours),
            FtpLockoutEnabled: ftpLockoutEnabled,
            FtpMaxFailedAttempts: Math.Max(1, ftpMaxFailedAttempts),
            FtpLockoutDurationHours: Math.Max(0, ftpLockoutDurationHours));
    }

    /// <summary>
    /// [IsCurrentlyLocked] 現在時刻においてアカウントロックが有効（無期限または解除時刻が未来）かどうかを判定します。
    /// </summary>
    /// <param name="isLocked">ロック状態フラグ。</param>
    /// <param name="lockedUntil">自動解除 UTC 時刻（null は無期限）。</param>
    /// <param name="now">現在の UTC 時刻。</param>
    /// <returns>ロックが現在有効な場合は true。</returns>
    public static bool IsCurrentlyLocked(bool isLocked, DateTimeOffset? lockedUntil, DateTimeOffset now) =>
        isLocked && (!lockedUntil.HasValue || lockedUntil.Value > now);

    /// <summary>
    /// [IsExpiredLock] 期限付きロックの自動解除時刻を過ぎているかどうかを判定します。
    /// </summary>
    /// <param name="isLocked">ロック状態フラグ。</param>
    /// <param name="lockedUntil">自動解除 UTC 時刻（null は無期限）。</param>
    /// <param name="now">現在の UTC 時刻。</param>
    /// <returns>自動解除時刻を経過している場合は true。</returns>
    public static bool IsExpiredLock(bool isLocked, DateTimeOffset? lockedUntil, DateTimeOffset now) =>
        isLocked && lockedUntil.HasValue && lockedUntil.Value <= now;

    /// <summary>
    /// [ComputeLockedUntil] ロック期間（時間）から自動解除時刻（0 の場合は null = 無期限）を算出します。
    /// </summary>
    /// <param name="now">ロック開始時点の UTC 時刻。</param>
    /// <param name="durationHours">ロック期間（時間）。0 以下の場合は無期限（null）。</param>
    /// <returns>自動解除 UTC 時刻、または無期限を示す null。</returns>
    public static DateTimeOffset? ComputeLockedUntil(DateTimeOffset now, int durationHours) =>
        durationHours > 0 ? now.AddHours(durationHours) : null;
}

