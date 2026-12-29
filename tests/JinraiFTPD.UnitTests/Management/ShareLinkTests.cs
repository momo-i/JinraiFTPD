// ============================================================================
// ファイル名 : ShareLinkTests.cs
// 機能概要   : セキュア共有リンク (設定・トークン安全性・公開送受信・ClamAV 検証・パスワード保護・管理 API・バックアップ) の単体/結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [ShareLinkTests] セキュア共有リンクのセキュリティ不変条件・送受信制御・管理 API・.jfbak バックアップ復元を検証します。
/// </summary>
public sealed class ShareLinkTests
{
    /// <summary>
    /// [UT_SHARE_001_SettingsValidation_And_DisabledGuard]
    /// 無効時 (<c>ShareLinksEnabled=false</c>) に全公開 API が 404 を返すこと、および不正ベース URL・期限超過が拒否されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_001_SettingsValidation_And_DisabledGuard()
    {
        var validator = new ServerSettingsValidator();
        var baseReq = new ServerSettingsUpdateRequest(
            21, 990, 8443, 50000, 50100, false, true, 100, 10,
            ShareLinksEnabled: true,
            ShareLinkPublicBaseUrl: "http://example.com",
            ShareLinkMaxExpiryDays: 400);
        var valRes = await validator.ValidateAsync(baseReq);
        valRes.IsValid.Should().BeFalse();
        valRes.Errors.Should().Contain(e => e.PropertyName == nameof(ServerSettingsUpdateRequest.ShareLinkPublicBaseUrl));
        valRes.Errors.Should().Contain(e => e.PropertyName == nameof(ServerSettingsUpdateRequest.ShareLinkMaxExpiryDays));

        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: false);
        string fakeToken = ShareLinkService.GenerateRawToken();

        (await fx.Client.GetAsync($"/api/public/shares/{fakeToken}/info")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await fx.Client.PostAsJsonAsync($"/api/public/shares/{fakeToken}/verify", new { password = "pw" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await fx.Client.GetAsync($"/api/public/shares/{fakeToken}/download")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var mp = CreateSingleFileMultipart("a.txt", "hello"u8.ToArray());
        (await fx.Client.PostAsync($"/api/public/shares/{fakeToken}/upload", mp)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// [UT_SHARE_002_TokenHashedOnly_And_DownloadLifecycle]
    /// DB へ生トークンが保存されないこと、通常ダウンロード・利用回数上限・失効・オーナー無効化・ヘッダー検証を行います。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_002_TokenHashedOnly_And_DownloadLifecycle()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        File.WriteAllText(Path.Combine(fx.RootDir, "report.txt"), "secret-report-content", Encoding.UTF8);

        ShareLinkCreateResponse created = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/report.txt",
            DisplayName: "Quarterly Report",
            ExpiresInHours: 24,
            MaxUses: 2,
            Note: "admin-only-memo"));

        created.RawToken.Length.Should().Be(43);
        created.ShareUrl.Should().Contain($"/share/{created.RawToken}");

        // DB には生トークンが一切存在しないこと
        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            ShareLinkEntity row = await db.ShareLinks.SingleAsync(x => x.Id == created.Link.Id);
            row.TokenHashSha256.Should().NotBe(created.RawToken);
            row.TokenHashSha256.Length.Should().Be(64);
            ShareLinkService.TryComputeTokenHashSha256(created.RawToken, out string expectedHash).Should().BeTrue();
            row.TokenHashSha256.Should().Be(expectedHash);
        }

        // 不正トークン拒否
        (await fx.Client.GetAsync("/api/public/shares/not-valid!/info")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // /info に管理者メモ・オーナー名・物理パスが含まれないこと
        HttpResponseMessage infoResp = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/info");
        infoResp.StatusCode.Should().Be(HttpStatusCode.OK);
        infoResp.Headers.CacheControl!.NoStore.Should().BeTrue();
        string infoJson = await infoResp.Content.ReadAsStringAsync();
        infoJson.Should().NotContain("admin-only-memo");
        infoJson.Should().NotContain(fx.OwnerUsername);
        infoJson.Should().NotContain(fx.RootDir);

        // 1〜2 回目ダウンロード成功、3 回目は上限到達で 410
        for (int i = 0; i < 2; i++)
        {
            HttpResponseMessage dl = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download");
            dl.StatusCode.Should().Be(HttpStatusCode.OK);
            dl.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
            dl.Headers.CacheControl!.NoStore.Should().BeTrue();
            (await dl.Content.ReadAsStringAsync()).Should().Be("secret-report-content");
        }

        (await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download")).StatusCode.Should().Be(HttpStatusCode.Gone);

        // 失効テスト & オーナー無効化テスト
        ShareLinkCreateResponse second = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/report.txt",
            DisplayName: "Report 2",
            ExpiresInHours: 24,
            MaxUses: 0));
        HttpResponseMessage revokeResp = await fx.SendAdminAsync(HttpMethod.Post, $"/api/v1/share-links/{second.Link.Id}/revoke", fx.OperatorToken);
        revokeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await fx.Client.GetAsync($"/api/public/shares/{second.RawToken}/download")).StatusCode.Should().Be(HttpStatusCode.Gone);

