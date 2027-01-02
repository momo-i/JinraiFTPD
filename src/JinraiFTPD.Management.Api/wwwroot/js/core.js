/**
 * @file core.js
 * @description 共有状態変数・DOM/XSS ユーティリティ・API 通信基盤・ヘルスチェック・タイムゾーン・インライン通知ヘルパー
 * @author momo-i
 * @created 2026-12-21
 * @updated 2027-01-02
 */

let accessToken = '';
let isInitialized = false;
let isAuthenticated = false;
let isServerConnected = true;
let isManagementTlsSwitching = false;
let pendingAcmeJobAppliesManagementTls = false;
let certReloadInFlight = false;
let certReloadToastTimer = null;
let healthTimer = null;
let healthCheckInFlight = false;
let currentUsername = '';
let currentRole = 'Guest';
let principalNameMap = {};
let currentLoginHasPasskeys = false;
let serverHasPasskeys = false;
let dashSystemStatus = null;

/**
 * [updateHeaderUserStatus] 画面右上の認証状態表示を更新します（未ログイン時は「未ログイン」、ログイン後は「ID: ユーザーID」）。
 * @param {string} [usernameOverride] - ブートストラップ途中など一時的に表示するユーザー名
 * @returns {void} なし
 */
function updateHeaderUserStatus(usernameOverride) {
  const resolved = typeof usernameOverride === 'string'
    ? usernameOverride.trim()
    : (isAuthenticated ? (currentUsername || '').trim() : '');
  const label = resolved ? `ID: ${resolved}` : '未ログイン';
  const el = document.getElementById('status-user');
  if (el) el.textContent = label;
  const mobileEl = document.getElementById('mobile-user-status');
  if (mobileEl) mobileEl.textContent = label;
}
/**
 * [v] 指定した ID の DOM 入力要素から value プロパティを取得します。
 * @param {string} id - 対象の要素 ID
 * @returns {string} 要素の入力値
 * @note 指定 ID の要素が DOM 上に存在することを前提とします
 */
const v = id => document.getElementById(id).value;
/**
 * [esc] HTML 特殊文字をエスケープして XSS を防止します。
 * @param {unknown} s - エスケープ対象の値
 * @returns {string} HTML エスケープ済みの文字列
 * @note 特になし
 */
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
/**
 * [escJsAttr] HTML ダブルクォート属性内のインライン JS 引数へ安全に埋め込むための JSON 文字列＋HTML エスケープを行います。
 * @param {unknown} s - エスケープ対象の値
 * @returns {string} HTML 属性内にそのまま引数として配置可能な安全文字列(&quot;...&quot;)
 * @note ブラウザは HTML エンティティ(&#39; 等)を JS 解釈前にデコードするため、単一クォート囲みではなく JSON 文字列化＋Unicode エスケープで脱出を防止します
 */
