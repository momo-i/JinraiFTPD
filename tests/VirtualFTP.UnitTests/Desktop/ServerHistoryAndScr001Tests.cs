// ============================================================================
// ファイル名 : ServerHistoryAndScr001Tests.cs
// 機能概要   : DesktopSettingsStore の接続先履歴永続化および SCR-001 履歴選択・削除 UI ロジックを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;

namespace VirtualFTP.UnitTests.Desktop;

/// <summary>
/// [ServerHistoryAndScr001Tests] Desktop アプリの接続先サーバー URL 履歴ストアと SCR-001 ViewModel 挙動を検証します。
/// </summary>
public sealed class ServerHistoryAndScr001Tests
{
    /// <summary>
    /// [UT_SCR001_001_DesktopSettingsStore_NormalizesDeduplicatesPersistsAndRemoves] URL 正規化、重複時の先頭移動、上限 20 件、破損ファイル耐性、および個別削除を検証します。
    /// </summary>
    [Fact]
    public void UT_SCR001_001_DesktopSettingsStore_NormalizesDeduplicatesPersistsAndRemoves()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-desk-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "desktop-settings.json");

        try
        {
            var store = new DesktopSettingsStore(cfgPath);

            // 1) ファイル未存在時は空配列で安全フォールバック
            store.Load().Should().BeEmpty();

            // 2) JSON 破損時もクラッシュせず空配列でフォールバック
            File.WriteAllText(cfgPath, "{ broken json ::: ");
            store.Load().Should().BeEmpty();

            // 3) 正規化と追加・重複時の先頭移動
            IReadOnlyList<string> h1 = store.RecordSuccessfulConnection([], "  HTTPS://FTP1.EXAMPLE.COM:8443/  ");
            h1.Should().Equal("https://ftp1.example.com:8443");

            IReadOnlyList<string> h2 = store.RecordSuccessfulConnection(h1, "https://127.0.0.1:8443/");
            h2.Should().Equal("https://127.0.0.1:8443", "https://ftp1.example.com:8443");

            // 重複追加（スラッシュ有無・大文字違い） -> 重複せず先頭へ移動
            IReadOnlyList<string> h3 = store.RecordSuccessfulConnection(h2, "https://ftp1.example.com:8443");
            h3.Should().Equal("https://ftp1.example.com:8443", "https://127.0.0.1:8443");

            // 再読み込みでも順序・正規化が維持されていること
            store.Load().Should().Equal("https://ftp1.example.com:8443", "https://127.0.0.1:8443");

            // 4) 最大 20 件制限の検証
            IReadOnlyList<string> hMax = h3;
            for (int i = 1; i <= 25; i++)
            {
                hMax = store.RecordSuccessfulConnection(hMax, $"https://host{i}.example.com:8443");
            }
            hMax.Should().HaveCount(DesktopSettingsStore.MaxHistoryCount);
            hMax[0].Should().Be("https://host25.example.com:8443");

            // 5) 個別削除と未存在 URL の無変更挙動
            (bool notFound, _, IReadOnlyList<string> unchanged) =
                store.RemoveFromHistory(hMax, "https://not-in-list.example.com:8443");
            notFound.Should().BeFalse();
            unchanged.Should().HaveCount(DesktopSettingsStore.MaxHistoryCount);

            (bool removed, string removedUrl, IReadOnlyList<string> afterDel) =
                store.RemoveFromHistory(hMax, "HTTPS://HOST25.EXAMPLE.COM:8443/");
            removed.Should().BeTrue();
            removedUrl.Should().Be("https://host25.example.com:8443");
            afterDel.Should().NotContain("https://host25.example.com:8443");
            afterDel[0].Should().Be("https://host24.example.com:8443");
            store.Load().Should().Equal(afterDel);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SCR001_002_MainWindowViewModel_HistorySelectionDeleteEnableAndConnectPersistence] 起動時先頭 URL 自動設定、削除ボタン活性条件、個別削除後の遷移、接続成功保存、およびローカル初期化ヘルプトグルを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_SCR001_002_MainWindowViewModel_HistorySelectionDeleteEnableAndConnectPersistence()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-vm-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "desktop-settings.json");

        try
        {
            var store = new DesktopSettingsStore(cfgPath);
            store.Save(["https://recent.example.com:8443", "https://older.example.com:8443"]);

            var handler = new StubHttpHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/v1/system/bootstrap-status")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { isInitialized = true }), Encoding.UTF8, "application/json"),
                    };
                }

                if (req.RequestUri.AbsolutePath == "/api/v1/system/health")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new
                        {
                            hostStatus = "Running",
                            engineStatus = "Connected",
                            isEngineConnected = true,
                            isInitialized = true,
                        }), Encoding.UTF8, "application/json"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
            var vm = new MainWindowViewModel(client, store)
            {
                ApiClientFactory = (_, _) => new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") }),
            };

            // 1) 起動時に前回接続成功 URL が自動セットされ、削除ボタンが有効であること
            vm.NewProfileUrl.Should().Be("https://recent.example.com:8443");
            vm.SelectedServerHistoryItem.Should().Be("https://recent.example.com:8443");
            vm.CanDeleteSelectedServerHistory.Should().BeTrue();
            vm.DeleteSelectedServerHistoryCommand.CanExecute(null).Should().BeTrue();

            // 2) 新規 URL 手入力中や空欄時は削除ボタンが無効化されること
            vm.NewProfileUrl = "https://brand-new.example.com:8443/";
            vm.SelectedServerHistoryItem.Should().BeNull();
            vm.CanDeleteSelectedServerHistory.Should().BeFalse();
            vm.DeleteSelectedServerHistoryCommand.CanExecute(null).Should().BeFalse();

            vm.NewProfileUrl = "   ";
            vm.CanDeleteSelectedServerHistory.Should().BeFalse();

            // 3) 接続先設定で疎通成功 -> 正規化して先頭へ追加・永続化されること
            vm.NewProfileUrl = "  https://brand-new.example.com:8443/ ";
            await vm.ValidateProfileUrlCommand.ExecuteAsync(null);
            vm.ServerUrlHistory.Should().Equal(
                "https://brand-new.example.com:8443",
                "https://recent.example.com:8443",
                "https://older.example.com:8443");
            vm.CanDeleteSelectedServerHistory.Should().BeTrue();
            store.Load().Should().Equal(vm.ServerUrlHistory);

            // 4) ドロップダウンから古い履歴を選択し、「履歴削除」押下でその URL のみ削除され先頭項目へ戻ること
            vm.SelectedServerHistoryItem = "https://older.example.com:8443";
            vm.NewProfileUrl.Should().Be("https://older.example.com:8443");
            vm.CanDeleteSelectedServerHistory.Should().BeTrue();

            vm.DeleteSelectedServerHistoryCommand.Execute(null);
            vm.ServerUrlHistory.Should().Equal(
                "https://brand-new.example.com:8443",
                "https://recent.example.com:8443");
            vm.NewProfileUrl.Should().Be("https://brand-new.example.com:8443");
            store.Load().Should().Equal(vm.ServerUrlHistory);

            // 5) 残りすべて削除すると既定 URL へ戻り、削除ボタンが無効化されること
            vm.DeleteSelectedServerHistoryCommand.Execute(null);
            vm.DeleteSelectedServerHistoryCommand.Execute(null);
            vm.ServerUrlHistory.Should().BeEmpty();
            vm.NewProfileUrl.Should().Be(DesktopSettingsStore.DefaultServerUrl);
            vm.CanDeleteSelectedServerHistory.Should().BeFalse();

            // 6) 初回ローカル初期化用（？）ヘルプトグル検証
            vm.IsLocalBootstrapHelpVisible.Should().BeFalse();
            vm.ToggleLocalBootstrapHelpCommand.Execute(null);
            vm.IsLocalBootstrapHelpVisible.Should().BeTrue();
            vm.LocalBootstrapHelpText.Should().Contain("Local Bootstrap Token");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}

