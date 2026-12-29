/**
 * @file smb-shares.js
 * @description SCR-032 Windows サービス向け SMB/UNC ネットワーク共有管理 UI（一覧・登録・編集・接続テスト・接続/切断・インライン確認削除）
 * @author momo-i
 * @created 2026-12-30
 * @updated 2026-12-30
 */

let cachedSmbShares = [];
let editingSmbShareId = '';
let pendingDeleteSmbShare = null;
let smbSharesBusy = false;
let smbPlatformSupported = true;
let smbEditingHasPassword = false;

/**
 * [smbCreateEl] タグ名・クラス名・textContent から XSS 安全な DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} [className] - CSS クラス名
 * @param {string} [text] - 設定するテキスト内容
 * @returns {HTMLElement} 生成した DOM 要素
 */
function smbCreateEl(tag, className, text) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text !== undefined && text !== null) el.textContent = text;
  return el;
}

/**
 * [showSmbFeedback] ネットワーク共有カード上部の成功通知バナーを表示または非表示にします。
 * @param {string} message - 表示メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showSmbFeedback(message) {
  const el = document.getElementById('smb-feedback-box');
  if (!el) return;
  el.textContent = message || '';
  el.classList.toggle('hidden', !message);
}

/**
 * [showSmbError] ネットワーク共有カード上部のエラー通知バナーを表示または非表示にします。
 * @param {string|string[]} errors - エラーメッセージまたは配列（空で非表示）
 * @returns {void} なし
 */
function showSmbError(errors) {
  const box = document.getElementById('smb-error-box');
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
    box.appendChild(smbCreateEl('div', '', list.length > 1 ? `・${msg}` : msg));
  }
  box.classList.remove('hidden');
}

/**
 * [showSmbTestResult] 接続テスト結果枠に成功または失敗メッセージをインライン表示します。
 * @param {boolean|null} succeeded - true: 成功 / false: 失敗 / null: 非表示
 * @param {string} [message] - 表示メッセージ
 * @param {number|null} [win32ErrorCode] - Win32 エラーコード（失敗時・任意）
 * @returns {void} なし
 */
function showSmbTestResult(succeeded, message, win32ErrorCode) {
  const box = document.getElementById('smb-test-result');
  if (!box) return;
  box.classList.remove('smb-test-ok', 'smb-test-ng');
  if (succeeded === null) {
    box.textContent = '';
    box.classList.add('hidden');
    return;
  }
  const codeSuffix = (!succeeded && win32ErrorCode !== null && win32ErrorCode !== undefined)
    ? ` (Win32 エラーコード: ${win32ErrorCode})`
    : '';
  box.textContent = `${message || (succeeded ? '接続テストに成功しました。' : '接続テストに失敗しました。')}${codeSuffix}`;
  box.classList.add(succeeded ? 'smb-test-ok' : 'smb-test-ng');
  box.classList.remove('hidden');
}

/**
 * [applySmbRbacState] 現在のロールと処理中フラグに応じて入力欄・ボタン・閲覧専用バナーを制御します。
 * @returns {void} なし
 */
function applySmbRbacState() {
  const isSuper = currentRole === 'SuperAdmin';
  const readonlyNotice = document.getElementById('smb-readonly-notice');
  if (readonlyNotice) readonlyNotice.classList.toggle('hidden', isSuper);

  const platformNote = document.getElementById('smb-platform-note');
  if (platformNote) platformNote.classList.toggle('hidden', smbPlatformSupported);

  const canEdit = isSuper && !smbSharesBusy;
  const clearChk = document.getElementById('smb-clear-password');
  const clearingPassword = Boolean(clearChk && clearChk.checked && editingSmbShareId);

  const disableIds = [
    'smb-display-name',
    'smb-unc-path',
    'smb-username',
    'smb-clear-password',
    'smb-enabled',
    'smb-auto-connect',
    'smb-connect-now',
    'btn-smb-test',
    'btn-smb-save',
    'btn-smb-cancel-edit',
    'btn-smb-confirm-delete',
  ];
  for (const id of disableIds) {
    const el = document.getElementById(id);
    if (el) el.disabled = !canEdit;
  }

  const pwEl = document.getElementById('smb-password');
  if (pwEl) pwEl.disabled = !canEdit || clearingPassword;

  const refreshBtn = document.getElementById('btn-smb-refresh');
  if (refreshBtn) refreshBtn.disabled = smbSharesBusy;
}

