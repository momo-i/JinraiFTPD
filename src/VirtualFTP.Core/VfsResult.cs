// ============================================================================
// ファイル名 : VfsResult.cs
// 機能概要   : VFS およびアプリケーション層の処理結果を表す Result 型を定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Core;

/// <summary>
/// 戻り値を持たない処理の成功・失敗とエラー情報を表す結果型。
/// </summary>
public readonly record struct VfsResult(ErrorCode ErrorCode, string? DebugMessage = null)
{
    public bool IsSuccess => ErrorCode == ErrorCode.Ok;

    /// <summary>
    /// [Success] 成功を表す <see cref="VfsResult"/> インスタンスを生成します。
    /// </summary>
    /// <returns>エラーコード <see cref="ErrorCode.Ok"/> を持つ成功結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static VfsResult Success() => new(ErrorCode.Ok);

    /// <summary>
    /// [Failure] 指定されたエラーコードとデバッグメッセージで失敗を表す <see cref="VfsResult"/> インスタンスを生成します。
    /// </summary>
    /// <param name="errorCode">失敗理由を示すエラーコード。</param>
    /// <param name="debugMessage">デバッグ用の補足メッセージ（省略可）。</param>
    /// <returns>指定されたエラー情報を持つ失敗結果。</returns>
    /// <remarks>
    /// 注意点：<paramref name="debugMessage"/> は null を許容します。
    /// </remarks>
    public static VfsResult Failure(ErrorCode errorCode, string? debugMessage = null) =>
        new(errorCode, debugMessage);
}

/// <summary>
/// 戻り値 <typeparamref name="T"/> を持つ処理の成功・失敗とエラー情報を表す結果型。
/// </summary>
public readonly record struct VfsResult<T>(ErrorCode ErrorCode, T? Value, string? DebugMessage = null)
{
    public bool IsSuccess => ErrorCode == ErrorCode.Ok;

    /// <summary>
    /// [Success] 結果値を含む成功の <see cref="VfsResult{T}"/> インスタンスを生成します。
    /// </summary>
    /// <param name="value">成功時に返す結果値。</param>
    /// <returns>エラーコード <see cref="ErrorCode.Ok"/> と結果値を持つ成功結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static VfsResult<T> Success(T value) => new(ErrorCode.Ok, value);

    /// <summary>
    /// [Failure] 指定されたエラーコードとデバッグメッセージで失敗を表す <see cref="VfsResult{T}"/> インスタンスを生成します。
    /// </summary>
    /// <param name="errorCode">失敗理由を示すエラーコード。</param>
    /// <param name="debugMessage">デバッグ用の補足メッセージ（省略可）。</param>
    /// <returns>結果値が既定値に設定された失敗結果。</returns>
    /// <remarks>
    /// 注意点：<paramref name="debugMessage"/> は null を許容します。
    /// </remarks>
    public static VfsResult<T> Failure(ErrorCode errorCode, string? debugMessage = null) =>
        new(errorCode, default, debugMessage);
}
