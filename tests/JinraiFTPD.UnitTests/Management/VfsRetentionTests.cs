// ============================================================================
// ファイル名 : VfsRetentionTests.cs
// 機能概要   : VFS ファイル保持ポリシー（自動削除禁止ガード・Dry-Run・ArchiveMove/Zip・空ディレクトリ保護・API・Desktop VM）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [VfsRetentionTests] VFS ファイル保持ポリシー機能の安全ガード・アーカイブ・手動削除・API・Desktop VM 連携を検証します。
/// </summary>
public sealed class VfsRetentionTests
{
    /// <summary>
    /// [UT_RET_001_AutoDeleteHardGuard_BlocksScheduledAndRunAllAndRequiresConfirmDelete]
    /// <c>Action == Delete</c> かつ <c>Enabled == true</c> のポリシーが、定期実行（<c>Scheduled</c>）および一括実行（<c>RunAll</c>）で
    /// 絶対に削除を実行せずスキップされ、手動実行でも <c>confirmDelete == false</c> なら拒否され、<c>true</c> のみ削除されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_001_AutoDeleteHardGuard_BlocksScheduledAndRunAllAndRequiresConfirmDelete()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        string oldFile = fx.WriteFile("old.log", "old data", daysAgo: 45);

        VfsRetentionOperationResult<VfsRetentionPolicyDto> created = await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                Name: "Manual Delete Policy",
                Enabled: true,
                TargetVirtualPath: "/",
                IncludeSubdirectories: true,
                FilePattern: "*.log",
                ExcludePatterns: null,
                AgeBasis: VfsRetentionAgeBases.LastWriteTimeUtc,
                RetentionDays: 30,
                Action: VfsRetentionActions.Delete,
                ArchiveDestinationPath: null,
                DeleteEmptyDirectories: false),
            "admin",
            "127.0.0.1");
        created.StatusCode.Should().Be(StatusCodes.Status201Created);
        string policyId = created.Value!.Id;

        // 1) Scheduled 実行はハードガードで無条件スキップ
        VfsRetentionOperationResult<VfsRetentionRunResultDto> sched = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: false, VfsRetentionTriggers.Scheduled, confirmDelete: true, "system", "127.0.0.1");
        sched.Value!.Status.Should().Be(VfsRetentionRunStatuses.Skipped);
        File.Exists(oldFile).Should().BeTrue("Scheduled 実行では絶対に削除されてはいけません");

        // 2) RunAll 実行もハードガードで無条件スキップ
        VfsRetentionOperationResult<IReadOnlyList<VfsRetentionRunResultDto>> runAll = await fx.Service.RunAllArchivePoliciesAsync(
            isDryRun: false, VfsRetentionTriggers.Scheduled, "system", "127.0.0.1");
        runAll.Value!.Should().ContainSingle(r => r.PolicyId == policyId && r.Status == VfsRetentionRunStatuses.Skipped);
        File.Exists(oldFile).Should().BeTrue("RunAll 実行では絶対に削除されてはいけません");

        // 3) 手動実行でも confirmDelete: false なら 400 で拒否
        VfsRetentionOperationResult<VfsRetentionRunResultDto> unconfirmed = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: false, "admin", "127.0.0.1");
        unconfirmed.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        File.Exists(oldFile).Should().BeTrue("confirmDelete=false では絶対に削除されてはいけません");

        // 4) 手動実行かつ confirmDelete: true の場合のみ削除
        VfsRetentionOperationResult<VfsRetentionRunResultDto> confirmed = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: true, "admin", "127.0.0.1");
        confirmed.StatusCode.Should().Be(StatusCodes.Status200OK);
        confirmed.Value!.ProcessedCount.Should().Be(1);
        File.Exists(oldFile).Should().BeFalse();
    }

    /// <summary>
    /// [UT_RET_002_RetentionDaysAndDryRun_TargetsOnlyExpiredAndMakesNoChanges]
    /// 期限超過ファイルのみ対象となり、期限内ファイルが残ること、Dry-Run が一切変更せずプレビューを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_002_RetentionDaysAndDryRun_TargetsOnlyExpiredAndMakesNoChanges()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        string expired = fx.WriteFile("expired.txt", "1234567890", daysAgo: 40);
        string fresh = fx.WriteFile("fresh.txt", "keep me", daysAgo: 5);

        string policyId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "DryRun Test", false, "/", true, "*", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.Delete, null, false),
            "admin", "127.0.0.1")).Value!.Id;

        VfsRetentionOperationResult<VfsRetentionRunResultDto> dry = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: true, VfsRetentionTriggers.Manual, confirmDelete: false, "admin", "127.0.0.1");
        dry.StatusCode.Should().Be(StatusCodes.Status200OK);
        dry.Value!.IsDryRun.Should().BeTrue();
        dry.Value.MatchedCount.Should().Be(1);
        dry.Value.ProcessedCount.Should().Be(0);
        dry.Value.ReclaimedBytes.Should().Be(10);
        dry.Value.PreviewFiles.Should().ContainSingle(f => f.RelativePath == "expired.txt" && f.PlannedAction == "Delete");
        File.Exists(expired).Should().BeTrue();
        File.Exists(fresh).Should().BeTrue();
    }

    /// <summary>
    /// [UT_RET_003_TempFilesAndExcludePatterns_AreAlwaysProtected]
    /// <c>.vftp.part.*.tmp</c> 一時ファイルおよび <c>ExcludePatterns</c> 一致ファイルが常に保護されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_003_TempFilesAndExcludePatterns_AreAlwaysProtected()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        string tempPart = fx.WriteFile(".vftp.part.abc123.tmp", "uploading", daysAgo: 90);
        string excluded = fx.WriteFile("important.keep", "do not touch", daysAgo: 90);
        string target = fx.WriteFile("old.log", "remove me", daysAgo: 90);

        string policyId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "Exclude Test", false, "/", true, "*", "*.keep",
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.Delete, null, false),
            "admin", "127.0.0.1")).Value!.Id;

        VfsRetentionOperationResult<VfsRetentionRunResultDto> res = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: true, "admin", "127.0.0.1");
        res.Value!.ProcessedCount.Should().Be(1);
        File.Exists(tempPart).Should().BeTrue();
        File.Exists(excluded).Should().BeTrue();
        File.Exists(target).Should().BeFalse();
    }

    /// <summary>
    /// [UT_RET_004_DeleteEmptyDirectories_RemovesEmptySubdirsButProtectsRoot]
    /// <c>DeleteEmptyDirectories == true</c> 時に空サブディレクトリが削除され、ルートディレクトリ自身は保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_004_DeleteEmptyDirectories_RemovesEmptySubdirsButProtectsRoot()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        string target = fx.WriteFile("a/b/c/old.log", "bye", daysAgo: 60);
        string emptySub = Path.Combine(fx.MountRoot, "a");

        string policyId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "EmptyDir Cleanup", false, "/", true, "*.log", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.Delete, null, DeleteEmptyDirectories: true),
            "admin", "127.0.0.1")).Value!.Id;

        await fx.Service.RunPolicyAsync(policyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: true, "admin", "127.0.0.1");
        File.Exists(target).Should().BeFalse();
        Directory.Exists(emptySub).Should().BeFalse();
        Directory.Exists(fx.MountRoot).Should().BeTrue("対象ルートディレクトリ自身は絶対に削除されてはいけません");
    }

    /// <summary>
    /// [UT_RET_005_ArchiveMove_PreservesHierarchyAndRenamesOnConflict]
    /// <c>ArchiveMove</c> が相対階層を維持して退避し、同名ファイル衝突時に上書きせずタイムスタンプ付きファイル名へ退避することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_005_ArchiveMove_PreservesHierarchyAndRenamesOnConflict()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        string src = fx.WriteFile("logs/app.log", "new-archived-content", daysAgo: 60);
        string existingConflictDir = Path.Combine(fx.ArchiveDir, "logs");
        Directory.CreateDirectory(existingConflictDir);
        string existingConflict = Path.Combine(existingConflictDir, "app.log");
        await File.WriteAllTextAsync(existingConflict, "original-keep");

        string policyId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "Move Policy", true, "/", true, "*.log", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.ArchiveMove, fx.ArchiveDir, false),
            "admin", "127.0.0.1")).Value!.Id;

        VfsRetentionOperationResult<VfsRetentionRunResultDto> res = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: false, "admin", "127.0.0.1");
        res.Value!.ProcessedCount.Should().Be(1);
        File.Exists(src).Should().BeFalse();
        (await File.ReadAllTextAsync(existingConflict)).Should().Be("original-keep");

        string[] archivedFiles = Directory.GetFiles(existingConflictDir, "app*.log");
        archivedFiles.Should().HaveCount(2);
        archivedFiles.Any(f => f != existingConflict && File.ReadAllText(f) == "new-archived-content").Should().BeTrue();
    }

    /// <summary>
    /// [UT_RET_006_ArchiveZip_ZipsFilesCleansSourcesAndAvoidsSelfLoop]
    /// <c>ArchiveZip</c> が対象ディレクトリ配下のアーカイブ先を除外してループを防止しつつ ZIP 格納と元ファイル整理を行うことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_006_ArchiveZip_ZipsFilesCleansSourcesAndAvoidsSelfLoop()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        string nestedArchive = Path.Combine(fx.MountRoot, "archive");
        Directory.CreateDirectory(nestedArchive);
        string existingZip = Path.Combine(nestedArchive, "already-archived.zip");
        await File.WriteAllTextAsync(existingZip, "oldzip");
        File.SetLastWriteTimeUtc(existingZip, fx.Clock.GetUtcNow().AddDays(-90).UtcDateTime);

        string oldFile = fx.WriteFile("sub/report.csv", "col1,col2", daysAgo: 45);

        string policyId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "Zip Policy", true, "/", true, "*", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.ArchiveZip, nestedArchive, false),
            "admin", "127.0.0.1")).Value!.Id;

        VfsRetentionOperationResult<VfsRetentionRunResultDto> res = await fx.Service.RunPolicyAsync(
            policyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: false, "admin", "127.0.0.1");
        res.Value!.ProcessedCount.Should().Be(1);
        File.Exists(oldFile).Should().BeFalse();
        File.Exists(existingZip).Should().BeTrue("対象配下のアーカイブ先はループ防止のため保護される必要があります");

        string createdZip = Directory.GetFiles(nestedArchive, "retention-archive-*.zip").Single();
        using ZipArchive zip = ZipFile.OpenRead(createdZip);
        zip.Entries.Select(e => e.FullName).Should().Equal("sub/report.csv");
    }

    /// <summary>
    /// [UT_RET_007_MaxFilesPerRun_NonLocalMount_AndSamePathValidation]
    /// <c>MaxFilesPerRun</c> 上限遵守、非ローカルマウント（S3 等）の安全スキップ、および同一パス指定のバリデーション拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_007_MaxFilesPerRun_NonLocalMount_AndSamePathValidation()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        for (int i = 0; i < 5; i++)
        {
            fx.WriteFile($"f{i}.log", "data", daysAgo: 40);
        }

        await fx.Service.UpdateSettingsAsync(new VfsRetentionSettingsDto(false, 360, 2), "admin", "127.0.0.1");

        // 同一パス指定は拒否
        VfsRetentionOperationResult<VfsRetentionPolicyDto> badSame = await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "Bad Same Path", false, "/", true, "*", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.ArchiveMove, fx.MountRoot, false),
            "admin", "127.0.0.1");
        badSame.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // MaxFilesPerRun=2 が守られること
        string moveId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "Limited Move", true, "/", true, "*.log", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.ArchiveMove, fx.ArchiveDir, false),
            "admin", "127.0.0.1")).Value!.Id;
        VfsRetentionOperationResult<VfsRetentionRunResultDto> limitedRes = await fx.Service.RunPolicyAsync(
            moveId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: false, "admin", "127.0.0.1");
        limitedRes.Value!.ProcessedCount.Should().Be(2);

        // 非ローカル (S3) マウントは Skipped になること
        string s3PolicyId = (await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "S3 Skip", false, "/s3data", true, "*", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.Delete, null, false),
            "admin", "127.0.0.1")).Value!.Id;
        VfsRetentionOperationResult<VfsRetentionRunResultDto> s3Res = await fx.Service.RunPolicyAsync(
            s3PolicyId, isDryRun: false, VfsRetentionTriggers.Manual, confirmDelete: true, "admin", "127.0.0.1");
        s3Res.Value!.Status.Should().Be(VfsRetentionRunStatuses.Skipped);
    }

    /// <summary>
    /// [UT_RET_008_BackgroundService_CompletesWithoutThrowingOperationCanceledExceptionOnStop]
    /// <see cref="VfsRetentionBackgroundService"/> が停止キャンセル時に例外を漏らさず <see cref="TaskStatus.RanToCompletion"/> で終了することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_008_BackgroundService_CompletesWithoutThrowingOperationCanceledExceptionOnStop()
    {
        await using TestFixture fx = await TestFixture.CreateAsync();
        using var bg = new VfsRetentionBackgroundService(fx.Service, NullLogger<VfsRetentionBackgroundService>.Instance);
        await bg.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await bg.StopAsync(CancellationToken.None);

        bg.ExecuteTask.Should().NotBeNull();
        bg.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        bg.ExecuteTask.IsCanceled.Should().BeFalse();
        bg.ExecuteTask.IsFaulted.Should().BeFalse();
        bg.ExecuteTask.Status.Should().Be(TaskStatus.RanToCompletion);
    }

    /// <summary>
    /// [UT_RET_009_ManagementApiAndDesktopViewModel_EnforceRbacConfirmDeleteAndHistory]
    /// 管理 API の認証/RBAC/<c>confirmDelete</c> 400 ガードおよび Desktop <see cref="MainWindowViewModel"/> 連携を検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_009_ManagementApiAndDesktopViewModel_EnforceRbacConfirmDeleteAndHistory()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"jinrai-ret-api-{Guid.NewGuid():N}");
        string mountRoot = Path.Combine(tempBase, "mount");
        Directory.CreateDirectory(mountRoot);
        string oldFile = Path.Combine(mountRoot, "old.log");
        await File.WriteAllTextAsync(oldFile, "api test");
        File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-60));

        string dbPath = Path.Combine(tempBase, "retention-api.db");
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
        builder.Services.AddSingleton(new VfsRetentionOptions(InitialStartupDelay: TimeSpan.FromHours(1)));
        builder.Services.AddSingleton(new UpdateCheckOptions(InitialStartupDelay: TimeSpan.FromHours(1)));
        builder.Services.AddJinraiFtpdManagementApi();

        WebApplication app = builder.Build();
        bool appStarted = false;
        try
        {
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
                await db.EnsureSqliteSchemaColumnsAsync();
                db.Mounts.Add(new MountEntity
                {
                    VirtualPath = "/",
                    ProviderType = "Local",
                    ProviderConfigEnc = mountRoot,
                    IsEnabled = true,
                    IsReadOnly = false,
                });
                await db.SaveChangesAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();
            appStarted = true;

            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string opToken = sessions.CreateSession(Guid.CreateVersion7(), "op1", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;
            string baseUrl = app.Urls.First();

            using var rawHttp = new HttpClient { BaseAddress = new Uri(baseUrl) };
            (await rawHttp.GetAsync("/api/v1/retention/policies")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/retention/policies"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new VfsRetentionPolicyUpsertRequest(
                    "Op Forbidden", false, "/", true, "*", null,
                    VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                    VfsRetentionActions.Delete, null, false));
                (await rawHttp.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // Desktop VM 経由の作成・Dry-Run・confirmDelete ガード・確定実行
            var client = new ManagementApiClient(new HttpClient { BaseAddress = new Uri(baseUrl) });
            client.SetBearerToken(superToken);
            var vm = new MainWindowViewModel(client);
            vm.CurrentRole = "SuperAdmin";
            vm.IsAuthenticated = true;

            vm.RetentionNameInput = "API Delete Rule";
            vm.RetentionTargetVirtualPathInput = "/";
            vm.RetentionActionInput = VfsRetentionActions.Delete;
            vm.RetentionDaysInput = 30;
            vm.RetentionEnabledInput = true;
            await vm.SaveRetentionPolicyCommand.ExecuteAsync(null);
            vm.RetentionErrorMessage.Should().BeEmpty();
            vm.RetentionPolicyRows.Should().HaveCount(1);
            vm.RetentionPolicyRows[0].IsDeleteAction.Should().BeTrue();
            vm.RetentionPolicyRows[0].ScheduleDisplay.Should().Be("対象外 (手動のみ)");

            string createdId = vm.RetentionPolicyRows[0].Policy.Id;

            // 空ボディ POST /run は 400 で拒否
            using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/retention/policies/{createdId}/run"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                (await rawHttp.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }
            File.Exists(oldFile).Should().BeTrue();

            // Dry-Run
            await vm.DryRunRetentionPolicyCommand.ExecuteAsync(vm.RetentionPolicyRows[0]);
            vm.RetentionErrorMessage.Should().BeEmpty();
            vm.HasRetentionPreview.Should().BeTrue();
            vm.RetentionPreviewRows.Should().ContainSingle(r => r.RelativePath == "old.log");

            // run-all は Delete をスキップ
            await vm.RunAllArchivePoliciesCommand.ExecuteAsync(null);
            vm.RetentionErrorMessage.Should().BeEmpty();
            File.Exists(oldFile).Should().BeTrue();

            // 手動削除確認フロー
            await vm.RequestManualRunRetentionPolicyCommand.ExecuteAsync(vm.RetentionPolicyRows[0]);
            vm.HasPendingDeleteRunPolicy.Should().BeTrue();
            vm.CanExecuteConfirmedManualDelete.Should().BeFalse();
            vm.ConfirmManualDeleteChecked = true;
            vm.CanExecuteConfirmedManualDelete.Should().BeTrue();
            await vm.ConfirmManualDeleteRunCommand.ExecuteAsync(null);
            vm.RetentionErrorMessage.Should().BeEmpty();
            File.Exists(oldFile).Should().BeFalse();
            vm.RetentionHistoryRows.Should().NotBeEmpty();
            vm.RetentionHistoryRows.Should().Contain(r => r.Action == VfsRetentionActions.Delete && r.Status == VfsRetentionRunStatuses.Succeeded);
        }
        finally
        {
            if (appStarted)
            {
                await app.StopAsync();
            }

            await app.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempBase))
            {
                Directory.Delete(tempBase, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_RET_010_PathSafetyGuard_BlocksDriveRootsOsSystemDirsAndAppDirs]
    /// <see cref="RetentionPathSafetyGuard"/> が Windows / Linux 双方のドライブルート・UNC ルート・
    /// OS 重要ディレクトリ・JinraiFTPD 自身の保護ディレクトリおよびその親ディレクトリを確実にブロックし、
    /// 安全なデータ/一時サブディレクトリのみ許可することを検証します。
    /// </summary>
    [Fact]
    public void UT_RET_010_PathSafetyGuard_BlocksDriveRootsOsSystemDirsAndAppDirs()
    {
        string[] winProtected = [@"D:\src\VirtualFTP\app", @"D:\src\VirtualFTP\app\data"];
        string winTempRoot = @"C:\Users\alice\AppData\Local\Temp";

        string[] winBlocked =
        [
            @"C:\",
            @"D:\",
            @"E:\",
            @"\\server\share",
            @"\\server\share\",
            @"\\?\C:\Data\ftp",
            @"\\.\C:\Data\ftp",
            @"C:\Windows",
            @"C:\Windows\System32",
            @"C:\Program Files",
            @"C:\Program Files\SomeApp",
            @"C:\Program Files (x86)",
            @"C:\Users",
            @"C:\ProgramData",
            @"C:\$Recycle.Bin",
            @"C:\Recovery",
            @"C:\System Volume Information",
            @"C:\Boot",
            @"C:\EFI",
            winTempRoot,
            @"D:\src\VirtualFTP\app",
            @"D:\src\VirtualFTP\app\data",
            @"D:\src\VirtualFTP\app\data\sub",
            @"D:\src\VirtualFTP",
            @"D:\src",
        ];

        foreach (string path in winBlocked)
        {
            bool ok = RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                path,
                out string? reason,
                isWindowsOverride: true,
                protectedAppDirectories: winProtected,
                tempDirectoryOverride: winTempRoot);
            ok.Should().BeFalse($"Windows 危険パス '{path}' はハードブロックされる必要があります");
            reason.Should().NotBeNullOrWhiteSpace();
        }

        string[] winAllowed =
        [
            @"C:\Users\alice\AppData\Local\Temp\jinrai-ret-test-123\mount",
            @"D:\FtpData\incoming",
            @"E:\Archives\2026",
            @"\\fileserver\ftpshare\archive\2026",
        ];

        foreach (string path in winAllowed)
        {
            bool ok = RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                path,
                out string? reason,
                isWindowsOverride: true,
                protectedAppDirectories: winProtected,
                tempDirectoryOverride: winTempRoot);
            ok.Should().BeTrue($"Windows 安全パス '{path}' は許可される必要があります (拒否理由: {reason})");
        }

        string[] linuxProtected = ["/opt/jinraiftpd", "/opt/jinraiftpd/data"];
        string linuxTempRoot = "/tmp";

        string[] linuxBlocked =
        [
            "/",
            "/bin",
            "/sbin",
            "/usr",
            "/usr/bin",
            "/lib",
            "/lib64",
            "/etc",
            "/etc/nginx",
            "/boot",
            "/dev",
            "/proc",
            "/sys",
            "/run",
            "/root",
            "/var",
            "/home",
            "/tmp",
            "/opt/jinraiftpd",
            "/opt/jinraiftpd/data",
            "/opt/jinraiftpd/data/logs",
            "/opt",
        ];

        foreach (string path in linuxBlocked)
        {
            bool ok = RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                path,
                out string? reason,
                isWindowsOverride: false,
                protectedAppDirectories: linuxProtected,
                tempDirectoryOverride: linuxTempRoot);
            ok.Should().BeFalse($"Linux 危険パス '{path}' はハードブロックされる必要があります");
            reason.Should().NotBeNullOrWhiteSpace();
        }

        string[] linuxAllowed =
        [
            "/var/lib/jinraiftpd/ftp_data",
            "/home/ftpuser/uploads",
            "/srv/ftp/archive",
            "/tmp/jinrai-ret-test-123/mount",
        ];

        foreach (string path in linuxAllowed)
        {
            bool ok = RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                path,
                out string? reason,
                isWindowsOverride: false,
                protectedAppDirectories: linuxProtected,
                tempDirectoryOverride: linuxTempRoot);
            ok.Should().BeTrue($"Linux 安全パス '{path}' は許可される必要があります (拒否理由: {reason})");
        }

        // 実ホスト環境での自己防衛チェック（AppContext.BaseDirectory およびその親ディレクトリ）
        RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(AppContext.BaseDirectory, out _).Should().BeFalse();
        DirectoryInfo? appParent = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        appParent.Should().NotBeNull();
        RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(appParent!.FullName, out _).Should().BeFalse();

        string safeTempSub = Path.Combine(Path.GetTempPath(), $"jinrai-guard-ok-{Guid.NewGuid():N}");
        RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(safeTempSub, out string? safeErr).Should().BeTrue(safeErr);
    }

    /// <summary>
    /// [UT_RET_011_NormalizeVirtualPath_AndCreatePolicy_RejectPhysicalDriveUncAndTraversalBypass]
    /// <see cref="VfsRetentionHelper.NormalizeVirtualPath"/> および <see cref="VfsRetentionService.CreatePolicyAsync"/> が
    /// 物理ドライブ指定・UNC・<c>..</c>・バックスラッシュ・コロン等の <c>Path.Combine</c> バイパス試行や
    /// 危険なアーカイブ先パスを 400 BadRequest で確実に拒否することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_011_NormalizeVirtualPath_AndCreatePolicy_RejectPhysicalDriveUncAndTraversalBypass()
    {
        string[] invalidVirtualPaths =
        [
            @"C:\",
            @"C:\Windows",
            "/C:/Windows",
            @"\\server\share",
            @"\\?\C:\",
            "../etc",
            "/a/../b",
            "relative/no-leading-slash",
            @"/dir\sub",
            "/file:ads",
            "/bad\0null",
        ];

        foreach (string bad in invalidVirtualPaths)
        {
            VfsRetentionHelper.NormalizeVirtualPath(bad).Should().BeNull($"不正な仮想パス '{bad}' は拒否される必要があります");
        }

        VfsRetentionHelper.NormalizeVirtualPath("/").Should().Be("/");
        VfsRetentionHelper.NormalizeVirtualPath("/uploads").Should().Be("/uploads");
        VfsRetentionHelper.NormalizeVirtualPath("/uploads/logs/").Should().Be("/uploads/logs");

        await using TestFixture fx = await TestFixture.CreateAsync();

        foreach (string bypass in new[] { @"C:\", @"C:\Windows", @"\\server\share", "../" })
        {
            VfsRetentionOperationResult<VfsRetentionPolicyDto> res = await fx.Service.CreatePolicyAsync(
                new VfsRetentionPolicyUpsertRequest(
                    "Bypass Attempt", false, bypass, true, "*", null,
                    VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                    VfsRetentionActions.Delete, null, false),
                "admin", "127.0.0.1");
            res.StatusCode.Should().Be(StatusCodes.Status400BadRequest, $"バイパス試行 '{bypass}' は 400 で拒否される必要があります");
        }

        // 危険な物理マウント（AppContext.BaseDirectory）を指すポリシー作成を拒否
        await fx.WithDbAsync(async db =>
        {
            db.Mounts.Add(new MountEntity
            {
                VirtualPath = "/appdir",
                ProviderType = "Local",
                ProviderConfigEnc = AppContext.BaseDirectory,
                IsEnabled = true,
                IsReadOnly = false,
            });
            await db.SaveChangesAsync();
        });

        VfsRetentionOperationResult<VfsRetentionPolicyDto> appDirPolicy = await fx.Service.CreatePolicyAsync(
            new VfsRetentionPolicyUpsertRequest(
                "AppDir Target", false, "/appdir", true, "*", null,
                VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                VfsRetentionActions.Delete, null, false),
            "admin", "127.0.0.1");
        appDirPolicy.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 危険なアーカイブ先（ドライブルート・OS システム領域・AppContext.BaseDirectory 親）を拒否
        string driveRoot = Path.GetPathRoot(fx.MountRoot)!;
        string osDangerDir = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            : "/etc";
        string appParentDir = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!.FullName;

        foreach (string badDest in new[] { driveRoot, osDangerDir, appParentDir })
        {
            VfsRetentionOperationResult<VfsRetentionPolicyDto> res = await fx.Service.CreatePolicyAsync(
                new VfsRetentionPolicyUpsertRequest(
                    "Danger Dest", false, "/", true, "*", null,
                    VfsRetentionAgeBases.LastWriteTimeUtc, 30,
                    VfsRetentionActions.ArchiveMove, badDest, false),
                "admin", "127.0.0.1");
            res.StatusCode.Should().Be(StatusCodes.Status400BadRequest, $"危険なアーカイブ先 '{badDest}' は 400 で拒否される必要があります");
        }
    }

    /// <summary>
    /// [UT_RET_012_ExecutionTimeDoubleCheck_BlocksTamperedDbMountAndDeletesZeroFiles]
    /// API バリデーションを迂回して DB に危険パス（JinraiFTPD 保護ディレクトリ・その親ディレクトリ・
    /// ドライブルート・危険アーカイブ先）が直接書き込まれていた場合でも、実行直前の二重チェックで
    /// <see cref="VfsRetentionRunStatuses.Failed"/> として拒否され、1 件もファイルが削除されないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RET_012_ExecutionTimeDoubleCheck_BlocksTamperedDbMountAndDeletesZeroFiles()
    {
        string simRoot = Path.Combine(Path.GetTempPath(), $"jinrai-ret-dbl-{Guid.NewGuid():N}");
        string simDataDir = Path.Combine(simRoot, "app", "data");
        string simSiblingDir = Path.Combine(simRoot, "sibling");
        Directory.CreateDirectory(simDataDir);
        Directory.CreateDirectory(simSiblingDir);

        string dataFile = Path.Combine(simDataDir, "secret.db");
        string siblingFile = Path.Combine(simSiblingDir, "important.log");
        await File.WriteAllTextAsync(dataFile, "protected db");
        await File.WriteAllTextAsync(siblingFile, "sibling data");
        DateTime oldTs = DateTime.UtcNow.AddDays(-90);
        File.SetLastWriteTimeUtc(dataFile, oldTs);
        File.SetLastWriteTimeUtc(siblingFile, oldTs);

        var runtimeInfo = new ManagementHostRuntimeInfo(
            "JinraiFTPD",
            "1.4.0",
            simDataDir,
            DateTimeOffset.UtcNow);

        await using TestFixture fx = await TestFixture.CreateAsync(runtimeInfo);
        string safeFile = fx.WriteFile("keep-safe.log", "do not move", daysAgo: 90);
        string driveRoot = Path.GetPathRoot(fx.MountRoot)!;
        string osDangerDir = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            : "/etc";

        DateTimeOffset now = fx.Clock.GetUtcNow();
        await fx.WithDbAsync(async db =>
        {
            db.Mounts.AddRange(
                new MountEntity { VirtualPath = "/tampered-data", ProviderType = "Local", ProviderConfigEnc = simDataDir, IsEnabled = true },
                new MountEntity { VirtualPath = "/tampered-parent", ProviderType = "Local", ProviderConfigEnc = simRoot, IsEnabled = true },
                new MountEntity { VirtualPath = "/tampered-root", ProviderType = "Local", ProviderConfigEnc = driveRoot, IsEnabled = true });

            db.VfsRetentionPolicies.AddRange(
                new VfsRetentionPolicyEntity
                {
                    Id = "tampered-policy-data",
                    Name = "Tampered DataDir",
                    Enabled = true,
                    TargetVirtualPath = "/tampered-data",
                    IncludeSubdirectories = true,
                    FilePattern = "*",
                    AgeBasis = VfsRetentionAgeBases.LastWriteTimeUtc,
                    RetentionDays = 1,
                    Action = VfsRetentionActions.Delete,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                },
                new VfsRetentionPolicyEntity
                {
                    Id = "tampered-policy-parent",
                    Name = "Tampered ParentDir",
                    Enabled = true,
                    TargetVirtualPath = "/tampered-parent",
                    IncludeSubdirectories = true,
                    FilePattern = "*",
                    AgeBasis = VfsRetentionAgeBases.LastWriteTimeUtc,
                    RetentionDays = 1,
                    Action = VfsRetentionActions.Delete,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                },
                new VfsRetentionPolicyEntity
                {
                    Id = "tampered-policy-root",
                    Name = "Tampered DriveRoot",
                    Enabled = true,
                    TargetVirtualPath = "/tampered-root",
                    IncludeSubdirectories = true,
                    FilePattern = "*",
                    AgeBasis = VfsRetentionAgeBases.LastWriteTimeUtc,
                    RetentionDays = 1,
                    Action = VfsRetentionActions.Delete,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                },
                new VfsRetentionPolicyEntity
                {
                    Id = "tampered-policy-dest",
                    Name = "Tampered ArchiveDest",
                    Enabled = true,
                    TargetVirtualPath = "/",
                    IncludeSubdirectories = true,
                    FilePattern = "*",
                    AgeBasis = VfsRetentionAgeBases.LastWriteTimeUtc,
                    RetentionDays = 1,
                    Action = VfsRetentionActions.ArchiveMove,
                    ArchiveDestinationPath = osDangerDir,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                });
            await db.SaveChangesAsync();
        });

        try
        {
            foreach (string id in new[] { "tampered-policy-data", "tampered-policy-parent", "tampered-policy-root", "tampered-policy-dest" })
            {
                VfsRetentionOperationResult<VfsRetentionRunResultDto> res = await fx.Service.RunPolicyAsync(
                    id,
                    isDryRun: false,
                    VfsRetentionTriggers.Manual,
                    confirmDelete: true,
                    "admin",
                    "127.0.0.1");

                res.StatusCode.Should().Be(StatusCodes.Status200OK);
                res.Value!.Status.Should().Be(VfsRetentionRunStatuses.Failed, $"改ざんポリシー '{id}' は実行直前で拒否される必要があります");
                res.Value.ProcessedCount.Should().Be(0);
                res.Value.ErrorCount.Should().Be(1);
            }

            File.Exists(dataFile).Should().BeTrue("保護対象 DataDirectory 内のファイルが削除されてはいけません");
            File.Exists(siblingFile).Should().BeTrue("保護ディレクトリ親配下のファイルが削除されてはいけません");
            File.Exists(safeFile).Should().BeTrue("危険アーカイブ先への実行で元ファイルが移動・削除されてはいけません");
        }
        finally
        {
            if (Directory.Exists(simRoot))
            {
                Directory.Delete(simRoot, recursive: true);
            }
        }
    }

    private sealed class TestFixture : IAsyncDisposable
    {
        private readonly SqliteConnection _conn;
        private readonly ServiceProvider _sp;

        public string BaseDir { get; }
        public string MountRoot { get; }
        public string ArchiveDir { get; }
        public MutableClock Clock { get; }
        public VfsRetentionService Service { get; }

        private TestFixture(
            SqliteConnection conn,
            ServiceProvider sp,
            string baseDir,
            string mountRoot,
            string archiveDir,
            MutableClock clock,
            VfsRetentionService service)
        {
            _conn = conn;
            _sp = sp;
            BaseDir = baseDir;
            MountRoot = mountRoot;
            ArchiveDir = archiveDir;
            Clock = clock;
            Service = service;
        }

        public static async Task<TestFixture> CreateAsync(ManagementHostRuntimeInfo? runtimeInfo = null)
        {
            string baseDir = Path.Combine(Path.GetTempPath(), $"jinrai-ret-test-{Guid.NewGuid():N}");
            string mountRoot = Path.Combine(baseDir, "mount");
            string archiveDir = Path.Combine(baseDir, "archive");
            Directory.CreateDirectory(mountRoot);
            Directory.CreateDirectory(archiveDir);

            var conn = new SqliteConnection("Data Source=:memory:");
            await conn.OpenAsync();
            var services = new ServiceCollection();
            services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(conn));
            ServiceProvider sp = services.BuildServiceProvider();
            using (IServiceScope scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
                db.Mounts.Add(new MountEntity
                {
                    VirtualPath = "/",
                    ProviderType = "Local",
                    ProviderConfigEnc = mountRoot,
                    IsEnabled = true,
                    IsReadOnly = false,
                });
                db.Mounts.Add(new MountEntity
                {
                    VirtualPath = "/s3data",
                    ProviderType = "S3",
                    ProviderConfigEnc = "{}",
                    IsEnabled = true,
                    IsReadOnly = false,
                });
                await db.SaveChangesAsync();
            }

            var clock = new MutableClock(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
            var svc = new VfsRetentionService(
                sp.GetRequiredService<IServiceScopeFactory>(),
                clock,
                NullLogger<VfsRetentionService>.Instance,
                new VfsRetentionOptions(InitialStartupDelay: TimeSpan.FromMinutes(5)),
                runtimeInfo);

            return new TestFixture(conn, sp, baseDir, mountRoot, archiveDir, clock, svc);
        }

        public async Task WithDbAsync(Func<JinraiFtpdDbContext, Task> action)
        {
            using IServiceScope scope = _sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await action(db);
        }

        public string WriteFile(string relativePath, string content, int daysAgo)
        {
            string full = Path.Combine(MountRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(full, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            DateTime ts = Clock.GetUtcNow().AddDays(-daysAgo).UtcDateTime;
            File.SetLastWriteTimeUtc(full, ts);
            File.SetCreationTimeUtc(full, ts);
            return full;
        }

        public async ValueTask DisposeAsync()
        {
            Service.Dispose();
            await _sp.DisposeAsync();
            await _conn.DisposeAsync();
            if (Directory.Exists(BaseDir))
            {
                Directory.Delete(BaseDir, recursive: true);
            }
        }
    }

    private sealed class MutableClock(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}

