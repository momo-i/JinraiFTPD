/**
 * @file certificates-file-browser.js
 * @description TLS 証明書ファイル監視パス選択用の拡張子フィルター付きサーバーファイルブラウザーモーダル UI
 * @author momo-i
 * @created 2026-12-30
 * @updated 2026-12-30
 */

const certFileBrowserState = {
  targetInputId: '',
  kind: 'cert',
  currentPath: null,
  parentPath: null,
  entries: [],
  selectedIndex: -1,
  isLoading: false,
};

/**
 * [cfbCreateEl] タグ名・クラス名・textContent から XSS 安全な DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} [className] - CSS クラス名
 * @param {string} [text] - 設定するテキスト内容
 * @returns {HTMLElement} 生成した DOM 要素
 */
function cfbCreateEl(tag, className, text) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text !== undefined && text !== null) el.textContent = text;
  return el;
}

/**
 * [formatCfbFileSize] バイト数を人間向けのファイルサイズ文字列へ変換します。
 * @param {number|null|undefined} bytes - バイト数
 * @returns {string} 整形済みサイズ文字列
 */
function formatCfbFileSize(bytes) {
  if (bytes === null || bytes === undefined || Number.isNaN(Number(bytes))) return '-';
  const num = Number(bytes);
  if (typeof formatStorageBytes === 'function') return formatStorageBytes(num, false);
  if (num < 1024) return `${num} B`;
  if (num < 1024 * 1024) return `${(num / 1024).toFixed(1)} KB`;
  return `${(num / (1024 * 1024)).toFixed(1)} MB`;
}

/**
 * [getCfbFilterBadgeText] 指定種別に応じた拡張子フィルター表示文字列を返します。
 * @param {string} kind - 'cert' または 'key'
 * @param {string[]} [allowedExtensions] - API が返却した拡張子配列（任意）
 * @returns {string} フィルター案内テキスト
 */
function getCfbFilterBadgeText(kind, allowedExtensions) {
  if (Array.isArray(allowedExtensions) && allowedExtensions.length > 0) {
    return `表示対象: ${allowedExtensions.join(' / ')} のみ`;
  }
  return kind === 'key'
    ? '表示対象: .key / .pem のみ'
    : '表示対象: .pem / .crt / .cer のみ';
}

/**
 * [showCfbError] モーダル内のインラインエラー表示枠を更新します。
 * @param {string|string[]} errors - エラーメッセージまたは配列（空で非表示）
 * @returns {void} なし
 */
function showCfbError(errors) {
  const box = document.getElementById('cfb-error-box');
  if (!box) return;
  box.replaceChildren();
  const list = (Array.isArray(errors) ? errors : [errors])
    .map(x => String(x || '').trim())
    .filter(Boolean);
  if (list.length === 0) {
    box.classList.add('hidden');
    return;
  }
  for (const msg of list) {
    box.appendChild(cfbCreateEl('div', '', list.length > 1 ? `・${msg}` : msg));
  }
  box.classList.remove('hidden');
}

/**
 * [applyCertFileBrowserRbacState] 最高管理者以外のロールでは「参照」ボタンを無効化します。
 * @returns {void} なし
 */
function applyCertFileBrowserRbacState() {
  const isSuper = currentRole === 'SuperAdmin';
  document.querySelectorAll('[data-cert-browse-target]').forEach(btn => {
    btn.disabled = !isSuper;
  });
}

/**
 * [updateCfbSelectionFooter] 選択中エントリに応じて下部選択表示と確定ボタン状態を更新します。
 * @returns {void} なし
 */
function updateCfbSelectionFooter() {
  const selEl = document.getElementById('cfb-selected-path');
  const selBtn = document.getElementById('btn-cfb-select');
  const entry = certFileBrowserState.entries[certFileBrowserState.selectedIndex] || null;
  const isFile = Boolean(entry && String(entry.kind || '').toLowerCase() === 'file');

  if (selEl) {
    selEl.textContent = isFile ? (entry.fullPath || entry.name || '(未選択)') : '(ファイルを選択してください)';
  }
  if (selBtn) {
    selBtn.disabled = !isFile;
  }
}

/**
 * [renderCertFileBrowserEntries] ルート・フォルダ・拡張子フィルター済みファイル一覧を textContent のみで描画します。
 * @returns {void} なし
 */
