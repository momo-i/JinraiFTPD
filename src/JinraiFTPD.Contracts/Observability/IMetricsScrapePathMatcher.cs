// ============================================================================
// ファイル名 : IMetricsScrapePathMatcher.cs
// 機能概要   : 有効化された Prometheus スクレイプリクエストを管理ミドルウェアで識別するための疎結合契約
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

namespace JinraiFTPD.Contracts.Observability;

/// <summary>
/// [IMetricsScrapePathMatcher] 監視メトリクスモジュールが有効かつ Prometheus 公開中のスクレイプリクエストかを判定します。
/// </summary>
public interface IMetricsScrapePathMatcher
{
    /// <summary>
    /// [IsEnabledScrapeRequest] 指定された HTTP メソッドとパスが有効な Prometheus スクレイプ対象であるか判定します。
    /// </summary>
    /// <param name="method">HTTP メソッド。</param>
    /// <param name="requestPath">リクエストパス。</param>
    /// <returns>モジュール専用 IP/CIDR および Bearer 認証へ委ねる場合は <see langword="true"/>。</returns>
    bool IsEnabledScrapeRequest(string method, string? requestPath);
}

