// ============================================================================
// ファイル名 : IAuditLogService.cs
// 機能概要   : 監査ログの記録および改ざん検証サービスの契約を定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Application.Auditing;

/// <summary>
/// 監査ログとして記録する操作イベントの入力データを表すレコード。
/// </summary>
public sealed record AuditLogEntryInput(
    string ActorType,
    string ActorId,
    string SourceIp,
    string Action,
    string TargetResource,
    string Result,
    string DetailJson);

/// <summary>
/// 監査ログの永続化およびハッシュチェーン整合性検証を提供するサービスインターフェース。
/// </summary>
public interface IAuditLogService
{
    /// <summary>
    /// [RecordAsync] 監査ログエントリを非同期で記録します。
    /// </summary>
    /// <param name="entry">記録する監査ログの入力データ。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>非同期記録処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default);

    /// <summary>
    /// [VerifyIntegrityAsync] 記録済み監査ログの整合性（改ざんの有無）を非同期で検証します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>整合性が保たれている場合は true を含む <see cref="VfsResult{T}"/>、破損やエラー時は失敗結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default);
}

