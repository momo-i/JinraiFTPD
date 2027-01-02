// ============================================================================
// ファイル名 : ReleasePackagingTests.cs
// 機能概要   : GitHub Actions / Inno Setup / nFPM / systemd リリース基盤設定および改行コード規約の検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2027-01-02
// ============================================================================

using System.Text.RegularExpressions;
using FluentAssertions;
using JinraiFTPD.Core;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [ReleasePackagingTests] リリース自動化基盤ファイル（Windows / Linux / GitHub Actions）の構成および CRLF/LF 改行コード規約を検証します。
/// </summary>
public sealed class ReleasePackagingTests
{
    /// <summary>
    /// [UT_REL_001_LinuxScriptsAndSystemdUnit_UseStrictLfWithoutCr]
    /// Linux 実行対象（<c>*.sh</c>・<c>*.service</c>）が CR を一切含まない厳密な LF 改行であることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_001_LinuxScriptsAndSystemdUnit_UseStrictLfWithoutCr()
    {
        string repoRoot = FindRepoRoot();
        string[] lfFiles =
        [
            "packaging/jinraiftpd.service",
            "packaging/scripts/postinstall.sh",
            "packaging/scripts/preremove.sh",
            "scripts/publish.sh",
        ];

        foreach (string relPath in lfFiles)
        {
            string fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(fullPath).Should().BeTrue($"{relPath} が存在する必要があります");
            byte[] bytes = File.ReadAllBytes(fullPath);
            bytes.Should().NotContain((byte)'\r', $"{relPath} は Linux 実行互換性のため厳密に LF とし CR を含めてはいけません");
            bytes.Should().Contain((byte)'\n', $"{relPath} には LF 改行が含まれている必要があります");
        }
    }

    /// <summary>
    /// [UT_REL_002_WindowsAndWorkflowFiles_UseStrictCrLfWithoutBareLf]
    /// 通常テキストおよび Windows/YAML リリース設定ファイルが CRLF 統一され単独 LF を含まないことを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_002_WindowsAndWorkflowFiles_UseStrictCrLfWithoutBareLf()
    {
        string repoRoot = FindRepoRoot();
        string[] crlfFiles =
        [
            ".gitattributes",
            ".editorconfig",
            "Directory.Build.props",
            "scripts/publish.ps1",
            "installer/jinraiftpd.iss",
            "packaging/nfpm.yaml",
            "packaging/THIRD-PARTY-DOCS-NOTICES.txt",
            "docs/requirements.txt",
            "mkdocs.yml",
            "mkdocs.offline.yml",
            ".github/workflows/docs.yml",
            ".github/workflows/release.yml",
            "rust/jinraiftpd-engine/build.rs",
            "src/JinraiFTPD.Core/AppVersionInfo.cs",
            "src/JinraiFTPD.Desktop/JinraiFTPD.Desktop.csproj",
            "src/JinraiFTPD.Host/JinraiFTPD.Host.csproj",
            "src/JinraiFTPD.Management.Api/JinraiFTPD.Management.Api.csproj",
        ];

        foreach (string relPath in crlfFiles)
        {
            string fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(fullPath).Should().BeTrue($"{relPath} が存在する必要があります");
            byte[] bytes = File.ReadAllBytes(fullPath);
            AssertStrictCrLf(bytes, relPath);
        }

        string gitAttributes = File.ReadAllText(Path.Combine(repoRoot, ".gitattributes"));
        gitAttributes.Should().Contain("*.sh text eol=lf");
        gitAttributes.Should().Contain("*.service text eol=lf");
        gitAttributes.Should().Contain("*.iss text eol=crlf");
        gitAttributes.Should().Contain("*.bmp binary");
    }

