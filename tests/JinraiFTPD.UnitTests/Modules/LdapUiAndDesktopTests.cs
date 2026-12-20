// ============================================================================
// ファイル名 : LdapUiAndDesktopTests.cs
// 機能概要   : Phase 2 Step 5-3（Web UI / Desktop の jinrai.auth.ldap 専用設定フォーム・LDAP 疎通確認 UI）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [LdapUiAndDesktopTests]
/// Step 5-3 で追加した Web UI（<c>SCR-045</c> / <c>SCR-050</c>）および Desktop 管理 UI の
/// <c>jinrai.auth.ldap</c> 専用編集フォーム・疎通確認 API クライアント・ViewModel 状態遷移を検証します。
/// </summary>
public sealed class LdapUiAndDesktopTests
{
    /// <summary>
    /// [UT_LDAP_UI_001_WebUiIndexHtml_HasLdapHealthButtonDedicatedFormWarningsAndNoRegression]
    /// Web 管理 UI に LDAP 疎通確認ボタン・専用設定編集フォーム・警告メッセージ・<c>BindPassword</c> マスク制御・
    /// <c>GroupMapping</c> / <c>RequiredGroups</c> 変換ロジック・ヘルプ解説が含まれ、既存 Webhook / ClamAV / S3 UI にリグレッションがないことを検証します。
    /// </summary>
    [Fact]
    public void UT_LDAP_UI_001_WebUiIndexHtml_HasLdapHealthButtonDedicatedFormWarningsAndNoRegression()
    {
        string indexPath = FindRepoFile("src", "JinraiFTPD.Management.Api", "wwwroot", "index.html");
        File.Exists(indexPath).Should().BeTrue($"index.html must exist at {indexPath}");
        string html = File.ReadAllText(indexPath, Encoding.UTF8);

        // LDAP 疎通確認ボタンおよび API 呼び出し
        html.Should().Contain("/api/v1/modules/ldap/health");
        html.Should().Contain("btn-ldap-health-test");
        html.Should().Contain("ldap-health-result");
        html.Should().Contain("接続テスト (LDAP 疎通確認)");
        html.Should().Contain("async function testLdapHealth(");

        // 専用設定編集フォーム・3 セクション・警告文言・マスク/クリア
        html.Should().Contain("normalizedId === 'jinrai.auth.ldap'");
        html.Should().Contain("① 接続・TLS 設定");
        html.Should().Contain("② ディレクトリ検索・バインド設定");
        html.Should().Contain("③ グループ・権限マッピング");
        html.Should().Contain("平文 LDAP はパスワードが暗号化されません。LDAPS または StartTLS の利用を強く推奨します。");
        html.Should().Contain("サーバー証明書の検証が無効化されます。テスト環境以外での利用は非推奨です。");
        html.Should().Contain("BindPassword");
        html.Should().Contain("パスワードをクリア");
        html.Should().Contain("function formatLdapGroupMappingText(");
        html.Should().Contain("function parseLdapGroupMappingText(");
        html.Should().Contain("function parseLdapRequiredGroupsText(");
        html.Should().Contain("UserDnTemplate");
        html.Should().Contain("RequiredGroups");

        // ヘルプ画面更新および既存モジュール UI リグレッションなし
        html.Should().Contain("jinrai.auth.ldap");
        html.Should().Contain("normalizedId === 'jinrai.notifications.webhook'");
        html.Should().Contain("normalizedId === 'jinrai.security.clamav'");
        html.Should().Contain("normalizedId === 'jinrai.storage.s3'");
        html.Should().Contain("/api/v1/modules/clamav/health");
        html.Should().NotContain("SCR-045 モジュール");
        html.Should().NotContain("SCR-050 ヘルプ");
    }

