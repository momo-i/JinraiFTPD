/**
 * @file settings.js
 * @description サーバー設定・デュアルスタック待受設定・管理画面接続制限・イベント通知設定 (Webhook / メール)
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-28
 */

let settingsAddIps = [];
let settingsExIps = [];
let settingsActionInFlight = false;

/**
 * [getSettingsScreenRoot] SCR-040 サーバー設定画面のルート要素を取得します。
 * @returns {HTMLElement|null} ルート要素
 */
function getSettingsScreenRoot() {
  return document.getElementById('SCR-040');
}

/**
 * [updateSettingsActionButtonsState] 通信中フラグおよび権限ロールに応じて SCR-040 全セクションの OK / キャンセルボタン活性状態を一括更新します。
 * @returns {void} なし
 * @note 保存ボタンは SuperAdmin のみかつ非通信時のみ有効化します。
 */
function updateSettingsActionButtonsState() {
  const root = getSettingsScreenRoot();
  if (!root) return;
  const canSave = !settingsActionInFlight && typeof currentRole === 'string' && currentRole === 'SuperAdmin';
  root.querySelectorAll('button[data-settings-action="reload"]').forEach(btn => {
    btn.disabled = settingsActionInFlight;
  });
  root.querySelectorAll('button[data-settings-action="save"]').forEach(btn => {
    btn.disabled = !canSave;
  });
}

/**
 * [clearAllSettingsFeedback] SCR-040 全セクションおよびフッターのエラー・完了フィードバック表示を一括クリアします。
 * @returns {void} なし
 */
function clearAllSettingsFeedback() {
  renderInlineErrorBox('settings-error-box', []);
  renderInlineFeedbackBox('settings-feedback-box', '');
  const root = getSettingsScreenRoot();
  if (!root) return;
  root.querySelectorAll('.section-feedback-error, .section-feedback-ok').forEach(el => {
    el.textContent = '';
    el.classList.add('hidden');
  });
}

/**
 * [showSettingsSectionFeedback] 指定されたセクション直下（未指定時はフッター共通領域）へ成功またはエラーメッセージを textContent のみで表示します。
 * @param {string|null|undefined} sectionId - 対象セクション ID（例: 'scr040-sec-1'）
 * @param {string} message - 表示するメッセージ文字列
 * @param {boolean} isError - エラー表示の場合は true
 * @returns {void} なし
 * @note 常に前回他セクションのメッセージを一括クリアしてから表示します。
 */
function showSettingsSectionFeedback(sectionId, message, isError) {
  clearAllSettingsFeedback();
  const text = String(message || '').trim();
  if (!text) return;
  const safeId = sectionId && /^scr040-sec-(?:1[01]|[1-9])$/.test(sectionId) ? sectionId : null;
  if (!safeId) {
    if (isError) renderInlineErrorBox('settings-error-box', [text]);
    else renderInlineFeedbackBox('settings-feedback-box', text);
    return;
  }
  const target = document.getElementById(isError ? `${safeId}-error` : `${safeId}-feedback`);
  if (target) {
    target.textContent = text;
    target.classList.remove('hidden');
  }
}

/**
 * [showSettingsSectionErrors] エラー配列または文字列を結合し、操作セクション直下へエラー表示します。
 * @param {string|null|undefined} sectionId - 対象セクション ID
 * @param {string[]|string} errors - エラー一覧または単一エラー文言
 * @returns {void} なし
 */
function showSettingsSectionErrors(sectionId, errors) {
  const list = Array.isArray(errors) ? errors.map(x => String(x || '').trim()).filter(Boolean) : [String(errors || '').trim()].filter(Boolean);
  if (list.length === 0) {
    clearAllSettingsFeedback();
    return;
  }
  showSettingsSectionFeedback(sectionId, list.join(' / '), true);
}

/**
 * [initSettingsSectionActions] SCR-040 セクション 1〜11 の OK / キャンセルボタンおよびセクション 11 ナビ項目へ addEventListener でイベントを一括結線します。
 * @returns {void} なし
 */
function initSettingsSectionActions() {
  const navSec11 = document.getElementById('nav-scr040-sec-11');
  if (navSec11) {
    navSec11.addEventListener('click', () => {
      if (typeof jumpToSettingsSection === 'function') {
        jumpToSettingsSection('scr040-sec-11');
      }
    });
  }
  const root = getSettingsScreenRoot();
  if (!root) return;
  root.querySelectorAll('button[data-settings-action]').forEach(btn => {
    btn.addEventListener('click', () => {
      const action = btn.dataset.settingsAction;
      const sectionId = btn.dataset.settingsSection || '';
      if (action === 'reload') {
        void loadSettings({ sectionId, manualReload: true });
      } else if (action === 'save') {
        void saveSettings({ sectionId });
      }
    });
  });
  updateSettingsActionButtonsState();
}
/**
 * [togglePlainWarn] 平文 FTP 有効化チェックボックスの状態に応じてセキュリティ警告バナーの表示を切り替えます。
 * @returns {void} なし
 * @note plaintext-warn および s-plain 要素の存在を前提とします
 */
function togglePlainWarn() { document.getElementById('plaintext-warn').classList.toggle('hidden', !document.getElementById('s-plain').checked); }
/**
 * [renderSettingsIpLists] 設定画面の追加サーバー IP 一覧および除外 IP 一覧のバッジリストを描画します。
 * @returns {void} なし
 * @note s-add-ip-list および s-ex-ip-list 要素の存在を前提とします
 */
function renderSettingsIpLists() {
  const render = (arr, kind) => arr.length === 0
    ? '<span class="muted">なし</span>'
    : arr.map((ip, i) => `<span style="display:inline-flex;align-items:center;gap:4px;background:#1e293b;border:1px solid #334155;border-radius:4px;padding:2px 6px;margin:2px;"><code>${esc(ip)}</code><button class="small" type="button" onclick="removeSettingsIp(${escJsAttr(kind)},${i})">×</button></span>`).join('');
  document.getElementById('s-add-ip-list').innerHTML = render(settingsAddIps, 'add');
  document.getElementById('s-ex-ip-list').innerHTML = render(settingsExIps, 'ex');
}
/**
 * [addSettingsIp] 設定画面の追加サーバー IP または除外 IP リストへ入力値を追加します。
 * @param {string} kind - 対象リスト種別（'add' または 'ex'）
 * @returns {void} なし
 * @note 空文字や重複 IP は追加せず、追加後に入力欄をクリアします
 */
function addSettingsIp(kind) {
  const inp = document.getElementById(kind === 'add' ? 's-add-ip-in' : 's-ex-ip-in');
  const val = (inp.value || '').trim();
  if (!val) return;
  const arr = kind === 'add' ? settingsAddIps : settingsExIps;
  if (!arr.includes(val)) arr.push(val);
  inp.value = '';
  renderSettingsIpLists();
}
/**
 * [removeSettingsIp] 設定画面の追加サーバー IP または除外 IP リストから指定要素を削除します。
 * @param {string} kind - 対象リスト種別（'add' または 'ex'）
 * @param {number} idx - 削除する配列インデックス
 * @returns {void} なし
 * @note 削除後に renderSettingsIpLists() で表示を更新します
 */