    /// <summary>
    /// [UT_REL_003_InstallerNfpmAndWorkflow_ContainRequiredReleaseSettings]
    /// Inno Setup・nFPM・systemd・GitHub Actions ワークフロー・publish.ps1 に必須の設定項目が含まれることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_003_InstallerNfpmAndWorkflow_ContainRequiredReleaseSettings()
    {
        string repoRoot = FindRepoRoot();

        string versionFilePath = Path.Combine(repoRoot, "VERSION");
        File.Exists(versionFilePath).Should().BeTrue("リポジトリルートに VERSION ファイルが存在する必要があります");
        string expectedVersion = File.ReadAllText(versionFilePath);
        Regex.IsMatch(expectedVersion, @"^\d+\.\d+\.\d+$")
            .Should().BeTrue("VERSION ファイルは余分な空白や改行を含まない x.y.z 形式である必要があります");
        AppVersionInfo.Current.Should().Be(expectedVersion);

        string directoryBuildProps = File.ReadAllText(Path.Combine(repoRoot, "Directory.Build.props"));
        directoryBuildProps.Should().Contain("VERSION");
        directoryBuildProps.Should().Contain("ReadAllText");
        directoryBuildProps.Should().Contain("<IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>");

        string hostCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Host", "JinraiFTPD.Host.csproj"));
        hostCsproj.Should().NotContain("<Version>");

        string desktopCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Desktop", "JinraiFTPD.Desktop.csproj"));
        desktopCsproj.Should().NotContain("<Version>");

        string publishPs1 = File.ReadAllText(Path.Combine(repoRoot, "scripts", "publish.ps1"));
        publishPs1.Should().Contain("[string]$Version = \"\"");
        publishPs1.Should().Contain("Join-Path $RepoRoot \"VERSION\"");
        publishPs1.Should().Contain("[switch]$SingleFile");
        publishPs1.Should().Contain("-p:Version=$Version");
        publishPs1.Should().Contain("-p:PublishSingleFile=true");
        publishPs1.IndexOf("cargo build --release", StringComparison.Ordinal)
            .Should().BeLessThan(publishPs1.IndexOf("dotnet test", StringComparison.Ordinal));

        string publishSh = File.ReadAllText(Path.Combine(repoRoot, "scripts", "publish.sh"));
        publishSh.Should().Contain("VERSION=\"\"");
        publishSh.Should().Contain("VERSION_FILE=\"$REPO_ROOT/VERSION\"");
        publishSh.IndexOf("cargo build --release", StringComparison.Ordinal)
            .Should().BeLessThan(publishSh.IndexOf("dotnet test", StringComparison.Ordinal));

        string cargoToml = File.ReadAllText(Path.Combine(repoRoot, "rust", "jinraiftpd-engine", "Cargo.toml"));
        cargoToml.Should().Contain($"version = \"{expectedVersion}\"");

        string iss = File.ReadAllText(Path.Combine(repoRoot, "installer", "jinraiftpd.iss"));
        iss.Should().Contain("#define VersionFile FileOpen(\"..\\VERSION\")");
        iss.Should().Contain("#define AppVersion Trim(FileRead(VersionFile))");
        iss.Should().NotContain("#define AppVersion \"0.");
        iss.Should().Contain("WizardImageFile=assets\\wizard-banner.bmp");
        iss.Should().Contain("WizardSmallImageFile=assets\\wizard-small.bmp");
        iss.Should().Contain("WizardImageStretch=yes");
        iss.Should().Contain("IsExistingInstall");
        iss.Should().NotContain("Result := ExistingServerConfigFound");
        iss.Should().Contain("GetInstalledVersion");
        iss.Should().Contain("CompareInstallVersions");
        iss.Should().Contain("StrToVersion");
        iss.Should().Contain("ComparePackedVersion");
        iss.Should().Contain("InitializeSetup");
        iss.Should().Contain("VER_CMP_DOWNGRADE");
        iss.Should().Contain("ダウングレードはできません");
        iss.Should().Contain("再インストール(&R)");
        iss.Should().Contain("&Reinstall");
        iss.Should().Contain("HasExistingService");
        iss.Should().Contain("HasExistingFirewall");
        iss.Should().Contain("HasExistingShortcut");
        iss.Should().Contain("AreAllApplicableTasksExisting");
        iss.Should().Contain("wpSelectTasks");
        iss.Should().Contain("ItemEnabled");
        iss.Should().Contain("wpReady");
        iss.Should().Contain("更新(&U)");
        iss.Should().Contain("ShouldRestartExistingService");
        iss.Should().Contain("ServiceWasRunningBeforeInstall");
        iss.Should().Contain("ShouldShowOpenWebUi");
        iss.Should().Contain("CurPageChanged");
        iss.Should().Contain("DefaultDirName={autopf}\\JinraiFTPD");
        iss.Should().Contain("PrivilegesRequired=admin");
        iss.Should().Contain("OutputBaseFilename=JinraiFTPD-Setup-v{#AppVersion}");
        iss.Should().Contain("CloseApplications=yes");
        iss.Should().Contain("CloseApplicationsFilter=*.exe");
        iss.Should().Contain("PrepareToInstall");
        iss.Should().Contain("CurUninstallStepChanged");
        iss.Should().Contain("usUninstall");
        iss.Should().Contain("usPostUninstall");
        iss.Should().Contain("not UninstallSilent");
        iss.Should().Contain("ExpandConstant('{commonappdata}\\JinraiFTPD\\data')");
        iss.Should().Contain("CachedUninstallDataDir := ResolveExistingDataDirectory;");
        iss.Should().Contain("DirExists(DataDir)");
        iss.Should().Contain("MsgBox(Msg, mbConfirmation, MB_YESNO) = IDYES");
        iss.Should().Contain("ShellExec('open', 'explorer.exe', '\"' + DataDir + '\"', '', SW_SHOWNORMAL, ewNoWait, ErrorCode)");
        iss.Should().Contain("StopAndTerminateJinraiProcesses");
        iss.Should().Contain("KillResidualProcess('JinraiFTPD.Host.exe')");
        iss.Should().Contain("KillResidualProcess('jinraiftpd-engine.exe')");
        iss.Should().Contain("KillResidualProcess('JinraiFTPD.Desktop.exe')");
        iss.Should().Contain("service install --start-mode auto --data-dir \"\"{code:GetDataDir}\"\" --log-dir \"\"{code:GetLogDir}\"\"");
        iss.Should().Contain("service install --start-mode manual --data-dir \"\"{code:GetDataDir}\"\" --log-dir \"\"{code:GetLogDir}\"\"");
        iss.Should().Contain("service start");
        iss.Should().Contain("service uninstall");
        iss.Should().Contain("uninsneveruninstall");
        iss.Should().Contain("Name: \"{code:GetDataDir}\"; Flags: uninsneveruninstall");
        iss.Should().Contain("Name: \"{code:GetLogDir}\"; Flags: uninsneveruninstall");
        iss.Should().Contain("CreateInputQueryPage");
        iss.Should().Contain("ShouldSkipPage");
        iss.Should().Contain("NextButtonClick");
        iss.Should().Contain("IsTcpPortInUse");
        iss.Should().Contain("TcpListener");
        iss.Should().Contain("service\\autostart");
        iss.Should().Contain("setup --non-interactive");
        iss.Should().Contain("GetWebUiUrl");
        iss.Should().Contain("postinstall skipifsilent runhidden runascurrentuser waituntilterminated");
        iss.Should().Contain("postinstall skipifsilent runhidden nowait runasoriginaluser");
        iss.Should().Contain("postinstall nowait skipifsilent unchecked");
        iss.Should().Contain("server-config.json");
        iss.Should().Contain("CachedIsWindowsFirewallAvailable");
        iss.Should().Contain("CachedExternalFirewallName");
        iss.Should().Contain("DetectExternalFirewallProduct");
        iss.Should().Contain("IsJinraiServiceRunning('MpsSvc')");
        iss.Should().Contain(@"root\SecurityCenter2");
        iss.Should().Contain("SELECT displayName, productState FROM FirewallProduct");
        iss.Should().Contain("IsWindowsFirewallAvailable");
        iss.Should().Contain("ShouldConfigureFirewall");
        iss.Should().Contain("LoadPortsFromServerConfig");
        iss.Should().Contain("UpdateReadyMemo");
        iss.Should().Contain("[ファイアウォール設定に関する注意]");
        iss.Should().Contain("[Firewall Configuration Notice]");

        string postinstall = File.ReadAllText(Path.Combine(repoRoot, "packaging", "scripts", "postinstall.sh"));
        postinstall.Should().Contain("useradd -r -M -g jinraiftpd -d /var/lib/jinraiftpd -s /usr/sbin/nologin jinraiftpd");
        postinstall.Should().Contain("--home /var/lib/jinraiftpd");
        postinstall.Should().Contain("/var/cache/jinraiftpd");
        postinstall.Should().Contain("/etc/jinraiftpd/server-config.json");
        postinstall.Should().Contain("sudo /opt/jinraiftpd/JinraiFTPD.Host setup");
        postinstall.Should().Contain("systemctl try-restart jinraiftpd.service");

        string service = File.ReadAllText(Path.Combine(repoRoot, "packaging", "jinraiftpd.service"));
        service.Should().Contain("Type=notify");
        service.Should().Contain("User=jinraiftpd");
        service.Should().Contain("CacheDirectory=jinraiftpd");
        service.Should().Contain("StateDirectory=jinraiftpd");
        service.Should().Contain("LogsDirectory=jinraiftpd");
        service.Should().Contain("Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR=/var/cache/jinraiftpd");
        service.Should().Contain("ExecStart=/opt/jinraiftpd/JinraiFTPD.Host run --data-dir /var/lib/jinraiftpd --log-dir /var/log/jinraiftpd");
        service.Should().Contain("StandardOutput=null");
        service.Should().Contain("StandardError=journal");
        service.Should().Contain("AmbientCapabilities=CAP_NET_BIND_SERVICE");
        service.Should().Contain("ProtectSystem=strict");
        service.Should().Contain("ReadWritePaths=/var/lib/jinraiftpd /var/log/jinraiftpd /var/cache/jinraiftpd /run/jinraiftpd /srv/ftp_mounts");
        service.Should().Contain("Restart=always");

        string nfpm = File.ReadAllText(Path.Combine(repoRoot, "packaging", "nfpm.yaml"));
        nfpm.Should().Contain("name: jinraiftpd");
        nfpm.Should().Contain("version: \"${APP_VERSION}\"");
        nfpm.Should().Contain("postinstall: ./packaging/scripts/postinstall.sh");
        nfpm.Should().Contain("preremove: ./packaging/scripts/preremove.sh");
        nfpm.Should().Contain("compression: xz");

        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release.yml"));
        workflow.Should().Contain("quality-check:");
        workflow.Should().Contain("test:");
        workflow.Should().Contain("prepare-release:");
        workflow.Should().Contain("build-and-package:");
        workflow.Should().Contain("verify-release:");
        workflow.Should().Contain("publish-release:");
        workflow.Should().Contain("pull_request:");
        workflow.Should().Contain("- \"release/*\"");
        workflow.Should().Contain("- \"dev/*\"");
        workflow.Should().Contain("format('{0}-sha-{1}', github.workflow, github.sha)");
        workflow.Should().Contain("format('{0}-pr-{1}', github.workflow, github.event.pull_request.number)");
        workflow.Should().Contain("format('{0}-dispatch-{1}', github.workflow, github.run_id)");
        workflow.Should().Contain("cancel-in-progress: ${{ startsWith(github.ref, 'refs/tags/') || github.event_name == 'pull_request' }}");
        workflow.Should().Contain("needs: quality-check");
        workflow.Should().Contain("needs: test");
        workflow.Should().Contain("needs: [test, prepare-release]");
        workflow.Should().Contain("needs: [prepare-release, build-and-package, build-docs]");
        workflow.Should().Contain("needs: [prepare-release, verify-release]");
        workflow.Should().Contain("windows-latest");
        workflow.Should().Contain("ubuntu-latest");
        workflow.Should().NotContain("macos-");
        workflow.Should().Contain("dotnet build JinraiFTPD.slnx -c Release --no-restore -warnaserror");
        workflow.Should().Contain("cargo fmt --manifest-path rust/jinraiftpd-engine/Cargo.toml --check");
        workflow.Should().Contain("cargo clippy --manifest-path rust/jinraiftpd-engine/Cargo.toml --all-targets -- -D warnings");
        workflow.Should().Contain("--vulnerable --include-transitive");
        workflow.Should().Contain("taiki-e/install-action@cargo-audit");
        workflow.Should().NotContain("taiki-e/install-action@nfpm");
        workflow.Should().Contain("https://repo.goreleaser.com/apt/");
        workflow.Should().Contain("sudo apt-get install -y musl-tools nfpm");
        workflow.Should().NotContain("NFPM_VERSION=");
        workflow.Should().Contain("cargo audit");
        workflow.Should().Contain("x86_64-unknown-linux-musl");
        workflow.Should().Contain("dpkg-deb -I");
        workflow.Should().Contain("rpm -qip");
        workflow.Should().Contain("sed -nE 's/^version = \"([^\"]+)\".*/\\1/p' rust/jinraiftpd-engine/Cargo.toml | head -n 1 | tr -d '[:space:]'");
        workflow.Should().Contain("dpkg-deb -f \"$DEB_FILE\" Version | tr -d '[:space:]'");
        workflow.Should().Contain("rpm -qp --qf '%{VERSION}' \"$RPM_FILE\" | tr -d '[:space:]'");
        workflow.Should().Contain("sha256sum -c SHA256SUMS.txt");
        workflow.Should().Contain("# environment: production-release");
        workflow.Should().Contain("actions/checkout@v7");
        workflow.Should().Contain("actions/setup-dotnet@v6");
        workflow.Should().Contain("actions/setup-python@v7");
        workflow.Should().NotContain("actions/checkout@v6");
        workflow.Should().NotContain("actions/setup-dotnet@v5");
        workflow.Should().NotContain("actions/setup-python@v5");
        workflow.Should().NotContain("actions/upload-artifact");
        workflow.Should().NotContain("actions/download-artifact");
        workflow.Should().Contain("gh release create");
        workflow.Should().Contain("--draft");
        workflow.Should().Contain("gh release upload");
        workflow.Should().Contain("--clobber");
        workflow.Should().Contain("gh release download");
        workflow.Should().Contain("gh release edit");
        workflow.Should().Contain("--draft=false");
        workflow.Should().Contain("releases/generate-notes");
        workflow.Should().Contain("--notes-file");
        workflow.Should().Contain("GH_TOKEN");
        workflow.Should().Contain("--repo \"${{ github.repository }}\"");
        workflow.Should().Contain("--prerelease");
        workflow.Should().NotContain("softprops/action-gh-release");
        workflow.Should().NotContain("actions/checkout@v4");
        workflow.Should().NotContain("actions/setup-dotnet@v4");
        workflow.Should().NotContain("continue-on-error: true");
        workflow.Should().Contain("$PSNativeCommandUseErrorActionPreference = $true");
        workflow.Should().Contain("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }");
        workflow.IndexOf("cargo build --release", StringComparison.Ordinal)
            .Should().BeLessThan(workflow.IndexOf("dotnet test", StringComparison.Ordinal));
        workflow.Should().Contain("Get-Content -LiteralPath \"VERSION\"");
        workflow.Should().Contain("tr -d '[:space:]' < VERSION");
        workflow.Should().Contain("SHA256SUMS.txt");

        string buildRs = File.ReadAllText(Path.Combine(repoRoot, "rust", "jinraiftpd-engine", "build.rs"));
        int vendoredIdx = buildRs.IndexOf("protoc_bin_vendored::protoc_bin_path()", StringComparison.Ordinal);
        int nugetIdx = buildRs.IndexOf("find_nuget_protoc()", StringComparison.Ordinal);
        vendoredIdx.Should().BeGreaterThan(0);
        nugetIdx.Should().BeGreaterThan(vendoredIdx, "protoc_bin_vendored を NuGet キャッシュより優先する必要があります");
        buildRs.Should().Contain("cfg!(windows)");
        buildRs.Should().Contain("cfg!(target_os = \"linux\")");

        Assert24BitBmp(Path.Combine(repoRoot, "installer", "assets", "wizard-banner.bmp"), expectedWidth: 328, expectedHeight: 628);
        Assert24BitBmp(Path.Combine(repoRoot, "installer", "assets", "wizard-small.bmp"), expectedWidth: 110, expectedHeight: 110);

        string readme = File.ReadAllText(Path.Combine(repoRoot, "README.md"));
        readme.Should().Contain(expectedVersion);
        readme.Should().Contain(@"C:\ProgramData\JinraiFTPD\data");
        readme.Should().Contain("sudo /opt/jinraiftpd/JinraiFTPD.Host setup");

        string readmeEn = File.ReadAllText(Path.Combine(repoRoot, "README_en.md"));
        readmeEn.Should().Contain(expectedVersion);
    }

