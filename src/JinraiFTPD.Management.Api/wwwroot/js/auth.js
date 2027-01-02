/**
 * @file auth.js
 * @description 認証・ログアウト・Passkey (WebAuthn)・初回セットアップウィザード・画面ルーティング・設定サブメニュー制御
 * @author momo-i
 * @created 2026-12-21
 * @updated 2027-01-02
 */

/**
 * [isMenuButtonVisible] 認証状態・初期化状態・ロールに応じて指定画面のメニュー表示可否を判定します。
 * @param {string} scr - 画面識別子（例: 'SCR-010'）
 * @returns {boolean} メニューボタンを表示する場合は true
 * @note isAuthenticated・isInitialized・currentRole のグローバル状態を参照します
 */
function isMenuButtonVisible(scr) {
  if (!isAuthenticated) {
    return isInitialized ? scr === 'SCR-003' : scr === 'SCR-002';
  }
  if (scr === 'SCR-002' || scr === 'SCR-003') return false;
  if (currentRole === 'SuperAdmin') return true;
  if (currentRole === 'Operator') return scr !== 'SCR-041' && scr !== 'SCR-044';
  return ['SCR-010', 'SCR-020', 'SCR-030', 'SCR-032', 'SCR-040', 'SCR-042', 'SCR-043', 'SCR-045', 'SCR-046', 'SCR-047', 'SCR-048', 'SCR-050'].includes(scr);
}

/**
 * [updateSidebar] 現在の認証状態と権限ロールに合わせてサイドバーのメニュー項目とログアウトボタンの表示を更新します。
 * @returns {void} なし
 * @note #sidebar button[data-scr] および btn-logout 要素の存在を前提とします
 */
function updateSidebar() {
  document.querySelectorAll('#sidebar button[data-scr]').forEach(b => {
    b.classList.toggle('hidden', !isMenuButtonVisible(b.dataset.scr));
    b.disabled = !isServerConnected;
  });
  const scr040Visible = isMenuButtonVisible('SCR-040');
  const scr040Wrap = document.getElementById('nav-scr040-wrap');
  if (scr040Wrap) {
    scr040Wrap.classList.toggle('hidden', !scr040Visible);
  }
  const scr040Toggle = document.getElementById('btn-scr040-submenu-toggle');
  if (scr040Toggle) {
    scr040Toggle.disabled = !isServerConnected;
  }
  if (!scr040Visible && typeof setSettingsSubmenuExpanded === 'function') {
    setSettingsSubmenuExpanded(false);
  }
  const logoutBtn = document.getElementById('btn-logout');
  logoutBtn.classList.toggle('hidden', !isAuthenticated);
  logoutBtn.disabled = !isServerConnected;
  const mobileLogoutBtn = document.getElementById('mobile-logout-btn');
  if (mobileLogoutBtn) {
    mobileLogoutBtn.classList.toggle('hidden', !isAuthenticated);
    mobileLogoutBtn.disabled = !isServerConnected;
  }
}

/**
 * [proceedToLogin] 初期セットアップ完了扱いとして未認証状態でログイン画面へ遷移します。
 * @returns {void} なし
 * @note SCR-003 画面要素が存在することを前提とします
 */
function proceedToLogin() {
  isInitialized = true;
  isAuthenticated = false;
  updateSidebar();
  showScreen('SCR-003');
  void refreshBootstrapPasskeyFlag();
}

/**
 * [showLoginNotice] ログイン画面の通知バナーにメッセージを表示または非表示にします。
 * @param {string} msg - 表示する通知文言（空文字の場合は非表示）
 * @returns {void} なし
 * @note login-notice 要素が存在しない場合は何もしません
 */
function showLoginNotice(msg) {
  const el = document.getElementById('login-notice');
  if (!el) return;
  if (msg) {
    el.textContent = msg;
    el.classList.remove('hidden');
  } else {
    el.textContent = '';
    el.classList.add('hidden');
  }
}

/**
 * [handleSessionExpired] セッション失効時に認証状態をリセットしログイン画面へ誘導します。
 * @param {string} [reason='セッションが終了しました（タイムアウト、強制ログアウト、またはサーバー再起動）。'] - ログイン画面に表示する失効理由
 * @returns {void} なし
 * @note 自動更新タイマーを停止し、パスワードと TOTP 入力欄をクリアします
 */
function handleSessionExpired(reason = 'セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が発生した可能性があります。') {
  accessToken = '';
  isAuthenticated = false;
  isInitialized = true;
  currentUsername = '';
  currentRole = 'Guest';
  updateHeaderUserStatus();
  resetMfaUiState();
  document.getElementById('login-pass').value = '';
  toggleDashboardAuto();
  stopTrafficAuto();
  if (typeof stopDashboardTelemetryPolling === 'function') stopDashboardTelemetryPolling();
  resetMaintenanceUiOnLogout();
  if (typeof stopUpdateStatusPolling === 'function') stopUpdateStatusPolling();
  if (typeof syncUpdateNavBadge === 'function') syncUpdateNavBadge(null);
  if (typeof syncGlobalUpdateBanner === 'function') syncGlobalUpdateBanner(null);
  updateSidebar();
  showScreen('SCR-003');
  showLoginNotice(reason);
  void refreshBootstrapPasskeyFlag();
}

/**
 * [doLogout] サーバーへログアウト要求を送信し、クライアント側の認証状態と UI を初期化します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note ログアウト API 呼び出し時のネットワークエラーは無視してログイン画面へ戻します
 */
async function doLogout() {
  try {
    await api('/api/v1/auth/logout', 'POST');
  } catch {
    // Ignore network errors during explicit logout
  }
  accessToken = '';
  isAuthenticated = false;
  isInitialized = true;
  currentUsername = '';
  currentRole = 'Guest';
  updateHeaderUserStatus();
  resetMfaUiState();
  document.getElementById('login-pass').value = '';
  showLoginNotice('');
  toggleDashboardAuto();
  stopTrafficAuto();
  if (typeof stopDashboardTelemetryPolling === 'function') stopDashboardTelemetryPolling();
  resetMaintenanceUiOnLogout();
  if (typeof stopUpdateStatusPolling === 'function') stopUpdateStatusPolling();
  if (typeof syncUpdateNavBadge === 'function') syncUpdateNavBadge(null);
  if (typeof syncGlobalUpdateBanner === 'function') syncGlobalUpdateBanner(null);
  updateSidebar();
  showScreen('SCR-003');
  void refreshBootstrapPasskeyFlag();
}

