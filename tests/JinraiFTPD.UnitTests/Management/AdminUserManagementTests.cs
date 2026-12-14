// ============================================================================
// ファイル名 : AdminUserManagementTests.cs
// 機能概要   : SCR-042 管理者アカウント作成・パスワードポリシー・パスワード変更・削除保護・ロール日本語化を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [AdminUserManagementTests] SCR-042 管理者アカウント管理のパスワードポリシー・重複チェック・パスワード変更・削除安全ガードを検証します。
/// </summary>
public sealed class AdminUserManagementTests
{
    /// <summary>
    /// [UT_ADMIN_001_PasswordPolicy_RejectsWeakAndAcceptsStrongPasswords]
    /// 短いパスワード（test 等）・文字種不足・空白含有・ユーザー名一致を拒否し、12 文字以上 3 文字種以上を受理することを検証します。
    /// </summary>
    [Fact]
    public void UT_ADMIN_001_PasswordPolicy_RejectsWeakAndAcceptsStrongPasswords()
    {
        // "test" は 12 文字未満かつ 3 文字種未満として拒否されること
        IReadOnlyList<string> weakErrors = AdminPasswordPolicy.Validate("test", "admin1");
        weakErrors.Should().Contain(e => e.Contains("12 文字以上", StringComparison.Ordinal));
        weakErrors.Should().Contain(e => e.Contains("3 種類以上", StringComparison.Ordinal));

        // 11 文字でも長さエラーとなること
        AdminPasswordPolicy.Validate("Abc123!@#45", "admin1")
            .Should().Contain(e => e.Contains("12 文字以上", StringComparison.Ordinal));

        // 12 文字以上だが英小文字 + 数字の 2 種類のみは拒否されること
        AdminPasswordPolicy.Validate("abcdefgh1234", "admin1")
            .Should().Contain(e => e.Contains("3 種類以上", StringComparison.Ordinal));

        // 空白文字を含む場合は拒否されること
        AdminPasswordPolicy.Validate("Abcd 1234!@#", "admin1")
            .Should().Contain(e => e.Contains("空白文字", StringComparison.Ordinal));

        // ユーザー名と同一（大文字小文字無視）は拒否されること
        AdminPasswordPolicy.Validate("AdminUser#99!", "adminuser#99!")
            .Should().Contain(e => e.Contains("ユーザー名と同じ", StringComparison.Ordinal));

        // 12 文字以上・3 文字種以上・空白なし・ユーザー名不一致は受理されること
        AdminPasswordPolicy.Validate("StrongPass123", "admin1").Should().BeEmpty();
        AdminPasswordPolicy.Validate("Strong#Pass99!", "admin1").Should().BeEmpty();
    }

    /// <summary>
    /// [UT_ADMIN_002_CreateAdmin_RejectsDuplicateUsernameCaseInsensitivelyWith409AndJapaneseMessage]
    /// 既存管理者と同名（大文字小文字違い含む）を作成しようとした場合に HTTP 409 Conflict と日本語エラーメッセージが返却されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ADMIN_002_CreateAdmin_RejectsDuplicateUsernameCaseInsensitivelyWith409AndJapaneseMessage()
    {
        await using TestAdminEnv env = await TestAdminEnv.CreateAsync();

        // 脆弱パスワードでの作成は 400 で拒否されること
        AdminOperationResult<AdminUserDto> weakRes = await env.Service.CreateAsync(
            new AdminUserCreateRequest("testadmin2", "test", "Operator", null, null),
            actorId: "actor-1",
            clientIp: "127.0.0.1");
        weakRes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        weakRes.Errors.Should().Contain(e => e.Contains("12 文字以上", StringComparison.Ordinal));

        // 正常作成 -> 201 Created
        AdminOperationResult<AdminUserDto> created = await env.Service.CreateAsync(
            new AdminUserCreateRequest("testadmin2", "StrongPass!123", "Operator", null, null),
            actorId: "actor-1",
            clientIp: "127.0.0.1");
        created.StatusCode.Should().Be(StatusCodes.Status201Created);
        created.Value.Should().NotBeNull();
        created.Value!.Username.Should().Be("testadmin2");

        // 同名登録 -> 409 Conflict + 日本語メッセージ
        AdminOperationResult<AdminUserDto> dupExact = await env.Service.CreateAsync(
            new AdminUserCreateRequest("testadmin2", "StrongPass!456", "Auditor", null, null),
            actorId: "actor-1",
            clientIp: "127.0.0.1");
        dupExact.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        dupExact.Errors.Should().ContainSingle(e => e.Contains("testadmin2", StringComparison.Ordinal) && e.Contains("すでに登録されています", StringComparison.Ordinal));

        // 大文字小文字違いでの重複登録も 409 Conflict で拒否されること
        AdminOperationResult<AdminUserDto> dupCase = await env.Service.CreateAsync(
            new AdminUserCreateRequest("TestAdmin2", "StrongPass!789", "Operator", null, null),
            actorId: "actor-1",
            clientIp: "127.0.0.1");
        dupCase.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        int count = await env.Db.AdminUsers.CountAsync(a => a.Username.ToLower() == "testadmin2");
        count.Should().Be(1);
    }