function removeSettingsIp(kind, idx) {
  if (kind === 'add') settingsAddIps.splice(idx, 1);
  else settingsExIps.splice(idx, 1);
  renderSettingsIpLists();
}
const SESSION_TIMEOUT_PRESETS = [0, 30, 60, 300, 600, 1800, 3600];
/**
 * [toggleCustomSessionTimeout] 管理画面セッションタイムアウトのプリセット選択に応じて任意分数入力欄の表示を切り替えます。
 * @returns {void} なし
 * @note s-session-timeout-preset が 'custom' の場合のみ入力欄を表示します
 */
function toggleCustomSessionTimeout() {
  const preset = v('s-session-timeout-preset');
  document.getElementById('s-session-timeout-custom-wrap').classList.toggle('hidden', preset !== 'custom');
  updateConcurrentPolicyWarning();
}
/**
 * [updateConcurrentPolicyWarning] 多重ログイン制御で「先勝ち」選択中かつタイムアウトが無限(0秒)の場合に警告メッセージを表示します。
 * @returns {void} なし
 */
function updateConcurrentPolicyWarning() {
  const policyEl = document.getElementById('s-admin-concurrent-policy');
  const warnEl = document.getElementById('s-concurrent-timeout-warn');
  if (!policyEl || !warnEl) return;
  const isFirstWins = policyEl.value === 'SingleFirstWins';
  const timeoutSec = readSessionTimeoutSecondsFromUi();
  warnEl.classList.toggle('hidden', !(isFirstWins && timeoutSec === 0));
}
/**
 * [applySessionTimeoutToUi] サーバーから取得したセッションタイムアウト秒数をプリセットまたは任意分数 UI へ反映します。
 * @param {number} sec - タイムアウト秒数（0 は無期限）
 * @returns {void} なし
 * @note プリセットに一致しない正の秒数は分単位に丸めて 'custom' として表示します
 */
function applySessionTimeoutToUi(sec) {
  const n = Number(sec || 0);
  if (SESSION_TIMEOUT_PRESETS.includes(n)) {
    document.getElementById('s-session-timeout-preset').value = String(n);
  } else if (n > 0) {
    document.getElementById('s-session-timeout-preset').value = 'custom';
    document.getElementById('s-session-timeout-custom-min').value = String(Math.max(1, Math.round(n / 60)));
  } else {
    document.getElementById('s-session-timeout-preset').value = '0';
  }
  toggleCustomSessionTimeout();
}
/**
 * [readSessionTimeoutSecondsFromUi] UI のセッションタイムアウト設定から送信用の秒数を読み取ります。
 * @returns {number} タイムアウト秒数（任意分数が不正値の場合は -1）
 * @note 'custom' 選択時は 1 分以上の数値であることを検証します
 */
function readSessionTimeoutSecondsFromUi() {
  const preset = v('s-session-timeout-preset');
  if (preset === 'custom') {
    const mins = Number(v('s-session-timeout-custom-min'));
    if (!Number.isFinite(mins) || mins < 1) return -1;
    return Math.round(mins) * 60;
  }
  return Number(preset || 0);
}

let loadedMgmtBindAddresses = ['127.0.0.1', '::1'];
let loadedMgmtPort = 8443;

/**
 * [toggleMgmtBindCustom] 管理画面待受アドレスプリセットに応じてカスタム入力欄の表示状態を切り替えます。
 * @returns {void} なし
 */
function toggleMgmtBindCustom() {
  const selected = document.querySelector('input[name="s-mgmt-bind-mode"]:checked');
  const wrap = document.getElementById('s-mgmt-bind-custom-wrap');
  if (wrap) wrap.classList.toggle('hidden', !selected || selected.value !== 'custom');
}

/**
 * [applyManagementBindToUi] 取得した管理画面待受アドレス一覧とポート番号を SCR-040 UI に反映します。
 * @param {string[]} addresses - サーバーから取得した管理待受 IP アドレス配列
 * @param {number} port - 管理画面 HTTPS ポート番号
 * @returns {void} なし
 */
function applyManagementBindToUi(addresses, port) {
  const list = Array.isArray(addresses) && addresses.length > 0 ? addresses : ['127.0.0.1', '::1'];
  loadedMgmtBindAddresses = [...list];
  loadedMgmtPort = Number(port || 8443);

  const lower = list.map(a => String(a).trim().toLowerCase());
  let mode = 'custom';
  if (lower.length === 2 && lower.includes('127.0.0.1') && lower.includes('::1')) {
    mode = 'localhost';
  } else if (lower.length === 1 && lower[0] === '0.0.0.0') {
    mode = 'all';
  }
  document.querySelectorAll('input[name="s-mgmt-bind-mode"]').forEach(el => { el.checked = (el.value === mode); });
  const customEl = document.getElementById('s-mgmt-bind-custom');
  if (customEl) {
    customEl.value = mode === 'custom' ? list.join('\n') : '';
  }
  toggleMgmtBindCustom();
}

/**
 * [readManagementBindAddressesFromUi] SCR-040 の選択プリセット／カスタム入力欄から待受 IP アドレス配列を読み取ります。
 * @returns {string[]} 送信する待受 IP アドレス配列
 */
function readManagementBindAddressesFromUi() {
  const selected = document.querySelector('input[name="s-mgmt-bind-mode"]:checked');
  const mode = selected ? selected.value : 'localhost';
  if (mode === 'localhost') return ['127.0.0.1', '::1'];
  if (mode === 'all') return ['0.0.0.0'];
  const raw = (v('s-mgmt-bind-custom') || '');
  return raw.split(/[\s,;\r\n]+/).map(s => s.trim()).filter(Boolean);
}

/**
 * [readManagementAllowedClientsFromUi] 管理画面アクセス許可リスト入力欄からエントリ配列を読み取ります。
 * @returns {string[]} トリム済みの許可エントリ配列
 */
function readManagementAllowedClientsFromUi() {
  const raw = v('s-mgmt-allowed-clients') || '';
  return raw.split(/[\s,;\r\n]+/).map(s => s.trim()).filter(Boolean);
}

/**
 * [updateMgmtAclWildcardWarning] 許可リストに 0.0.0.0/0 または ::/0 が含まれる場合に警告バナーを表示します。
 * @returns {void} なし
 */
function updateMgmtAclWildcardWarning() {
  const warnEl = document.getElementById('s-mgmt-acl-wildcard-warn');
  if (!warnEl) return;
  const entries = readManagementAllowedClientsFromUi();
  const hasWildcard = entries.some(e => e === '0.0.0.0/0' || e === '::/0');
  warnEl.classList.toggle('hidden', !hasWildcard);
}

