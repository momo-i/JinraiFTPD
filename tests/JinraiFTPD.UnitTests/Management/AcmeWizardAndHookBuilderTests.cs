// ============================================================================
// ファイル名 : AcmeWizardAndHookBuilderTests.cs
// 機能概要   : SCR-041 無料証明書取得4ステップウィザードの段階検証および外部フックスクリプト生成ビルダーを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [AcmeWizardAndHookBuilderTests] SCR-041 ウィザード遷移バリデーションと外部フックサンプルスクリプト生成ビルダーを検証します。
/// </summary>
public sealed class AcmeWizardAndHookBuilderTests
{
    /// <summary>
    /// [UT_ACME_WIZ_001_HookGenerator_GeneratesAllSixTemplatesProperly] 6種類すべてのサンプルスクリプトテンプレート（Tera Term 4ファイルおよびプレースホルダ出力含む）を検証します。
    /// </summary>
    [Fact]
    public void UT_ACME_WIZ_001_HookGenerator_GeneratesAllSixTemplatesProperly()
    {
        // 1. Windows DNS サーバー（PowerShell）
        AcmeHookScriptResult winDns = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.WindowsDns,
            new AcmeHookScriptOptions { DnsServer = "10.0.0.10", DnsZone = "example.jp" });
        winDns.ChallengeType.Should().Be("dns-01");
        winDns.Files.Select(f => f.FileName).Should().Equal("acme-create.ps1", "acme-cleanup.ps1");
        winDns.Files[0].Content.Should().Contain("Add-DnsServerResourceRecord");
        winDns.Files[0].Content.Should().Contain("JINRAI_ACME_DOMAIN");
        winDns.Files[0].Content.Should().Contain("JINRAI_ACME_VALUE");
        winDns.Files[1].Content.Should().Contain("Remove-DnsServerResourceRecord");

