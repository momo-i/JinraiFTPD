// ============================================================================
// ファイル名 : WebUiScriptSyntaxTests.cs
// 機能概要   : Web 管理 UI（wwwroot/index.html）内 JavaScript の構文エラー（括弧・テンプレートリテラル・重複関数等）を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2027-01-03
// ============================================================================

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.StaticAssets;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [WebUiScriptSyntaxTests] Web 管理 UI（<c>wwwroot/index.html</c> および <c>wwwroot/css|js</c>）のアセット整合性と JavaScript 構文整合性を自動検証します。
/// </summary>
public sealed class WebUiScriptSyntaxTests
{
    private static readonly HashSet<string> RegexPrecedingKeywords = new(StringComparer.Ordinal)
    {
        "return", "throw", "case", "delete", "void", "typeof", "in",
        "instanceof", "new", "else", "do", "yield", "await", "export", "default",
    };

    /// <summary>
    /// [UT_WEBUI_JS_001_IndexHtmlScriptBlocks_HaveValidJavaScriptSyntaxAndBalancedDelimiters]
    /// Web UI の全スクリプト（外部 <c>wwwroot/js/*.js</c> およびインライン <c>&lt;script&gt;</c>）の単体構文と
    /// HTML 読み込み順連結スクリプト全体の構文・括弧整合・トップレベル重複宣言ゼロを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_JS_001_IndexHtmlScriptBlocks_HaveValidJavaScriptSyntaxAndBalancedDelimiters()
    {
        string indexPath = WebUiTestAssetLoader.FindIndexHtmlPath();
        File.Exists(indexPath).Should().BeTrue($"index.html must exist at {indexPath}");

        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string allCss = WebUiTestAssetLoader.LoadAllCss();
        IReadOnlyList<WebUiScriptSegment> segments = WebUiTestAssetLoader.LoadScriptSegmentsInHtmlOrder();
        segments.Should().NotBeEmpty("Web UI には少なくとも 1 つのスクリプト（インラインまたは外部 JS）が必要です");

        foreach (WebUiScriptSegment segment in segments)
        {
            IReadOnlyList<string> errors = ValidateJavaScript(segment.Content, segment.StartLineInSource);
            errors.Should().BeEmpty(
                $"{segment.SourceName} (line {segment.StartLineInSource}) に JS 構文エラーが存在します:\n{string.Join("\n", errors)}");

            if (TryRunNodeSyntaxCheck(segment.Content, out string? nodeError))
            {
                nodeError.Should().BeNullOrWhiteSpace($"{segment.SourceName} の node --check で構文エラーが検出されてはいけません");
            }
        }

        string combined = WebUiTestAssetLoader.LoadAllJs();
        IReadOnlyList<string> combinedErrors = ValidateJavaScript(combined, 1);
        combinedErrors.Should().BeEmpty(
            $"HTML 読み込み順に連結した全体 JS に構文エラーまたはトップレベル二重宣言が存在します:\n{string.Join("\n", combinedErrors)}");
        if (TryRunNodeSyntaxCheck(combined, out string? combinedNodeError))
        {
            combinedNodeError.Should().BeNullOrWhiteSpace("連結 JS 全体の node --check で構文エラーが検出されてはいけません");
        }
        combined.Should().Contain("function showCertFeedback(");
        combined.Should().Contain("function getDisplayTimeZoneLabel(");
        combined.Should().Contain("async function api(");
        combined.Should().Contain("function showScreen(");
        combined.Should().Contain("async function doLogin(");
        combined.Should().Contain("async function loadCerts(");
        combined.Should().Contain("async function completeAcmeDns01(");
        combined.Should().Contain("async function refreshAcmeVerificationProgress(");
        combined.Should().Contain("async function clearAcmeVerificationProgress(");
        combined.Should().Contain("function renderAcmeProgressPanel(");
        combined.Should().Contain("function startAcmeProgressPolling(");
        combined.Should().Contain("function pauseAcmeProgressPolling(");
        combined.Should().Contain("function showManagementTlsReloadNotice(");
        combined.Should().Contain("function reloadForNewManagementCert(");
        combined.Should().Contain("function updateAcmeStep4ManagementNotice(");
        combined.Should().Contain("function showCertReloadInlineMessage(");
        combined.Should().Contain("async function selectCertProgress(");
        combined.Should().Contain("function closeAcmeProgressPanel(");
        combined.Should().Contain("async function recheckAcmeCertificate(");
        combined.Should().Contain("async function recheckActivePendingDns(");
        combined.Should().Contain("function updateHeaderUserStatus(");
        html.Should().NotContain("id=\"status-role\"");
        html.Should().NotContain("id=\"status-health\"");
        html.Should().Contain("<span id=\"status-user\">未ログイン</span>");
        combined.Should().Contain("`ID: ${resolved}`");

        // UI 文言調整（第 2 回）＆ 最終仕上げ（SCR-*** 削除）: 画面タイトルの簡素化および設定ラベル内の内部キー名非表示
        html.Should().Contain(">ダッシュボード</h2>");
        html.Should().Contain("<h2>FTPユーザー管理</h2>");
        html.Should().Contain("<h2>VFS &amp; マウント管理</h2>");
        html.Should().Contain(">TLS証明書管理</h2>");
        html.Should().NotContain("SCR-010 ダッシュボード");
        html.Should().NotContain("SCR-020 FTPユーザー管理");
        html.Should().NotContain("SCR-030 VFS &amp; マウント管理");
        html.Should().NotContain("SCR-041 TLS証明書管理");
        html.Should().NotContain("(<code>bindIpFamily</code>)");
        html.Should().NotContain("(<code>serverName</code>)");
        html.Should().NotContain("(<code>pasvExternalIp</code>)");
        html.Should().NotContain("(<code>adminSessionTimeoutSeconds</code>)");
        html.Should().NotContain("(<code>managementBindAddresses</code>)");
        html.Should().NotContain("(<code>adminConcurrentSessionPolicy</code>)");
        html.Should().Contain("物理的なパス(<code>;</code> 区切りで複数指定可):");

        // Tera Term v5 getpassword / passwdfile 対応
        html.Should().Contain("id=\"acme-hb-tt-passfile\"");
        combined.Should().Contain("function escapeTtlSingleQuote(");
        combined.Should().Contain("getpassword passwdfile");
        combined.Should().Contain("hookTeraTermPasswordFilePath");

        // SCR-041 適用済みボタン個別非活性化・ウィザード中止ボタン制御・バナー自動クリア
        allCss.Should().Contain("button:disabled");
        html.Should().Contain("id=\"btn-acme-wiz-abort\" class=\"danger hidden u-st-258\"");
        combined.Should().Contain("btn-acme-wiz-abort");
        combined.Should().Contain("dismissManagementTlsReloadNotice()");
        combined.Should().Contain("isAppliedFtps");
        combined.Should().Contain("isAppliedMgmt");

        // UI 文言・レイアウト調整（第 3 回）: タブ名簡素化・手動インポートタブ内エラー枠・事前日本語バリデーション
        html.Should().Contain(">無料証明書を取得</button>");
        html.Should().NotContain("無料証明書を取得(Let's Encrypt / ZeroSSL)");
        html.Should().Contain("id=\"cert-manual-error\"");
        combined.Should().Contain("function extractApiErrorList(");
        combined.Should().Contain("function showManualCertError(");
        combined.Should().Contain("function validateManualCertInput(");

        // SCR-042 管理者パスワード変更・削除・日本語ロール表記・パスワードポリシー・インラインエラー表示
        html.Should().Contain("<option value=\"Operator\">運用管理者</option>");
        html.Should().Contain("<option value=\"Auditor\">監査閲覧者</option>");
        html.Should().Contain("<option value=\"SuperAdmin\">最高管理者</option>");
        html.Should().Contain("id=\"admin-users-error\"");
        html.Should().Contain("id=\"admin-password-modal\"");
        combined.Should().Contain("function formatAdminRoleLabel(");
        combined.Should().Contain("function validateAdminPasswordPolicy(");
        combined.Should().Contain("function showAdminUsersError(");
        combined.Should().Contain("function openAdminPasswordModal(");
        combined.Should().Contain("function submitAdminPasswordChange(");
        combined.Should().Contain("function deleteAdminUser(");

        // UI 文言・操作性調整（第 4 回）: SCR-020 日本語ヘッダ/値・再読込ボタン制御・テーブル直上メッセージ領域
        html.Should().Contain("id=\"users-error-box\"");
        html.Should().Contain("id=\"users-feedback-box\"");
        html.Should().Contain("id=\"btn-users-reload\"");
        html.Should().Contain(">ユーザー名</th>");
        html.Should().Contain(">権限レベル</th>");
        html.Should().Contain(">アップロード量</th>");
        html.Should().Contain(">ダウンロード量</th>");
        html.Should().Contain(">ロック状態 / 操作</th>");
        html.Should().NotContain("id=\"user-op-msg\"");
        html.Should().NotContain(">last online</th>");
        combined.Should().Contain("function showUsersError(");
        combined.Should().Contain("function showUsersFeedback(");
        combined.Should().Contain("FTPユーザー一覧を更新しました(");
        combined.Should().NotContain("選択中: ");
        combined.Should().NotContain("(yes)");
        combined.Should().NotContain("(no)");

        // UI 文言・操作性調整（第 5 回）: 詳細編集「FTPユーザー詳細編集」「自動」「保存」・グループ説明列・モーダル内通知
        html.Should().Contain("<h3>FTPユーザー詳細編集</h3>");
        html.Should().NotContain("<h3>ユーザーマネージメント詳細画面</h3>");
        html.Should().Contain("data-ui-click=\"autoGenerateDetailPassword\"");
        html.Should().Contain("data-ui-click=\"saveDetailModal\">保存</button>");
        html.Should().NotContain("OK(保存)</button>");
        html.Should().Contain("<thead><tr><th>グループ名</th><th>説明</th><th>メンバー数</th><th>操作</th></tr></thead>");
        html.Should().NotContain("<th>GUID</th>");
        html.Should().Contain("id=\"group-modal-error\"");
        html.Should().Contain("id=\"group-modal-feedback\"");
        combined.Should().Contain("function generateRandomFtpPassword(");
        combined.Should().Contain("function autoGenerateDetailPassword(");
        combined.Should().Contain("function showGroupModalError(");
        combined.Should().Contain("function showGroupModalFeedback(");

        // UI 文言・操作性調整（第 6 回）: SCR-030 仮想パス・保存・対象ユーザー・グループ（GUID非表示）・追加
        html.Should().Contain("<strong>登録済み仮想パス</strong>");
        html.Should().NotContain("登録済み virtual path");
        html.Should().Contain("data-ui-click=\"saveSelectedMount\">保存</button>");
        html.Should().NotContain("保存(適用)</button>");
        html.Should().Contain("対象ユーザー・グループ: <select id=\"acl-principal-select\"");
        html.Should().Contain("<th>対象ユーザー・グループ</th>");
        html.Should().NotContain("プリンシパル選択:");
        html.Should().NotContain("<th>対象プリンシパル</th>");
        html.Should().NotContain("Principal GUID (手入力フォールバック可)");
        html.Should().Contain("<input type=\"hidden\" id=\"acl-ptype\"");
        html.Should().Contain("<input type=\"hidden\" id=\"acl-pid\"");
        html.Should().Contain("id=\"fb-btn-ok\" type=\"button\" class=\"primary\" data-ui-click=\"confirmFolderBrowser\" disabled>追加</button>");
        html.Should().NotContain("OK(追加)");
        combined.Should().Contain("[ユーザー] ${esc(u.username)}</option>");
        combined.Should().Contain("[グループ] ${esc(g.name)}</option>");
        combined.Should().Contain("現在のフォルダを追加する場合は「追加」を押してください");

        // UI 文言・機能調整（第 7 回）: SCR-030 接続テストカード上部バナー・ACL 生 JSON 廃止・編集/削除操作列
        html.Should().NotContain("id=\"vfs-op-msg\"");
        html.Should().NotContain("id=\"acl-save-out\"");
        html.Should().Contain("id=\"vfs-detail-error\"");
        html.Should().Contain("id=\"vfs-detail-feedback\"");
        html.Should().Contain("id=\"acl-form-error\"");
        html.Should().Contain("id=\"acl-form-feedback\"");
        html.Should().Contain("id=\"btn-acl-submit\"");
        html.Should().Contain(">ACL 追加</button>");
        html.Should().NotContain(">ACL 保存</button>");
        html.Should().Contain("<thead><tr><th>仮想パス</th><th>対象ユーザー・グループ</th><th>効果</th><th>権限マスク</th><th>操作</th></tr></thead>");
        combined.Should().Contain("function showVfsDetailError(");
        combined.Should().Contain("function showVfsDetailFeedback(");
        combined.Should().Contain("function startEditAcl(");
        combined.Should().Contain("function cancelEditAcl(");
        combined.Should().Contain("function deleteAclEntry(");
        combined.Should().Contain("ACL 更新");

        // UI 調整（第 8 回）: SCR-010 右上数値バッジ削除・SYSTEM LOG 直下の転送トラフィックグラフ・履歴 API 連携
        html.Should().NotContain("id=\"dash-speed-badge\"");
        html.Should().Contain("id=\"dash-traffic-card\"");
        html.Should().Contain("id=\"traffic-chart-canvas\"");
        html.Should().Contain("id=\"traffic-auto\"");
        html.Should().Contain("id=\"traffic-interval\"");
        html.Should().Contain("id=\"traffic-range\"");
        html.Should().Contain("id=\"traffic-chart-tooltip\"");
        combined.Should().Contain("async function loadTrafficHistory(");
        combined.Should().Contain("function renderTrafficChart(");
        combined.Should().Contain("function toggleTrafficAuto(");
        combined.Should().Contain("function stopTrafficAuto(");
        combined.Should().Contain("/api/v1/dashboard/traffic-history");

        // UI 文言調整（第 9 回）＆ 本番仕上げ（SCR-*** 番号削除・生 JSON 撤廃）
        html.Should().Contain(">管理者ログイン</button>");
        html.Should().Contain("<h2>管理者ログイン</h2>");
        html.Should().NotContain("SCR-003 管理者ログイン");
        html.Should().Contain(">ストレージ管理</button>");
        html.Should().Contain(">ストレージ管理</h2>");
        html.Should().Contain("一時ファイル手動 GC");
        html.Should().NotContain("SCR-032 ストレージ管理");
        html.Should().Contain(">サーバー設定</button>");
        html.Should().Contain("<h2>サーバー設定</h2>");
        html.Should().NotContain("SCR-040 サーバー設定");
        html.Should().Contain(">管理者 &amp; 資格情報</button>");
        html.Should().NotContain(">SCR-042 管理者 &amp; 資格情報</button>");
        html.Should().Contain("<h2>管理者・認証資格情報・アクティブセッション管理</h2>");
        html.Should().Contain(">ログ管理 &amp; 監査</button>");
        html.Should().Contain(">ログ管理 &amp; 監査</h2>");
        html.Should().NotContain("SCR-043 ログ管理 &amp; 監査");
        html.Should().Contain("<span>ヘルプ &amp; バージョン情報</span><span id=\"nav-update-badge\"");
        html.Should().Contain("id=\"update-check-card\"");
        html.Should().Contain(">ヘルプ &amp; バージョン情報</h2>");
        html.Should().NotContain("SCR-050 ヘルプ &amp; バージョン情報");
        html.Should().Contain("data-scr=\"SCR-044\"");
        html.Should().Contain(">バックアップ &amp; リストア</button>");
        html.Should().Contain(">バックアップ &amp; リストア</h2>");
        html.Should().Contain("id=\"settings-error-box\"");
        html.Should().Contain("id=\"settings-feedback-box\"");
        html.Should().NotContain("id=\"settings-out\"");
        combined.Should().NotContain("const out =");
        html.Should().Contain("id=\"backup-export-error\"");
        html.Should().Contain("id=\"backup-restore-error\"");
        combined.Should().Contain("executeBackupExport");
        combined.Should().Contain("previewBackupFile");
        combined.Should().Contain("confirmBackupRestore");
        combined.Should().Contain("scr !== 'SCR-044'");

        // イベント通知(SCR-040 セクション 8) & サーバー設定サイドバーサブメニュー
        html.Should().Contain("id=\"scr040-submenu\"");
        html.Should().Contain("id=\"btn-scr040-submenu-toggle\"");
        html.Should().Contain("id=\"scr040-sec-8\"");
        html.Should().Contain("id=\"s-notify-wh-en\"");
        html.Should().Contain("id=\"s-notify-mail-en\"");
        html.Should().Contain("id=\"btn-test-webhook\"");
        html.Should().Contain("id=\"btn-test-email\"");
        combined.Should().Contain("function jumpToSettingsSection(");
        combined.Should().Contain("function toggleSettingsSubmenu(");
        combined.Should().Contain("async function sendTestWebhookNotification(");
        combined.Should().Contain("async function sendTestEmailNotification(");

        // 自動 IP ブロック(SCR-040 セクション 9)
        html.Should().Contain("id=\"scr040-sec-9\"");
        html.Should().Contain("data-scr040-section=\"scr040-sec-9\"");
        html.Should().Contain("id=\"s-ipblock-en\"");
        html.Should().Contain("id=\"ipblock-error\"");
        html.Should().Contain("id=\"ipblock-feedback\"");
        html.Should().Contain("id=\"btn-ipblock-add\"");
        html.Should().Contain("id=\"btn-ipblock-clear-all\"");
        combined.Should().Contain("async function loadIpBlocks(");
        combined.Should().Contain("async function addManualIpBlock(");
        combined.Should().Contain("async function unblockIpAddress(");
        combined.Should().Contain("async function confirmClearAllIpBlocks(");

        // SCR-044 定期自動バックアップ・ドライブ容量チェック・一覧ページング・手動クリーンアップ
        html.Should().Contain("id=\"backup-tab-btn-auto\"");
        html.Should().Contain("id=\"backup-tab-btn-files\"");
        html.Should().Contain("id=\"bk-auto-ret-preset\"");
        html.Should().Contain("id=\"bk-auto-drive-bar\"");
        html.Should().Contain("id=\"bk-files-tbody\"");
        html.Should().Contain("id=\"bk-res-use-stored\"");
        combined.Should().Contain("async function loadAutoBackupSettings(");
        combined.Should().Contain("async function saveAutoBackupSettings(");
        combined.Should().Contain("async function runAutoBackupNow(");
        combined.Should().Contain("async function loadBackupFiles(");
        combined.Should().Contain("async function confirmPruneBackupFiles(");
        combined.Should().Contain("function proceedSelectedServerBackupToRestore(");

        // メンテナンスモード(ドレイン) & グレースフル停止(グローバルバナー・SCR-010 パネル)
        html.Should().Contain("id=\"global-maintenance-banner\"");
        html.Should().Contain("id=\"dash-maintenance-card\"");
        html.Should().Contain("id=\"maint-shutdown-confirm-box\"");
        html.Should().Contain("id=\"maint-shutdown-notice\"");
        combined.Should().Contain("function updateGlobalMaintenanceBanner(");
        combined.Should().Contain("async function loadMaintenanceStatus(");
        combined.Should().Contain("async function confirmEnableMaintenanceMode(");
        combined.Should().Contain("async function disableMaintenanceMode(");
        combined.Should().Contain("async function confirmGracefulShutdown(");

        // SCR-040 セクション 10 (ログローテーション設定) ＆ SCR-043 ログエクスポート
        html.Should().Contain("id=\"scr040-sec-10\"");
        html.Should().Contain("data-scr040-section=\"scr040-sec-10\"");
        html.Should().Contain("id=\"s-log-compress\"");
        html.Should().Contain("id=\"scr043-log-export-card\"");
        html.Should().Contain("id=\"log-export-error\"");
        html.Should().Contain("id=\"log-export-feedback\"");
        html.Should().Contain("id=\"log-files-tbody\"");
        combined.Should().Contain("async function exportAuditLogs(");
        combined.Should().Contain("async function loadLogFiles(");
        combined.Should().Contain("async function downloadLogFile(");

        // セキュリティ監査（XSS / パスワードレスパスキー対応）: escJsAttr 定義・パスキー UI・危険なインラインハンドラ補間 0 件
        combined.Should().Contain("const escJsAttr =");
        html.Should().Contain("id=\"passkey-login-section\"");
        html.Should().Contain("id=\"btn-passkey-login\"");
        html.Should().Contain("または ID・パスワードでログイン");
        combined.Should().Contain("function updatePasswordlessPasskeyLoginUi(");
        combined.Should().Contain("async function doPasswordlessPasskeyLogin(");
        combined.Should().Contain("/api/v1/auth/passkey/options");
        combined.Should().Contain("/api/v1/auth/passkey/verify");
        html.Should().Contain("id=\"dash-service-install-guide\"");
        html.Should().Contain("id=\"dash-service-install-cmd\"");
        combined.Should().Contain("function formatHostingModeLabel(");
        combined.Should().Contain("function renderOsServiceInstallGuide(");
        combined.Should().Contain("async function copyServiceInstallCommand(");
        Regex.IsMatch(
            html,
            @"on[a-z]+\s*=\s*""[^""]*('\$\{|decodeURIComponent\('\$\{)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("インラインイベントハンドラ内に単一クォート脱出可能な '${...}' / decodeURIComponent 補間を残してはいけません");

        // グローバルメンテナンスバナー常時表示不具合修正: !important 非表示ルールおよびインライン display: 競合 0 件
        allCss.Should().Contain(".hidden, [hidden] { display: none !important; }");
        html.Should().Contain("<div id=\"global-maintenance-banner\" class=\"global-maintenance-banner hidden\" hidden role=\"status\" aria-live=\"polite\">");
        Regex.IsMatch(
            html,
            @"class=""[^""]*\bhidden\b[^""]*""[^>]*style=""[^""]*\bdisplay\s*:",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("hidden クラスを持つ要素のインライン style に display: を指定して非表示制御を上書きしてはいけません");

        // Phase 1 Step 1-4 / 独立メニュー(SCR-045): モジュール管理画面・GET /api/v1/modules 連携・XSS 安全 DOM 描画
        html.Should().NotContain("id=\"settings-tab-btn-general\"");
        html.Should().NotContain("id=\"settings-tab-btn-modules\"");
        html.Should().NotContain("id=\"settings-tab-modules\"");
        combined.Should().NotContain("function switchSettingsTab(");
        html.Should().Contain("data-scr=\"SCR-045\"");
        html.Should().Contain("<section id=\"SCR-045\"");
        html.Should().Contain(">モジュール管理</h2>");
        combined.Should().Contain("'SCR-045': 'モジュール管理'");
        combined.Should().Contain("'SCR-045', 'SCR-046', 'SCR-047', 'SCR-048', 'SCR-050'");
        html.Should().Contain("id=\"btn-modules-reload\"");
        html.Should().Contain("id=\"modules-list-container\"");
        html.Should().Contain("id=\"modules-error-box\"");
        combined.Should().NotContain("function createModuleSettingsViewerElement(");
        combined.Should().NotContain("モジュール設定を表示(機密値はマスク済み)");
        combined.Should().Contain("function renderModulesList(");
        combined.Should().Contain("async function loadModules(");
        combined.Should().Contain("/api/v1/modules");
        combined.Should().Contain("/api/v1/modules/clamav/health");
        combined.Should().Contain("btn-clamav-health-test");
        combined.Should().Contain("async function testClamAvHealth(");
        combined.Should().Contain("jinrai.security.clamav");
        combined.Should().Contain("接続テスト (ClamAV 疎通確認)");

        // Step 3-2: モジュール有効化トグル・設定編集フォーム・再起動案内バナー・シークレット保持/クリア
        html.Should().Contain("id=\"modules-restart-banner\"");
        html.Should().Contain("id=\"modules-readonly-notice\"");
        combined.Should().Contain("function createModuleEditPanelElement(");
        combined.Should().Contain("async function saveModuleConfiguration(");
        combined.Should().Contain("/api/v1/modules/");
        combined.Should().Contain("'PUT'");
        combined.Should().Contain("シークレットをクリア");
        combined.Should().Contain("設定を編集");
        html.Should().Contain("変更を反映するには JinraiFTPD サーバーを再起動してください。");

        // アップデート確認通知バナー: 文言明確化・閉じるボタン・画面遷移クリア
        string componentsCss = File.ReadAllText(Path.Combine(WebUiTestAssetLoader.FindWebRootDirectory(), "css", "components.css"), Encoding.UTF8);
        html.Should().Contain("id=\"update-feedback-text\"");
        html.Should().Contain("id=\"btn-update-feedback-close\"");
        html.Should().Contain("id=\"update-error-text\"");
        html.Should().Contain("id=\"btn-update-error-close\"");
        html.Should().Contain("aria-label=\"通知を閉じる\"");
        componentsCss.Should().Contain(".update-notice-dismissible.hidden { display: none; }");
        combined.Should().Contain("function clearUpdateFeedback(");
        combined.Should().Contain("function clearUpdateError(");
        combined.Should().Contain("function clearUpdateNotices(");
        combined.Should().Contain("function buildManualUpdateCheckMessage(");
        combined.Should().Contain("更新がありません。");
        combined.Should().Contain("新しいバージョン (v");

        // イベント通知 <-> カスタム Webhook 通知（SCR-045）双方向導線（onclick/インラインstyleなし・addEventListener登録）
        string appJs = File.ReadAllText(Path.Combine(WebUiTestAssetLoader.FindWebRootDirectory(), "js", "app.js"), Encoding.UTF8);
        html.Should().Contain("id=\"btn-goto-custom-webhook-module\"");
        html.Should().Contain("カスタム Webhook 通知(モジュール管理)を開く");
        Regex.IsMatch(html, @"<button[^>]*id=""btn-goto-custom-webhook-module""[^>]*\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("btn-goto-custom-webhook-module にはインライン onclick を付与せず addEventListener で登録する必要があります");
        componentsCss.Should().Contain(".webhook-crosslink-box");
        componentsCss.Should().Contain(".module-card-highlight");
        combined.Should().Contain("function focusAndHighlightModuleCard(");
        combined.Should().Contain("async function navigateToModuleCard(");
        combined.Should().Contain("btn-goto-settings-event-notifications");
        combined.Should().Contain("jumpToSettingsSection('scr040-sec-8')");
        appJs.Should().Contain("btn-goto-custom-webhook-module");
        appJs.Should().Contain("addEventListener('click'");
        appJs.Should().Contain("navigateToModuleCard('jinrai.notifications.webhook')");

        // アップデート通知 UX 強化: ヘッダー更新バナー・スキップ/スヌーズ・定期同期・ゼロ依存安全 Markdown（innerHTML / onclick なし）
        string updateJs = File.ReadAllText(Path.Combine(WebUiTestAssetLoader.FindWebRootDirectory(), "js", "update-notifications.js"), Encoding.UTF8);
        html.Should().Contain("id=\"global-update-banner\"");
        html.Should().Contain("id=\"btn-global-update-details\"");
        html.Should().Contain("id=\"btn-global-update-snooze\"");
        html.Should().Contain("id=\"btn-global-update-skip\"");
        html.Should().Contain("id=\"update-suppression-bar\"");
        html.Should().Contain("id=\"btn-update-clear-suppression\"");
        html.Should().Contain("id=\"sel-help-update-snooze\"");
        html.Should().Contain("id=\"btn-help-update-snooze\"");
        html.Should().Contain("id=\"btn-help-update-skip\"");
        foreach (string btnId in new[] { "btn-global-update-details", "btn-global-update-snooze", "btn-global-update-skip", "btn-update-clear-suppression", "btn-help-update-snooze", "btn-help-update-skip" })
        {
            Regex.IsMatch(html, $@"<button[^>]*id=""{btnId}""[^>]*\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .Should().BeFalse($"{btnId} にはインライン onclick を付与せず addEventListener で登録する必要があります");
        }
        updateJs.Should().NotContain("innerHTML");
        updateJs.Should().NotContain("outerHTML");
        updateJs.Should().Contain("function renderSafeMarkdownReleaseNotes(");
        updateJs.Should().Contain("function saveUpdateNotificationPreference(");
        updateJs.Should().Contain("function startUpdateStatusPolling(");
        updateJs.Should().Contain("/api/v1/system/update-notification-preference");
        componentsCss.Should().Contain(".global-update-banner.hidden { display: none; }");
        componentsCss.Should().Contain(".md-release-notes .md-code");
    }

    /// <summary>
    /// [UT_WEBUI_ASSET_001_ReferencedAssetsExistInPhysicalAndEmbeddedResources]
    /// <c>index.html</c> から参照されるすべてのローカル CSS / JS アセットおよび基本アセットが、
    /// 物理 <c>wwwroot/</c> およびアセンブリ埋め込みリソースの両方に実在することを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_ASSET_001_ReferencedAssetsExistInPhysicalAndEmbeddedResources()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        var embedded = new EmbeddedWebRootFileProvider(typeof(ManagementApiExtensions).Assembly);

        WebUiTestAssetLoader.ExtractInlineStyleBlocks(html)
            .Should().BeEmpty("index.html にインライン <style> タグを残してはいけません");
        Regex.IsMatch(html, @"<style\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("index.html に <style> 開始タグが残ってはいけません");
        WebUiTestAssetLoader.ExtractLocalStylesheetLinks(html)
            .Should().Equal("css/base.css", "css/layout.css", "css/components.css", "css/screens.css", "css/responsive.css", "css/extracted-styles.css", "css/responsive-screens.css", "css/theme-light.css");
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(html)
            .Should().BeEmpty("index.html にインライン <script> ブロックを残してはいけません");
        Regex.Matches(html, @"<script\b(?![^>]*\bsrc\s*=)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Count.Should().Be(0, "index.html 内の全 <script> タグには src 属性が必要です");
        WebUiTestAssetLoader.ExtractLocalScriptLinks(html)
            .Should().Equal(
                "js/theme-init.js",
                "js/core.js",
                "js/auth.js",
                "js/dashboard.js",
                "js/users-groups.js",
                "js/admins.js",
                "js/vfs.js",
                "js/vfs-acl-quotas.js",
                "js/retention.js",
                "js/settings.js",
                "js/certificates.js",
                "js/certificates-acme.js",
                "js/certificates-acme-hooks.js",
                "js/certificates-acme-progress.js",
                "js/backups.js",
                "js/security-logs.js",
                "js/maintenance.js",
                "js/update-notifications.js",
                "js/modules-editors.js",
                "js/modules-editor-logforwarder.js",
                "js/modules-editor-metrics.js",
                "js/modules.js",
                "js/sftp-keys.js",
                "js/app.js",
                "js/access-control.js",
                "js/share-links.js",
                "js/cluster-paths.js",
                "js/cluster.js",
                "js/log-viewer.js",
                "js/holiday-calendar.js",
                "js/certificates-auto-reload.js",
                "js/certificates-actions.js",
                "js/smb-shares.js",
                "js/smb-credentials.js",
                "js/certificates-file-browser.js",
                "js/dashboard-telemetry.js",
                "js/dashboard-layout.js",
                "js/stats.js",
                "js/ui-events.js");

        foreach (string coreAsset in new[] { "index.html", "app-icon.png", "favicon.ico" })
        {
            File.Exists(Path.Combine(webRoot, coreAsset))
                .Should().BeTrue($"物理 wwwroot に基本アセット '{coreAsset}' が存在する必要があります");
            embedded.GetFileInfo(coreAsset).Exists
                .Should().BeTrue($"埋め込みリソースに基本アセット '{coreAsset}' が存在する必要があります");
        }

        IEnumerable<string> referencedAssets = WebUiTestAssetLoader.ExtractLocalStylesheetLinks(html)
            .Concat(WebUiTestAssetLoader.ExtractLocalScriptLinks(html));

        foreach (string relPath in referencedAssets)
        {
            string physicalPath = WebUiTestAssetLoader.ResolveSafePhysicalPath(webRoot, relPath);
            File.Exists(physicalPath)
                .Should().BeTrue($"index.html が参照する '{relPath}' が物理 wwwroot 配下に存在する必要があります");
            embedded.GetFileInfo(relPath).Exists
                .Should().BeTrue($"index.html が参照する '{relPath}' が埋め込みリソースに存在する必要があります");
        }

        foreach (WebUiAssetFile asset in WebUiTestAssetLoader.LoadExternalCssFiles()
            .Concat(WebUiTestAssetLoader.LoadExternalJsFiles()))
        {
            embedded.GetFileInfo(asset.RelativePath).Exists
                .Should().BeTrue($"wwwroot 配下の '{asset.RelativePath}' が埋め込みリソースに含まれる必要があります");
        }
    }

    /// <summary>
    /// [UT_WEBUI_MOBILE_001_ResponsiveCssAndMobileDrawerFoundationArePresent]
    /// <c>index.html</c>・<c>wwwroot/css/responsive.css</c>・JS にモバイル共通基盤（viewport / ドロワーナビ / ブレークポイント /
    /// タッチ領域 44px / iOS 自動ズーム防止 16px / 横スクロール安全化）が正しく定義されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MOBILE_001_ResponsiveCssAndMobileDrawerFoundationArePresent()
    {
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string allJs = WebUiTestAssetLoader.LoadAllJs();
        string responsiveCssPath = Path.Combine(WebUiTestAssetLoader.FindWebRootDirectory(), "css", "responsive.css");
        File.Exists(responsiveCssPath).Should().BeTrue();
        string responsiveCss = File.ReadAllText(responsiveCssPath, Encoding.UTF8);

        // viewport 設定（ピンチズーム禁止なし）およびモバイルナビ必須要素
        html.Should().Contain("width=device-width, initial-scale=1.0, viewport-fit=cover");
        html.Should().NotContain("user-scalable=no");
        html.Should().Contain("id=\"mobile-topbar\"");
        html.Should().Contain("id=\"mobile-menu-btn\"");
        html.Should().Contain("aria-controls=\"sidebar\"");
        html.Should().Contain("aria-expanded=\"false\"");
        html.Should().Contain("aria-label=\"メニューを開く\"");
        html.Should().Contain("id=\"mobile-page-title\"");
        html.Should().Contain("id=\"mobile-nav-backdrop\"");
        html.Should().Contain("id=\"mobile-nav-close-btn\"");

        // responsive.css のブレークポイント・ドロワー・タッチ最適化・iOS ズーム防止
        responsiveCss.Should().Contain("@media (max-width: 1024px)");
        responsiveCss.Should().Contain("@media (max-width: 768px)");
        responsiveCss.Should().Contain("@media (max-width: 480px)");
        responsiveCss.Should().Contain("font-size: 16px;");
        responsiveCss.Should().Contain("min-height: 44px;");
        responsiveCss.Should().Contain("translateX(-100%)");
        responsiveCss.Should().Contain("100dvh");
        responsiveCss.Should().Contain("overflow-x: auto;");

        // ドロワー制御 JS 関数
        allJs.Should().Contain("function openMobileNav(");
        allJs.Should().Contain("function closeMobileNav(");
        allJs.Should().Contain("function toggleMobileNav(");
        allJs.Should().Contain("function syncMobilePageTitle(");
        allJs.Should().Contain("function initMobileNavigation(");
    }

    /// <summary>
    /// [UT_WEBUI_MOBILE_002_MonitoringAndRapidResponseScreensHaveMobileCardTablesAndResizeSupport]
    /// 監視・即応系画面（ダッシュボード・トラフィック・接続中セッション・メンテナンス・IPブロック・監査ログ・ログエクスポート）に
    /// モバイルカードテーブル（<c>data-label</c>）・再描画用 <c>ResizeObserver</c>・レスポンシブ配置クラスが定義されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MOBILE_002_MonitoringAndRapidResponseScreensHaveMobileCardTablesAndResizeSupport()
    {
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string responsiveCss = File.ReadAllText(Path.Combine(webRoot, "css", "responsive.css"), Encoding.UTF8);
        string dashboardJs = File.ReadAllText(Path.Combine(webRoot, "js", "dashboard.js"), Encoding.UTF8);
        string appJs = File.ReadAllText(Path.Combine(webRoot, "js", "app.js"), Encoding.UTF8);
        string securityLogsJs = File.ReadAllText(Path.Combine(webRoot, "js", "security-logs.js"), Encoding.UTF8);

        foreach (string cssRule in new[]
        {
            ".mobile-card-table",
            "content: attr(data-label)",
            ".dash-split-grid",
            ".maint-summary-grid",
            ".maint-actions-grid",
            ".maint-confirm-actions",
            ".ipblock-add-form",
            ".audit-filter-row",
            ".audit-pagination-bar",
            ".dash-client-mobile-kick",
        })
        {
            responsiveCss.Should().Contain(cssRule);
        }

        foreach (string htmlClass in new[]
        {
            "mobile-card-table",
            "dash-split-grid",
            "maint-summary-grid",
            "maint-actions-grid",
            "maint-confirm-actions",
            "ipblock-add-form",
            "audit-filter-panel",
            "audit-pagination-bar",
            "audit-export-form",
        })
        {
            html.Should().Contain(htmlClass);
        }

        dashboardJs.Should().Contain("scheduleTrafficChartRedraw");
        dashboardJs.Should().Contain("kickSessionByToken");
        dashboardJs.Should().Contain("setAttribute('data-label', '設定')");
        dashboardJs.Should().Contain("setAttribute('data-label', '数(値)')");
        dashboardJs.Should().Contain("dash-client-mobile-kick");

        appJs.Should().Contain("ResizeObserver");
        appJs.Should().Contain("scheduleTrafficChartRedraw");

        securityLogsJs.Should().Contain("data-label=\"IP アドレス\"");
        securityLogsJs.Should().Contain("setAttribute('data-label', '日時')");
        securityLogsJs.Should().Contain("setAttribute('data-label', 'エントリハッシュ')");
        securityLogsJs.Should().Contain("setAttribute('data-label', 'ファイル名')");
        securityLogsJs.Should().Contain("setAttribute('data-label', '操作')");
    }

    /// <summary>
    /// [UT_WEBUI_MOBILE_003_ManagementAndSettingsScreensHaveMobileCardsAndResponsiveStyles]
    /// 管理・設定系画面（ユーザー/グループ/管理者・VFS/ACL・クォータ・TLS/ACME・バックアップ・モジュール・ヘルプ）に
    /// 分割済み <c>responsive-screens.css</c>、カード化用 <c>data-label</c>、およびモバイル操作ガイドが揃っていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MOBILE_003_ManagementAndSettingsScreensHaveMobileCardsAndResponsiveStyles()
    {
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        var embedded = new EmbeddedWebRootFileProvider(typeof(ManagementApiExtensions).Assembly);
        embedded.GetFileInfo("css/responsive-screens.css").Exists.Should().BeTrue();

        string responsiveScreensCss = File.ReadAllText(Path.Combine(webRoot, "css", "responsive-screens.css"), Encoding.UTF8);
        foreach (string cssRule in new[]
        {
            ".vfs-split-grid",
            ".vfs-perm-table",
            ".modules-restart-row",
            ".module-edit-panel",
            ".bk-confirm-actions",
            ".cert-tab-bar",
            "overflow-wrap: anywhere",
        })
        {
            responsiveScreensCss.Should().Contain(cssRule);
        }

        html.Should().Contain("href=\"/css/responsive-screens.css\"");
        foreach (string htmlMarker in new[]
        {
            "vfs-split-grid",
            "users-table",
            "groups-table",
            "acls-table",
            "quotas-table",
            "certs-table",
            "admins-table",
            "admin-sessions-table",
            "passkeys-table",
            "backup-files-table",
            "modules-restart-row",
            "スマートフォン・タブレットからのモバイル操作",
        })
        {
            html.Should().Contain(htmlMarker);
        }

        string usersGroupsJs = File.ReadAllText(Path.Combine(webRoot, "js", "users-groups.js"), Encoding.UTF8);
        usersGroupsJs.Should().Contain("setAttribute('data-label', 'ユーザー名')");
        usersGroupsJs.Should().Contain("setAttribute('data-label', 'グループ名')");

        string adminsJs = File.ReadAllText(Path.Combine(webRoot, "js", "admins.js"), Encoding.UTF8);
        adminsJs.Should().Contain("data-label=\"ロール\"");
        adminsJs.Should().Contain("setAttribute('data-label', 'クライアント種別')");
        adminsJs.Should().Contain("data-label=\"デバイス名\"");
        adminsJs.Should().Contain("admin-row-actions");

        string vfsAclQuotasJs = File.ReadAllText(Path.Combine(webRoot, "js", "vfs-acl-quotas.js"), Encoding.UTF8);
        vfsAclQuotasJs.Should().Contain("data-label=\"仮想パス\"");
        vfsAclQuotasJs.Should().Contain("data-label=\"上限容量\"");

        string certificatesJs = File.ReadAllText(Path.Combine(webRoot, "js", "certificates.js"), Encoding.UTF8);
        certificatesJs.Should().Contain("data-label=\"ドメイン (CN / SAN)\"");
        certificatesJs.Should().Contain("data-label=\"有効期限(残り日数)\"");

        string backupsJs = File.ReadAllText(Path.Combine(webRoot, "js", "backups.js"), Encoding.UTF8);
        backupsJs.Should().Contain("data-label=\"ファイル名\"");
        backupsJs.Should().Contain("data-label=\"種別\"");

        string modulesJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules.js"), Encoding.UTF8);
        modulesJs.Should().Contain("module-card");
        modulesJs.Should().Contain("module-edit-panel");
        modulesJs.Should().Contain("module-edit-actions");
    }

    /// <summary>
    /// [UT_WEBUI_MOD_UX_001_ModuleSettingsHaveJapaneseLabelsTooltipsAndPolicyTones]
    /// Web UI（<c>modules-editors.js</c> / <c>modules.js</c> / CSS）および Desktop XAML の全モジュール設定画面で、
    /// 日本語ラベル・ホバー/タップ対応ツールチップ・拒否(赤)/許可(緑)の色分け・閲覧専用モード・インライン <c>&lt;style&gt;</c>/<c>&lt;script&gt;</c> ゼロが維持されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MOD_UX_001_ModuleSettingsHaveJapaneseLabelsTooltipsAndPolicyTones()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string componentsCss = File.ReadAllText(Path.Combine(webRoot, "css", "components.css"), Encoding.UTF8);
        string responsiveScreensCss = File.ReadAllText(Path.Combine(webRoot, "css", "responsive-screens.css"), Encoding.UTF8);
        string modulesEditorsJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules-editors.js"), Encoding.UTF8);
        string modulesJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules.js"), Encoding.UTF8);
        string authJs = File.ReadAllText(Path.Combine(webRoot, "js", "auth.js"), Encoding.UTF8);

        WebUiTestAssetLoader.ExtractInlineStyleBlocks(html).Should().BeEmpty();
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(html).Should().BeEmpty();

        // 日本語ラベル・ClamAV ポリシー文言
        foreach (string expectedLabel in new[]
        {
            "通知先 Webhook URL",
            "署名シークレット (任意)",
            "送信タイムアウト (秒)",
            "平文 HTTP 接続を許可する (開発・検証用)",
            "接続先ホスト",
            "接続先ポート",
            "Unix ドメインソケットパス (任意)",
            "接続・スキャンタイムアウト (秒)",
            "スキャン障害時の動作",
            "最大スキャンサイズ (バイト)",
            "最大サイズ超過時の動作",
            "転送チャンクサイズ (バイト)",
            "アップロードを拒否(安全側)",
            "スキャンせずアップロードを許可",
            "上限超過ファイルを拒否",
            "スキャンをスキップして許可",
            "既定エンドポイント URL (任意)",
            "既定リージョン",
            "既定シークレットアクセスキー (任意)",
            "マルチパート開始しきい値 (バイト)",
            "マルチパート分割サイズ (バイト・最小 5 MiB)",
            "ディレクトリ移動の最大オブジェクト数",
            "接続暗号化方式",
            "自己署名・未検証の証明書を許可する",
            "ベース DN (検索起点)",
            "バインド DN (任意・サービスアカウント)",
            "バインドパスワード (任意)",
            "ログイン必須グループ (任意)",
            "モジュール設定 (JSON 形式)",
        })
        {
            modulesEditorsJs.Should().Contain(expectedLabel);
        }

        // ツールチップとアクセシビリティ・body 直下 fixed ポータル配置・タップ開閉
        modulesEditorsJs.Should().Contain("module-help-tip-wrap");
        modulesEditorsJs.Should().Contain("module-help-btn");
        modulesEditorsJs.Should().Contain("module-help-popover");
        modulesEditorsJs.Should().Contain("module-help-tooltip-popover");
        modulesEditorsJs.Should().Contain("document.body.appendChild");
        modulesEditorsJs.Should().Contain("hideModuleHelpTooltip");
        modulesEditorsJs.Should().Contain("computeModuleTooltipSafeBounds");
        modulesEditorsJs.Should().Contain("getBoundingClientRect");
        modulesEditorsJs.Should().Contain("dataset.tooltip");
        modulesEditorsJs.Should().Contain("addEventListener('scroll'");
        modulesEditorsJs.Should().Contain("addEventListener('resize'");
        modulesEditorsJs.Should().Contain("role', 'tooltip'");
        modulesEditorsJs.Should().Contain("aria-expanded");
        modulesEditorsJs.Should().Contain("aria-describedby");
        modulesEditorsJs.Should().Contain("is-open");
        modulesEditorsJs.Should().NotContain("--tip-shift");
        authJs.Should().Contain("hideModuleHelpTooltip");
        modulesJs.Should().Contain("hideModuleHelpTooltip");

        // 拒否(赤)/許可(緑)トーン定義と閲覧専用モード
        modulesEditorsJs.Should().Contain("policy-tone-deny");
        modulesEditorsJs.Should().Contain("policy-tone-allow");
        modulesEditorsJs.Should().Contain("policy-badge");
        modulesEditorsJs.Should().Contain("policy-select");
        modulesJs.Should().Contain("設定詳細を表示");
        modulesJs.Should().Contain("閲覧専用 (変更は最高管理者のみ可能)");
        componentsCss.Should().Contain(".policy-badge.policy-tone-deny");
        componentsCss.Should().Contain(".policy-badge.policy-tone-allow");
        componentsCss.Should().Contain("select.policy-select.policy-tone-deny");
        componentsCss.Should().Contain("select.policy-select.policy-tone-allow");
        componentsCss.Should().Contain(".module-help-popover { position: fixed;");
        componentsCss.Should().Contain(".module-help-popover.is-open");
        componentsCss.Should().NotContain(".module-help-tip-wrap:hover .module-help-popover");
        componentsCss.Should().NotContain(".module-help-tip-wrap.is-open .module-help-popover");
        componentsCss.Should().NotContain("--tip-shift");
        responsiveScreensCss.Should().Contain(".module-help-btn::after");

        // Desktop MainWindow.axaml 同期検証
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("スキャン障害時の動作");
        axaml.Should().Contain("最大サイズ超過時の動作");
        axaml.Should().Contain("ClamAvFailurePolicyDisplayOptions");
        axaml.Should().Contain("ClamAvMaxScanSizePolicyDisplayOptions");
        axaml.Should().Contain("ClamAvFailurePolicyBadgeText");
        axaml.Should().Contain("ClamAvMaxScanSizePolicyAccentBorder");
        axaml.Should().Contain("ToolTip.Tip=");
        axaml.Should().Contain("ToolTip.ShowOnDisabled=\"True\"");
        axaml.Should().Contain("IsReadOnly=\"{Binding IsReadOnlyMode}\"");
        axaml.Should().Contain("閲覧専用 (変更は最高管理者のみ可能)");
    }

    /// <summary>
    /// [UT_WEBUI_EOL_001_IndexHtml_UsesConsistentCrLfWithoutBareLf]
    /// <c>wwwroot</c> 配下の全テキストアセット（HTML / CSS / JS）の改行コードが CRLF に統一されており、単独の LF や単独の CR が混在していないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_EOL_001_IndexHtml_UsesConsistentCrLfWithoutBareLf()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        foreach (string assetPath in WebUiTestAssetLoader.EnumerateTextAssetPaths())
        {
            string relPath = Path.GetRelativePath(webRoot, assetPath).Replace('\\', '/');
            byte[] bytes = File.ReadAllBytes(assetPath);

            int crlfCount = 0;
            int bareLfLine = -1;
            int bareCrLine = -1;
            int line = 1;
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b == (byte)'\n')
                {
                    if (i == 0 || bytes[i - 1] != (byte)'\r')
                    {
                        bareLfLine = line;
                        break;
                    }

                    crlfCount++;
                    line++;
                }
                else if (b == (byte)'\r')
                {
                    if (i + 1 >= bytes.Length || bytes[i + 1] != (byte)'\n')
                    {
                        bareCrLine = line;
                        break;
                    }
                }
            }

            crlfCount.Should().BeGreaterThan(0, $"wwwroot/{relPath} には CRLF 改行が存在する必要があります");
            bareLfLine.Should().Be(-1, $"wwwroot/{relPath} に \\r を伴わない単独の LF が混在してはいけません");
            bareCrLine.Should().Be(-1, $"wwwroot/{relPath} に \\n を伴わない単独の CR が混在してはいけません");
        }
    }

    /// <summary>
    /// [UT_WEBUI_NO_SCR_001_IndexHtmlAndMainWindowAxaml_HaveNoUserFacingScrIdsOrRawJsonDumps]
    /// Web UI アセット全体（<c>index.html</c> / CSS / JS）および <c>MainWindow.axaml</c> のユーザー向け表示テキストに <c>SCR-***</c> 識別子および残存生 JSON ダンプ要素が含まれないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_NO_SCR_001_IndexHtmlAndMainWindowAxaml_HaveNoUserFacingScrIdsOrRawJsonDumps()
    {
        string indexPath = WebUiTestAssetLoader.FindIndexHtmlPath();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string combinedSource = WebUiTestAssetLoader.LoadCombinedWebUiSource();

        // 1) HTML テキストノード（<script>/<style>/HTML コメント/HTML タグ除外後）に SCR-\d{3} が 0 件であること
        string withoutScriptAndStyle = Regex.Replace(
            html,
            @"<(script|style)\b[^>]*>[\s\S]*?</\1>",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        string withoutHtmlComments = Regex.Replace(
            withoutScriptAndStyle,
            @"<!--[\s\S]*?-->",
            string.Empty,
            RegexOptions.CultureInvariant);
        string visibleHtmlText = Regex.Replace(
            withoutHtmlComments,
            @"<[^>]+>",
            " ",
            RegexOptions.CultureInvariant);

        MatchCollection htmlMatches = Regex.Matches(visibleHtmlText, @"SCR-\d{3}", RegexOptions.CultureInvariant);
        htmlMatches.Count.Should().Be(
            0,
            $"Web UI の表示テキストに開発用識別子 SCR-*** が残存しています: {string.Join(", ", htmlMatches.Select(m => m.Value))}");

        // 2) 全 JS（インラインおよび外部 /js/*.js）内の UI 文言リテラル（コメント除く）にも "SCR-*** <名称>" / "(SCR-***)" が含まれないこと
        string jsCombined = WebUiTestAssetLoader.LoadAllJs();
        string jsNoComments = Regex.Replace(jsCombined, @"/\*[\s\S]*?\*/|//[^\r\n]*", string.Empty, RegexOptions.CultureInvariant);
        Regex.IsMatch(jsNoComments, @"['""`][^'""`]*SCR-\d{3}\s+|['""`][^'""`]*[（(]SCR-\d{3}[）)]", RegexOptions.CultureInvariant)
            .Should().BeFalse("JavaScript の UI 文言リテラル内に SCR-*** 表記を残してはいけません");

        // 3) 撤廃済み生 JSON 表示要素・出力関数が残存しないこと
        foreach (string obsolete in new[]
        {
            "id=\"bs-out\"",
            "id=\"login-out\"",
            "id=\"gc-raw-json\"",
            "id=\"settings-out\"",
            "id=\"admins-out\"",
            "id=\"audit-out\"",
            "Raw JSON レスポンスを表示",
            "詳細(Raw JSON)を表示",
            "const out =",
        })
        {
            combinedSource.Should().NotContain(obsolete, $"廃止した生 JSON 表示要素 '{obsolete}' が残存しています");
        }

        // 4) Desktop MainWindow.axaml の XAML コメント除外後の表示テキストにも SCR-*** や Raw JSON が含まれないこと
        string axamlPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(indexPath)!,
            "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        File.Exists(axamlPath).Should().BeTrue($"MainWindow.axaml must exist at {axamlPath}");
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        string axamlNoComments = Regex.Replace(axaml, @"<!--[\s\S]*?-->", string.Empty, RegexOptions.CultureInvariant);
        MatchCollection axamlScrMatches = Regex.Matches(axamlNoComments, @"SCR-\d{3}", RegexOptions.CultureInvariant);
        axamlScrMatches.Count.Should().Be(
            0,
            $"Desktop XAML の表示要素に SCR-*** が残存しています: {string.Join(", ", axamlScrMatches.Select(m => m.Value))}");
        axamlNoComments.Should().NotContain("Raw JSON");
    }

    /// <summary>
    /// [UT_WEBUI_SETUP_001_InitialSetupUsesUnifiedWordingAndSkipsPasskeyStep]
    /// 初回セットアップ画面(Web UI / Desktop XAML)で文言が「初回セットアップ」へ統一され、Step 1 のパスキー登録が除外されていること、およびログイン後のパスキー管理機能が維持されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SETUP_001_InitialSetupUsesUnifiedWordingAndSkipsPasskeyStep()
    {
        string indexPath = WebUiTestAssetLoader.FindIndexHtmlPath();
        string source = WebUiTestAssetLoader.LoadCombinedWebUiSource();

        source.Should().Contain(">初回セットアップ</button>");
        source.Should().NotContain("初回ブートストラップ");
        source.Should().NotContain("btn-bs-register-passkey");
        source.Should().NotContain("registerBootstrapPasskey");
        source.Should().Contain("verifyBootstrapMfa()");
        source.Should().Contain("goSetupStep(2)");
        source.Should().Contain("function registerPasskey(");

        string axamlPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(indexPath)!,
            "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().NotContain("初回ブートストラップ");
        axaml.Should().NotContain("RegisterBootstrapPasskeyCommand");
        axaml.Should().Contain("RegisterPasskeyCommand");
    }

    /// <summary>
    /// [UT_WEBUI_DASH_001_OsServiceAndMaintenanceWording]
    /// ダッシュボードの OS サービス登録案内が OS 種別・推奨コマンドに基づいて切り替わり、メンテナンス／停止セクションの文言が分かりやすい表現へ統一されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_DASH_001_OsServiceAndMaintenanceWording()
    {
        string indexPath = WebUiTestAssetLoader.FindIndexHtmlPath();
        string source = WebUiTestAssetLoader.LoadCombinedWebUiSource();

        source.Should().Contain("id=\"dash-service-install-desc\"");
        source.Should().Contain("d.osPlatform");
        source.Should().Contain("d.serviceInstallCommand");
        source.Should().Contain("PowerShell");
        source.Should().NotContain(".toLowerCase() === 'jinraiftpd'");

        source.Should().Contain("メンテナンスモード &amp; サーバー再起動 / 停止");
        source.Should().Contain("メンテナンスモード切替");
        source.Should().Contain("安全なサーバー停止");
        source.Should().Contain("サーバーを安全に停止");
        source.Should().Contain("サーバー停止処理中");
        source.Should().NotContain("メンテナンスモード &amp; グレースフル停止");
        source.Should().NotContain("メンテナンスモード切替(ドレイン)");
        source.Should().NotContain("グレースフル停止を実行");
        source.Should().NotContain("安全停止判定");
        source.Should().NotContain("通常稼働中(停止前にメンテナンス切替推奨)");

        string axamlPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(indexPath)!,
            "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("OS サービス登録案内(コンソール起動中)");
        axaml.Should().Contain("OsServiceInstallCommandDisplay");
        axaml.Should().Contain("メンテナンスモード &amp; サーバー再起動 / 停止");
        axaml.Should().Contain("メンテナンスモード切替");
        axaml.Should().Contain("安全なサーバー停止");
        axaml.Should().Contain("サーバーを安全に停止");
        axaml.Should().NotContain("メンテナンスモード &amp; グレースフル停止");
        axaml.Should().NotContain("メンテナンスモード切替(ドレイン)");
        axaml.Should().NotContain("グレースフル停止を実行");
        axaml.Should().NotContain("安全停止判定");
    }

    /// <summary>
    /// [UT_WEBUI_JS_002_ValidatorCatchesSyntaxErrorsAndAllowsComplexValidJs]
    /// JS 構文検証器が未閉鎖波括弧・未閉鎖テンプレート文字列・括弧不一致・重複関数宣言・トップレベル const/let 重複宣言を正確に検出し、複雑な正規表現や入れ子テンプレートを誤検知しないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_JS_002_ValidatorCatchesSyntaxErrorsAndAllowsComplexValidJs()
    {
        // 1) 未閉鎖の関数波括弧（SCR-041 で発生した実障害パターン）
        const string unclosedBraceJs = """
            function showCertFeedback(msg, isError = false) {
            let x = 1;
            function other() {
              return x;
            }
            """;
        ValidateJavaScript(unclosedBraceJs, 1).Should().Contain(e => e.Contains("未閉鎖") && e.Contains('{'));

        // 2) 未閉鎖テンプレートリテラル
        ValidateJavaScript("const s = `hello ${name;", 1)
            .Should().NotBeEmpty();

        // 3) 未閉鎖文字列リテラル
        ValidateJavaScript("const s = 'unterminated\nconst y = 1;", 1)
            .Should().NotBeEmpty();

        // 4) 括弧の不一致
        ValidateJavaScript("const a = ([1, 2)];", 1)
            .Should().Contain(e => e.Contains("不一致") || e.Contains("対応"));

        // 5) トップレベル関数名の重複宣言
        const string duplicateFuncJs = """
            function dup() { return 1; }
            function dup() { return 2; }
            """;
        ValidateJavaScript(duplicateFuncJs, 1)
            .Should().Contain(e => e.Contains("重複") && e.Contains("dup"));

        // 6) トップレベル const / let の重複宣言（分割ファイル間の衝突検知）
        const string duplicateConstLetJs = """
            const apiBase = '/api/v1';
            let currentUser = null;
            const apiBase = '/api/v2';
            let currentUser = 'admin';
            """;
        IReadOnlyList<string> dupErrors = ValidateJavaScript(duplicateConstLetJs, 1);
        dupErrors.Should().Contain(e => e.Contains("重複") && e.Contains("apiBase"));
        dupErrors.Should().Contain(e => e.Contains("重複") && e.Contains("currentUser"));

        // 7) 正常な複雑構文（コメント内 {、除算 /、文字クラス付き正規表現 /.../、入れ子テンプレートリテラル、関数内同名 const/let）
        const string validComplexJs = """
            // comment with unclosed { and 'quote'
            /* block comment with `backtick` and ( */
            const shared = 1;
            function parseDomain(x, y) {
              const shared = 2;
              const ratio = x / y;
              const re = /^[a-z0-9\/_-]+(?:\.[a-z]+)+$/i;
              const msg = `outer ${`inner ${ratio > 0 ? re.test(x) : false}`}`;
              return { msg, ratio, shared };
            }
            """;
        ValidateJavaScript(validComplexJs, 1).Should().BeEmpty();
    }

    /// <summary>
    /// [ValidateJavaScript] ECMAScript 字句規則（コメント・文字列・入れ子テンプレート式・正規表現・除算・括弧対・トップレベル重複関数）に基づき構文エラーを検出します。
    /// </summary>
    /// <param name="source">検証対象の JavaScript ソースコード。</param>
    /// <param name="htmlStartLine">HTML 内での開始行番号（1 始まり）。</param>
    /// <returns>検出された構文エラーメッセージ一覧。</returns>
    private static IReadOnlyList<string> ValidateJavaScript(string source, int htmlStartLine)
    {
        var errors = new List<string>();
        var stack = new Stack<DelimiterFrame>();
        var topLevelFunctions = new HashSet<string>(StringComparer.Ordinal);
        var topLevelBindings = new HashSet<string>(StringComparer.Ordinal);

        int len = source.Length;
        int i = 0;
        int line = htmlStartLine;
        int col = 1;
        bool canStartRegex = true;

        void Advance(int count = 1)
        {
            for (int k = 0; k < count && i < len; k++)
            {
                if (source[i] == '\n')
                {
                    line++;
                    col = 1;
                }
                else
                {
                    col++;
                }

                i++;
            }
        }

        void ScanTemplateText()
        {
            int tplStartLine = line;
            int tplStartCol = col;
            while (i < len)
            {
                char ch = source[i];
                if (ch == '\\')
                {
                    Advance();
                    if (i < len)
                    {
                        if (source[i] == '\r' && i + 1 < len && source[i + 1] == '\n')
                        {
                            Advance(2);
                        }
                        else
                        {
                            Advance();
                        }
                    }
                    continue;
                }

                if (ch == '`')
                {
                    Advance();
                    canStartRegex = false;
                    return;
                }

                if (ch == '$' && i + 1 < len && source[i + 1] == '{')
                {
                    int exprLine = line;
                    int exprCol = col;
                    Advance(2);
                    stack.Push(new DelimiterFrame('{', exprLine, exprCol, IsTemplateExpr: true));
                    canStartRegex = true;
                    return;
                }

                Advance();
            }

            errors.Add($"line {tplStartLine}:{tplStartCol}: 未閉鎖のテンプレートリテラル (`) が検出されました。");
        }

        while (i < len)
        {
            char c = source[i];

            if (char.IsWhiteSpace(c))
            {
                Advance();
                continue;
            }

            // 行コメント
            if (c == '/' && i + 1 < len && source[i + 1] == '/')
            {
                Advance(2);
                while (i < len && source[i] != '\n')
                {
                    Advance();
                }
                continue;
            }

            // ブロックコメント
            if (c == '/' && i + 1 < len && source[i + 1] == '*')
            {
                int startL = line;
                int startC = col;
                Advance(2);
                bool closed = false;
                while (i < len)
                {
                    if (source[i] == '*' && i + 1 < len && source[i + 1] == '/')
                    {
                        Advance(2);
                        closed = true;
                        break;
                    }
                    Advance();
                }

                if (!closed)
                {
                    errors.Add($"line {startL}:{startC}: 未閉鎖のブロックコメント (/* */) が検出されました。");
                }
                continue;
            }

            // 文字列リテラル
            if (c is '\'' or '"')
            {
                char quote = c;
                int startL = line;
                int startC = col;
                Advance();
                bool closed = false;
                while (i < len)
                {
                    char ch = source[i];
                    if (ch == '\\')
                    {
                        Advance();
                        if (i < len)
                        {
                            if (source[i] == '\r' && i + 1 < len && source[i + 1] == '\n')
                            {
                                Advance(2);
                            }
                            else
                            {
                                Advance();
                            }
                        }
                        continue;
                    }

                    if (ch == '\r' || ch == '\n')
                    {
                        break;
                    }

                    if (ch == quote)
                    {
                        Advance();
                        closed = true;
                        break;
                    }

                    Advance();
                }

                if (!closed)
                {
                    errors.Add($"line {startL}:{startC}: 未閉鎖の文字列リテラル ({quote}) が検出されました。");
                }

                canStartRegex = false;
                continue;
            }

            // テンプレートリテラル開始
            if (c == '`')
            {
                Advance();
                ScanTemplateText();
                continue;
            }

            // 正規表現リテラルまたは除算演算子
            if (c == '/')
            {
                if (canStartRegex)
                {
                    int startL = line;
                    int startC = col;
                    Advance();
                    bool inCharClass = false;
                    bool closed = false;
                    while (i < len)
                    {
                        char ch = source[i];
                        if (ch == '\\')
                        {
                            Advance();
                            if (i < len && source[i] != '\n' && source[i] != '\r')
                            {
                                Advance();
                            }
                            continue;
                        }

                        if (ch == '\r' || ch == '\n')
                        {
                            break;
                        }

                        if (ch == '[' && !inCharClass)
                        {
                            inCharClass = true;
                            Advance();
                            continue;
                        }

                        if (ch == ']' && inCharClass)
                        {
                            inCharClass = false;
                            Advance();
                            continue;
                        }

                        if (ch == '/' && !inCharClass)
                        {
                            Advance();
                            while (i < len && char.IsLetter(source[i]))
                            {
                                Advance();
                            }
                            closed = true;
                            break;
                        }

                        Advance();
                    }

                    if (!closed)
                    {
                        errors.Add($"line {startL}:{startC}: 未閉鎖の正規表現リテラル (/.../) が検出されました。");
                    }

                    canStartRegex = false;
                    continue;
                }

                Advance();
                if (i < len && source[i] == '=')
                {
                    Advance();
                }

                canStartRegex = true;
                continue;
            }

            // 開き括弧
            if (c is '{' or '(' or '[')
            {
                stack.Push(new DelimiterFrame(c, line, col, IsTemplateExpr: false));
                Advance();
                canStartRegex = true;
                continue;
            }

            // 閉じ括弧
            if (c is '}' or ')' or ']')
            {
                int closeL = line;
                int closeC = col;
                char expectedOpen = c switch
                {
                    '}' => '{',
                    ')' => '(',
                    ']' => '[',
                    _ => '\0',
                };

                if (stack.Count == 0)
                {
                    errors.Add($"line {closeL}:{closeC}: 対応する開き括弧のない '{c}' が検出されました。");
                    Advance();
                    canStartRegex = c == '}';
                    continue;
                }

                DelimiterFrame top = stack.Pop();
                if (top.OpenChar != expectedOpen)
                {
                    errors.Add($"line {closeL}:{closeC}: 括弧の不一致が検出されました。line {top.Line}:{top.Column} の '{top.OpenChar}' に対して '{c}' が閉じられています。");
                    Advance();
                    canStartRegex = c == '}';
                    continue;
                }

                Advance();
                if (top.IsTemplateExpr)
                {
                    ScanTemplateText();
                }
                else
                {
                    canStartRegex = c == '}';
                }
                continue;
            }

            // 識別子・キーワード（function 重複宣言検出を含む）
            if (char.IsLetter(c) || c == '_' || c == '$')
            {
                int identStart = i;
                int identLine = line;
                int identCol = col;
                while (i < len && (char.IsLetterOrDigit(source[i]) || source[i] is '_' or '$'))
                {
                    Advance();
                }

                string ident = source[identStart..i];
                if (ident == "function" && stack.Count == 0)
                {
                    string? funcName = PeekDeclaredFunctionName(source, i);
                    if (!string.IsNullOrEmpty(funcName) && !topLevelFunctions.Add(funcName))
                    {
                        errors.Add($"line {identLine}:{identCol}: トップレベル関数 '{funcName}' が重複宣言されています。");
                    }
                }
                else if (ident is "const" or "let" && stack.Count == 0)
                {
                    string? bindingName = PeekDeclaredBindingName(source, i);
                    if (!string.IsNullOrEmpty(bindingName) && !topLevelBindings.Add(bindingName))
                    {
                        errors.Add($"line {identLine}:{identCol}: トップレベル {ident} 変数 '{bindingName}' が重複宣言されています。");
                    }
                }

                canStartRegex = RegexPrecedingKeywords.Contains(ident);
                continue;
            }

            // 数値リテラル
            if (char.IsDigit(c))
            {
                while (i < len && (char.IsLetterOrDigit(source[i]) || source[i] is '.' or '_'))
                {
                    Advance();
                }

                canStartRegex = false;
                continue;
            }

            // その他演算子・区切り文字
            if (c == '+' && i + 1 < len && source[i + 1] == '+')
            {
                Advance(2);
                canStartRegex = false;
                continue;
            }

            if (c == '-' && i + 1 < len && source[i + 1] == '-')
            {
                Advance(2);
                canStartRegex = false;
                continue;
            }

            if (c == '=' && i + 1 < len && source[i + 1] == '>')
            {
                Advance(2);
                canStartRegex = true;
                continue;
            }

            Advance();
            canStartRegex = c != '.';
        }

        while (stack.Count > 0)
        {
            DelimiterFrame unclosed = stack.Pop();
            string kind = unclosed.IsTemplateExpr ? "${...}" : $"'{unclosed.OpenChar}'";
            errors.Add($"line {unclosed.Line}:{unclosed.Column}: EOF 到達時に未閉鎖の {kind} が残っています。");
        }

        return errors;
    }

    /// <summary>
    /// [PeekDeclaredFunctionName] <c>function</c> キーワード直後から関数宣言名を読み取ります（無名関数の場合は null）。
    /// </summary>
    private static string? PeekDeclaredFunctionName(string source, int indexAfterFunctionKeyword)
    {
        int p = indexAfterFunctionKeyword;
        int n = source.Length;
        while (p < n && char.IsWhiteSpace(source[p])) p++;
        if (p < n && source[p] == '*')
        {
            p++;
            while (p < n && char.IsWhiteSpace(source[p])) p++;
        }

        if (p >= n || !(char.IsLetter(source[p]) || source[p] is '_' or '$'))
        {
            return null;
        }

        int start = p;
        while (p < n && (char.IsLetterOrDigit(source[p]) || source[p] is '_' or '$'))
        {
            p++;
        }

        string name = source[start..p];
        while (p < n && char.IsWhiteSpace(source[p])) p++;
        return p < n && source[p] == '(' ? name : null;
    }

    /// <summary>
    /// [PeekDeclaredBindingName] トップレベル <c>const</c> / <c>let</c> キーワード直後の単一識別子名を読み取ります（分割代入等は null）。
    /// </summary>
    private static string? PeekDeclaredBindingName(string source, int indexAfterKeyword)
    {
        int p = indexAfterKeyword;
        int n = source.Length;
        while (p < n && char.IsWhiteSpace(source[p])) p++;
        if (p >= n || !(char.IsLetter(source[p]) || source[p] is '_' or '$'))
        {
            return null;
        }

        int start = p;
        while (p < n && (char.IsLetterOrDigit(source[p]) || source[p] is '_' or '$'))
        {
            p++;
        }

        return source[start..p];
    }

    /// <summary>
    /// [UT_WEBUI_JS_DOCS_001_HelpDocsButtonsUseEventListenersAndNoInlineHandlers]
    /// SCR-050 のドキュメント導線ボタンがインライン <c>onclick</c> を使わず <c>addEventListener</c> で結線されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_JS_DOCS_001_HelpDocsButtonsUseEventListenersAndNoInlineHandlers()
    {
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string allJs = WebUiTestAssetLoader.LoadAllJs();

        html.Should().Contain("id=\"help-docs-card\"");
        html.Should().Contain("id=\"btn-docs-online\"");
        html.Should().Contain("id=\"btn-docs-glossary\"");
        html.Should().Contain("id=\"btn-docs-local\"");
        html.Should().Contain("id=\"docs-local-hint\"");
        html.Should().Contain("id=\"docs-missing-actions\"");
        html.Should().Contain("id=\"btn-docs-release\"");
        html.Should().Contain("id=\"btn-docs-copy-datadir\"");
        html.Should().Contain("id=\"docs-action-feedback\"");
        html.Should().NotContain("jinraiftpd-docs-vX.Y.Z.zip");
        html.Should().NotContain("btn-docs-online\" onclick=");
        html.Should().NotContain("btn-docs-glossary\" onclick=");
        html.Should().NotContain("btn-docs-local\" onclick=");
        html.Should().NotContain("btn-docs-release\" onclick=");
        html.Should().NotContain("btn-docs-copy-datadir\" onclick=");
        html.Should().NotContain("onclick=\"openOnlineDocs");
        html.Should().NotContain("onclick=\"openGlossaryDocs");
        html.Should().NotContain("onclick=\"openLocalDocs");
        html.Should().NotContain("onclick=\"openDocsReleasePage");
        html.Should().NotContain("onclick=\"copyDataDirectoryPath");

        string maintenanceJs = File.ReadAllText(
            Path.Combine(WebUiTestAssetLoader.FindWebRootDirectory(), "js", "maintenance.js"),
            Encoding.UTF8);
        maintenanceJs.Should().NotContain("${dataDir}/docs");
        maintenanceJs.Should().Contain("function isSafeReleasePageUrl(");
        maintenanceJs.Should().Contain("function openDocsReleasePage(");
        maintenanceJs.Should().Contain("function copyDataDirectoryPath(");
        maintenanceJs.Should().Contain("d.localDocsArchiveFileName");
        maintenanceJs.Should().Contain("d.localDocsInstallDirectory");

        allJs.Should().Contain("function isSafeOnlineDocsUrl(");
        allJs.Should().Contain("function openOnlineDocs(");
        allJs.Should().Contain("function openGlossaryDocs(");
        allJs.Should().Contain("function openLocalDocs(");
        allJs.Should().Contain("document.getElementById('btn-docs-online')");
        allJs.Should().Contain("document.getElementById('btn-docs-glossary')");
        allJs.Should().Contain("document.getElementById('btn-docs-local')");
        allJs.Should().Contain("document.getElementById('btn-docs-release')");
        allJs.Should().Contain("document.getElementById('btn-docs-copy-datadir')");
    }

    /// <summary>
    /// [UT_WEBUI_MOD_LOGFORWARDER_001_LogForwarderUiHasJapaneseLabelsAndDesktopBindings]
    /// SIEM &amp; ログ転送モジュールの Web UI 編集フォーム・接続テストボタン・Desktop XAML バインディング整合性を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MOD_LOGFORWARDER_001_LogForwarderUiHasJapaneseLabelsAndDesktopBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string lfJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules-editor-logforwarder.js"), Encoding.UTF8);
        string modulesJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules.js"), Encoding.UTF8);

        lfJs.Should().Contain("function buildLogForwarderModuleEditorFields(");
        lfJs.Should().Contain("Syslog 転送");
        lfJs.Should().Contain("SIEM HTTP 転送");
        lfJs.Should().Contain("Windows イベントログ出力");
        lfJs.Should().Contain("平文拒否");
        lfJs.Should().Contain("平文許可");
        lfJs.Should().NotContain(".innerHTML");

        modulesJs.Should().Contain("jinrai.observability.logforwarder");
        modulesJs.Should().Contain("btn-logforwarder-test");
        modulesJs.Should().Contain("testLogForwarderHealth");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("IsLogForwarderModule");
        axaml.Should().Contain("TestLogForwarderCommand");
        axaml.Should().Contain("EditLfSyslogHost");
        axaml.Should().Contain("EditLfSiemEndpointUrl");
        axaml.Should().Contain("EditLfWinLogSourceName");
    }

    /// <summary>
    /// [UT_WEBUI_MOD_METRICS_001_MetricsUiHasJapaneseLabelsAndDesktopBindings]
    /// 監視メトリクス連携モジュールの Web UI 編集フォーム・接続テストボタン・Desktop XAML バインディング整合性を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MOD_METRICS_001_MetricsUiHasJapaneseLabelsAndDesktopBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string metricsJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules-editor-metrics.js"), Encoding.UTF8);
        string modulesJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules.js"), Encoding.UTF8);

        metricsJs.Should().Contain("function buildMetricsModuleEditorFields(");
        metricsJs.Should().Contain("Prometheus / OpenMetrics");
        metricsJs.Should().Contain("Zabbix Trapper");
        metricsJs.Should().Contain("認証必須");
        metricsJs.Should().Contain("認証なし");
        metricsJs.Should().Contain("平文拒否");
        metricsJs.Should().Contain("平文許可");
        metricsJs.Should().NotContain(".innerHTML");

        modulesJs.Should().Contain("jinrai.observability.metrics");
        modulesJs.Should().Contain("btn-metrics-test");
        modulesJs.Should().Contain("testMetricsHealth");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("IsMetricsModule");
        axaml.Should().Contain("TestMetricsCommand");
        axaml.Should().Contain("EditMetPromPath");
        axaml.Should().Contain("EditMetPromBearerToken");
        axaml.Should().Contain("EditMetZabbixServerHost");
        axaml.Should().Contain("EditMetAllowPlaintextZabbix");
    }

