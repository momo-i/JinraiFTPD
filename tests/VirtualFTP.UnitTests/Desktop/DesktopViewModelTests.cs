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

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}