/**
 * [clearDualStackBindValidationErrors] IPv4 / IPv6 カスタム待受 IP 入力欄のインラインエラー表示を消去します。
 * @returns {void} なし
 */
function clearDualStackBindValidationErrors() {
  ['s-ipv4-error', 's-ipv6-error'].forEach(id => {
    const el = document.getElementById(id);
    if (el) {
      el.textContent = '';
      el.classList.add('hidden');
    }
  });
}

/**
 * [onDualStackBindChanged] 待受プロトコル（IPv4/IPv6/両方）および各モードの選択に応じて表示セクションとカスタム入力欄を切り替えます。
 * @returns {void} なし
 */
function onDualStackBindChanged() {
  const family = document.querySelector('input[name="s-bind-family"]:checked')?.value || 'Both';
  const showV4 = family === 'Both' || family === 'IPv4';
  const showV6 = family === 'Both' || family === 'IPv6';
  document.getElementById('s-bind-ipv4-section')?.classList.toggle('hidden', !showV4);
  document.getElementById('s-bind-ipv6-section')?.classList.toggle('hidden', !showV6);

  const v4Mode = document.querySelector('input[name="s-ipv4-mode"]:checked')?.value || 'All';
  const v6Mode = document.querySelector('input[name="s-ipv6-mode"]:checked')?.value || 'All';
  document.getElementById('s-ipv4-custom-wrap')?.classList.toggle('hidden', !(showV4 && v4Mode === 'Custom'));
  document.getElementById('s-ipv6-custom-wrap')?.classList.toggle('hidden', !(showV6 && v6Mode === 'Custom'));
  clearDualStackBindValidationErrors();
}

/**
 * [applyDualStackBindToUi] 取得したサーバー設定のデュアルスタック待受構成（旧 bindAddress フォールバック含む）を SCR-040 UI へ反映します。
 * @param {object} d - GET /api/v1/settings 応答データ
 * @returns {void} なし
 */
function applyDualStackBindToUi(d) {
  let family = d?.bindIpFamily;
  let v4Mode = d?.ipv4BindMode;
  let v4Custom = d?.ipv4CustomAddress || '';
  let v6Mode = d?.ipv6BindMode;
  let v6Custom = d?.ipv6CustomAddress || '';

  if (!family && !v4Mode && !v6Mode) {
    const legacy = String(d?.bindAddress || '').trim();
    if (!legacy) {
      family = 'Both'; v4Mode = 'All'; v6Mode = 'All';
    } else if (legacy === '0.0.0.0') {
      family = 'IPv4'; v4Mode = 'All'; v6Mode = 'All';
    } else if (legacy === '127.0.0.1') {
      family = 'IPv4'; v4Mode = 'Loopback'; v6Mode = 'All';
    } else if (legacy === '::') {
      family = 'IPv6'; v4Mode = 'All'; v6Mode = 'All';
    } else if (legacy === '::1') {
      family = 'IPv6'; v4Mode = 'All'; v6Mode = 'Loopback';
    } else if (legacy.includes(':')) {
      family = 'IPv6'; v4Mode = 'All'; v6Mode = 'Custom'; v6Custom = legacy;
    } else {
      family = 'IPv4'; v4Mode = 'Custom'; v4Custom = legacy; v6Mode = 'All';
    }
  }

  family = family || 'Both';
  v4Mode = v4Mode || 'All';
  v6Mode = v6Mode || 'All';

  document.querySelectorAll('input[name="s-bind-family"]').forEach(el => { el.checked = (el.value === family); });
  document.querySelectorAll('input[name="s-ipv4-mode"]').forEach(el => { el.checked = (el.value === v4Mode); });
  document.querySelectorAll('input[name="s-ipv6-mode"]').forEach(el => { el.checked = (el.value === v6Mode); });
  const v4Input = document.getElementById('s-ipv4-custom');
  if (v4Input) v4Input.value = v4Custom;
  const v6Input = document.getElementById('s-ipv6-custom');
  if (v6Input) v6Input.value = v6Custom;
  onDualStackBindChanged();
}

/**
 * [readDualStackBindFromUi] SCR-040 UI からデュアルスタック待受設定と互換用 bindAddress 値を読み取ります。
 * @returns {{bindIpFamily: string, ipv4BindMode: string, ipv4CustomAddress: string|null, ipv6BindMode: string, ipv6CustomAddress: string|null, bindAddress: string}} 設定値
 */
function readDualStackBindFromUi() {
  const bindIpFamily = document.querySelector('input[name="s-bind-family"]:checked')?.value || 'Both';
  const ipv4BindMode = document.querySelector('input[name="s-ipv4-mode"]:checked')?.value || 'All';
  const ipv6BindMode = document.querySelector('input[name="s-ipv6-mode"]:checked')?.value || 'All';
  const ipv4CustomAddress = ipv4BindMode === 'Custom' ? (v('s-ipv4-custom').trim() || null) : null;
  const ipv6CustomAddress = ipv6BindMode === 'Custom' ? (v('s-ipv6-custom').trim() || null) : null;
  let bindAddress = '0.0.0.0';
  if (bindIpFamily === 'IPv6') {
    bindAddress = ipv6BindMode === 'Loopback' ? '::1' : (ipv6BindMode === 'Custom' && ipv6CustomAddress ? ipv6CustomAddress : '::');
  } else {
    bindAddress = ipv4BindMode === 'Loopback' ? '127.0.0.1' : (ipv4BindMode === 'Custom' && ipv4CustomAddress ? ipv4CustomAddress : '0.0.0.0');
  }
  return { bindIpFamily, ipv4BindMode, ipv4CustomAddress, ipv6BindMode, ipv6CustomAddress, bindAddress };
}

/**
 * [loadLocalNetworkAddresses] サーバーが保有しているローカル IPv4 / IPv6 アドレス一覧を取得し、カスタム待受 IP 候補へ反映します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadLocalNetworkAddresses() {
  const r = await api('/api/v1/network/local-addresses');
  if (!r.ok || !r.data) return;
  const v4List = Array.isArray(r.data.ipv4Addresses) ? r.data.ipv4Addresses : [];
  const v6List = Array.isArray(r.data.ipv6Addresses) ? r.data.ipv6Addresses : [];

  const dlV4 = document.getElementById('s-local-ipv4-datalist');
  const selV4 = document.getElementById('s-ipv4-quick-select');
  if (dlV4) dlV4.innerHTML = v4List.map(ip => `<option value="${esc(ip)}"></option>`).join('');
  if (selV4) selV4.innerHTML = `<option value="">-- サーバー保有 IP から選択 --</option>` + v4List.map(ip => `<option value="${esc(ip)}">${esc(ip)}</option>`).join('');

  const dlV6 = document.getElementById('s-local-ipv6-datalist');
  const selV6 = document.getElementById('s-ipv6-quick-select');
  if (dlV6) dlV6.innerHTML = v6List.map(ip => `<option value="${esc(ip)}"></option>`).join('');
  if (selV6) selV6.innerHTML = `<option value="">-- サーバー保有 IP から選択 --</option>` + v6List.map(ip => `<option value="${esc(ip)}">${esc(ip)}</option>`).join('');
}

/**
 * [showDualStackBindValidationErrors] API 保存時のエラー一覧から IPv4 / IPv6 カスタム IP 欄の直下へエラーを表示します。
 * @param {object} errData - エラー応答データ
 * @returns {void} なし
 */
