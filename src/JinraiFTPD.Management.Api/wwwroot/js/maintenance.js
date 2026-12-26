/**
 * @file maintenance.js
 * @description メンテナンスモード (ドレイン)・安全なサーバー再起動/停止・bootId 自動復帰ポーリング・システム環境情報
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-26
 */

let cachedMaintenanceStatus = null;

/**
 * [updateGlobalMaintenanceBanner] 管理画面上部のメンテナンスモード警告バナー表示を更新します。
 * @param {boolean} isMaintenance - メンテナンスモード稼働中か
 * @param {string} reason - メンテナンス理由
 * @param {boolean} isShuttingDown - グレースフル停止処理中か
 * @returns {void} なし
 */
let isServerRestartPolling = false;
let serverRestartPollTimer = null;
let serverRestartElapsedTimer = null;

function updateGlobalMaintenanceBanner(isMaintenance, reason, isShuttingDown, isRestarting = false) {
  const banner = document.getElementById('global-maintenance-banner');
  const textEl = document.getElementById('global-maintenance-banner-text');
  if (!banner || !textEl) return;

  const showBanner = Boolean(isAuthenticated) && (isMaintenance === true || isShuttingDown === true || isRestarting === true);
  if (!showBanner) {
    banner.classList.add('hidden');
    banner.hidden = true;
    textEl.textContent = '';
    return;
  }

  if (isRestarting) {
    banner.style.borderColor = '#f59e0b';
    banner.style.background = 'rgba(120,53,15,0.55)';
    banner.style.color = '#fde68a';
    textEl.textContent = reason
      ? `サーバー再起動処理中: 進行中の FTP 転送完了後に再起動します(理由: ${reason})`
      : 'サーバー再起動処理中: 進行中の FTP 転送完了後に構成を再読み込みして再起動します。';
  } else if (isShuttingDown) {
    banner.style.borderColor = '#ef4444';
    banner.style.background = 'rgba(127,29,29,0.55)';
    banner.style.color = '#fecaca';
    textEl.textContent = reason
      ? `サーバー停止処理中: 進行中の FTP 転送完了後に終了します(理由: ${reason})`
      : 'サーバー停止処理中: 進行中の FTP 転送完了後にサーバーを終了します。';
  } else {
    banner.style.borderColor = '#f59e0b';
    banner.style.background = 'rgba(120,53,15,0.45)';
    banner.style.color = '#fde68a';
    textEl.textContent = reason
      ? `メンテナンスモード稼働中: 新規 FTP 接続を停止しています(理由: ${reason})`
      : 'メンテナンスモード稼働中: 新規 FTP 接続を停止しています。';
  }
  banner.hidden = false;
  banner.classList.remove('hidden');
}

function stopServerRestartTimers() {
  if (serverRestartPollTimer) {
    clearTimeout(serverRestartPollTimer);
    serverRestartPollTimer = null;
  }
  if (serverRestartElapsedTimer) {
    clearInterval(serverRestartElapsedTimer);
    serverRestartElapsedTimer = null;
  }
  isServerRestartPolling = false;
}

function hideServerRestartOverlay() {
  const overlay = document.getElementById('server-restart-overlay');
  if (overlay) {
    overlay.classList.add('hidden');
    overlay.hidden = true;
  }
  document.getElementById('server-restart-reload-btn')?.classList.add('hidden');
  stopServerRestartTimers();
}

function resetMaintenanceUiOnLogout() {
  cachedMaintenanceStatus = null;
  dashSystemStatus = null;
  hideServerRestartOverlay();
  updateGlobalMaintenanceBanner(false, '', false, false);
  document.getElementById('dash-service-install-guide')?.classList.add('hidden');
  document.getElementById('dash-maintenance-card')?.classList.add('hidden');
  document.getElementById('maint-enable-confirm-box')?.classList.add('hidden');
  document.getElementById('maint-restart-confirm-box')?.classList.add('hidden');
  document.getElementById('maint-shutdown-confirm-box')?.classList.add('hidden');
  document.getElementById('maint-shutdown-notice')?.classList.add('hidden');
  document.getElementById('modules-restart-confirm-box')?.classList.add('hidden');
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
}

