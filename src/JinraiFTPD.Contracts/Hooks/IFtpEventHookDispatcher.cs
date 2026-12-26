// ============================================================================
// ファイル名 : IFtpEventHookDispatcher.cs
// 機能概要   : 登録済み IFtpEventHook 群を優先順・タイムアウト・例外隔離付きで実行するディスパッチャ契約
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-26
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [IFtpEventHookDispatcher] FTP イベントフック（Pre 系・Post 系）の統合ディスパッチ契約を定義します。
/// </summary>
public interface IFtpEventHookDispatcher
{
    /// <summary>
    /// [DispatchPreLoginAsync] 認証実行前のフック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">ログイン試行コンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フックが許可した場合は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    Task<HookResult> DispatchPreLoginAsync(FtpLoginContext ctx, CancellationToken ct = default);

    /// <summary>
    /// [DispatchPostLoginAsync] 認証完了後の通知フック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">認証結果を含むログインコンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フック完了を表すタスク。</returns>
    Task DispatchPostLoginAsync(FtpLoginContext ctx, CancellationToken ct = default);

    /// <summary>
    /// [DispatchPreUploadAsync] アップロード開始前のフック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">転送コンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フックが許可した場合は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    Task<HookResult> DispatchPreUploadAsync(FtpTransferContext ctx, CancellationToken ct = default);

    /// <summary>
    /// [DispatchPostUploadAsync] アップロード完了後の通知フック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">転送完了結果を含むコンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フック完了を表すタスク。</returns>
    Task DispatchPostUploadAsync(FtpTransferContext ctx, CancellationToken ct = default);

    /// <summary>
    /// [DispatchUploadVerifyAsync] アップロード確定（コミット）直前の内容検証フック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">検証対象のアップロードコンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フックが許可した場合は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    Task<HookResult> DispatchUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct = default)
        => Task.FromResult(HookResult.Ok());

    /// <summary>
    /// [DispatchPreDeleteAsync] 削除実行前のフック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">削除対象パスコンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フックが許可した場合は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    Task<HookResult> DispatchPreDeleteAsync(FtpPathContext ctx, CancellationToken ct = default);

    /// <summary>
    /// [DispatchPostDeleteAsync] 削除完了後の通知フック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">削除結果を含むパスコンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フック完了を表すタスク。</returns>
    Task DispatchPostDeleteAsync(FtpPathContext ctx, CancellationToken ct = default);

    /// <summary>
    /// [DispatchPostDownloadAsync] ダウンロード完了後の通知フック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">転送完了結果を含むコンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フック完了を表すタスク。</returns>
    Task DispatchPostDownloadAsync(FtpTransferContext ctx, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>
    /// [DispatchPostPathChangeAsync] パス変更（MKDIR / RENAME 等）完了後の通知フック群を優先順に実行します。
    /// </summary>
    /// <param name="ctx">パス変更コンテキスト。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>全フック完了を表すタスク。</returns>
    Task DispatchPostPathChangeAsync(FtpPathChangeContext ctx, CancellationToken ct = default) => Task.CompletedTask;
}