function showDualStackBindValidationErrors(errData) {
  clearDualStackBindValidationErrors();
  const errs = Array.isArray(errData?.errors) ? errData.errors : (errData?.error ? [errData.error] : []);
  const v4Errs = [];
  const v6Errs = [];
  errs.forEach(msg => {
    const s = String(msg || '');
    if (s.includes('IPv4')) v4Errs.push(s);
    else if (s.includes('IPv6')) v6Errs.push(s);
    else if (s.includes('ネットワークインターフェースに存在しません。')) {
      const bindState = readDualStackBindFromUi();
      if (bindState.ipv4BindMode === 'Custom' && bindState.ipv4CustomAddress && s.includes(bindState.ipv4CustomAddress)) v4Errs.push(s);
      if (bindState.ipv6BindMode === 'Custom' && bindState.ipv6CustomAddress && s.includes(bindState.ipv6CustomAddress)) v6Errs.push(s);
    }
  });
  if (v4Errs.length > 0) {
    const el4 = document.getElementById('s-ipv4-error');
    if (el4) { el4.textContent = v4Errs.join(' / '); el4.classList.remove('hidden'); }
  }
  if (v6Errs.length > 0) {
    const el6 = document.getElementById('s-ipv6-error');
    if (el6) { el6.textContent = v6Errs.join(' / '); el6.classList.remove('hidden'); }
  }
}

/**
 * [loadSettings] サーバー設定 API を取得し、システム設定画面の各フォーム項目と世代バッジを更新します。
 * @param {object} [options] - 操作オプション（sectionId / manualReload）
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 各種 IP リスト・タイムアウト・管理待受・デュアルスタック待受 UI の同期とエラー表示初期化を行います
 */
async function loadSettings(options = {}) {
  const sectionId = options && options.sectionId ? options.sectionId : null;
  const manualReload = !!(options && options.manualReload);
  if (manualReload && settingsActionInFlight) {
    return;
  }
  clearAllSettingsFeedback();
  settingsActionInFlight = true;
  updateSettingsActionButtonsState();
  try {
  await loadLocalNetworkAddresses();
  const r = await api('/api/v1/settings');
  const restartNotice = document.getElementById('settings-restart-notice');
  if (restartNotice) restartNotice.classList.add('hidden');
  if (!r.ok) {
    showSettingsSectionErrors(sectionId, extractApiErrorList(r));
    return;
  }
  if (r.ok && r.data) {
    const d = r.data;
    applyDualStackBindToUi(d);
    document.getElementById('s-name').value = d.serverName || 'JinraiFTPD';
    document.getElementById('s-tls-policy').value = d.tlsVersionPolicy || 'Tls12And13';
    const pqcEl = document.getElementById('s-prefer-pqc-kex');
    if (pqcEl) pqcEl.checked = d.preferPostQuantumKeyExchange !== false;
    document.getElementById('s-exp-en').checked = d.explicitFtpsEnabled ?? true;
    document.getElementById('s-ftp').value = d.explicitFtpsPort ?? d.ftpPort ?? 21;
    document.getElementById('s-imp-en').checked = d.implicitFtpsEnabled ?? false;
    document.getElementById('s-ftps').value = d.implicitFtpsPort ?? 990;
    document.getElementById('s-plain').checked = d.plainFtpEnabled ?? d.allowPlaintextFtp ?? false;
    document.getElementById('s-plain-port').value = d.plainFtpPort ?? 2121;
    document.getElementById('s-protp').checked = d.requireProtP ?? true;
    const mgmtPort = d.managementPort ?? d.managementHttpsPort ?? 8443;
    document.getElementById('s-https').value = mgmtPort;
    applyManagementBindToUi(d.managementBindAddresses, mgmtPort);
    document.getElementById('s-current-client-ip').textContent = d.currentClientIp || '-';
    document.getElementById('s-mgmt-allow-localhost').checked = d.managementAlwaysAllowLocalhost ?? true;
    const aclList = Array.isArray(d.managementAllowedClients) ? d.managementAllowedClients : ['127.0.0.1', '::1'];
    document.getElementById('s-mgmt-allowed-clients').value = aclList.join('\n');
    updateMgmtAclWildcardWarning();
    document.getElementById('s-pasv-ext').value = d.pasvExternalIp || '';
    document.getElementById('s-auto-ext').checked = d.autoDetectExternalIp ?? false;
    const ipMode = d.ipCheckMode || 'Strict';
    document.querySelectorAll('input[name="s-ipcheck"]').forEach(el => { el.checked = (el.value === ipMode); });
    document.getElementById('s-maxc').value = d.maxNormalUsers ?? d.maxConnections ?? 100;
    document.getElementById('s-maxip').value = d.maxConnectionsPerIp ?? 10;
    document.getElementById('s-pmin').value = d.pasvPortMin ?? 50000;
    document.getElementById('s-pmax').value = d.pasvPortMax ?? 50100;
    document.getElementById('s-idle').value = d.idleTimeoutSeconds ?? 300;
    document.getElementById('s-dl-limit').value = d.globalDownloadSpeedLimitKbps ?? 0;
    document.getElementById('s-ul-limit').value = d.globalUploadSpeedLimitKbps ?? 0;
    document.getElementById('s-hidden').checked = d.showHiddenFiles ?? false;
    document.getElementById('s-chk-data-ip').checked = d.checkDataConnectionIp ?? true;
    document.getElementById('s-rdns').checked = d.enableReverseDnsLookup ?? false;
    document.getElementById('s-no-noop').checked = d.disableNoopCommand ?? false;
    document.getElementById('s-crc32').checked = d.enableUploadCrc32Check ?? false;
    document.getElementById('s-unauth-files').checked = d.showUnauthorizedFiles ?? false;
    document.getElementById('s-inq-en').checked = d.inputPacketQuotaEnabled ?? false;
    document.getElementById('s-inq-mb').value = d.inputPacketQuotaMb ?? 1024;
    document.getElementById('s-inq-min').value = d.inputPacketWindowMinutes ?? 60;
    document.getElementById('s-outq-en').checked = d.outputPacketQuotaEnabled ?? false;
    document.getElementById('s-outq-mb').value = d.outputPacketQuotaMb ?? 1024;
    document.getElementById('s-outq-min').value = d.outputPacketWindowMinutes ?? 60;
    document.getElementById('s-multi-ip').checked = d.autoMultiIpDataConnection ?? false;
    settingsAddIps = Array.isArray(d.additionalServerIps) ? [...d.additionalServerIps] : [];
    settingsExIps = Array.isArray(d.excludedIps) ? [...d.excludedIps] : [];
    document.getElementById('s-log-enabled').checked = d.enableFileLogging ?? true;
    document.getElementById('s-log-dir').value = d.logDirectory || 'logs';
    document.getElementById('s-log-level').value = (d.fileLogLevel || 'INFO').toUpperCase();
    document.getElementById('s-log-maxmb').value = d.maxLogFileSizeMb ?? 50;
    document.getElementById('s-log-retention').value = String(d.logRetentionDays ?? 30);
    document.getElementById('s-log-compress').checked = d.logCompressArchive ?? true;
    document.getElementById('s-admin-lock-en').checked = d.adminLockoutEnabled ?? true;
    document.getElementById('s-admin-lock-max').value = d.adminMaxFailedAttempts ?? 5;
    document.getElementById('s-admin-lock-hours').value = d.adminLockoutDurationHours ?? 0;
    document.getElementById('s-ftp-lock-en').checked = d.ftpLockoutEnabled ?? true;
    document.getElementById('s-ftp-lock-max').value = d.ftpMaxFailedAttempts ?? 5;
    document.getElementById('s-ftp-lock-hours').value = d.ftpLockoutDurationHours ?? 0;
    document.getElementById('s-admin-concurrent-policy').value = d.adminConcurrentSessionPolicy || 'Allow';
    applyDisplayTimeZoneSelection(d.displayTimeZone || 'auto');
    applySessionTimeoutToUi(d.adminSessionTimeoutSeconds ?? 0);
    applyNotificationSettingsToUi(d);
    applyIpBlockSettingsToUi(d);
    applySftpSettingsToUi(d);
    applyShareLinkSettingsToUi(d);
    if (typeof getServerIpRulesEditor === 'function') {
      const serverIpEd = getServerIpRulesEditor();
      serverIpEd.setReadOnly(currentRole !== 'SuperAdmin');
      serverIpEd.setRules(d.serverIpAccessRules || []);
    }
    const expNotifyEn = document.getElementById('s-expiry-notify-en');
    if (expNotifyEn) expNotifyEn.checked = d.accountExpiryNotificationEnabled !== false;
    const expDays = document.getElementById('s-expiry-warning-days');
    if (expDays) expDays.value = Array.isArray(d.accountExpiryWarningDays) ? d.accountExpiryWarningDays.join(',') : '7,3,1';
    const expInterval = document.getElementById('s-expiry-check-interval');
    if (expInterval) expInterval.value = String(d.accountExpiryCheckIntervalMinutes ?? 60);
    loadIpBlocks();
    if (typeof loadSftpHostKeys === 'function') void loadSftpHostKeys();
    updateConcurrentPolicyWarning();
    renderSettingsIpLists();
    document.getElementById('settings-gen-badge').textContent = `ConfigGeneration: ${d.generation ?? '-'}`;
    togglePlainWarn();
    if (manualReload) {
      showSettingsSectionFeedback(sectionId, 'サーバー設定を再読み込みしました。', false);
    }
  }
  } finally {
    settingsActionInFlight = false;
    updateSettingsActionButtonsState();
  }
}
/**
 * [saveSettings] システム設定画面の全フォーム値を収集・検証し、サーバー設定 API へ保存します。
 * @param {object} [options] - 操作オプション（sectionId）
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 管理待受アドレスまたはポートが変更された場合はサーバー再起動が必要である旨を通知します
 */