function renderMaintenanceStatus() {
  const card = document.getElementById('dash-maintenance-card');
  if (!card) return;
  if (currentRole !== 'SuperAdmin') {
    card.classList.add('hidden');
    return;
  }
  card.classList.remove('hidden');

  const d = cachedMaintenanceStatus;
  if (!d) return;

  updateGlobalMaintenanceBanner(!!d.isMaintenanceMode, d.reason || '', !!d.isShuttingDown, !!d.isRestarting);

  const badge = document.getElementById('maint-status-badge');
  const sessEl = document.getElementById('maint-active-sessions');
  const txEl = document.getElementById('maint-active-transfers');
  const safeEl = document.getElementById('maint-safe-shutdown');
  const enteredEl = document.getElementById('maint-entered-at');
  const btnEn = document.getElementById('btn-maint-enable');
  const btnDis = document.getElementById('btn-maint-disable');
  const btnRestart = document.getElementById('btn-maint-restart');
  const btnStop = document.getElementById('btn-maint-shutdown');
  const shutdownNotice = document.getElementById('maint-shutdown-notice');
  const lifecycleBusy = !!d.isShuttingDown || !!d.isRestarting || isServerRestartPolling;

  if (badge) {
    if (d.isRestarting) {
      badge.textContent = '再起動処理中';
      badge.style.borderColor = '#f59e0b';
      badge.style.color = '#fde68a';
      badge.style.background = 'rgba(120,53,15,0.55)';
    } else if (d.isShuttingDown) {
      badge.textContent = '停止処理中';
      badge.style.borderColor = '#ef4444';
      badge.style.color = '#fecaca';
      badge.style.background = 'rgba(127,29,29,0.45)';
    } else if (d.isMaintenanceMode) {
      badge.textContent = 'メンテナンス中';
      badge.style.borderColor = '#f59e0b';
      badge.style.color = '#fde68a';
      badge.style.background = 'rgba(120,53,15,0.45)';
    } else {
      badge.textContent = '通常稼働';
      badge.style.borderColor = '#10b981';
      badge.style.color = '#86efac';
      badge.style.background = 'rgba(6,78,59,0.35)';
    }
  }

  if (sessEl) sessEl.textContent = String(d.activeSessionCount ?? 0);
  if (txEl) txEl.textContent = String(d.activeTransferCount ?? 0);
  if (safeEl) {
    if (d.isRestarting) {
      safeEl.textContent = 'サーバー再起動処理中';
      safeEl.style.color = '#fde68a';
    } else if (d.isShuttingDown) {
      safeEl.textContent = 'サーバー停止処理中';
      safeEl.style.color = '#fecaca';
    } else if (d.canShutdownSafely) {
      safeEl.textContent = '安全に停止可能';
      safeEl.style.color = '#86efac';
    } else if ((d.activeTransferCount ?? 0) > 0) {
      safeEl.textContent = '転送完了待ち';
      safeEl.style.color = '#fde68a';
    } else {
      safeEl.textContent = '通常稼働中';
      safeEl.style.color = '#cbd5e1';
    }
  }
  if (enteredEl) {
    enteredEl.textContent = d.enteredAtUtc ? formatDisplayDateTime(d.enteredAtUtc, 'datetime-sec') : '-';
  }

  if (btnEn && btnDis) {
    btnEn.classList.toggle('hidden', !!d.isMaintenanceMode || lifecycleBusy);
    btnDis.classList.toggle('hidden', !d.isMaintenanceMode || lifecycleBusy);
  }
  if (btnRestart) {
    btnRestart.disabled = lifecycleBusy;
  }
  if (btnStop) {
    btnStop.disabled = lifecycleBusy;
  }
  if (shutdownNotice) {
    shutdownNotice.classList.toggle('hidden', !d.isShuttingDown);
  }
}

/**
 * [loadMaintenanceStatus] SuperAdmin 向けにサーバーのメンテナンス状態・ドレイン状況を取得します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadMaintenanceStatus() {
  if (!isAuthenticated || currentRole !== 'SuperAdmin') return;
  const r = await api('/api/v1/system/maintenance');
  if (!r.ok || !r.data) {
    renderInlineErrorBox('maint-error-box', extractApiErrorList(r));
    return;
  }
  cachedMaintenanceStatus = r.data;
  renderMaintenanceStatus();
}

/**
 * [requestEnableMaintenanceMode] メンテナンスモード有効化の確認ダイアログを開きます。
 * @returns {void} なし
 */