function renderCertFileBrowserEntries() {
  const listEl = document.getElementById('cfb-list');
  if (!listEl) return;
  listEl.replaceChildren();

  const entries = certFileBrowserState.entries || [];
  if (entries.length === 0) {
    const emptyMsg = certFileBrowserState.currentPath
      ? '表示対象のファイルまたはサブフォルダがありません。'
      : '利用可能なドライブ・ネットワーク共有が見つかりませんでした。';
    listEl.appendChild(cfbCreateEl('div', 'muted fb-loading-note', emptyMsg));
    updateCfbSelectionFooter();
    return;
  }

  entries.forEach((e, idx) => {
    const kind = String(e.kind || '');
    const isFile = kind === 'File';
    const isNetworkShare = kind === 'NetworkShare';
    const isDrive = kind === 'Drive';
    const fullPath = String(e.fullPath || '');
    const labelText = e.label || e.name || '';
    const isVirtualDrive = isNetworkShare && /^[A-Za-z]:\\/.test(fullPath);
    const isNetworkDrive = isDrive && labelText.includes('\\\\');

    const row = cfbCreateEl('div', idx === certFileBrowserState.selectedIndex ? 'fb-row cfb-row selected' : 'fb-row cfb-row');
    row.addEventListener('click', () => selectCertFileBrowserEntry(idx));
    row.addEventListener('dblclick', () => void openCertFileBrowserEntry(idx));

    const left = cfbCreateEl('div', 'fb-row-left');

    const badge = cfbCreateEl('span', 'fb-kind-badge', '');
    if (isVirtualDrive) {
      badge.className = 'fb-kind-badge fb-kind-vdrive';
      badge.textContent = '仮想ドライブ';
    } else if (isNetworkShare) {
      badge.className = 'fb-kind-badge fb-kind-smb';
      badge.textContent = 'SMB共有';
    } else if (isNetworkDrive) {
      badge.className = 'fb-kind-badge fb-kind-net';
      badge.textContent = 'ネットワーク';
    } else if (isDrive) {
      badge.className = 'fb-kind-badge fb-kind-drive';
      badge.textContent = 'ドライブ';
    } else if (isFile) {
      badge.className = 'fb-kind-badge cfb-kind-file';
      badge.textContent = 'ファイル';
    } else {
      badge.className = 'fb-kind-badge fb-kind-dir';
      badge.textContent = 'フォルダ';
    }
    left.appendChild(badge);

    left.appendChild(cfbCreateEl('strong', 'fb-row-name', labelText));

    if (isDrive || isNetworkShare) {
      left.appendChild(cfbCreateEl('span', 'muted fb-row-subpath', fullPath));
    } else if (isFile) {
      const sizeText = formatCfbFileSize(e.sizeBytes);
      const dtText = e.lastWriteTimeUtc && typeof formatDisplayDateTime === 'function'
        ? formatDisplayDateTime(e.lastWriteTimeUtc, 'datetime-sec')
        : (e.lastWriteTimeUtc || '-');
      left.appendChild(cfbCreateEl('span', 'muted cfb-file-meta', `${sizeText} / ${dtText}`));
    }

    row.appendChild(left);

    if (!isFile) {
      const openBtn = cfbCreateEl('button', 'small fb-row-open-btn', '開く ▸');
      openBtn.type = 'button';
      openBtn.addEventListener('click', (ev) => {
        ev.stopPropagation();
        void openCertFileBrowserEntry(idx);
      });
      row.appendChild(openBtn);
    }

    listEl.appendChild(row);
  });

  updateCfbSelectionFooter();
}

/**
 * [selectCertFileBrowserEntry] 指定インデックスのエントリを選択状態へ更新します。
 * @param {number} idx - entries 配列インデックス
 * @returns {void} なし
 */
function selectCertFileBrowserEntry(idx) {
  certFileBrowserState.selectedIndex = idx;
  renderCertFileBrowserEntries();
}