const escJsAttr = s => esc(JSON.stringify(String(s ?? ''))
  .replace(/</g, '\\u003c')
  .replace(/>/g, '\\u003e')
  .replace(/&/g, '\\u0026')
  .replace(/'/g, '\\u0027')
  .replace(/\u2028/g, '\\u2028')
  .replace(/\u2029/g, '\\u2029'));
/**
 * [copyGuid] 指定した GUID 文字列をクリップボードへコピーします。
 * @param {string} id - コピー対象の GUID 文字列
 * @returns {void} なし
 * @note navigator.clipboard が利用可能な環境でのみ動作します
 */
const copyGuid = id => { navigator.clipboard?.writeText(id); };

/**
 * [copyValue] 指定した要素のテキストまたは入力値をクリップボードへコピーし通知メッセージを表示します。
 * @param {string} elId - コピー元要素の ID
 * @param {boolean} isTextarea - 対象要素が textarea など value を持つ要素かどうか
 * @param {string} msg - コピー完了後に表示するメッセージ
 * @returns {void} なし
 * @note elId および bs-copy-msg 要素が DOM 上に存在することを前提とします
 */
function copyValue(elId, isTextarea, msg) {
  const el = document.getElementById(elId);
  const text = isTextarea ? el.value : el.textContent;
  navigator.clipboard?.writeText(text || '');
  document.getElementById('bs-copy-msg').textContent = msg;
}

/**
 * [updateConnectionStatusBadge] 右上の Host / Engine 稼働状態バッジと表示色を即時更新します。
 * @param {boolean} hostConnected - 管理サーバー (Host) との接続が有効かどうか
 * @param {boolean} engineConnected - FTP/FTPS エンジン (Engine) が接続中かどうか
 * @returns {void} なし
 */
function updateConnectionStatusBadge(hostConnected, engineConnected) {
  const el = document.getElementById('status-health');
  if (!el) return;
  el.classList.remove('health-ok', 'health-warn', 'health-error');
  if (!hostConnected) {
    el.textContent = 'Host: Disconnected / Engine: Disconnected';
    el.classList.add('health-error');
  } else if (!engineConnected) {
    el.textContent = 'Host: Running / Engine: Disconnected';
    el.classList.add('health-warn');
  } else {
    el.textContent = 'Host: Running / Engine: Connected';
    el.classList.add('health-ok');
  }
}

/**
 * [applyDisconnectedUiBlock] サーバー通信断中のオーバーレイ表示および全操作UI（サイドバー・フォーム・ログアウト）のブロック状態を切り替えます。
 * @param {boolean} disconnected - 切断状態の場合は true
 * @returns {void} なし
 */
function applyDisconnectedUiBlock(disconnected) {
  const overlay = document.getElementById('server-disconnected-overlay');
  if (overlay) overlay.classList.toggle('hidden', !disconnected);
  const shellEl = document.querySelector('.shell');
  if (shellEl) {
    shellEl.inert = !!disconnected;
  }
  document.querySelectorAll('#sidebar button[data-scr]').forEach(b => {
    b.disabled = !!disconnected;
  });
  const logoutBtn = document.getElementById('btn-logout');
  if (logoutBtn) logoutBtn.disabled = !!disconnected;
  const mobileLogoutBtn = document.getElementById('mobile-logout-btn');
  if (mobileLogoutBtn) mobileLogoutBtn.disabled = !!disconnected;
  const mobileMenuBtn = document.getElementById('mobile-menu-btn');
  if (mobileMenuBtn) mobileMenuBtn.disabled = !!disconnected;
  if (disconnected && typeof closeMobileNav === 'function') {
    closeMobileNav();
  }
}

/**
 * [markServerDisconnected] 通信断を検知した際にステータス表示・操作ブロック・ダッシュボード更新停止・3秒間隔再接続ポーリングへ切り替えます。
 * @returns {void} なし
 */
function markServerDisconnected() {
  if (isManagementTlsSwitching || (acmeProgressLastStatus === 'Running' && pendingAcmeJobAppliesManagementTls)) {
    showManagementTlsReloadNotice();
    return;
  }
  const wasConnected = isServerConnected;
  isServerConnected = false;
  updateConnectionStatusBadge(false, false);
  applyDisconnectedUiBlock(true);
  toggleDashboardAuto();
  stopTrafficAuto();
  if (typeof stopDashboardTelemetryPolling === 'function') stopDashboardTelemetryPolling();
  if (wasConnected) {
    scheduleHealthCheck();
  }
}

/**
 * [handleServerReconnected] サーバー再接続成功時に切断ブロックを解除し、セッション有効性確認（/api/v1/auth/session）および画面復帰を行います。
 * @param {{isEngineConnected?: boolean, isInitialized?: boolean}} healthData - ヘルスチェック応答データ
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function handleServerReconnected(healthData) {
  isServerConnected = true;
  updateConnectionStatusBadge(true, !!healthData?.isEngineConnected);
  applyDisconnectedUiBlock(false);

  if (healthData && healthData.isInitialized === false) {
    accessToken = '';
    isInitialized = false;
    isAuthenticated = false;
    currentUsername = '';
    currentRole = 'Guest';
    updateHeaderUserStatus();
    updateSidebar();
    showScreen('SCR-002');
    scheduleHealthCheck();
    return;
  }

  isInitialized = true;
  if (isAuthenticated) {
    try {
      const headers = { 'X-Requested-With': 'JinraiFTPD' };
      if (accessToken) headers['Authorization'] = 'Bearer ' + accessToken;
      const res = await fetch('/api/v1/auth/session', { method: 'GET', credentials: 'same-origin', headers });
      if (res.ok) {
        const sess = await res.json();
        if (sess && sess.authenticated) {
          toggleDashboardAuto();
          if (currentActiveScreenId === 'SCR-010') {
            loadTrafficHistory();
          }
          toggleTrafficAuto();
          if (typeof startDashboardTelemetryPolling === 'function' && currentActiveScreenId === 'SCR-010') {
            startDashboardTelemetryPolling();
          }
          scheduleHealthCheck();
          return;
        }
      }
      if (res.status === 401) {
        handleSessionExpired('サーバーへ再接続しました。再度ログインしてください。');
        scheduleHealthCheck();
        return;
      }
    } catch {
      markServerDisconnected();
      return;
    }
  } else {
    updateSidebar();
    if (typeof resetMfaUiState === 'function') resetMfaUiState();
    showScreen('SCR-003');
    showLoginNotice('サーバーへ再接続しました。ログインしてください。');
    void refreshBootstrapPasskeyFlag();
  }

  scheduleHealthCheck();
}

/**
 * [runHealthCheck] 軽量ヘルスチェックエンドポイント（/api/v1/system/health）を呼び出し、サーバー接続状態と Engine 稼働状態を監視します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function runHealthCheck() {
  if (healthCheckInFlight) return;
  healthCheckInFlight = true;
  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), 4000);
  try {
    const res = await fetch('/api/v1/system/health', {
      method: 'GET',
      credentials: 'same-origin',
      cache: 'no-store',
      signal: controller.signal
    });
    clearTimeout(timeoutId);
    if (!res.ok || res.status === 502 || res.status === 503 || res.status === 504) {
      if (isManagementTlsSwitching || (acmeProgressLastStatus === 'Running' && pendingAcmeJobAppliesManagementTls)) {
        showManagementTlsReloadNotice();
        return;
      }
      markServerDisconnected();
      return;
    }
    const data = await res.json();
    updateGlobalMaintenanceBanner(!!data?.isMaintenanceMode, data?.maintenanceReason || '', !!data?.isShuttingDown);
    if (!isServerConnected) {
      await handleServerReconnected(data);
    } else if (!isManagementTlsSwitching) {
      updateConnectionStatusBadge(true, !!data?.isEngineConnected);
    }
  } catch {
    clearTimeout(timeoutId);
    if (isManagementTlsSwitching || (acmeProgressLastStatus === 'Running' && pendingAcmeJobAppliesManagementTls)) {
      showManagementTlsReloadNotice();
      return;
    }
    markServerDisconnected();
  } finally {
    healthCheckInFlight = false;
  }
}

/**
 * [retryHealthCheckNow] 切断バナー上の「今すぐ再試行」ボタン押下時に即時ヘルスチェックを実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function retryHealthCheckNow() {
  const msgEl = document.getElementById('disconnect-overlay-msg');
  if (msgEl) msgEl.textContent = 'サーバーへの再接続を確認しています...';
  await runHealthCheck();
  if (!isServerConnected && msgEl) {
    msgEl.textContent = 'サーバーとの接続が切断されました。再接続を待機しています...(3秒ごとに自動再試行)';
  }
}

/**
 * [scheduleHealthCheck] 接続状態およびタブ可視性に応じた間隔（通常5秒・切断中3秒・非表示15秒）で定期ヘルスチェックタイマーを設定します。
 * @returns {void} なし
 */
function scheduleHealthCheck() {
  if (healthTimer) { clearInterval(healthTimer); healthTimer = null; }
  const intervalMs = !isServerConnected ? 3000 : (document.hidden ? 15000 : 5000);
  healthTimer = setInterval(() => { runHealthCheck(); }, intervalMs);
}

/**
 * [api] 管理 API へ CSRF 対策ヘッダー付きで HTTP リクエストを送信し、JSON またはテキスト応答を返します。
 * @param {string} path - リクエスト先 API パス
 * @param {string} [method='GET'] - HTTP メソッド
 * @param {unknown} [body=null] - JSON シリアライズして送信するリクエストボディ
 * @param {{timeoutMs?: number, suppressDisconnectOnTimeout?: boolean}} [options={}] - タイムアウトおよび切断検知制御オプション
 * @returns {Promise<{ok: boolean, status: number, statusText: string, data: unknown, networkError?: boolean, timedOut?: boolean}>} レスポンス結果オブジェクト
 * @note ネットワーク断と HTTP 4xx/5xx 応答を明確に分離し、HTTP 502 等をサーバー切断と誤認しません。
 */
async function api(path, method = 'GET', body = null, options = {}) {
  const headers = { 'X-Requested-With': 'JinraiFTPD' };
  if (accessToken) headers['Authorization'] = 'Bearer ' + accessToken;
  if (body !== null) headers['Content-Type'] = 'application/json';

  const timeoutMs = Math.max(1000, Number(options?.timeoutMs) || 15000);
  const suppressDisconnectOnTimeout = !!options?.suppressDisconnectOnTimeout;
  const suppressDisconnect = !!options?.suppressDisconnect;
  const suppressAutoSessionExpired = !!options?.suppressAutoSessionExpired;
  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), timeoutMs);
  let res;
  try {
    res = await fetch(path, {
      method,
      credentials: 'same-origin',
      headers,
      body: body !== null ? JSON.stringify(body) : null,
      signal: controller.signal
    });
  } catch (err) {
    clearTimeout(timeoutId);
    if (err && err.name === 'AbortError') {
      if (!suppressDisconnectOnTimeout && !suppressDisconnect) {
        void runHealthCheck();
      }
      const timeoutMsg = suppressDisconnectOnTimeout
        ? 'ACME 検証処理がタイムアウトしました。サーバーは稼働中です。DNS の反映状態を確認して再試行してください。'
        : 'API リクエストがタイムアウトしました。しばらく待ってから再試行してください。';
      return {
        ok: false,
        status: 408,
        statusText: 'Request Timeout',
        data: { message: timeoutMsg, error: timeoutMsg },
        timedOut: true
      };
    }
    if (isManagementTlsSwitching || (acmeProgressLastStatus === 'Running' && pendingAcmeJobAppliesManagementTls)) {
      showManagementTlsReloadNotice();
      return {
        ok: false,
        status: 0,
        statusText: 'TlsChanged',
        data: { message: '管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。' },
        networkError: true,
        tlsChanged: true
      };
    }
    if (!suppressDisconnect) {
      markServerDisconnected();
    }
    return {
      ok: false,
      status: 0,
      statusText: 'Disconnected',
      data: { message: 'サーバーとの接続が切断されました。', error: 'サーバーとの接続が切断されました。' },
      networkError: true
    };
  }
  clearTimeout(timeoutId);

  const text = await res.text();
  let parsed;
  try { parsed = JSON.parse(text); }
  catch { parsed = text; }

  const isPublicAuthPath = path === '/api/v1/auth/login'
    || path === '/api/v1/auth/totp'
    || path === '/api/v1/auth/bootstrap'
    || path === '/api/v1/auth/logout'
    || path === '/api/v1/auth/session'
    || path.startsWith('/api/v1/auth/passkey/')
    || path.startsWith('/api/v1/auth/passkeys/login/')
    || path.startsWith('/api/v1/auth/pubkey/');
  if (res.status === 401 && isAuthenticated && !isPublicAuthPath && !suppressAutoSessionExpired) {
    handleSessionExpired('セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が発生した可能性があります。');
  }

  return { ok: res.ok, status: res.status, statusText: res.statusText, data: parsed };
}