        // 2. BIND / Linux DNS (nsupdate PowerShell)
        AcmeHookScriptResult bind = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.BindNsupdate,
            new AcmeHookScriptOptions { DnsServer = "192.168.10.2", DnsZone = "corp.local", TsigKeyPath = @"D:\keys\k.key" });
        bind.ChallengeType.Should().Be("dns-01");
        bind.Files.Should().HaveCount(2);
        bind.Files[0].Content.Should().Contain("nsupdate").And.Contain("-k $TsigKeyPath").And.Contain("_acme-challenge.");
        bind.Files[1].Content.Should().Contain("update delete");

        // 3. HTTP-01 別 Web サーバ転送（SMB および scp 両方式）
        AcmeHookScriptResult httpSmb = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.HttpRemoteTransfer,
            new AcmeHookScriptOptions { HttpTransferMethod = "Smb", RemoteWebrootPath = @"\\web01\acme" });
        httpSmb.ChallengeType.Should().Be("http-01");
        httpSmb.Files.Should().HaveCount(2);
        httpSmb.Files[0].Content.Should().Contain(@".well-known\acme-challenge").And.Contain("JINRAI_ACME_TOKEN").And.Contain("JINRAI_ACME_VALUE");

        AcmeHookScriptResult httpScp = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.HttpRemoteTransfer,
            new AcmeHookScriptOptions { HttpTransferMethod = "Scp", RemoteWebrootPath = "deploy@web01:/var/www/html", ScpSshKeyPath = @"D:\keys\id_ed25519" });
        httpScp.ChallengeType.Should().Be("http-01");
        httpScp.Files[0].Content.Should().Contain("scp -i").And.Contain("/.well-known/acme-challenge/");

        // 4. HTTP-01 Tera Term マクロ（4ファイル構成・Tera Term 5 既定＋自動フォールバック・Password 認証時の生パスワード非埋め込み）
        AcmeHookScriptOptions defaultOpts = new();
        defaultOpts.TeraTermMacroExePath.Should().Be(@"C:\Program Files\teraterm5\ttpmacro.exe");

        AcmeHookScriptResult ttHttpKey = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermHttp01,
            new AcmeHookScriptOptions { TeraTermAuthMode = "KeyFile", TeraTermHost = "192.168.1.50", TeraTermRemoteWebrootPath = "/srv/www", TeraTermMacroExePath = @"D:\Tools\teraterm5\ttpmacro.exe" });
        ttHttpKey.ChallengeType.Should().Be("http-01");
        ttHttpKey.Files.Select(f => f.FileName).Should().Equal("acme-create.ps1", "acme-cleanup.ps1", "acme-create.ttl", "acme-cleanup.ttl");
        ttHttpKey.Files[0].Content.Should().Contain(@"D:\Tools\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files (x86)\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files (x86)\teraterm\ttpmacro.exe")
            .And.Contain("exit 1")
            .And.Contain("'/V'")
            .And.Contain("JINRAI_ACME_TOKEN");
        ttHttpKey.Files[1].Content.Should().Contain(@"C:\Program Files\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files (x86)\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files (x86)\teraterm\ttpmacro.exe")
            .And.Contain("exit 1");
        ttHttpKey.Files[2].Content.Should().Contain("/auth=publickey").And.Contain("/srv/www/.well-known/acme-challenge").And.NotContain("\\\"");
        ttHttpKey.Files[3].Content.Should().Contain("rm -f").And.NotContain("\\\"");

        AcmeHookScriptResult ttHttpPass = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermHttp01,
            new AcmeHookScriptOptions { TeraTermAuthMode = "Password", TeraTermHost = "192.168.1.50" });
        ttHttpPass.Files[0].Content.Should().Contain(@"C:\Program Files\teraterm5\ttpmacro.exe");
        ttHttpPass.Files[2].Content.Should().Contain(AcmeHookScriptGenerator.PasswordPlaceholder).And.NotContain("\\\"");
        ttHttpPass.Files[3].Content.Should().NotContain("\\\"");
        ttHttpPass.SecurityNotice.Should().Contain(AcmeHookScriptGenerator.PasswordPlaceholder);

        // 5. DNS-01 Tera Term マクロ（4ファイル構成・Tera Term 5 既定＋自動フォールバック・\" エスケープ廃止・Password 認証時の生パスワード非埋め込み）
        AcmeHookScriptResult ttDnsPass = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermDns01,
            new AcmeHookScriptOptions { TeraTermAuthMode = "Password", TeraTermHost = "dns01.local", TeraTermRemoteTsigKeyPath = "/etc/bind/tsig.key" });
        ttDnsPass.ChallengeType.Should().Be("dns-01");
        ttDnsPass.Files.Select(f => f.FileName).Should().Equal("acme-create.ps1", "acme-cleanup.ps1", "acme-create.ttl", "acme-cleanup.ttl");
        ttDnsPass.Files[0].Content.Should().Contain(@"C:\Program Files\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files (x86)\teraterm5\ttpmacro.exe")
            .And.Contain(@"C:\Program Files (x86)\teraterm\ttpmacro.exe")
            .And.Contain("exit 1")
            .And.Contain("'/V'");
        ttDnsPass.Files[1].Content.Should().Contain(@"C:\Program Files\teraterm5\ttpmacro.exe").And.Contain("exit 1");
        ttDnsPass.Files[2].Content.Should().Contain(AcmeHookScriptGenerator.PasswordPlaceholder)
            .And.Contain("dq = '\"'")
            .And.Contain("param2 dq param4 dq")
            .And.Contain("nsupdate -k '/etc/bind/tsig.key'")
            .And.Contain("_acme-challenge.")
            .And.NotContain("\\\"");
        ttDnsPass.Files[3].Content.Should().Contain("dq = '\"'")
            .And.Contain("param2 dq param4 dq")
            .And.Contain("update delete _acme-challenge.")
            .And.NotContain("\\\"");
        ttDnsPass.SecurityNotice.Should().Contain(AcmeHookScriptGenerator.PasswordPlaceholder);

        AcmeHookScriptResult ttDnsKey = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermDns01,
            new AcmeHookScriptOptions { TeraTermAuthMode = "KeyFile", TeraTermHost = "dns01.local" });
        ttDnsKey.Files[2].Content.Should().Contain("/auth=publickey").And.NotContain("\\\"");
        ttDnsKey.Files[3].Content.Should().Contain("/auth=publickey").And.NotContain("\\\"");

        // 6. 汎用カスタムテンプレート
        AcmeHookScriptResult generic = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.GenericCustom,
            new AcmeHookScriptOptions { GenericChallengeType = "http-01" });
        generic.ChallengeType.Should().Be("http-01");
        generic.Files.Should().HaveCount(2);
        generic.Files[0].Content.Should().Contain("JINRAI_ACME_DOMAIN")
            .And.Contain("JINRAI_ACME_TOKEN")
            .And.Contain("JINRAI_ACME_VALUE")
            .And.Contain("JINRAI_ACME_CHALLENGE_TYPE");
    }

    /// <summary>
    /// [UT_ACME_WIZ_002_BuildDeployPaths_NormalizesWindowsAndPosixDirectories] 配置先フォルダパスからの create/cleanup パス正規化と種別自動決定を検証します。
    /// </summary>
    [Fact]
    public void UT_ACME_WIZ_002_BuildDeployPaths_NormalizesWindowsAndPosixDirectories()
    {
        AcmeHookDeployPaths win = AcmeHookScriptGenerator.BuildDeployPaths(@"  C:\JinraiFTPD\scripts\  ", AcmeHookTemplateKind.TeraTermHttp01);
        win.CreateScriptPath.Should().Be(@"C:\JinraiFTPD\scripts\acme-create.ps1");
        win.CleanupScriptPath.Should().Be(@"C:\JinraiFTPD\scripts\acme-cleanup.ps1");
        win.ChallengeType.Should().Be("http-01");

        AcmeHookDeployPaths posix = AcmeHookScriptGenerator.BuildDeployPaths("/opt/jinrai/hooks/", AcmeHookTemplateKind.TeraTermDns01);
        posix.CreateScriptPath.Should().Be("/opt/jinrai/hooks/acme-create.ps1");
        posix.CleanupScriptPath.Should().Be("/opt/jinrai/hooks/acme-cleanup.ps1");
        posix.ChallengeType.Should().Be("dns-01");

        AcmeHookDeployPaths fallback = AcmeHookScriptGenerator.BuildDeployPaths("   ", AcmeHookTemplateKind.WindowsDns);
        fallback.CreateScriptPath.Should().Be(@"C:\JinraiFTPD\scripts\acme-create.ps1");
        fallback.CleanupScriptPath.Should().Be(@"C:\JinraiFTPD\scripts\acme-cleanup.ps1");
        fallback.ChallengeType.Should().Be("dns-01");
    }

    /// <summary>
    /// [UT_ACME_WIZ_003_DesktopWizard_ValidatesStepTransitionsAndAppliesBuilderPaths] Desktop ViewModel のウィザードステップ検証・ワイルドカード制限・配置先自動セットを検証します。
    /// </summary>
    [Fact]
    public void UT_ACME_WIZ_003_DesktopWizard_ValidatesStepTransitionsAndAppliesBuilderPaths()
    {
        var api = new ManagementApiClient(new HttpClient { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(api);

        // 初期状態は Step 1
        vm.AcmeWizardStep.Should().Be(1);
        vm.IsAcmeWizardStep1.Should().BeTrue();
        vm.GeneratedAcmeHookFiles.Should().HaveCount(2);
        vm.HookTeraTermMacroExePath.Should().Be(@"C:\Program Files\teraterm5\ttpmacro.exe");

        // Step 1: メール・ドメイン未入力時は次へ進めないこと
        vm.AcmeWizardNextCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(1);
        vm.HasAcmeWizardStepError.Should().BeTrue();

        // ZeroSSL 選択時に EAB 未入力だと Step 1 でブロックされること
        vm.AcmeProvider = "ZeroSSL";
        vm.AcmeEmail = "admin@example.com";
        vm.AcmeDomainsText = "*.example.com";
        vm.AcmeWizardNextCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(1);
        vm.AcmeWizardStepError.Should().Contain("EAB");

        // Let's Encrypt ステージング + 有効入力で Step 1 -> Step 2 へ遷移
        vm.AcmeProvider = "LetsEncryptStaging";
        vm.AcmeWizardNextCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(2);
        vm.HasAcmeWizardStepError.Should().BeFalse();

        // Step 2: ワイルドカードドメイン + Http01BuiltIn はブロックされること
        vm.SelectAcmeChallengeCommand.Execute("Http01BuiltIn");
        vm.AcmeWizardNextCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(2);
        vm.AcmeWizardStepError.Should().Contain("ワイルドカード");

        // ExternalHook を選択して Step 2 -> Step 3 へ遷移
        vm.SelectAcmeChallengeCommand.Execute("ExternalHook");
        vm.AcmeWizardNextCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(3);
        vm.IsAcmeWizardStep3.Should().BeTrue();

        // Step 3: モード B（生成ビルダー）で Tera Term DNS-01（4ファイル）を選び、配置パスを自動セット
        vm.SetAcmeHookModeCommand.Execute("Builder");
        vm.IsAcmeHookBuilderMode.Should().BeTrue();
        vm.AcmeHookSelectedTemplate = AcmeHookTemplateKind.TeraTermDns01;
        vm.HookTeraTermAuthMode = "Password";
        vm.GeneratedAcmeHookFiles.Should().HaveCount(4);
        vm.AcmeHookSecurityNotice.Should().Contain(AcmeHookScriptGenerator.PasswordPlaceholder);

        vm.AcmeHookDeployDirectory = @"D:\Scripts\Acme";
        vm.ApplyHookDeployPathsCommand.Execute(null);
        vm.AcmeHookCreateScriptPath.Should().Be(@"D:\Scripts\Acme\acme-create.ps1");
        vm.AcmeHookCleanupScriptPath.Should().Be(@"D:\Scripts\Acme\acme-cleanup.ps1");
        vm.AcmeHookChallengeType.Should().Be("dns-01");

        // Step 3 -> Step 4 へ遷移し、サマリーが構築されていること
        vm.AcmeWizardNextCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(4);
        vm.IsAcmeWizardStep4.Should().BeTrue();
        vm.AcmeWizardSummaryText.Should().Contain("LetsEncryptStaging").And.Contain("*.example.com").And.Contain(@"D:\Scripts\Acme\acme-create.ps1");

        // 「戻る」で Step 3 へ戻れること
        vm.AcmeWizardPrevCommand.Execute(null);
        vm.AcmeWizardStep.Should().Be(3);
    }

    /// <summary>
    /// [UT_ACME_WIZ_004_Ps1Templates_ArePureAsciiAndSavedWithUtf8Bom] 全6テンプレートの .ps1 出力が非 ASCII 文字を含まないこと、および .ps1 保存時のみ UTF-8 BOM が付与されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_WIZ_004_Ps1Templates_ArePureAsciiAndSavedWithUtf8Bom()
    {
        (string TemplateKind, AcmeHookScriptOptions Options)[] cases =
        [
            (AcmeHookTemplateKind.WindowsDns, new AcmeHookScriptOptions()),
            (AcmeHookTemplateKind.BindNsupdate, new AcmeHookScriptOptions()),
            (AcmeHookTemplateKind.HttpRemoteTransfer, new AcmeHookScriptOptions { HttpTransferMethod = "Smb" }),
            (AcmeHookTemplateKind.HttpRemoteTransfer, new AcmeHookScriptOptions { HttpTransferMethod = "Scp" }),
            (AcmeHookTemplateKind.TeraTermHttp01, new AcmeHookScriptOptions { TeraTermAuthMode = "KeyFile" }),
            (AcmeHookTemplateKind.TeraTermHttp01, new AcmeHookScriptOptions { TeraTermAuthMode = "KeyFile", TeraTermPasswordFilePath = @"C:\JinraiFTPD\scripts\passwd.dat" }),
            (AcmeHookTemplateKind.TeraTermHttp01, new AcmeHookScriptOptions { TeraTermAuthMode = "Password" }),
            (AcmeHookTemplateKind.TeraTermHttp01, new AcmeHookScriptOptions { TeraTermAuthMode = "Password", TeraTermPasswordFilePath = @"C:\JinraiFTPD\scripts\passwd.dat" }),
            (AcmeHookTemplateKind.TeraTermDns01, new AcmeHookScriptOptions { TeraTermAuthMode = "KeyFile" }),
            (AcmeHookTemplateKind.TeraTermDns01, new AcmeHookScriptOptions { TeraTermAuthMode = "KeyFile", TeraTermPasswordFilePath = @"C:\JinraiFTPD\scripts\passwd.dat" }),
            (AcmeHookTemplateKind.TeraTermDns01, new AcmeHookScriptOptions { TeraTermAuthMode = "Password" }),
            (AcmeHookTemplateKind.TeraTermDns01, new AcmeHookScriptOptions { TeraTermAuthMode = "Password", TeraTermPasswordFilePath = @"C:\JinraiFTPD\scripts\passwd.dat" }),
            (AcmeHookTemplateKind.GenericCustom, new AcmeHookScriptOptions { GenericChallengeType = "dns-01" }),
            (AcmeHookTemplateKind.GenericCustom, new AcmeHookScriptOptions { GenericChallengeType = "http-01" }),
        ];

        foreach ((string templateKind, AcmeHookScriptOptions opts) in cases)
        {
            AcmeHookScriptResult res = AcmeHookScriptGenerator.Generate(templateKind, opts);
            foreach (AcmeHookGeneratedFile file in res.Files)
            {
                if (file.FileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                {
                    file.Content.Should().Match(
                        s => s.All(c => c <= 0x7F),
                        $"{templateKind}/{file.FileName} must be pure ASCII for Windows PowerShell 5.1 safety");

                    using var ms = new MemoryStream();
                    await AcmeHookScriptGenerator.WriteScriptFileAsync(ms, file.FileName, file.Content);
                    byte[] written = ms.ToArray();
                    written.Length.Should().BeGreaterThan(3);
                    written[0].Should().Be(0xEF);
                    written[1].Should().Be(0xBB);
                    written[2].Should().Be(0xBF);
                }
                else if (file.FileName.EndsWith(".ttl", StringComparison.OrdinalIgnoreCase))
                {
                    using var ms = new MemoryStream();
                    await AcmeHookScriptGenerator.WriteScriptFileAsync(ms, file.FileName, file.Content);
                    byte[] written = ms.ToArray();
                    written.Should().NotBeEmpty();
                    bool hasBom = written.Length >= 3 && written[0] == 0xEF && written[1] == 0xBB && written[2] == 0xBF;
                    hasBom.Should().BeFalse(".ttl macro files should remain UTF-8 without BOM");
                }
            }
        }
    }

    /// <summary>
    /// [UT_ACME_WIZ_005_Bind9ZoneFormat_SingleAndMultiRecord_FormatsFqdnCorrectly] BIND9 ゾーンファイル形式変換（末尾ドット付与/重複防止・複数レコード・dig コマンド生成・Desktop ViewModel 反映）を検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_WIZ_005_Bind9ZoneFormat_SingleAndMultiRecord_FormatsFqdnCorrectly()
    {
        // 1. 単一レコード: 末尾ドットなし -> 自動付与、末尾ドットあり -> 重複防止
        TlsCertificateHelper.FormatBind9TxtRecordLine("_acme-challenge.example.com", "AbCdEf123456")
            .Should().Be("_acme-challenge.example.com. 60 IN TXT \"AbCdEf123456\"");

        TlsCertificateHelper.FormatBind9TxtRecordLine("  _acme-challenge.example.com.  ", "  TokenXYZ  ")
            .Should().Be("_acme-challenge.example.com. 60 IN TXT \"TokenXYZ\"");

        // 2. 複数レコード（ワイルドカード + ルートドメイン等）
        string multiBlock = TlsCertificateHelper.FormatBind9TxtZoneBlock(
        [
            ("_acme-challenge.example.com", "val-root"),
            ("_acme-challenge.example.com.", "val-wildcard"),
            ("_acme-challenge.ftp.example.com", "val-ftp"),
        ]);
        multiBlock.Should().Be(
            "_acme-challenge.example.com. 60 IN TXT \"val-root\"\n" +
            "_acme-challenge.example.com. 60 IN TXT \"val-wildcard\"\n" +
            "_acme-challenge.ftp.example.com. 60 IN TXT \"val-ftp\"");

        // 3. dig 確認コマンド（重複レコード名は 1 回のみ出力）
        string digCmd = TlsCertificateHelper.FormatDigVerifyCommand(
        [
            "_acme-challenge.example.com",
            "_acme-challenge.example.com.",
            "_acme-challenge.ftp.example.com",
        ]);
        digCmd.Should().Be(
            "dig +short TXT _acme-challenge.example.com\n" +
            "dig +short TXT _acme-challenge.ftp.example.com");

        // 4. Desktop ViewModel の待機パネル更新および BIND9 コピーコマンド検証
        var api = new ManagementApiClient(new HttpClient { BaseAddress = new Uri("https://127.0.0.1:8443") });
        string? copied = null;
        var vm = new MainWindowViewModel(api)
        {
            CopyToClipboardAsync = text =>
            {
                copied = text;
                return Task.CompletedTask;
            },
        };

        vm.UpdatePendingDnsChallenges(
            Guid.NewGuid(),
            [
                new DesktopPendingDnsChallenge("example.com", "_acme-challenge.example.com", "txt-1"),
                new DesktopPendingDnsChallenge("*.example.com", "_acme-challenge.example.com.", "txt-2"),
            ]);

        vm.HasPendingDnsChallenges.Should().BeTrue();
        vm.PendingDnsBind9ZoneText.Should().Be(
            "_acme-challenge.example.com. 60 IN TXT \"txt-1\"\n" +
            "_acme-challenge.example.com. 60 IN TXT \"txt-2\"");
        vm.PendingDnsDigVerifyCommand.Should().Be("dig +short TXT _acme-challenge.example.com");

        await vm.CopyPendingDnsBind9Async();
        copied.Should().Be(vm.PendingDnsBind9ZoneText);
        vm.CertStatusFeedback.Should().Contain("BIND9");
    }

    /// <summary>
    /// [UT_ACME_WIZ_006_ZeroSslExperimentalWarning_TogglesWithProviderAndChoiceSelection]
    /// Desktop ViewModel で CA プロバイダを ZeroSSL へ切り替えた際に実験的・動作保証なし警告表示フラグ（ShowZeroSslExperimentalWarning）が true になり、
    /// Let's Encrypt 等へ戻すと false になること、およびドロップダウン用表示選択肢と API 識別子が双方向同期することを検証します。
    /// </summary>
    [Fact]
    public void UT_ACME_WIZ_006_ZeroSslExperimentalWarning_TogglesWithProviderAndChoiceSelection()
    {
        var api = new ManagementApiClient(new HttpClient { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(api);

        // 初期値（LetsEncrypt）では非表示
        vm.AcmeProvider.Should().Be("LetsEncrypt");
        vm.IsAcmeZeroSsl.Should().BeFalse();
        vm.ShowZeroSslExperimentalWarning.Should().BeFalse();
        vm.SelectedAcmeProviderChoice.Value.Should().Be("LetsEncrypt");

        // ZeroSSL へ切り替え（ドラフト復元・コード変更同等） -> 警告表示 true
        vm.AcmeProvider = "ZeroSSL";
        vm.IsAcmeZeroSsl.Should().BeTrue();
        vm.ShowZeroSslExperimentalWarning.Should().BeTrue();
        vm.SelectedAcmeProviderChoice.Value.Should().Be("ZeroSSL");
        vm.SelectedAcmeProviderChoice.DisplayName.Should().Contain("実験的").And.Contain("動作保証なし");

        // Let's Encrypt へ戻す -> 警告表示 false
        vm.AcmeProvider = "LetsEncrypt";
        vm.IsAcmeZeroSsl.Should().BeFalse();
        vm.ShowZeroSslExperimentalWarning.Should().BeFalse();

        // ComboBox 選択オブジェクト経由で ZeroSSL を選択 -> 内部識別子維持のまま警告表示 true
        AcmeProviderChoice zeroSslChoice = vm.AcmeProviderChoices.Single(c => c.Value == "ZeroSSL");
        AcmeProviderChoice stagingChoice = vm.AcmeProviderChoices.Single(c => c.Value == "LetsEncryptStaging");

        vm.SelectedAcmeProviderChoice = zeroSslChoice;
        vm.AcmeProvider.Should().Be("ZeroSSL");
        vm.ShowZeroSslExperimentalWarning.Should().BeTrue();

        vm.SelectedAcmeProviderChoice = stagingChoice;
        vm.AcmeProvider.Should().Be("LetsEncryptStaging");
        vm.ShowZeroSslExperimentalWarning.Should().BeFalse();
    }

    /// <summary>
    /// [UT_ACME_WIZ_007_TeraTermPassphraseFile_GeneratesGetPasswordAndSafelyAppendsPasswd]
    /// Tera Term v5 スクリプトビルダーにおいて、秘密鍵認証およびパスワード認証で passwdfile 指定時のみ getpassword と /passwd= 連結を出力し、
    /// 空欄時は getpassword を出力しないこと、また単一引用符エスケープおよび Desktop ViewModel ライブ更新を検証します。
    /// </summary>
    [Fact]
    public void UT_ACME_WIZ_007_TeraTermPassphraseFile_GeneratesGetPasswordAndSafelyAppendsPasswd()
    {
        const string passFilePath = @"C:\JinraiFTPD\scripts\passwd.dat";

        // 1) 秘密鍵認証 + passwdfile 指定時（HTTP-01 / DNS-01 双方）
        foreach (string tpl in new[] { AcmeHookTemplateKind.TeraTermHttp01, AcmeHookTemplateKind.TeraTermDns01 })
        {
            AcmeHookScriptResult res = AcmeHookScriptGenerator.Generate(
                tpl,
                new AcmeHookScriptOptions
                {
                    TeraTermHost = "10.0.0.20",
                    TeraTermPort = 2222,
                    TeraTermUsername = "acme-bot",
                    TeraTermAuthMode = "KeyFile",
                    TeraTermKeyFilePath = @"C:\JinraiFTPD\keys\id_ed25519",
                    TeraTermPasswordFilePath = passFilePath,
                });

            foreach (string macroFile in new[] { "acme-create.ttl", "acme-cleanup.ttl" })
            {
                string ttl = res.Files.Single(f => f.FileName == macroFile).Content;
                ttl.Should().Contain($"passwdfile = '{passFilePath}'");
                ttl.Should().Contain($"getpassword passwdfile '{AcmeHookScriptGenerator.DefaultTeraTermKeyPassEntryName}' keypass");
                ttl.Should().Contain("/ssh /2 /auth=publickey /user=acme-bot /keyfile=\"C:\\JinraiFTPD\\keys\\id_ed25519\" /passwd=");
                ttl.Should().Contain("strconcat conn '\"'");
                ttl.Should().Contain("strconcat conn keypass");
                ttl.Should().Contain("connect conn");
                ttl.Should().NotContain("\\\"");
                ttl.Should().NotContain(AcmeHookScriptGenerator.PasswordPlaceholder);
            }

            // .ps1 ラッパーは純粋 ASCII で /V 引数が引用符保護されていること
            string ps1 = res.Files.Single(f => f.FileName == "acme-create.ps1").Content;
            ps1.Should().Contain("\"`\"$TtlPath`\"\"")
                .And.Match(s => s.All(c => c <= 0x7F));
        }

        // 2) シングルクォートを含むパスでも TTL 文字列エスケープ ('#39') が行われること
        AcmeHookScriptResult quotedPath = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermDns01,
            new AcmeHookScriptOptions
            {
                TeraTermAuthMode = "KeyFile",
                TeraTermPasswordFilePath = @"C:\Users\O'Neil\passwd.dat",
            });
        quotedPath.Files.Single(f => f.FileName == "acme-create.ttl").Content
            .Should().Contain(@"passwdfile = 'C:\Users\O'#39'Neil\passwd.dat'");

        // 3) 秘密鍵認証 + passwdfile 空欄時は getpassword および /passwd= を出力しないこと
        AcmeHookScriptResult emptyPassFile = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermDns01,
            new AcmeHookScriptOptions
            {
                TeraTermAuthMode = "KeyFile",
                TeraTermPasswordFilePath = "   ",
            });
        foreach (string macroFile in new[] { "acme-create.ttl", "acme-cleanup.ttl" })
        {
            string ttl = emptyPassFile.Files.Single(f => f.FileName == macroFile).Content;
            ttl.Should().Contain("/auth=publickey");
            ttl.Should().NotContain("passwdfile");
            ttl.Should().NotContain("getpassword");
            ttl.Should().NotContain("/passwd=");
        }

        // 4) Password 認証 + passwdfile 指定時は getpassword ('jinraiftpd_ssh_pass') を出力し、空欄時は既存プレースホルダを維持すること
        AcmeHookScriptResult passWithFile = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermHttp01,
            new AcmeHookScriptOptions
            {
                TeraTermAuthMode = "Password",
                TeraTermPasswordFilePath = passFilePath,
            });
        string passWithFileTtl = passWithFile.Files.Single(f => f.FileName == "acme-create.ttl").Content;
        passWithFileTtl.Should().Contain($"passwdfile = '{passFilePath}'")
            .And.Contain($"getpassword passwdfile '{AcmeHookScriptGenerator.DefaultTeraTermPasswordEntryName}' keypass")
            .And.Contain("/auth=password")
            .And.Contain("strconcat conn keypass")
            .And.NotContain(AcmeHookScriptGenerator.PasswordPlaceholder);

        AcmeHookScriptResult passWithoutFile = AcmeHookScriptGenerator.Generate(
            AcmeHookTemplateKind.TeraTermHttp01,
            new AcmeHookScriptOptions
            {
                TeraTermAuthMode = "Password",
                TeraTermPasswordFilePath = string.Empty,
            });
        passWithoutFile.Files.Single(f => f.FileName == "acme-create.ttl").Content
            .Should().Contain(AcmeHookScriptGenerator.PasswordPlaceholder)
            .And.NotContain("getpassword");

        // 5) Desktop ViewModel 連携: HookTeraTermPasswordFilePath 変更時に生成スクリプトが即時更新されること
        var api = new ManagementApiClient(new HttpClient { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(api)
        {
            AcmeHookSelectedTemplate = AcmeHookTemplateKind.TeraTermDns01,
            HookTeraTermAuthMode = "KeyFile",
        };
        vm.HookTeraTermPasswordFileLabel.Should().Contain("パスフレーズ保存ファイル");
        vm.GeneratedAcmeHookFiles.Single(f => f.FileName == "acme-create.ttl").Content
            .Should().NotContain("getpassword");

        vm.HookTeraTermPasswordFilePath = passFilePath;
        vm.GeneratedAcmeHookFiles.Single(f => f.FileName == "acme-create.ttl").Content
            .Should().Contain($"passwdfile = '{passFilePath}'")
            .And.Contain("getpassword passwdfile 'jinraiftpd_ssh_key' keypass");
    }
}