/**
 * [openCertFileBrowserEntry] フォルダ／ドライブなら下位へ移動し、ファイルなら選択確定します。
 * @param {number} idx - entries 配列インデックス
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function openCertFileBrowserEntry(idx) {
  const entry = certFileBrowserState.entries[idx];
  if (!entry) return;
  if (String(entry.kind || '') === 'File') {
    certFileBrowserState.selectedIndex = idx;
    confirmCertFileBrowserSelection();
    return;
  }
  await loadCertFileBrowserPath(entry.fullPath || null);
}

/**
 * [loadCertFileBrowserPath] 拡張子フィルター付きサーバーファイルブラウザー API から一覧を取得して描画します。
 * @param {string|null} path - 参照対象パス（null または空文字でルート一覧）
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadCertFileBrowserPath(path) {
  const listEl = document.getElementById('cfb-list');
  const currentEl = document.getElementById('cfb-current-path');
  const directEl = document.getElementById('cfb-direct-path-input');
  const upBtn = document.getElementById('btn-cfb-up');
  const badgeEl = document.getElementById('cfb-filter-badge');

  certFileBrowserState.isLoading = true;
  showCfbError([]);
  if (listEl) {
    listEl.replaceChildren();
    listEl.appendChild(cfbCreateEl('div', 'muted fb-loading-note', '読み込み中...'));
  }

  try {
    const params = new URLSearchParams();
    params.set('kind', certFileBrowserState.kind || 'cert');
    if (path) params.set('path', path);

    const r = await api(`/api/v1/certificates/browse-files?${params.toString()}`);
    if (!r.ok) {
      certFileBrowserState.entries = [];
      certFileBrowserState.selectedIndex = -1;
      showCfbError(extractApiErrorList(r));
      renderCertFileBrowserEntries();
      return;
    }

    const d = r.data || {};
    certFileBrowserState.currentPath = d.currentPath || null;
    certFileBrowserState.parentPath = d.parentPath || null;
    certFileBrowserState.entries = Array.isArray(d.entries) ? d.entries : [];
    certFileBrowserState.selectedIndex = -1;

    if (currentEl) currentEl.textContent = certFileBrowserState.currentPath || 'サーバーのドライブ一覧';
    if (directEl) directEl.value = certFileBrowserState.currentPath || '';
    if (upBtn) upBtn.disabled = !certFileBrowserState.currentPath;
    if (badgeEl) badgeEl.textContent = getCfbFilterBadgeText(d.filterKind || certFileBrowserState.kind, d.allowedExtensions);

    renderCertFileBrowserEntries();
  } finally {
    certFileBrowserState.isLoading = false;
  }
}

/**
 * [openCertFileBrowser] 指定入力欄と拡張子種別向けにサーバーファイル選択モーダルを開きます。
 * @param {string} targetInputId - 反映先のテキスト入力要素 ID
 * @param {string} kind - 'cert' または 'key'
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function openCertFileBrowser(targetInputId, kind) {
  if (currentRole !== 'SuperAdmin') return;
  certFileBrowserState.targetInputId = targetInputId;
  certFileBrowserState.kind = kind === 'key' ? 'key' : 'cert';
  certFileBrowserState.currentPath = null;
  certFileBrowserState.parentPath = null;
  certFileBrowserState.entries = [];
  certFileBrowserState.selectedIndex = -1;

  const badgeEl = document.getElementById('cfb-filter-badge');
  if (badgeEl) badgeEl.textContent = getCfbFilterBadgeText(certFileBrowserState.kind);
  const directEl = document.getElementById('cfb-direct-path-input');
  if (directEl) directEl.value = '';
  const upBtn = document.getElementById('btn-cfb-up');
  if (upBtn) upBtn.disabled = true;

  showCfbError([]);
  updateCfbSelectionFooter();
  document.getElementById('cert-file-browser-modal')?.classList.remove('hidden');
  await loadCertFileBrowserPath(null);
}

/**
 * [closeCertFileBrowser] サーバーファイル選択モーダルを閉じます。
 * @returns {void} なし
 */
function closeCertFileBrowser() {
  document.getElementById('cert-file-browser-modal')?.classList.add('hidden');
}

/**
 * [confirmCertFileBrowserSelection] 選択中のファイルパス（仮想ドライブ表記保持）を元入力欄へ反映して閉じます。
 * @returns {void} なし
 */
function confirmCertFileBrowserSelection() {
  const entry = certFileBrowserState.entries[certFileBrowserState.selectedIndex];
  if (!entry || String(entry.kind || '') !== 'File') return;
  const target = document.getElementById(certFileBrowserState.targetInputId);
  if (target) {
    target.value = entry.fullPath || '';
    target.dispatchEvent(new Event('input', { bubbles: true }));
  }
  closeCertFileBrowser();
}

/**
 * [navigateCertFileBrowserDirectPath] 直接入力欄のパスへ移動します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function navigateCertFileBrowserDirectPath() {
  const raw = (document.getElementById('cfb-direct-path-input')?.value || '').trim();
  await loadCertFileBrowserPath(raw || null);
}

/**
 * [bindCertFileBrowserUi] 証明書ファイル選択モーダルおよび 4 箇所の「参照」ボタンを結線します。
 * @returns {void} なし
 */
function bindCertFileBrowserUi() {
  document.querySelectorAll('[data-cert-browse-target]').forEach(btn => {
    if (btn.dataset.cfbBound === '1') return;
    btn.dataset.cfbBound = '1';
    btn.addEventListener('click', () => {
      const targetId = btn.dataset.certBrowseTarget || '';
      const kind = btn.dataset.certBrowseKind || 'cert';
      void openCertFileBrowser(targetId, kind);
    });
  });

  const bind = (id, eventName, handler) => {
    const el = document.getElementById(id);
    if (!el || el.dataset.cfbBound === '1') return;
    el.dataset.cfbBound = '1';
    el.addEventListener(eventName, handler);
  };

  bind('btn-cfb-close', 'click', closeCertFileBrowser);
  bind('btn-cfb-cancel', 'click', closeCertFileBrowser);
  bind('btn-cfb-select', 'click', confirmCertFileBrowserSelection);
  bind('btn-cfb-up', 'click', () => {
    if (!certFileBrowserState.currentPath) return;
    void loadCertFileBrowserPath(certFileBrowserState.parentPath || null);
  });
  bind('btn-cfb-refresh', 'click', () => {
    void loadCertFileBrowserPath(certFileBrowserState.currentPath || null);
  });
  bind('btn-cfb-go-path', 'click', () => void navigateCertFileBrowserDirectPath());
  bind('cfb-direct-path-input', 'keydown', (ev) => {
    if (ev.key === 'Enter') {
      ev.preventDefault();
      void navigateCertFileBrowserDirectPath();
    }
  });

  applyCertFileBrowserRbacState();
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', bindCertFileBrowserUi);
} else {
  bindCertFileBrowserUi();
}