let currentActiveScreenId = 'SCR-003';
const SCREEN_TITLE_MAP = {
  'SCR-002': '初回セットアップウィザード',
  'SCR-003': '管理者ログイン',
  'SCR-010': 'ダッシュボード',
  'SCR-020': 'FTPユーザー管理',
  'SCR-030': 'VFS & マウント管理',
  'SCR-032': 'ストレージ管理',
  'SCR-040': 'サーバー設定',
  'SCR-041': 'TLS証明書管理',
  'SCR-042': '管理者 & 資格情報',
  'SCR-043': 'ログ管理 & 監査',
  'SCR-044': 'バックアップ & リストア',
  'SCR-045': 'モジュール管理',
  'SCR-046': '共有リンク',
  'SCR-047': 'クラスタ / 同期',
  'SCR-048': '統計情報',
  'SCR-050': 'ヘルプ & バージョン情報'
};

/**
 * [showScreen] 指定した ID の画面セクションを表示し、サイドバーとステータスバーの表示を切り替えます。
 * @param {string} id - 表示する画面要素の ID（例: 'SCR-010'）
 * @returns {void} なし
 * @note SCR-041 から他画面へ遷移する際は ACME 進捗ポーリングタイマーのみ一時停止し、パネルとログは保持します。
 */
function showScreen(id) {
  if (!isServerConnected) return;
  if (typeof hideModuleHelpTooltip === 'function') hideModuleHelpTooltip();
  if (currentActiveScreenId === 'SCR-041' && id !== 'SCR-041' && typeof pauseAcmeProgressPolling === 'function') {
    pauseAcmeProgressPolling();
  }
  if ((currentActiveScreenId === 'SCR-050' && id !== 'SCR-050') || id === 'SCR-050') {
    if (typeof clearUpdateNotices === 'function') clearUpdateNotices();
  }
  if (currentActiveScreenId === 'SCR-010' && id !== 'SCR-010') {
    if (typeof stopTrafficAuto === 'function') stopTrafficAuto();
    if (typeof stopDashboardTelemetryPolling === 'function') stopDashboardTelemetryPolling();
    if (typeof dashTimer !== 'undefined' && dashTimer) {
      clearInterval(dashTimer);
      dashTimer = null;
    }
  }
  if (id === 'SCR-041' && currentActiveScreenId !== 'SCR-041' && typeof resetProgressPanelSelection === 'function') {
    resetProgressPanelSelection();
  }
  currentActiveScreenId = id;
  document.querySelectorAll('.screen').forEach(el => el.classList.add('hidden'));
  document.getElementById(id).classList.remove('hidden');
  document.querySelectorAll('#sidebar button[data-scr]').forEach(b => b.classList.toggle('active', b.dataset.scr === id));
  if (id !== 'SCR-040' && typeof setSettingsSubmenuExpanded === 'function') {
    setSettingsSubmenuExpanded(false);
  }
  document.getElementById('status-screen').textContent = SCREEN_TITLE_MAP[id] || '';
  syncMobilePageTitle(SCREEN_TITLE_MAP[id] || '');
  closeMobileNav();
  if (id === 'SCR-010' && isAuthenticated) {
    if (typeof toggleDashboardAuto === 'function') toggleDashboardAuto();
    if (typeof loadTrafficHistory === 'function') loadTrafficHistory();
    if (typeof toggleTrafficAuto === 'function') toggleTrafficAuto();
    if (typeof loadDashboardLayout === 'function' && !dashLayoutInitialized) void loadDashboardLayout();
    if (typeof startDashboardTelemetryPolling === 'function') startDashboardTelemetryPolling();
  }
}

let setupStep = 1;
let setupAdminGroupId = '';
let setupUserGroupId = '';
let setupFtpUserId = '';
let setupMountId = '';
let setupFtpUsername = 'ftpadmin';
let setupRootPhysPath = 'D:\\ftproot';
let setupStep1Authenticated = false;

/**
 * [goSetupStep] 初回セットアップウィザードの表示ステップを切り替え、ステップピルの配色と Step 1 認証済み状態を更新します。
 * @param {number} step - 表示するステップ番号(1〜6)
 * @returns {void} なし
 * @note setup-step-1〜6 および .setup-pill、bs-err 要素の存在を前提とします
 */
function goSetupStep(step) {
  setupStep = step;
  document.getElementById('bs-err').textContent = '';
  for (let i = 1; i <= 6; i++) {
    document.getElementById(`setup-step-${i}`).classList.toggle('hidden', i !== step);
  }
  document.querySelectorAll('.setup-pill').forEach(p => {
    const s = Number(p.dataset.s);
    p.classList.remove('setup-pill-active', 'setup-pill-done', 'setup-pill-pending');
    p.classList.add(s === step ? 'setup-pill-active' : (s < step ? 'setup-pill-done' : 'setup-pill-pending'));
  });
  if (step === 1 && setupStep1Authenticated) {
    document.getElementById('bs-step1').classList.add('hidden');
    document.getElementById('bs-step2').classList.remove('hidden');
    document.getElementById('bs-totp-verify-box').classList.add('hidden');
    document.getElementById('bs-step1-post-mfa').classList.remove('hidden');
  }
}

/**
 * [doBootstrap] 初回セットアップ API を実行し、TOTP シークレット・QR コード・リカバリコードを表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note bs-token・bs-user・bs-pass 等の入力要素および bs-step1/2 要素の存在を前提とします
 */
