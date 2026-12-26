/**
 * @file update-notifications.js
 * @description アップデート確認状態・全画面ヘッダー更新バナー・スキップ/スヌーズ・定期キャッシュ同期・安全な Markdown リリースノート描画
 * @author momo-i
 * @created 2026-12-26
 * @updated 2026-12-26
 */

const UPDATE_ALLOWED_URL_PREFIX = 'https://github.com/momo-i/JinraiFTPD/';
const UPDATE_FALLBACK_RELEASES_URL = 'https://github.com/momo-i/JinraiFTPD/releases';
const UPDATE_STATUS_POLL_INTERVAL_MS = 15 * 60 * 1000;
const UPDATE_VISIBILITY_THROTTLE_MS = 60 * 1000;

let cachedUpdateStatus = null;
let updateCheckBusy = false;
let updateStatusPollTimer = null;
let lastUpdateVisibilityFetchAtMs = 0;

/**
 * [resolveSafeUpdateUrl] リリース URL が公式リポジトリ配下の HTTPS URL かを検証し、不正時は既定 Releases URL を返します。
 * @param {string|null|undefined} candidate - API 応答のリリース URL
 * @returns {string} 安全な HTTPS URL
 */
function resolveSafeUpdateUrl(candidate) {
  const raw = typeof candidate === 'string' ? candidate.trim() : '';
  if (!raw || !raw.startsWith(UPDATE_ALLOWED_URL_PREFIX)) {
    return UPDATE_FALLBACK_RELEASES_URL;
  }
  return raw;
}

/**
 * [isSafeMarkdownHttpsUrl] Markdown 内リンク URL がユーザー情報を含まない安全な https:// URL かを判定します。
 * @param {string|null|undefined} candidate - 検証対象 URL
 * @returns {string|null} 安全な正規化 URL、不正時は null
 */
function isSafeMarkdownHttpsUrl(candidate) {
  const raw = typeof candidate === 'string' ? candidate.trim() : '';
  if (!raw || !raw.toLowerCase().startsWith('https://')) {
    return null;
  }
  try {
    const parsed = new URL(raw);
    if (parsed.protocol !== 'https:' || !parsed.hostname || parsed.username || parsed.password) {
      return null;
    }
    return parsed.href;
  } catch {
    return null;
  }
}

/**
 * [appendSafeMarkdownInlines] 単一行テキストを **太字**・`code`・安全 HTTPS リンク・通常テキストへ分解し DOM へ追加します。
 * @param {HTMLElement} parentEl - 追加先要素
 * @param {string} text - 入力文字列
 * @returns {void} なし
 */