    /// <summary>
    /// [UT_LDAP_UI_002_DesktopApiClient_GetLdapHealthAsync_DeserializesSuccessAndHandlesError]
    /// <see cref="ManagementApiClient.GetLdapHealthAsync"/> の成功応答デシリアライズおよび HTTP エラー応答処理を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_UI_002_DesktopApiClient_GetLdapHealthAsync_DeserializesSuccessAndHandlesError()
    {
        bool fail = false;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/api/v1/modules/ldap/health")
            {
                if (fail)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent("""{"error":"LDAP 疎通確認エラー"}""", Encoding.UTF8, "application/json"),
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"reachable":true,"securityMode":"StartTls","endpoint":"ldap.example.com:389","bindSucceeded":true,"baseDnChecked":true,"latencyMs":18,"message":"LDAP サーバーへの接続を確認しました。"}""",
                        Encoding.UTF8,
                        "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);

        DesktopLdapHealthResult? ok = await client.GetLdapHealthAsync();
        ok.Should().NotBeNull();
        ok!.Reachable.Should().BeTrue();
        ok.SecurityMode.Should().Be("StartTls");
        ok.Endpoint.Should().Be("ldap.example.com:389");
        ok.BindSucceeded.Should().BeTrue();
        ok.BaseDnChecked.Should().BeTrue();
        ok.LatencyMs.Should().Be(18);
        ok.Message.Should().Contain("確認しました");

        fail = true;
        DesktopLdapHealthResult? err = await client.GetLdapHealthAsync();
        err.Should().BeNull();
        client.LastErrorMessage.Should().Contain("LDAP 疎通確認エラー");
    }

    /// <summary>
    /// [UT_LDAP_UI_003_DesktopViewModel_TestLdapHealthAsync_TransitionsReachableUnreachableAndError]
    /// <see cref="MainWindowViewModel.TestLdapHealthAsync"/> の無効状態ガードおよび疎通成功・失敗・HTTP エラー状態遷移を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_UI_003_DesktopViewModel_TestLdapHealthAsync_TransitionsReachableUnreachableAndError()
    {
        int scenario = 0;
        string moduleState = "Disabled";

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/api/v1/modules")
            {
                string json = $$"""
                    [
                      {
                        "id": "jinrai.auth.ldap",
                        "name": "LDAP / Active Directory 認証",
                        "version": "1.2.0",
                        "category": "Auth",
                        "description": "LDAP auth",
                        "defaultEnabled": false,
                        "dependencies": [],
                        "state": "{{moduleState}}",
                        "errorMessage": null,
                        "settings": { "Host": "ldap.example.com", "Port": 636, "SecurityMode": "Ldaps" }
                      }
                    ]
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            if (req.RequestUri?.AbsolutePath == "/api/v1/modules/ldap/health")
            {
                if (scenario == 0)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"reachable":true,"securityMode":"Ldaps","endpoint":"ldap.example.com:636","bindSucceeded":true,"baseDnChecked":true,"latencyMs":12,"message":"OK"}""",
                            Encoding.UTF8,
                            "application/json"),
                    });
                }

                if (scenario == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"reachable":false,"securityMode":"Ldaps","endpoint":"ldap.example.com:636","bindSucceeded":false,"baseDnChecked":false,"latencyMs":300,"message":"接続拒否"}""",
                            Encoding.UTF8,
                            "application/json"),
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("""{"error":"LDAP ヘルスチェック失敗"}""", Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client) { EnableBackgroundHealthPolling = false };

        await vm.LoadModulesAsync();
        DesktopModuleRowItem disabledRow = vm.ModuleItems.Single();
        disabledRow.IsLdapAuthModule.Should().BeTrue();
        disabledRow.CanTestLdapHealth.Should().BeFalse();
        disabledRow.ShowLdapHealthHint.Should().BeTrue();

        moduleState = "Enabled";
        await vm.LoadModulesAsync();
        DesktopModuleRowItem enabledRow = vm.ModuleItems.Single();
        enabledRow.CanTestLdapHealth.Should().BeTrue();
        enabledRow.ShowLdapHealthHint.Should().BeFalse();

        await enabledRow.TestLdapHealthCommand!.ExecuteAsync(null);
        enabledRow.IsTestingLdapHealth.Should().BeFalse();
        enabledRow.HasLdapHealthResult.Should().BeTrue();
        enabledRow.IsLdapHealthSuccess.Should().BeTrue();
        enabledRow.LdapHealthResultMessage.Should().Contain("接続正常").And.Contain("Ldaps").And.Contain("12 ms");

        scenario = 1;
        await enabledRow.TestLdapHealthCommand!.ExecuteAsync(null);
        enabledRow.IsLdapHealthSuccess.Should().BeFalse();
        enabledRow.LdapHealthResultMessage.Should().Contain("接続失敗").And.Contain("接続拒否");