async function doBootstrap() {
  document.getElementById('bs-err').textContent = '';
  setupStep1Authenticated = false;
  const r = await api('/api/v1/auth/bootstrap', 'POST', { bootstrapToken: v('bs-token'), username: v('bs-user'), password: v('bs-pass') });
  if (!r.ok) { document.getElementById('bs-err').textContent = extractApiError(r); return; }
  if (r.data) {
    document.getElementById('bs-secret-text').textContent = r.data.totpSecretBase32 || '';
    document.getElementById('bs-otpauth-text').textContent = r.data.otpauthUri || '';
    document.getElementById('bs-recovery-text').value = (r.data.recoveryCodes || []).join('\n');
    document.getElementById('bs-copy-msg').textContent = '';
    if (r.data.qrCodeDataUrl) {
      document.getElementById('bs-qr-img').src = r.data.qrCodeDataUrl;
    }
    document.getElementById('bs-totp-verify-box').classList.remove('hidden');
    document.getElementById('bs-step1-post-mfa').classList.add('hidden');
    document.getElementById('bs-step1').classList.add('hidden');
    document.getElementById('bs-step2').classList.remove('hidden');
  }
}

/**
 * [verifyBootstrapMfa] 初期管理者のログインと TOTP 検証を行い、完了後に直接 Step 2(FTP 初期グループ作成)へ進みます。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 検証後は入力欄のパスワードと TOTP コードをクリアし、セッションを確立した状態で Step 2 へ遷移します
 */
async function verifyBootstrapMfa() {
  document.getElementById('bs-err').textContent = '';
  if (setupStep1Authenticated) {
    document.getElementById('bs-totp-verify-box').classList.add('hidden');
    document.getElementById('bs-step1-post-mfa').classList.remove('hidden');
    goSetupStep(2);
    return;
  }
  const code = (v('bs-verify-totp') || '').trim();
  if (!code) { document.getElementById('bs-err').textContent = '6 桁の TOTP コードを入力してください。'; return; }
  const loginRes = await api('/api/v1/auth/login', 'POST', { username: v('bs-user'), password: v('bs-pass') });
  if (!loginRes.ok) { document.getElementById('bs-err').textContent = extractApiError(loginRes); return; }
  let authData = loginRes.data;
  if (loginRes.data.requiresMfa) {
    const totpRes = await api('/api/v1/auth/totp', 'POST', { mfaToken: loginRes.data.mfaToken, code });
    if (!totpRes.ok) { document.getElementById('bs-err').textContent = extractApiError(totpRes); return; }
    authData = totpRes.data;
  }
  if (authData && (authData.accessToken || authData.username)) {
    accessToken = '';
    setupStep1Authenticated = true;
    document.getElementById('bs-pass').value = '';
    document.getElementById('bs-verify-totp').value = '';
    currentUsername = (authData.username || '').trim();
    currentRole = authData.role || 'SuperAdmin';
    updateHeaderUserStatus(currentUsername);
    document.getElementById('bs-totp-verify-box').classList.add('hidden');
    document.getElementById('bs-step1-post-mfa').classList.remove('hidden');
    goSetupStep(2);
  }
}

/**
 * [submitSetupStep2] 初回セットアップ Step 2 として FTP 管理グループと一般ユーザーグループを作成します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 作成後にグループ一覧を再取得し Step 3 の選択肢を更新します
 */
async function submitSetupStep2() {
  document.getElementById('bs-err').textContent = '';
  const adminGrp = v('s2-admin-grp').trim();
  const userGrp = v('s2-user-grp').trim();
  if (!adminGrp || !userGrp) {
    document.getElementById('bs-err').textContent = 'FTP管理グループ名とFTP一般グループ名を入力してください。';
    return;
  }
  const r1 = await api('/api/v1/groups', 'POST', { name: adminGrp, description: 'FTP Administrators', isEnabled: true });
  if (!r1.ok) { document.getElementById('bs-err').textContent = extractApiError(r1); return; }
  const r2 = await api('/api/v1/groups', 'POST', { name: userGrp, description: 'FTP Standard Users', isEnabled: true });
  if (!r2.ok) { document.getElementById('bs-err').textContent = extractApiError(r2); return; }

  setupAdminGroupId = r1.data.id;
  setupUserGroupId = r2.data.id;
  const gRes = await api('/api/v1/groups');
  if (gRes.ok && Array.isArray(gRes.data)) cachedGroups = gRes.data;
  populateGroupSelect('s3-ftp-grp', setupAdminGroupId);
  goSetupStep(3);
}

/**
 * [autoGenStep3Pass] セットアップ Step 3 の FTP 管理者用パスワードを暗号学的乱数で自動生成します。
 * @returns {void} なし
 * @note crypto.getRandomValues と s3-ftp-pass 要素の存在を前提とします
 */
function autoGenStep3Pass() {
  const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%';
  const buf = new Uint32Array(14);
  crypto.getRandomValues(buf);
  let pwd = '';
  for (let i = 0; i < buf.length; i++) pwd += chars[buf[i] % chars.length];
  document.getElementById('s3-ftp-pass').value = pwd;
}

/**
 * [submitSetupStep3] 初回セットアップ Step 3 として初期 FTP 管理者ユーザーを作成または更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 新規作成時は 8 文字以上のパスワードを必須とし、完了後に Step 4 の所有者選択肢を更新します
 */