/**
 * [extractApiError] API レスポンスからユーザー表示用のエラーメッセージを抽出します。
 * @param {{status?: number, statusText?: string, data?: unknown}} r - api() が返したレスポンスオブジェクト
 * @returns {string} 抽出されたエラーメッセージ
 * @note 構造化エラー（message/detail/error/errors/title）および文字列レスポンスに対応します
 */
function extractApiError(r) {
  const d = r?.data;
  if (d && typeof d === 'object') {
    if (typeof d.message === 'string' && d.message.trim()) return d.message.trim();
    if (typeof d.detail === 'string' && d.detail.trim()) return d.detail.trim();
    if (typeof d.error === 'string' && d.error.trim()) return d.error.trim();
    if (Array.isArray(d.errors) && d.errors.length > 0) return d.errors.join(' / ');
    if (d.errors && typeof d.errors === 'object') {
      const vals = Object.values(d.errors).flat().filter(Boolean);
      if (vals.length > 0) return vals.join(' / ');
    }
    if (typeof d.title === 'string' && d.title.trim()) return d.title.trim();
  }
  if (typeof d === 'string' && d.trim()) return d.trim();
  return `HTTP ${r?.status || 0} ${r?.statusText || 'Error'}`.trim();
}

/**
 * [extractApiErrorList] API レスポンスから箇条書き表示用のエラーメッセージ配列を抽出します。
 * @param {{status?: number, statusText?: string, data?: unknown}} r - api() が返したレスポンスオブジェクト
 * @returns {string[]} 重複除去済みのエラーメッセージ配列
 */
