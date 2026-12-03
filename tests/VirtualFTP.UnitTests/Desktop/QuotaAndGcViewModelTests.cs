// ============================================================================
// ファイル名 : QuotaAndGcViewModelTests.cs
// 機能概要   : StorageSizeHelper の容量単位換算・SCR-032 Quota管理・手動GCサマリー表示の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-03
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Desktop.Models;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;

namespace VirtualFTP.UnitTests.Desktop;

/// <summary>
/// [QuotaAndGcViewModelTests] SCR-032 の容量単位変換ロジックおよび Desktop ViewModel の Quota・GC 操作をテストするクラスです。
/// </summary>
public sealed class QuotaAndGcViewModelTests
{
    /// <summary>
    /// [UT_QUOTA_001_StorageSizeHelper_ConvertsUnitsAndFormatsReadableStrings] MB/GB/TB ↔ バイト変換、無制限処理、人間可読フォーマット、使用率計算を検証します。
    /// </summary>
    [Fact]
    public void UT_QUOTA_001_StorageSizeHelper_ConvertsUnitsAndFormatsReadableStrings()
    {
        StorageSizeHelper.TryToBytes(100m, "MB", false, out long mb100, out _).Should().BeTrue();
        mb100.Should().Be(100L * 1024 * 1024);

        StorageSizeHelper.TryToBytes(1m, "GB", false, out long gb1, out _).Should().BeTrue();
        gb1.Should().Be(1_073_741_824L);

        StorageSizeHelper.TryToBytes(2m, "TB", false, out long tb2, out _).Should().BeTrue();
        tb2.Should().Be(2L * 1024 * 1024 * 1024 * 1024);

        StorageSizeHelper.TryToBytes(999m, "GB", true, out long unlim, out _).Should().BeTrue();
        unlim.Should().Be(0);

        StorageSizeHelper.TryToBytes(-1m, "GB", false, out _, out string? negErr).Should().BeFalse();
        negErr.Should().NotBeNullOrWhiteSpace();

        StorageSizeHelper.FromBytesToInput(0).Should().Be((0m, "GB", true));
        StorageSizeHelper.FromBytesToInput(500L * 1024 * 1024).Should().Be((500m, "MB", false));
        StorageSizeHelper.FromBytesToInput(1_073_741_824L).Should().Be((1m, "GB", false));
        StorageSizeHelper.FromBytesToInput(2L * 1024 * 1024 * 1024 * 1024).Should().Be((2m, "TB", false));

        StorageSizeHelper.FormatBytes(0, zeroAsUnlimited: true).Should().Be("無制限");
        StorageSizeHelper.FormatBytes(0, zeroAsUnlimited: false).Should().Be("0 B");
        StorageSizeHelper.FormatBytes(500L * 1024 * 1024).Should().Be("500 MB");
        StorageSizeHelper.FormatBytes(1_073_741_824L).Should().Be("1.00 GB");
        StorageSizeHelper.CalculateUsagePercent(536_870_912L, 1_073_741_824L).Should().BeApproximately(50.0, 0.01);
        StorageSizeHelper.CalculateUsagePercent(1000L, 0).Should().Be(0.0);
    }