async function submitSetupStep3() {
  document.getElementById('bs-err').textContent = '';
  const uname = v('s3-ftp-user').trim();
  const pwd = v('s3-ftp-pass');
  if (!uname || (!setupFtpUserId && pwd.length < 8)) {
    document.getElementById('bs-err').textContent = 'FTPユーザー名と8文字以上のパスワードを入力してください。';
    return;
  }
  const gid = v('s3-ftp-grp');
  const payload = {
    username: uname,
    password: pwd || null,
    isEnabled: true,
    homeVirtualPath: '/',
    maxConcurrentSessions: 0,
    maxConcurrentTransfers: 0,
    bandwidthLimitBps: 0,
    groupIds: gid ? [gid] : null,
    groupId: gid || null,
    userLevel: v('s3-ftp-lvl') || 'Root',
    expiresAtUtc: null,
    uploadSpeedLimitKbps: 0,
    downloadSpeedLimitKbps: 0,
    ignoreIpCheck: false,
    ignoreMaxUsersLimit: false,
    allowedIpPatterns: [],
    memo: 'Initial FTP Admin'
  };
  const r = setupFtpUserId
    ? await api(`/api/v1/users/${setupFtpUserId}`, 'PUT', payload)
    : await api('/api/v1/users', 'POST', payload);
  if (!r.ok) { document.getElementById('bs-err').textContent = extractApiError(r); return; }
  setupFtpUserId = r.data.id;
  setupFtpUsername = r.data.username;
  const [uRes, gRes] = await Promise.all([api('/api/v1/users'), api('/api/v1/groups')]);
  if (uRes.ok && Array.isArray(uRes.data)) cachedUsers = uRes.data;
  if (gRes.ok && Array.isArray(gRes.data)) cachedGroups = gRes.data;
  populateOwnerSelects('s4-owner-user', 's4-owner-grp', setupFtpUserId, setupAdminGroupId);
  goSetupStep(4);
}

/**
 * [submitSetupStep4] 初回セットアップ Step 4 としてルート仮想パスマウントと管理グループ向け ACL を登録します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note setupAdminGroupId が設定されている場合はフル権限（mask: 63）の ACL を自動設定します
 */
async function submitSetupStep4() {
  document.getElementById('bs-err').textContent = '';
  const vpath = v('s4-vpath').trim() || '/';
  const phys = v('s4-phys').split(';').map(s => s.trim()).filter(Boolean);
  if (phys.length === 0) {
    document.getElementById('bs-err').textContent = '物理パスを入力してください。';
    return;
  }
  const oMask = readMask4('s4-o-r', 's4-o-w', 's4-o-d', 's4-o-l');
  const gMask = readMask4('s4-g-r', 's4-g-w', 's4-g-d', 's4-g-l');
  const xMask = readMask4('s4-x-r', 's4-x-w', 's4-x-d', 's4-x-l');
  const mountPayload = {
    virtualPath: vpath,
    providerType: 'Local',
    rootPathOrConfig: phys.join(';'),
    physicalPaths: phys,
    isReadOnly: false,
    isEnabled: true,
    ownerUserId: v('s4-owner-user') || null,
    ownerGroupId: v('s4-owner-grp') || null,
    ownerPermissionsMask: oMask,
    groupPermissionsMask: gMask,
    otherPermissionsMask: xMask,
    diskQuotaKb: 0,
    downloadSpeedLimitKbps: 0,
    uploadSpeedLimitKbps: 0,
    enforceReadOnCwdAndList: false,
    createDirectoryIfNotExists: document.getElementById('s4-mkdir').checked
  };
  const r = setupMountId
    ? await api(`/api/v1/mounts/${setupMountId}`, 'PUT', mountPayload)
    : await api('/api/v1/mounts', 'POST', mountPayload);
  if (!r.ok) { document.getElementById('bs-err').textContent = extractApiError(r); return; }
  setupMountId = r.data.id;
  setupRootPhysPath = phys.join(';');
  if (setupAdminGroupId) {
    await api('/api/v1/acls', 'PUT', {
      virtualPathPrefix: vpath,
      principalType: 'Group',
      principalId: setupAdminGroupId,
      effect: 'Allow',
      permissionsMask: 63,
      inheritToChildren: true
    });
  }
  goSetupStep(5);
}

/**
 * [toggleStep5CertMode] セットアップ Step 5 の証明書モード選択に応じてカスタム証明書入力欄の表示を切り替えます。
 * @returns {void} なし
 * @note name="s5-cert-mode" のラジオボタンと s5-custom-box 要素の存在を前提とします
 */
function toggleStep5CertMode() {
  const custom = document.querySelector('input[name="s5-cert-mode"]:checked').value === 'custom';
  document.getElementById('s5-custom-box').classList.toggle('hidden', !custom);
}

/**
 * [submitSetupStep5] セットアップ Step 5 でカスタム証明書選択時に証明書を登録し Step 6 へ進みます。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 自動生成モード選択時は API 呼び出しを行わず Step 6 へ遷移します
 */
async function submitSetupStep5() {
  document.getElementById('bs-err').textContent = '';
  const custom = document.querySelector('input[name="s5-cert-mode"]:checked').value === 'custom';
  if (custom) {
    const r = await api('/api/v1/certificates', 'POST', {
      name: v('s5-cert-name').trim() || 'Custom FTPS Cert',
      usage: 'Ftps',
      certPem: v('s5-cert-pem'),
      privateKeyPem: v('s5-key-pem'),
      isActive: true,
      pfxBase64: v('s5-pfx-b64').trim() || null,
      pfxPassword: v('s5-pfx-pass') || null
    });
    if (!r.ok) { document.getElementById('bs-err').textContent = extractApiError(r); return; }
  }
  goSetupStep(6);
}

/**
 * [finishSetupWizard] セットアップ Step 6 のサーバー設定を保存（またはスキップ）し、初期セットアップを完了します。
 * @param {boolean} skipSettings - 設定更新をスキップして完了する場合は true
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 完了サマリーバナーを表示し、setAuth() でダッシュボード画面へ遷移します
 */
