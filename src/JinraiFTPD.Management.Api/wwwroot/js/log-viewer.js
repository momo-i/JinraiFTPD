/**
 * @file log-viewer.js
 * @description SCR-043 の 2 タブ切替・ダッシュボード直行導線・ログファイル(.log / .gz)透過プレビューモーダル制御
 * @author momo-i
 * @created 2026-12-29
 * @updated 2026-12-29
 */

let currentScr043Tab = 'audit';
const logViewerState = {
  fileName: '',
  isCompressed: false,
  loading: false
};

/**
 * [switchScr043Tab] SCR-043(ログ管理 & 監査)のアクティブタブを切り替えます。
 * @param {'audit'|'files'} tabName - 切替先タブ識別子
 * @param {{ reload?: boolean }} [options] - 一覧の再読み込み有無
 * @returns {void} なし
 */
function switchScr043Tab(tabName, options = {}) {
  const normalized = tabName === 'files' ? 'files' : 'audit';
  currentScr043Tab = normalized;

  const auditBtn = document.getElementById('scr043-tab-btn-audit');
  const filesBtn = document.getElementById('scr043-tab-btn-files');
  const auditPanel = document.getElementById('scr043-tab-audit');
  const filesPanel = document.getElementById('scr043-tab-files');

  const isAudit = normalized === 'audit';
  if (auditBtn) {
    auditBtn.classList.toggle('active', isAudit);
    auditBtn.setAttribute('aria-selected', isAudit ? 'true' : 'false');
  }
  if (filesBtn) {
    filesBtn.classList.toggle('active', !isAudit);
    filesBtn.setAttribute('aria-selected', !isAudit ? 'true' : 'false');
  }
  if (auditPanel) {
    auditPanel.classList.toggle('hidden', !isAudit);
  }
  if (filesPanel) {
    filesPanel.classList.toggle('hidden', isAudit);
  }

  if (!isAudit && typeof loadLogFiles === 'function') {
    const shouldReload = Boolean(options.reload) || !Array.isArray(cachedLogFiles) || cachedLogFiles.length === 0;
    if (shouldReload) {
      void loadLogFiles();
    }
  }
}

/**
 * [openSystemAccessLogsFromDashboard] ダッシュボードから SCR-043 の「システム / アクセスログ」タブへ直接遷移して一覧を再読み込みします。
 * @returns {void} なし
 */
function openSystemAccessLogsFromDashboard() {
  if (typeof showScreen === 'function') {
    showScreen('SCR-043');
  }
  switchScr043Tab('files', { reload: true });
}

/**
 * [setLogViewerFeedback] ログビューアモーダル内の通知メッセージを表示またはクリアします。
 * @param {string} message - 表示するメッセージ(空文字で非表示)
 * @returns {void} なし
 */
function setLogViewerFeedback(message) {
  const el = document.getElementById('log-viewer-feedback');
  if (!el) return;
  el.textContent = message || '';
  el.classList.toggle('hidden', !message);
}

/**
 * [setLogViewerTruncatedNote] 打ち切り・一部表示の注記バナーを表示またはクリアします。
 * @param {string} message - 表示する注記文(空文字で非表示)
 * @returns {void} なし
 */
function setLogViewerTruncatedNote(message) {
  const el = document.getElementById('log-viewer-truncated-note');
  if (!el) return;
  el.textContent = message || '';
  el.classList.toggle('hidden', !message);
}

/**
 * [openLogFileViewer] 指定したログファイルの透過プレビューモーダルを開き、内容を取得して表示します。
 * @param {string} fileName - 表示対象のログファイル名(.log / .gz)
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function openLogFileViewer(fileName) {
  const modal = document.getElementById('log-viewer-modal');
  if (!modal || !fileName) return;

  logViewerState.fileName = String(fileName);
  logViewerState.isCompressed = logViewerState.fileName.toLowerCase().endsWith('.gz');

  const titleEl = document.getElementById('log-viewer-modal-title');
  if (titleEl) titleEl.textContent = logViewerState.fileName;

  const gzBadge = document.getElementById('log-viewer-gz-badge');
  if (gzBadge) gzBadge.classList.toggle('hidden', !logViewerState.isCompressed);

  const queryInput = document.getElementById('log-viewer-query-input');
  if (queryInput) queryInput.value = '';

  const contentEl = document.getElementById('log-viewer-content');
  if (contentEl) contentEl.textContent = '読み込み中です...';

  const metaEl = document.getElementById('log-viewer-meta');
  if (metaEl) metaEl.textContent = '';

  renderInlineErrorBox('log-viewer-error', []);
  setLogViewerFeedback('');
  setLogViewerTruncatedNote('');

  modal.classList.remove('hidden');
  await loadLogViewerContent();
}

/**
 * [closeLogFileViewer] ログファイル透過プレビューモーダルを閉じて一時メッセージをクリアします。
 * @returns {void} なし
 */
