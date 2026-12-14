// ============================================================================
// ファイル名 : FtpGroupManagementTests.cs
// 機能概要   : SCR-020 FTP グループ管理（説明永続化・重複検証・一覧返却・削除）を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [FtpGroupManagementTests] FTP グループ作成時の説明保存・一覧取得返却・重複拒否および削除処理を検証します。
/// </summary>
public sealed class FtpGroupManagementTests
{
    /// <summary>
    /// [UT_GROUP_001_CreateGroup_PersistsDescriptionAndReturnsInList]
    /// グループ作成 API 相当処理で指定した「説明（Description）」が保存され、グループ一覧取得 API レスポンスに含まれて返却されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_GROUP_001_CreateGroup_PersistsDescriptionAndReturnsInList()
    {
        await using TestGroupEnv env = await TestGroupEnv.CreateAsync();

        AdminOperationResult<FtpGroupDto> withDesc = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("sales-team", "  営業部ファイル共有グループ  ", true, FailOnDuplicate: true));
        withDesc.StatusCode.Should().Be(StatusCodes.Status201Created);
        withDesc.Value.Should().NotBeNull();
        withDesc.Value!.Description.Should().Be("営業部ファイル共有グループ");

        AdminOperationResult<FtpGroupDto> withoutDesc = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("temp-team", "   ", true, FailOnDuplicate: true));
        withoutDesc.StatusCode.Should().Be(StatusCodes.Status201Created);
        withoutDesc.Value.Should().NotBeNull();
        withoutDesc.Value!.Description.Should().BeNull();

        IReadOnlyList<FtpGroupDto> list = await env.Service.ListAsync();
        list.Should().HaveCount(2);
        list.First(g => g.Name == "sales-team").Description.Should().Be("営業部ファイル共有グループ");
        list.First(g => g.Name == "temp-team").Description.Should().BeNull();
    }

    /// <summary>
    /// [UT_GROUP_002_CreateGroup_HandlesValidationDuplicate409AndIdempotency]
    /// グループ名空欄時の 400 日本語エラー、FailOnDuplicate 指定時の 409 重複エラー、未指定時の冪等 200 返却を検証します。
    /// </summary>
    [Fact]
    public async Task UT_GROUP_002_CreateGroup_HandlesValidationDuplicate409AndIdempotency()
    {
        await using TestGroupEnv env = await TestGroupEnv.CreateAsync();

        AdminOperationResult<FtpGroupDto> emptyRes = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("   ", "説明", true, FailOnDuplicate: true));
        emptyRes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        emptyRes.Errors.Should().ContainSingle(e => e.Contains("グループ名を入力してください", StringComparison.Ordinal));

        AdminOperationResult<FtpGroupDto> created = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("ftp-admins", "管理グループ", true, FailOnDuplicate: true));
        created.StatusCode.Should().Be(StatusCodes.Status201Created);

        AdminOperationResult<FtpGroupDto> dupStrict = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("FTP-ADMINS", "別説明", true, FailOnDuplicate: true));
        dupStrict.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        dupStrict.Errors.Should().ContainSingle(e => e.Contains("すでに登録されています", StringComparison.Ordinal));

        AdminOperationResult<FtpGroupDto> dupIdempotent = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("ftp-admins", "別説明", true, FailOnDuplicate: false));
        dupIdempotent.StatusCode.Should().Be(StatusCodes.Status200OK);
        dupIdempotent.Value!.Id.Should().Be(created.Value!.Id);
        dupIdempotent.Value!.Description.Should().Be("管理グループ");
    }

    /// <summary>
    /// [UT_GROUP_003_DeleteGroup_RemovesGroupAndReturns404ForMissing]
    /// グループ削除が DB から正しくレコードを除去し、存在しないグループ ID では 404 を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_GROUP_003_DeleteGroup_RemovesGroupAndReturns404ForMissing()
    {
        await using TestGroupEnv env = await TestGroupEnv.CreateAsync();

        AdminOperationResult<FtpGroupDto> created = await env.Service.CreateAsync(
            new FtpGroupUpsertRequest("qa-team", "検証チーム", true, FailOnDuplicate: true));
        Guid gid = created.Value!.Id;

        AdminOperationResult<bool> delOk = await env.Service.DeleteAsync(gid);
        delOk.StatusCode.Should().Be(StatusCodes.Status204NoContent);
        (await env.Service.ListAsync()).Should().BeEmpty();

        AdminOperationResult<bool> delMissing = await env.Service.DeleteAsync(gid);
        delMissing.StatusCode.Should().Be(StatusCodes.Status404NotFound);
    }

    private sealed class TestGroupEnv : IAsyncDisposable
    {
        private readonly string _tempDir;
        public JinraiFtpdDbContext Db { get; }
        public FtpGroupManagementService Service { get; }

        private TestGroupEnv(string tempDir, JinraiFtpdDbContext db)
        {
            _tempDir = tempDir;
            Db = db;
            Service = new FtpGroupManagementService(db);
        }

        public static async Task<TestGroupEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-grp-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            return new TestGroupEnv(tempDir, db);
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
                    // Cleanup best effort
                }
            }
        }
    }
}