function extractApiErrorList(r) {
  const d = r?.data;
  if (d && typeof d === 'object') {
    if (Array.isArray(d.errors) && d.errors.length > 0) {
      const items = d.errors.map(x => String(x || '').trim()).filter(Boolean);
      if (items.length > 0) return Array.from(new Set(items));
    }
    if (d.errors && typeof d.errors === 'object') {
      const vals = Object.values(d.errors).flat().map(x => String(x || '').trim()).filter(Boolean);
      if (vals.length > 0) return Array.from(new Set(vals));
    }
  }
  const single = extractApiError(r);
  return single ? [single] : [];
}

let activeDisplayTimeZone = 'auto';

/**
 * [resolveEffectiveTimeZone] 現在の表示タイムゾーン設定を実 IANA タイムゾーン名へ解決します。
 * @param {string} [overrideTz] - 任意の一時指定タイムゾーン
 * @returns {string} 解決された IANA タイムゾーン文字列
 */
function resolveEffectiveTimeZone(overrideTz) {
  const tz = (overrideTz || activeDisplayTimeZone || 'auto').trim();
  if (!tz || tz.toLowerCase() === 'auto') {
    try {
      return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
    } catch {
      return 'UTC';
    }
  }
  if (tz.toUpperCase() === 'UTC') return 'UTC';
  return tz;
}

