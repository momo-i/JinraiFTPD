// ============================================================================
// ファイル名 : QuotaCalculatorTests.cs
// 機能概要   : QuotaCalculator のクォータ容量評価ロジックを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Core;

namespace JinraiFTPD.UnitTests.Application;

/// <summary>
/// <see cref="QuotaCalculator"/> のクォータ計算および上限判定を検証するテストクラスです。
/// </summary>
public sealed class QuotaCalculatorTests
{
    private readonly QuotaCalculator _sut = new();

    /// <summary>
    /// [UT008_Evaluate_IncludesTempFilesAndRejectsWhenExceeded] 一時ファイル容量を含めた使用量がクォータ上限を超過する場合に拒否され、上限以内であれば許可されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