    /// <summary>
    /// [UT_REL_004_Workflow_UsesDraftReleaseWithoutActionsArtifacts]
    /// <c>.github/workflows/release.yml</c> が Actions Artifact ストレージに依存せず、Draft Release 直アップロード／検証／公開フローを備えていることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_004_Workflow_UsesDraftReleaseWithoutActionsArtifacts()
    {
        string repoRoot = FindRepoRoot();
        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release.yml"));

        // Actions Artifact の完全撤廃
        workflow.Should().NotContain("actions/upload-artifact");
        workflow.Should().NotContain("actions/download-artifact");

        // prepare-release ジョブの冪等性・出力・誤上書き防止・古いドラフト掃除
        workflow.Should().Contain("prepare-release:");
        workflow.Should().Contain("release_tag: ${{ steps.prepare.outputs.release_tag }}");
        workflow.Should().Contain("draft-verify-${{ github.run_id }}");
        workflow.Should().Contain("already published (not a draft)");
        workflow.Should().Contain("Deleting old draft verification release");

        // 必要ジョブすべての contents: write 権限と Draft Release 受け渡し・リトライ
        Regex.Matches(workflow, @"contents:\s*write").Count.Should().BeGreaterThanOrEqualTo(4);
        workflow.Should().Contain("needs.prepare-release.outputs.release_tag");
        workflow.Should().Contain("maxAttempts = 3");
        workflow.Should().Contain("max_attempts=3");
        workflow.Should().Contain("Upload Windows artifacts to Draft Release");
        workflow.Should().Contain("Upload Linux artifacts to Draft Release");
        workflow.Should().Contain("Download Windows and Linux artifacts from Draft Release");
        workflow.Should().Contain("Upload SHA256SUMS.txt to Draft Release");

        // publish-release ジョブの公開前アセット確認・generate-notes API・正式公開
        workflow.Should().Contain("Verify attached assets and publish Draft Release");
        workflow.Should().Contain("--json isDraft,assets");
        workflow.Should().Contain("releases/generate-notes");
        workflow.Should().Contain("--draft=false");
        workflow.Should().Contain("--latest");
    }