function requestEnableMaintenanceMode() {
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
  document.getElementById('maint-shutdown-confirm-box')?.classList.add('hidden');
  document.getElementById('maint-enable-confirm-box')?.classList.remove('hidden');
}

/**
 * [cancelEnableMaintenanceMode] メンテナンスモード有効化の確認ダイアログを閉じます。
 * @returns {void} なし
 */
function cancelEnableMaintenanceMode() {
  document.getElementById('maint-enable-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmEnableMaintenanceMode] メンテナンスモードを有効化する API を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmEnableMaintenanceMode() {
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
  const reason = (document.getElementById('maint-reason-input')?.value || '').trim();
  const btn = document.getElementById('btn-maint-enable-confirm');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/system/maintenance', 'POST', { enabled: true, reason: reason || null });
    document.getElementById('maint-enable-confirm-box')?.classList.add('hidden');
    if (!r.ok || !r.data) {
      renderInlineErrorBox('maint-error-box', extractApiErrorList(r));
      return;
    }
    cachedMaintenanceStatus = r.data;
    renderMaintenanceStatus();
    renderInlineFeedbackBox('maint-feedback-box', r.data.message || 'メンテナンスモードを有効にしました。');
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [disableMaintenanceMode] メンテナンスモードを解除する API を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function disableMaintenanceMode() {
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
  const btn = document.getElementById('btn-maint-disable');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/system/maintenance', 'POST', { enabled: false, reason: null });
    if (!r.ok || !r.data) {
      renderInlineErrorBox('maint-error-box', extractApiErrorList(r));
      return;
    }
    cachedMaintenanceStatus = r.data;
    renderMaintenanceStatus();
    renderInlineFeedbackBox('maint-feedback-box', r.data.message || 'メンテナンスモードを解除しました。');
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [requestGracefulShutdown] グレースフル停止の確認ダイアログを開きます。
 * @returns {void} なし
 */
function requestGracefulShutdown() {
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
  document.getElementById('maint-enable-confirm-box')?.classList.add('hidden');
  document.getElementById('maint-restart-confirm-box')?.classList.add('hidden');
  const timeoutVal = Number(document.getElementById('maint-shutdown-timeout')?.value ?? 60);
  if (!Number.isInteger(timeoutVal) || timeoutVal < 0 || timeoutVal > 600) {
    renderInlineErrorBox('maint-error-box', ['最大待機時間は 0〜600 秒の範囲で入力してください。']);
    return;
  }
  document.getElementById('maint-shutdown-confirm-box')?.classList.remove('hidden');
}

function requestGracefulRestart() {
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
  document.getElementById('maint-enable-confirm-box')?.classList.add('hidden');
  document.getElementById('maint-shutdown-confirm-box')?.classList.add('hidden');
  const timeoutVal = Number(document.getElementById('maint-shutdown-timeout')?.value ?? 60);
  if (!Number.isInteger(timeoutVal) || timeoutVal < 0 || timeoutVal > 600) {
    renderInlineErrorBox('maint-error-box', ['最大待機時間は 0〜600 秒の範囲で入力してください。']);
    return;
  }
  document.getElementById('maint-restart-confirm-box')?.classList.remove('hidden');
}

function cancelGracefulRestart() {
  document.getElementById('maint-restart-confirm-box')?.classList.add('hidden');
}

async function confirmGracefulRestart() {
  const maxWaitSeconds = Number(document.getElementById('maint-shutdown-timeout')?.value ?? 60);
  const reason = (document.getElementById('maint-reason-input')?.value || '').trim();
  document.getElementById('maint-restart-confirm-box')?.classList.add('hidden');
  await initiateServerRestart(maxWaitSeconds, reason || null, 'maint-error-box', 'maint-feedback-box');
}

function requestModulesRestartNow() {
  renderModuleInlineErrorBox(document.getElementById('modules-error-box'), []);
  if (currentRole !== 'SuperAdmin') return;
  document.getElementById('modules-restart-confirm-box')?.classList.remove('hidden');
}

function cancelModulesRestartNow() {
  document.getElementById('modules-restart-confirm-box')?.classList.add('hidden');
}

async function confirmModulesRestartNow() {
  document.getElementById('modules-restart-confirm-box')?.classList.add('hidden');
  await initiateServerRestart(60, 'モジュール設定変更の反映', 'modules-error-box', 'modules-feedback-box');
}

/**
 * [initiateServerRestart] POST /api/v1/maintenance/restart を送信し、bootId 変化検知による自動復帰ポーリングを行います。
 * @param {number} maxWaitSeconds - ドレイン最大待機秒数(0〜600)
 * @param {string|null} reason - 再起動理由(任意)
 * @param {string} errorBoxId - 失敗時のエラー表示要素 ID
 * @param {string} feedbackBoxId - 完了時のフィードバック表示要素 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function initiateServerRestart(maxWaitSeconds, reason, errorBoxId = 'maint-error-box', feedbackBoxId = 'maint-feedback-box') {
  if (isServerRestartPolling) return;

  const errEl = document.getElementById(errorBoxId);
  if (errorBoxId === 'modules-error-box') renderModuleInlineErrorBox(errEl, []);
  else renderInlineErrorBox(errorBoxId, []);

  let preRestartBootId = cachedMaintenanceStatus?.bootId || null;
  if (!preRestartBootId) {
    const pre = await api('/api/v1/system/maintenance', 'GET', null, {
      suppressDisconnect: true,
      suppressAutoSessionExpired: true
    });
    if (pre.ok && pre.data?.bootId) {
      preRestartBootId = String(pre.data.bootId);
    }
  }

  const r = await api('/api/v1/maintenance/restart', 'POST', {
    maxWaitSeconds,
    reason: reason || null
  });
  if (!r.ok || !r.data) {
    const errs = extractApiErrorList(r);
    if (errorBoxId === 'modules-error-box') renderModuleInlineErrorBox(errEl, errs);
    else renderInlineErrorBox(errorBoxId, errs);
    return;
  }

  if (r.data.bootId) {
    preRestartBootId = String(r.data.bootId);
  }
  if (r.data.status) {
    cachedMaintenanceStatus = r.data.status;
    renderMaintenanceStatus();
  }

  const overlay = document.getElementById('server-restart-overlay');
  const titleEl = document.getElementById('server-restart-overlay-title');
  const msgEl = document.getElementById('server-restart-overlay-msg');
  const elapsedEl = document.getElementById('server-restart-elapsed');
  const reloadBtn = document.getElementById('server-restart-reload-btn');

  isServerRestartPolling = true;
  const startedAtMs = Date.now();
  let sawDisconnect = false;

  if (titleEl) titleEl.textContent = 'サーバーを再起動しています...';
  if (msgEl) msgEl.textContent = '進行中の転送完了と再起動の完了を待機しています(自動復帰します)';
  if (elapsedEl) elapsedEl.textContent = '経過時間: 0 秒';
  if (reloadBtn) reloadBtn.classList.add('hidden');
  if (overlay) {
    overlay.hidden = false;
    overlay.classList.remove('hidden');
  }

  serverRestartElapsedTimer = setInterval(() => {
    const sec = Math.max(0, Math.floor((Date.now() - startedAtMs) / 1000));
    if (elapsedEl) elapsedEl.textContent = `経過時間: ${sec} 秒`;
  }, 1000);

  const pollOnce = async () => {
    if (!isServerRestartPolling) return;

    const elapsedMs = Date.now() - startedAtMs;
    if (elapsedMs >= 120000) {
      stopServerRestartTimers();
      if (titleEl) titleEl.textContent = '再起動確認タイムアウト';
      if (msgEl) msgEl.textContent = '再起動の完了確認がタイムアウトしました。ページを再読み込みして稼働状況を確認してください。';
      if (reloadBtn) reloadBtn.classList.remove('hidden');
      renderMaintenanceStatus();
      return;
    }

    const pr = await api('/api/v1/system/maintenance', 'GET', null, {
      timeoutMs: 4000,
      suppressDisconnect: true,
      suppressDisconnectOnTimeout: true,
      suppressAutoSessionExpired: true
    });

    if (!isServerRestartPolling) return;

    if (pr.status === 401) {
      hideServerRestartOverlay();
      renderMaintenanceStatus();
      handleSessionExpired('サーバーの再起動が完了しました。再度ログインしてください。');
      return;
    }

    if (pr.ok && pr.data) {
      const newBootId = pr.data.bootId ? String(pr.data.bootId) : null;
      const bootChanged = Boolean(preRestartBootId && newBootId && newBootId !== preRestartBootId);
      const recoveredAfterDisconnect = sawDisconnect && !pr.data.isRestarting && !pr.data.isShuttingDown;

      if (bootChanged || recoveredAfterDisconnect) {
        cachedMaintenanceStatus = pr.data;
        hideServerRestartOverlay();
        isServerConnected = true;
        updateConnectionStatusBadge(true, true);
        renderMaintenanceStatus();

        const doneMsg = 'サーバーの再起動が完了しました。';
        if (feedbackBoxId === 'modules-feedback-box') {
          await loadModules({ feedbackMessage: doneMsg });
        } else {
          renderInlineFeedbackBox(feedbackBoxId, doneMsg);
          if (currentActiveScreenId === 'SCR-045') {
            await loadModules({ feedbackMessage: doneMsg });
          }
        }
        if (typeof loadMaintenanceStatus === 'function') {
          await loadMaintenanceStatus();
        }
        if (currentActiveScreenId === 'SCR-010' && typeof loadDashboard === 'function') {
          void loadDashboard();
        }
        return;
      }
    } else if (pr.networkError || pr.timedOut || pr.status === 0 || pr.status === 408 || pr.status === 502 || pr.status === 503) {
      sawDisconnect = true;
    }

    serverRestartPollTimer = setTimeout(() => { void pollOnce(); }, 2000);
  };

  serverRestartPollTimer = setTimeout(() => { void pollOnce(); }, 2000);
}

/**
 * [cancelGracefulShutdown] グレースフル停止の確認ダイアログを閉じます。
 * @returns {void} なし
 */
function cancelGracefulShutdown() {
  document.getElementById('maint-shutdown-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmGracefulShutdown] グレースフル停止 API を実行し、終了に伴う切断案内バナーを表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmGracefulShutdown() {
  renderInlineErrorBox('maint-error-box', []);
  renderInlineFeedbackBox('maint-feedback-box', '');
  const timeoutSeconds = Number(document.getElementById('maint-shutdown-timeout')?.value ?? 60);
  const reason = (document.getElementById('maint-reason-input')?.value || '').trim();
  const btn = document.getElementById('btn-maint-shutdown-confirm');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/system/shutdown', 'POST', {
      timeoutSeconds,
      reason: reason || null
    });
    document.getElementById('maint-shutdown-confirm-box')?.classList.add('hidden');
    if (!r.ok || !r.data) {
      renderInlineErrorBox('maint-error-box', extractApiErrorList(r));
      return;
    }
    if (r.data.status) {
      cachedMaintenanceStatus = r.data.status;
    }
    renderMaintenanceStatus();
    document.getElementById('maint-shutdown-notice')?.classList.remove('hidden');
    renderInlineFeedbackBox('maint-feedback-box', '安全なサーバー停止を開始しました。進行中の転送完了後、サーバーを終了します。');
  } finally {
    if (btn) btn.disabled = false;
  }
}

let cachedSystemInfo = null;

const DEFAULT_ONLINE_DOCS_URL = 'https://momo-i.github.io/JinraiFTPD/';
const DEFAULT_GLOSSARY_URL = 'https://momo-i.github.io/JinraiFTPD/glossary/';
const DEFAULT_LOCAL_DOCS_URL = '/docs/index.html';
const DEFAULT_RELEASES_PAGE_URL = 'https://github.com/momo-i/JinraiFTPD/releases';
const ALLOWED_RELEASE_URL_PREFIX = 'https://github.com/momo-i/JinraiFTPD/';
const DEFAULT_DOCS_ARCHIVE_NAME = 'jinraiftpd-docs-vX.Y.Z.zip';

/**
 * [isSafeOnlineDocsUrl] オンラインマニュアル URL が許可された https スキームかつ安全な URL かを判定します。
 * @param {string} url 検証対象 URL
 * @returns {boolean} 安全な場合は true
 */
function isSafeOnlineDocsUrl(url) {
  if (typeof url !== 'string' || !url.trim()) return false;
  try {
    const parsed = new URL(url.trim());
    return parsed.protocol === 'https:' && parsed.hostname === 'momo-i.github.io';
  } catch {
    return false;
  }
}

/**
 * [openOnlineDocs] GitHub Pages のオンラインマニュアルを新しいタブで安全に開きます。
 * @returns {void} なし
 */
function openOnlineDocs() {
  const candidate = cachedSystemInfo?.onlineDocsUrl;
  const target = isSafeOnlineDocsUrl(candidate) ? candidate.trim() : DEFAULT_ONLINE_DOCS_URL;
  window.open(target, '_blank', 'noopener,noreferrer');
}

/**
 * [openGlossaryDocs] オンライン用語集を新しいタブで安全に開きます。
 * @returns {void} なし
 */
function openGlossaryDocs() {
  const candidate = cachedSystemInfo?.glossaryUrl;
  const target = isSafeOnlineDocsUrl(candidate) ? candidate.trim() : DEFAULT_GLOSSARY_URL;
  window.open(target, '_blank', 'noopener,noreferrer');
}

/**
 * [openLocalDocs] 検出済みの同一オリジン・ローカルマニュアルを新しいタブで開きます。
 * @returns {void} なし
 */
function openLocalDocs() {
  if (!cachedSystemInfo || !cachedSystemInfo.localDocsAvailable) return;
  const raw = typeof cachedSystemInfo.localDocsUrl === 'string' && cachedSystemInfo.localDocsUrl.startsWith('/docs/')
    ? cachedSystemInfo.localDocsUrl
    : DEFAULT_LOCAL_DOCS_URL;
  window.open(raw, '_blank', 'noopener,noreferrer');
}

/**
 * [isSafeReleasePageUrl] GitHub Releases URL が許可された公式リポジトリプレフィックスかつ https スキームかを検証します。
 * @param {string} url 検証対象 URL
 * @returns {boolean} 安全な場合は true
 */
function isSafeReleasePageUrl(url) {
  if (typeof url !== 'string' || !url.trim()) return false;
  const trimmed = url.trim();
  if (!trimmed.startsWith(ALLOWED_RELEASE_URL_PREFIX)) return false;
  try {
    const parsed = new URL(trimmed);
    return parsed.protocol === 'https:' && parsed.hostname === 'github.com';
  } catch {
    return false;
  }
}

/**
 * [openDocsReleasePage] 稼働バージョンに対応する GitHub Releases ページを新しいタブで安全に開きます。
 * @returns {void} なし
 */
function openDocsReleasePage() {
  const candidate = cachedSystemInfo?.releasePageUrl;
  const target = isSafeReleasePageUrl(candidate) ? candidate.trim() : DEFAULT_RELEASES_PAGE_URL;
  window.open(target, '_blank', 'noopener,noreferrer');
}

/**
 * [setDocsActionFeedback] ドキュメントカード内の操作通知メッセージを更新します。
 * @param {string} message 表示するメッセージ（空文字時は非表示）
 * @param {boolean} isError エラー表示とする場合は true
 * @returns {void} なし
 */
function setDocsActionFeedback(message, isError = false) {
  const el = document.getElementById('docs-action-feedback');
  if (!el) return;
  el.classList.remove('is-success', 'is-error');
  if (!message) {
    el.textContent = '';
    el.classList.add('hidden');
    return;
  }
  el.textContent = message;
  el.classList.add(isError ? 'is-error' : 'is-success');
  el.classList.remove('hidden');
}

/**
 * [copyDataDirectoryPath] サーバーのデータフォルダパスをクリップボードへコピーして結果を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyDataDirectoryPath() {
  const dataDir = cachedSystemInfo?.dataDirectory || '';
  if (!dataDir) {
    setDocsActionFeedback('データフォルダのパスを取得できませんでした。', true);
    return;
  }
  const ok = await copyTextWithFeedback(dataDir);
  if (ok) {
    setDocsActionFeedback('データフォルダのパスをコピーしました。', false);
  } else {
    setDocsActionFeedback('クリップボードへのコピーに失敗しました。ブラウザ権限をご確認ください。', true);
  }
}

/**
 * [loadSystemInfo] サーバーシステム・バージョン情報 API（GET /api/v1/system/info）を取得して SCR-050 カードを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadSystemInfo() {
  if (typeof clearUpdateFeedback === 'function') clearUpdateFeedback();
  const r = await api('/api/v1/system/info');
  if (!r.ok || !r.data) {
    const msgEl = document.getElementById('sysinfo-copy-msg');
    if (msgEl) {
      msgEl.textContent = extractApiError(r) || 'システム情報の取得に失敗しました。';
      msgEl.style.borderColor = '#ef4444';
      msgEl.style.background = 'rgba(127,29,29,0.28)';
      msgEl.style.color = '#fecaca';
      msgEl.classList.remove('hidden');
    }
    return;
  }
  cachedSystemInfo = r.data;
  renderSystemInfoCard();
  void loadUpdateStatus({ silent: true });
}

/**
 * [renderSystemInfoCard] 取得済みのシステム情報を現在設定の表示タイムゾーンを用いて SCR-050 カードへ反映します。
 * @returns {void} なし
 */
function renderSystemInfoCard() {
  const d = cachedSystemInfo;
  if (!d) return;
  document.getElementById('sysinfo-product').textContent = d.productName || 'JinraiFTPD';
  document.getElementById('sysinfo-host-ver').textContent = d.hostVersion || '-';
  document.getElementById('sysinfo-engine-ver').textContent = d.engineVersion || 'Unknown';
  document.getElementById('sysinfo-dotnet').textContent = d.dotnetRuntime || '-';
  document.getElementById('sysinfo-os').textContent = d.osDescription || '-';
  document.getElementById('sysinfo-data-dir').textContent = d.dataDirectory || '-';
  document.getElementById('sysinfo-started-at').textContent = d.serverStartedAtUtc
    ? formatDisplayDateTime(d.serverStartedAtUtc, 'datetime-sec')
    : '-';

  const localBtn = document.getElementById('btn-docs-local');
  const hintEl = document.getElementById('docs-local-hint');
  const missingActionsEl = document.getElementById('docs-missing-actions');
  const copyDataDirBtn = document.getElementById('btn-docs-copy-datadir');
  const isLocalAvailable = !!d.localDocsAvailable;
  setDocsActionFeedback('', false);
  if (localBtn) {
    localBtn.disabled = !isLocalAvailable;
  }
  if (missingActionsEl) {
    missingActionsEl.classList.toggle('hidden', isLocalAvailable);
  }
  if (copyDataDirBtn) {
    copyDataDirBtn.disabled = !d.dataDirectory;
  }
  if (hintEl) {
    if (isLocalAvailable) {
      hintEl.textContent = d.localDocsPath
        ? `ローカルマニュアルを検出しました: ${d.localDocsPath}`
        : 'ローカルマニュアルを利用できます。';
    } else {
      const archiveName = d.localDocsArchiveFileName || DEFAULT_DOCS_ARCHIVE_NAME;
      const installDir = d.localDocsInstallDirectory || d.dataDirectory || '<データディレクトリ>';
      hintEl.textContent = `ローカルマニュアルは未配置です。${archiveName} を ${installDir} へ展開してください。`;
    }
  }
}

/**
 * [buildEnvironmentInfoText] 不具合報告や調査用に整形された環境情報テキストを生成します。
 * @returns {string} 整形済み環境情報テキスト
 */
function buildEnvironmentInfoText() {
  const d = cachedSystemInfo || {};
  const started = d.serverStartedAtUtc
    ? formatDisplayDateTime(d.serverStartedAtUtc, 'datetime-sec')
    : '-';
  return [
    `Product       : ${d.productName || 'JinraiFTPD'} (Web UI)`,
    `Host Version  : ${d.hostVersion || '-'}`,
    `Rust Engine   : ${d.engineVersion || 'Unknown'}`,
    `.NET Runtime  : ${d.dotnetRuntime || '-'}`,
    `OS            : ${d.osDescription || '-'}`,
    `DataDir       : ${d.dataDirectory || '-'}`,
    `StartedAt     : ${started} (TimeZone: ${resolveEffectiveTimeZone()})`,
    `ManagementURL : ${window.location.origin}`
  ].join('\n');
}

/**
 * [copySystemEnvironmentInfo] 整形済みサーバー環境情報テキストをクリップボードへコピーして通知を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copySystemEnvironmentInfo() {
  if (!cachedSystemInfo) {
    await loadSystemInfo();
  }
  const msgEl = document.getElementById('sysinfo-copy-msg');
  const ok = await copyTextWithFeedback(buildEnvironmentInfoText());
  if (msgEl) {
    msgEl.textContent = ok
      ? '環境情報をクリップボードへコピーしました。'
      : 'クリップボードへのコピーに失敗しました。ブラウザ権限をご確認ください。';
    msgEl.style.borderColor = ok ? '#22c55e' : '#ef4444';
    msgEl.style.background = ok ? 'rgba(6,78,59,0.28)' : 'rgba(127,29,29,0.28)';
    msgEl.style.color = ok ? '#86efac' : '#fecaca';
    msgEl.classList.remove('hidden');
  }
}