    /// <summary>
    /// [UT_ADMIN_003_ChangePassword_UpdatesHashRevokesSessionsLogsAuditAndRejectsWeakPassword]
    /// パスワード変更 API 相当処理でポリシー違反を拒否し、正常変更時はハッシュ更新・対象ユーザー既存セッション失効・監査ログ記録を行うことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ADMIN_003_ChangePassword_UpdatesHashRevokesSessionsLogsAuditAndRejectsWeakPassword()
    {
        await using TestAdminEnv env = await TestAdminEnv.CreateAsync();

        AdminOperationResult<AdminUserDto> created = await env.Service.CreateAsync(
            new AdminUserCreateRequest("operator1", "InitialPass!123", "Operator", null, null),
            actorId: "super-1",
            clientIp: "127.0.0.1");
        Guid targetId = created.Value!.Id;

        SessionCreationResult opSess = env.Sessions.TryCreateSession(targetId, "operator1", "Operator");
        opSess.Succeeded.Should().BeTrue();
        string opToken = opSess.Session!.Token;
        env.Sessions.TryValidateSession(opToken, out _).Should().BeTrue();

        // ポリシー違反（test）は 400 で拒否され、既存セッションも変更前のまま維持されること
        AdminOperationResult<AdminUserChangePasswordResponse> weakChange = await env.Service.ChangePasswordAsync(
            targetId,
            new AdminUserChangePasswordRequest("test"),
            actorAdminId: Guid.NewGuid(),
            actorId: "super-1",
            currentSessionToken: null,
            clientIp: "127.0.0.1");
        weakChange.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        weakChange.Errors.Should().Contain(e => e.Contains("12 文字以上", StringComparison.Ordinal));
        env.Sessions.TryValidateSession(opToken, out _).Should().BeTrue();

        // ユーザー名と同じパスワードも拒否されること
        AdminOperationResult<AdminUserChangePasswordResponse> sameAsUser = await env.Service.ChangePasswordAsync(
            targetId,
            new AdminUserChangePasswordRequest("operator1"),
            actorAdminId: Guid.NewGuid(),
            actorId: "super-1",
            currentSessionToken: null,
            clientIp: "127.0.0.1");
        sameAsUser.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 正常なパスワード変更 -> 200 OK、新パスワード検証OK、対象ユーザーの既存セッション失効、監査ログ記録
        AdminOperationResult<AdminUserChangePasswordResponse> okChange = await env.Service.ChangePasswordAsync(
            targetId,
            new AdminUserChangePasswordRequest("UpdatedStrong#999"),
            actorAdminId: Guid.NewGuid(),
            actorId: "super-1",
            currentSessionToken: null,
            clientIp: "127.0.0.1");
        okChange.StatusCode.Should().Be(StatusCodes.Status200OK);
        okChange.Value!.RevokedSessionsCount.Should().Be(1);

        env.Sessions.TryValidateSession(opToken, out _).Should().BeFalse();

        AdminUserEntity updated = await env.Db.AdminUsers.AsNoTracking().FirstAsync(a => a.Id == targetId);
        env.Hasher.VerifyPassword("UpdatedStrong#999", updated.PasswordHash!).Should().BeTrue();
        env.Hasher.VerifyPassword("InitialPass!123", updated.PasswordHash!).Should().BeFalse();

        var auditRow = await env.Db.AuditLogs.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Action == "ADMIN_USER_PASSWORD_CHANGE" && l.TargetResource == "admin:operator1");
        auditRow.Should().NotBeNull();
        auditRow!.Result.Should().Be("Success");
    }

    /// <summary>
    /// [UT_ADMIN_004_DeleteAdmin_GuardsSelfAndLastSuperAdmin_AndRevokesSessionsOnSuccess]
    /// 自分自身の削除拒否・最後の最高管理者の削除拒否・通常削除時のセッション失効と監査ログ記録を検証します。
    /// </summary>
    [Fact]
    public async Task UT_ADMIN_004_DeleteAdmin_GuardsSelfAndLastSuperAdmin_AndRevokesSessionsOnSuccess()
    {
        await using TestAdminEnv env = await TestAdminEnv.CreateAsync();

        Guid super1Id = (await env.Service.CreateAsync(
            new AdminUserCreateRequest("superadmin1", "SuperStrong!123", "SuperAdmin", null, null),
            actorId: "bootstrap",
            clientIp: "127.0.0.1")).Value!.Id;

        Guid op1Id = (await env.Service.CreateAsync(
            new AdminUserCreateRequest("opuser1", "OperatorPass!123", "Operator", null, null),
            actorId: super1Id.ToString(),
            clientIp: "127.0.0.1")).Value!.Id;

        SessionCreationResult opSess = env.Sessions.TryCreateSession(op1Id, "opuser1", "Operator");
        opSess.Succeeded.Should().BeTrue();
        string opToken = opSess.Session!.Token;

        // 1) 自分自身の削除は 400 で拒否されること
        AdminOperationResult<bool> selfDel = await env.Service.DeleteAsync(
            super1Id,
            actorAdminId: super1Id,
            actorUsername: "superadmin1",
            actorId: super1Id.ToString(),
            clientIp: "127.0.0.1");
        selfDel.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        selfDel.Errors.Should().ContainSingle(e => e.Contains("自分自身のアカウントは削除できません", StringComparison.Ordinal));

        // 2) 他ユーザー操作名義であっても最後の SuperAdmin (残り 1 名) は削除不可であること
        AdminOperationResult<bool> lastSuperDel = await env.Service.DeleteAsync(
            super1Id,
            actorAdminId: Guid.NewGuid(),
            actorUsername: "external-actor",
            actorId: "external-actor",
            clientIp: "127.0.0.1");
        lastSuperDel.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        lastSuperDel.Errors.Should().ContainSingle(e => e.Contains("最高管理者が 1 名のみ", StringComparison.Ordinal));

        // 3) 2 人目の SuperAdmin を追加すれば 1 人目の SuperAdmin（自分以外）を削除可能になり、Operator も削除できセッションが失効すること
        Guid super2Id = (await env.Service.CreateAsync(
            new AdminUserCreateRequest("superadmin2", "SuperStrong!456", "SuperAdmin", null, null),
            actorId: super1Id.ToString(),
            clientIp: "127.0.0.1")).Value!.Id;

        AdminOperationResult<bool> delOp = await env.Service.DeleteAsync(
            op1Id,
            actorAdminId: super2Id,
            actorUsername: "superadmin2",
            actorId: super2Id.ToString(),
            clientIp: "127.0.0.1");
        delOp.StatusCode.Should().Be(StatusCodes.Status204NoContent);
        env.Sessions.TryValidateSession(opToken, out _).Should().BeFalse();
        (await env.Db.AdminUsers.AnyAsync(a => a.Id == op1Id)).Should().BeFalse();

        AdminOperationResult<bool> delSuper1 = await env.Service.DeleteAsync(
            super1Id,
            actorAdminId: super2Id,
            actorUsername: "superadmin2",
            actorId: super2Id.ToString(),
            clientIp: "127.0.0.1");
        delSuper1.StatusCode.Should().Be(StatusCodes.Status204NoContent);

        var deleteAudit = await env.Db.AuditLogs.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Action == "ADMIN_USER_DELETE" && l.TargetResource == "admin:opuser1");
        deleteAudit.Should().NotBeNull();
    }

    /// <summary>
    /// [UT_ADMIN_005_AdminRoleHelper_MapsAllRolesToJapaneseDisplayNames]
    /// 管理者ロール識別子が日本語表示名へ正しく変換されることを検証します。
    /// </summary>
    [Fact]
    public void UT_ADMIN_005_AdminRoleHelper_MapsAllRolesToJapaneseDisplayNames()
    {
        AdminRoleHelper.ToDisplayName("SuperAdmin").Should().Be("最高管理者");
        AdminRoleHelper.ToDisplayName("Operator").Should().Be("運用管理者");
        AdminRoleHelper.ToDisplayName("Auditor").Should().Be("監査閲覧者");
        AdminRoleHelper.IsValidRole("SuperAdmin").Should().BeTrue();
        AdminRoleHelper.IsValidRole("Operator").Should().BeTrue();
        AdminRoleHelper.IsValidRole("Auditor").Should().BeTrue();
        AdminRoleHelper.IsValidRole("Guest").Should().BeFalse();
    }

    private sealed class TestAdminEnv : IAsyncDisposable
    {
        private readonly string _tempDir;
        public JinraiFtpdDbContext Db { get; }
        public PasswordHasher Hasher { get; } = new();
        public ManagementSessionService Sessions { get; }
        public AdminUserManagementService Service { get; }

        private TestAdminEnv(string tempDir, JinraiFtpdDbContext db)
        {
            _tempDir = tempDir;
            Db = db;
            Sessions = new ManagementSessionService(TimeProvider.System);
            var audit = new AuditLogService(db);
            Service = new AdminUserManagementService(db, Hasher, Sessions, audit, TimeProvider.System);
        }

        public static async Task<TestAdminEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-admin-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            return new TestAdminEnv(tempDir, db);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
            {
                try
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
                catch
                {
                    // Cleanup best effort on Windows temp files
                }
            }
        }
    }
}