    /// <summary>
    /// [UT_WEBUI_DASH_MULTISELECT_001_ServerBrowserSupportsMultiSelectAndBulkKickWithoutInlineHandlers]
    /// Web UI の SERVER BROWSER が Ctrl/Shift 複数選択・選択維持・一括 Kick・user-select: none を備え、インライン onclick を含まないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_DASH_MULTISELECT_001_ServerBrowserSupportsMultiSelectAndBulkKickWithoutInlineHandlers()
    {
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string dashJs = File.ReadAllText(Path.Combine(webRoot, "js", "dashboard.js"), Encoding.UTF8);
        string appJs = File.ReadAllText(Path.Combine(webRoot, "js", "app.js"), Encoding.UTF8);
        string componentsCss = File.ReadAllText(Path.Combine(webRoot, "css", "components.css"), Encoding.UTF8);

        html.Should().Contain("id=\"btn-dash-kick\"");
        html.Should().Contain("id=\"btn-dash-context-kick\"");
        html.Should().Contain("id=\"dash-kick-feedback\"");
        html.Should().NotContain("onclick=\"kickSelectedSession()");
        html.Should().NotContain("onclick=\"kickContextSession()");

        dashJs.Should().Contain("dashSelectedSessionIds");
        dashJs.Should().Contain("function handleDashboardClientClick(");
        dashJs.Should().Contain("ev.ctrlKey || ev.metaKey");
        dashJs.Should().Contain("ev.shiftKey");
        dashJs.Should().Contain("function kickSessionsByTokens(");
        dashJs.Should().Contain("セッション強制切断 (Kick / ${count} 件)");
        dashJs.Should().Contain("件のセッションを強制切断 (Kick) しました。");
        dashJs.Should().Contain("件に失敗しました。");
        dashJs.Should().NotContain("onclick=\"selectDashboardNode(");
        dashJs.Should().NotContain("onclick=\"event.stopPropagation(); kickSessionByToken(");

        appJs.Should().Contain("document.getElementById('btn-dash-kick')");
        appJs.Should().Contain("document.getElementById('btn-dash-context-kick')");

        componentsCss.Should().Contain("user-select: none");
        componentsCss.Should().Contain(".dash-tree-client.selected");
    }