        scenario = 2;
        await enabledRow.TestLdapHealthCommand!.ExecuteAsync(null);
        enabledRow.IsLdapHealthSuccess.Should().BeFalse();
        enabledRow.LdapHealthResultMessage.Should().Contain("LDAP ヘルスチェック失敗");
    }

    /// <summary>
    /// [UT_LDAP_UI_004_DesktopModuleRowItem_LdapFormSecretPreserveClearGroupMappingRoundTripAndValidation]
    /// <see cref="DesktopModuleRowItem"/> の LDAP フォーム読込・警告フラグ・既定ポート切替・<c>BindPassword</c> マスク維持/クリア・
    /// <c>GroupMapping</c>（DN 内 <c>=</c> を含む <c>=&gt;</c> 形式）および <c>RequiredGroups</c> の往復変換と不正行検証を検証します。
    /// </summary>
    [Fact]
    public void UT_LDAP_UI_004_DesktopModuleRowItem_LdapFormSecretPreserveClearGroupMappingRoundTripAndValidation()
    {
        using JsonDocument settingsDoc = JsonDocument.Parse("""
            {
              "Host": "ldap.corp.local",
              "Port": 636,
              "SecurityMode": "Ldaps",
              "AllowUntrustedCertificate": false,
              "TimeoutSeconds": 15,
              "BaseDn": "dc=corp,dc=local",
              "BindDn": "cn=svc,dc=corp,dc=local",
              "BindPassword": "********",
              "UserDnTemplate": "",
              "UserSearchFilter": "(&(objectClass=person)(uid={username}))",
              "UserSearchScope": "Subtree",
              "SubjectIdAttribute": "entryUUID",
              "DisplayNameAttribute": "displayName",
              "GroupMemberOfAttribute": "memberOf",
              "GroupSearchBaseDn": "ou=groups,dc=corp,dc=local",
              "GroupSearchFilter": "(&(objectClass=groupOfNames)(member={userDn}))",
              "GroupNameAttribute": "cn",
              "GroupMapping": {
                "CN=FTP Admins,OU=Groups,DC=example,DC=com": "ftp-admins",
                "DevTeam": "developers"
              },
              "DefaultGroup": "ftp-users",
              "RequiredGroups": ["ftp-admins", "developers"],
              "DefaultUserLevel": "Normal",
              "DefaultHomeVirtualPath": "/home",
              "Priority": 220
            }
            """);

        var status = new DesktopModuleStatusItem(
            Id: "jinrai.auth.ldap",
            Name: "LDAP / Active Directory 認証",
            Version: "1.2.0",
            Category: "Auth",
            Description: "LDAP auth",
            DefaultEnabled: false,
            Dependencies: [],
            State: "Enabled",
            ErrorMessage: null,
            Settings: settingsDoc.RootElement.Clone(),
            ConfiguredEnabled: true,
            RestartRequired: false,
            ConfiguredSettings: settingsDoc.RootElement.Clone());

        var row = new DesktopModuleRowItem(status, canEdit: true);
        row.IsLdapAuthModule.Should().BeTrue();
        row.IsGenericConfigurableModule.Should().BeFalse();
        row.HasExistingLdapBindPassword.Should().BeTrue();
        row.CanTypeLdapBindPassword.Should().BeTrue();
        row.EditLdapBindPassword.Should().BeEmpty();
        row.ShowLdapPlainWarning.Should().BeFalse();
        row.ShowLdapUntrustedCertWarning.Should().BeFalse();
        row.EditLdapGroupMappingText.Should().Contain("CN=FTP Admins,OU=Groups,DC=example,DC=com => ftp-admins");
        row.EditLdapGroupMappingText.Should().Contain("DevTeam => developers");
        row.EditLdapRequiredGroupsText.Should().Contain("ftp-admins").And.Contain("developers");

        // 1) SecurityMode 切替時の警告フラグと既定ポート 636 <-> 389 補助切替（カスタムポートは上書きしない）
        row.EditLdapSecurityMode = "Plain";
        row.ShowLdapPlainWarning.Should().BeTrue();
        row.EditLdapPort.Should().Be("389");
        row.EditLdapPort = "1636";
        row.EditLdapSecurityMode = "Ldaps";
        row.EditLdapPort.Should().Be("1636");
        row.ShowLdapPlainWarning.Should().BeFalse();

        row.EditLdapAllowUntrustedCertificate = true;
        row.ShowLdapUntrustedCertWarning.Should().BeTrue();

        // 2) 未入力 + クリア OFF -> "********" 維持、GroupMapping と RequiredGroups の往復変換
        row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req1, out string? err1).Should().BeTrue();
        err1.Should().BeNull();
        req1!.Settings!["BindPassword"].Should().Be("********");
        var mapped = (Dictionary<string, string>)req1.Settings["GroupMapping"]!;
        mapped["CN=FTP Admins,OU=Groups,DC=example,DC=com"].Should().Be("ftp-admins");
        mapped["DevTeam"].Should().Be("developers");
        ((List<string>)req1.Settings["RequiredGroups"]!).Should().Equal("ftp-admins", "developers");

        // 3) クリア ON -> 入力不可になり "" を送信
        row.ClearLdapBindPassword = true;
        row.CanTypeLdapBindPassword.Should().BeFalse();
        row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req2, out string? err2).Should().BeTrue();
        err2.Should().BeNull();
        req2!.Settings!["BindPassword"].Should().Be(string.Empty);

        // 4) 新規パスワード入力 -> 入力値を送信
        row.ClearLdapBindPassword = false;
        row.EditLdapBindPassword = "NewBindPassword!99";
        row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req3, out string? err3).Should().BeTrue();
        err3.Should().BeNull();
        req3!.Settings!["BindPassword"].Should().Be("NewBindPassword!99");

        // 5) GroupMapping 不正行（'=>' 欠落）は日本語エラーで拒否
        row.EditLdapGroupMappingText = "CN=BrokenGroup=invalid";
        row.TryBuildUpdateRequest(out _, out string? mapErr).Should().BeFalse();
        mapErr.Should().Contain("=>");
    }

    private static string FindRepoFile(params string[] relativeParts)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.Combine(new[] { Directory.GetCurrentDirectory() }.Concat(relativeParts).ToArray());
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}