/**
 * [getDisplayTimeZoneLabel] 画面ラベル表示用に現在の表示タイムゾーン識別子（IANA 名または UTC）を返却します。
 * @param {string} [overrideTz] - 任意の一時指定タイムゾーン
 * @returns {string} 表示用タイムゾーンラベル
 */
function getDisplayTimeZoneLabel(overrideTz) {
  return resolveEffectiveTimeZone(overrideTz);
}

/**
 * [formatDisplayDateTime] ISO 8601 形式の UTC 日時文字列を現在の表示タイムゾーンで整形します。
 * @param {string|null|undefined} iso - 変換対象の ISO 8601 文字列
 * @param {'date'|'datetime'|'datetime-sec'|'time-sec'} [mode='datetime-sec'] - 出力粒度
 * @param {string} [overrideTz] - 任意のプレビュー用タイムゾーン指定
 * @returns {string} フォーマット済み日時文字列（無効時はモードに応じたフォールバック）
 */
function formatDisplayDateTime(iso, mode = 'datetime-sec', overrideTz) {
  const fallback = mode === 'time-sec' ? '--:--:--' : (mode === 'datetime-sec' ? '--/--/-- --:--:--' : 'never');
  if (!iso) return fallback;
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return fallback;
  const tz = resolveEffectiveTimeZone(overrideTz);
  try {
    const opts = {
      timeZone: tz,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour12: false,
      hourCycle: 'h23'
    };
    if (mode !== 'date') {
      opts.hour = '2-digit';
      opts.minute = '2-digit';
      if (mode === 'datetime-sec' || mode === 'time-sec') opts.second = '2-digit';
    }
    const parts = new Intl.DateTimeFormat('en-US', opts).formatToParts(d);
    const get = t => (parts.find(p => p.type === t) || {}).value || '00';
    const dateStr = `${get('year')}/${get('month')}/${get('day')}`;
    if (mode === 'date') return dateStr;
    const h = get('hour') === '24' ? '00' : get('hour');
    if (mode === 'time-sec') return `${h}:${get('minute')}:${get('second')}`;
    if (mode === 'datetime') return `${dateStr} ${h}:${get('minute')}`;
    return `${dateStr} ${h}:${get('minute')}:${get('second')}`;
  } catch {
    const p = n => String(n).padStart(2, '0');
    const dateStr = `${d.getFullYear()}/${p(d.getMonth() + 1)}/${p(d.getDate())}`;
    if (mode === 'date') return dateStr;
    if (mode === 'time-sec') return `${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
    if (mode === 'datetime') return `${dateStr} ${p(d.getHours())}:${p(d.getMinutes())}`;
    return `${dateStr} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
  }
}

