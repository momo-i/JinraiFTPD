// ============================================================================
// ファイル名 : AuditLogEntity.cs
// 機能概要   : ハッシュチェーン連結情報を含む監査ログエントリを永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// 操作主体・アクション・結果および改ざん検知用ハッシュチェーンを保持する監査ログエンティティです。
/// </summary>
public sealed class AuditLogEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public string ActorType { get; set; } = string.Empty;

    public string ActorId { get; set; } = string.Empty;

    public string SourceIp { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string TargetResource { get; set; } = string.Empty;

    public string Result { get; set; } = string.Empty;

    public string DetailJson { get; set; } = "{}";

    public string PrevHash { get; set; } = string.Empty;
}

