// ============================================================================
// ファイル名 : FilesystemBrowseAndPathTests.cs
// 機能概要   : PhysicalPathHelper・FilesystemBrowseService・Desktop フォルダ参照モーダル機能を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [FilesystemBrowseAndPathTests] VFS 物理パスのセミコロン連結・重複排除およびサーバー側フォルダ参照 API・Desktop モーダルを検証します。
/// </summary>
public sealed class FilesystemBrowseAndPathTests
{
    /// <summary>
    /// [UT_FS_001_PhysicalPathHelper_AppendsNormalizesAndDeduplicates] 空・既存値・末尾セミコロン・大文字小文字/末尾区切り重複ケースを検証します。
    /// </summary>
    [Fact]
    public void UT_FS_001_PhysicalPathHelper_AppendsNormalizesAndDeduplicates()
    {
        // 1) 空および空白のみの入力欄 -> A のみ設定
        PhysicalPathAppendResult r1 = PhysicalPathHelper.AppendPath(string.Empty, @"  D:\ftproot  ");
        r1.Added.Should().BeTrue();
        r1.IsDuplicate.Should().BeFalse();
        r1.CombinedPaths.Should().Be(@"D:\ftproot");

        PhysicalPathAppendResult r1Blank = PhysicalPathHelper.AppendPath("   ", @"D:\ftproot");
        r1Blank.Added.Should().BeTrue();
        r1Blank.CombinedPaths.Should().Be(@"D:\ftproot");

        // 2) 既存 A に B を追加 -> A;B
        PhysicalPathAppendResult r2 = PhysicalPathHelper.AppendPath(@"D:\ftproot", @"E:\archive");
        r2.Added.Should().BeTrue();
        r2.IsDuplicate.Should().BeFalse();
        r2.CombinedPaths.Should().Be(@"D:\ftproot;E:\archive");

        // 3) 既存に余分な空白や末尾セミコロン "A; " / " ; A ; ; " がある場合も A;;B にならず A;B
        PhysicalPathAppendResult r3 = PhysicalPathHelper.AppendPath(@" D:\ftproot ; ; ", @" E:\archive ");
        r3.Added.Should().BeTrue();
        r3.IsDuplicate.Should().BeFalse();
        r3.CombinedPaths.Should().Be(@"D:\ftproot;E:\archive");

        // 4) Windows 大文字・小文字および末尾 \・/ 違いは重複としてスキップ
        PhysicalPathAppendResult r4Case = PhysicalPathHelper.AppendPath(@"D:\ftproot;E:\archive", @"d:\FTPROOT");
        r4Case.Added.Should().BeFalse();
        r4Case.IsDuplicate.Should().BeTrue();
        r4Case.CombinedPaths.Should().Be(@"D:\ftproot;E:\archive");

        PhysicalPathAppendResult r4Slash = PhysicalPathHelper.AppendPath(@"D:\ftproot;", @"d:/ftproot/");
        r4Slash.Added.Should().BeFalse();
        r4Slash.IsDuplicate.Should().BeTrue();
        r4Slash.CombinedPaths.Should().Be(@"D:\ftproot");

        // 5) ドライブルート重複 (D:\ vs d:\ vs D:)
        PhysicalPathAppendResult r5Drive = PhysicalPathHelper.AppendPath(@"D:\", @"d:");
        r5Drive.Added.Should().BeFalse();
        r5Drive.IsDuplicate.Should().BeTrue();
        r5Drive.CombinedPaths.Should().Be(@"D:\");

        // 6) POSIX パスは大文字小文字を区別し末尾 / のみ正規化
        PhysicalPathAppendResult r6PosixDup = PhysicalPathHelper.AppendPath("/srv/ftp", "/srv/ftp/", isWindowsComparison: false);
        r6PosixDup.Added.Should().BeFalse();
        r6PosixDup.IsDuplicate.Should().BeTrue();

        PhysicalPathAppendResult r6PosixCase = PhysicalPathHelper.AppendPath("/srv/ftp", "/srv/FTP", isWindowsComparison: false);
        r6PosixCase.Added.Should().BeTrue();
        r6PosixCase.CombinedPaths.Should().Be("/srv/ftp;/srv/FTP");
    }

    /// <summary>
    /// [UT_FS_002_FilesystemBrowseService_RootSubdirsFilesExcludedAndErrorCodes] ドライブ一覧・サブフォルダ限定列挙・404/403/400 エラー応答を検証します。
    /// </summary>
    [Fact]
    public async Task UT_FS_002_FilesystemBrowseService_RootSubdirsFilesExcludedAndErrorCodes()
    {
        // 1) path 未指定および空文字 -> ルート一覧 (200)
        FilesystemBrowseResult rootNull = FilesystemBrowseService.Browse(null);
        rootNull.StatusCode.Should().Be(StatusCodes.Status200OK);
        rootNull.Response.Should().NotBeNull();
        rootNull.Response!.CurrentPath.Should().BeNull();
        rootNull.Response.ParentPath.Should().BeNull();
        rootNull.Response.Entries.Should().NotBeEmpty();
        rootNull.Response.Entries.Should().OnlyContain(e => e.Kind == "Drive" && !string.IsNullOrWhiteSpace(e.FullPath));

        FilesystemBrowseResult rootEmpty = FilesystemBrowseService.Browse("   ");
        rootEmpty.StatusCode.Should().Be(StatusCodes.Status200OK);
        rootEmpty.Response!.Entries.Should().HaveCount(rootNull.Response.Entries.Count);

        // 2) 実ディレクトリ配下のサブディレクトリのみ名前順で返却（ファイルは除外）
        string tempRoot = Path.Combine(Path.GetTempPath(), $"vftp-browse-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            Directory.CreateDirectory(Path.Combine(tempRoot, "zeta"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "alpha"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "beta"));
            File.WriteAllText(Path.Combine(tempRoot, "secret.txt"), "do-not-expose");
            File.WriteAllText(Path.Combine(tempRoot, "readme.md"), "do-not-expose");

            FilesystemBrowseResult dirRes = FilesystemBrowseService.Browse(tempRoot);
            dirRes.StatusCode.Should().Be(StatusCodes.Status200OK);
            dirRes.Response.Should().NotBeNull();
            dirRes.Response!.CurrentPath.Should().Be(Path.GetFullPath(tempRoot));
            dirRes.Response.ParentPath.Should().Be(Directory.GetParent(tempRoot)!.FullName);
            dirRes.Response.Entries.Select(e => e.Name).Should().Equal("alpha", "beta", "zeta");
            dirRes.Response.Entries.Should().OnlyContain(e => e.Kind == "Directory");

            // ドライブ直下参照時は ParentPath == null となりルートドライブ一覧へ戻れること
            string? driveRoot = Path.GetPathRoot(tempRoot);
            if (!string.IsNullOrEmpty(driveRoot))
            {
                FilesystemBrowseResult driveRes = FilesystemBrowseService.Browse(driveRoot);
                driveRes.StatusCode.Should().Be(StatusCodes.Status200OK);
                driveRes.Response!.ParentPath.Should().BeNull();
            }

            // ファイルパス指定時は 404 Not Found
            string filePath = Path.Combine(tempRoot, "secret.txt");
            FilesystemBrowseResult fileRes = FilesystemBrowseService.Browse(filePath);
            fileRes.StatusCode.Should().Be(StatusCodes.Status404NotFound);
            fileRes.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }

        // 3) 存在しないパス -> 404 Not Found
        string missingPath = Path.Combine(Path.GetTempPath(), $"vftp-missing-{Guid.NewGuid():N}");
        FilesystemBrowseResult missingRes = FilesystemBrowseService.Browse(missingPath);
        missingRes.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        missingRes.ErrorMessage.Should().Contain(missingPath);
        (await ExecuteHttpResultAsync(FilesystemBrowseService.ToHttpResult(missingRes))).Should().Be(StatusCodes.Status404NotFound);

        // 4) 制御文字含むパス -> 400 Bad Request
        FilesystemBrowseResult ctrlRes = FilesystemBrowseService.Browse("D:\\test\0evil");
        ctrlRes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 5) アクセス権限なし -> 403 Forbidden
        FilesystemBrowseResult deniedRes = FilesystemBrowseService.BrowseCore(
            Path.GetTempPath(),
            _ => throw new UnauthorizedAccessException("Access denied"));
        deniedRes.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        deniedRes.ErrorMessage.Should().Contain("アクセス権限がありません");
        (await ExecuteHttpResultAsync(FilesystemBrowseService.ToHttpResult(deniedRes))).Should().Be(StatusCodes.Status403Forbidden);
    }

    /// <summary>
    /// [UT_FS_003_DesktopViewModel_FolderBrowserNavigatesAppendsAndDetectsDuplicate] Desktop ViewModel のフォルダ参照・階層移動・セミコロン連結・重複防止・403 エラー表示を検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_FS_003_DesktopViewModel_FolderBrowserNavigatesAppendsAndDetectsDuplicate()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/system/filesystem/browse")
            {
                var query = HttpUtility.ParseQueryString(req.RequestUri.Query);
                string? path = query["path"];
                if (string.IsNullOrEmpty(path))
                {
                    return JsonResponse(HttpStatusCode.OK, new FilesystemBrowseResponse(
                        CurrentPath: null,
                        ParentPath: null,
                        Entries:
                        [
                            new FilesystemBrowseEntry(@"C:\", @"C:\", "Drive", "Windows (C:) [ローカル ディスク]"),
                            new FilesystemBrowseEntry(@"D:\", @"D:\", "Drive", "Data (D:) [ローカル ディスク]"),
                        ]));
                }

                if (string.Equals(path, @"D:\", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse(HttpStatusCode.OK, new FilesystemBrowseResponse(
                        CurrentPath: @"D:\",
                        ParentPath: null,
                        Entries:
                        [
                            new FilesystemBrowseEntry("archive", @"D:\archive", "Directory", "archive"),
                            new FilesystemBrowseEntry("ftproot", @"D:\ftproot", "Directory", "ftproot"),
                        ]));
                }

                if (string.Equals(path, @"D:\ftproot", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse(HttpStatusCode.OK, new FilesystemBrowseResponse(
                        CurrentPath: @"D:\ftproot",
                        ParentPath: @"D:\",
                        Entries: []));
                }

                if (string.Equals(path, @"D:\restricted", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse(HttpStatusCode.Forbidden, new { error = @"フォルダへのアクセス権限がありません: D:\restricted" });
                }

                return JsonResponse(HttpStatusCode.NotFound, new { error = "指定されたフォルダが見つかりません。" });
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) MountWizard 向けに開いてルートドライブ一覧を取得 -> D:\ を選択して確定 (空 -> D:\)
        await vm.OpenFolderBrowserCommand.ExecuteAsync("MountWizard");
        vm.IsFolderBrowserOpen.Should().BeTrue();
        vm.FolderBrowserCurrentPathDisplay.Should().Be("サーバーのドライブ一覧");
        vm.FolderBrowserEntries.Should().HaveCount(2);
        vm.CanConfirmFolderBrowser.Should().BeFalse();

        vm.FolderBrowserSelectedEntry = vm.FolderBrowserEntries[1]; // D:\
        vm.CanConfirmFolderBrowser.Should().BeTrue();
        vm.FolderBrowserSelectedPathDisplay.Should().Be(@"D:\");

        vm.ConfirmFolderBrowserCommand.Execute(null);
        vm.IsFolderBrowserOpen.Should().BeFalse();
        vm.MountWizardPhysicalPaths.Should().Be(@"D:\");

        // 2) 再度 MountWizard 向けに開き、D:\ -> サブフォルダ D:\ftproot を開いて OK -> D:\;D:\ftproot
        await vm.OpenFolderBrowserCommand.ExecuteAsync("MountWizard");
        await vm.OpenFolderBrowserEntryCommand.ExecuteAsync(vm.FolderBrowserEntries[1]);
        vm.FolderBrowserCurrentPath.Should().Be(@"D:\");
        vm.CanNavigateFolderBrowserUp.Should().BeTrue();
        vm.FolderBrowserEntries.Select(e => e.Name).Should().Equal("archive", "ftproot");
        vm.FolderBrowserBreadcrumbs.Select(b => b.DisplayName).Should().Equal("ドライブ一覧", @"D:\");

        vm.FolderBrowserSelectedEntry = vm.FolderBrowserEntries[1]; // D:\ftproot
        vm.ConfirmFolderBrowserCommand.Execute(null);
        vm.MountWizardPhysicalPaths.Should().Be(@"D:\;D:\ftproot");

        // 3) VfsEditor で既存値に末尾セミコロンあり ("D:\ftproot; ") の状態から D:\ftproot 配下を開いて重複確定 -> 追加スキップ通知
        vm.VfsPhysicalPathsText = @"D:\ftproot; ";
        await vm.OpenFolderBrowserCommand.ExecuteAsync("VfsEditor");
        await vm.LoadFolderBrowserPathCommand.ExecuteAsync(@"D:\ftproot");
        vm.IsFolderBrowserEmpty.Should().BeTrue();
        vm.FolderBrowserSelectedPath.Should().Be(@"D:\ftproot");

        // 上の階層へ戻れること、403 エラー表示も確認
        await vm.NavigateFolderBrowserUpCommand.ExecuteAsync(null);
        vm.FolderBrowserCurrentPath.Should().Be(@"D:\");
        await vm.LoadFolderBrowserPathCommand.ExecuteAsync(@"D:\restricted");
        vm.HasFolderBrowserError.Should().BeTrue();
        vm.FolderBrowserErrorMessage.Should().Contain("アクセス権限がありません");

        // D:\ftproot を再選択して確定 -> 重複通知かつ D:\ftproot のまま正規化
        await vm.LoadFolderBrowserPathCommand.ExecuteAsync(@"D:\ftproot");
        vm.ConfirmFolderBrowserCommand.Execute(null);
        vm.VfsPhysicalPathsText.Should().Be(@"D:\ftproot");
        vm.OperationFeedback.Should().Be("すでに追加済みのパスです。");
    }

    /// <summary>
    /// [ExecuteHttpResultAsync] Minimal API の <see cref="IResult"/> をテスト実行し HTTP ステータスコードを返却します。
    /// </summary>
    /// <param name="result">実行対象の <see cref="IResult"/>。</param>
    /// <returns>出力された HTTP ステータスコード。</returns>
    private static async Task<int> ExecuteHttpResultAsync(IResult result)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var ctx = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
        };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        return ctx.Response.StatusCode;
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

    /// <summary>
    /// [UT_FS_005_ExcludeSystemDirsFiltersCriticalDirectories]
    /// <c>excludeSystemDirs: true</c> 指定時に OS 重要システム領域の直接参照が HTTP 400 で拒否され、
    /// サブツリー判定ヘルパーが Windows / Linux 両方の代表システム領域を正しく除外することを検証します。
    /// </summary>
    [Fact]
    public void UT_FS_005_ExcludeSystemDirsFiltersCriticalDirectories()
    {
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(@"C:\Windows", isWindowsOverride: true).Should().BeTrue();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(@"C:\Windows\System32", isWindowsOverride: true).Should().BeTrue();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(@"C:\Program Files", isWindowsOverride: true).Should().BeTrue();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(@"C:\ProgramData\Microsoft", isWindowsOverride: true).Should().BeTrue();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(@"C:\ProgramData", isWindowsOverride: true).Should().BeFalse();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse(@"C:\ProgramData\JinraiFTPD", isWindowsOverride: true).Should().BeFalse();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse("/etc", isWindowsOverride: false).Should().BeTrue();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse("/usr/bin", isWindowsOverride: false).Should().BeTrue();
        RetentionPathSafetyGuard.IsBlockedSystemSubdirectoryForBrowse("/var/lib/jinraiftpd", isWindowsOverride: false).Should().BeFalse();

        string blockedPath = OperatingSystem.IsWindows() ? @"C:\Windows" : "/etc";
        FilesystemBrowseResult blockedRes = FilesystemBrowseService.Browse(blockedPath, excludeSystemDirs: true);
        blockedRes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        blockedRes.ErrorMessage.Should().Contain("OS の重要システム領域");
    }
}

