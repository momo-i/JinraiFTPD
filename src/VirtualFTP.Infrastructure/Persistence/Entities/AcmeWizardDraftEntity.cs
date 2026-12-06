// ============================================================================
// ファイル名 : AcmeWizardDraftEntity.cs
// 機能概要   : SCR-041 無料証明書取得ウィザードの作業中ドラフトおよび DNS-01 待機状態を SQLite/PostgreSQL へ永続化するエンティティ
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// [AcmeWizardDraftEntity] ACME 無料証明書取得ウィザードの作業途中状態（暗号化済み EAB / DNS-01 待機状態含む）を保持します。
/// </summary>
public sealed class AcmeWizardDraftEntity
{
    /// <summary>ドラフト主キー（標準は単一アクティブ状態を表す "active"）。</summary>
    public string Id { get; set; } = "active";

    /// <summary>ウィザードの現在ステップ番号（1〜4）。</summary>
    public int CurrentStep { get; set; } = 1;

    /// <summary>ウィザード入力内容および外部フックビルダー設定を表す JSON 文字列（機密情報・API キーを除く）。</summary>
    public string WizardPayloadJson { get; set; } = "{}";

    /// <summary>AES-256-GCM で保護された ZeroSSL EAB KID。</summary>
    public string? ProtectedEabKid { get; set; }

    /// <summary>AES-256-GCM で保護された ZeroSSL EAB HMAC Key。</summary>
    public string? ProtectedEabHmacKey { get; set; }

    /// <summary>待機中の DNS-01 証明書レコード ID（未待機時は null）。</summary>
    public Guid? PendingCertificateId { get; set; }

    /// <summary>AES-256-GCM で保護された DNS-01 待機再開用コンテキスト JSON。</summary>
    public string? PendingChallengeJson { get; set; }

    /// <summary>ドラフトの最終保存日時（UTC）。</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