    /// <summary>
    /// [UT_REL_005_Installer_HandlesLanguageDataDirAndLinkedFinishCheckboxes]
    /// <c>installer/jinraiftpd.iss</c> が UTF-8(BOM なし)と厳密 CRLF を維持しつつ、
    /// 更新時の言語引き継ぎ（<c>UsePreviousLanguage=yes</c>）、新規時の <c>DataDirectory</c> 指定ページと更新時スキップ・バリデーション・永続化、
    /// および完了画面での「サービスを開始する」「Web UI を起動する」チェックボックス連動・起動待機・非昇格ブラウザ起動を備えていることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_005_Installer_HandlesLanguageDataDirAndLinkedFinishCheckboxes()
    {
        string repoRoot = FindRepoRoot();
        string issPath = Path.Combine(repoRoot, "installer", "jinraiftpd.iss");
        byte[] bytes = File.ReadAllBytes(issPath);
        bool hasUtf8Bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        hasUtf8Bom.Should().BeFalse("installer/jinraiftpd.iss は既存の UTF-8(BOM なし)規約を維持する必要があります");
        AssertStrictCrLf(bytes, "installer/jinraiftpd.iss");

        string iss = File.ReadAllText(issPath);

        // 1) 更新・再インストール時の言語選択スキップ
        iss.Should().Contain("UsePreviousLanguage=yes");
        iss.Should().Contain("ShowLanguageDialog=auto");

        // 2) 新規時のデータ配置場所 (DataDirectory) 指定ページ・復元・バリデーション・永続化・アンインストール参照
        iss.Should().Contain("CreateInputDirPage(");
        iss.Should().Contain("wpSelectDir,");
        iss.Should().Contain("ResolveExistingDataDirectory");
        iss.Should().Contain("ExtractCliOptionPath");
        iss.Should().Contain("TryReadDataDirFromAppSettings");
        iss.Should().Contain("ValidateDataDirectoryPath");
        iss.Should().Contain("{param:DATADIR|}");
        iss.Should().Contain("Root: HKLM; Subkey: \"SOFTWARE\\JinraiFTPD\"; ValueType: string; ValueName: \"DataDirectory\"; ValueData: \"{code:GetDataDir}\"");
        iss.Should().Contain("Root: HKLM; Subkey: \"SOFTWARE\\JinraiFTPD\"; ValueType: string; ValueName: \"LogDirectory\"; ValueData: \"{code:GetLogDir}\"");
        iss.Should().Contain("if (DataDirPage <> nil) and (PageID = DataDirPage.ID) and IsExistingInstall then");
        iss.Should().Contain("DataDirMemo := 'Data directory:'");
        iss.Should().Contain("DataDirMemo := 'データフォルダ:'");
        iss.Should().Contain("function InitializeUninstall(): Boolean;");
        iss.Should().Contain("CachedUninstallDataDir := ResolveExistingDataDirectory;");
        iss.Should().Contain("japanese.DataDirPageTitle=データフォルダの選択");
        iss.Should().Contain("english.DataDirPageTitle=Select Data Directory");
        iss.Should().Contain("japanese.DataDirPageSubtitle=");
        iss.Should().Contain("english.DataDirPageSubtitle=");
        iss.Should().Contain("japanese.DataDirPageDesc=");
        iss.Should().Contain("english.DataDirPageDesc=");
        iss.Should().Contain("japanese.DataDirLabel=");
        iss.Should().Contain("english.DataDirLabel=");
        iss.Should().Contain("japanese.DataDirErrEmpty=");
        iss.Should().Contain("english.DataDirErrEmpty=");
        iss.Should().Contain("japanese.DataDirErrInvalid=");
        iss.Should().Contain("english.DataDirErrInvalid=");
        iss.Should().Contain("japanese.DataDirErrDriveRoot=");
        iss.Should().Contain("english.DataDirErrDriveRoot=");
        iss.Should().Contain("japanese.DataDirErrConflictApp=");
        iss.Should().Contain("english.DataDirErrConflictApp=");
        iss.Should().Contain("japanese.DataDirErrSystemDir=");
        iss.Should().Contain("english.DataDirErrSystemDir=");

        // 3) 完了画面の「サービスを開始する」＆「Web UI を起動する」連動・待機・権限分離・サイレント維持
        iss.Should().Contain("japanese.StartServiceDesc=JinraiFTPD サービスを開始する");
        iss.Should().Contain("english.StartServiceDesc=Start JinraiFTPD Service");
        iss.Should().Contain("japanese.LaunchWebUiDesc=Web UI を起動する");
        iss.Should().Contain("english.LaunchWebUiDesc=Launch Web UI");
        iss.Should().Contain("function ShouldStartServiceSilently: Boolean;");
        iss.Should().Contain("skipifnotsilent");
        iss.Should().Contain("OnFinishRunListClickCheck");
        iss.Should().Contain("WizardForm.RunList.OnClickCheck := @OnFinishRunListClickCheck;");
        iss.Should().Contain("SyncFinishRunListCheckStates");
        iss.Should().Contain("WizardForm.RunList.ItemEnabled[LaunchWebUiRunIndex] := False;");
        iss.Should().Contain("WizardForm.RunList.ItemEnabled[LaunchWebUiRunIndex] := True;");
        iss.Should().Contain("GetSafeStartServicePsArgs");
        iss.Should().Contain("GetWaitAndOpenWebUiPsArgs");
        iss.Should().Contain("15000");
        iss.Should().Contain("500");
        iss.Should().Contain("ResolveEffectiveManagementPort");

        string[] lines = iss.Split(["\r\n"], StringSplitOptions.None);
        int startIdx = Array.FindIndex(lines, l => l.Contains("Description: \"{cm:StartServiceDesc}\"", StringComparison.Ordinal));
        int webUiIdx = Array.FindIndex(lines, l => l.Contains("Description: \"{cm:LaunchWebUiDesc}\"", StringComparison.Ordinal));
        int desktopIdx = Array.FindIndex(lines, l => l.Contains("Description: \"{cm:LaunchDesktopDesc}\"", StringComparison.Ordinal));

        startIdx.Should().BeGreaterThanOrEqualTo(0);
        webUiIdx.Should().BeGreaterThan(startIdx, "「Web UI を起動する」は「サービスを開始する」の直後に配置する必要があります");
        desktopIdx.Should().BeGreaterThan(webUiIdx);

        lines[startIdx].Should().Contain("runascurrentuser");
        lines[startIdx].Should().Contain("waituntilterminated");
        lines[startIdx].Should().Contain("skipifsilent");
        lines[startIdx].Should().NotContain("unchecked");

        lines[webUiIdx].Should().Contain("runasoriginaluser");
        lines[webUiIdx].Should().NotContain("runascurrentuser");
        lines[webUiIdx].Should().Contain("skipifsilent");
        lines[webUiIdx].Should().NotContain("unchecked");

        lines[desktopIdx].Should().NotContain("runascurrentuser");
        lines[desktopIdx].Should().Contain("unchecked");
    }