    /// <summary>
    /// [UT_QUOTA_002_MainWindowViewModel_LoadsQuotasResolvesNamesSavesEditsAndDeletes] ユーザー/グループ一覧からの名前解決、プリセット・単位換算保存、編集反映、削除フローを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_QUOTA_002_MainWindowViewModel_LoadsQuotasResolvesNamesSavesEditsAndDeletes()
    {
        Guid userId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Guid groupId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var quotas = new List<DesktopQuota>
        {
            new(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                "User",
                userId,
                MaxBytes: 1_073_741_824L,
                UsedBytesCached: 268_435_456L,
                ReservedBytes: 0,
                UpdatedAtUtc: new DateTimeOffset(2026, 12, 3, 1, 0, 0, TimeSpan.Zero)),
        };

        long? lastPutMaxBytes = null;
        string? lastPutType = null;
        Guid? deletedId = null;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/users" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(userId, "alice", true, "/", 0),
                });
            }

            if (path == "/api/v1/groups" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpGroup(groupId, "ftp-admins", "Admins", true),
                });
            }

            if (path == "/api/v1/quotas" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, quotas);
            }

            if (path == "/api/v1/quotas" && req.Method == HttpMethod.Put)
            {
                string body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using JsonDocument doc = JsonDocument.Parse(body);
                lastPutType = doc.RootElement.GetProperty("principalType").GetString();
                Guid pid = doc.RootElement.GetProperty("principalId").GetGuid();
                long maxB = doc.RootElement.GetProperty("maxBytes").GetInt64();
                lastPutMaxBytes = maxB;
                var upserted = new DesktopQuota(Guid.NewGuid(), lastPutType!, pid, maxB, 0, 0, DateTimeOffset.UtcNow);
                quotas.RemoveAll(q => q.PrincipalType == lastPutType && q.PrincipalId == pid);
                quotas.Add(upserted);
                return JsonResponse(HttpStatusCode.OK, upserted);
            }

            if (path.StartsWith("/api/v1/quotas/", StringComparison.Ordinal) && req.Method == HttpMethod.Delete)
            {
                Guid id = Guid.Parse(path["/api/v1/quotas/".Length..]);
                deletedId = id;
                quotas.RemoveAll(q => q.Id == id);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");

        await vm.LoadQuotasCommand.ExecuteAsync(null);
        vm.IsQuotasEmpty.Should().BeFalse();
        vm.QuotaRows.Should().ContainSingle();
        MainWindowViewModel.DesktopQuotaRow row = vm.QuotaRows[0];
        row.PrincipalDisplayName.Should().Be("alice");
        row.MaxBytesDisplay.Should().Be("1.00 GB");
        row.UsagePercent.Should().BeApproximately(25.0, 0.1);
        row.ShowUsageBar.Should().BeTrue();

        // 編集ボタンで行データをフォームへ反映
        vm.EditQuotaRowCommand.Execute(row);
        vm.SelectedQuotaPrincipalType.Should().Be("User");
        vm.SelectedQuotaPrincipal!.Id.Should().Be(userId);
        vm.QuotaLimitValue.Should().Be(1m);
        vm.SelectedQuotaUnit.Should().Be("GB");
        vm.IsQuotaUnlimited.Should().BeFalse();

        // Group へ切り替えて 10 GB プリセットで保存
        vm.SelectedQuotaPrincipalType = "Group";
        vm.QuotaPrincipalOptions.Should().ContainSingle(o => o.Id == groupId && o.DisplayName == "ftp-admins");
        vm.ApplyQuotaPresetCommand.Execute("10 GB");
        await vm.SaveQuotaCommand.ExecuteAsync(null);

        lastPutType.Should().Be("Group");
        lastPutMaxBytes.Should().Be(10L * 1024 * 1024 * 1024);
        vm.QuotaRows.Should().Contain(r => r.PrincipalType == "Group" && r.PrincipalDisplayName == "ftp-admins" && r.MaxBytesDisplay == "10.00 GB");

        // 確認フロー付きで alice の Quota を削除
        MainWindowViewModel.DesktopQuotaRow aliceRow = vm.QuotaRows.First(r => r.PrincipalDisplayName == "alice");
        vm.RequestDeleteQuotaRowCommand.Execute(aliceRow);
        vm.HasPendingDeleteQuota.Should().BeTrue();
        await vm.ConfirmDeleteQuotaRowCommand.ExecuteAsync(null);

        deletedId.Should().Be(aliceRow.Id);
        vm.HasPendingDeleteQuota.Should().BeFalse();
        vm.QuotaRows.Should().NotContain(r => r.PrincipalDisplayName == "alice");
    }

    /// <summary>
    /// [UT_QUOTA_003_MainWindowViewModel_RunTempGcFormatsSummaryAndRawJson] 手動 GC 実行時にサマリーカード・解放容量・表示タイムゾーン変換日時・Raw JSON が構築されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_QUOTA_003_MainWindowViewModel_RunTempGcFormatsSummaryAndRawJson()
    {
        var executedUtc = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new { displayTimeZone = "Asia/Tokyo" });
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/maintenance/gc-temp" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    deletedTempFiles = 4,
                    freedBytes = 5_242_880L,
                    executedAtUtc = executedUtc,
                });
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("operator1", "Operator");
        await vm.LoadSettingsAsync();

        await vm.RunTempGcCommand.ExecuteAsync(null);

        vm.HasTempGcResult.Should().BeTrue();
        vm.IsTempGcRunning.Should().BeFalse();
        vm.TempGcStatusBadgeText.Should().Be("成功");
        vm.TempGcDeletedFilesDisplay.Should().Be("4 件");
        vm.TempGcFreedSpaceDisplay.Should().Be("5 MB");
        vm.TempGcExecutedAtDisplay.Should().Be("2026/12/03 19:00:00");
        vm.TempGcRawJson.Should().Contain("DeletedTempFiles");
    }

    /// <summary>
    /// [JsonResponse] テスト用の JSON HTTP レスポンスを構築します。
    /// </summary>
    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    /// <summary>
    /// [StubHttpHandler] テスト用の HTTP リクエストインターセプトハンドラーです。
    /// </summary>
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}

