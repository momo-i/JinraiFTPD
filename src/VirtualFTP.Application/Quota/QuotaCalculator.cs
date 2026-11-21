using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Application.Quota;

public sealed record QuotaDefinition(
    Guid QuotaId,
    string PrincipalType,
    Guid PrincipalId,
    Guid? MountId,
    long MaxBytes,
    long UsedBytesCached,
    long ReservedBytes);

public sealed record QuotaEvaluationResult(
    bool IsAllowed,
    long CurrentUsedBytes,
    long TempFilesBytes,
    long ReservedBytes,
    long RequestedBytes,
    long MaxBytes);

public sealed class QuotaCalculator
{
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