function closeLogFileViewer() {
  const modal = document.getElementById('log-viewer-modal');
  if (modal) {
    modal.classList.add('hidden');
  }
  logViewerState.fileName = '';
  logViewerState.isCompressed = false;
  logViewerState.loading = false;
  renderInlineErrorBox('log-viewer-error', []);
  setLogViewerFeedback('');
  setLogViewerTruncatedNote('');
}

/**
 * [loadLogViewerContent] 現在の条件(末尾行数・キーワード)でログ内容 API を呼び出し、モーダル表示を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadLogViewerContent() {
  if (!logViewerState.fileName || logViewerState.loading) return;

  const tailSelect = document.getElementById('log-viewer-tail-select');
  const queryInput = document.getElementById('log-viewer-query-input');
  const reloadBtn = document.getElementById('btn-log-viewer-reload');
  const searchBtn = document.getElementById('btn-log-viewer-search');
  const contentEl = document.getElementById('log-viewer-content');
  const metaEl = document.getElementById('log-viewer-meta');
  const gzBadge = document.getElementById('log-viewer-gz-badge');

  const tailLines = Number(tailSelect?.value || 500);
  const query = String(queryInput?.value || '').trim();
  const params = new URLSearchParams({ tailLines: String(Number.isFinite(tailLines) ? tailLines : 500) });
  if (query.length > 0) {
    params.set('query', query);
  }

  logViewerState.loading = true;
  if (reloadBtn) reloadBtn.disabled = true;
  if (searchBtn) searchBtn.disabled = true;
  renderInlineErrorBox('log-viewer-error', []);
  setLogViewerFeedback('');
  setLogViewerTruncatedNote('');
  if (contentEl) contentEl.textContent = '読み込み中です...';

  try {
    const r = await api(`/api/v1/logs/files/${encodeURIComponent(logViewerState.fileName)}/content?${params.toString()}`);
    if (!r.ok || !r.data) {
      if (contentEl) contentEl.textContent = '';
      if (metaEl) metaEl.textContent = '';
      renderInlineErrorBox('log-viewer-error', extractApiErrorList(r));
      return;
    }

    const d = r.data;
    logViewerState.isCompressed = Boolean(d.isCompressed);
    if (gzBadge) gzBadge.classList.toggle('hidden', !logViewerState.isCompressed);

    const modifiedStr = d.lastModifiedAtUtc ? formatDisplayDateTime(d.lastModifiedAtUtc, 'datetime-sec') : '-';
    const sizeStr = typeof formatBytes === 'function' ? formatBytes(d.fileSizeBytes ?? 0) : `${d.fileSizeBytes ?? 0} B`;
    const returnedCount = Number(d.returnedLineCount ?? 0);
    const matchedCount = Number(d.totalMatchedLineCount ?? 0);
    if (metaEl) {
      metaEl.textContent = `サイズ: ${sizeStr} / 最終更新: ${modifiedStr} / 表示: ${returnedCount} 行 (一致: ${matchedCount} 行)`;
    }

    const lines = Array.isArray(d.lines) ? d.lines : [];
    if (contentEl) {
      if (lines.length === 0) {
        contentEl.textContent = query.length > 0
          ? '検索条件に一致するログ行はありません。'
          : '表示対象のログ行はありません。';
      } else {
        contentEl.textContent = lines.join('\n');
        contentEl.scrollTop = contentEl.scrollHeight;
      }
    }

    if (d.truncated) {
      setLogViewerTruncatedNote('ファイルサイズがプレビュー上限 (32 MB) を超えたため途中で打ち切りました。全文はダウンロードして確認してください。');
    } else if (matchedCount > returnedCount) {
      setLogViewerTruncatedNote(`一致した全 ${matchedCount} 行のうち末尾 ${returnedCount} 行を表示しています。全文はダウンロードして確認できます。`);
    }
  } finally {
    logViewerState.loading = false;
    if (reloadBtn) reloadBtn.disabled = false;
    if (searchBtn) searchBtn.disabled = false;
  }
}

/**
 * [copyLogViewerContent] 現在表示中のログ内容をクリップボードへコピーします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyLogViewerContent() {
  const contentEl = document.getElementById('log-viewer-content');
  const text = contentEl ? String(contentEl.textContent || '') : '';
  if (!text) return;

  renderInlineErrorBox('log-viewer-error', []);
  try {
    if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
      await navigator.clipboard.writeText(text);
    } else {
      const ta = document.createElement('textarea');
      ta.value = text;
      ta.className = 'cluster-offscreen-copy';
      document.body.appendChild(ta);
      ta.select();
      document.execCommand('copy');
      document.body.removeChild(ta);
    }
    setLogViewerFeedback('表示中のログ内容をクリップボードへコピーしました。');
  } catch {
    renderInlineErrorBox('log-viewer-error', ['クリップボードへのコピーに失敗しました。ブラウザの権限設定を確認してください。']);
  }
}

/**
 * [applyLogViewerWrapState] 折り返し切替チェックボックスの状態をログ表示領域へ反映します。
 * @returns {void} なし
 */
