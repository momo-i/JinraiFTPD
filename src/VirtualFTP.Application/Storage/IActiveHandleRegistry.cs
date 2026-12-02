// ============================================================================
// ファイル名 : IActiveHandleRegistry.cs
// 機能概要   : 転送中で保護対象となるアクティブな一時ファイルの照会インターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Application.Storage;

/// <summary>
/// 現在アクティブな書き込みハンドルに紐づく一時ファイルを照会するためのレジストリインターフェース。
/// </summary>
public interface IActiveHandleRegistry
{
    /// <summary>
    /// [IsTempFileActive] 指定されたマウントおよび相対パスの一時ファイルが現在転送中（アクティブ）かを判定します。
    /// </summary>
    /// <param name="mountId">対象マウントの識別子。</param>
    /// <param name="relativeTempPath">マウントルートからの相対一時ファイルパス。</param>
    /// <returns>アクティブな転送に使用中であれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：一時ファイル GC が実行中転送の一時ファイルを誤削除しないよう保護判定に使用されます。
    /// </remarks>
    bool IsTempFileActive(Guid mountId, string relativeTempPath);
}