async function finishSetupWizard(skipSettings) {
  document.getElementById('bs-err').textContent = '';
  const ftpPort = Number(v('s6-ftp-port') || 21);
  if (!skipSettings) {
    const cur = await api('/api/v1/settings');
    const d = cur.ok && cur.data ? cur.data : {};
    const r = await api('/api/v1/settings', 'PUT', {
      ...d,
      ftpPort,
      explicitFtpsPort: ftpPort,
      implicitFtpsPort: d.implicitFtpsPort || 990,
      managementHttpsPort: d.managementHttpsPort || 8443,
      pasvPortMin: Number(v('s6-pmin') || 50000),
      pasvPortMax: Number(v('s6-pmax') || 50100),
      allowPlaintextFtp: false,
      plainFtpEnabled: false,
      requireProtP: true,
      maxConnections: Number(v('s6-maxc') || 100),
      maxNormalUsers: Number(v('s6-maxc') || 100),
      maxConnectionsPerIp: d.maxConnectionsPerIp ?? 10,
      pasvExternalIp: v('s6-ext-ip').trim() || null,
      idleTimeoutSeconds: Number(v('s6-idle') || 300)
    });
    if (!r.ok) { document.getElementById('bs-err').textContent = extractApiError(r); return; }
  }
  const banner = document.getElementById('setup-summary-banner');
  banner.innerHTML = `<strong>初期セットアップ完了サマリー</strong>:接続先ポート <code>${esc(ftpPort)}</code> / FTP管理ユーザー <code>${esc(setupFtpUsername)}</code> / 仮想ルート <code>/</code> 物理パス <code>${esc(setupRootPhysPath)}</code>`;
  banner.classList.remove('hidden');
  setAuth(currentUsername || 'superadmin', currentRole || 'SuperAdmin');
}

/**
 * [isIpAccessHost] 現在のアクセス先ホスト名が IPv4/IPv6 アドレス直接指定であるかを判定します。
 * @returns {boolean} IP アドレスでアクセスしている場合は true、localhost またはドメイン名の場合は false
 */
function isIpAccessHost() {
  const host = (window.location.hostname || '').replace(/^\[|\]$/g, '');
  if (!host) return false;
  if (/^\d{1,3}(\.\d{1,3}){3}$/.test(host)) return true;
  return host.includes(':');
}

/**
 * [base64UrlToBuffer] Base64Url エンコード文字列を WebAuthn API 用の Uint8Array バッファへ変換します。
 * @param {string} base64Url - Base64Url 文字列
 * @returns {Uint8Array} 変換後のバイト配列
 */
function base64UrlToBuffer(base64Url) {
  const padded = base64Url.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (base64Url.length % 4)) % 4);
  const binary = atob(padded);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) {
    bytes[i] = binary.charCodeAt(i);
  }
  return bytes;
}

/**
 * [bufferToBase64Url] ArrayBuffer または Uint8Array を WebAuthn API 送信用の Base64Url 文字列へ変換します。
 * @param {ArrayBuffer|Uint8Array} buffer - 変換元のバイナリデータ
 * @returns {string} パディングなしの Base64Url 文字列
 */