async function saveSettings(options = {}) {
  const sectionId = options && options.sectionId ? options.sectionId : null;
  if (settingsActionInFlight || currentRole !== 'SuperAdmin') {
    return;
  }
  clearAllSettingsFeedback();
  const explicitPort = Number(v('s-ftp'));
  const plainEnabled = document.getElementById('s-plain').checked;
  const maxNormal = Number(v('s-maxc'));
  const checkedIp = document.querySelector('input[name="s-ipcheck"]:checked');
  const sessionTimeoutSec = readSessionTimeoutSecondsFromUi();
  if (sessionTimeoutSec < 0) {
    showSettingsSectionErrors(sectionId, ['管理画面セッションタイムアウトの任意分数は 1 分以上の数値を指定してください。']);
    return;
  }
  const mgmtBindAddresses = readManagementBindAddressesFromUi();
  if (mgmtBindAddresses.length === 0) {
    showSettingsSectionErrors(sectionId, ['管理画面の待受 IP アドレスを 1 件以上指定してください。']);
    return;
  }
  const mgmtPort = Number(v('s-https'));
  const mgmtAllowedClients = readManagementAllowedClientsFromUi();
  const mgmtAlwaysLocal = document.getElementById('s-mgmt-allow-localhost').checked;
  const sftpSettings = readSftpSettingsFromUi();
  if (!Number.isInteger(sftpSettings.sftpPort) || sftpSettings.sftpPort < 1 || sftpSettings.sftpPort > 65535) {
    showSettingsSectionErrors(sectionId, ['SFTP 待受ポートは 1〜65535 の範囲で指定してください。']);
    return;
  }
  const shareLinkSettings = readShareLinkSettingsFromUi();
  if (shareLinkSettings.validationError) {
    showSettingsSectionErrors(sectionId, [shareLinkSettings.validationError]);
    return;
  }
  clearDualStackBindValidationErrors();
  const dualBind = readDualStackBindFromUi();
  settingsActionInFlight = true;
  updateSettingsActionButtonsState();
  try {
  const r = await api('/api/v1/settings', 'PUT', {
    ftpPort: explicitPort,
    explicitFtpsEnabled: document.getElementById('s-exp-en').checked,
    explicitFtpsPort: explicitPort,
    implicitFtpsEnabled: document.getElementById('s-imp-en').checked,
    implicitFtpsPort: Number(v('s-ftps')),
    plainFtpEnabled: plainEnabled,
    allowPlaintextFtp: plainEnabled,
    plainFtpPort: Number(v('s-plain-port')),
    managementHttpsPort: mgmtPort,
    managementPort: mgmtPort,
    managementBindAddresses: mgmtBindAddresses,
    managementAllowedClients: mgmtAllowedClients,
    managementAlwaysAllowLocalhost: mgmtAlwaysLocal,
    requireProtP: document.getElementById('s-protp').checked,
    bindAddress: dualBind.bindAddress,
    bindIpFamily: dualBind.bindIpFamily,
    ipv4BindMode: dualBind.ipv4BindMode,
    ipv4CustomAddress: dualBind.ipv4CustomAddress,
    ipv6BindMode: dualBind.ipv6BindMode,
    ipv6CustomAddress: dualBind.ipv6CustomAddress,
    serverName: v('s-name').trim() || 'JinraiFTPD',
    tlsVersionPolicy: v('s-tls-policy') || 'Tls12And13',
    preferPostQuantumKeyExchange: document.getElementById('s-prefer-pqc-kex') ? document.getElementById('s-prefer-pqc-kex').checked : true,
    pasvExternalIp: v('s-pasv-ext').trim() || null,
    autoDetectExternalIp: document.getElementById('s-auto-ext').checked,
    ipCheckMode: checkedIp ? checkedIp.value : 'Strict',
    maxConnections: maxNormal,
    maxNormalUsers: maxNormal,
    maxConnectionsPerIp: Number(v('s-maxip')),
    pasvPortMin: Number(v('s-pmin')),
    pasvPortMax: Number(v('s-pmax')),
    idleTimeoutSeconds: Number(v('s-idle')),
    globalDownloadSpeedLimitKbps: Number(v('s-dl-limit') || 0),
    globalUploadSpeedLimitKbps: Number(v('s-ul-limit') || 0),
    showHiddenFiles: document.getElementById('s-hidden').checked,
    checkDataConnectionIp: document.getElementById('s-chk-data-ip').checked,
    enableReverseDnsLookup: document.getElementById('s-rdns').checked,
    disableNoopCommand: document.getElementById('s-no-noop').checked,
    enableUploadCrc32Check: document.getElementById('s-crc32').checked,
    showUnauthorizedFiles: document.getElementById('s-unauth-files').checked,
    inputPacketQuotaEnabled: document.getElementById('s-inq-en').checked,
    inputPacketQuotaMb: Number(v('s-inq-mb') || 1024),
    inputPacketWindowMinutes: Number(v('s-inq-min') || 60),
    outputPacketQuotaEnabled: document.getElementById('s-outq-en').checked,
    outputPacketQuotaMb: Number(v('s-outq-mb') || 1024),
    outputPacketWindowMinutes: Number(v('s-outq-min') || 60),
    autoMultiIpDataConnection: document.getElementById('s-multi-ip').checked,
    additionalServerIps: settingsAddIps,
    excludedIps: settingsExIps,
    enableFileLogging: document.getElementById('s-log-enabled').checked,
    logDirectory: v('s-log-dir').trim() || 'logs',
    fileLogLevel: v('s-log-level') || 'INFO',
    maxLogFileSizeMb: Number(v('s-log-maxmb') || 50),
    logRetentionDays: Number(document.getElementById('s-log-retention').value === '' ? 30 : document.getElementById('s-log-retention').value),
    logCompressArchive: document.getElementById('s-log-compress').checked,
    adminSessionTimeoutSeconds: sessionTimeoutSec,
    adminLockoutEnabled: document.getElementById('s-admin-lock-en').checked,
    adminMaxFailedAttempts: Number(v('s-admin-lock-max') || 5),
    adminLockoutDurationHours: Number(v('s-admin-lock-hours') || 0),
    ftpLockoutEnabled: document.getElementById('s-ftp-lock-en').checked,
    ftpMaxFailedAttempts: Number(v('s-ftp-lock-max') || 5),
    ftpLockoutDurationHours: Number(v('s-ftp-lock-hours') || 0),
    adminConcurrentSessionPolicy: v('s-admin-concurrent-policy') || 'Allow',
    displayTimeZone: v('s-display-timezone') || 'auto',
    ...readNotificationSettingsFromUi(),
    ...readIpBlockSettingsFromUi(),
    ...sftpSettings,
    shareLinksEnabled: shareLinkSettings.shareLinksEnabled,
    shareLinkPublicBaseUrl: shareLinkSettings.shareLinkPublicBaseUrl,
    shareLinkDefaultExpiryHours: shareLinkSettings.shareLinkDefaultExpiryHours,
    shareLinkMaxExpiryDays: shareLinkSettings.shareLinkMaxExpiryDays,
    shareLinkDefaultMaxUploadSizeMb: shareLinkSettings.shareLinkDefaultMaxUploadSizeMb,
    serverIpAccessRules: typeof getServerIpRulesEditor === 'function' ? getServerIpRulesEditor().getRules() : [],
    accountExpiryNotificationEnabled: document.getElementById('s-expiry-notify-en') ? document.getElementById('s-expiry-notify-en').checked : true,
    accountExpiryWarningDays: (document.getElementById('s-expiry-warning-days')?.value || '').trim(),
    accountExpiryCheckIntervalMinutes: parseInt(document.getElementById('s-expiry-check-interval')?.value || '60', 10) || 60
  });
  if (!r.ok) {
    showSettingsSectionErrors(sectionId, extractApiErrorList(r));
    showDualStackBindValidationErrors(r.data);
    return;
  }
  let savedMessage = 'サーバー設定を保存しました。';
  if (r.ok && r.data) {
    applyDualStackBindToUi(r.data);
    applyDisplayTimeZoneSelection(r.data.displayTimeZone || v('s-display-timezone') || 'auto');
    applyNotificationSettingsToUi(r.data);
    applyIpBlockSettingsToUi(r.data);
    applySftpSettingsToUi(r.data);
    applyShareLinkSettingsToUi(r.data);
    if (typeof getServerIpRulesEditor === 'function') {
      const serverIpEd = getServerIpRulesEditor();
      serverIpEd.setReadOnly(currentRole !== 'SuperAdmin');
      serverIpEd.setRules(r.data.serverIpAccessRules || []);
    }
    const expNotifyEnSaved = document.getElementById('s-expiry-notify-en');
    if (expNotifyEnSaved) expNotifyEnSaved.checked = r.data.accountExpiryNotificationEnabled !== false;
    const expDaysSaved = document.getElementById('s-expiry-warning-days');
    if (expDaysSaved) expDaysSaved.value = Array.isArray(r.data.accountExpiryWarningDays) ? r.data.accountExpiryWarningDays.join(',') : '7,3,1';
    const expIntervalSaved = document.getElementById('s-expiry-check-interval');
    if (expIntervalSaved) expIntervalSaved.value = String(r.data.accountExpiryCheckIntervalMinutes ?? 60);
    if (typeof loadSftpHostKeys === 'function') void loadSftpHostKeys({ preserveFeedback: true });
    refreshAllTimeDisplays();
    const nextAddrs = Array.isArray(r.data.managementBindAddresses) ? r.data.managementBindAddresses : mgmtBindAddresses;
    const nextPort = Number(r.data.managementPort ?? r.data.managementHttpsPort ?? mgmtPort);
    const changedLocally = loadedMgmtPort !== nextPort
      || loadedMgmtBindAddresses.length !== nextAddrs.length
      || loadedMgmtBindAddresses.some((x, idx) => String(x).toLowerCase() !== String(nextAddrs[idx]).toLowerCase());
    const needsRestart = !!(r.data.requiresRestart || changedLocally);
    applyManagementBindToUi(nextAddrs, nextPort);
    if (r.data.currentClientIp) {
      document.getElementById('s-current-client-ip').textContent = r.data.currentClientIp;
    }
    if (Array.isArray(r.data.managementAllowedClients)) {
      document.getElementById('s-mgmt-allowed-clients').value = r.data.managementAllowedClients.join('\n');
    }
    document.getElementById('s-mgmt-allow-localhost').checked = r.data.managementAlwaysAllowLocalhost ?? mgmtAlwaysLocal;
    updateMgmtAclWildcardWarning();
    const restartNotice = document.getElementById('settings-restart-notice');
    if (restartNotice) {
      restartNotice.classList.toggle('hidden', !needsRestart);
    }
    document.getElementById('settings-gen-badge').textContent = needsRestart
      ? `ConfigGeneration: ${r.data.generation} (管理待受設定変更: サーバー再起動後に反映)`
      : `ConfigGeneration: ${r.data.generation} (適用済み)`;
    if (needsRestart) {
      savedMessage = 'サーバー設定を保存しました。管理画面の待受アドレス/ポート変更はサーバー再起動後に反映されます。';
    }
  }
  showSettingsSectionFeedback(sectionId, savedMessage, false);
  } finally {
    settingsActionInFlight = false;
    updateSettingsActionButtonsState();
  }
}

