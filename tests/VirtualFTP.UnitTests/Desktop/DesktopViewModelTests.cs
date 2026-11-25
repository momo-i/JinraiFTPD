using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Desktop.Models;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;

namespace VirtualFTP.UnitTests.Desktop;

public sealed class DesktopViewModelTests
{
    [Fact]
    public void MainWindowViewModel_EnforcesRbacButtonStates()
    {
        var vm = new MainWindowViewModel();
        vm.CanOperate.Should().BeFalse();
        vm.CanAdminister.Should().BeFalse();

        vm.ApplyAuthenticatedSession("auditor1", "Auditor");
        vm.CanOperate.Should().BeFalse();
        vm.CanAdminister.Should().BeFalse();

        vm.ApplyAuthenticatedSession("operator1", "Operator");
        vm.CanOperate.Should().BeTrue();
        vm.CanAdminister.Should().BeFalse();

        vm.ApplyAuthenticatedSession("super1", "SuperAdmin");
        vm.CanOperate.Should().BeTrue();
        vm.CanAdminister.Should().BeTrue();
    }

    [Fact]
    public async Task MainWindowViewModel_ValidatesHttpsProfileUrlsOnly()
    {
        var vm = new MainWindowViewModel { NewProfileUrl = "http://insecure.local:8080" };
        await vm.ValidateProfileUrlCommand.ExecuteAsync(null);
        vm.ProfileValidationMessage.Should().Contain("https://");
        ServerProfile.IsValidHttpsUrl("https://ftp.example.com:8443").Should().BeTrue();
    }

    [Fact]
    public void AclMatrixViewModel_BuildsAndLoadsSixPermissionMask()
    {
        var vm = new AclMatrixViewModel
        {
            AllowRead = true,
            AllowList = true,
            AllowWrite = true,
            AllowDelete = false,
            AllowRename = false,
            AllowCreateDir = true,
        };

        int mask = vm.BuildPermissionsMask();
        mask.Should().Be((int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.CreateDir));

        var loaded = new AclMatrixViewModel();
        loaded.LoadFromMask(mask);
        loaded.AllowRead.Should().BeTrue();
        loaded.AllowList.Should().BeTrue();
        loaded.AllowWrite.Should().BeTrue();
        loaded.AllowDelete.Should().BeFalse();
        loaded.AllowRename.Should().BeFalse();
        loaded.AllowCreateDir.Should().BeTrue();
    }

    [Fact]
    public async Task LoginViewModel_HandlesMfaChallengeFlow()
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                requiresMfa = true,
                mfaToken = "mfa-xyz",
                accessToken = (string?)null,
                username = "admin",
                role = "SuperAdmin",
            }),
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var client = new ManagementApiClient(http);
        var vm = new LoginViewModel(client)
        {
            Username = "admin",
            Password = "Password123!",
        };

        await vm.LoginCommand.ExecuteAsync(null);
        vm.RequiresMfa.Should().BeTrue();
        vm.MfaToken.Should().Be("mfa-xyz");
    }

    [Fact]
    public async Task UI007_MainWindowViewModel_EnforcesFourNavigationStates()
    {
        // 状態1: 未接続（起動直後・接続エラー時）は SCR-001 のみ表示
        var failHandler = new StubHttpHandler(_ => throw new HttpRequestException("Connection refused"));
        using var failHttp = new HttpClient(failHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(failHttp));

        vm.IsServerConnected.Should().BeFalse();
        vm.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001");
        vm.ActiveScreenId.Should().Be("SCR-001");

        await vm.CheckBootstrapAndNavigateAsync();
        vm.IsServerConnected.Should().BeFalse();
        vm.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001");
        vm.ActiveScreenId.Should().Be("SCR-001");

        // 状態2: 接続完了 & 未初期化 -> SCR-001, SCR-002 表示 & SCR-002 へ自動遷移
        bool initialized = false;
        var okHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { isInitialized = initialized }),
        });
        using var okHttp = new HttpClient(okHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm2 = new MainWindowViewModel(new ManagementApiClient(okHttp));

        await vm2.CheckBootstrapAndNavigateAsync();
        vm2.IsServerConnected.Should().BeTrue();
        vm2.IsInitialized.Should().BeFalse();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001", "SCR-002");
        vm2.ActiveScreenId.Should().Be("SCR-002");

        // 状態3: 接続完了 & 設定済み・未ログイン -> SCR-001, SCR-003 表示 & SCR-003 へ自動遷移
        initialized = true;
        await vm2.CheckBootstrapAndNavigateAsync();
        vm2.IsServerConnected.Should().BeTrue();
        vm2.IsInitialized.Should().BeTrue();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001", "SCR-003");
        vm2.ActiveScreenId.Should().Be("SCR-003");

        // 状態4: ログイン完了 -> SCR-001/002/003 非表示 & 管理メニュー表示 & SCR-010 遷移
        vm2.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm2.IsAuthenticated.Should().BeTrue();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().NotContain(new[] { "SCR-001", "SCR-002", "SCR-003" });
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Contain("SCR-010");
        vm2.ActiveScreenId.Should().Be("SCR-010");

        // ログアウト -> 状態3へ復帰
        await vm2.LogoutAsync();
        vm2.IsAuthenticated.Should().BeFalse();
        vm2.IsServerConnected.Should().BeTrue();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001", "SCR-003");
        vm2.ActiveScreenId.Should().Be("SCR-003");

        // サーバー切断 -> 状態1へ復帰
        vm2.ApplyAuthenticatedSession("admin", "SuperAdmin");
        await vm2.DisconnectServerAsync();
        vm2.IsServerConnected.Should().BeFalse();
        vm2.IsAuthenticated.Should().BeFalse();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001");
        vm2.ActiveScreenId.Should().Be("SCR-001");
    }

    [Fact]
    public void UI008_MainWindowViewModel_SessionTimeoutPresetsAndExpiredSessionParity()
    {
        var vm = new MainWindowViewModel();
        vm.Title.Should().Be("JinraiFTPD");
        vm.SettingServerName.Should().Be("JinraiFTPD");
        vm.SessionTimeoutOptions.Select(o => o.Seconds).Should().Equal(0, 30, 60, 300, 600, 1800, 3600, null);
        vm.SelectedSessionTimeoutOption!.Seconds.Should().Be(0);
        vm.IsCustomSessionTimeoutSelected.Should().BeFalse();

        vm.SelectedSessionTimeoutOption = vm.SessionTimeoutOptions[^1];
        vm.IsCustomSessionTimeoutSelected.Should().BeTrue();

        vm.LogRetentionOptions.Select(o => o.Days).Should().Equal(0, 7, 30, 365);

        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");
        vm.IsAuthenticated.Should().BeTrue();
        vm.HandleSessionExpired();
        vm.IsAuthenticated.Should().BeFalse();
        vm.ActiveScreenId.Should().Be("SCR-003");
        vm.LoginNoticeMessage.Should().Contain("タイムアウト");
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}