function bufferToBase64Url(buffer) {
  const bytes = buffer instanceof Uint8Array ? buffer : new Uint8Array(buffer);
  let binary = '';
  for (let i = 0; i < bytes.length; i++) {
    binary += String.fromCharCode(bytes[i]);
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

/**
 * [setLoginMfaStepActive] SCR-003 ログイン画面を 1 段階目（ID/PW）と 2 段階目（MFA）の表示状態へ切り替えます。
 * @param {boolean} isMfaStep - MFA 入力ステップを表示する場合は true
 * @returns {void} なし
 */
function setLoginMfaStepActive(isMfaStep) {
  const step1Box = document.getElementById('login-step1-box');
  if (step1Box) {
    step1Box.classList.toggle('hidden', !!isMfaStep);
  }
}

/**
 * [resetMfaUiState] MFA 入力セクション（パスキーおよび TOTP 入力欄）を初期状態へ戻し、1 段階目のログイン画面を表示します。
 * @returns {void} なし
 */
function resetMfaUiState() {
  currentLoginHasPasskeys = false;
  document.getElementById('login-mfa-token').value = '';
  document.getElementById('login-totp').value = '';
  document.getElementById('mfa-passkey-box').classList.add('hidden');
  document.getElementById('mfa-box').classList.add('hidden');
  document.getElementById('mfa-box-ip-note').classList.add('hidden');
  document.getElementById('link-back-passkey').classList.add('hidden');
  setLoginMfaStepActive(false);
}

/**
 * [returnToLoginStep1] MFA 入力ステップを取り消して 1 段階目の ID / パスワード入力画面へ戻ります。
 * @returns {void} なし
 */
function returnToLoginStep1() {
  resetMfaUiState();
  showLoginNotice('');
  const passInput = document.getElementById('login-pass');
  const userInput = document.getElementById('login-user');
  setTimeout(() => (passInput?.value ? passInput : userInput)?.focus(), 0);
}

/**
 * [showPasskeyPrimary] SCR-003 でパスキー MFA ボタンをプライマリ表示し、TOTP 入力欄を折りたたんでパスキーボタンへ自動フォーカスします。
 * @returns {void} なし
 */
function showPasskeyPrimary() {
  setLoginMfaStepActive(true);
  document.getElementById('mfa-passkey-box').classList.remove('hidden');
  document.getElementById('mfa-box').classList.add('hidden');
  document.getElementById('mfa-box-ip-note').classList.add('hidden');
  document.getElementById('link-back-passkey').classList.add('hidden');
  setTimeout(() => document.getElementById('btn-passkey-mfa')?.focus(), 0);
}

/**
 * [showTotpFallback] SCR-003 で TOTP / リカバリーコードによるフォールバック入力欄を表示し、TOTP 入力欄へ自動フォーカスします。
 * @param {boolean} showBackLink - パスキー認証への戻りリンクを表示する場合は true
 * @returns {void} なし
 */
function showTotpFallback(showBackLink) {
  setLoginMfaStepActive(true);
  document.getElementById('mfa-passkey-box').classList.add('hidden');
  document.getElementById('mfa-box').classList.remove('hidden');
  const backLink = document.getElementById('link-back-passkey');
  backLink.classList.toggle('hidden', !showBackLink || !currentLoginHasPasskeys || !window.PublicKeyCredential || isIpAccessHost());
  setTimeout(() => document.getElementById('login-totp')?.focus(), 0);
}

/**
 * [updatePasswordlessPasskeyLoginUi] サーバー側のパスキー登録有無とブラウザ対応状況に応じてログイン画面の「パスキーでログイン」ボタン表示を切り替えます。
 * @returns {void} なし
 */
function updatePasswordlessPasskeyLoginUi() {
  const section = document.getElementById('passkey-login-section');
  if (!section) return;
  const supported = typeof window !== 'undefined' && !!window.PublicKeyCredential;
  section.classList.toggle('hidden', !(serverHasPasskeys === true && supported));
}

/**
 * [refreshBootstrapPasskeyFlag] bootstrap-status API からパスキー登録有無を再取得し、ログイン画面のパスワードレス認証ボタン表示を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function refreshBootstrapPasskeyFlag() {
  try {
    const r = await api('/api/v1/system/bootstrap-status');
    if (r.ok && r.data && typeof r.data === 'object') {
      serverHasPasskeys = !!r.data.hasPasskeys;
    }
  } catch {
    // Keep current flag on transient failure
  }
  updatePasswordlessPasskeyLoginUi();
}

/**
 * [doPasswordlessPasskeyLogin] ユーザー名入力なしで Discoverable Credential（Resident Key）を用いたパスキーログインを実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note ID・パスワード認証をスキップし、署名検証成功後に管理セッションを確立します
 */
async function doPasswordlessPasskeyLogin() {
  showLoginNotice('');
  resetMfaUiState();

  if (typeof window === 'undefined' || !window.PublicKeyCredential || isIpAccessHost()) {
    showLoginNotice('パスキーは https://localhost:8443/ またはドメイン名でアクセス時に利用できます。ID・パスワードでログインしてください。');
    return;
  }

  const btn = document.getElementById('btn-passkey-login');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '認証中...';
  }

  try {
    const optRes = await api('/api/v1/auth/passkey/options', 'POST', {});
    if (!optRes.ok || !optRes.data || !optRes.data.options) {
      showLoginNotice(extractApiError(optRes) || 'パスキー認証オプションの取得に失敗しました。');
      return;
    }

    const challengeId = optRes.data.challengeId;
    const publicKey = { ...optRes.data.options };
    publicKey.challenge = base64UrlToBuffer(publicKey.challenge);
    if (Array.isArray(publicKey.allowCredentials)) {
      publicKey.allowCredentials = publicKey.allowCredentials.map(c => ({
        ...c,
        id: base64UrlToBuffer(c.id)
      }));
    }

    const credential = await navigator.credentials.get({ publicKey });
    if (!credential) {
      showLoginNotice('パスキー認証がキャンセルされました。再度お試しいただくか、ID・パスワードでログインしてください。');
      return;
    }

    const assertionResponse = {
      id: credential.id,
      rawId: bufferToBase64Url(credential.rawId),
      type: credential.type,
      response: {
        authenticatorData: bufferToBase64Url(credential.response.authenticatorData),
        clientDataJSON: bufferToBase64Url(credential.response.clientDataJSON),
        signature: bufferToBase64Url(credential.response.signature),
        userHandle: credential.response.userHandle ? bufferToBase64Url(credential.response.userHandle) : null
      }
    };

    const verifyRes = await api('/api/v1/auth/passkey/verify', 'POST', {
      challengeId,
      assertionResponse
    });

    if (verifyRes.ok && verifyRes.data && (verifyRes.data.accessToken || verifyRes.data.username)) {
      accessToken = '';
      document.getElementById('login-pass').value = '';
      resetMfaUiState();
      setAuth(verifyRes.data.username, verifyRes.data.role);
    } else {
      showLoginNotice(extractApiError(verifyRes) || 'パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。');
    }
  } catch (err) {
    if (err && (err.name === 'NotAllowedError' || err.name === 'AbortError')) {
      showLoginNotice('パスキー認証がキャンセルされたか、タイムアウトしました。再度お試しいただくか、ID・パスワードでログインしてください。');
    } else if (err && err.name === 'SecurityError') {
      showLoginNotice('現在の接続先ではパスキーを利用できません。ドメイン名または localhost で接続するか、ID・パスワードでログインしてください。');
    } else {
      showLoginNotice('パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。');
    }
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = 'パスキーでログイン';
    }
  }
}

/**
 * [doLogin] 管理者アカウントのユーザー名とパスワードでログインし、MFA 要否に応じて画面を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note MFA 必須時はパスキー登録済みであればパスキー UI を優先表示し、未登録時または IP アクセス時は TOTP フォールバックを表示します
 */
async function doLogin() {
  showLoginNotice('');
  resetMfaUiState();
  const r = await api('/api/v1/auth/login', 'POST', { username: v('login-user'), password: v('login-pass') });
  if (!r.ok || !r.data) {
    showLoginNotice(extractApiError(r) || 'ログインに失敗しました。');
    return;
  }
  if (r.data.requiresMfa) {
    document.getElementById('login-mfa-token').value = r.data.mfaToken;
    currentLoginHasPasskeys = !!r.data.hasPasskeys;
    const canUsePasskey = currentLoginHasPasskeys && !!window.PublicKeyCredential && !isIpAccessHost();
    if (canUsePasskey) {
      showPasskeyPrimary();
    } else {
      showTotpFallback(false);
      if (currentLoginHasPasskeys && isIpAccessHost()) {
        document.getElementById('mfa-box-ip-note').classList.remove('hidden');
      }
    }
  } else if (r.data.accessToken || r.data.username) {
    accessToken = '';
    document.getElementById('login-pass').value = '';
    setAuth(r.data.username, r.data.role);
  }
}

/**
 * [doPasskeyMfaLogin] MFA トークンを用いてパスキー（WebAuthn Assertion）認証を実行し、管理セッションを確立します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note navigator.credentials.get() を呼び出し、検証成功後にダッシュボードへ遷移します
 */