    /// <summary>
    /// [UT_REL_006_EmbeddedWebRootPackaging_RemovesExternalWwwRootAndCleansLegacyDir]
    /// <c>wwwroot</c> が外部依存なしの <c>EmbeddedResource</c> へ統一され、配布パッケージ・インストーラー・CI から
    /// 外部 <c>wwwroot</c> フォルダ同梱が廃止されるとともに旧バージョン残存フォルダ掃除と混入防止チェックが定義されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_006_EmbeddedWebRootPackaging_RemovesExternalWwwRootAndCleansLegacyDir()
    {
        string repoRoot = FindRepoRoot();

        string apiCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Management.Api", "JinraiFTPD.Management.Api.csproj"));
        apiCsproj.Should().Contain("<StaticWebAssetsEnabled>false</StaticWebAssetsEnabled>");
        apiCsproj.Should().Contain("<Content Remove=\"wwwroot\\**\" />");
        apiCsproj.Should().Contain("<EmbeddedResource Include=\"wwwroot\\**\" LogicalName=\"wwwroot/%(RecursiveDir)%(Filename)%(Extension)\" />");
        apiCsproj.Should().NotContain("Microsoft.Extensions.FileProviders.Embedded");
        apiCsproj.Should().NotContain("GenerateEmbeddedFilesManifest");

        string hostCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Host", "JinraiFTPD.Host.csproj"));
        hostCsproj.Should().NotContain("wwwroot");

        string iss = File.ReadAllText(Path.Combine(repoRoot, "installer", "jinraiftpd.iss"));
        iss.Should().NotContain("{#ServerSourceDir}\\wwwroot\\*");
        iss.Should().Contain("[InstallDelete]");
        iss.Should().Contain("Type: filesandordirs; Name: \"{app}\\wwwroot\\*\"; Components: server");
        iss.Should().Contain("Type: filesandordirs; Name: \"{app}\\wwwroot\"; Components: server");
        iss.Should().Contain("Type: dirifempty; Name: \"{app}\\wwwroot\"; Components: server");
        iss.Should().Contain("procedure RemoveLegacyWwwRootDir;");
        iss.Should().Contain("DelTree(WwwRootDir, True, True, True);");
        iss.Should().Contain("RemoveDir(WwwRootDir);");
        iss.Should().Contain("rmdir /S /Q");
        iss.Should().Contain("procedure CurStepChanged(CurStep: TSetupStep);");
        iss.Should().Contain("if (CurStep = ssInstall) or (CurStep = ssPostInstall) then");

        string publishPs1 = File.ReadAllText(Path.Combine(repoRoot, "scripts", "publish.ps1"));
        publishPs1.Should().NotContain("$WwwRootSrc");
        publishPs1.Should().NotContain("Copy-Item -Recurse -Force (Join-Path $WwwRootSrc");
        publishPs1.Should().Contain("Unexpected external wwwroot directory found");

        string publishSh = File.ReadAllText(Path.Combine(repoRoot, "scripts", "publish.sh"));
        publishSh.Should().NotContain("WWWROOT_SRC=");
        publishSh.Should().NotContain("cp -r \"$WWWROOT_SRC");
        publishSh.Should().Contain("Unexpected external wwwroot directory found");

        string nfpm = File.ReadAllText(Path.Combine(repoRoot, "packaging", "nfpm.yaml"));
        nfpm.Should().NotContain("/opt/jinraiftpd/wwwroot");
        nfpm.Should().NotContain("artifacts/linux-stage/wwwroot");

        string postinstall = File.ReadAllText(Path.Combine(repoRoot, "packaging", "scripts", "postinstall.sh"));
        postinstall.Should().Contain("if [ -d /opt/jinraiftpd/wwwroot ]; then");
        postinstall.Should().Contain("rm -rf /opt/jinraiftpd/wwwroot");

        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release.yml"));
        workflow.Should().NotContain("cp -r src/JinraiFTPD.Management.Api/wwwroot");
        workflow.Should().Contain("Unexpected external wwwroot directory found in artifacts/linux-stage/wwwroot.");
        workflow.Should().Contain("LINUX_TAR_LIST=\"$(tar -tzf \"$LINUX_TAR\")\"");
        workflow.Should().Contain("DEB_LIST=\"$(dpkg-deb -c \"$DEB_FILE\")\"");
        workflow.Should().Contain("RPM_LIST=\"$(rpm -qlp \"$RPM_FILE\")\"");
        workflow.Should().Contain("grep -Eq '^(\\./)?wwwroot(/|$)' <<< \"$LINUX_TAR_LIST\"");
        workflow.Should().Contain("grep -Eq '/opt/jinraiftpd/wwwroot(/|$)' <<< \"$DEB_LIST\"");
        workflow.Should().Contain("grep -Eq '^/opt/jinraiftpd/wwwroot(/|$)' <<< \"$RPM_LIST\"");
    }