/**
 * [updateDisplayTimeZonePreview] 設定画面のタイムゾーン選択に対応する現在時刻プレビューを更新します。
 * @returns {void} なし
 */
function updateDisplayTimeZonePreview() {
  const sel = document.getElementById('s-display-timezone');
  const prev = document.getElementById('s-display-timezone-preview');
  if (!sel || !prev) return;
  const val = sel.value || 'auto';
  const resolved = resolveEffectiveTimeZone(val);
  const nowFormatted = formatDisplayDateTime(new Date().toISOString(), 'datetime-sec', val);
  prev.textContent = val === 'auto'
    ? `プレビュー: ${nowFormatted} (ブラウザ自動: ${resolved})`
    : `プレビュー: ${nowFormatted} (${resolved})`;
}

/**
 * [applyDisplayTimeZoneSelection] 指定された表示タイムゾーン値を SCR-040 のセレクトボックスとグローバル状態へ反映します。
 * @param {string|null|undefined} tz - 設定から取得したタイムゾーン識別子
 * @returns {void} なし
 */
function applyDisplayTimeZoneSelection(tz) {
  const normalized = (tz && String(tz).trim()) ? String(tz).trim() : 'auto';
  activeDisplayTimeZone = normalized;
  const sel = document.getElementById('s-display-timezone');
  if (sel) {
    if (!Array.from(sel.options).some(o => o.value === normalized)) {
      const opt = document.createElement('option');
      opt.value = normalized;
      opt.textContent = normalized;
      sel.appendChild(opt);
    }
    sel.value = normalized;
  }
  updateDisplayTimeZonePreview();
}