async function doPasskeyMfaLogin() {
  showLoginNotice('');
  if (!window.PublicKeyCredential || isIpAccessHost()) {
    showLoginNotice('パスキーは https://localhost:8443/ またはドメイン名でアクセス時に利用できます。');
    return;
  }
  const mfaToken = v('login-mfa-token');
  if (!mfaToken) {
    showLoginNotice('先にユーザー名・パスワードでログインしてください。');
    return;
  }
  try {
    const optRes = await api('/api/v1/auth/passkeys/login/options', 'POST', { mfaToken });
    if (!optRes.ok || !optRes.data || !optRes.data.options) {
      showLoginNotice((optRes.data && optRes.data.error) || 'パスキー認証オプションの取得に失敗しました。');
      return;
    }
    const challengeId = optRes.data.challengeId;
    const publicKey = { ...optRes.data.options };
    publicKey.challenge = base64UrlToBuffer(publicKey.challenge);
    if (Array.isArray(publicKey.allowCredentials)) {
      publicKey.allowCredentials = publicKey.allowCredentials.map(c => ({
        ...c,
        id: base64UrlToBuffer(c.id)
      }));
    }

    const credential = await navigator.credentials.get({ publicKey });
    if (!credential) {
      showLoginNotice('パスキー認証がキャンセルされました。');
      return;
    }

    const assertionResponse = {
      id: credential.id,
      rawId: bufferToBase64Url(credential.rawId),
      type: credential.type,
      response: {
        authenticatorData: bufferToBase64Url(credential.response.authenticatorData),
        clientDataJSON: bufferToBase64Url(credential.response.clientDataJSON),
        signature: bufferToBase64Url(credential.response.signature),
        userHandle: credential.response.userHandle ? bufferToBase64Url(credential.response.userHandle) : null
      }
    };

    const verifyRes = await api('/api/v1/auth/passkeys/login/verify', 'POST', {
      challengeId,
      mfaToken,
      assertionResponse
    });
    if (verifyRes.ok && (verifyRes.data.accessToken || verifyRes.data.username)) {
      accessToken = '';
      document.getElementById('login-pass').value = '';
      resetMfaUiState();
      setAuth(verifyRes.data.username, verifyRes.data.role);
    } else {
      showLoginNotice((verifyRes.data && verifyRes.data.error) || 'パスキー認証に失敗しました。TOTP での認証もお試しください。');
    }
  } catch (err) {
    const msg = err && err.message ? err.message : String(err);
    showLoginNotice('パスキー認証がキャンセルされたか失敗しました: ' + msg);
  }
}

/**
 * [doTotp] MFA トークンと 6 桁の TOTP コードを送信してログイン認証を完了します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 成功時は入力欄のパスワードと TOTP コードをクリアし setAuth() を呼び出します
 */
async function doTotp() {
  showLoginNotice('');
  const mfaToken = v('login-mfa-token');
  if (!mfaToken) {
    resetMfaUiState();
    showLoginNotice('認証セッションが無効または期限切れです。もう一度 ID・パスワードでログインしてください。');
    return;
  }
  const r = await api('/api/v1/auth/totp', 'POST', { mfaToken, code: v('login-totp') });
  if (!r.ok || !r.data) {
    const errMsg = extractApiError(r) || 'MFA 検証に失敗しました。';
    const isExpiredToken = r.status === 401 && /expired|期限|invalid mfa|無効な|セッション|先にユーザー/i.test(errMsg);
    if (isExpiredToken) {
      resetMfaUiState();
    } else {
      const totpInput = document.getElementById('login-totp');
      if (totpInput) {
        totpInput.focus();
        totpInput.select?.();
      }
    }
    showLoginNotice(errMsg);
    return;
  }
  if (r.data.accessToken || r.data.username) {
    accessToken = '';
    document.getElementById('login-pass').value = '';
    resetMfaUiState();
    setAuth(r.data.username, r.data.role);
  }
}

/**
 * [finishAuthInitialization] 起動時の認証・セットアップ判定完了後に body の auth-initializing クラスを解除して本画面を表示します。
 * @returns {void} なし
 * @note 例外発生時も finally 経路から呼び出し、ローディング表示で固まらないようにします
 */
function finishAuthInitialization() {
  if (document.body) {
    document.body.classList.remove('auth-initializing');
  }
}

/**
 * [setAuth] 認証済み状態とロールを反映し、ダッシュボード画面へ遷移して監視を開始します。
 * @param {string} u - ログイン中のユーザー名
 * @param {string} [r] - ユーザーの権限ロール（未指定時は 'Auditor'）
 * @returns {void} なし
 * @note 画面遷移後に loadDashboard() と toggleDashboardAuto() を実行します
 */
function setAuth(u, r) {
  isInitialized = true;
  isAuthenticated = true;
  currentUsername = (u || '').trim();
  currentRole = r || 'Auditor';
  showLoginNotice('');
  updateHeaderUserStatus();
  updateSidebar();
  if (typeof updateSettingsActionButtonsState === 'function') updateSettingsActionButtonsState();
  showScreen('SCR-010');
  loadDisplayTimeZonePreference().finally(() => {
    loadDashboard();
    toggleDashboardAuto();
    loadTrafficHistory();
    toggleTrafficAuto();
    if (typeof loadDashboardLayout === 'function') void loadDashboardLayout();
    if (typeof startDashboardTelemetryPolling === 'function') startDashboardTelemetryPolling();
    if (typeof loadUpdateStatus === 'function') void loadUpdateStatus({ silent: true });
    if (typeof startUpdateStatusPolling === 'function') startUpdateStatusPolling();
  });
}

let isSettingsSubmenuExpanded = false;
let activeSettingsSectionId = 'scr040-sec-1';

/**
 * [setSettingsSubmenuExpanded] サイドバー内 SCR-040 セクションサブメニューの展開・折りたたみ状態を切り替えます。
 * @param {boolean} expanded - 展開する場合は true
 * @returns {void} なし
 */