/**
 * [applyNotificationSettingsToUi] サーバー設定レスポンスの通知関連項目を SCR-040 セクション 8 UI へ反映します。
 * @param {object} d - GET/PUT /api/v1/settings 応答データ
 * @returns {void} なし
 * @note 認証パスワード入力欄は常にクリアし、設定済みフラグのみバッジ表示します。
 */
function applyNotificationSettingsToUi(d) {
  document.getElementById('s-notify-tls-fail').checked = d.notifyOnTlsAutoRenewFailure ?? true;
  document.getElementById('s-notify-tls-exp').checked = d.notifyOnTlsCertExpiring ?? true;
  document.getElementById('s-notify-bruteforce').checked = d.notifyOnLoginBruteForce ?? true;
  document.getElementById('s-notify-lifecycle').checked = d.notifyOnServerLifecycle ?? false;
  document.getElementById('s-notify-storage').checked = d.notifyOnStorageWarning ?? true;
  const clusterSyncFailEl = document.getElementById('s-notify-cluster-sync-failed');
  if (clusterSyncFailEl) clusterSyncFailEl.checked = d.notifyOnClusterSyncFailed ?? true;
  document.getElementById('s-notify-cooldown').value = d.notificationCooldownSeconds ?? 300;
  document.getElementById('s-notify-wh-en').checked = d.notificationWebhookEnabled ?? false;
  document.getElementById('s-notify-wh-type').value = d.notificationWebhookType || 'Discord';
  document.getElementById('s-notify-wh-url').value = d.notificationWebhookUrl || '';
  document.getElementById('s-notify-mail-en').checked = d.notificationEmailEnabled ?? false;
  document.getElementById('s-notify-smtp-host').value = d.notificationSmtpHost || '';
  document.getElementById('s-notify-smtp-port').value = d.notificationSmtpPort ?? 587;
  document.getElementById('s-notify-smtp-sec').value = d.notificationSmtpSecurity || 'StartTls';
  document.getElementById('s-notify-smtp-user').value = d.notificationSmtpUsername || '';

  const passInput = document.getElementById('s-notify-smtp-pass');
  const passBadge = document.getElementById('s-notify-smtp-pass-badge');
  const isConfigured = !!d.notificationSmtpPasswordConfigured;
  if (passInput) {
    passInput.value = '';
    passInput.placeholder = isConfigured
      ? '(設定済み - 空欄のまま保存すると維持)'
      : '未設定(任意)';
  }
  if (passBadge) {
    passBadge.textContent = isConfigured ? '[設定済み]' : '';
    passBadge.style.color = isConfigured ? '#86efac' : '';
  }

  document.getElementById('s-notify-mail-from').value = d.notificationEmailFrom || '';
  document.getElementById('s-notify-mail-to').value = d.notificationEmailTo || '';
  renderNotificationTestResult('s-notify-wh-result', '', false);
  renderNotificationTestResult('s-notify-mail-result', '', false);
}

