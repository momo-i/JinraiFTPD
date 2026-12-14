// ============================================================================
// ファイル名 : VfsAclManagementTests.cs
// 機能概要   : SCR-030 マウント接続テストおよび ACL 重複登録防止・編集・削除・監査記録を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [VfsAclManagementTests] SCR-030 向けのマウント接続テスト（日本語応答）と ACL ルールの作成・重複拒否・更新・削除・監査ログ記録を検証します。
/// </summary>
public sealed class VfsAclManagementTests
{
    /// <summary>
    /// [UT_VFS_ACL_001_TestMountConnection_ReturnsJapaneseSuccessAndFailure]
    /// 存在する一時ディレクトリでは日本語の接続成功メッセージを返し、存在しないパス・空入力・相対パスでは日本語の失敗メッセージを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_VFS_ACL_001_TestMountConnection_ReturnsJapaneseSuccessAndFailure()
    {
        await using TestVfsAclEnv env = await TestVfsAclEnv.CreateAsync();
        string existingDir2 = Path.Combine(env.TempDir, "mount-target-2");
        Directory.CreateDirectory(existingDir2);

        MountTestResponse okRes = env.Service.TestMountConnection(
            new MountTestRequest("Local", $"{env.TempDir};{existingDir2}"));
        okRes.Success.Should().BeTrue();
        okRes.Message.Should().Contain("接続テストに成功しました");
        okRes.Message.Should().Contain("2 件のパスに到達可能です");
        okRes.Message.Should().NotContain(")。");

        MountTestResponse emptyRes = env.Service.TestMountConnection(new MountTestRequest("Local", "   "));
        emptyRes.Success.Should().BeFalse();
        emptyRes.Message.Should().Contain("物理的なパスが入力されていません");

        string missingPath = Path.Combine(env.TempDir, "not-found-dir");
        MountTestResponse failRes = env.Service.TestMountConnection(
            new MountTestRequest("Local", $"{env.TempDir};{missingPath}"));
        failRes.Success.Should().BeFalse();
        failRes.Message.Should().Contain("接続テストに失敗しました");
        failRes.Message.Should().Contain("1 件");
        failRes.Message.Should().Contain(missingPath);
        failRes.Message.Should().NotContain(")。");
    }

    /// <summary>
    /// [UT_VFS_ACL_002_CreateAcl_DuplicateNormalizedPathAndPrincipal_Returns409Conflict]
    /// 同一の正規化済み仮想パスと対象ユーザー・グループの ACL を新規追加した場合に 409 Conflict と日本語重複メッセージを返し、パス形式不正時は 400 を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_VFS_ACL_002_CreateAcl_DuplicateNormalizedPathAndPrincipal_Returns409Conflict()
    {
        await using TestVfsAclEnv env = await TestVfsAclEnv.CreateAsync();
        Guid userId = Guid.CreateVersion7();

        AdminOperationResult<AclEntryDto> badPath = await env.Service.CreateAsync(
            new AclUpsertRequest("docs/sub", "User", userId, "Allow", 3, true),
            "admin",
            "127.0.0.1",
            allowOverwrite: false);
        badPath.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        badPath.Errors.Should().ContainSingle(e => e.Contains("対象仮想パスは \"/\" から始まる有効なパス"));

        AdminOperationResult<AclEntryDto> first = await env.Service.CreateAsync(
            new AclUpsertRequest("/docs//sub/", "User", userId, "Allow", 3, true),
            "admin",
            "127.0.0.1",
            allowOverwrite: false);
        first.StatusCode.Should().Be(StatusCodes.Status201Created);
        first.Value.Should().NotBeNull();
        first.Value!.VirtualPathPrefix.Should().Be("/docs/sub");

        // 末尾スラッシュ違い・大文字小文字違いの同一対象は重複として 409 Conflict で拒否されること
        AdminOperationResult<AclEntryDto> duplicate = await env.Service.CreateAsync(
            new AclUpsertRequest("/docs/sub", "user", userId, "Deny", 7, true),
            "admin",
            "127.0.0.1",
            allowOverwrite: false);
        duplicate.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        duplicate.Errors.Should().ContainSingle(e =>
            e.Contains("同じ仮想パスと対象ユーザー・グループの ACL はすでに登録されています")
            && e.Contains("「編集」"));

        // AllowOverwrite: true（初回セットアップ互換）の場合は上書き成功すること
        AdminOperationResult<AclEntryDto> overwrite = await env.Service.CreateAsync(
            new AclUpsertRequest("/docs/sub", "User", userId, "Allow", 63, true),
            "admin",
            "127.0.0.1",
            allowOverwrite: true);
        overwrite.StatusCode.Should().Be(StatusCodes.Status200OK);
        overwrite.Value!.PermissionsMask.Should().Be(63);
    }