    /// <summary>
    /// [UT_WEBUI_SFTP_001_SftpSettingsHostKeysUserSshKeysAndDashboardProtocol]
    /// Web UI の SFTP サーバー設定・SSH ホスト鍵管理・ユーザー別 SSH 公開鍵管理・ダッシュボードプロトコル表示、
    /// インライン <c>onclick</c> 禁止・<c>.innerHTML</c> 禁止、および Desktop AXAML バインディング整合性を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SFTP_001_SftpSettingsHostKeysUserSshKeysAndDashboardProtocol()
    {
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string sftpJs = File.ReadAllText(Path.Combine(webRoot, "js", "sftp-keys.js"), Encoding.UTF8);
        string settingsJs = File.ReadAllText(Path.Combine(webRoot, "js", "settings.js"), Encoding.UTF8);
        string usersJs = File.ReadAllText(Path.Combine(webRoot, "js", "users-groups.js"), Encoding.UTF8);
        string dashJs = File.ReadAllText(Path.Combine(webRoot, "js", "dashboard.js"), Encoding.UTF8);
        string appJs = File.ReadAllText(Path.Combine(webRoot, "js", "app.js"), Encoding.UTF8);
        string componentsCss = File.ReadAllText(Path.Combine(webRoot, "css", "components.css"), Encoding.UTF8);

        // SCR-040: SFTP 設定 & SSH ホスト鍵管理
        html.Should().Contain("id=\"sftp-settings-card\"");
        html.Should().Contain("id=\"s-sftp-en\"");
        html.Should().Contain("id=\"s-sftp-port\"");
        html.Should().Contain("id=\"s-sftp-pw-auth\"");
        html.Should().Contain("id=\"s-sftp-pk-auth\"");
        html.Should().Contain("id=\"s-sftp-req-pk\"");
        html.Should().Contain("id=\"s-sftp-banner\"");
        html.Should().Contain("id=\"sftp-host-keys-card\"");
        html.Should().Contain("id=\"btn-sftp-host-keys-reload\"");
        html.Should().Contain("id=\"btn-sftp-host-keys-rotate\"");
        html.Should().Contain("id=\"sftp-host-keys-rotate-confirm\"");
        html.Should().Contain("id=\"btn-sftp-host-keys-rotate-exec\"");
        html.Should().Contain("id=\"btn-sftp-host-keys-rotate-cancel\"");
        html.Should().Contain("id=\"sftp-host-keys-tbody\"");

        // SCR-020: FTP ユーザー別 SSH 公開鍵管理
        html.Should().Contain("id=\"det-ssh-keys-section\"");
        html.Should().Contain("id=\"det-ssh-keys-count\"");
        html.Should().Contain("id=\"det-ssh-keys-tbody\"");
        html.Should().Contain("id=\"det-ssh-key-label\"");
        html.Should().Contain("id=\"det-ssh-key-pubkey\"");
        html.Should().Contain("id=\"btn-det-ssh-key-add\"");
        html.Should().Contain("id=\"det-ssh-key-delete-confirm\"");
        html.Should().Contain("<script src=\"/js/sftp-keys.js\"></script>");

        // インライン onclick 禁止
        html.Should().NotContain("btn-sftp-host-keys-reload\" onclick=");
        html.Should().NotContain("btn-sftp-host-keys-rotate\" onclick=");
        html.Should().NotContain("btn-det-ssh-key-add\" onclick=");

        // sftp-keys.js は innerHTML / window.confirm を使わず安全な DOM API を使用すること
        sftpJs.Should().NotContain(".innerHTML");
        sftpJs.Should().NotContain("window.confirm");
        sftpJs.Should().NotContain("confirm(");
        sftpJs.Should().Contain("/api/v1/sftp/host-keys");
        sftpJs.Should().Contain("/api/v1/sftp/host-keys/rotate");
        sftpJs.Should().Contain("/api/v1/ftp-users/");
        sftpJs.Should().Contain("/ssh-keys");
        sftpJs.Should().Contain("登録済みの SSH ホスト鍵はありません。");
        sftpJs.Should().Contain("登録済みの SSH 公開鍵はありません。");
        sftpJs.Should().Contain("addEventListener");

        // settings.js / users-groups.js / dashboard.js / app.js 結線
        settingsJs.Should().Contain("sftpEnabled");
        settingsJs.Should().Contain("sftpPort");
        settingsJs.Should().Contain("sftpAllowPasswordAuth");
        settingsJs.Should().Contain("sftpAllowPublicKeyAuth");
        settingsJs.Should().Contain("sftpRequirePublicKey");
        settingsJs.Should().Contain("sftpBanner");
        settingsJs.Should().Contain("loadSftpHostKeys");
        usersJs.Should().Contain("loadUserSshKeys");
        usersJs.Should().Contain("resetUserSshKeyForm");
        dashJs.Should().Contain("dash-proto-badge");
        dashJs.Should().Contain("'プロトコル'");
        appJs.Should().Contain("initSftpKeysUi");
        componentsCss.Should().Contain(".dash-proto-badge.is-sftp");

        // Desktop AXAML バインディング整合性
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("SettingSftpEnabled");
        axaml.Should().Contain("SettingSftpPort");
        axaml.Should().Contain("SettingSftpAllowPasswordAuth");
        axaml.Should().Contain("SettingSftpAllowPublicKeyAuth");
        axaml.Should().Contain("SettingSftpRequirePublicKey");
        axaml.Should().Contain("SettingSftpBanner");
        axaml.Should().Contain("SshHostKeys");
        axaml.Should().Contain("RequestRotateSshHostKeyCommand");
        axaml.Should().Contain("ConfirmRotateSshHostKeyCommand");
        axaml.Should().Contain("DetailUserSshKeys");
        axaml.Should().Contain("AddDetailUserSshKeyCommand");
        axaml.Should().Contain("ConfirmDeleteDetailUserSshKeyCommand");

        // SCR-040 セクション 1〜11 別 OK / キャンセルボタン・インラインフィードバック・インライン属性禁止
        for (int sec = 1; sec <= 11; sec++)
        {
            string secId = $"scr040-sec-{sec}";
            html.Should().Contain($"data-settings-section=\"{secId}\"");
            html.Should().Contain($"data-settings-action=\"reload\" data-settings-section=\"{secId}\">キャンセル (再読み込み)</button>");
            html.Should().Contain($"data-settings-action=\"save\" data-settings-section=\"{secId}\">OK (保存して即時適用)</button>");
            html.Should().Contain($"id=\"{secId}-error\"");
            html.Should().Contain($"id=\"{secId}-feedback\"");
            axaml.Should().Contain($"Command=\"{{Binding ReloadServerSettingsCommand}}\" CommandParameter=\"sec{sec}\"");
            axaml.Should().Contain($"Command=\"{{Binding SaveServerSettingsCommand}}\" CommandParameter=\"sec{sec}\"");
            axaml.Should().Contain($"HasSec{sec}Feedback");
        }

        html.Should().NotContain("id=\"btn-save-settings\"");
        html.Should().NotContain("onclick=\"saveSettings()\"");
        html.Should().NotContain("onclick=\"loadSettings()\"");
        settingsJs.Should().Contain("function initSettingsSectionActions(");
        settingsJs.Should().Contain("function updateSettingsActionButtonsState(");
        settingsJs.Should().Contain("function showSettingsSectionFeedback(");
        settingsJs.Should().Contain("function clearAllSettingsFeedback(");
        settingsJs.Should().Contain("addEventListener('click'");
        settingsJs.Should().Contain("target.textContent = text;");
        appJs.Should().Contain("initSettingsSectionActions");
        componentsCss.Should().Contain(".section-actions");
        string responsiveScreensCss = File.ReadAllText(Path.Combine(webRoot, "css", "responsive-screens.css"), Encoding.UTF8);
        responsiveScreensCss.Should().Contain("#SCR-040 .section-actions");
    }

