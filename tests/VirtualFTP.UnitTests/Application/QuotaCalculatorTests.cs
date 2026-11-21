using FluentAssertions;
using VirtualFTP.Application.Quota;
using VirtualFTP.Core;

namespace VirtualFTP.UnitTests.Application;

public sealed class QuotaCalculatorTests
{
    private readonly QuotaCalculator _sut = new();

    [Fact]
    public void UT008_Evaluate_IncludesTempFilesAndRejectsWhenExceeded()
    {
        var quota = new QuotaDefinition(
            QuotaId: Guid.NewGuid(),
            PrincipalType: "User",
            PrincipalId: Guid.NewGuid(),
            MountId: null,
            MaxBytes: 1_000,
            UsedBytesCached: 600,
            ReservedBytes: 100);

        // 600 (used) + 100 (reserved) + 250 (temp files) + 100 (requested) = 1050 > 1000
        VfsResult<QuotaEvaluationResult> exceeded = _sut.Evaluate(quota, requestedBytes: 100, tempFilesBytes: 250);
        exceeded.IsSuccess.Should().BeFalse();
        exceeded.ErrorCode.Should().Be(ErrorCode.QuotaExceeded);

        // 600 + 100 + 250 + 50 = 1000 <= 1000
        VfsResult<QuotaEvaluationResult> withinLimit = _sut.Evaluate(quota, requestedBytes: 50, tempFilesBytes: 250);
        withinLimit.IsSuccess.Should().BeTrue();
        withinLimit.Value!.IsAllowed.Should().BeTrue();
    }
}