function appendSafeMarkdownInlines(parentEl, text) {
  const src = String(text || '');
  let plain = '';
  const flushPlain = () => {
    if (plain.length > 0) {
      parentEl.appendChild(document.createTextNode(plain));
      plain = '';
    }
  };

  let i = 0;
  while (i < src.length) {
    if (src[i] === '`') {
      const closeIdx = src.indexOf('`', i + 1);
      if (closeIdx > i + 1) {
        flushPlain();
        const codeEl = document.createElement('code');
        codeEl.className = 'md-code';
        codeEl.textContent = src.slice(i + 1, closeIdx);
        parentEl.appendChild(codeEl);
        i = closeIdx + 1;
        continue;
      }
    }

    if (src[i] === '*' && src[i + 1] === '*') {
      const closeIdx = src.indexOf('**', i + 2);
      if (closeIdx > i + 2) {
        flushPlain();
        const strongEl = document.createElement('strong');
        strongEl.textContent = src.slice(i + 2, closeIdx);
        parentEl.appendChild(strongEl);
        i = closeIdx + 2;
        continue;
      }
    }

    if (src[i] === '[') {
      const closeBracket = src.indexOf(']', i + 1);
      if (closeBracket > i + 1 && src[closeBracket + 1] === '(') {
        const closeParen = src.indexOf(')', closeBracket + 2);
        if (closeParen > closeBracket + 2) {
          const label = src.slice(i + 1, closeBracket);
          const urlCandidate = src.slice(closeBracket + 2, closeParen).trim();
          const safeUrl = isSafeMarkdownHttpsUrl(urlCandidate);
          flushPlain();
          if (safeUrl) {
            const linkEl = document.createElement('a');
            linkEl.className = 'md-link';
            linkEl.href = safeUrl;
            linkEl.target = '_blank';
            linkEl.rel = 'noopener noreferrer';
            linkEl.textContent = label;
            parentEl.appendChild(linkEl);
          } else {
            parentEl.appendChild(document.createTextNode(label));
          }
          i = closeParen + 1;
          continue;
        }
      }
    }

    if (src.slice(i, i + 8).toLowerCase() === 'https://') {
      let end = i + 8;
      while (end < src.length && !/[\s<>"'`)`]/.test(src[end])) {
        end++;
      }
      const rawUrl = src.slice(i, end).replace(/[.,;:!?。、]+$/, '');
      const safeUrl = rawUrl.length > 8 ? isSafeMarkdownHttpsUrl(rawUrl) : null;
      if (safeUrl) {
        flushPlain();
        const linkEl = document.createElement('a');
        linkEl.className = 'md-link';
        linkEl.href = safeUrl;
        linkEl.target = '_blank';
        linkEl.rel = 'noopener noreferrer';
        linkEl.textContent = rawUrl;
        parentEl.appendChild(linkEl);
        i += rawUrl.length;
        continue;
      }
    }

    plain += src[i];
    i++;
  }

  flushPlain();
}

/**
 * [renderSafeMarkdownReleaseNotes] リリースノート Markdown を DOM API と textContent のみで安全に描画します。
 * @param {HTMLElement} containerEl - 描画先コンテナ要素
 * @param {string} markdownText - リリースノート本文
 * @returns {boolean} 非空コンテンツを描画した場合は true
 */
function renderSafeMarkdownReleaseNotes(containerEl, markdownText) {
  if (!containerEl) return false;
  containerEl.replaceChildren();

  const raw = typeof markdownText === 'string'
    ? markdownText.replace(/\r\n/g, '\n').replace(/\r/g, '\n').trim()
    : '';
  if (!raw) {
    containerEl.classList.add('hidden');
    return false;
  }

  const lines = raw.split('\n');
  let paragraphLines = [];
  let listStack = [];

  const flushParagraph = () => {
    if (paragraphLines.length === 0) return;
    const p = document.createElement('p');
    p.className = 'md-p';
    appendSafeMarkdownInlines(p, paragraphLines.join(' '));
    containerEl.appendChild(p);
    paragraphLines = [];
  };

  const resetLists = () => {
    listStack = [];
  };

  const getOrCreateListAtLevel = (level) => {
    const safeLevel = Math.max(0, Math.min(3, level));
    while (listStack.length > safeLevel + 1) {
      listStack.pop();
    }
    while (listStack.length < safeLevel + 1) {
      const ul = document.createElement('ul');
      ul.className = 'md-ul';
      if (listStack.length === 0) {
        containerEl.appendChild(ul);
      } else {
        const parentUl = listStack[listStack.length - 1];
        let parentLi = parentUl.lastElementChild;
        if (!parentLi || parentLi.tagName !== 'LI') {
          parentLi = document.createElement('li');
          parentLi.className = 'md-li';
          parentUl.appendChild(parentLi);
        }
        parentLi.appendChild(ul);
      }
      listStack.push(ul);
    }
    return listStack[listStack.length - 1];
  };

  for (const rawLine of lines) {
    const trimmedEnd = rawLine.replace(/\s+$/, '');
    if (!trimmedEnd.trim()) {
      flushParagraph();
      resetLists();
      continue;
    }

    const headingMatch = trimmedEnd.trimStart().match(/^(#{1,4})\s+(.+)$/);
    if (headingMatch) {
      flushParagraph();
      resetLists();
      const level = headingMatch[1].length;
      const headingEl = document.createElement('div');
      headingEl.className = `md-heading md-h${level}`;
      appendSafeMarkdownInlines(headingEl, headingMatch[2].trim());
      containerEl.appendChild(headingEl);
      continue;
    }

    const bulletMatch = trimmedEnd.match(/^([ \t]*)[-*]\s+(.+)$/);
    if (bulletMatch) {
      flushParagraph();
      const indentRaw = bulletMatch[1].replace(/\t/g, '  ').length;
      const level = Math.floor(indentRaw / 2);
      const ul = getOrCreateListAtLevel(level);
      const li = document.createElement('li');
      li.className = 'md-li';
      appendSafeMarkdownInlines(li, bulletMatch[2].trim());
      ul.appendChild(li);
      continue;
    }

    resetLists();
    paragraphLines.push(trimmedEnd.trimStart());
  }

  flushParagraph();
  containerEl.classList.remove('hidden');
  return true;
}

/**
 * [shouldShowUpdateBanner] サーバー算出フラグ ShouldShowBanner を基準に通知表示可否を返します。
 * @param {object|null} status - アップデート確認状態 DTO
 * @returns {boolean} バナー・NEW バッジを表示すべき場合は true
 */
function shouldShowUpdateBanner(status) {
  if (!isAuthenticated || !status) return false;
  if (typeof status.shouldShowBanner === 'boolean') {
    return status.shouldShowBanner;
  }
  return status.updateAvailable === true && !status.isSkipped && !status.isSnoozed;
}

/**
 * [syncUpdateNavBadge] サイドバー「ヘルプ & バージョン情報」横の更新通知バッジ表示を同期します。
 * @param {object|null} status - アップデート確認状態 DTO
 * @returns {void} なし
 */
function syncUpdateNavBadge(status) {
  const badge = document.getElementById('nav-update-badge');
  if (!badge) return;
  badge.classList.toggle('hidden', !shouldShowUpdateBanner(status));
}

/**
 * [syncGlobalUpdateBanner] 全画面共通ヘッダーの更新通知バナー表示を同期します。
 * @param {object|null} status - アップデート確認状態 DTO
 * @returns {void} なし
 */
function syncGlobalUpdateBanner(status) {
  const banner = document.getElementById('global-update-banner');
  const textEl = document.getElementById('global-update-banner-text');
  if (!banner) return;
  const show = shouldShowUpdateBanner(status);
  banner.classList.toggle('hidden', !show);
  banner.hidden = !show;
  if (show && textEl) {
    textEl.textContent = status.latestVersion
      ? `新しいバージョン (v${status.latestVersion}) が利用可能です。`
      : '新しいバージョンが利用可能です。';
  }
}

/**
 * [showUpdateFeedback] アップデート確認カード内のフィードバック表示を XSS 安全（textContent のみ）に更新します。
 * @param {string} message - 表示メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showUpdateFeedback(message) {
  const boxEl = document.getElementById('update-feedback-box');
  const textEl = document.getElementById('update-feedback-text');
  if (!boxEl) return;
  const text = message || '';
  if (textEl) textEl.textContent = text;
  else boxEl.textContent = text;
  boxEl.classList.toggle('hidden', !text);
}

/**
 * [showUpdateError] アップデート確認カード内のエラー表示を XSS 安全（textContent のみ）に更新します。
 * @param {string} message - エラーメッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showUpdateError(message) {
  const boxEl = document.getElementById('update-error-box');
  const textEl = document.getElementById('update-error-text');
  if (!boxEl) return;
  const text = message || '';
  if (textEl) textEl.textContent = text;
  else boxEl.textContent = text;
  boxEl.classList.toggle('hidden', !text);
}

/**
 * [clearUpdateFeedback] アップデート確認カード内のフィードバック通知バナーをクリアして非表示にします。
 * @returns {void} なし
 */
function clearUpdateFeedback() {
  showUpdateFeedback('');
}

/**
 * [clearUpdateError] アップデート確認カード内のエラー通知バナーをクリアして非表示にします。
 * @returns {void} なし
 */
function clearUpdateError() {
  showUpdateError('');
}

/**
 * [clearUpdateNotices] アップデート確認カード内のフィードバック・エラー通知バナーをまとめてクリアします。
 * @returns {void} なし
 */
function clearUpdateNotices() {
  clearUpdateFeedback();
  clearUpdateError();
}

/**
 * [buildManualUpdateCheckMessage] 手動アップデート確認 API 応答から利用者向けメッセージを生成します。
 * @param {object} status - アップデート確認状態 DTO
 * @param {string|null} previousLastCheckedAtUtc - 確認実行前の最終確認日時（クールダウン／キャッシュ判定用）
 * @returns {string} 表示メッセージ
 */
function buildManualUpdateCheckMessage(status, previousLastCheckedAtUtc) {
  if (!status || !status.enabled || status.status === 'Disabled') {
    return 'アップデート確認は無効に設定されています。';
  }
  if (status.updateAvailable === true || status.status === 'UpdateAvailable') {
    return status.latestVersion
      ? `新しいバージョン (v${status.latestVersion}) が利用可能です。`
      : '新しいバージョンが利用可能です。';
  }
  const isCached = Boolean(
    previousLastCheckedAtUtc
    && status.lastCheckedAtUtc
    && status.lastCheckedAtUtc === previousLastCheckedAtUtc
  );
  return isCached
    ? '更新がありません。(キャッシュ済みの最新確認結果です)'
    : '更新がありません。';
}

/**
 * [renderUpdateStatusCard] 取得済みアップデート確認状態を SCR-050 カード・バナー・バッジへ XSS 安全に反映します。
 * @returns {void} なし
 */
function renderUpdateStatusCard() {
  const st = cachedUpdateStatus;
  syncUpdateNavBadge(st);
  syncGlobalUpdateBanner(st);
  if (!st) return;

  const curEl = document.getElementById('update-current-ver');
  const latestEl = document.getElementById('update-latest-ver');
  const badgeEl = document.getElementById('update-status-badge');
  const checkedEl = document.getElementById('update-last-checked');
  const pubEl = document.getElementById('update-published-at');
  const bannerEl = document.getElementById('update-available-banner');
  const relTitleEl = document.getElementById('update-release-title');
  const relLinkEl = document.getElementById('update-release-link');
  const relNotesEl = document.getElementById('update-release-notes');
  const suppressionBar = document.getElementById('update-suppression-bar');
  const suppressionText = document.getElementById('update-suppression-text');
  const enabledChk = document.getElementById('chk-update-enabled');
  const intervalSel = document.getElementById('sel-update-interval');
  const roNote = document.getElementById('update-settings-readonly-note');

  if (curEl) curEl.textContent = st.currentVersion ? `v${st.currentVersion}` : '-';
  if (latestEl) latestEl.textContent = st.latestVersion ? `v${st.latestVersion}` : '-';
  if (checkedEl) checkedEl.textContent = st.lastCheckedAtUtc ? formatDisplayDateTime(st.lastCheckedAtUtc, 'datetime-sec') : '-';
  if (pubEl) pubEl.textContent = st.publishedAtUtc ? formatDisplayDateTime(st.publishedAtUtc, 'datetime-sec') : '-';

  if (badgeEl) {
    badgeEl.className = 'health-badge';
    if (st.status === 'UpdateAvailable' || st.updateAvailable) {
      if (st.isSkipped) {
        badgeEl.textContent = 'スキップ中';
        badgeEl.classList.add('health-warn');
      } else if (st.isSnoozed) {
        badgeEl.textContent = 'スヌーズ中';
        badgeEl.classList.add('health-warn');
      } else {
        badgeEl.textContent = '新バージョンあり';
        badgeEl.classList.add('health-warn');
      }
    } else if (st.status === 'UpToDate') {
      badgeEl.textContent = '最新です';
      badgeEl.classList.add('health-ok');
    } else if (st.status === 'Disabled' || !st.enabled) {
      badgeEl.textContent = '無効';
      badgeEl.classList.add('health-warn');
    } else if (st.status === 'Error') {
      badgeEl.textContent = '確認エラー';
      badgeEl.classList.add('health-error');
    } else {
      badgeEl.textContent = '未確認';
      badgeEl.classList.add('health-warn');
    }
  }

  const isSuppressed = Boolean(st.isSkipped || st.isSnoozed);
  if (suppressionBar) {
    suppressionBar.classList.toggle('hidden', !isSuppressed);
    if (isSuppressed && suppressionText) {
      if (st.isSkipped) {
        const verLabel = st.skippedVersion || st.latestVersion || '-';
        suppressionText.textContent = `v${verLabel} をスキップ中です(さらに新しいバージョンが出ると再通知されます)`;
      } else if (st.isSnoozed) {
        const untilLabel = st.snoozedUntilUtc ? formatDisplayDateTime(st.snoozedUntilUtc, 'datetime') : '-';
        suppressionText.textContent = `${untilLabel} までスヌーズ中です(さらに新しいバージョンが出ると自動解除されます)`;
      }
    }
  }

  if (st.lastError) {
    showUpdateError(String(st.lastError));
  } else {
    showUpdateError('');
  }

  const hasUpdate = st.updateAvailable === true;
  if (bannerEl) bannerEl.classList.toggle('hidden', !hasUpdate);
  if (hasUpdate) {
    if (relTitleEl) {
      const titleSuffix = st.releaseName ? ` (${st.releaseName})` : (st.latestVersion ? ` (v${st.latestVersion})` : '');
      relTitleEl.textContent = `新しいバージョンが利用可能です。${titleSuffix}`;
    }
    if (relLinkEl) {
      relLinkEl.href = resolveSafeUpdateUrl(st.releaseUrl);
    }
    if (relNotesEl) {
      const notes = typeof st.releaseNotesSummary === 'string' ? st.releaseNotesSummary.trim() : '';
      renderSafeMarkdownReleaseNotes(relNotesEl, notes);
    }
  }

  const isSuperAdmin = currentRole === 'SuperAdmin';
  if (enabledChk) {
    enabledChk.checked = Boolean(st.enabled);
    enabledChk.disabled = !isSuperAdmin || updateCheckBusy;
  }
  if (intervalSel) {
    const val = String(st.checkIntervalHours || 24);
    if (Array.from(intervalSel.options).some(o => o.value === val)) {
      intervalSel.value = val;
    }
    intervalSel.disabled = !isSuperAdmin || updateCheckBusy;
  }
  if (roNote) {
    roNote.classList.toggle('hidden', isSuperAdmin);
  }
}

/**
 * [loadUpdateStatus] GET /api/v1/system/update-status を取得して SCR-050・ヘッダーバナー・サイドバーバッジを更新します。
 * @param {{ silent?: boolean }} [options] - サイレント読込オプション
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadUpdateStatus(options = {}) {
  if (!isAuthenticated) {
    cachedUpdateStatus = null;
    syncUpdateNavBadge(null);
    syncGlobalUpdateBanner(null);
    return;
  }
  lastUpdateVisibilityFetchAtMs = Date.now();
  try {
    const r = await api('/api/v1/system/update-status');
    if (!r.ok || !r.data) {
      if (!options.silent) {
        showUpdateError(extractApiError(r) || 'アップデート情報の取得に失敗しました。');
      }
      return;
    }
    cachedUpdateStatus = r.data;
    renderUpdateStatusCard();
  } catch (err) {
    if (!options.silent) {
      showUpdateError(err?.message || 'アップデート情報の取得に失敗しました。');
    }
  }
}

/**
 * [runManualUpdateCheck] 「今すぐ確認」ボタン押下時に POST /api/v1/system/update-check を呼び出します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function runManualUpdateCheck() {
  if (updateCheckBusy) return;
  updateCheckBusy = true;
  const btn = document.getElementById('btn-update-check-now');
  const prevCheckedAt = cachedUpdateStatus?.lastCheckedAtUtc || null;
  showUpdateFeedback('');
  showUpdateError('');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '確認中...';
  }
  try {
    const r = await api('/api/v1/system/update-check', 'POST');
    if (!r.ok || !r.data) {
      showUpdateError(extractApiError(r) || 'アップデート確認に失敗しました。');
      return;
    }
    cachedUpdateStatus = r.data;
    renderUpdateStatusCard();
    if (!r.data.lastError) {
      showUpdateFeedback(buildManualUpdateCheckMessage(r.data, prevCheckedAt));
    }
  } catch (err) {
    showUpdateError(err?.message || 'アップデート確認中に通信エラーが発生しました。');
  } finally {
    updateCheckBusy = false;
    if (btn) {
      btn.disabled = false;
      btn.textContent = '今すぐ確認';
    }
    renderUpdateStatusCard();
  }
}

/**
 * [saveUpdateCheckSettings] 自動アップデート確認 ON/OFF および確認間隔を PUT /api/v1/system/update-settings へ保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveUpdateCheckSettings() {
  if (updateCheckBusy || currentRole !== 'SuperAdmin') return;
  const enabledChk = document.getElementById('chk-update-enabled');
  const intervalSel = document.getElementById('sel-update-interval');
  const enabled = Boolean(enabledChk?.checked);
  const checkIntervalHours = Number(intervalSel?.value || 24);

  updateCheckBusy = true;
  showUpdateFeedback('');
  showUpdateError('');
  renderUpdateStatusCard();
  try {
    const r = await api('/api/v1/system/update-settings', 'PUT', {
      enabled,
      checkIntervalHours,
    });
    if (!r.ok || !r.data) {
      showUpdateError(extractApiError(r) || 'アップデート確認設定の保存に失敗しました。');
      return;
    }
    cachedUpdateStatus = r.data;
    showUpdateFeedback(
      enabled
        ? `定期アップデート確認を有効にしました。間隔: ${r.data.checkIntervalHours} 時間ごとです。`
        : '起動時・定期アップデート確認を無効にしました。');
  } catch (err) {
    showUpdateError(err?.message || 'アップデート確認設定の保存中に通信エラーが発生しました。');
  } finally {
    updateCheckBusy = false;
    renderUpdateStatusCard();
  }
}

/**
 * [saveUpdateNotificationPreference] スキップ／スヌーズ／解除設定を PUT /api/v1/system/update-notification-preference へ送信します。
 * @param {'skip'|'snooze'|'clear'} action - 操作種別
 * @param {{ snoozeDays?: number }} [options] - スヌーズ日数等
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveUpdateNotificationPreference(action, options = {}) {
  if (!isAuthenticated || updateCheckBusy) return;
  updateCheckBusy = true;
  showUpdateFeedback('');
  showUpdateError('');
  try {
    const body = { action };
    if (action !== 'clear' && cachedUpdateStatus?.latestVersion) {
      body.version = cachedUpdateStatus.latestVersion;
    }
    if (action === 'snooze') {
      body.snoozeDays = Number(options.snoozeDays || 3);
    }

    const r = await api('/api/v1/system/update-notification-preference', 'PUT', body);
    if (!r.ok || !r.data) {
      showUpdateError(extractApiError(r) || '通知抑制設定の更新に失敗しました。');
      return;
    }
    cachedUpdateStatus = r.data;
    renderUpdateStatusCard();
    if (action === 'skip') {
      showUpdateFeedback(`v${r.data.skippedVersion || r.data.latestVersion || '-'} の更新通知をスキップしました。`);
    } else if (action === 'snooze') {
      showUpdateFeedback(`${Number(options.snoozeDays || 3)} 日間、更新通知をスヌーズしました。`);
    } else {
      showUpdateFeedback('更新通知の抑制設定を解除しました。');
    }
  } catch (err) {
    showUpdateError(err?.message || '通知抑制設定の更新中に通信エラーが発生しました。');
  } finally {
    updateCheckBusy = false;
    renderUpdateStatusCard();
  }
}

/**
 * [startUpdateStatusPolling] ログイン中にバックエンドキャッシュを軽量取得する 15 分周期タイマーを開始します。
 * @returns {void} なし
 */
function startUpdateStatusPolling() {
  stopUpdateStatusPolling();
  if (!isAuthenticated) return;
  updateStatusPollTimer = setInterval(() => {
    if (!isAuthenticated || document.hidden) return;
    void loadUpdateStatus({ silent: true });
  }, UPDATE_STATUS_POLL_INTERVAL_MS);
}

/**
 * [stopUpdateStatusPolling] 定期アップデート状態同期タイマーを停止し、バナー状態を初期化します。
 * @returns {void} なし
 */
function stopUpdateStatusPolling() {
  if (updateStatusPollTimer) {
    clearInterval(updateStatusPollTimer);
    updateStatusPollTimer = null;
  }
}

/**
 * [handleUpdateVisibilityResume] タブ復帰時にスロットル（60 秒）付きでキャッシュ済み更新状態を再取得します。
 * @returns {void} なし
 */
function handleUpdateVisibilityResume() {
  if (!isAuthenticated || document.hidden) return;
  if (Date.now() - lastUpdateVisibilityFetchAtMs < UPDATE_VISIBILITY_THROTTLE_MS) return;
  void loadUpdateStatus({ silent: true });
}

/**
 * [initUpdateNotificationsUi] ヘッダー更新バナーおよび SCR-050 スキップ／スヌーズボタンへイベントを登録します。
 * @returns {void} なし
 */
function initUpdateNotificationsUi() {
  const detailsBtn = document.getElementById('btn-global-update-details');
  if (detailsBtn) {
    detailsBtn.addEventListener('click', () => {
      if (typeof showScreen === 'function') showScreen('SCR-050');
      if (typeof loadSystemInfo === 'function') void loadSystemInfo();
    });
  }

  const globalSnoozeBtn = document.getElementById('btn-global-update-snooze');
  if (globalSnoozeBtn) {
    globalSnoozeBtn.addEventListener('click', () => {
      const days = Number(document.getElementById('sel-global-update-snooze')?.value || 3);
      void saveUpdateNotificationPreference('snooze', { snoozeDays: days });
    });
  }

  const globalSkipBtn = document.getElementById('btn-global-update-skip');
  if (globalSkipBtn) {
    globalSkipBtn.addEventListener('click', () => {
      void saveUpdateNotificationPreference('skip');
    });
  }

  const helpSnoozeBtn = document.getElementById('btn-help-update-snooze');
  if (helpSnoozeBtn) {
    helpSnoozeBtn.addEventListener('click', () => {
      const days = Number(document.getElementById('sel-help-update-snooze')?.value || 3);
      void saveUpdateNotificationPreference('snooze', { snoozeDays: days });
    });
  }

  const helpSkipBtn = document.getElementById('btn-help-update-skip');
  if (helpSkipBtn) {
    helpSkipBtn.addEventListener('click', () => {
      void saveUpdateNotificationPreference('skip');
    });
  }

  const clearBtn = document.getElementById('btn-update-clear-suppression');
  if (clearBtn) {
    clearBtn.addEventListener('click', () => {
      void saveUpdateNotificationPreference('clear');
    });
  }
}