function setSettingsSubmenuExpanded(expanded) {
  isSettingsSubmenuExpanded = !!expanded;
  const submenu = document.getElementById('scr040-submenu');
  const toggleBtn = document.getElementById('btn-scr040-submenu-toggle');
  if (submenu) {
    submenu.classList.toggle('hidden', !isSettingsSubmenuExpanded);
  }
  if (toggleBtn) {
    toggleBtn.setAttribute('aria-expanded', isSettingsSubmenuExpanded ? 'true' : 'false');
    toggleBtn.textContent = isSettingsSubmenuExpanded ? '▾' : '▸';
  }
  if (isSettingsSubmenuExpanded) {
    highlightSettingsSubmenu(activeSettingsSectionId);
  }
}

/**
 * [onSettingsNavClick] サイドバーの SCR-040 メニュークリック時に設定画面表示とサブメニュー展開を同期します。
 * @returns {void} なし
 */
function onSettingsNavClick() {
  const wasActive = currentActiveScreenId === 'SCR-040';
  if (!wasActive) {
    showScreen('SCR-040');
    loadSettings();
    setSettingsSubmenuExpanded(true);
  } else {
    setSettingsSubmenuExpanded(!isSettingsSubmenuExpanded);
  }
}

/**
 * [toggleSettingsSubmenu] サブメニュー開閉トグルボタン押下時に展開状態のみを切り替えます。
 * @param {Event} [event] - クリックイベント
 * @returns {void} なし
 */
function toggleSettingsSubmenu(event) {
  if (event) event.stopPropagation();
  if (!isServerConnected) return;
  setSettingsSubmenuExpanded(!isSettingsSubmenuExpanded);
}

/**
 * [highlightSettingsSubmenu] 指定セクション ID に対応するサイドバーサブメニュー項目をハイライト表示します。
 * @param {string} sectionId - 対象セクション要素の ID
 * @returns {void} なし
 */
function highlightSettingsSubmenu(sectionId) {
  activeSettingsSectionId = sectionId || 'scr040-sec-1';
  document.querySelectorAll('#scr040-submenu .sidebar-submenu-item').forEach(btn => {
    btn.classList.toggle('active', btn.dataset.scr040Section === activeSettingsSectionId);
  });
}

/**
 * [jumpToSettingsSection] SCR-040 へ遷移(未表示時)したうえで指定セクションへスムーズスクロールします。
 * @param {string} sectionId - ジャンプ先セクション要素の ID
 * @returns {void} なし
 */
function jumpToSettingsSection(sectionId) {
  if (!isServerConnected) return;
  const needOpen = currentActiveScreenId !== 'SCR-040';
  if (needOpen) {
    showScreen('SCR-040');
    loadSettings();
  }
  setSettingsSubmenuExpanded(true);
  highlightSettingsSubmenu(sectionId);
  closeMobileNav();
  const scrollNow = () => {
    const target = document.getElementById(sectionId);
    if (target && typeof target.scrollIntoView === 'function') {
      target.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
  };
  requestAnimationFrame(() => setTimeout(scrollNow, needOpen ? 80 : 0));
}

let isMobileNavOpen = false;

/**
 * [syncMobilePageTitle] モバイル上部バーの現在画面タイトル表示を XSS 安全に更新します。
 * @param {string} title - 表示する画面タイトル文字列
 * @returns {void} なし
 */
function syncMobilePageTitle(title) {
  const el = document.getElementById('mobile-page-title');
  if (el) {
    el.textContent = title || 'JinraiFTPD';
  }
}

/**
 * [openMobileNav] オフキャンバス・ドロワー式サイドバーを開き、背面スクロールロックとオーバーレイ表示を有効化します。
 * @returns {void} なし
 */
function openMobileNav() {
  const sidebar = document.getElementById('sidebar');
  const backdrop = document.getElementById('mobile-nav-backdrop');
  const menuBtn = document.getElementById('mobile-menu-btn');
  if (!sidebar) return;
  isMobileNavOpen = true;
  sidebar.classList.add('mobile-open');
  document.body.classList.add('mobile-nav-open');
  if (backdrop) {
    backdrop.hidden = false;
    backdrop.classList.remove('hidden');
  }
  if (menuBtn) {
    menuBtn.setAttribute('aria-expanded', 'true');
    menuBtn.setAttribute('aria-label', 'メニューを閉じる');
  }
}

/**
 * [closeMobileNav] オフキャンバス・ドロワー式サイドバーを閉じ、背面スクロールロックとオーバーレイ表示を解除します。
 * @returns {void} なし
 */
function closeMobileNav() {
  const sidebar = document.getElementById('sidebar');
  const backdrop = document.getElementById('mobile-nav-backdrop');
  const menuBtn = document.getElementById('mobile-menu-btn');
  isMobileNavOpen = false;
  sidebar?.classList.remove('mobile-open');
  document.body.classList.remove('mobile-nav-open');
  if (backdrop) {
    backdrop.classList.add('hidden');
    backdrop.hidden = true;
  }
  if (menuBtn) {
    menuBtn.setAttribute('aria-expanded', 'false');
    menuBtn.setAttribute('aria-label', 'メニューを開く');
  }
}

/**
 * [toggleMobileNav] モバイル用ドロワーナビゲーションの開閉状態を切り替えます。
 * @returns {void} なし
 */
function toggleMobileNav() {
  if (isMobileNavOpen) {
    closeMobileNav();
  } else {
    openMobileNav();
  }
}

/**
 * [initMobileNavigation] Escape キー押下およびデスクトップ幅へのリサイズ時にドロワーを自動で閉じるイベントリスナーを登録します。
 * @returns {void} なし
 */
function initMobileNavigation() {
  document.addEventListener('keydown', ev => {
    if (ev.key === 'Escape' && isMobileNavOpen) {
      closeMobileNav();
    }
  });
  if (typeof window.matchMedia === 'function') {
    const mq = window.matchMedia('(min-width: 1025px)');
    const onViewportChange = e => {
      if (e.matches && isMobileNavOpen) {
        closeMobileNav();
      }
    };
    if (typeof mq.addEventListener === 'function') {
      mq.addEventListener('change', onViewportChange);
    } else if (typeof mq.addListener === 'function') {
      mq.addListener(onViewportChange);
    }
  }
}