/**
 * [resetSmbShareForm] ネットワーク共有の登録・編集フォームを初期状態へ戻します。
 * @returns {void} なし
 */
function resetSmbShareForm() {
  editingSmbShareId = '';
  smbEditingHasPassword = false;

  const titleEl = document.getElementById('smb-form-title');
  if (titleEl) titleEl.textContent = 'ネットワーク共有の新規登録';
  const saveBtn = document.getElementById('btn-smb-save');
  if (saveBtn) saveBtn.textContent = 'ネットワーク共有を登録';
  document.getElementById('btn-smb-cancel-edit')?.classList.add('hidden');

  const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val; };
  const setChk = (id, checked) => { const el = document.getElementById(id); if (el) el.checked = Boolean(checked); };

  setVal('smb-display-name', '');
  setVal('smb-unc-path', '');
  setVal('smb-username', '');
  setVal('smb-password', '');
  setChk('smb-clear-password', false);
  setChk('smb-enabled', true);
  setChk('smb-auto-connect', true);
  setChk('smb-connect-now', true);

  document.getElementById('smb-clear-password-wrap')?.classList.add('hidden');
  const pwHint = document.getElementById('smb-password-hint');
  if (pwHint) pwHint.textContent = '任意。匿名共有またはマシンアカウントで接続する場合は空欄にしてください。';
  showSmbTestResult(null);
  applySmbRbacState();
}

/**
 * [editSmbShare] 指定 ID のネットワーク共有定義をフォームへ読み込み編集モードへ切り替えます。
 * @param {string} shareId - 編集対象の共有 ID
 * @returns {void} なし
 */
function editSmbShare(shareId) {
  const item = cachedSmbShares.find(x => x.id === shareId);
  if (!item) return;

  editingSmbShareId = item.id;
  smbEditingHasPassword = Boolean(item.hasPassword);

  const titleEl = document.getElementById('smb-form-title');
  if (titleEl) titleEl.textContent = `ネットワーク共有を編集: ${item.displayName}`;
  const saveBtn = document.getElementById('btn-smb-save');
  if (saveBtn) saveBtn.textContent = '変更を保存';
  document.getElementById('btn-smb-cancel-edit')?.classList.remove('hidden');

  const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val == null ? '' : String(val); };
  const setChk = (id, checked) => { const el = document.getElementById(id); if (el) el.checked = Boolean(checked); };

  setVal('smb-display-name', item.displayName);
  setVal('smb-unc-path', item.uncPath);
  setVal('smb-username', item.username || '');
  setVal('smb-password', '');
  setChk('smb-clear-password', false);
  setChk('smb-enabled', item.enabled);
  setChk('smb-auto-connect', item.autoConnectOnStartup);
  setChk('smb-connect-now', false);

  document.getElementById('smb-clear-password-wrap')?.classList.toggle('hidden', !item.hasPassword);
  const pwHint = document.getElementById('smb-password-hint');
  if (pwHint) {
    pwHint.textContent = item.hasPassword
      ? '空欄のまま保存すると既存パスワードを維持します。変更する場合のみ新しいパスワードを入力してください。'
      : '現在パスワードは未登録です。必要な場合のみ入力してください。';
  }
  showSmbTestResult(null);
  showSmbFeedback('');
  showSmbError([]);
  applySmbRbacState();
}