/**
 * [readNotificationSettingsFromUi] SCR-040 セクション 8 のフォーム値を PUT /api/v1/settings 用オブジェクトとして収集します。
 * @returns {object} 通知設定フィールド群
 */
function readNotificationSettingsFromUi() {
  const passVal = document.getElementById('s-notify-smtp-pass')?.value || '';
  const portRaw = Number(v('s-notify-smtp-port') || 587);
  const cooldownRaw = Number(v('s-notify-cooldown') ?? 300);
  return {
    notifyOnTlsAutoRenewFailure: document.getElementById('s-notify-tls-fail').checked,
    notifyOnTlsCertExpiring: document.getElementById('s-notify-tls-exp').checked,
    notifyOnLoginBruteForce: document.getElementById('s-notify-bruteforce').checked,
    notifyOnServerLifecycle: document.getElementById('s-notify-lifecycle').checked,
    notifyOnStorageWarning: document.getElementById('s-notify-storage').checked,
    notifyOnClusterSyncFailed: document.getElementById('s-notify-cluster-sync-failed')?.checked ?? true,
    notificationCooldownSeconds: Number.isFinite(cooldownRaw) ? cooldownRaw : 300,
    notificationWebhookEnabled: document.getElementById('s-notify-wh-en').checked,
    notificationWebhookType: v('s-notify-wh-type') || 'Discord',
    notificationWebhookUrl: v('s-notify-wh-url').trim() || null,
    notificationEmailEnabled: document.getElementById('s-notify-mail-en').checked,
    notificationSmtpHost: v('s-notify-smtp-host').trim() || null,
    notificationSmtpPort: Number.isFinite(portRaw) && portRaw > 0 ? portRaw : 587,
    notificationSmtpSecurity: v('s-notify-smtp-sec') || 'StartTls',
    notificationSmtpUsername: v('s-notify-smtp-user').trim() || null,
    notificationSmtpPassword: passVal.length > 0 ? passVal : null,
    notificationEmailFrom: v('s-notify-mail-from').trim() || null,
    notificationEmailTo: v('s-notify-mail-to').trim() || null
  };
}

/**
 * [renderNotificationTestResult] 通知テスト送信結果を指定された結果ボックスへ成功/エラー配色で描画します。
 * @param {string} elementId - 描画先 DOM 要素 ID
 * @param {string} message - 表示テキスト(空文字時は非表示)
 * @param {boolean} isError - エラー時は true
 * @returns {void} なし
 */
function renderNotificationTestResult(elementId, message, isError) {
  const el = document.getElementById(elementId);
  if (!el) return;
  if (!message) {
    el.classList.add('hidden');
    el.textContent = '';
    return;
  }
  el.classList.remove('hidden');
  el.style.border = isError ? '1px solid #ef4444' : '1px solid #22c55e';
  el.style.background = isError ? 'rgba(127,29,29,0.28)' : 'rgba(6,78,59,0.28)';
  el.style.color = isError ? '#fecaca' : '#86efac';
  el.textContent = message;
}