/**
 * [loadDisplayTimeZonePreference] ログイン直後にサーバー設定から表示タイムゾーンを取得して UI フォーマッタへ反映します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadDisplayTimeZonePreference() {
  try {
    const r = await api('/api/v1/settings');
    if (r.ok && r.data && r.data.displayTimeZone) {
      applyDisplayTimeZoneSelection(r.data.displayTimeZone);
    }
  } catch {
    // Keep current activeDisplayTimeZone on failure
  }
}

/**
 * [refreshAllTimeDisplays] 表示タイムゾーン変更後に現在保持中の各画面の日時表示を即時再描画します。
 * @returns {void} なし
 */
function refreshAllTimeDisplays() {
  if (dashSnapshot) {
    renderDashboardLogs();
    renderDashboardInspector();
  }
  if (trafficHistoryData) {
    renderTrafficChart();
  }
  if (Array.isArray(cachedUsers) && cachedUsers.length > 0) {
    renderUsersTable();
  }
  if (Array.isArray(cachedAudits) && cachedAudits.length > 0) {
    renderAuditsView();
  }
  if (Array.isArray(cachedLogFiles) && cachedLogFiles.length > 0) {
    renderLogFilesTable();
  }
  if (Array.isArray(cachedQuotas) && cachedQuotas.length > 0) {
    renderQuotasTable();
  }
  if (lastTempGcResult) {
    renderTempGcResult();
  }
  if (cachedSystemInfo) {
    renderSystemInfoCard();
  }
  if (cachedCertOverview) {
    renderCertificatesView();
  }
  renderAcmeWizardTimestampIndicators();
  if (cachedBackupPreview) {
    renderBackupPreviewMetadata();
  }
  if (cachedAutoBackupSettings) {
    renderAutoBackupLastRun();
  }
  if (cachedBackupFileList) {
    renderBackupFilesTable();
  }
  if (Array.isArray(cachedIpBlocks)) {
    renderIpBlocksTable();
  }
  if (cachedMaintenanceStatus) {
    renderMaintenanceStatus();
  }
  const scr043 = document.getElementById('SCR-043');
  if (isAuthenticated && scr043 && !scr043.classList.contains('hidden')) {
    loadAudits(auditCurrentPage);
  }
}

/**
 * [formatLogTimestamp] ISO 8601 形式の日時文字列を現在設定の表示タイムゾーンで YYYY/MM/DD HH:MM:SS 形式へ整形します。
 * @param {string} iso - ISO 8601 形式のタイムスタンプ文字列
 * @returns {string} 整形された日時文字列（不正値の場合は '--/--/-- --:--:--'）
 * @note activeDisplayTimeZone の設定に従って変換します
 */
function formatLogTimestamp(iso) {
  return formatDisplayDateTime(iso, 'datetime-sec');
}

/**
 * [formatBytes] バイト数を KB / MB / GB / TB の単位付き文字列へ変換します。
 * @param {number|string} bytes - 変換対象のバイト数
 * @returns {string} 小数点以下 2 桁で整形されたサイズ表記
 * @note 特になし
 */
function formatBytes(bytes) {
  const b = Number(bytes || 0);
  if (b >= 1024 ** 4) return (b / (1024 ** 4)).toFixed(2) + ' TB';
  if (b >= 1024 ** 3) return (b / (1024 ** 3)).toFixed(2) + ' GB';
  if (b >= 1024 ** 2) return (b / (1024 ** 2)).toFixed(2) + ' MB';
  return (b / 1024).toFixed(2) + ' KB';
}

/**
 * [formatDateYmd] ISO 8601 形式の日時文字列を YYYY/MM/DD 形式へ整形します。
 * @param {string|null|undefined} iso - ISO 8601 形式の日時文字列
 * @returns {string} 整形された日付文字列（未設定または不正値の場合は 'never'）
 * @note 特になし
 */
function formatDateYmd(iso) {
  return formatDisplayDateTime(iso, 'date');
}

/**
 * [formatDateTimeYmdHm] ISO 8601 形式の日時文字列を現在設定の表示タイムゾーンで YYYY/MM/DD HH:MM 形式へ整形します。
 * @param {string|null|undefined} iso - ISO 8601 形式の日時文字列
 * @returns {string} 整形された日時文字列（未設定または不正値の場合は 'never'）
 * @note 特になし
 */