    /// <summary>
    /// [UT_REL_007_SecurityPolicyAndReadmeDisclaimer_AreCurrentAndProperlyPositioned]
    /// <c>SECURITY.md</c> の日英サポート対象テーブルが <c>VERSION</c> の <c>Major.Minor.x</c> をサポート対象として記載していること、
    /// および <c>README.md</c> / <c>README_en.md</c> の免責事項が上部 Note 直下かつ主要セクション前に重複なく配置されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_007_SecurityPolicyAndReadmeDisclaimer_AreCurrentAndProperlyPositioned()
    {
        string repoRoot = FindRepoRoot();
        string versionText = File.ReadAllText(Path.Combine(repoRoot, "VERSION")).Trim();
        Match verMatch = Regex.Match(versionText, @"^(\d+)\.(\d+)\.\d+");
        verMatch.Success.Should().BeTrue($"VERSION ファイルの形式が不正です: '{versionText}'");
        string supportedBranch = $"{verMatch.Groups[1].Value}.{verMatch.Groups[2].Value}.x";
        string escapedBranch = Regex.Escape(supportedBranch);
        var supportedRowPattern = new Regex(
            $@"^\|\s*`{escapedBranch}`[^|\r\n]*\|\s*:white_check_mark:",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        string securityPath = Path.Combine(repoRoot, "SECURITY.md");
        string security = File.ReadAllText(securityPath);
        int enHeadingIdx = security.IndexOf("## English", StringComparison.Ordinal);
        enHeadingIdx.Should().BeGreaterThan(0, "SECURITY.md に '## English' セクションが必要です");
        string securityJa = security[..enHeadingIdx];
        string securityEn = security[enHeadingIdx..];

        supportedRowPattern.IsMatch(securityJa)
            .Should().BeTrue($"SECURITY.md の日本語サポート対象テーブルに `{supportedBranch}` の :white_check_mark: 行が必要です");
        supportedRowPattern.IsMatch(securityEn)
            .Should().BeTrue($"SECURITY.md の英語サポート対象テーブルに `{supportedBranch}` の :white_check_mark: 行が必要です");

        string readmePath = Path.Combine(repoRoot, "README.md");
        string readme = File.ReadAllText(readmePath);
        int jaNoteIdx = readme.IndexOf("> [!NOTE]", StringComparison.Ordinal);
        int jaDisclaimerIdx = readme.IndexOf("免責事項", StringComparison.Ordinal);
        int jaArchIdx = readme.IndexOf("## アーキテクチャ概要", StringComparison.Ordinal);
        jaNoteIdx.Should().BeGreaterThanOrEqualTo(0);
        jaDisclaimerIdx.Should().BeGreaterThan(jaNoteIdx, "README.md の免責事項は上部 Note の直後へ配置する必要があります");
        jaArchIdx.Should().BeGreaterThan(jaDisclaimerIdx, "README.md の免責事項は主要セクションより前に配置する必要があります");
        Regex.Matches(readme, "免責事項", RegexOptions.CultureInvariant).Count
            .Should().Be(1, "README.md の免責事項が重複してはいけません");

        string readmeEnPath = Path.Combine(repoRoot, "README_en.md");
        string readmeEn = File.ReadAllText(readmeEnPath);
        int enNoteIdx = readmeEn.IndexOf("> [!NOTE]", StringComparison.Ordinal);
        int enDisclaimerIdx = readmeEn.IndexOf("Disclaimer", StringComparison.Ordinal);
        int enArchIdx = readmeEn.IndexOf("## Architecture Overview", StringComparison.Ordinal);
        enNoteIdx.Should().BeGreaterThanOrEqualTo(0);
        enDisclaimerIdx.Should().BeGreaterThan(enNoteIdx, "README_en.md の Disclaimer は上部 Note の直後へ配置する必要があります");
        enArchIdx.Should().BeGreaterThan(enDisclaimerIdx, "README_en.md の Disclaimer は主要セクションより前に配置する必要があります");
        Regex.Matches(readmeEn, "Disclaimer", RegexOptions.CultureInvariant).Count
            .Should().Be(1, "README_en.md の Disclaimer が重複してはいけません");

        AssertStrictCrLf(File.ReadAllBytes(securityPath), "SECURITY.md");
        AssertStrictCrLf(File.ReadAllBytes(readmePath), "README.md");
        AssertStrictCrLf(File.ReadAllBytes(readmeEnPath), "README_en.md");
    }

    /// <summary>
    /// [UT_REL_008_OssLicenseComplianceAssetsPackagingAndCiGatesAreConfigured]
    /// OSS ライセンス管理資産（<c>THIRD-PARTY-NOTICES.md</c>・<c>deny.toml</c>・<c>oss-license-check.ps1</c>）、
    /// <c>Cargo.toml</c> の MIT 表記、全配布パッケージ同梱設定、および GitHub Actions のライセンスゲート・CycloneDX SBOM 設定を検証します。
    /// </summary>
    [Fact]
    public void UT_REL_008_OssLicenseComplianceAssetsPackagingAndCiGatesAreConfigured()
    {
        string repoRoot = FindRepoRoot();

        string noticesPath = Path.Combine(repoRoot, "THIRD-PARTY-NOTICES.md");
        string denyPath = Path.Combine(repoRoot, "rust", "jinraiftpd-engine", "deny.toml");
        string checkScriptPath = Path.Combine(repoRoot, "scripts", "oss-license-check.ps1");
        File.Exists(noticesPath).Should().BeTrue();
        File.Exists(denyPath).Should().BeTrue();
        File.Exists(checkScriptPath).Should().BeTrue();

        AssertStrictCrLf(File.ReadAllBytes(noticesPath), "THIRD-PARTY-NOTICES.md");
        AssertStrictCrLf(File.ReadAllBytes(denyPath), "rust/jinraiftpd-engine/deny.toml");
        AssertStrictCrLf(File.ReadAllBytes(checkScriptPath), "scripts/oss-license-check.ps1");

        string cargoToml = File.ReadAllText(Path.Combine(repoRoot, "rust", "jinraiftpd-engine", "Cargo.toml"));
        cargoToml.Should().Contain("license = \"MIT\"");
        cargoToml.Should().NotContain("license = \"Proprietary\"");

        string denyToml = File.ReadAllText(denyPath);
        denyToml.Should().Contain("[licenses]");
        denyToml.Should().Contain("version = 2");
        denyToml.Should().Contain("\"MIT\"");
        denyToml.Should().Contain("\"Apache-2.0\"");
        denyToml.Should().Contain("\"BSD-3-Clause\"");
        denyToml.Should().Contain("\"ISC\"");

        string iss = File.ReadAllText(Path.Combine(repoRoot, "installer", "jinraiftpd.iss"));
        iss.Should().Contain("Source: \"..\\LICENSE.txt\"; DestDir: \"{app}\"; Flags: ignoreversion");
        iss.Should().Contain("Source: \"..\\THIRD-PARTY-NOTICES.md\"; DestDir: \"{app}\"; Flags: ignoreversion");

        string publishPs1 = File.ReadAllText(Path.Combine(repoRoot, "scripts", "publish.ps1"));
        publishPs1.Should().Contain("LICENSE.txt");
        publishPs1.Should().Contain("THIRD-PARTY-NOTICES.md");

        string publishSh = File.ReadAllText(Path.Combine(repoRoot, "scripts", "publish.sh"));
        publishSh.Should().Contain("LICENSE.txt");
        publishSh.Should().Contain("THIRD-PARTY-NOTICES.md");

        string nfpm = File.ReadAllText(Path.Combine(repoRoot, "packaging", "nfpm.yaml"));
        nfpm.Should().Contain("/usr/share/doc/jinraiftpd/LICENSE.txt");
        nfpm.Should().Contain("/usr/share/doc/jinraiftpd/THIRD-PARTY-NOTICES.md");

        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release.yml"));
        workflow.Should().Contain("taiki-e/install-action@cargo-deny");
        workflow.Should().Contain("cargo deny --manifest-path rust/jinraiftpd-engine/Cargo.toml check licenses");
        workflow.Should().Contain("scripts/oss-license-check.ps1 -Mode check");
        workflow.Should().Contain("anchore/sbom-action@v0");
        workflow.Should().Contain("upload-artifact: false");
        workflow.Should().Contain("upload-release-assets: false");
        workflow.Should().Contain("cyclonedx-json");
        workflow.Should().Contain("JinraiFTPD-v${VER}-sbom.cdx.json");
        workflow.Should().Contain("CycloneDX");
        workflow.Should().Contain("THIRD-PARTY-NOTICES.md");
        workflow.Should().Contain("ZIP_LIST=\"$(unzip -Z1 \"$z\")\"");
        workflow.Should().Contain("grep -Eq '^THIRD-PARTY-NOTICES\\.md$' <<< \"$ZIP_LIST\"");
        Regex.IsMatch(workflow, @"\|\s*grep\s+-[A-Za-z]*q\b", RegexOptions.CultureInvariant)
            .Should().BeFalse("release.yml では pipefail 下の SIGPIPE 誤検知を防ぐため `| grep -q` / `| grep -Eq` を使用せずヒアストリングで検査する必要があります");
    }

    /// <summary>
    /// [UT_REL_009_ChangelogAndWorkflowReleaseNotesExtraction_AreConfiguredAndUpToDate]
    /// <c>CHANGELOG.md</c> に現行 <c>VERSION</c> の見出しと本文・過去リリース履歴・比較リンクが存在し、
    /// <c>.github/workflows/release.yml</c> にリリースノート自動抽出と <c>generate-notes</c> フォールバックが組み込まれていることを検証します。
    /// </summary>
    [Fact]
    public void UT_REL_009_ChangelogAndWorkflowReleaseNotesExtraction_AreConfiguredAndUpToDate()
    {
        string repoRoot = FindRepoRoot();
        string expectedVersion = File.ReadAllText(Path.Combine(repoRoot, "VERSION")).Trim();
        string changelogPath = Path.Combine(repoRoot, "CHANGELOG.md");
        File.Exists(changelogPath).Should().BeTrue("リポジトリルートに CHANGELOG.md が存在する必要があります");
        AssertStrictCrLf(File.ReadAllBytes(changelogPath), "CHANGELOG.md");

        string changelog = File.ReadAllText(changelogPath);
        string[] lines = changelog.Split(["\r\n"], StringSplitOptions.None);
        int headingIndex = Array.FindIndex(
            lines,
            line => Regex.IsMatch(line, $@"^## \[{Regex.Escape(expectedVersion)}\] - \d{{4}}-\d{{2}}-\d{{2}}$", RegexOptions.CultureInvariant));
        headingIndex.Should().BeGreaterThanOrEqualTo(
            0,
            $"CHANGELOG.md に現行バージョン見出し '## [{expectedVersion}] - YYYY-MM-DD' が存在する必要があります");

        var bodyLines = new List<string>();
        for (int i = headingIndex + 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith("## [", StringComparison.Ordinal)
                || Regex.IsMatch(line, @"^\[[0-9A-Za-z._-]+\]:\s+https?://", RegexOptions.CultureInvariant))
            {
                break;
            }

            if (!string.IsNullOrWhiteSpace(line))
            {
                bodyLines.Add(line);
            }
        }

        bodyLines.Should().NotBeEmpty($"CHANGELOG.md の [{expectedVersion}] セクションにリリースノート本文が必要です");

        foreach (string pastVer in new[] { "1.0.0", "1.1.0", "1.2.0", "1.2.1", "1.3.0", "1.3.1" })
        {
            changelog.Should().Contain($"## [{pastVer}] - ");
            changelog.Should().Contain($"[{pastVer}]: https://github.com/momo-i/JinraiFTPD/");
        }

        changelog.Should().Contain($"[{expectedVersion}]: https://github.com/momo-i/JinraiFTPD/compare/");

        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release.yml"));
        workflow.Should().Contain("fetch-depth: 0");
        workflow.Should().Contain("CHANGELOG.md");
        workflow.Should().Contain("**Full Changelog**:");
        workflow.Should().Contain("--notes-file release-notes.md");
        workflow.Should().Contain("releases/generate-notes");
    }

