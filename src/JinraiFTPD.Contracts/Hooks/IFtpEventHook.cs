// ============================================================================
// ファイル名 : IFtpEventHook.cs
// 機能概要   : FTP 操作（ログイン・アップロード・削除）に介入する共通イベントフック契約
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-26
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [IFtpEventHook] Host 経由で処理される FTP イベントに対して事前検証・事後通知を行うフック契約を定義します。
/// </summary>
/// <remarks>
/// 注意点：各ハンドラメソッドは既定実装を持つため、実装クラスは関心のあるイベントのみオーバーライドできます。
/// </remarks>
public interface IFtpEventHook
{
    /// <summary>
    /// [HookId] フックを識別・ログ出力するための一意 ID を取得します。
    /// </summary>
    string HookId { get; }

    /// <summary>
    /// [Priority] フック実行順の優先度を取得します（小さい値ほど先に実行。既定値: <c>100</c>）。
    /// </summary>
    int Priority => 100;

    /// <summary>
    /// [FailurePolicy] 例外またはタイムアウト発生時のフォールバック方針を取得します（既定値: <see cref="HookFailurePolicy.FailOpen"/>）。
    /// </summary>
    HookFailurePolicy FailurePolicy => HookFailurePolicy.FailOpen;

    /// <summary>
    /// [Timeout] 1 回のフック呼び出しに許容する最大待機時間を取得します（既定値: 5 秒）。
    /// </summary>
    TimeSpan Timeout => TimeSpan.FromSeconds(5);

    /// <summary>
    /// [OnPreLoginAsync] FTP 認証実行前に呼び出され、ログイン試行の許可または拒否を判定します。
    /// </summary>
    /// <param name="ctx">ログイン試行コンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>続行可否を示す <see cref="HookResult"/>。</returns>
    /// <remarks>
    /// 注意点：既定実装は常に <see cref="HookResult.Ok"/> を返します。
    /// </remarks>
    Task<HookResult> OnPreLoginAsync(FtpLoginContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());

    /// <summary>
    /// [OnPostLoginAsync] FTP 認証処理完了後（成功・失敗双方）に通知目的で呼び出されます。
    /// </summary>
    /// <param name="ctx">認証結果を含むログインコンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は何も行いません。
    /// </remarks>
    Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// [OnPreUploadAsync] アップロード開始・コミット前検証として呼び出されます。
    /// </summary>
    /// <param name="ctx">転送コンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>アップロード続行可否を示す <see cref="HookResult"/>。</returns>
    /// <remarks>
    /// 注意点：既定実装は常に <see cref="HookResult.Ok"/> を返します。
    /// </remarks>
    Task<HookResult> OnPreUploadAsync(FtpTransferContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());

    /// <summary>
    /// [OnPostUploadAsync] ファイルアップロード完了後に通知・後処理目的で呼び出されます。
    /// </summary>
    /// <param name="ctx">完了結果を含む転送コンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は何も行いません。
    /// </remarks>
    Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// [OnUploadVerifyAsync] アップロード一時ファイルの最終配置（コミット）直前に内容検証（マルウェアスキャン・ポリシー検査等）を行います。
    /// </summary>
    /// <param name="ctx">一時ファイル参照を含むアップロード検証コンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>コミット続行可否を示す <see cref="HookResult"/>。</returns>
    /// <remarks>
    /// 注意点：既定実装は常に <see cref="HookResult.Ok"/> を返します。拒否結果を返した場合、一時ファイルは本番配置されずに破棄されます。
    /// </remarks>
    Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());

    /// <summary>
    /// [OnPreDeleteAsync] ファイルまたはディレクトリの削除実行前に呼び出されます。
    /// </summary>
    /// <param name="ctx">対象パスコンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>削除続行可否を示す <see cref="HookResult"/>。</returns>
    /// <remarks>
    /// 注意点：既定実装は常に <see cref="HookResult.Ok"/> を返します。
    /// </remarks>
    Task<HookResult> OnPreDeleteAsync(FtpPathContext ctx, CancellationToken ct) => Task.FromResult(HookResult.Ok());

    /// <summary>
    /// [OnPostDeleteAsync] ファイルまたはディレクトリの削除完了後に通知目的で呼び出されます。
    /// </summary>
    /// <param name="ctx">削除結果を含むパスコンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は何も行いません。
    /// </remarks>
    Task OnPostDeleteAsync(FtpPathContext ctx, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// [OnPostDownloadAsync] ファイルダウンロード完了後に通知・ログ転送目的で呼び出されます。
    /// </summary>
    /// <param name="ctx">完了結果を含む転送コンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は何も行いません。
    /// </remarks>
    Task OnPostDownloadAsync(FtpTransferContext ctx, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// [OnPostPathChangeAsync] ディレクトリ作成やリネーム等のパス変更完了後に通知・ログ転送目的で呼び出されます。
    /// </summary>
    /// <param name="ctx">操作種別および結果を含むパス変更コンテキスト。</param>
    /// <param name="ct">キャンセルまたはタイムアウト監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：既定実装は何も行いません。
    /// </remarks>
    Task OnPostPathChangeAsync(FtpPathChangeContext ctx, CancellationToken ct) => Task.CompletedTask;
}

