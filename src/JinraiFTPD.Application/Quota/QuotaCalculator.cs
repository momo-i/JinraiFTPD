// ============================================================================
// ファイル名 : QuotaCalculator.cs
// 機能概要   : ユーザー・グループ・マウント単位のストレージクォータ評価ロジックを提供します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Core;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Application.Quota;

/// <summary>
/// クォータ設定および現在の使用量・予約量を表す定義レコード。
/// </summary>
public sealed record QuotaDefinition(
    Guid QuotaId,
    string PrincipalType,
    Guid PrincipalId,
    Guid? MountId,
    long MaxBytes,
    long UsedBytesCached,
    long ReservedBytes);

/// <summary>
/// クォータ判定の結果および内訳バイト数を表すレコード。
/// </summary>
public sealed record QuotaEvaluationResult(
    bool IsAllowed,
    long CurrentUsedBytes,
    long TempFilesBytes,
    long ReservedBytes,
    long RequestedBytes,
    long MaxBytes);

/// <summary>
/// 使用済み容量・予約容量・一時ファイル容量・要求サイズを合算してクォータ超過を判定する計算クラス。
/// </summary>
public sealed class QuotaCalculator
{
    /// <summary>
    /// [Evaluate] 既知の一時ファイル合計サイズを用いてクォータ許容可否を同期的に評価します。
    /// </summary>
    /// <param name="quota">評価対象のクォータ定義。</param>
    /// <param name="requestedBytes">新規に書き込み要求されたバイト数。</param>
    /// <param name="tempFilesBytes">現在存在する一時ファイルの合計バイト数。</param>
    /// <returns>許容される場合は成功結果、超過または不正値の場合は失敗の <see cref="VfsResult{T}"/>。</returns>
    /// <remarks>
    /// 注意点：<paramref name="requestedBytes"/> または <paramref name="tempFilesBytes"/> が負値の場合は <see cref="ErrorCode.PathInvalid"/> を返します。合算時に <c>checked</c> 演算を行うため、総和が <see cref="long.MaxValue"/> を超えると <see cref="OverflowException"/> が発生します。
    /// </remarks>
    public VfsResult<QuotaEvaluationResult> Evaluate(
        QuotaDefinition quota,
        long requestedBytes,
        long tempFilesBytes)
    {
        if (requestedBytes < 0 || tempFilesBytes < 0)
        {
            return VfsResult<QuotaEvaluationResult>.Failure(ErrorCode.PathInvalid, "Byte counts cannot be negative.");
        }

        long projected = checked(quota.UsedBytesCached + quota.ReservedBytes + tempFilesBytes + requestedBytes);
        bool allowed = projected <= quota.MaxBytes;

        var eval = new QuotaEvaluationResult(
            allowed,
            quota.UsedBytesCached,
            tempFilesBytes,
            quota.ReservedBytes,
            requestedBytes,
            quota.MaxBytes);

        return allowed
            ? VfsResult<QuotaEvaluationResult>.Success(eval)
            : VfsResult<QuotaEvaluationResult>.Failure(ErrorCode.QuotaExceeded, $"Quota exceeded ({projected} > {quota.MaxBytes}).");
    }

    /// <summary>
    /// [EvaluateAsync] ストレージプロバイダーから一時ファイルサイズを取得した上でクォータを非同期評価します。
    /// </summary>
    /// <param name="quota">評価対象のクォータ定義。</param>
    /// <param name="requestedBytes">新規に書き込み要求されたバイト数。</param>
    /// <param name="mountStorageProvider">一時ファイルサイズ計算に使用するストレージプロバイダー（null 可）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>クォータ評価結果を含む <see cref="VfsResult{T}"/>。</returns>
    /// <remarks>
    /// 注意点：<paramref name="mountStorageProvider"/> が null の場合は一時ファイルサイズを 0 として評価します。
    /// </remarks>
    public async Task<VfsResult<QuotaEvaluationResult>> EvaluateAsync(
        QuotaDefinition quota,
        long requestedBytes,
        IStorageProvider? mountStorageProvider,
        CancellationToken ct = default)
    {
        long tempFilesBytes = 0;
        if (mountStorageProvider is not null)
        {
            VfsResult<long> tempSizeResult = await mountStorageProvider.CalculateTempFilesSizeAsync(ct);
            if (!tempSizeResult.IsSuccess)
            {
                return VfsResult<QuotaEvaluationResult>.Failure(tempSizeResult.ErrorCode, tempSizeResult.DebugMessage);
            }

            tempFilesBytes = tempSizeResult.Value;
        }

        return Evaluate(quota, requestedBytes, tempFilesBytes);
    }
}