    /// <summary>
    /// [Assert24BitBmp] 指定パスの BMP 画像が存在し、24-bit 非圧縮 DIB ヘッダおよび期待サイズであることを検証します。
    /// </summary>
    /// <param name="bmpPath">検証対象 BMP ファイルの絶対パス。</param>
    /// <param name="expectedWidth">期待する幅（px）。</param>
    /// <param name="expectedHeight">期待する高さ（px）。</param>
    private static void Assert24BitBmp(string bmpPath, int expectedWidth, int expectedHeight)
    {
        File.Exists(bmpPath).Should().BeTrue($"{bmpPath} が存在する必要があります");
        byte[] bytes = File.ReadAllBytes(bmpPath);
        bytes.Length.Should().BeGreaterThan(54);
        bytes[0].Should().Be((byte)'B');
        bytes[1].Should().Be((byte)'M');
        BitConverter.ToInt32(bytes, 18).Should().Be(expectedWidth);
        BitConverter.ToInt32(bytes, 22).Should().Be(expectedHeight);
        BitConverter.ToInt16(bytes, 28).Should().Be(24);
    }

    /// <summary>
    /// [UT_REL_010_DocsWorkflowAndOfflineReleaseConfig_ContainRequiredSettings]
    /// GitHub Pages 公開ワークフロー、MkDocs 設定、およびオフラインドキュメント ZIP 配布設定を検証します。
    /// </summary>
    [Fact]
    public void UT_REL_010_DocsWorkflowAndOfflineReleaseConfig_ContainRequiredSettings()
    {
        string repoRoot = FindRepoRoot();

        string docsWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "docs.yml"));
        docsWorkflow.Should().Contain("pages: write");
        docsWorkflow.Should().Contain("id-token: write");
        docsWorkflow.Should().Contain("mkdocs build -f mkdocs.yml --strict");
        docsWorkflow.Should().Contain("actions/checkout@v7");
        docsWorkflow.Should().Contain("actions/setup-python@v7");
        docsWorkflow.Should().Contain("actions/configure-pages@v6");
        docsWorkflow.Should().Contain("actions/upload-pages-artifact@v5");
        docsWorkflow.Should().Contain("actions/deploy-pages@v5");

        string mkdocs = File.ReadAllText(Path.Combine(repoRoot, "mkdocs.yml"));
        mkdocs.Should().Contain("site_url: https://momo-i.github.io/JinraiFTPD/");
        mkdocs.Should().Contain("language: ja");
        mkdocs.Should().Contain("glossary.md");
        mkdocs.Should().Contain("terminology/");

        string mkdocsOffline = File.ReadAllText(Path.Combine(repoRoot, "mkdocs.offline.yml"));
        mkdocsOffline.Should().Contain("INHERIT: mkdocs.yml");
        mkdocsOffline.Should().Contain("use_directory_urls: false");
        mkdocsOffline.Should().Contain("font: false");
        mkdocsOffline.Should().Contain("- offline");

        string releaseWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "release.yml"));
        releaseWorkflow.Should().Contain("build-docs:");
        releaseWorkflow.Should().Contain("mkdocs build -f mkdocs.offline.yml --strict -d site-offline");
        releaseWorkflow.Should().Contain("THIRD-PARTY-DOCS-NOTICES.txt");
        releaseWorkflow.Should().Contain("jinraiftpd-docs-v${VER}.zip");
        releaseWorkflow.Should().NotContain("actions/upload-artifact");
        releaseWorkflow.Should().NotContain("actions/download-artifact");
    }

    /// <summary>
    /// [AssertStrictCrLf] バイト配列が単独 LF および単独 CR を含まない厳密な CRLF 改行であることを検証します。
    /// </summary>
    /// <param name="bytes">検証対象のファイルバイト列。</param>
    /// <param name="relPath">エラーメッセージ表示用のリポジトリ相対パス。</param>
    private static void AssertStrictCrLf(byte[] bytes, string relPath)
    {
        int crlfCount = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                (i > 0 && bytes[i - 1] == (byte)'\r').Should().BeTrue($"{relPath} に単独 LF が混在してはいけません");
                crlfCount++;
            }
            else if (bytes[i] == (byte)'\r')
            {
                (i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n').Should().BeTrue($"{relPath} に単独 CR が混在してはいけません");
            }
        }

        crlfCount.Should().BeGreaterThan(0, $"{relPath} には CRLF 改行が存在する必要があります");
    }

    /// <summary>
    /// [FindRepoRoot] 実行ディレクトリから <c>JinraiFTPD.slnx</c> を含むリポジトリルートパスを探索します。
    /// </summary>
    /// <returns>リポジトリルートの絶対パス。</returns>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Directory.GetCurrentDirectory());
    }
}