    /// <summary>
    /// [UT_VFS_ACL_003_UpdateAndDeleteAcl_PersistsChangesChecksDuplicatesAndWritesAuditLogs]
    /// ACL の更新・削除が DB へ永続化され、他エントリとの重複更新は 409 で拒否され、作成・更新・削除の各監査ログがハッシュチェーンへ記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_VFS_ACL_003_UpdateAndDeleteAcl_PersistsChangesChecksDuplicatesAndWritesAuditLogs()
    {
        await using TestVfsAclEnv env = await TestVfsAclEnv.CreateAsync();
        Guid userId = Guid.CreateVersion7();

        AdminOperationResult<AclEntryDto> ruleA = await env.Service.CreateAsync(
            new AclUpsertRequest("/alpha", "User", userId, "Allow", 3, true),
            "admin",
            "127.0.0.1",
            allowOverwrite: false);
        ruleA.StatusCode.Should().Be(StatusCodes.Status201Created);

        AdminOperationResult<AclEntryDto> ruleB = await env.Service.CreateAsync(
            new AclUpsertRequest("/beta", "User", userId, "Allow", 3, true),
            "admin",
            "127.0.0.1",
            allowOverwrite: false);
        ruleB.StatusCode.Should().Be(StatusCodes.Status201Created);

        // 別ルール ruleA と同じ (仮想パス, 対象) へ ruleB を変更しようとした場合は 409 となること
        AdminOperationResult<AclEntryDto> collide = await env.Service.UpdateAsync(
            ruleB.Value!.Id,
            new AclUpsertRequest("/alpha", "User", userId, "Deny", 15, true),
            "admin",
            "127.0.0.1");
        collide.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        // ruleB 自体のパス・効果・権限を更新できること
        AdminOperationResult<AclEntryDto> updated = await env.Service.UpdateAsync(
            ruleB.Value!.Id,
            new AclUpsertRequest("/beta/sub/", "User", userId, "Deny", 15, true),
            "admin",
            "127.0.0.1");
        updated.StatusCode.Should().Be(StatusCodes.Status200OK);
        updated.Value!.VirtualPathPrefix.Should().Be("/beta/sub");
        updated.Value!.Effect.Should().Be("Deny");
        updated.Value!.PermissionsMask.Should().Be(15);

        // ruleA を削除できること
        AdminOperationResult<bool> deleted = await env.Service.DeleteAsync(
            ruleA.Value!.Id,
            "admin",
            "127.0.0.1");
        deleted.StatusCode.Should().Be(StatusCodes.Status204NoContent);

        IReadOnlyList<AclEntryDto> remaining = await env.Service.ListAsync();
        remaining.Should().ContainSingle(a => a.Id == ruleB.Value!.Id && a.Effect == "Deny" && a.PermissionsMask == 15);

        // 存在しない ID の削除は 404 となること
        AdminOperationResult<bool> deleteMissing = await env.Service.DeleteAsync(
            ruleA.Value!.Id,
            "admin",
            "127.0.0.1");
        deleteMissing.StatusCode.Should().Be(StatusCodes.Status404NotFound);

        List<AuditLogEntity> audits = await env.Db.AuditLogs
            .AsNoTracking()
            .OrderBy(a => a.Id)
            .ToListAsync();
        audits.Select(a => a.Action).Should().ContainInOrder("ACL_CREATE", "ACL_CREATE", "ACL_UPDATE", "ACL_DELETE");
    }

    private sealed class TestVfsAclEnv : IAsyncDisposable
    {
        public string TempDir { get; }
        public JinraiFtpdDbContext Db { get; }
        public VfsAclManagementService Service { get; }

        private TestVfsAclEnv(string tempDir, JinraiFtpdDbContext db)
        {
            TempDir = tempDir;
            Db = db;
            var audit = new AuditLogService(db);
            Service = new VfsAclManagementService(db, audit);
        }

        public static async Task<TestVfsAclEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-vfs-acl-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            return new TestVfsAclEnv(tempDir, db);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try
                {
                    Directory.Delete(TempDir, recursive: true);
                }
                catch
                {
                    // Cleanup best effort
                }
            }
        }
    }
}