    /// <summary>
    /// [UT_WEBUI_ACCESS_CONTROL_001_AccessControlUiUsesSafeDomAndBindings]
    /// 高度アクセス制御 UI（CIDR ルール・接続許可時間帯・グループ詳細編集・有効期限通知・期限アラート）が
    /// XSS 安全な DOM 生成（innerHTML 不使用・インラインイベント不使用）と <c>defer</c> スクリプト読込、
    /// および Desktop AXAML バインディングを正しく備えていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_ACCESS_CONTROL_001_AccessControlUiUsesSafeDomAndBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string acJsPath = Path.Combine(webRoot, "js", "access-control.js");
        File.Exists(acJsPath).Should().BeTrue();
        string acJs = File.ReadAllText(acJsPath, Encoding.UTF8);
        string axamlPath = Path.Combine(WebUiTestAssetLoader.FindRepoRoot(), "src", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml");
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);

        html.Should().Contain("<script defer src=\"/js/access-control.js\"></script>");
        acJs.Should().NotContain(".innerHTML");
        acJs.Should().NotContain("window.confirm");
        acJs.Should().NotContain("confirm(");
        acJs.Should().Contain("document.createElement");
        acJs.Should().Contain("textContent");
        acJs.Should().Contain("addEventListener");

        if (TryRunNodeSyntaxCheck(acJs, out string? nodeErr))
        {
            nodeErr.Should().BeNull();
        }