        ShareLinkCreateResponse third = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/report.txt",
            DisplayName: "Report 3",
            ExpiresInHours: 24));
        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            FtpUserEntity owner = await db.FtpUsers.SingleAsync(u => u.Id == fx.OwnerId);
            owner.IsEnabled = false;
            await db.SaveChangesAsync();
        }
        (await fx.Client.GetAsync($"/api/public/shares/{third.RawToken}/download")).StatusCode.Should().Be(HttpStatusCode.Gone);
    }

    /// <summary>
    /// [UT_SHARE_003_UploadValidation_SizeLimit_Overwrite_And_ClamAvReject]
    /// ストリーミングアップロード成功・サイズ超過 413・危険ファイル名 400・上書き衝突 409・ClamAV 検証拒否時ファイル非残留を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_003_UploadValidation_SizeLimit_Overwrite_And_ClamAvReject()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        Directory.CreateDirectory(Path.Combine(fx.RootDir, "inbox"));

        ShareLinkCreateResponse link = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "upload",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/inbox",
            DisplayName: "Upload Inbox",
            ExpiresInHours: 24,
            MaxUploadSizeBytes: 1024,
            AllowOverwrite: false));

        // 正常アップロード
        using (var okMp = CreateSingleFileMultipart("hello.txt", Encoding.UTF8.GetBytes("clean-payload")))
        {
            HttpResponseMessage resp = await fx.Client.PostAsync($"/api/public/shares/{link.RawToken}/upload", okMp);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        File.ReadAllText(Path.Combine(fx.RootDir, "inbox", "hello.txt")).Should().Be("clean-payload");

        // 上書き禁止 409
        using (var dupMp = CreateSingleFileMultipart("hello.txt", Encoding.UTF8.GetBytes("overwrite-attempt")))
        {
            HttpResponseMessage resp = await fx.Client.PostAsync($"/api/public/shares/{link.RawToken}/upload", dupMp);
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // サイズ超過 413 & ファイル非残留
        using (var bigMp = CreateSingleFileMultipart("too-big.bin", new byte[2048]))
        {
            HttpResponseMessage resp = await fx.Client.PostAsync($"/api/public/shares/{link.RawToken}/upload", bigMp);
            resp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        }
        File.Exists(Path.Combine(fx.RootDir, "inbox", "too-big.bin")).Should().BeFalse();

        // 危険ファイル名 400
        foreach (string badName in new[] { "../evil.txt", "CON.txt", "sub/dir.txt" })
        {
            using var badMp = CreateSingleFileMultipart(badName, Encoding.UTF8.GetBytes("x"));
            HttpResponseMessage resp = await fx.Client.PostAsync($"/api/public/shares/{link.RawToken}/upload", badMp);
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 検証フック (ClamAV 相当) 拒否 -> 422 & ファイルおよび一時ファイル非残留
        fx.HookDispatcher.NextVerifyResult = HookResult.Deny(550, "EICAR detected");
        using (var infectedMp = CreateSingleFileMultipart("infected.txt", Encoding.UTF8.GetBytes("EICAR-TEST")))
        {
            HttpResponseMessage resp = await fx.Client.PostAsync($"/api/public/shares/{link.RawToken}/upload", infectedMp);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        }
        Directory.GetFiles(Path.Combine(fx.RootDir, "inbox")).Select(Path.GetFileName).Should().Equal("hello.txt");
    }

    /// <summary>
    /// [UT_SHARE_004_PasswordProtection_Cookie_And_BruteForceLockout]
    /// パスワード保護リンクの未検証 401、検証 Cookie 属性とダウンロード成功、5 回連続失敗ロックアウト 429 を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_004_PasswordProtection_Cookie_And_BruteForceLockout()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        File.WriteAllText(Path.Combine(fx.RootDir, "secret.txt"), "top-secret", Encoding.UTF8);

        ShareLinkCreateResponse link = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/secret.txt",
            DisplayName: "Protected Secret",
            Password: "CorrectPassword!23",
            ExpiresInHours: 24));

        // 未認証時は /download が 401
        (await fx.Client.GetAsync($"/api/public/shares/{link.RawToken}/download")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 誤パスワード 5 回で 429 ロックアウト
        for (int i = 0; i < 4; i++)
        {
            HttpResponseMessage bad = await fx.Client.PostAsJsonAsync($"/api/public/shares/{link.RawToken}/verify", new { password = "wrong" });
            bad.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        HttpResponseMessage locked = await fx.Client.PostAsJsonAsync($"/api/public/shares/{link.RawToken}/verify", new { password = "wrong" });
        locked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        // 正しいパスワードでもロック中は 429
        (await fx.Client.PostAsJsonAsync($"/api/public/shares/{link.RawToken}/verify", new { password = "CorrectPassword!23" })).StatusCode
            .Should().Be(HttpStatusCode.TooManyRequests);

        // 別リンクで正常検証 Cookie 属性とダウンロード成功を検証
        ShareLinkCreateResponse link2 = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/secret.txt",
            DisplayName: "Protected Secret 2",
            Password: "CorrectPassword!23",
            ExpiresInHours: 24));

        HttpResponseMessage verifyOk = await fx.Client.PostAsJsonAsync($"/api/public/shares/{link2.RawToken}/verify", new { password = "CorrectPassword!23" });
        verifyOk.StatusCode.Should().Be(HttpStatusCode.OK);
        verifyOk.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies).Should().BeTrue();
        string rawSetCookie = cookies!.Single();
        string lowerSetCookie = rawSetCookie.ToLowerInvariant();
        lowerSetCookie.Should().Contain("httponly", Exactly.Once());
        lowerSetCookie.Should().Contain("secure", Exactly.Once());
        lowerSetCookie.Should().Contain("samesite=strict", Exactly.Once());
        lowerSetCookie.Should().Contain($"path={ShareLinkService.AccessCookiePath.ToLowerInvariant()}", Exactly.Once());

        string cookiePair = rawSetCookie.Split(';')[0];
        using var dlReq = new HttpRequestMessage(HttpMethod.Get, $"/api/public/shares/{link2.RawToken}/download");
        dlReq.Headers.Add("Cookie", cookiePair);
        HttpResponseMessage dlOk = await fx.Client.SendAsync(dlReq);
        dlOk.StatusCode.Should().Be(HttpStatusCode.OK);
        (await dlOk.Content.ReadAsStringAsync()).Should().Be("top-secret");
    }

    /// <summary>
    /// [UT_SHARE_005_ManagementRbac_AccessLogs_And_BackupRestore]
    /// Auditor ロールの変更拒否、アクセスログ詳細取得、および .jfbak 暗号化バックアップ/リストア整合性を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_005_ManagementRbac_AccessLogs_And_BackupRestore()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        File.WriteAllText(Path.Combine(fx.RootDir, "data.bin"), "backup-check", Encoding.UTF8);

        // Auditor は作成・失効・削除不可
        using var auditorCreate = await fx.SendAdminAsync(
            HttpMethod.Post,
            "/api/v1/share-links",
            fx.AuditorToken,
            new ShareLinkCreateRequest("download", fx.OwnerId, "/data.bin", "Denied", ExpiresInHours: 24));
        auditorCreate.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Operator で作成 → ダウンロード → Auditor で詳細・アクセスログ取得
        ShareLinkCreateResponse created = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/data.bin",
            DisplayName: "Backup Check",
            Password: "SharePassword!1",
            ExpiresInHours: 48,
            MaxUses: 5,
            Note: "keep-in-backup"));

        await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/info");

        HttpResponseMessage listResp = await fx.SendAdminAsync(HttpMethod.Get, "/api/v1/share-links", fx.AuditorToken);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string listJson = await listResp.Content.ReadAsStringAsync();
        listJson.Should().NotContain("tokenHashSha256");
        listJson.Should().NotContain("passwordHash");

        HttpResponseMessage detailResp = await fx.SendAdminAsync(HttpMethod.Get, $"/api/v1/share-links/{created.Link.Id}", fx.AuditorToken);
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ShareLinkDetailResponse? detail = await detailResp.Content.ReadFromJsonAsync<ShareLinkDetailResponse>();
        detail!.RecentAccessLogs.Should().Contain(l => l.Action == "info" && l.Succeeded);

        // .jfbak エクスポート → share_links 削除 → リストア完全復元
        const string passphrase = "BackupPassphrase!2026";
        using IServiceScope expScope = fx.App.Services.CreateScope();
        var backupSvc = expScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
        AdminOperationResult<BackupExportArtifact> exported = await backupSvc.ExportAsync(
            new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings, BackupCategoryIds.FtpUsersAndGroups], passphrase, passphrase),
            fx.OperatorId.ToString("D"),
            "127.0.0.1");
        exported.StatusCode.Should().Be(StatusCodes.Status200OK);

        using (IServiceScope delScope = fx.App.Services.CreateScope())
        {
            var db = delScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.ShareLinkAccessLogs.ExecuteDeleteAsync();
            await db.ShareLinks.ExecuteDeleteAsync();
            await db.Settings.ExecuteDeleteAsync();
        }

        AdminOperationResult<BackupRestoreResponse> restored = await backupSvc.RestoreAsync(
            new BackupRestoreRequest(exported.Value!.ContentUtf8, passphrase, "custom", [BackupCategoryIds.ServerSettings, BackupCategoryIds.FtpUsersAndGroups]),
            fx.OperatorId.ToString("D"),
            "127.0.0.1");
        restored.StatusCode.Should().Be(StatusCodes.Status200OK);

        using (IServiceScope verScope = fx.App.Services.CreateScope())
        {
            var db = verScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            ShareLinkEntity restoredLink = await db.ShareLinks.SingleAsync(s => s.Id == created.Link.Id);
            restoredLink.DisplayName.Should().Be("Backup Check");
            restoredLink.Note.Should().Be("keep-in-backup");
            restoredLink.MaxUses.Should().Be(5);
            restoredLink.PasswordHash.Should().NotBeNullOrEmpty();

            SettingEntity restoredSetting = await db.Settings.SingleAsync(s => s.Key == "ftp.settings");
            ManagementResourceEndpoints.ExtractShareLinkSettings(restoredSetting.Value).Enabled.Should().BeTrue();
        }
    }

    /// <summary>
    /// [UT_SHARE_006_PublicSharePage_Headers_DisabledGuard_And_IpAclIsolation]
    /// 公開共有ページ /share/{token} の必須セキュリティヘッダー・機能無効時 404・不正トークン 404、
    /// および管理画面 IP 制限下での公開アセット分離を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_006_PublicSharePage_Headers_DisabledGuard_And_IpAclIsolation()
    {
        string validToken = ShareLinkService.GenerateRawToken();

        // 機能無効時は 404
        await using (var disabledFx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: false))
        {
            HttpResponseMessage resp = await disabledFx.Client.GetAsync($"/share/{validToken}");
            resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
            resp.Headers.TryGetValues("X-Robots-Tag", out IEnumerable<string>? robots).Should().BeTrue();
            robots!.Should().Contain("noindex, nofollow");
        }

        // 管理画面 IP 制限で 127.0.0.1 を拒否する環境でも /share/{token} と専用 CSS/JS のみ通過し、管理 UI/API は 403
        await using var fx = await ShareLinkTestFixture.CreateAsync(
            shareLinksEnabled: true,
            managementAllowedClients: ["203.0.113.10"],
            managementAlwaysAllowLocalhost: false);

        HttpResponseMessage pageResp = await fx.Client.GetAsync($"/share/{validToken}");
        pageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        pageResp.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        pageResp.Headers.CacheControl?.NoStore.Should().BeTrue();
        pageResp.Headers.TryGetValues("Referrer-Policy", out IEnumerable<string>? refPol).Should().BeTrue();
        refPol!.Should().Contain("no-referrer");
        pageResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? xcto).Should().BeTrue();
        xcto!.Should().Contain("nosniff");
        pageResp.Headers.TryGetValues("X-Robots-Tag", out IEnumerable<string>? robotsOk).Should().BeTrue();
        robotsOk!.Should().Contain("noindex, nofollow");
        pageResp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? cspVals).Should().BeTrue();
        string csp = string.Join(";", cspVals!);
        csp.Should().Contain("script-src 'self'");
        csp.Should().NotContain("unsafe-inline");
        (await pageResp.Content.ReadAsStringAsync()).Should().Contain("share-public.js");

        // 不正トークン形式は 404
        (await fx.Client.GetAsync("/share/invalid-short")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 専用 CSS / JS は GET / HEAD とも 200 OK
        foreach (string assetPath in new[] { "/css/share-public.css", "/js/share-public.js" })
        {
            (await fx.Client.GetAsync(assetPath)).StatusCode.Should().Be(HttpStatusCode.OK);
            using var headReq = new HttpRequestMessage(HttpMethod.Head, assetPath);
            (await fx.Client.SendAsync(headReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 管理画面・share.html 直アクセス・管理用 JS・管理 API は 403 Forbidden
        foreach (string blockedPath in new[] { "/", "/index.html", "/share.html", "/js/core.js", "/api/v1/share-links" })
        {
            (await fx.Client.GetAsync(blockedPath)).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{blockedPath} は管理 IP 制限で拒否される必要があります");
        }
    }

    /// <summary>
    /// [UT_SHARE_007_GroupMemberOwner_CreateRevokeDelete_NoChangeTrackerCollision]
    /// グループ所属済み FTP ユーザーをオーナーに指定した場合でも、共有リンクの作成・失効・削除および監査ログ記録で
    /// ftp_user_groups 重複 INSERT 等の ChangeTracker 汚染が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_007_GroupMemberOwner_CreateRevokeDelete_NoChangeTrackerCollision()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        File.WriteAllText(Path.Combine(fx.RootDir, "grouped.txt"), "group-file", Encoding.UTF8);
        Directory.CreateDirectory(Path.Combine(fx.RootDir, "grouped-in"));

        Guid groupId = Guid.NewGuid();
        using (IServiceScope seedScope = fx.App.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.FtpGroups.Add(new FtpGroupEntity
            {
                Id = groupId,
                Name = "share-group",
                Description = "Group for regression test",
                IsEnabled = true,
            });
            db.FtpUserGroups.Add(new FtpUserGroupEntity
            {
                UserId = fx.OwnerId,
                GroupId = groupId,
                AssignedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // ダウンロード共有作成
        ShareLinkCreateResponse dl = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/grouped.txt",
            DisplayName: "Grouped Download",
            ExpiresInHours: 24));
        dl.Link.OwnerUsername.Should().Be(fx.OwnerUsername);

        // アップロード共有作成
        ShareLinkCreateResponse ul = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "upload",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/grouped-in",
            DisplayName: "Grouped Upload",
            ExpiresInHours: 24));
        ul.Link.OwnerUsername.Should().Be(fx.OwnerUsername);

        // 失効 & 削除
        HttpResponseMessage revokeResp = await fx.SendAdminAsync(HttpMethod.Post, $"/api/v1/share-links/{dl.Link.Id}/revoke", fx.OperatorToken);
        revokeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ShareLinkDto? revoked = await revokeResp.Content.ReadFromJsonAsync<ShareLinkDto>();
        revoked!.IsRevoked.Should().BeTrue();
        revoked.OwnerUsername.Should().Be(fx.OwnerUsername);

        HttpResponseMessage delResp = await fx.SendAdminAsync(HttpMethod.Delete, $"/api/v1/share-links/{ul.Link.Id}", fx.OperatorToken);
        delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // ftp_user_groups の整合性と監査ログ記録を確認
        using (IServiceScope verifyScope = fx.App.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            int membershipCount = await db.FtpUserGroups.CountAsync(ug => ug.UserId == fx.OwnerId && ug.GroupId == groupId);
            membershipCount.Should().Be(1);

            List<string> actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            actions.Should().Contain("SHARE_LINK_CREATE");
            actions.Should().Contain("SHARE_LINK_REVOKE");
            actions.Should().Contain("SHARE_LINK_DELETE");
        }
    }

    /// <summary>
    /// [UT_SHARE_008_VfsBrowse_Permissions_And_TraversalGuard]
    /// GET /api/v1/share-links/vfs-browse の一覧・ソート・ACL フラグ・トラバーサル拒否・Auditor 403 を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_008_VfsBrowse_Permissions_And_TraversalGuard()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        Directory.CreateDirectory(Path.Combine(fx.RootDir, "reports"));
        File.WriteAllText(Path.Combine(fx.RootDir, "zeta.txt"), "z", Encoding.UTF8);
        File.WriteAllText(Path.Combine(fx.RootDir, "reports", "q1.txt"), "q1", Encoding.UTF8);

        // Auditor は拒否
        HttpResponseMessage audResp = await fx.SendAdminAsync(
            HttpMethod.Get,
            $"/api/v1/share-links/vfs-browse?ownerUserId={fx.OwnerId:D}&path=/",
            fx.AuditorToken);
        audResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // ルート一覧 (ディレクトリ優先、物理パス非含有)
        HttpResponseMessage rootResp = await fx.SendAdminAsync(
            HttpMethod.Get,
            $"/api/v1/share-links/vfs-browse?ownerUserId={fx.OwnerId:D}&path=/",
            fx.OperatorToken);
        rootResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string rootJson = await rootResp.Content.ReadAsStringAsync();
        rootJson.Should().NotContain(fx.RootDir.Replace("\\", "\\\\"));
        ShareLinkVfsBrowseResponse? root = await rootResp.Content.ReadFromJsonAsync<ShareLinkVfsBrowseResponse>();
        root!.CurrentPath.Should().Be("/");
        root.ParentPath.Should().BeNull();
        root.Entries.Should().HaveCount(2);
        root.Entries[0].Name.Should().Be("reports");
        root.Entries[0].IsDirectory.Should().BeTrue();
        root.Entries[1].Name.Should().Be("zeta.txt");
        root.Entries[1].CanRead.Should().BeTrue();

        // サブディレクトリ移動
        HttpResponseMessage subResp = await fx.SendAdminAsync(
            HttpMethod.Get,
            $"/api/v1/share-links/vfs-browse?ownerUserId={fx.OwnerId:D}&path=/reports",
            fx.OperatorToken);
        subResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ShareLinkVfsBrowseResponse? sub = await subResp.Content.ReadFromJsonAsync<ShareLinkVfsBrowseResponse>();
        sub!.CurrentPath.Should().Be("/reports");
        sub.ParentPath.Should().Be("/");
        sub.Entries.Should().ContainSingle(e => e.VirtualPath == "/reports/q1.txt");

        // パストラバーサル拒否
        HttpResponseMessage travResp = await fx.SendAdminAsync(
            HttpMethod.Get,
            $"/api/v1/share-links/vfs-browse?ownerUserId={fx.OwnerId:D}&path=/../secret",
            fx.OperatorToken);
        travResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// [UT_SHARE_009_MultiFileDownload_ZipBundle_DuplicateRename_And_NoTempLeak]
    /// 複数ファイル + bundleAsZip=true 共有で ZIP 内全ファイル内容一致・同名衝突回避リネーム・一時ファイル非残存・UsedCount 増加を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_009_MultiFileDownload_ZipBundle_DuplicateRename_And_NoTempLeak()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        Directory.CreateDirectory(Path.Combine(fx.RootDir, "a"));
        Directory.CreateDirectory(Path.Combine(fx.RootDir, "b"));
        Directory.CreateDirectory(Path.Combine(fx.RootDir, "c"));
        File.WriteAllText(Path.Combine(fx.RootDir, "a", "dup.txt"), "content-from-a", Encoding.UTF8);
        File.WriteAllText(Path.Combine(fx.RootDir, "b", "dup.txt"), "content-from-b", Encoding.UTF8);
        File.WriteAllText(Path.Combine(fx.RootDir, "c", "note.txt"), "content-note", Encoding.UTF8);

        ShareLinkCreateResponse created = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/a/dup.txt",
            DisplayName: "Bundle Pack",
            ExpiresInHours: 24,
            MaxUses: 5,
            VirtualPaths: ["/a/dup.txt", "/b/dup.txt", "/c/note.txt"],
            BundleAsZip: true));

        created.Link.FileCount.Should().Be(3);
        created.Link.BundleAsZip.Should().BeTrue();
        created.Link.VirtualPaths.Should().Equal("/a/dup.txt", "/b/dup.txt", "/c/note.txt");

        // /info に files 配列が物理パス非含有で含まれること
        PublicShareInfoResponse? info = await fx.Client.GetFromJsonAsync<PublicShareInfoResponse>($"/api/public/shares/{created.RawToken}/info");
        info!.BundleAsZip.Should().BeTrue();
        info.FileCount.Should().Be(3);
        info.Files.Should().HaveCount(3);
        info.Files!.Select(f => f.FileName).Should().Equal("dup.txt", "dup.txt", "note.txt");

        int beforeTempCount = Directory.GetFiles(Path.GetTempPath(), "jinraiftpd-share-*.zip").Length;

        HttpResponseMessage zipResp = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download");
        zipResp.StatusCode.Should().Be(HttpStatusCode.OK);
        zipResp.Content.Headers.ContentType?.MediaType.Should().Be("application/zip");
        zipResp.Content.Headers.ContentDisposition?.FileName.Should().Contain("Bundle Pack.zip");

        byte[] zipBytes = await zipResp.Content.ReadAsByteArrayAsync();
        using (var ms = new MemoryStream(zipBytes))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            archive.Entries.Select(e => e.FullName).Should().BeEquivalentTo(["dup.txt", "dup (2).txt", "note.txt"]);

            var contents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
                contents[entry.FullName] = await sr.ReadToEndAsync();
            }

            contents["dup.txt"].Should().Be("content-from-a");
            contents["dup (2).txt"].Should().Be("content-from-b");
            contents["note.txt"].Should().Be("content-note");
        }

        // 一時 ZIP ファイルが残留していないこと
        Directory.GetFiles(Path.GetTempPath(), "jinraiftpd-share-*.zip").Length.Should().Be(beforeTempCount);

        // UsedCount が 1 増加していること
        HttpResponseMessage detailResp = await fx.SendAdminAsync(HttpMethod.Get, $"/api/v1/share-links/{created.Link.Id}", fx.AuditorToken);
        ShareLinkDetailResponse? detail = await detailResp.Content.ReadFromJsonAsync<ShareLinkDetailResponse>();
        detail!.Link.UsedCount.Should().Be(1);
    }

    /// <summary>
    /// [UT_SHARE_010_MultiFileDownload_IndividualFileIndex_And_BackupRestore]
    /// 複数ファイル + bundleAsZip=false の個別ダウンロード (?fileIndex) および .jfbak バックアップ復元整合性を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_010_MultiFileDownload_IndividualFileIndex_And_BackupRestore()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        File.WriteAllText(Path.Combine(fx.RootDir, "first.txt"), "first-body", Encoding.UTF8);
        File.WriteAllText(Path.Combine(fx.RootDir, "second.txt"), "second-body", Encoding.UTF8);

        ShareLinkCreateResponse created = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/first.txt",
            DisplayName: "Individual Pack",
            ExpiresInHours: 24,
            MaxUses: 5,
            VirtualPaths: ["/first.txt", "/second.txt"],
            BundleAsZip: false));

        // 未指定・範囲外は 400
        (await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download?fileIndex=2")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 個別取得成功
        HttpResponseMessage dl0 = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download?fileIndex=0");
        dl0.StatusCode.Should().Be(HttpStatusCode.OK);
        (await dl0.Content.ReadAsStringAsync()).Should().Be("first-body");

        HttpResponseMessage dl1 = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download?fileIndex=1");
        dl1.StatusCode.Should().Be(HttpStatusCode.OK);
        (await dl1.Content.ReadAsStringAsync()).Should().Be("second-body");

        // .jfbak バックアップ & リストア整合 (VirtualPathsJson & BundleAsZip)
        ShareLinkCreateResponse zipLink = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/first.txt",
            DisplayName: "Zip Backup Pack",
            ExpiresInHours: 24,
            VirtualPaths: ["/first.txt", "/second.txt"],
            BundleAsZip: true));

        const string passphrase = "BackupPassphrase!2026";
        using IServiceScope expScope = fx.App.Services.CreateScope();
        var backupSvc = expScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
        AdminOperationResult<BackupExportArtifact> exported = await backupSvc.ExportAsync(
            new BackupExportRequest("custom", [BackupCategoryIds.FtpUsersAndGroups], passphrase, passphrase),
            fx.OperatorId.ToString("D"),
            "127.0.0.1");
        exported.StatusCode.Should().Be(StatusCodes.Status200OK);

        using (IServiceScope delScope = fx.App.Services.CreateScope())
        {
            var db = delScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.ShareLinkAccessLogs.ExecuteDeleteAsync();
            await db.ShareLinks.ExecuteDeleteAsync();
        }

        AdminOperationResult<BackupRestoreResponse> restored = await backupSvc.RestoreAsync(
            new BackupRestoreRequest(exported.Value!.ContentUtf8, passphrase, "custom", [BackupCategoryIds.FtpUsersAndGroups]),
            fx.OperatorId.ToString("D"),
            "127.0.0.1");
        restored.StatusCode.Should().Be(StatusCodes.Status200OK);

        using (IServiceScope verScope = fx.App.Services.CreateScope())
        {
            var db = verScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            ShareLinkEntity restoredZip = await db.ShareLinks.SingleAsync(s => s.Id == zipLink.Link.Id);
            restoredZip.BundleAsZip.Should().BeTrue();
            ShareLinkService.ResolveVirtualPaths(restoredZip).Should().Equal("/first.txt", "/second.txt");
        }
    }

    /// <summary>
    /// [UT_SHARE_011_RecordAccessLog_CanceledToken_NoWarning_And_PrefetchSkipsInfoLog]
    /// キャンセル済みトークンでの <c>RecordAccessLogAsync</c> が警告ログを出さないこと、および
    /// ブラウザ先行読み込み (<c>Sec-Purpose: prefetch</c> / <c>Purpose: prefetch</c>) 時に
    /// <c>info</c> アクセスログが記録されないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_011_RecordAccessLog_CanceledToken_NoWarning_And_PrefetchSkipsInfoLog()
    {
        using var logProvider = new CapturingLoggerProvider();
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true, loggerProvider: logProvider);
        File.WriteAllText(Path.Combine(fx.RootDir, "edge-check.txt"), "hello-edge", Encoding.UTF8);

        ShareLinkCreateResponse created = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/edge-check.txt",
            DisplayName: "Edge Check",
            ExpiresInHours: 24,
            MaxUses: 5));

        // 1. キャンセル済みトークンを渡した RecordAccessLogAsync が例外・Warning 以上を出さないこと
        logProvider.Clear();
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var shareLinkService = fx.App.Services.GetRequiredService<ShareLinkService>();
            await shareLinkService.RecordAccessLogAsync(
                created.Link.Id,
                "127.0.0.1",
                "info",
                null,
                0,
                true,
                null,
                cts.Token);
        }

        logProvider.Entries
            .Where(e => e.Level >= LogLevel.Warning)
            .Should()
            .BeEmpty("キャンセル済みトークンによるアクセスログ中止は Warning 以上として記録されてはなりません");

        // 2. Sec-Purpose: prefetch / Purpose: prefetch では 200 OK を返しつつ info ログを記録しないこと
        foreach ((string headerName, string headerValue) in new[] { ("Sec-Purpose", "prefetch"), ("Sec-Purpose", "prefetch;prerender"), ("Purpose", "prefetch") })
        {
            using var prefetchReq = new HttpRequestMessage(HttpMethod.Get, $"/api/public/shares/{created.RawToken}/info");
            prefetchReq.Headers.TryAddWithoutValidation(headerName, headerValue);
            HttpResponseMessage prefetchResp = await fx.Client.SendAsync(prefetchReq);
            prefetchResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            int infoCountAfterPrefetch = await db.ShareLinkAccessLogs.CountAsync(l => l.ShareLinkId == created.Link.Id && l.Action == "info");
            infoCountAfterPrefetch.Should().Be(0);
        }

        // 3. 通常の GET /info では info ログが 1 件記録されること
        HttpResponseMessage normalResp = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/info");
        normalResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            int infoCountAfterNormal = await db.ShareLinkAccessLogs.CountAsync(l => l.ShareLinkId == created.Link.Id && l.Action == "info");
            infoCountAfterNormal.Should().Be(1);
        }
    }

    /// <summary>
    /// [UT_SHARE_012_ZipBundleDownload_StrictContentLength_Headers_And_ZeroTempLeak]
    /// 複数ファイル一時 ZIP ダウンロードが厳密な <c>Content-Length</c>・必須セキュリティ/RFC 5987 ヘッダを返し、
    /// 連続実行後も一時ファイルが一切残留しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SHARE_012_ZipBundleDownload_StrictContentLength_Headers_And_ZeroTempLeak()
    {
        await using var fx = await ShareLinkTestFixture.CreateAsync(shareLinksEnabled: true);
        File.WriteAllText(Path.Combine(fx.RootDir, "alpha.txt"), new string('A', 4096), Encoding.UTF8);
        File.WriteAllText(Path.Combine(fx.RootDir, "beta.txt"), new string('B', 8192), Encoding.UTF8);

        ShareLinkCreateResponse created = await fx.CreateShareLinkAsync(new ShareLinkCreateRequest(
            ShareType: "download",
            OwnerFtpUserId: fx.OwnerId,
            VirtualPath: "/alpha.txt",
            DisplayName: "安定性テスト",
            ExpiresInHours: 24,
            MaxUses: 10,
            VirtualPaths: ["/alpha.txt", "/beta.txt"],
            BundleAsZip: true));

        int beforeTempCount = Directory.GetFiles(Path.GetTempPath(), "jinraiftpd-share-*.zip").Length;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            HttpResponseMessage resp = await fx.Client.GetAsync($"/api/public/shares/{created.RawToken}/download");
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Content.Headers.ContentType?.MediaType.Should().Be("application/zip");
            resp.Headers.CacheControl?.NoStore.Should().BeTrue();
            resp.Headers.TryGetValues("Referrer-Policy", out IEnumerable<string>? refPol).Should().BeTrue();
            refPol!.Should().Contain("no-referrer");
            resp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? xcto).Should().BeTrue();
            xcto!.Should().Contain("nosniff");

            resp.Content.Headers.TryGetValues("Content-Disposition", out IEnumerable<string>? cdVals).Should().BeTrue();
            string rawCd = string.Join(";", cdVals!);
            rawCd.Should().Contain("attachment;");
            rawCd.Should().Contain("filename=");
            rawCd.Should().Contain("filename*=UTF-8''");

            long? declaredLength = resp.Content.Headers.ContentLength;
            declaredLength.Should().NotBeNull();

            byte[] zipBytes = await resp.Content.ReadAsByteArrayAsync();
            zipBytes.LongLength.Should().Be(declaredLength!.Value);

            using var ms = new MemoryStream(zipBytes);
            using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
            archive.Entries.Select(e => e.FullName).Should().BeEquivalentTo(["alpha.txt", "beta.txt"]);
            using (var srAlpha = new StreamReader(archive.GetEntry("alpha.txt")!.Open(), Encoding.UTF8))
            {
                (await srAlpha.ReadToEndAsync()).Should().Be(new string('A', 4096));
            }
            using (var srBeta = new StreamReader(archive.GetEntry("beta.txt")!.Open(), Encoding.UTF8))
            {
                (await srBeta.ReadToEndAsync()).Should().Be(new string('B', 8192));
            }
        }

        Directory.GetFiles(Path.GetTempPath(), "jinraiftpd-share-*.zip").Length.Should().Be(beforeTempCount);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Category, string Message)> _entries = new();

        public IReadOnlyCollection<(LogLevel Level, string Category, string Message)> Entries => _entries.ToArray();

        public void Clear() => _entries.Clear();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(
            string categoryName,
            ConcurrentQueue<(LogLevel Level, string Category, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue((logLevel, categoryName, formatter(state, exception)));
            }
        }
    }

    private static MultipartFormDataContent CreateSingleFileMultipart(string fileName, byte[] bytes)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(fileContent, "file", fileName);
        return content;
    }

    private sealed class StubHookDispatcher : IFtpEventHookDispatcher
    {
        public HookResult NextVerifyResult { get; set; } = HookResult.Ok();

        public Task<HookResult> DispatchPreLoginAsync(FtpLoginContext ctx, CancellationToken ct = default) => Task.FromResult(HookResult.Ok());
        public Task DispatchPostLoginAsync(FtpLoginContext ctx, CancellationToken ct = default) => Task.CompletedTask;
        public Task<HookResult> DispatchPreUploadAsync(FtpTransferContext ctx, CancellationToken ct = default) => Task.FromResult(HookResult.Ok());
        public Task DispatchPostUploadAsync(FtpTransferContext ctx, CancellationToken ct = default) => Task.CompletedTask;
        public Task<HookResult> DispatchUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct = default) => Task.FromResult(NextVerifyResult);
        public Task<HookResult> DispatchPreDeleteAsync(FtpPathContext ctx, CancellationToken ct = default) => Task.FromResult(HookResult.Ok());
        public Task DispatchPostDeleteAsync(FtpPathContext ctx, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ShareLinkTestFixture : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }
        public required SqliteConnection Connection { get; init; }
        public required string TempDir { get; init; }
        public required string RootDir { get; init; }
        public required Guid OwnerId { get; init; }
        public required string OwnerUsername { get; init; }
        public required Guid OperatorId { get; init; }
        public required string OperatorToken { get; init; }
        public required string AuditorToken { get; init; }
        public required StubHookDispatcher HookDispatcher { get; init; }

        public static async Task<ShareLinkTestFixture> CreateAsync(
            bool shareLinksEnabled,
            IReadOnlyList<string>? managementAllowedClients = null,
            bool managementAlwaysAllowLocalhost = true,
            ILoggerProvider? loggerProvider = null)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-share-test-{Guid.NewGuid():N}");
            string dataDir = Path.Combine(tempDir, "data");
            string rootDir = Path.Combine(tempDir, "ftproot");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(rootDir);

            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var hookDispatcher = new StubHookDispatcher();
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            if (loggerProvider is not null)
            {
                builder.Logging.AddProvider(loggerProvider);
            }
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.5.2-test", dataDir, DateTimeOffset.UtcNow, null, Path.Combine(tempDir, "logs")));
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(connection));
            builder.Services.AddSingleton<IFtpEventHookDispatcher>(hookDispatcher);
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            app.UseJinraiFtpdManagementApi();

            Guid ownerId = Guid.NewGuid();
            const string ownerName = "share-owner";
            Guid operatorId = Guid.NewGuid();
            Guid auditorId = Guid.NewGuid();

            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.FtpUsers.Add(new FtpUserEntity
                {
                    Id = ownerId,
                    Username = ownerName,
                    PasswordHash = hasher.HashPassword("OwnerPass!123"),
                    IsEnabled = true,
                    HomeVirtualPath = "/",
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });

                db.Mounts.Add(new MountEntity
                {
                    Id = Guid.NewGuid(),
                    VirtualPath = "/",
                    ProviderType = "Local",
                    ProviderConfigEnc = rootDir,
                    IsReadOnly = false,
                    IsEnabled = true,
                    OwnerUserId = ownerId,
                    OwnerPermissionsMask = (int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.Delete | VfsPermission.Rename | VfsPermission.CreateDir),
                    GroupPermissionsMask = 0,
                    OtherPermissionsMask = 0,
                    CreatedAt = DateTimeOffset.UtcNow,
                });

                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = operatorId,
                    Username = "op",
                    PasswordHash = hasher.HashPassword("OpPass!123456"),
                    Role = ManagementRbac.RoleOperator,
                });
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = auditorId,
                    Username = "aud",
                    PasswordHash = hasher.HashPassword("AudPass!12345"),
                    Role = ManagementRbac.RoleAuditor,
                });

                var settings = new ServerSettingsUpdateRequest(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10,
                    ManagementAllowedClients: managementAllowedClients,
                    ManagementAlwaysAllowLocalhost: managementAlwaysAllowLocalhost,
                    ShareLinksEnabled: shareLinksEnabled,
                    ShareLinkDefaultExpiryHours: 72,
                    ShareLinkMaxExpiryDays: 30,
                    ShareLinkDefaultMaxUploadSizeMb: 100);
                db.Settings.Add(new SettingEntity
                {
                    Key = "ftp.settings",
                    Value = JsonSerializer.Serialize(settings),
                    Generation = 1,
                    RequiresRestart = false,
                });

                await db.SaveChangesAsync();
            }

            var sessionSvc = app.Services.GetRequiredService<ManagementSessionService>();
            string opToken = sessionSvc.CreateSession(operatorId, "op", ManagementRbac.RoleOperator).Token;
            string audToken = sessionSvc.CreateSession(auditorId, "aud", ManagementRbac.RoleAuditor).Token;

            if (managementAllowedClients is not null)
            {
                app.Services.GetRequiredService<ManagementAccessControlService>()
                    .UpdatePolicy(managementAllowedClients, managementAlwaysAllowLocalhost);
            }

            await app.StartAsync();
            string baseAddress = app.Urls.First();
            var client = new HttpClient { BaseAddress = new Uri(baseAddress) };

            return new ShareLinkTestFixture
            {
                App = app,
                Client = client,
                Connection = connection,
                TempDir = tempDir,
                RootDir = rootDir,
                OwnerId = ownerId,
                OwnerUsername = ownerName,
                OperatorId = operatorId,
                OperatorToken = opToken,
                AuditorToken = audToken,
                HookDispatcher = hookDispatcher,
            };
        }

        public async Task<HttpResponseMessage> SendAdminAsync(HttpMethod method, string path, string token, object? body = null)
        {
            var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body);
            }

            return await Client.SendAsync(req);
        }

        public async Task<ShareLinkCreateResponse> CreateShareLinkAsync(ShareLinkCreateRequest req)
        {
            HttpResponseMessage resp = await SendAdminAsync(HttpMethod.Post, "/api/v1/share-links", OperatorToken, req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await resp.Content.ReadFromJsonAsync<ShareLinkCreateResponse>())!;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            await Connection.DisposeAsync();
            if (Directory.Exists(TempDir))
            {
                try { Directory.Delete(TempDir, recursive: true); } catch { /* ignore */ }
            }
        }
    }
}