function applyLogViewerWrapState() {
  const wrapCheck = document.getElementById('log-viewer-wrap-check');
  const contentEl = document.getElementById('log-viewer-content');
  if (!contentEl) return;
  contentEl.classList.toggle('wrap-enabled', Boolean(wrapCheck?.checked));
}

/**
 * [initLogViewerUi] SCR-043 のタブ切替・ダッシュボード導線・ログビューアモーダルのイベントを登録します。
 * @returns {void} なし
 */
function initLogViewerUi() {
  const auditTabBtn = document.getElementById('scr043-tab-btn-audit');
  if (auditTabBtn) {
    auditTabBtn.addEventListener('click', () => switchScr043Tab('audit'));
  }

  const filesTabBtn = document.getElementById('scr043-tab-btn-files');
  if (filesTabBtn) {
    filesTabBtn.addEventListener('click', () => switchScr043Tab('files'));
  }

  const dashOpenBtn = document.getElementById('btn-dash-open-log-files');
  if (dashOpenBtn) {
    dashOpenBtn.addEventListener('click', () => openSystemAccessLogsFromDashboard());
  }

  const tailSelect = document.getElementById('log-viewer-tail-select');
  if (tailSelect) {
    tailSelect.addEventListener('change', () => {
      void loadLogViewerContent();
    });
  }

  const searchBtn = document.getElementById('btn-log-viewer-search');
  if (searchBtn) {
    searchBtn.addEventListener('click', () => {
      void loadLogViewerContent();
    });
  }

  const queryInput = document.getElementById('log-viewer-query-input');
  if (queryInput) {
    queryInput.addEventListener('keydown', ev => {
      if (ev.key === 'Enter') {
        ev.preventDefault();
        void loadLogViewerContent();
      }
    });
  }

  const reloadBtn = document.getElementById('btn-log-viewer-reload');
  if (reloadBtn) {
    reloadBtn.addEventListener('click', () => {
      void loadLogViewerContent();
    });
  }

  const wrapCheck = document.getElementById('log-viewer-wrap-check');
  if (wrapCheck) {
    wrapCheck.addEventListener('change', applyLogViewerWrapState);
  }

  const copyBtn = document.getElementById('btn-log-viewer-copy');
  if (copyBtn) {
    copyBtn.addEventListener('click', () => {
      void copyLogViewerContent();
    });
  }

  const closeBtn = document.getElementById('btn-log-viewer-close');
  if (closeBtn) {
    closeBtn.addEventListener('click', closeLogFileViewer);
  }

  const closeTopBtn = document.getElementById('btn-log-viewer-close-top');
  if (closeTopBtn) {
    closeTopBtn.addEventListener('click', closeLogFileViewer);
  }

  const modal = document.getElementById('log-viewer-modal');
  if (modal) {
    modal.addEventListener('click', ev => {
      if (ev.target === modal) {
        closeLogFileViewer();
      }
    });
  }

  document.addEventListener('keydown', ev => {
    if (ev.key === 'Escape' && modal && !modal.classList.contains('hidden')) {
      closeLogFileViewer();
    }
  });

  applyLogViewerWrapState();
}

initLogViewerUi();