        string[] requiredIds =
        [
            "dash-expiring-alert",
            "btn-dash-expiring-view",
            "expiring-users-modal",
            "expiring-users-tbody",
            "det-max-concurrent",
            "det-ip-rules-editor",
            "det-schedule-editor",
            "group-edit-modal",
            "grp-edit-max-concurrent",
            "grp-edit-ip-rules-editor",
            "grp-edit-schedule-editor",
            "s-server-ip-rules-editor",
            "s-expiry-notify-en",
            "s-expiry-warning-days",
            "s-expiry-check-interval",
        ];
        foreach (string id in requiredIds)
        {
            html.Should().Contain($"id=\"{id}\"");
        }

        string[] requiredAxamlBindings =
        [
            "HasDashboardExpiringAlert",
            "OpenExpiringUsersModalCommand",
            "DetailMaxConcurrentConnections",
            "AddDetailIpAccessRuleCommand",
            "AddDetailScheduleWindowCommand",
            "OpenGroupEditModalCommand",
            "IsGroupEditModalOpen",
            "SaveGroupEditModalCommand",
            "AddServerIpAccessRuleCommand",
            "SettingAccountExpiryNotificationEnabled",
            "SettingAccountExpiryWarningDaysText",
            "SettingAccountExpiryCheckIntervalMinutes",
        ];
        foreach (string binding in requiredAxamlBindings)
        {
            axaml.Should().Contain(binding);
        }
    }

    /// <summary>
    /// [UT_WEBUI_SHARE_LINKS_001_PublicSharePageAndManagementUiAreSafeAndConsistent]
    /// 外部公開共有ページ（<c>share.html</c>・<c>share-public.css</c>・<c>share-public.js</c>）と
    /// 管理 UI（<c>SCR-046</c>・<c>js/share-links.js</c>・Desktop AXAML）のゼロインライン、XSS 安全 DOM、
    /// および構文・バインディング整合性を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SHARE_LINKS_001_PublicSharePageAndManagementUiAreSafeAndConsistent()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string shareHtmlPath = Path.Combine(webRoot, "share.html");
        string shareCssPath = Path.Combine(webRoot, "css", "share-public.css");
        string sharePublicJsPath = Path.Combine(webRoot, "js", "share-public.js");
        string shareLinksJsPath = Path.Combine(webRoot, "js", "share-links.js");
        string axamlPath = Path.Combine(WebUiTestAssetLoader.FindRepoRoot(), "src", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml");

        File.Exists(shareHtmlPath).Should().BeTrue();
        File.Exists(shareCssPath).Should().BeTrue();
        File.Exists(sharePublicJsPath).Should().BeTrue();
        File.Exists(shareLinksJsPath).Should().BeTrue();

        string shareHtml = File.ReadAllText(shareHtmlPath, Encoding.UTF8);
        string sharePublicJs = File.ReadAllText(sharePublicJsPath, Encoding.UTF8);
        string shareLinksJs = File.ReadAllText(shareLinksJsPath, Encoding.UTF8);
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);

        // share.html: ゼロインライン・専用アセットのみ参照
        WebUiTestAssetLoader.ExtractInlineStyleBlocks(shareHtml).Should().BeEmpty();
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(shareHtml).Should().BeEmpty();
        Regex.IsMatch(shareHtml, @"\bon[a-z]+\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();
        Regex.IsMatch(shareHtml, @"\bstyle\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();
        WebUiTestAssetLoader.ExtractLocalStylesheetLinks(shareHtml).Should().Equal("css/share-public.css");
        WebUiTestAssetLoader.ExtractLocalScriptLinks(shareHtml).Should().Equal("js/share-public.js");
        shareHtml.Should().Contain("name=\"robots\" content=\"noindex, nofollow\"");

        // index.html: SCR-046 追加領域にインラインイベントなし & defer 読み込み
        indexHtml.Should().Contain("<script defer src=\"/js/share-links.js\"></script>");
        int scr046Start = indexHtml.IndexOf("<section id=\"SCR-046\"", StringComparison.Ordinal);
        int scr050Start = indexHtml.IndexOf("<section id=\"SCR-050\"", StringComparison.Ordinal);
        scr046Start.Should().BeGreaterThan(0);
        scr050Start.Should().BeGreaterThan(scr046Start);
        string scr046Markup = indexHtml[scr046Start..scr050Start];
        Regex.IsMatch(scr046Markup, @"\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();

        // JS 安全性 & 構文
        foreach ((string name, string content) in new[]
        {
            ("share-public.js", sharePublicJs),
            ("share-links.js", shareLinksJs),
        })
        {
            content.Should().NotContain(".innerHTML", $"{name} は innerHTML を使用してはいけません");
            content.Should().NotContain("window.confirm", $"{name} は window.confirm を使用してはいけません");
            content.Should().NotContain("confirm(", $"{name} は confirm() を使用してはいけません");
            content.Should().Contain("addEventListener");
            content.Should().Contain("textContent");
            ValidateJavaScript(content, 1).Should().BeEmpty($"{name} に JS 構文エラーがあります");
            if (TryRunNodeSyntaxCheck(content, out string? nodeErr))
            {
                nodeErr.Should().BeNull($"{name} の node --check で構文エラーが検出されてはいけません");
            }
        }
        sharePublicJs.Should().NotContain("console.log");

        // Web DOM IDs
        string[] requiredWebIds =
        [
            "nav-scr040-sec-11",
            "scr040-sec-11",
            "scr040-sec-11-error",
            "scr040-sec-11-feedback",
            "btn-share-goto-settings-sec11",
            "s-share-enabled",
            "s-share-base-url",
            "s-share-default-expiry",
            "s-share-max-expiry-days",
            "s-share-default-max-upload-mb",
            "nav-btn-scr046",
            "SCR-046",
            "share-links-disabled-banner",
            "share-links-status-filter",
            "share-links-inline-confirm",
            "share-links-tbody",
            "share-create-modal",
            "share-created-url-pane",
            "share-created-url-input",
            "btn-share-created-url-copy",
            "share-detail-modal",
            "share-detail-logs-tbody",
            "btn-share-add-path",
            "btn-share-vfs-browse-toggle",
            "share-vfs-browser-panel",
            "share-vfs-entries",
            "share-selected-files-list",
            "share-create-bundle-zip",
        ];
        foreach (string id in requiredWebIds)
        {
            indexHtml.Should().Contain($"id=\"{id}\"");
        }
        shareHtml.Should().Contain("id=\"share-dl-file-list\"");

        // セクション 11 独立移設・セクション 8 からの除去・インライン属性禁止・導線結線検証
        indexHtml.Should().NotContain("id=\"scr040-share-links-block\"");
        indexHtml.Should().Contain("data-scr040-section=\"scr040-sec-11\">11. セキュア共有リンク設定</button>");
        indexHtml.Should().Contain(">11. セキュア共有リンク設定</h3>");
        indexHtml.Should().Contain("サーバー設定 (11. セキュア共有リンク設定) を開く");
        Regex.IsMatch(indexHtml, @"<button[^>]*id=""nav-scr040-sec-11""[^>]*\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("nav-scr040-sec-11 にはインライン onclick を付与してはいけません");
        Regex.IsMatch(indexHtml, @"<button[^>]*id=""btn-share-goto-settings-sec11""[^>]*\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("btn-share-goto-settings-sec11 にはインライン onclick を付与してはいけません");
        int sec8Start = indexHtml.IndexOf("id=\"scr040-sec-8\"", StringComparison.Ordinal);
        int sec9Start = indexHtml.IndexOf("id=\"scr040-sec-9\"", StringComparison.Ordinal);
        sec8Start.Should().BeGreaterThan(0);
        sec9Start.Should().BeGreaterThan(sec8Start);
        indexHtml[sec8Start..sec9Start].Should().NotContain("s-share-enabled", "セクション 8 からセキュア共有リンク設定が分離されている必要があります");
        int sec11Start = indexHtml.IndexOf("id=\"scr040-sec-11\"", StringComparison.Ordinal);
        int footerStart = indexHtml.IndexOf("id=\"settings-error-box\"", StringComparison.Ordinal);
        sec11Start.Should().BeGreaterThan(0);
        footerStart.Should().BeGreaterThan(sec11Start);
        string sec11Markup = indexHtml[sec11Start..footerStart];
        sec11Markup.Should().Contain("s-share-enabled");
        Regex.IsMatch(sec11Markup, @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("セクション 11 にはインライン onclick / style を記述してはいけません");
        string settingsJs = File.ReadAllText(Path.Combine(webRoot, "js", "settings.js"), Encoding.UTF8);
        settingsJs.Should().Contain("scr040-sec-(?:1[01]|[1-9])");
        settingsJs.Should().Contain("nav-scr040-sec-11");
        shareLinksJs.Should().Contain("btn-share-goto-settings-sec11");
        shareLinksJs.Should().Contain("jumpToSettingsSection('scr040-sec-11')");

        // Desktop AXAML Bindings
        string[] requiredAxamlBindings =
        [
            "x:Name=\"Scr040Sec11\"",
            "11. セキュア共有リンク設定",
            "HasSec11Feedback",
            "CommandParameter=\"sec11\"",
            "OpenShareLinkSettingsSectionCommand",
            "SettingShareLinksEnabled",
            "SettingShareLinkPublicBaseUrl",
            "SettingShareLinkDefaultExpiryHours",
            "SettingShareLinkMaxExpiryDays",
            "SettingShareLinkDefaultMaxUploadSizeMb",
            "IsScr046",
            "ShowShareLinksDisabledBanner",
            "LoadShareLinksScreenCommand",
            "OpenCreateShareLinkModalCommand",
            "ShareLinkRows",
            "CreatedShareLinkUrl",
            "CopyCreatedShareLinkUrlCommand",
            "OpenShareLinkDetailCommand",
            "RequestRevokeShareLinkCommand",
            "RequestDeleteShareLinkCommand",
            "ConfirmShareLinkActionCommand",
            "ToggleShareVfsBrowserCommand",
            "ShareVfsEntries",
            "ShareLinkSelectedPaths",
            "ShareLinkCreateBundleAsZip",
        ];
        foreach (string binding in requiredAxamlBindings)
        {
            axaml.Should().Contain(binding);
        }
    }

    /// <summary>
    /// [UT_WEBUI_CLUSTER_001_ClusterScreenAndDesktopAxaml_AreSafeAndComplete]
    /// Web UI のクラスタ / 同期画面（<c>SCR-047</c>）・<c>js/cluster.js</c> の構文および XSS 安全性、
    /// インラインスタイル/スクリプト/イベント不在、ならびに Desktop <c>MainWindow.axaml</c> の必須バインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_CLUSTER_001_ClusterScreenAndDesktopAxaml_AreSafeAndComplete()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string clusterJs = File.ReadAllText(Path.Combine(webRoot, "js", "cluster.js"), Encoding.UTF8);
        string clusterPathsJs = File.ReadAllText(Path.Combine(webRoot, "js", "cluster-paths.js"), Encoding.UTF8);

        // Node.js 利用可能環境では js/cluster.js および js/cluster-paths.js の構文チェックを実行
        if (TryRunNodeSyntaxCheck(clusterJs, out string? nodeErr))
        {
            nodeErr.Should().BeNullOrEmpty($"js/cluster.js に構文エラーがあってはいけません: {nodeErr}");
        }
        if (TryRunNodeSyntaxCheck(clusterPathsJs, out string? pathsErr))
        {
            pathsErr.Should().BeNullOrEmpty($"js/cluster-paths.js に構文エラーがあってはいけません: {pathsErr}");
        }

        // XSS / 禁止 API 不在
        foreach (string js in new[] { clusterJs, clusterPathsJs })
        {
            js.Should().NotContain(".innerHTML");
            js.Should().NotContain("window.confirm");
            js.Should().NotContain("confirm(");
            js.Should().NotContain("console.log");
        }

        // 主要 API パス存在
        clusterJs.Should().Contain("/api/v1/cluster/status");
        clusterJs.Should().Contain("/api/v1/cluster/config");
        clusterJs.Should().Contain("/api/v1/cluster/sync");
        clusterJs.Should().Contain("/api/v1/cluster/peers");
        clusterJs.Should().Contain("/api/v1/cluster/logs");

        // index.html 必須要素とインライン禁止
        html.Should().Contain("id=\"nav-btn-scr047\"");
        html.Should().Contain("id=\"dash-cluster-status-card\"");
        html.Should().Contain("id=\"dash-cluster-missing-vfs-text\"");
        html.Should().Contain("id=\"s-notify-cluster-sync-failed\"");
        html.Should().Contain("<section id=\"SCR-047\"");
        html.Should().Contain("id=\"cluster-peer-modal\"");
        html.Should().Contain("id=\"cluster-self-cert-sha256\"");
        html.Should().Contain("id=\"btn-cluster-copy-cert-sha256\"");
        html.Should().Contain("id=\"cluster-missing-vfs-box\"");
        html.Should().Contain("id=\"cluster-path-mappings-section\"");
        html.Should().Contain("id=\"cluster-auto-create-vfs-input\"");
        html.Should().Contain("id=\"cluster-scope-replica-note\"");
        html.Should().Contain("<script defer src=\"/js/cluster-paths.js\"></script>");
        html.Should().Contain("<script defer src=\"/js/cluster.js\"></script>");

        string[] sectionIds = ["SCR-047", "cluster-peer-modal", "dash-cluster-status-card"];
        foreach (string id in sectionIds)
        {
            int start = html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0, $"index.html に id=\"{id}\" が必要です");
            int endTag = id switch
            {
                "SCR-047" => html.IndexOf("</section>", start, StringComparison.Ordinal),
                "cluster-peer-modal" => html.IndexOf("<script", start, StringComparison.Ordinal),
                "dash-cluster-status-card" => html.IndexOf("id=\"dash-service-install-guide\"", start, StringComparison.Ordinal),
                _ => html.IndexOf("<!--", start + 10, StringComparison.Ordinal),
            };
            endTag.Should().BeGreaterThan(start);
            string snippet = html[start..endTag];
            snippet.Should().NotContain("<script", $"{id} 内にインライン <script> を記述してはいけません");
            snippet.Should().NotContain("<style", $"{id} 内にインライン <style> を記述してはいけません");
            Regex.IsMatch(snippet, @"\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .Should().BeFalse($"{id} 内にインライン onclick を記述してはいけません");
        }

        // Desktop MainWindow.axaml の必須バインディング
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        File.Exists(axamlPath).Should().BeTrue($"Desktop MainWindow.axaml が見つかりません: {axamlPath}");
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);

        string[] requiredAxamlBindings =
        [
            "IsScr047",
            "CanManageCluster",
            "SaveClusterConfigCommand",
            "TriggerClusterManualSyncCommand",
            "SettingNotifyClusterSyncFailed",
            "ShowDashboardClusterCard",
            "OpenAddClusterPeerModalCommand",
            "ConfirmDeleteClusterPeerCommand",
            "OneTimeClusterSecret",
            "ClusterSelfCertSha256",
            "CopyClusterSelfCertSha256Command",
            "CanEditClusterSyncScope",
            "ShowClusterPathMappingsSection",
            "ClusterPathMappingRows",
            "ClusterMissingVfsPathRows",
            "ClusterAutoCreateMissingVfsSubdirectoriesInput",
            "ShowDashboardClusterMissingVfsWarning",
        ];
        foreach (string binding in requiredAxamlBindings)
        {
            axaml.Should().Contain(binding);
        }
    }

    /// <summary>
    /// [UT_WEBUI_PQC_001_SettingsAndDashboardPqcUiAndDesktopBindings]
    /// Web UI（SCR-040 / SCR-010）および Desktop XAML における耐量子ハイブリッド鍵交換設定トグル、
    /// ダッシュボード KEX アルゴリズム表示、PQC ハイブリッドバッジ、インライン禁止、および <c>.innerHTML</c> 不在を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_PQC_001_SettingsAndDashboardPqcUiAndDesktopBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string settingsJs = File.ReadAllText(Path.Combine(webRoot, "js", "settings.js"), Encoding.UTF8);
        string dashboardJs = File.ReadAllText(Path.Combine(webRoot, "js", "dashboard.js"), Encoding.UTF8);
        string componentsCss = File.ReadAllText(Path.Combine(webRoot, "css", "components.css"), Encoding.UTF8);
        string responsiveScreensCss = File.ReadAllText(Path.Combine(webRoot, "css", "responsive-screens.css"), Encoding.UTF8);

        // index.html 必須要素とインライン禁止
        WebUiTestAssetLoader.ExtractInlineStyleBlocks(html).Should().BeEmpty();
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(html).Should().BeEmpty();
        html.Should().Contain("id=\"s-prefer-pqc-kex\"");
        html.Should().Contain("耐量子ハイブリッド鍵交換を優先する (FTPS / SFTP)");

        int pqcBlockStart = html.IndexOf("class=\"pqc-setting-block\"", StringComparison.Ordinal);
        pqcBlockStart.Should().BeGreaterThanOrEqualTo(0);
        int pqcBlockEnd = html.IndexOf("</div>", html.IndexOf("pqc-setting-desc", pqcBlockStart, StringComparison.Ordinal), StringComparison.Ordinal);
        pqcBlockEnd.Should().BeGreaterThan(pqcBlockStart);
        string pqcSnippet = html[pqcBlockStart..pqcBlockEnd];
        Regex.IsMatch(pqcSnippet, @"\bstyle\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();
        Regex.IsMatch(pqcSnippet, @"\bonclick\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();

        // settings.js 構文・読み書き連携
        if (TryRunNodeSyntaxCheck(settingsJs, out string? settingsErr))
        {
            settingsErr.Should().BeNullOrEmpty($"js/settings.js に構文エラーがあってはいけません: {settingsErr}");
        }
        settingsJs.Should().Contain("s-prefer-pqc-kex");
        settingsJs.Should().Contain("preferPostQuantumKeyExchange");

        // dashboard.js 構文・描画項目・renderDashboardInspector 内 innerHTML 撤廃
        if (TryRunNodeSyntaxCheck(dashboardJs, out string? dashboardErr))
        {
            dashboardErr.Should().BeNullOrEmpty($"js/dashboard.js に構文エラーがあってはいけません: {dashboardErr}");
        }
        foreach (string expected in new[]
        {
            "keyExchangeAlgorithm",
            "isPostQuantumKeyExchange",
            "preferPostQuantumKeyExchange",
            "postQuantumSessionCount",
            "鍵交換アルゴリズム",
            "耐量子ハイブリッド鍵交換",
            "耐量子保護セッション数",
            "PQC ハイブリッド",
        })
        {
            dashboardJs.Should().Contain(expected);
        }

        int inspStart = dashboardJs.IndexOf("function renderDashboardInspector()", StringComparison.Ordinal);
        inspStart.Should().BeGreaterThanOrEqualTo(0);
        int inspEnd = dashboardJs.IndexOf("async function kickSessionsByTokens(", inspStart, StringComparison.Ordinal);
        inspEnd.Should().BeGreaterThan(inspStart);
        string inspBody = dashboardJs[inspStart..inspEnd];
        inspBody.Should().NotContain(".innerHTML");
        inspBody.Should().Contain("document.createElement");
        inspBody.Should().Contain("textContent");

        // CSS 定義
        componentsCss.Should().Contain(".dash-pqc-badge");
        componentsCss.Should().Contain(".dash-inspector-value-wrap");
        componentsCss.Should().Contain(".pqc-setting-block");
        responsiveScreensCss.Should().Contain(".pqc-setting-label");

        // Desktop MainWindow.axaml バインディング
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        foreach (string binding in new[]
        {
            "SettingPreferPostQuantumKeyExchange",
            "IsPostQuantumKeyExchange",
            "IsPostQuantumBadge",
            "耐量子ハイブリッド鍵交換を優先する (FTPS / SFTP)",
            "PQC ハイブリッド",
        })
        {
            axaml.Should().Contain(binding);
        }
    }

    /// <summary>
    /// [UT_WEBUI_BOOT_001_AuthInitializingFlickerGuardAndNoscriptOverlays]
    /// Web 管理 UI（<c>index.html</c>）の初期描画ちらつき防止（<c>auth-initializing</c> / <c>#auth-boot-loading</c> / <c>finally</c> 解除）および
    /// <c>index.html</c>・<c>share.html</c> 両方の JavaScript 無効時 <c>&lt;noscript&gt;</c> オーバーレイを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_BOOT_001_AuthInitializingFlickerGuardAndNoscriptOverlays()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string shareHtml = File.ReadAllText(Path.Combine(webRoot, "share.html"), Encoding.UTF8);
        string baseCss = File.ReadAllText(Path.Combine(webRoot, "css", "base.css"), Encoding.UTF8);
        string shareCss = File.ReadAllText(Path.Combine(webRoot, "css", "share-public.css"), Encoding.UTF8);
        string authJs = File.ReadAllText(Path.Combine(webRoot, "js", "auth.js"), Encoding.UTF8);
        string appJs = File.ReadAllText(Path.Combine(webRoot, "js", "app.js"), Encoding.UTF8);

        // index.html: body.auth-initializing + #auth-boot-loading + <noscript> オーバーレイ（ゼロインライン）
        WebUiTestAssetLoader.ExtractInlineStyleBlocks(indexHtml).Should().BeEmpty();
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(indexHtml).Should().BeEmpty();
        indexHtml.Should().Contain("<body class=\"auth-initializing\">");
        indexHtml.Should().Contain("id=\"auth-boot-loading\"");
        indexHtml.Should().Contain("role=\"status\"");
        indexHtml.Should().Contain("読み込み中...");

        int idxNoscriptStart = indexHtml.IndexOf("<noscript>", StringComparison.Ordinal);
        int idxNoscriptEnd = indexHtml.IndexOf("</noscript>", StringComparison.Ordinal);
        idxNoscriptStart.Should().BeGreaterThanOrEqualTo(0);
        idxNoscriptEnd.Should().BeGreaterThan(idxNoscriptStart);
        string idxNoscript = indexHtml[idxNoscriptStart..idxNoscriptEnd];
        idxNoscript.Should().Contain("class=\"noscript-overlay\"");
        idxNoscript.Should().Contain("role=\"alert\"");
        idxNoscript.Should().Contain("class=\"noscript-card\"");
        idxNoscript.Should().Contain("JavaScript が無効になっています");
        idxNoscript.Should().Contain("JinraiFTPD 管理画面を利用するには、ブラウザの設定で JavaScript を有効にしてページを再読み込みしてください。");
        Regex.IsMatch(idxNoscript, @"\b(style|onclick)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();

        int idxLoadingStart = indexHtml.IndexOf("id=\"auth-boot-loading\"", StringComparison.Ordinal);
        idxLoadingStart.Should().BeGreaterThanOrEqualTo(0);
        string idxLoadingSnippet = indexHtml[idxLoadingStart..idxNoscriptStart];
        Regex.IsMatch(idxLoadingSnippet, @"\b(style|onclick)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();

        // base.css: auth-initializing および noscript-overlay スタイル
        foreach (string expectedCss in new[]
        {
            ".auth-boot-loading",
            "body.auth-initializing",
            "#auth-boot-loading",
            ".noscript-overlay",
            ".noscript-card",
            "z-index: 9999",
        })
        {
            baseCss.Should().Contain(expectedCss);
        }

        // share.html: <noscript> オーバーレイ（ゼロインライン）
        WebUiTestAssetLoader.ExtractInlineStyleBlocks(shareHtml).Should().BeEmpty();
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(shareHtml).Should().BeEmpty();
        int shareNoscriptStart = shareHtml.IndexOf("<noscript>", StringComparison.Ordinal);
        int shareNoscriptEnd = shareHtml.IndexOf("</noscript>", StringComparison.Ordinal);
        shareNoscriptStart.Should().BeGreaterThanOrEqualTo(0);
        shareNoscriptEnd.Should().BeGreaterThan(shareNoscriptStart);
        string shareNoscript = shareHtml[shareNoscriptStart..shareNoscriptEnd];
        shareNoscript.Should().Contain("class=\"noscript-overlay\"");
        shareNoscript.Should().Contain("role=\"alert\"");
        shareNoscript.Should().Contain("class=\"noscript-card\"");
        shareNoscript.Should().Contain("JavaScript が無効になっています");
        shareNoscript.Should().Contain("セキュア共有リンクを利用するには、ブラウザの設定で JavaScript を有効にしてページを再読み込みしてください。");
        Regex.IsMatch(shareNoscript, @"\b(style|onclick)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Should().BeFalse();

        // share-public.css: noscript-overlay スタイル
        foreach (string expectedCss in new[] { ".noscript-overlay", ".noscript-card", "z-index: 9999" })
        {
            shareCss.Should().Contain(expectedCss);
        }

        // auth.js / app.js: finishAuthInitialization と finally 経路解除・構文・禁止API不在
        if (TryRunNodeSyntaxCheck(authJs, out string? authErr))
        {
            authErr.Should().BeNullOrEmpty($"js/auth.js に構文エラーがあってはいけません: {authErr}");
        }
        if (TryRunNodeSyntaxCheck(appJs, out string? appErr))
        {
            appErr.Should().BeNullOrEmpty($"js/app.js に構文エラーがあってはいけません: {appErr}");
        }

        int finishFnStart = authJs.IndexOf("function finishAuthInitialization()", StringComparison.Ordinal);
        finishFnStart.Should().BeGreaterThanOrEqualTo(0);
        int finishFnEnd = authJs.IndexOf("function setAuth(", finishFnStart, StringComparison.Ordinal);
        finishFnEnd.Should().BeGreaterThan(finishFnStart);
        string finishFnBody = authJs[finishFnStart..finishFnEnd];
        finishFnBody.Should().Contain("classList.remove('auth-initializing')");
        finishFnBody.Should().NotContain(".innerHTML");
        finishFnBody.Should().NotContain("window.confirm");

        int bootStart = appJs.IndexOf("DOMContentLoaded", StringComparison.Ordinal);
        bootStart.Should().BeGreaterThanOrEqualTo(0);
        string bootBody = appJs[bootStart..];
        int finallyIdx = bootBody.IndexOf("finally", StringComparison.Ordinal);
        finallyIdx.Should().BeGreaterThan(0);
        string finallyBody = bootBody[finallyIdx..];
        finallyBody.Should().Contain("finishAuthInitialization()");
        finallyBody.Should().Contain("classList.remove('auth-initializing')");
        bootBody.Should().NotContain(".innerHTML");
        bootBody.Should().NotContain("window.confirm");
    }

    /// <summary>
    /// [UT_WEBUI_LOGS_001_AuditActorDisplayNameAndActiveSessionsAdminColumn]
    /// Web UI（<c>security-logs.js</c> / <c>admins.js</c> / <c>index.html</c>）および Desktop XAML において、
    /// 監査ログ操作者名解決・アクティブセッション「管理者」列・対象関数の <c>.innerHTML</c> 不在を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_LOGS_001_AuditActorDisplayNameAndActiveSessionsAdminColumn()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string securityLogsJs = File.ReadAllText(Path.Combine(webRoot, "js", "security-logs.js"), Encoding.UTF8);
        string adminsJs = File.ReadAllText(Path.Combine(webRoot, "js", "admins.js"), Encoding.UTF8);

        if (TryRunNodeSyntaxCheck(securityLogsJs, out string? secErr))
        {
            secErr.Should().BeNullOrEmpty($"js/security-logs.js に構文エラーがあってはいけません: {secErr}");
        }
        if (TryRunNodeSyntaxCheck(adminsJs, out string? admErr))
        {
            admErr.Should().BeNullOrEmpty($"js/admins.js に構文エラーがあってはいけません: {admErr}");
        }

        indexHtml.Should().Contain("<th>管理者</th>");
        indexHtml.Should().NotContain("<th>管理者 ID</th>");

        securityLogsJs.Should().Contain("actorDisplayName");
        securityLogsJs.Should().Contain("function resolveAuditActorDisplay(");
        int selStart = securityLogsJs.IndexOf("function selectAuditRecord(", StringComparison.Ordinal);
        int selEnd = securityLogsJs.IndexOf("let auditCurrentPage", selStart, StringComparison.Ordinal);
        selStart.Should().BeGreaterThanOrEqualTo(0);
        selEnd.Should().BeGreaterThan(selStart);
        securityLogsJs[selStart..selEnd].Should().NotContain(".innerHTML");

        int rndStart = securityLogsJs.IndexOf("function renderAuditsView()", StringComparison.Ordinal);
        int rndEnd = securityLogsJs.IndexOf("async function loadAudits(", rndStart, StringComparison.Ordinal);
        rndStart.Should().BeGreaterThanOrEqualTo(0);
        rndEnd.Should().BeGreaterThan(rndStart);
        securityLogsJs[rndStart..rndEnd].Should().NotContain(".innerHTML");

        int sessStart = adminsJs.IndexOf("async function loadActiveSessions()", StringComparison.Ordinal);
        int sessEnd = adminsJs.IndexOf("async function revokeSessionById(", sessStart, StringComparison.Ordinal);
        sessStart.Should().BeGreaterThanOrEqualTo(0);
        sessEnd.Should().BeGreaterThan(sessStart);
        string sessBody = adminsJs[sessStart..sessEnd];
        sessBody.Should().Contain("adminUsername");
        sessBody.Should().Contain("setAttribute('data-label', '管理者')");
        sessBody.Should().NotContain(".innerHTML");
        sessBody.Should().NotContain("window.confirm");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("Text=\"管理者\"");
        axaml.Should().NotContain("Text=\"管理者 ID\"");
        axaml.Should().Contain("SelectedAuditLogRow.ActorDetailDisplay");
    }

    /// <summary>
    /// [UT_WEBUI_UI_001_DarkSelectColorsAndAddUserWizardStep1Validation]
    /// ダークテーマでの <c>&lt;select&gt;</c> / <c>&lt;option&gt;</c> 白飛び防止スタイル（<c>color-scheme: dark</c> 等）および、
    /// 新規 FTP ユーザー追加ウィザード Step 1 の文字種・長さ・予約名バリデーションとゼロインライン維持を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_UI_001_DarkSelectColorsAndAddUserWizardStep1Validation()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string baseCss = File.ReadAllText(Path.Combine(webRoot, "css", "base.css"), Encoding.UTF8);
        string componentsCss = File.ReadAllText(Path.Combine(webRoot, "css", "components.css"), Encoding.UTF8);
        string usersGroupsJs = File.ReadAllText(Path.Combine(webRoot, "js", "users-groups.js"), Encoding.UTF8);

        // base.css / components.css: color-scheme: dark および option / optgroup 明示色
        baseCss.Should().Contain("color-scheme: dark");
        baseCss.Should().Contain("select option");
        baseCss.Should().Contain("select optgroup");
        baseCss.Should().Contain("background-color: #0f172a");
        baseCss.Should().Contain("color: #f8fafc");
        componentsCss.Should().Contain("select.policy-select option");
        componentsCss.Should().Contain(".ac-action-select option");
        componentsCss.Should().Contain(".wiz-field-hint");

        // index.html: Step 1 入力ヒント・ゼロインライン
        WebUiTestAssetLoader.ExtractInlineStyleBlocks(indexHtml).Should().BeEmpty();
        WebUiTestAssetLoader.ExtractInlineScriptBlocks(indexHtml).Should().BeEmpty();
        indexHtml.Should().Contain("class=\"muted wiz-field-hint\"");
        indexHtml.Should().Contain("半角英数字および記号 (._-) のみ使用可 (1〜128 文字)");

        // users-groups.js: Step 1 バリデーション・構文チェック・禁止 API 不在
        if (TryRunNodeSyntaxCheck(usersGroupsJs, out string? ugErr))
        {
            ugErr.Should().BeNullOrEmpty($"js/users-groups.js に構文エラーがあってはいけません: {ugErr}");
        }
        usersGroupsJs.Should().Contain("function validateAddWizardStep1()");
        usersGroupsJs.Should().Contain("^[a-zA-Z0-9._-]+$");
        usersGroupsJs.Should().Contain("ユーザー名は半角英数字および記号 (._-) のみ使用できます。");
        usersGroupsJs.Should().Contain("addEventListener('input'");

        int valStart = usersGroupsJs.IndexOf("function validateAddWizardStep1()", StringComparison.Ordinal);
        int valEnd = usersGroupsJs.IndexOf("async function finishAddWizard()", valStart, StringComparison.Ordinal);
        valStart.Should().BeGreaterThanOrEqualTo(0);
        valEnd.Should().BeGreaterThan(valStart);
        string valBody = usersGroupsJs[valStart..valEnd];
        valBody.Should().NotContain(".innerHTML");
        valBody.Should().NotContain("window.confirm");

        // Desktop MainWindow.axaml バインディング
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("WizardErrorMessage");
        axaml.Should().Contain("HasWizardError");
    }

    /// <summary>
    /// [UT_WEBUI_SCR040_002_ScrollSpyBottomPaddingAndNoConfigGenerationDisplay]
    /// SCR-040 のスクロール連動用下部余白（Web / Desktop）と不要な ConfigGeneration フッター表示削除を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SCR040_002_ScrollSpyBottomPaddingAndNoConfigGenerationDisplay()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();

        string screensCss = File.ReadAllText(Path.Combine(webRoot, "css", "screens.css"), Encoding.UTF8);
        screensCss.Should().MatchRegex(@"#SCR-040\s*\{[^}]*padding-bottom\s*:");

        string responsiveScreensCss = File.ReadAllText(Path.Combine(webRoot, "css", "responsive-screens.css"), Encoding.UTF8);
        responsiveScreensCss.Should().MatchRegex(@"#SCR-040\s*\{[^}]*padding-bottom\s*:");

        string indexHtml = File.ReadAllText(Path.Combine(webRoot, "index.html"), Encoding.UTF8);
        string settingsJs = File.ReadAllText(Path.Combine(webRoot, "js", "settings.js"), Encoding.UTF8);
        string componentsCss = File.ReadAllText(Path.Combine(webRoot, "css", "components.css"), Encoding.UTF8);

        indexHtml.Should().NotContain("settings-gen-badge");
        indexHtml.Should().NotContain("scr040-footer-bar");
        settingsJs.Should().NotContain("settings-gen-badge");
        settingsJs.Should().NotContain("scr040-footer-bar");
        componentsCss.Should().NotContain("settings-gen-badge");
        componentsCss.Should().NotContain("scr040-footer-bar");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("x:Name=\"Scr040BottomSpacer\"");
        axaml.Should().Contain("IsHitTestVisible=\"False\"");
        axaml.Should().NotContain("SettingGenerationText");
        axaml.Should().Contain("HasFooterSettingsFeedback");
    }

    /// <summary>
    /// [UT_WEBUI_LOGS_001_TwoTabLayoutLogViewerModalAndDashboardShortcut]
    /// SCR-043 の「ログ管理 &amp; 監査」2 タブ化、ログファイル透過ビューアモーダル、ダッシュボード導線、
    /// ゼロインライン／XSS 安全 DOM 規約、および Desktop AXAML バインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_LOGS_001_TwoTabLayoutLogViewerModalAndDashboardShortcut()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string authJs = File.ReadAllText(Path.Combine(webRoot, "js", "auth.js"), Encoding.UTF8);
        string securityLogsJs = File.ReadAllText(Path.Combine(webRoot, "js", "security-logs.js"), Encoding.UTF8);
        string logViewerJs = File.ReadAllText(Path.Combine(webRoot, "js", "log-viewer.js"), Encoding.UTF8);

        if (TryRunNodeSyntaxCheck(logViewerJs, out string? lvErr))
        {
            lvErr.Should().BeNullOrEmpty($"js/log-viewer.js に構文エラーがあってはいけません: {lvErr}");
        }

        if (TryRunNodeSyntaxCheck(securityLogsJs, out string? slErr))
        {
            slErr.Should().BeNullOrEmpty($"js/security-logs.js に構文エラーがあってはいけません: {slErr}");
        }

        // 画面名・タブ・モーダル・ダッシュボード導線
        authJs.Should().Contain("'SCR-043': 'ログ管理 & 監査'");
        indexHtml.Should().Contain(">ログ管理 &amp; 監査</button>");
        indexHtml.Should().Contain(">ログ管理 &amp; 監査</h2>");
        indexHtml.Should().Contain("id=\"scr043-tab-btn-audit\"");
        indexHtml.Should().Contain("id=\"scr043-tab-btn-files\"");
        indexHtml.Should().Contain("id=\"scr043-tab-audit\"");
        indexHtml.Should().Contain("id=\"scr043-tab-files\"");
        indexHtml.Should().Contain("id=\"btn-dash-open-log-files\"");
        indexHtml.Should().Contain("過去ログ・全ログを確認 →");
        indexHtml.Should().Contain("id=\"log-viewer-modal\"");
        indexHtml.Should().Contain("id=\"log-viewer-gz-badge\"");
        indexHtml.Should().Contain("id=\"log-viewer-tail-select\"");
        indexHtml.Should().Contain("id=\"log-viewer-query-input\"");
        indexHtml.Should().Contain("id=\"log-viewer-wrap-check\"");
        indexHtml.Should().Contain("id=\"btn-log-viewer-copy\"");
        indexHtml.Should().Contain("id=\"btn-log-viewer-close\"");
        indexHtml.Should().Contain("<script defer src=\"/js/log-viewer.js\"></script>");

        // 新規追加領域はインライン onclick / style ゼロ
        int dashBtnStart = indexHtml.IndexOf("id=\"btn-dash-open-log-files\"", StringComparison.Ordinal);
        dashBtnStart.Should().BeGreaterThan(0);
        string dashBtnTag = indexHtml[dashBtnStart..indexHtml.IndexOf("</button>", dashBtnStart, StringComparison.Ordinal)];
        Regex.IsMatch(dashBtnTag, @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("btn-dash-open-log-files にインライン onclick / style を付与してはいけません");

        int viewerStart = indexHtml.IndexOf("id=\"log-viewer-modal\"", StringComparison.Ordinal);
        int viewerEnd = indexHtml.IndexOf("<script defer src=\"/js/share-links.js\"></script>", viewerStart, StringComparison.Ordinal);
        viewerStart.Should().BeGreaterThan(0);
        viewerEnd.Should().BeGreaterThan(viewerStart);
        string viewerMarkup = indexHtml[viewerStart..viewerEnd];
        Regex.IsMatch(viewerMarkup, @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("log-viewer-modal にはインライン onclick / style を記述してはいけません");

        // JS 安全性: .innerHTML / window.confirm 禁止
        logViewerJs.Should().NotContain(".innerHTML");
        logViewerJs.Should().NotContain("window.confirm");
        logViewerJs.Should().Contain("textContent");
        logViewerJs.Should().Contain("addEventListener");

        int renderFnStart = securityLogsJs.IndexOf("function renderLogFilesTable()", StringComparison.Ordinal);
        int renderFnEnd = securityLogsJs.IndexOf("async function loadLogFiles(", renderFnStart, StringComparison.Ordinal);
        renderFnStart.Should().BeGreaterThan(0);
        renderFnEnd.Should().BeGreaterThan(renderFnStart);
        string renderFnBody = securityLogsJs[renderFnStart..renderFnEnd];
        renderFnBody.Should().NotContain(".innerHTML");
        renderFnBody.Should().NotContain("onclick");
        renderFnBody.Should().Contain("openLogFileViewer");
        renderFnBody.Should().Contain("addEventListener");

        // Desktop AXAML バインディング検証
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("ログ管理 &amp; 監査");
        axaml.Should().Contain("SelectScr043TabCommand");
        axaml.Should().Contain("IsScr043AuditTab");
        axaml.Should().Contain("IsScr043FilesTab");
        axaml.Should().Contain("OpenLogFileViewerCommand");
        axaml.Should().Contain("IsLogViewerOpen");
        axaml.Should().Contain("OpenSystemAccessLogsFromDashboardCommand");
        axaml.Should().Contain("過去ログ・全ログを確認 →");
    }

    /// <summary>
    /// [UT_WEBUI_AUDIT_BACKUP_001_StructuredAuditDetailAndSafeAutoBackupBrowse]
    /// 監査ログ詳細の日本語キー/値整形表示・生 JSON ブロック削除、モジュール管理の生 JSON ブロック削除、
    /// 定期自動バックアップのラベル・※補足分離と安全なフォルダ参照 UI（Web / Desktop 両対応）を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_AUDIT_BACKUP_001_StructuredAuditDetailAndSafeAutoBackupBrowse()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string securityLogsJs = File.ReadAllText(Path.Combine(webRoot, "js", "security-logs.js"), Encoding.UTF8);
        string vfsJs = File.ReadAllText(Path.Combine(webRoot, "js", "vfs.js"), Encoding.UTF8);
        string backupsJs = File.ReadAllText(Path.Combine(webRoot, "js", "backups.js"), Encoding.UTF8);
        string modulesJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules.js"), Encoding.UTF8);
        string modulesEditorsJs = File.ReadAllText(Path.Combine(webRoot, "js", "modules-editors.js"), Encoding.UTF8);

        foreach ((string name, string code) in new[]
        {
            ("security-logs.js", securityLogsJs),
            ("vfs.js", vfsJs),
            ("backups.js", backupsJs),
            ("modules.js", modulesJs),
            ("modules-editors.js", modulesEditorsJs),
        })
        {
            if (TryRunNodeSyntaxCheck(code, out string? err))
            {
                err.Should().BeNullOrEmpty($"js/{name} に構文エラーがあってはいけません: {err}");
            }
        }

        // Web UI: 監査詳細の整形表示のみ（生 JSON ブロック完全削除）
        indexHtml.Should().Contain("id=\"audit-detail-structured\"");
        indexHtml.Should().NotContain("audit-detail-json");
        indexHtml.Should().NotContain("audit-raw-json-details");
        indexHtml.Should().NotContain("元の詳細データ (JSON) を表示");
        indexHtml.Should().NotContain(">Detail JSON:<");
        securityLogsJs.Should().NotContain("audit-detail-json");
        securityLogsJs.Should().NotContain("prettyFormatAuditDetailJson");

        // Web UI: モジュール管理の生 JSON ブロック完全削除 & サブタイトル整合
        indexHtml.Should().Contain("組み込み拡張モジュールの稼働状態・バージョン・依存関係および設定を管理できます。");
        indexHtml.Should().NotContain("マスク済み設定を確認できます。");
        modulesJs.Should().NotContain("createModuleSettingsViewerElement");
        modulesEditorsJs.Should().NotContain("createModuleSettingsViewerElement");
        modulesEditorsJs.Should().NotContain("モジュール設定を表示(機密値はマスク済み)");

        int stStart = securityLogsJs.IndexOf("function renderAuditDetailStructured(", StringComparison.Ordinal);
        int stEnd = securityLogsJs.IndexOf("let auditCurrentPage", stStart, StringComparison.Ordinal);
        stStart.Should().BeGreaterThan(0);
        stEnd.Should().BeGreaterThan(stStart);
        string stBody = securityLogsJs[stStart..stEnd];
        stBody.Should().NotContain(".innerHTML");
        stBody.Should().Contain("textContent");
        stBody.Should().Contain("追加の詳細情報はありません。");
        securityLogsJs.Should().Contain("deviceName: 'デバイス名'");
        securityLogsJs.Should().Contain("mode: '認証方式'");

        // Web UI: 定期自動バックアップの※補足分離 & フォルダ参照ボタン（ゼロインライン）
        indexHtml.Should().Contain("id=\"btn-bk-auto-dir-browse\"");
        indexHtml.Should().Contain("※ 未作成のフォルダは自動作成されます。保存先ドライブの使用率が 80% 以上の場合は安全のため中断されます。");
        indexHtml.Should().Contain("※ 変更しない場合は空欄のままにしてください。");
        Regex.IsMatch(indexHtml, @"<button[^>]*id=""btn-bk-auto-dir-browse""[^>]*\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("btn-bk-auto-dir-browse にインライン onclick / style を付与してはいけません");
        backupsJs.Should().Contain("btn-bk-auto-dir-browse");
        backupsJs.Should().Contain("addEventListener('click'");
        backupsJs.Should().Contain("excludeSystemDirs: true");
        backupsJs.Should().Contain("replaceMode: true");
        vfsJs.Should().Contain("qsParams.set('excludeSystemDirs', 'true')");
        vfsJs.Should().Contain("isBlockedAutoBackupFolderSelection");

        // Desktop AXAML バインディング検証
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("HasSelectedAuditDetailItems");
        axaml.Should().Contain("IsSelectedAuditDetailEmpty");
        axaml.Should().Contain("SelectedAuditLogRow.DetailItems");
        axaml.Should().NotContain("元の詳細データ (JSON) を表示");
        axaml.Should().NotContain("DetailJsonPretty");
        axaml.Should().Contain("組み込み拡張モジュールの稼働状態・バージョン・依存関係および設定を管理できます。");
        axaml.Should().NotContain("マスク済み設定を確認できます。");
        axaml.Should().NotContain("モジュール設定を表示(機密値はマスク済み)");
        axaml.Should().Contain("CommandParameter=\"AutoBackupDir\"");
        axaml.Should().Contain("※ 未作成のフォルダは自動作成されます。保存先ドライブの使用率が 80% 以上の場合は安全のため中断されます。");
        axaml.Should().Contain("※ 変更しない場合は空欄のままにしてください。");
    }

    /// <summary>
    /// [UT_WEBUI_HOLIDAY_001_Section12HolidayCalendarAndScheduleHolidayPolicyUi]
    /// SCR-040 セクション 12「祝日カレンダー設定」の DOM/JS 実装、ゼロインライン・XSS 安全規約、
    /// 接続許可時間帯の HolidayPolicy 4 選択肢 UI、および Desktop AXAML バインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_HOLIDAY_001_Section12HolidayCalendarAndScheduleHolidayPolicyUi()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string holidayJs = File.ReadAllText(Path.Combine(webRoot, "js", "holiday-calendar.js"), Encoding.UTF8);
        string accessControlJs = File.ReadAllText(Path.Combine(webRoot, "js", "access-control.js"), Encoding.UTF8);
        string settingsJs = File.ReadAllText(Path.Combine(webRoot, "js", "settings.js"), Encoding.UTF8);

        // JS 構文チェック
        foreach ((string name, string code) in new[]
        {
            ("holiday-calendar.js", holidayJs),
            ("access-control.js", accessControlJs),
        })
        {
            ValidateJavaScript(code, 1).Should().BeEmpty($"js/{name} に JS 構文エラーが存在してはいけません");
            if (TryRunNodeSyntaxCheck(code, out string? nodeErr))
            {
                nodeErr.Should().BeNullOrWhiteSpace($"js/{name} の node --check で構文エラーが検出されてはいけません: {nodeErr}");
            }
        }

        // Web UI: ナビ項目・セクション 12・主要コントロール ID・defer 読み込み
        indexHtml.Should().Contain("id=\"nav-scr040-sec-12\"");
        indexHtml.Should().Contain("data-scr040-section=\"scr040-sec-12\">12. 祝日カレンダー設定</button>");
        indexHtml.Should().Contain("<script defer src=\"/js/holiday-calendar.js\"></script>");
        settingsJs.Should().Contain("loadHolidayCalendarSection");

        string[] requiredHolidayIds =
        [
            "scr040-sec-12",
            "hc-readonly-notice",
            "hc-error-box",
            "hc-feedback-box",
            "hc-summary-csv-status",
            "hc-summary-csv-range",
            "hc-summary-csv-updated",
            "hc-summary-counts",
            "hc-csv-file",
            "btn-hc-upload-csv",
            "btn-hc-fetch-cao",
            "btn-hc-clear-csv",
            "hc-clear-csv-confirm",
            "btn-hc-clear-csv-confirm",
            "btn-hc-clear-csv-cancel",
            "hc-custom-date",
            "hc-custom-name",
            "btn-hc-add-custom",
            "hc-custom-list",
            "hc-excluded-date",
            "hc-excluded-note",
            "btn-hc-add-excluded",
            "hc-excluded-list",
            "btn-hc-save-custom",
            "hc-preview-year",
            "btn-hc-refresh-preview",
            "hc-preview-tbody",
        ];
        foreach (string id in requiredHolidayIds)
        {
            indexHtml.Should().Contain($"id=\"{id}\"");
        }

        // インライン onclick / style 属性禁止
        Regex.IsMatch(indexHtml, @"<button[^>]*id=""nav-scr040-sec-12""[^>]*\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("nav-scr040-sec-12 にインライン onclick / style を付与してはいけません");

        int sec12Start = indexHtml.IndexOf("id=\"scr040-sec-12\"", StringComparison.Ordinal);
        int footerStart = indexHtml.IndexOf("id=\"settings-error-box\"", StringComparison.Ordinal);
        sec12Start.Should().BeGreaterThan(0);
        footerStart.Should().BeGreaterThan(sec12Start);
        string sec12Markup = indexHtml[sec12Start..footerStart];
        Regex.IsMatch(sec12Markup, @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("セクション 12 にはインライン onclick / style を記述してはいけません");

        // JS 安全性: .innerHTML / window.confirm 禁止、textContent & addEventListener 使用
        holidayJs.Should().NotContain(".innerHTML");
        holidayJs.Should().NotContain("window.confirm");
        holidayJs.Should().Contain("textContent");
        holidayJs.Should().Contain("addEventListener");
        holidayJs.Should().Contain("自動計算");
        holidayJs.Should().Contain("内閣府CSV");
        holidayJs.Should().Contain("カスタム");
        holidayJs.Should().Contain("除外");

        // access-control.js: HolidayPolicy 4 選択肢 & 安全性
        accessControlJs.Should().NotContain(".innerHTML");
        accessControlJs.Should().NotContain("window.confirm");
        accessControlJs.Should().Contain("Normal");
        accessControlJs.Should().Contain("DenyAllDay");
        accessControlJs.Should().Contain("TreatAsSunday");
        accessControlJs.Should().Contain("AllowAllDay");
        accessControlJs.Should().Contain("通常曜日として扱う (既定)");
        accessControlJs.Should().Contain("祝日は終日接続を拒否する");
        accessControlJs.Should().Contain("祝日を日曜日と同じ時間帯で扱う");
        accessControlJs.Should().Contain("祝日は終日接続を許可する");
        accessControlJs.Should().Contain("祝日判定にはサーバー設定「12. 祝日カレンダー設定」の内容が使用されます。");

        // Desktop AXAML バインディング & XML 整形式検証
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        string[] requiredAxamlTokens =
        [
            "x:Name=\"Scr040Sec12\"",
            "12. 祝日カレンダー設定",
            "DetailScheduleHolidayPolicy",
            "GroupEditScheduleHolidayPolicy",
            "HolidayPolicyOptions",
            "UploadHolidayCsvCommand",
            "FetchCabinetOfficeHolidayCsvCommand",
            "RequestClearHolidayCsvCommand",
            "ConfirmClearHolidayCsvCommand",
            "SaveHolidayCalendarCommand",
            "LoadHolidayPreviewCommand",
        ];
        foreach (string token in requiredAxamlTokens)
        {
            axaml.Should().Contain(token);
        }

        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_SPRAY_001_PasswordSpraySettingsUiAndAxamlBindings]
    /// SCR-040 セクション 9 のパスワードスプレー対策設定 UI、ゼロインライン／XSS 安全規約、
    /// security-logs.js 読込/保存結線、および Desktop AXAML バインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SPRAY_001_PasswordSpraySettingsUiAndAxamlBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string securityLogsJs = File.ReadAllText(Path.Combine(webRoot, "js", "security-logs.js"), Encoding.UTF8);

        ValidateJavaScript(securityLogsJs, 1).Should().BeEmpty("js/security-logs.js に JS 構文エラーが存在してはいけません");
        if (TryRunNodeSyntaxCheck(securityLogsJs, out string? nodeErr))
        {
            nodeErr.Should().BeNullOrWhiteSpace($"js/security-logs.js の node --check で構文エラーが検出されてはいけません: {nodeErr}");
        }

        int boxStart = indexHtml.IndexOf("class=\"ipblock-spray-box\"", StringComparison.Ordinal);
        boxStart.Should().BeGreaterThan(0);
        int boxEnd = indexHtml.IndexOf("</div>\r\n          </div>", boxStart, StringComparison.Ordinal);
        boxEnd.Should().BeGreaterThan(boxStart);
        string sprayMarkup = indexHtml[boxStart..boxEnd];
        sprayMarkup.Should().Contain("id=\"s-spray-en\"");
        sprayMarkup.Should().Contain("id=\"s-spray-ip-users\"");
        sprayMarkup.Should().Contain("id=\"s-spray-win\"");
        sprayMarkup.Should().Contain("id=\"s-spray-dist-users\"");
        Regex.IsMatch(sprayMarkup, @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("パスワードスプレー設定ブロックにはインライン onclick / style を記述してはいけません");

        securityLogsJs.Should().Contain("passwordSprayProtectionEnabled");
        securityLogsJs.Should().Contain("passwordSprayUniqueUsersThreshold");
        securityLogsJs.Should().Contain("passwordSprayWindowMinutes");
        securityLogsJs.Should().Contain("passwordSprayDistributedThreshold");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("SettingPasswordSprayProtectionEnabled");
        axaml.Should().Contain("SettingPasswordSprayUniqueUsersThreshold");
        axaml.Should().Contain("SettingPasswordSprayWindowMinutes");
        axaml.Should().Contain("SettingPasswordSprayDistributedThreshold");
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_HOLIDAY_002_DateRangeInputsAndValidation]
    /// カスタム休日・祝日除外日の「開始日〜終了日 (任意)」範囲指定 UI、範囲展開・過去日付・逆転・上限検証、
    /// ゼロインライン／XSS 安全規約、および Desktop AXAML バインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_HOLIDAY_002_DateRangeInputsAndValidation()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string holidayJs = File.ReadAllText(Path.Combine(webRoot, "js", "holiday-calendar.js"), Encoding.UTF8);

        ValidateJavaScript(holidayJs, 1).Should().BeEmpty("js/holiday-calendar.js に JS 構文エラーが存在してはいけません");
        if (TryRunNodeSyntaxCheck(holidayJs, out string? nodeErr))
        {
            nodeErr.Should().BeNullOrWhiteSpace($"js/holiday-calendar.js の node --check で構文エラーが検出されてはいけません: {nodeErr}");
        }

        indexHtml.Should().Contain("id=\"hc-custom-end-date\"");
        indexHtml.Should().Contain("id=\"hc-excluded-end-date\"");
        indexHtml.Should().Contain("終了日 (任意)");

        int sec12Start = indexHtml.IndexOf("id=\"scr040-sec-12\"", StringComparison.Ordinal);
        int footerStart = indexHtml.IndexOf("id=\"settings-error-box\"", StringComparison.Ordinal);
        sec12Start.Should().BeGreaterThan(0);
        footerStart.Should().BeGreaterThan(sec12Start);
        Regex.IsMatch(indexHtml[sec12Start..footerStart], @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("セクション 12 にはインライン onclick / style を記述してはいけません");

        holidayJs.Should().NotContain(".innerHTML");
        holidayJs.Should().NotContain("window.confirm");
        holidayJs.Should().Contain("HC_MAX_RANGE_DAYS");
        holidayJs.Should().Contain("hcExpandDateRange");
        holidayJs.Should().Contain("開始日を指定してください。");
        holidayJs.Should().Contain("終了日は開始日以降の日付を指定してください。");
        holidayJs.Should().Contain("過去の日付は新規追加できません。当日以降の日付を指定してください。");
        holidayJs.Should().Contain("1 回の範囲指定は最大 ${HC_MAX_RANGE_DAYS} 日間までです。");
        holidayJs.Should().Contain("hcApplyMinDateAttributes");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("HolidayCustomEndDateText");
        axaml.Should().Contain("HolidayExcludedEndDateText");
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_SCHED_001_AllDayButtonAndDuplicateScheduleGuard]
    /// 接続許可時間帯エディターの「終日」ボタン (00:00 〜 24:00)、同一曜日・同一時間帯の重複防止メッセージ、
    /// ゼロインライン・XSS 安全規約、および Desktop AXAML バインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SCHED_001_AllDayButtonAndDuplicateScheduleGuard()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string accessControlJs = File.ReadAllText(Path.Combine(webRoot, "js", "access-control.js"), Encoding.UTF8);

        ValidateJavaScript(accessControlJs, 1).Should().BeEmpty("js/access-control.js に JS 構文エラーが存在してはいけません");
        if (TryRunNodeSyntaxCheck(accessControlJs, out string? nodeErr))
        {
            nodeErr.Should().BeNullOrWhiteSpace($"js/access-control.js の node --check で構文エラーが検出されてはいけません: {nodeErr}");
        }

        accessControlJs.Should().NotContain(".innerHTML");
        accessControlJs.Should().NotContain("window.confirm");
        accessControlJs.Should().Contain("'終日'");
        accessControlJs.Should().Contain("'00:00'");
        accessControlJs.Should().Contain("'24:00'");
        accessControlJs.Should().Contain("同一の曜日・時間帯 (");
        accessControlJs.Should().Contain("は既に登録されています。");
        accessControlJs.Should().Contain("addEventListener");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        axaml.Should().Contain("SetDetailScheduleAllDayCommand");
        axaml.Should().Contain("SetGroupEditScheduleAllDayCommand");
        axaml.Should().Contain("Content=\"終日\"");
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [TryRunNodeSyntaxCheck] 環境に Node.js (<c>node</c>) が利用可能な場合のみ <c>node --check</c> による追加検証を実行します。
    /// </summary>
    private static bool TryRunNodeSyntaxCheck(string jsContent, out string? errorOutput)
    {
        errorOutput = null;
        string tempFile = Path.Combine(Path.GetTempPath(), $"vftp-js-check-{Guid.NewGuid():N}.js");
        try
        {
            File.WriteAllText(tempFile, jsContent, new UTF8Encoding(false));
            var psi = new ProcessStartInfo("node", $"--check \"{tempFile}\"")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            if (proc.ExitCode != 0)
            {
                errorOutput = string.IsNullOrWhiteSpace(stderr) ? $"node --check exited with {proc.ExitCode}" : stderr.Trim();
            }

            return true;
        }
        catch
        {
            // Node.js 未導入環境では C# パーサ検証にフォールバック
            return false;
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch { /* ignore cleanup errors */ }
            }
        }
    }

    /// <summary>
    /// [UT_WEBUI_CERT_AUTORELOAD_001_AutoReloadUiHasNoInnerHtmlOrInlineHandlers]
    /// 手動インポート証明書のファイル監視自動更新 UI（<c>certificates-auto-reload.js</c> および <c>index.html</c> 新規要素）に
    /// <c>.innerHTML</c>・<c>window.confirm</c>・インライン <c>style=</c>/<c>onclick=</c> が含まれず、必要な ID・イベント登録が揃っていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_CERT_AUTORELOAD_001_AutoReloadUiHasNoInnerHtmlOrInlineHandlers()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string js = File.ReadAllText(Path.Combine(webRoot, "js", "certificates-auto-reload.js"), Encoding.UTF8);
        string certsJs = File.ReadAllText(Path.Combine(webRoot, "js", "certificates.js"), Encoding.UTF8);

        js.Should().NotContain(".innerHTML");
        js.Should().NotContain("window.confirm");
        js.Should().Contain("document.createElement");
        js.Should().Contain("textContent");
        js.Should().Contain("addEventListener");
        js.Should().Contain("/auto-reload/check");
        js.Should().Contain("/auto-reload");
        certsJs.Should().Contain("enhanceCertTableWithAutoReloadUi");
        certsJs.Should().Contain("getManualCertAutoReloadPayload");

        html.Should().Contain("id=\"c-auto-reload-enabled\"");
        html.Should().Contain("id=\"c-source-cert-path\"");
        html.Should().Contain("id=\"c-source-key-path\"");
        html.Should().Contain("id=\"cert-autoreload-modal\"");
        html.Should().Contain("src=\"/js/certificates-auto-reload.js\"");

        int modalIdx = html.IndexOf("id=\"cert-autoreload-modal\"", StringComparison.Ordinal);
        modalIdx.Should().BeGreaterThan(0);
        int modalEnd = html.IndexOf("<script", modalIdx, StringComparison.Ordinal);
        string modalMarkup = html[modalIdx..modalEnd];
        modalMarkup.Should().NotContain("style=").And.NotContain("onclick=");
    }

    /// <summary>
    /// [UT_WEBUI_SMB_001_SmbSharesAndUncFolderBrowserUiAndAxamlBindings]
    /// ストレージ管理の SMB/UNC ネットワーク共有 UI（<c>js/smb-shares.js</c>）、VFS フォルダブラウザーの
    /// ネットワークドライブ／SMB 共有ルート・直接 UNC 遷移、SCR-041 ヒント連携、ゼロインライン／XSS 安全規約、
    /// および Desktop AXAML バインディング整合性を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SMB_001_SmbSharesAndUncFolderBrowserUiAndAxamlBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string smbJs = File.ReadAllText(Path.Combine(webRoot, "js", "smb-shares.js"), Encoding.UTF8);
        string vfsJs = File.ReadAllText(Path.Combine(webRoot, "js", "vfs.js"), Encoding.UTF8);
        string quotasJs = File.ReadAllText(Path.Combine(webRoot, "js", "vfs-acl-quotas.js"), Encoding.UTF8);

        ValidateJavaScript(smbJs, 1).Should().BeEmpty("js/smb-shares.js に JS 構文エラーが存在してはいけません");
        if (TryRunNodeSyntaxCheck(smbJs, out string? nodeErr))
        {
            nodeErr.Should().BeNullOrWhiteSpace($"js/smb-shares.js の node --check で構文エラーが検出されてはいけません: {nodeErr}");
        }

        // ゼロインライン・XSS 安全規約
        smbJs.Should().NotContain(".innerHTML");
        smbJs.Should().NotContain("window.confirm");
        smbJs.Should().Contain("document.createElement");
        smbJs.Should().Contain("textContent");
        smbJs.Should().Contain("addEventListener");
        smbJs.Should().Contain("/api/v1/storage/smb-shares");
        smbJs.Should().Contain("/api/v1/storage/smb-shares/test");
        smbJs.Should().Contain("/connect");
        smbJs.Should().Contain("/disconnect");
        smbJs.Should().Contain("空欄のまま保存すると既存パスワードを維持します");
        quotasJs.Should().Contain("loadSmbShares");

        // 新規 SMB カードのマークアップにインライン style / onclick がないこと
        int cardStart = indexHtml.IndexOf("id=\"smb-shares-card\"", StringComparison.Ordinal);
        cardStart.Should().BeGreaterThan(0);
        int cardEnd = indexHtml.IndexOf("<div class=\"card\">", cardStart, StringComparison.Ordinal);
        cardEnd.Should().BeGreaterThan(cardStart);
        string smbMarkup = indexHtml[cardStart..cardEnd];
        Regex.IsMatch(smbMarkup, @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("smb-shares-card にはインライン onclick / style を記述してはいけません");

        string[] requiredSmbIds =
        [
            "btn-smb-refresh",
            "smb-readonly-notice",
            "smb-feedback-box",
            "smb-error-box",
            "smb-display-name",
            "smb-unc-path",
            "smb-username",
            "smb-password",
            "smb-clear-password",
            "smb-enabled",
            "smb-auto-connect",
            "smb-connect-now",
            "smb-test-result",
            "btn-smb-test",
            "btn-smb-save",
            "btn-smb-cancel-edit",
            "smb-delete-confirm-box",
            "btn-smb-confirm-delete",
            "btn-smb-cancel-delete",
            "smb-shares-tbody",
        ];
        foreach (string id in requiredSmbIds)
        {
            indexHtml.Should().Contain($"id=\"{id}\"");
        }

        // VFS フォルダブラウザーの UNC 直接入力 & SMB 共有ルート対応
        indexHtml.Should().Contain("id=\"fb-direct-path-input\"");
        indexHtml.Should().Contain("id=\"fb-btn-go-path\"");
        indexHtml.Should().Contain("ネットワーク共有 (SMB / UNC)");
        vfsJs.Should().Contain("NetworkShare");
        vfsJs.Should().Contain("navigateFolderBrowserDirectPath");
        vfsJs.Should().Contain("SMB共有");
        vfsJs.Should().Contain("ネットワーク");
        vfsJs.Should().NotContain("container.innerHTML");
        vfsJs.Should().NotContain("listEl.innerHTML");

        // SCR-041 ヒント連携
        indexHtml.Should().Contain("認証が必要な Samba / Windows 共有の場合は「ストレージ管理」の「ネットワーク共有 (SMB / UNC)」で事前に資格情報を登録して接続できます。");

        // Desktop AXAML バインディング & XML 整形式検証
        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        string[] requiredAxamlTokens =
        [
            "ネットワーク共有 (SMB / UNC)",
            "LoadSmbSharesCommand",
            "TestSmbShareConnectionCommand",
            "SaveSmbShareCommand",
            "ConnectSmbShareRowCommand",
            "DisconnectSmbShareRowCommand",
            "EditSmbShareRowCommand",
            "RequestDeleteSmbShareRowCommand",
            "ConfirmDeleteSmbShareRowCommand",
            "FolderBrowserDirectPathInput",
            "NavigateFolderBrowserDirectPathCommand",
            "ShowSmbSharesReadOnlyNotice",
            "IsSmbPasswordInputEnabled",
        ];
        foreach (string token in requiredAxamlTokens)
        {
            axaml.Should().Contain(token);
        }

        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_SMB_CRED_AND_CERT_BROWSER_001_UiSafetySyntaxAndAxamlBindings]
    /// SMB 資格情報プロファイル UI・3 モード認証・仮想ドライブレター選択・証明書用サーバーファイル選択モーダル UI の
    /// JS 構文、XSS 安全規約（<c>.innerHTML</c>/<c>window.confirm</c>/インライン <c>style=</c>/<c>onclick=</c> ゼロ）、
    /// 必須 DOM ID、および Desktop AXAML バインディング整合性を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_SMB_CRED_AND_CERT_BROWSER_001_UiSafetySyntaxAndAxamlBindings()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string credJs = File.ReadAllText(Path.Combine(webRoot, "js", "smb-credentials.js"), Encoding.UTF8);
        string smbJs = File.ReadAllText(Path.Combine(webRoot, "js", "smb-shares.js"), Encoding.UTF8);
        string cfbJs = File.ReadAllText(Path.Combine(webRoot, "js", "certificates-file-browser.js"), Encoding.UTF8);
        string vfsJs = File.ReadAllText(Path.Combine(webRoot, "js", "vfs.js"), Encoding.UTF8);

        foreach ((string name, string content) in new[]
        {
            ("js/smb-credentials.js", credJs),
            ("js/smb-shares.js", smbJs),
            ("js/certificates-file-browser.js", cfbJs),
        })
        {
            ValidateJavaScript(content, 1).Should().BeEmpty($"{name} に JS 構文エラーが存在してはいけません");
            if (TryRunNodeSyntaxCheck(content, out string? nodeErr))
            {
                nodeErr.Should().BeNullOrWhiteSpace($"{name} の node --check で構文エラーが検出されてはいけません: {nodeErr}");
            }

            content.Should().NotContain(".innerHTML", $"{name} は XSS 防止のため .innerHTML を使用してはいけません");
            content.Should().NotContain("window.confirm", $"{name} は window.confirm を使用してはいけません");
            content.Should().Contain("document.createElement");
            content.Should().Contain("textContent");
            content.Should().Contain("addEventListener");
        }

        // 資格情報プロファイルカード・共有カード・ファイル選択モーダルにインライン style / onclick がないこと
        int credStart = indexHtml.IndexOf("id=\"smb-credentials-card\"", StringComparison.Ordinal);
        credStart.Should().BeGreaterThan(0);
        int credEnd = indexHtml.IndexOf("id=\"smb-shares-card\"", credStart, StringComparison.Ordinal);
        credEnd.Should().BeGreaterThan(credStart);
        Regex.IsMatch(indexHtml[credStart..credEnd], @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("smb-credentials-card にインライン onclick / style を含めてはいけません");

        int cfbStart = indexHtml.IndexOf("id=\"cert-file-browser-modal\"", StringComparison.Ordinal);
        cfbStart.Should().BeGreaterThan(0);
        int cfbEnd = indexHtml.IndexOf("<script", cfbStart, StringComparison.Ordinal);
        cfbEnd.Should().BeGreaterThan(cfbStart);
        Regex.IsMatch(indexHtml[cfbStart..cfbEnd], @"\b(onclick|style)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Should().BeFalse("cert-file-browser-modal にインライン onclick / style を含めてはいけません");

        foreach (string id in new[]
        {
            "btn-smb-cred-refresh",
            "smb-cred-name",
            "smb-cred-username",
            "smb-cred-password",
            "smb-cred-memo",
            "btn-smb-cred-save",
            "smb-cred-delete-confirm-box",
            "smb-credentials-tbody",
            "smb-virtual-drive-letter",
            "smb-auth-mode-profile",
            "smb-auth-mode-custom",
            "smb-auth-mode-anonymous",
            "smb-credential-profile-id",
            "btn-browse-manual-cert-path",
            "btn-browse-manual-key-path",
            "btn-browse-ar-cert-path",
            "btn-browse-ar-key-path",
            "cfb-filter-badge",
            "cfb-direct-path-input",
            "btn-cfb-go-path",
            "cfb-list",
            "btn-cfb-select",
        })
        {
            indexHtml.Should().Contain($"id=\"{id}\"");
        }

        indexHtml.Should().Contain("<option value=\"E:\">E:</option>");
        indexHtml.Should().Contain("<option value=\"Z:\">Z:</option>");
        vfsJs.Should().Contain("fb-kind-vdrive");
        vfsJs.Should().Contain("仮想ドライブ");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        foreach (string token in new[]
        {
            "資格情報プロファイル (SMB / CIFS)",
            "LoadSmbCredentialProfilesCommand",
            "SaveSmbCredentialProfileCommand",
            "ConfirmDeleteSmbCredentialProfileRowCommand",
            "IsSmbAuthModeProfile",
            "IsSmbAuthModeCustom",
            "IsSmbAuthModeAnonymous",
            "SelectedSmbVirtualDriveLetter",
            "OpenCertFileBrowserCommand",
            "IsCertFileBrowserOpen",
            "ConfirmCertFileBrowserCommand",
            "CancelCertFileBrowserCommand",
            "OnCertFileBrowserDoubleTapped",
        })
        {
            axaml.Should().Contain(token);
        }

        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_CERT_ACTIONS_001_DuplicateOverwriteAndFallbackSelfSigned_ZeroInlineAndBindingsValid]
    /// 同一証明書上書き確認 UI および既定自己署名証明書切替 UI（Web UI / Desktop UI）の
    /// ゼロインライン・textContent 安全描画・要素 ID・AXAML バインディング・XML 整形式を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_CERT_ACTIONS_001_DuplicateOverwriteAndFallbackSelfSigned_ZeroInlineAndBindingsValid()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
        string js = File.ReadAllText(Path.Combine(webRoot, "js", "certificates-actions.js"), Encoding.UTF8);

        js.Should().NotContain(".innerHTML");
        js.Should().NotContain("window.confirm");
        js.Should().NotContain("onclick=");
        js.Should().NotContain("onchange=");
        js.Should().NotContain("style=");
        js.Should().Contain("document.createElement");
        js.Should().Contain("textContent");
        js.Should().Contain("addEventListener");
        js.Should().Contain("DUPLICATE_CERTIFICATE");
        js.Should().Contain("/api/v1/certificates/fallback-self-signed");
        js.Should().Contain("既定の自己署名証明書に戻す");
        js.Should().Contain("既存の証明書を上書き更新する");

        indexHtml.Should().Contain("id=\"cert-manual-duplicate-confirm\"");
        indexHtml.Should().Contain("src=\"/js/certificates-actions.js\"");

        string axamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(axamlPath, Encoding.UTF8);
        foreach (string token in new[]
        {
            "IsManualCertDuplicateConfirmOpen",
            "ConfirmOverwriteDuplicateCertificateCommand",
            "CancelOverwriteDuplicateCertificateCommand",
            "CanFallbackFtpsToDefaultSelfSigned",
            "CanFallbackMgmtToDefaultSelfSigned",
            "OpenFtpsFallbackConfirmCommand",
            "ConfirmFtpsFallbackToSelfSignedCommand",
            "OpenMgmtFallbackConfirmCommand",
            "ConfirmMgmtFallbackToSelfSignedCommand",
        })
        {
            axaml.Should().Contain(token);
        }

        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_CSP_001_StrictContentSecurityPolicyAndZeroInlineHtmlJs]
    /// DefaultContentSecurityPolicy から 'unsafe-inline' および ws:/wss: スキームワイルドカードが除去されていること、
    /// 各 CSP ポリシーが connect-src 'self' へ引き締められていること、ならびに
    /// index.html / share.html / wwwroot/js/*.js にインライン style・イベントハンドラ・eval が存在しないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_CSP_001_StrictContentSecurityPolicyAndZeroInlineHtmlJs()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string middlewarePath = Path.GetFullPath(Path.Combine(webRoot, "..", "Security", "SecurityHeadersMiddleware.cs"));
        string middlewareSource = File.ReadAllText(middlewarePath, Encoding.UTF8);

        Match cspMatch = Regex.Match(
            middlewareSource,
            @"DefaultContentSecurityPolicy\s*=\s*""([^""]+)""",
            RegexOptions.CultureInvariant);
        cspMatch.Success.Should().BeTrue("SecurityHeadersMiddleware must define DefaultContentSecurityPolicy");
        string defaultCsp = cspMatch.Groups[1].Value;
        defaultCsp.Should().Contain("script-src 'self'");
        defaultCsp.Should().Contain("style-src 'self'");
        defaultCsp.Should().Contain("img-src 'self' data: blob:;");
        defaultCsp.Should().Contain("connect-src 'self';");
        defaultCsp.Should().NotContain("'unsafe-inline'");
        defaultCsp.Should().NotContain("ws:");
        defaultCsp.Should().NotContain("wss:");

        foreach (string policyName in new[] { "DocsContentSecurityPolicy", "PublicShareContentSecurityPolicy" })
        {
            Match otherMatch = Regex.Match(
                middlewareSource,
                $@"{policyName}\s*=\s*""([^""]+)""",
                RegexOptions.CultureInvariant);
            otherMatch.Success.Should().BeTrue($"SecurityHeadersMiddleware must define {policyName}");
            string otherCsp = otherMatch.Groups[1].Value;
            otherCsp.Should().Contain("connect-src 'self';", $"{policyName} must restrict connect-src to 'self'");
            otherCsp.Should().NotContain("ws:", $"{policyName} must not allow ws: wildcard scheme");
            otherCsp.Should().NotContain("wss:", $"{policyName} must not allow wss: wildcard scheme");
        }

        var inlineEventRegex = new Regex(@"\bon(?:click|change|submit|input|keydown|keyup|mouseover|mouseout|focus|blur|load|error)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var inlineStyleRegex = new Regex(@"\bstyle\s*=\s*[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var evalRegex = new Regex(@"\beval\s*\(|\bnew\s+Function\s*\(", RegexOptions.CultureInvariant);

        foreach (string htmlName in new[] { "index.html", "share.html" })
        {
            string html = File.ReadAllText(Path.Combine(webRoot, htmlName), Encoding.UTF8);
            inlineEventRegex.Matches(html).Count.Should().Be(0, $"{htmlName} must not contain inline event attributes");
            inlineStyleRegex.Matches(html).Count.Should().Be(0, $"{htmlName} must not contain inline style attributes");
            Regex.IsMatch(html, @"<style\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .Should().BeFalse($"{htmlName} must not contain inline <style> tags");
            WebUiTestAssetLoader.ExtractInlineScriptBlocks(html)
                .Should().BeEmpty($"{htmlName} must not contain inline <script> blocks");
        }

        string jsDir = Path.Combine(webRoot, "js");
        foreach (string jsPath in Directory.EnumerateFiles(jsDir, "*.js", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(jsPath);
            string js = File.ReadAllText(jsPath, Encoding.UTF8);
            inlineEventRegex.Matches(js).Count.Should().Be(0, $"js/{name} must not contain inline event attributes in HTML strings");
            inlineStyleRegex.Matches(js).Count.Should().Be(0, $"js/{name} must not contain inline style attributes in HTML strings");
            evalRegex.IsMatch(js).Should().BeFalse($"js/{name} must not use eval() or new Function()");
        }
    }

    /// <summary>
    /// [UT_WEBUI_DB_POLICY_001_ServerSettingsBottomContainsReadOnlyDatabasePolicyNote]
    /// サーバー設定画面 (SCR-040) 下部に、SQLite / PostgreSQL の管理方針およびマニュアル参照の読み取り専用ガイドが
    /// Web UI / Desktop UI の両方に配置されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_DB_POLICY_001_ServerSettingsBottomContainsReadOnlyDatabasePolicyNote()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = File.ReadAllText(Path.Combine(webRoot, "index.html"), Encoding.UTF8);
        string desktopAxamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(desktopAxamlPath, Encoding.UTF8);

        Match noteMatch = Regex.Match(
            indexHtml,
            @"<aside\s+id=""scr040-db-policy-note""[\s\S]*?</aside>",
            RegexOptions.CultureInvariant);
        noteMatch.Success.Should().BeTrue("SCR-040 must include the read-only DB policy note block");
        string noteHtml = noteMatch.Value;
        noteHtml.Should().Contain("SQLite");
        noteHtml.Should().Contain("PostgreSQL");
        noteHtml.Should().Contain("appsettings.Production.json");
        noteHtml.Should().Contain("https://momo-i.github.io/JinraiFTPD/database-postgresql/");
        noteHtml.Should().NotContain("style=");
        noteHtml.Should().NotContain("onclick=");
        noteHtml.Should().NotContain("scr040-section");

        axaml.Should().Contain("x:Name=\"Scr040DbPolicyNote\"");
        axaml.Should().Contain("SQLite");
        axaml.Should().Contain("PostgreSQL");
        axaml.Should().Contain("appsettings.Production.json");
        axaml.Should().Contain("https://momo-i.github.io/JinraiFTPD/database-postgresql/");
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
    }

    /// <summary>
    /// [UT_WEBUI_MFA_LOGIN_001_TwoStepMfaUiAndDesktopParity]
    /// Web UI および Desktop UI の 2 段階 MFA ログイン（Step 1 非表示・幅広コード入力・「ログイン」ボタン・戻るボタン・状態リセット）を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_MFA_LOGIN_001_TwoStepMfaUiAndDesktopParity()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        string authJs = File.ReadAllText(Path.Combine(webRoot, "js", "auth.js"), Encoding.UTF8);
        string coreJs = File.ReadAllText(Path.Combine(webRoot, "js", "core.js"), Encoding.UTF8);
        string uiEventsJs = File.ReadAllText(Path.Combine(webRoot, "js", "ui-events.js"), Encoding.UTF8);

        html.Should().Contain("id=\"login-step1-box\"");
        html.Should().Contain("二要素認証コード");
        html.Should().Contain("6桁 TOTP または リカバリーコード");
        html.Should().Contain("id=\"btn-mfa-back\"");
        html.Should().Contain("id=\"btn-totp-submit\"");
        html.Should().Contain("class=\"mfa-code-input\"");
        html.Should().NotContain(">MFA 検証</button>");

        authJs.Should().Contain("function setLoginMfaStepActive(");
        authJs.Should().Contain("function returnToLoginStep1(");
        authJs.Should().Contain("resetMfaUiState");
        uiEventsJs.Should().Contain("returnToLoginStep1");
        coreJs.Should().Contain("resetMfaUiState");

        string desktopRoot = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop"));
        string axaml = File.ReadAllText(Path.Combine(desktopRoot, "Views", "MainWindow.axaml"), Encoding.UTF8);
        string vmAuth = File.ReadAllText(Path.Combine(desktopRoot, "ViewModels", "MainWindowViewModel.Auth.cs"), Encoding.UTF8);

        axaml.Should().Contain("IsVisible=\"{Binding IsLoginStep1Visible}\"");
        axaml.Should().Contain("二要素認証コード");
        axaml.Should().Contain("6桁 TOTP または リカバリーコード");
        axaml.Should().Contain("ReturnToLoginStep1Command");
        axaml.Should().NotContain("Content=\"MFA 検証\"");
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);

        vmAuth.Should().Contain("IsLoginStep1Visible => !IsMfaRequired");
        vmAuth.Should().Contain("public void ReturnToLoginStep1()");
    }

    /// <summary>
    /// [UT_WEBUI_LIGHT_THEME_001_ThemeLightCssOrderCoversDarkContainersAndZeroJsHardcodedColors]
    /// <c>theme-light.css</c> が最後に読み込まれ、主要な暗色コンテナ・SCR-040 カード・ダッシュボード・モバイルカード・JS セマンティッククラスを網羅して上書きしていること、
    /// および <c>wwwroot/js/*.js</c> にハードコードされた色リテラル（<c>style.color</c>/<c>style.background</c>/<c>style.border</c> 等）が残っていないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBUI_LIGHT_THEME_001_ThemeLightCssOrderCoversDarkContainersAndZeroJsHardcodedColors()
    {
        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string html = WebUiTestAssetLoader.LoadIndexHtml();
        IReadOnlyList<string> stylesheets = WebUiTestAssetLoader.ExtractLocalStylesheetLinks(html);
        stylesheets.Last().Should().Be("css/theme-light.css");

        string themeLightCss = File.ReadAllText(Path.Combine(webRoot, "css", "theme-light.css"), Encoding.UTF8);
        string[] requiredLightSelectors =
        [
            "html[data-theme=\"light\"]",
            ".u-st-166",
            ".u-st-167",
            ".u-st-197",
            ".u-st-251",
            ".u-st-314",
            ".u-st-321",
            ".u-st-324",
            ".u-st-400",
            ".dash-panel-card",
            ".dash-kpi-item",
            ".dash-telemetry-box",
            ".dash-today-stat-card",
            ".dash-storage-ignored-bar",
            ".dash-storage-ignored-list",
            ".stats-tab-btn.active",
            ".stats-filter-bar",
            "table.mobile-card-table tr",
            ".module-card-surface",
            ".module-sub-box",
            ".js-feedback-ok",
            ".js-feedback-err",
            ".setup-pill-active",
            ".audit-pill-auth",
        ];
        foreach (string selector in requiredLightSelectors)
        {
            themeLightCss.Should().Contain(selector, $"theme-light.css は '{selector}' をライトモード向けに上書きする必要があります");
        }

        // JS に色リテラルの直接代入が残っていないこと（borderRadius 等の非色プロパティは許容）
        var colorAssignRegex = new Regex(@"\.style\.(?:color|background(?:Color)?|border(?:Color|TopColor|RightColor|BottomColor|LeftColor)?)\s*=", RegexOptions.CultureInvariant);
        string jsDir = Path.Combine(webRoot, "js");
        foreach (string jsPath in Directory.EnumerateFiles(jsDir, "*.js", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(jsPath);
            string js = File.ReadAllText(jsPath, Encoding.UTF8);
            colorAssignRegex.Matches(js).Count.Should().Be(0, $"js/{name} にハードコード色のインライン style 代入を残してはいけません");
            js.Should().NotContain("style.cssText", $"js/{name} は style.cssText を使用せずセマンティッククラスを使用してください");
        }
    }

    private readonly record struct DelimiterFrame(char OpenChar, int Line, int Column, bool IsTemplateExpr);
}