/**
 * [renderSmbSharesTable] 登録済み SMB/UNC 共有一覧テーブルを textContent のみで描画します。
 * @returns {void} なし
 */
function renderSmbSharesTable() {
  const tbody = document.getElementById('smb-shares-tbody');
  if (!tbody) return;
  tbody.replaceChildren();

  if (!Array.isArray(cachedSmbShares) || cachedSmbShares.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 7;
    td.className = 'muted';
    td.textContent = '登録されているネットワーク共有はありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  const isSuper = currentRole === 'SuperAdmin';
  for (const s of cachedSmbShares) {
    const tr = document.createElement('tr');

    const tdName = smbCreateEl('td', '', '');
    tdName.dataset.label = '表示名';
    tdName.appendChild(smbCreateEl('strong', 'smb-cell-wrap', s.displayName || '-'));
    tr.appendChild(tdName);

    const tdUnc = smbCreateEl('td', '', '');
    tdUnc.dataset.label = 'UNC パス';
    tdUnc.appendChild(smbCreateEl('code', 'smb-unc-code', s.uncPath || '-'));
    tr.appendChild(tdUnc);

    const tdCred = smbCreateEl('td', '', '');
    tdCred.dataset.label = 'ユーザー名 / 資格情報';
    const userText = s.username ? s.username : '(未指定)';
    tdCred.appendChild(smbCreateEl('div', 'smb-cell-wrap', userText));
    const pwBadge = smbCreateEl(
      'span',
      s.hasPassword ? 'smb-cred-badge smb-cred-set' : 'smb-cred-badge smb-cred-none',
      s.hasPassword ? 'パスワード登録済み' : 'パスワード未登録'
    );
    tdCred.appendChild(pwBadge);
    tr.appendChild(tdCred);

    const tdStatus = smbCreateEl('td', '', '');
    tdStatus.dataset.label = '接続状態';
    let badgeClass = 'smb-status-badge smb-status-off';
    let badgeLabel = '未接続';
    if (s.isConnected) {
      badgeClass = 'smb-status-badge smb-status-ok';
      badgeLabel = '接続済み';
    } else if (s.lastError) {
      badgeClass = 'smb-status-badge smb-status-err';
      badgeLabel = 'エラー';
    }
    tdStatus.appendChild(smbCreateEl('span', badgeClass, badgeLabel));
    tr.appendChild(tdStatus);

    const tdLast = smbCreateEl('td', '', '');
    tdLast.dataset.label = '最終接続日時 / エラー';
    const dtText = s.lastConnectedAt && typeof formatDisplayDateTime === 'function'
      ? formatDisplayDateTime(s.lastConnectedAt, 'datetime-sec')
      : (s.lastConnectedAt || '-');
    tdLast.appendChild(smbCreateEl('div', 'smb-last-time', `最終接続: ${dtText}`));
    if (s.lastError) {
      tdLast.appendChild(smbCreateEl('div', 'smb-last-error', s.lastError));
    }
    tr.appendChild(tdLast);

    const tdFlags = smbCreateEl('td', '', '');
    tdFlags.dataset.label = '設定';
    tdFlags.appendChild(smbCreateEl('div', 'smb-flag-line', `有効: ${s.enabled ? 'はい' : 'いいえ'}`));
    tdFlags.appendChild(smbCreateEl('div', 'smb-flag-line', `起動時自動接続: ${s.autoConnectOnStartup ? 'はい' : 'いいえ'}`));
    tr.appendChild(tdFlags);

    const tdOps = smbCreateEl('td', '', '');
    tdOps.dataset.label = '操作';
    const opsWrap = smbCreateEl('div', 'smb-row-ops');
    const makeBtn = (label, cls, disabled, handler) => {
      const btn = smbCreateEl('button', cls, label);
      btn.type = 'button';
      btn.disabled = disabled;
      btn.addEventListener('click', handler);
      return btn;
    };
    const opDisabled = !isSuper || smbSharesBusy;
    opsWrap.appendChild(makeBtn(
      s.isConnected ? '再接続' : '接続',
      'small smb-op-btn',
      opDisabled,
      () => void connectSmbShare(s.id)
    ));
    opsWrap.appendChild(makeBtn(
      '切断',
      'small smb-op-btn',
      opDisabled || !s.isConnected,
      () => void disconnectSmbShare(s.id)
    ));
    opsWrap.appendChild(makeBtn(
      '編集',
      'small smb-op-btn',
      opDisabled,
      () => editSmbShare(s.id)
    ));
    opsWrap.appendChild(makeBtn(
      '削除',
      'danger small smb-op-btn',
      opDisabled,
      () => requestDeleteSmbShare(s)
    ));
    tdOps.appendChild(opsWrap);
    tr.appendChild(tdOps);

    tbody.appendChild(tr);
  }
}

/**
 * [loadSmbShares] サーバーから SMB/UNC ネットワーク共有一覧を取得しテーブルと権限状態を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadSmbShares() {
  if (!isAuthenticated) return;
  const r = await api('/api/v1/storage/smb-shares');
  if (!r.ok) {
    cachedSmbShares = [];
    showSmbError(extractApiErrorList(r));
    renderSmbSharesTable();
    applySmbRbacState();
    return;
  }
  cachedSmbShares = Array.isArray(r.data) ? r.data : [];
  if (cachedSmbShares.length > 0 && typeof cachedSmbShares[0].isPlatformSupported === 'boolean') {
    smbPlatformSupported = cachedSmbShares[0].isPlatformSupported;
  }
  renderSmbSharesTable();
  applySmbRbacState();
}

/**
 * [collectSmbShareFormPayload] フォーム入力値から SMB 共有保存 API 用ペイロードを生成します。
 * @returns {{ displayName: string, uncPath: string, username: string|null, password: string|null, clearPassword: boolean, enabled: boolean, autoConnectOnStartup: boolean, connectNow: boolean }} リクエストペイロード
 * @note 先頭のバックスラッシュ '\\' を保持するため trim() のみ実行します。
 */
function collectSmbShareFormPayload() {
  const displayName = (document.getElementById('smb-display-name')?.value || '').trim();
  const uncPath = (document.getElementById('smb-unc-path')?.value || '').trim();
  const usernameRaw = (document.getElementById('smb-username')?.value || '').trim();
  const passwordRaw = document.getElementById('smb-password')?.value || '';
  const clearPassword = Boolean(editingSmbShareId && document.getElementById('smb-clear-password')?.checked);
  const enabled = Boolean(document.getElementById('smb-enabled')?.checked);
  const autoConnectOnStartup = Boolean(document.getElementById('smb-auto-connect')?.checked);
  const connectNow = Boolean(document.getElementById('smb-connect-now')?.checked);

  let passwordPayload = null;
  if (!clearPassword && passwordRaw.length > 0) {
    passwordPayload = passwordRaw;
  }

  return {
    displayName,
    uncPath,
    username: usernameRaw || null,
    password: passwordPayload,
    clearPassword,
    enabled,
    autoConnectOnStartup,
    connectNow,
  };
}

/**
 * [testSmbShareConnection] 現在の入力値で保存前接続テスト API を呼び出し結果をインライン表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function testSmbShareConnection() {
  if (smbSharesBusy || currentRole !== 'SuperAdmin') return;
  const uncPath = (document.getElementById('smb-unc-path')?.value || '').trim();
  const usernameRaw = (document.getElementById('smb-username')?.value || '').trim();
  const passwordRaw = document.getElementById('smb-password')?.value || '';

  if (!uncPath) {
    showSmbTestResult(false, 'UNC パスを入力してから接続テストを実行してください。', null);
    return;
  }

  smbSharesBusy = true;
  applySmbRbacState();
  showSmbError([]);
  showSmbTestResult(null);
  try {
    const r = await api('/api/v1/storage/smb-shares/test', 'POST', {
      uncPath,
      username: usernameRaw || null,
      password: passwordRaw.length > 0 ? passwordRaw : null,
      existingShareId: editingSmbShareId || null,
    });
    if (!r.ok) {
      showSmbTestResult(false, extractApiError(r) || '接続テストに失敗しました。', null);
      return;
    }
    const d = r.data || {};
    showSmbTestResult(Boolean(d.succeeded), d.message, d.win32ErrorCode);
  } finally {
    smbSharesBusy = false;
    applySmbRbacState();
    renderSmbSharesTable();
  }
}

/**
 * [saveSmbShare] ネットワーク共有を新規登録または更新し、一覧を再読込します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveSmbShare() {
  if (smbSharesBusy || currentRole !== 'SuperAdmin') return;
  const payload = collectSmbShareFormPayload();
  const clientErrors = [];
  if (!payload.displayName) clientErrors.push('表示名を入力してください。');
  if (!payload.uncPath) clientErrors.push('UNC パスを入力してください。');
  if (clientErrors.length > 0) {
    showSmbFeedback('');
    showSmbError(clientErrors);
    return;
  }

  smbSharesBusy = true;
  applySmbRbacState();
  showSmbFeedback('');
  showSmbError([]);
  try {
    const isEdit = Boolean(editingSmbShareId);
    const url = isEdit
      ? `/api/v1/storage/smb-shares/${encodeURIComponent(editingSmbShareId)}`
      : '/api/v1/storage/smb-shares';
    const r = await api(url, isEdit ? 'PUT' : 'POST', payload);
    if (!r.ok) {
      showSmbError(extractApiErrorList(r));
      return;
    }
    const saved = r.data || {};
    const statusNote = saved.lastError
      ? ` (接続警告: ${saved.lastError})`
      : (saved.isConnected ? ' (接続済み)' : '');
    showSmbFeedback(`${isEdit ? 'ネットワーク共有を更新しました。' : 'ネットワーク共有を登録しました。'}${statusNote}`);
    resetSmbShareForm();
    await loadSmbShares();
  } finally {
    smbSharesBusy = false;
    applySmbRbacState();
    renderSmbSharesTable();
  }
}

/**
 * [connectSmbShare] 指定 ID のネットワーク共有へ接続（または再接続）します。
 * @param {string} shareId - 対象の共有 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function connectSmbShare(shareId) {
  if (smbSharesBusy || currentRole !== 'SuperAdmin') return;
  smbSharesBusy = true;
  applySmbRbacState();
  showSmbFeedback('');
  showSmbError([]);
  try {
    const r = await api(`/api/v1/storage/smb-shares/${encodeURIComponent(shareId)}/connect`, 'POST', {});
    if (!r.ok) {
      showSmbError(extractApiErrorList(r));
      return;
    }
    const d = r.data || {};
    if (d.succeeded) {
      showSmbFeedback(d.message || 'ネットワーク共有へ接続しました。');
    } else {
      const codePart = d.win32ErrorCode !== null && d.win32ErrorCode !== undefined
        ? ` (Win32 エラーコード: ${d.win32ErrorCode})`
        : '';
      showSmbError(`${d.message || 'ネットワーク共有への接続に失敗しました。'}${codePart}`);
    }
    await loadSmbShares();
  } finally {
    smbSharesBusy = false;
    applySmbRbacState();
    renderSmbSharesTable();
  }
}

/**
 * [disconnectSmbShare] 指定 ID のネットワーク共有を切断します。
 * @param {string} shareId - 対象の共有 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function disconnectSmbShare(shareId) {
  if (smbSharesBusy || currentRole !== 'SuperAdmin') return;
  smbSharesBusy = true;
  applySmbRbacState();
  showSmbFeedback('');
  showSmbError([]);
  try {
    const r = await api(`/api/v1/storage/smb-shares/${encodeURIComponent(shareId)}/disconnect`, 'POST', {});
    if (!r.ok) {
      showSmbError(extractApiErrorList(r));
      return;
    }
    const d = r.data || {};
    if (d.succeeded) {
      showSmbFeedback(d.message || 'ネットワーク共有を切断しました。');
    } else {
      showSmbError(d.message || 'ネットワーク共有の切断に失敗しました。');
    }
    await loadSmbShares();
  } finally {
    smbSharesBusy = false;
    applySmbRbacState();
    renderSmbSharesTable();
  }
}

/**
 * [requestDeleteSmbShare] ネットワーク共有削除のインライン確認ボックスを表示します。
 * @param {object} share - 削除対象の SmbShareDto
 * @returns {void} なし
 */
function requestDeleteSmbShare(share) {
  if (smbSharesBusy || currentRole !== 'SuperAdmin' || !share) return;
  pendingDeleteSmbShare = share;
  const msgEl = document.getElementById('smb-delete-confirm-msg');
  if (msgEl) {
    msgEl.textContent = `ネットワーク共有「${share.displayName}」(${share.uncPath}) を削除しますか？接続中の場合は切断してから定義を削除します。`;
  }
  document.getElementById('smb-delete-confirm-box')?.classList.remove('hidden');
}

/**
 * [cancelDeleteSmbShare] インライン削除確認ボックスを閉じます。
 * @returns {void} なし
 */
function cancelDeleteSmbShare() {
  pendingDeleteSmbShare = null;
  document.getElementById('smb-delete-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmDeleteSmbShare] インライン確認で確定されたネットワーク共有を DELETE API で削除します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmDeleteSmbShare() {
  const target = pendingDeleteSmbShare;
  if (!target || smbSharesBusy || currentRole !== 'SuperAdmin') return;
  cancelDeleteSmbShare();

  smbSharesBusy = true;
  applySmbRbacState();
  showSmbFeedback('');
  showSmbError([]);
  try {
    const r = await api(`/api/v1/storage/smb-shares/${encodeURIComponent(target.id)}`, 'DELETE');
    if (!r.ok) {
      showSmbError(extractApiErrorList(r));
      return;
    }
    if (editingSmbShareId === target.id) resetSmbShareForm();
    showSmbFeedback(`ネットワーク共有「${target.displayName}」を削除しました。`);
    await loadSmbShares();
  } finally {
    smbSharesBusy = false;
    applySmbRbacState();
    renderSmbSharesTable();
  }
}

/**
 * [bindSmbSharesUi] ネットワーク共有管理 UI の各ボタンおよび入力イベントを addEventListener で結線します。
 * @returns {void} なし
 */
function bindSmbSharesUi() {
  const bind = (id, eventName, handler) => {
    const el = document.getElementById(id);
    if (!el || el.dataset.smbBound === '1') return;
    el.dataset.smbBound = '1';
    el.addEventListener(eventName, handler);
  };

  bind('btn-smb-refresh', 'click', () => void loadSmbShares());
  bind('btn-smb-test', 'click', () => void testSmbShareConnection());
  bind('btn-smb-save', 'click', () => void saveSmbShare());
  bind('btn-smb-cancel-edit', 'click', () => resetSmbShareForm());
  bind('btn-smb-confirm-delete', 'click', () => void confirmDeleteSmbShare());
  bind('btn-smb-cancel-delete', 'click', () => cancelDeleteSmbShare());
  bind('smb-clear-password', 'change', () => {
    const chk = document.getElementById('smb-clear-password');
    const pwEl = document.getElementById('smb-password');
    if (chk && chk.checked && pwEl) pwEl.value = '';
    applySmbRbacState();
  });

  applySmbRbacState();
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', bindSmbSharesUi);
} else {
  bindSmbSharesUi();
}