/**
 * [sendTestWebhookNotification] 現在入力中の Webhook 設定でテスト送信 API を呼び出します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function sendTestWebhookNotification() {
  const btn = document.getElementById('btn-test-webhook');
  renderNotificationTestResult('s-notify-wh-result', '', false);
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/settings/notifications/test-webhook', 'POST', {
      webhookType: v('s-notify-wh-type') || 'Discord',
      webhookUrl: v('s-notify-wh-url').trim()
    });
    if (!r.ok || !r.data?.success) {
      renderNotificationTestResult('s-notify-wh-result', extractApiError(r), true);
      return;
    }
    renderNotificationTestResult('s-notify-wh-result', r.data.message || 'Webhook テスト通知を送信しました。', false);
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [sendTestEmailNotification] 現在入力中の SMTP 設定でメールテスト送信 API を呼び出します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function sendTestEmailNotification() {
  const btn = document.getElementById('btn-test-email');
  renderNotificationTestResult('s-notify-mail-result', '', false);
  if (btn) btn.disabled = true;
  try {
    const portRaw = Number(v('s-notify-smtp-port') || 587);
    const passVal = document.getElementById('s-notify-smtp-pass')?.value || '';
    const r = await api('/api/v1/settings/notifications/test-email', 'POST', {
      smtpHost: v('s-notify-smtp-host').trim(),
      smtpPort: Number.isFinite(portRaw) && portRaw > 0 ? portRaw : 587,
      smtpSecurity: v('s-notify-smtp-sec') || 'StartTls',
      smtpUsername: v('s-notify-smtp-user').trim() || null,
      smtpPassword: passVal.length > 0 ? passVal : null,
      fromAddress: v('s-notify-mail-from').trim(),
      toAddresses: v('s-notify-mail-to').trim()
    });
    if (!r.ok || !r.data?.success) {
      renderNotificationTestResult('s-notify-mail-result', extractApiError(r), true);
      return;
    }
    renderNotificationTestResult('s-notify-mail-result', r.data.message || 'テストメールを送信しました。', false);
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [applySftpSettingsToUi] サーバー設定レスポンスの SFTP 6 項目を SCR-040 フォームへ反映します。
 * @param {object} d - GET/PUT /api/v1/settings 応答データ
 * @returns {void} なし
 */
function applySftpSettingsToUi(d) {
  const en = document.getElementById('s-sftp-en');
  if (en) en.checked = d.sftpEnabled ?? false;
  const port = document.getElementById('s-sftp-port');
  if (port) port.value = String(d.sftpPort ?? 2222);
  const pw = document.getElementById('s-sftp-pw-auth');
  if (pw) pw.checked = d.sftpAllowPasswordAuth ?? true;
  const pk = document.getElementById('s-sftp-pk-auth');
  if (pk) pk.checked = d.sftpAllowPublicKeyAuth ?? true;
  const reqPk = document.getElementById('s-sftp-req-pk');
  if (reqPk) reqPk.checked = d.sftpRequirePublicKey ?? false;
  const banner = document.getElementById('s-sftp-banner');
  if (banner) banner.value = d.sftpBanner || '';
}

/**
 * [readSftpSettingsFromUi] SCR-040 フォームから SFTP 設定 6 項目を読み取ります。
 * @returns {object} PUT /api/v1/settings 用の SFTP フィールド群
 */
function readSftpSettingsFromUi() {
  const rawPort = Number(v('s-sftp-port'));
  return {
    sftpEnabled: !!document.getElementById('s-sftp-en')?.checked,
    sftpPort: Number.isFinite(rawPort) ? rawPort : 2222,
    sftpAllowPasswordAuth: !!document.getElementById('s-sftp-pw-auth')?.checked,
    sftpAllowPublicKeyAuth: !!document.getElementById('s-sftp-pk-auth')?.checked,
    sftpRequirePublicKey: !!document.getElementById('s-sftp-req-pk')?.checked,
    sftpBanner: (v('s-sftp-banner') || '').trim()
  };
}

/**
 * [applyShareLinkSettingsToUi] サーバー設定レスポンスのセキュア共有リンク 5 項目を SCR-040 フォームへ反映します。
 * @param {object} d - GET/PUT /api/v1/settings 応答データ
 * @returns {void} なし
 */
function applyShareLinkSettingsToUi(d) {
  const en = document.getElementById('s-share-enabled');
  if (en) en.checked = !!d.shareLinksEnabled;
  const baseUrl = document.getElementById('s-share-base-url');
  if (baseUrl) baseUrl.value = d.shareLinkPublicBaseUrl || '';
  const defExp = document.getElementById('s-share-default-expiry');
  if (defExp) defExp.value = String(d.shareLinkDefaultExpiryHours ?? 72);
  const maxDays = document.getElementById('s-share-max-expiry-days');
  if (maxDays) maxDays.value = String(d.shareLinkMaxExpiryDays ?? 30);
  const maxUl = document.getElementById('s-share-default-max-upload-mb');
  if (maxUl) maxUl.value = String(d.shareLinkDefaultMaxUploadSizeMb ?? 100);
}

/**
 * [readShareLinkSettingsFromUi] SCR-040 フォームからセキュア共有リンク 5 項目を読み取り簡易検証します。
 * @returns {object} PUT /api/v1/settings 用フィールド群および validationError
 */
function readShareLinkSettingsFromUi() {
  const enabled = !!document.getElementById('s-share-enabled')?.checked;
  const baseUrl = (document.getElementById('s-share-base-url')?.value || '').trim();
  const defExp = Number(document.getElementById('s-share-default-expiry')?.value ?? 72);
  const maxDays = Number(document.getElementById('s-share-max-expiry-days')?.value ?? 30);
  const maxUl = Number(document.getElementById('s-share-default-max-upload-mb')?.value ?? 100);

  if (baseUrl.length > 0 && !/^https:\/\//i.test(baseUrl)) {
    return { validationError: '公開ベース URL は https:// で始まる URL を指定してください。' };
  }
  if (!Number.isInteger(defExp) || defExp < 1 || defExp > 8760) {
    return { validationError: '既定の有効期限は 1〜8760 時間の範囲で指定してください。' };
  }
  if (!Number.isInteger(maxDays) || maxDays < 1 || maxDays > 365) {
    return { validationError: '最大有効期限は 1〜365 日の範囲で指定してください。' };
  }
  if (!Number.isInteger(maxUl) || maxUl < 1 || maxUl > 10240) {
    return { validationError: '既定の最大アップロードサイズは 1〜10240 MB の範囲で指定してください。' };
  }

  return {
    shareLinksEnabled: enabled,
    shareLinkPublicBaseUrl: baseUrl,
    shareLinkDefaultExpiryHours: defExp,
    shareLinkMaxExpiryDays: maxDays,
    shareLinkDefaultMaxUploadSizeMb: maxUl,
    validationError: ''
  };
}