function formatDateTimeYmdHm(iso) {
  return formatDisplayDateTime(iso, 'datetime');
}

/**
 * [renderInlineErrorBox] 指定した要素に箇条書き形式のインラインエラーメッセージを表示または非表示にします。
 * @param {string} boxId - エラー表示枠の DOM 要素 ID
 * @param {string[]|string} errors - 表示するエラー一覧（空配列または空文字で非表示）
 * @returns {void} なし
 */
function renderInlineErrorBox(boxId, errors) {
  const box = document.getElementById(boxId);
  if (!box) return;
  const list = (Array.isArray(errors) ? errors : [errors])
    .map(x => String(x || '').trim().replace(/^[・•]\s*/, ''))
    .filter(Boolean);
  const unique = Array.from(new Set(list));
  if (unique.length === 0) {
    box.classList.add('hidden');
    box.innerHTML = '';
    return;
  }
  box.innerHTML = unique.map(e => `<div>・${esc(e)}</div>`).join('');
  box.classList.remove('hidden');
}

/**
 * [renderInlineFeedbackBox] 指定した要素に緑枠の成功通知バナーを表示または非表示にします。
 * @param {string} boxId - 通知表示枠の DOM 要素 ID
 * @param {string} message - 表示メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function renderInlineFeedbackBox(boxId, message) {
  const box = document.getElementById(boxId);
  if (!box) return;
  const text = String(message || '').trim();
  if (!text) {
    box.classList.add('hidden');
    box.textContent = '';
    return;
  }
  box.textContent = text;
  box.classList.remove('hidden');
}

/**
 * [formatStorageBytes] バイト数を TB / GB / MB / KB / B の読みやすい文字列へ整形します。
 * @param {number} bytes - 変換対象のバイト数
 * @param {boolean} [zeroAsUnlimited=false] - 0 以下を「無制限」として表記する場合は true
 * @returns {string} 整形された容量文字列
 */
function formatStorageBytes(bytes, zeroAsUnlimited = false) {
  const b = Number(bytes || 0);
  if (b <= 0) return zeroAsUnlimited ? '無制限' : '0 B';
  const TB = 1024 ** 4;
  const GB = 1024 ** 3;
  const MB = 1024 ** 2;
  const KB = 1024;
  if (b >= TB) return `${(b / TB).toFixed(2)} TB`;
  if (b >= GB) return `${(b / GB).toFixed(2)} GB`;
  if (b >= MB) return `${Number((b / MB).toFixed(2))} MB`;
  if (b >= KB) return `${Number((b / KB).toFixed(2))} KB`;
  return `${b} B`;
}

/**
 * [copyTextWithFeedback] 指定テキストをクリップボードへコピーします（Clipboard API 非対応時は execCommand フォールバック使用）。
 * @param {string} text - コピーする文字列
 * @returns {Promise<boolean>} コピーに成功した場合は true
 */
async function copyTextWithFeedback(text) {
  try {
    if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch {
    // Fallback below
  }
  try {
    const ta = document.createElement('textarea');
    ta.value = text;
    ta.style.position = 'fixed';
    ta.style.left = '-9999px';
    document.body.appendChild(ta);
    ta.select();
    const ok = document.execCommand('copy');
    document.body.removeChild(ta);
    return !!ok;
  } catch {
    return false;
  }
}

/**
 * [copyCliCommand] CLI 早見表のコマンド文字列をクリップボードへコピーして通知を表示します。
 * @param {string} cmd - コピーする CLI コマンド文字列
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyCliCommand(cmd) {
  const ok = await copyTextWithFeedback(cmd);
  const msgEl = document.getElementById('cli-copy-msg');
  if (msgEl) {
    msgEl.textContent = ok ? `コピーしました: ${cmd}` : 'コマンドのコピーに失敗しました。';
  }
}
