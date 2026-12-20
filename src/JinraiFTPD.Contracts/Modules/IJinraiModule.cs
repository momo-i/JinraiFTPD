// ============================================================================
// ファイル名 : IJinraiModule.cs
// 機能概要   : モジュラーモノリス拡張機能が実装する共通モジュールライフサイクル契約インターフェース
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
// ============================================================================

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JinraiFTPD.Contracts.Modules;

/// <summary>
/// [IJinraiModule] すべての内部拡張モジュールが実装する共通モジュール契約を定義します。
/// </summary>
/// <remarks>
/// 注意点：各モジュールは自身の DI 登録・エンドポイント登録・起動停止処理を自己完結させます。
/// </remarks>
public interface IJinraiModule
{
    /// <summary>
    /// [Manifest] モジュールの識別情報および依存関係を記述したマニフェストを取得します。
    /// </summary>
    JinraiModuleManifest Manifest { get; }

    /// <summary>
    /// [ConfigureServices] モジュール固有のサービス・設定・フックを DI コンテナへ登録します。
    /// </summary>
    /// <param name="services">ホストのサービスコレクション。</param>
    /// <param name="moduleConfig">対象モジュール向けに抽出された設定セクション。</param>
    /// <remarks>
    /// 注意点：設定が無効なモジュールに対しては Host ローダー側で呼び出しをスキップする場合があります。
    /// </remarks>
    void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig);

    /// <summary>
    /// [MapEndpoints] モジュール固有の管理 API エンドポイントをルーティングビルダーへ登録します（任意）。
    /// </summary>
    /// <param name="endpoints">ASP.NET Core のエンドポイントルートビルダー。</param>
    /// <remarks>
    /// 注意点：既定実装は何も行いません。管理 API を公開するモジュールのみオーバーライドします。
    /// </remarks>
    void MapEndpoints(IEndpointRouteBuilder endpoints) { }

    /// <summary>
    /// [StartAsync] サーバー起動時の非同期初期化処理を実行します（任意）。
    /// </summary>
    /// <param name="cancellationToken">起動キャンセル通知用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は <see cref="Task.CompletedTask"/> を返します。
    /// </remarks>
    Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// [ValidateSettings] モジュール設定更新 API からの入力値（型・範囲・必須項目）を事前検証します（任意）。
    /// </summary>
    /// <param name="moduleConfig">保存予定の設定セクション。</param>
    /// <param name="enabled">更新後にモジュールを有効化するかどうか。</param>
    /// <returns>検証エラーメッセージの一覧（問題がない場合は空配列）。</returns>
    /// <remarks>
    /// 注意点：既定実装は空配列を返します。モジュール固有の事前検証を行う場合のみオーバーライドします。
    /// </remarks>
    IReadOnlyList<string> ValidateSettings(IConfiguration moduleConfig, bool enabled) => [];

    /// <summary>
    /// [StopAsync] サーバー停止時の非同期クリーンアップ処理を実行します（任意）。
    /// </summary>
    /// <param name="cancellationToken">停止キャンセル通知用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は <see cref="Task.CompletedTask"/> を返します。
    /// </remarks>
    Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

