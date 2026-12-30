/**
 * @file sftp-keys.js
 * @description SCR-040 SSH ホスト鍵管理および SCR-020 FTP ユーザー別 SSH 公開鍵管理 UI ロジック
 * @author momo-i
 * @created 2026-12-27
 * @updated 2026-12-30
 */

const SFTP_MAX_USER_SSH_KEYS = 32;
let sftpHostKeysCache = [];
let sftpUserSshKeysCache = [];
let sftpPendingDeleteKey = null;
let sftpActiveDetailUserId = null;

/**
 * [setSftpBoxMessage] 指定したメッセージ表示領域へ安全なテキスト表示または非表示クリアを行います。
 * @param {string} id - 対象要素 ID
 * @param {string|string[]} content - 表示するメッセージ文字列または配列（空で非表示）
 * @returns {void} なし
 * @note XSS 防止のため innerHTML を使わず textContent と createElement のみで描画します
 */
function setSftpBoxMessage(id, content) {
  const el = document.getElementById(id);
  if (!el) return;
  el.replaceChildren();
  const list = (Array.isArray(content) ? content : [content])
    .map(item => String(item || '').trim())
    .filter(Boolean);
  if (list.length === 0) {
    el.classList.add('hidden');
    return;
  }
  if (list.length === 1) {
    el.textContent = list[0];
  } else {
    for (const line of list) {
      const div = document.createElement('div');
      div.textContent = `・${line}`;
      el.appendChild(div);
    }
  }
  el.classList.remove('hidden');
}

/**
 * [formatSftpDateTime] 日時文字列を表示タイムゾーン設定に応じて整形します。
 * @param {string|null|undefined} iso - UTC ISO 8601 日時文字列
 * @returns {string} 整形済み日時文字列（未設定時は '-'）
 */
function formatSftpDateTime(iso) {
  if (!iso) return '-';
  if (typeof formatDateTimeYmdHm === 'function') {
    return formatDateTimeYmdHm(iso);
  }
  return String(iso);
}

/**
 * [updateSftpHostKeyRoleUi] 現在の管理者ロールに応じて SSH ホスト鍵ローテーションボタンの有効・無効と権限案内を更新します。
 * @returns {void} なし
 */
function updateSftpHostKeyRoleUi() {
  const rotateBtn = document.getElementById('btn-sftp-host-keys-rotate');
  const algSel = document.getElementById('sftp-hostkey-rotate-alg');
  const noteEl = document.getElementById('sftp-host-keys-role-note');
  const isSuper = typeof currentRole !== 'undefined' && currentRole === 'SuperAdmin';
  if (rotateBtn) {
    rotateBtn.disabled = !isSuper;
  }
  if (algSel) {
    algSel.disabled = !isSuper;
  }
  if (noteEl) {
    noteEl.classList.toggle('hidden', isSuper);
  }
}

/**
 * [renderSftpHostKeysTable] 取得した SSH ホスト鍵一覧をテーブルへ安全に描画します。
 * @param {Array<object>} keys - SSH ホスト鍵 DTO 配列
 * @returns {void} なし
 */
function renderSftpHostKeysTable(keys) {
  const tbody = document.getElementById('sftp-host-keys-tbody');
  if (!tbody) return;
  tbody.replaceChildren();

  if (!Array.isArray(keys) || keys.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 4;
    td.className = 'muted';
    td.textContent = '登録済みの SSH ホスト鍵はありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  for (const key of keys) {
    const tr = document.createElement('tr');

    const algTd = document.createElement('td');
    algTd.dataset.label = 'アルゴリズム';
    const algCode = document.createElement('code');
    algCode.textContent = key.algorithm || '-';
    algTd.appendChild(algCode);
    tr.appendChild(algTd);

    const fpTd = document.createElement('td');
    fpTd.dataset.label = 'フィンガープリント';
    fpTd.className = 'sftp-fingerprint-cell';
    const fpCode = document.createElement('code');
    fpCode.textContent = key.fingerprintSha256 || '-';
    fpTd.appendChild(fpCode);
    tr.appendChild(fpTd);

    const createdTd = document.createElement('td');
    createdTd.dataset.label = '作成日時';
    createdTd.textContent = formatSftpDateTime(key.createdAtUtc);
    tr.appendChild(createdTd);

    const opTd = document.createElement('td');
    opTd.dataset.label = '操作';
    const copyBtn = document.createElement('button');
    copyBtn.type = 'button';
    copyBtn.className = 'small';
    copyBtn.textContent = '公開鍵をコピー';
    copyBtn.addEventListener('click', () => {
      void copySftpHostPublicKey(key.publicKeyOpenSsh || '');
    });
    opTd.appendChild(copyBtn);
    tr.appendChild(opTd);

    tbody.appendChild(tr);
  }
}

/**
 * [copySftpHostPublicKey] OpenSSH 形式の SSH ホスト公開鍵をクリップボードへコピーします。
 * @param {string} publicKey - コピーする OpenSSH 公開鍵文字列
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copySftpHostPublicKey(publicKey) {
  setSftpBoxMessage('sftp-host-keys-error', '');
  const text = String(publicKey || '').trim();
  if (!text) {
    setSftpBoxMessage('sftp-host-keys-error', 'コピー対象の SSH 公開鍵が空です。');
    return;
  }
  try {
    await navigator.clipboard.writeText(text);
    setSftpBoxMessage('sftp-host-keys-feedback', 'SSH ホスト公開鍵をクリップボードへコピーしました。');
  } catch {
    setSftpBoxMessage('sftp-host-keys-error', 'クリップボードへコピーできませんでした。ブラウザの権限設定を確認してください。');
  }
}

/**
 * [loadSftpHostKeys] SSH ホスト鍵一覧 API を呼び出し、SCR-040 サブカードを更新します。
 * @param {{showFeedback?: boolean}} [options={}] - 表示制御オプション
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadSftpHostKeys(options = {}) {
  updateSftpHostKeyRoleUi();
  setSftpBoxMessage('sftp-host-keys-error', '');
  if (!options || !options.preserveFeedback) {
    setSftpBoxMessage('sftp-host-keys-feedback', '');
  }
  hideSftpHostKeyRotateConfirm();

  const reloadBtn = document.getElementById('btn-sftp-host-keys-reload');
  if (reloadBtn) reloadBtn.disabled = true;
  try {
    const r = await api('/api/v1/sftp/host-keys');
    if (!r.ok || !Array.isArray(r.data)) {
      const errs = extractApiErrorList(r);
      setSftpBoxMessage('sftp-host-keys-error', errs.length > 0 ? errs : 'SSH ホスト鍵一覧の取得に失敗しました。');
      renderSftpHostKeysTable([]);
      return;
    }
    sftpHostKeysCache = r.data;
    renderSftpHostKeysTable(sftpHostKeysCache);
    if (options && options.showFeedback) {
      setSftpBoxMessage('sftp-host-keys-feedback', 'SSH ホスト鍵一覧を再読み込みしました。');
    }
  } finally {
    if (reloadBtn) reloadBtn.disabled = false;
  }
}

/**
 * [showSftpHostKeyRotateConfirm] SSH ホスト鍵ローテーション前のインライン確認領域を表示します。
 * @returns {void} なし
 */
function showSftpHostKeyRotateConfirm() {
  if (typeof currentRole !== 'undefined' && currentRole !== 'SuperAdmin') {
    setSftpBoxMessage('sftp-host-keys-error', 'SSH ホスト鍵のローテーションは最高管理者のみ実行できます。');
    return;
  }
  setSftpBoxMessage('sftp-host-keys-error', '');
  setSftpBoxMessage('sftp-host-keys-feedback', '');
  document.getElementById('sftp-host-keys-rotate-confirm')?.classList.remove('hidden');
}

/**
 * [hideSftpHostKeyRotateConfirm] SSH ホスト鍵ローテーションのインライン確認領域を閉じます。
 * @returns {void} なし
 */
function hideSftpHostKeyRotateConfirm() {
  document.getElementById('sftp-host-keys-rotate-confirm')?.classList.add('hidden');
}

/**
 * [executeSftpHostKeyRotate] SSH ホスト鍵ローテーション API を呼び出し、最新一覧を再取得します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function executeSftpHostKeyRotate() {
  const execBtn = document.getElementById('btn-sftp-host-keys-rotate-exec');
  hideSftpHostKeyRotateConfirm();
  setSftpBoxMessage('sftp-host-keys-error', '');
  setSftpBoxMessage('sftp-host-keys-feedback', '');
  if (execBtn) execBtn.disabled = true;
  try {
    const algEl = document.getElementById('sftp-hostkey-rotate-alg');
    const algorithm = (algEl && algEl.value) ? String(algEl.value).trim() : 'ssh-ed25519';
    const r = await api('/api/v1/sftp/host-keys/rotate', 'POST', { algorithm });
    if (!r.ok) {
      const errs = extractApiErrorList(r);
      setSftpBoxMessage('sftp-host-keys-error', errs.length > 0 ? errs : 'SSH ホスト鍵のローテーションに失敗しました。');
      return;
    }
    await loadSftpHostKeys({ preserveFeedback: true });
    setSftpBoxMessage('sftp-host-keys-feedback', `アルゴリズム ${algorithm} で SSH ホスト鍵をローテーションしました。`);
  } finally {
    if (execBtn) execBtn.disabled = false;
  }
}

/**
 * [canManageUserSshKeys] 現在のロールが FTP ユーザー別 SSH 公開鍵の追加・削除を行えるか判定します。
 * @returns {boolean} Operator または SuperAdmin の場合は true
 */
function canManageUserSshKeys() {
  return typeof currentRole !== 'undefined' && (currentRole === 'SuperAdmin' || currentRole === 'Operator');
}

/**
 * [updateUserSshKeyCountDisplay] 登録済み SSH 公開鍵件数表示と追加ボタンの有効状態を更新します。
 * @param {number} count - 現在の登録件数
 * @returns {void} なし
 */
function updateUserSshKeyCountDisplay(count) {
  const countEl = document.getElementById('det-ssh-keys-count');
  if (countEl) {
    countEl.textContent = `${count} / ${SFTP_MAX_USER_SSH_KEYS} 件`;
  }
  const addBtn = document.getElementById('btn-det-ssh-key-add');
  if (addBtn) {
    addBtn.disabled = !canManageUserSshKeys() || count >= SFTP_MAX_USER_SSH_KEYS;
  }
}

/**
 * [renderUserSshKeysTable] 対象ユーザーの登録済み SSH 公開鍵一覧を安全に描画します。
 * @param {Array<object>} keys - SSH 公開鍵 DTO 配列
 * @returns {void} なし
 */
function renderUserSshKeysTable(keys) {
  const tbody = document.getElementById('det-ssh-keys-tbody');
  if (!tbody) return;
  tbody.replaceChildren();
  const list = Array.isArray(keys) ? keys : [];
  updateUserSshKeyCountDisplay(list.length);

  if (list.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 6;
    td.className = 'muted';
    td.textContent = '登録済みの SSH 公開鍵はありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  const editable = canManageUserSshKeys();
  for (const key of list) {
    const tr = document.createElement('tr');

    const labelTd = document.createElement('td');
    labelTd.dataset.label = 'ラベル';
    labelTd.textContent = key.label || '-';
    tr.appendChild(labelTd);

    const algTd = document.createElement('td');
    algTd.dataset.label = 'アルゴリズム';
    const algCode = document.createElement('code');
    algCode.textContent = key.algorithm || '-';
    algTd.appendChild(algCode);
    tr.appendChild(algTd);

    const fpTd = document.createElement('td');
    fpTd.dataset.label = 'フィンガープリント';
    fpTd.className = 'sftp-fingerprint-cell';
    const fpCode = document.createElement('code');
    fpCode.textContent = key.fingerprintSha256 || '-';
    fpTd.appendChild(fpCode);
    tr.appendChild(fpTd);

    const createdTd = document.createElement('td');
    createdTd.dataset.label = '作成日時';
    createdTd.textContent = formatSftpDateTime(key.createdAtUtc);
    tr.appendChild(createdTd);

    const usedTd = document.createElement('td');
    usedTd.dataset.label = '最終利用日時';
    usedTd.textContent = key.lastUsedAtUtc ? formatSftpDateTime(key.lastUsedAtUtc) : '-';
    tr.appendChild(usedTd);

    const opTd = document.createElement('td');
    opTd.dataset.label = '操作';
    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.className = 'danger small';
    delBtn.textContent = '削除';
    delBtn.disabled = !editable;
    delBtn.addEventListener('click', () => requestDeleteUserSshKey(key));
    opTd.appendChild(delBtn);
    tr.appendChild(opTd);

    tbody.appendChild(tr);
  }
}

/**
 * [loadUserSshKeys] 指定 FTP ユーザーの SSH 公開鍵一覧を取得し詳細編集モーダル内テーブルへ反映します。
 * @param {string} userId - FTP ユーザー GUID
 * @param {{preserveFeedback?: boolean}} [options={}] - 通知維持オプション
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadUserSshKeys(userId, options = {}) {
  sftpActiveDetailUserId = userId || null;
  hideDeleteUserSshKeyConfirm();
  setSftpBoxMessage('det-ssh-keys-error', '');
  if (!options || !options.preserveFeedback) {
    setSftpBoxMessage('det-ssh-keys-feedback', '');
  }
  if (!userId) {
    sftpUserSshKeysCache = [];
    renderUserSshKeysTable([]);
    return;
  }

  const r = await api(`/api/v1/ftp-users/${encodeURIComponent(userId)}/ssh-keys`);
  if (!r.ok || !Array.isArray(r.data)) {
    const errs = extractApiErrorList(r);
    setSftpBoxMessage('det-ssh-keys-error', errs.length > 0 ? errs : 'SSH 公開鍵一覧の取得に失敗しました。');
    renderUserSshKeysTable([]);
    return;
  }

  sftpUserSshKeysCache = r.data;
  renderUserSshKeysTable(sftpUserSshKeysCache);
}

/**
 * [addUserSshKey] 詳細モーダルの入力欄から SSH 公開鍵を追加登録します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function addUserSshKey() {
  const userId = sftpActiveDetailUserId || (typeof selectedUserId !== 'undefined' ? selectedUserId : null);
  if (!userId) return;
  if (!canManageUserSshKeys()) {
    setSftpBoxMessage('det-ssh-keys-error', 'SSH 公開鍵の追加は運用管理者または最高管理者のみ実行できます。');
    return;
  }

  setSftpBoxMessage('det-ssh-keys-error', '');
  setSftpBoxMessage('det-ssh-keys-feedback', '');
  hideDeleteUserSshKeyConfirm();

  const labelEl = document.getElementById('det-ssh-key-label');
  const pubkeyEl = document.getElementById('det-ssh-key-pubkey');
  const label = (labelEl?.value || '').trim();
  const publicKeyOpenSsh = (pubkeyEl?.value || '').trim();

  if (!publicKeyOpenSsh) {
    setSftpBoxMessage('det-ssh-keys-error', 'OpenSSH 公開鍵を入力してください。');
    return;
  }
  if (label.length > 128) {
    setSftpBoxMessage('det-ssh-keys-error', 'ラベルは 128 文字以内で入力してください。');
    return;
  }

  const addBtn = document.getElementById('btn-det-ssh-key-add');
  if (addBtn) addBtn.disabled = true;
  try {
    const r = await api(`/api/v1/ftp-users/${encodeURIComponent(userId)}/ssh-keys`, 'POST', {
      label: label || null,
      publicKeyOpenSsh
    });
    if (!r.ok) {
      const errs = extractApiErrorList(r);
      setSftpBoxMessage('det-ssh-keys-error', errs.length > 0 ? errs : 'SSH 公開鍵の登録に失敗しました。');
      return;
    }

    if (labelEl) labelEl.value = '';
    if (pubkeyEl) pubkeyEl.value = '';
    await loadUserSshKeys(userId, { preserveFeedback: true });
    setSftpBoxMessage('det-ssh-keys-feedback', 'SSH 公開鍵を追加しました。');
  } finally {
    updateUserSshKeyCountDisplay(sftpUserSshKeysCache.length);
  }
}

/**
 * [requestDeleteUserSshKey] 指定 SSH 公開鍵の削除確認インライン領域を表示します。
 * @param {object} key - 削除対象の SSH 公開鍵 DTO
 * @returns {void} なし
 */
function requestDeleteUserSshKey(key) {
  if (!key || !key.id) return;
  sftpPendingDeleteKey = key;
  setSftpBoxMessage('det-ssh-keys-error', '');
  setSftpBoxMessage('det-ssh-keys-feedback', '');
  const msgEl = document.getElementById('det-ssh-key-delete-msg');
  if (msgEl) {
    const label = key.label || key.algorithm || key.fingerprintSha256 || '';
    msgEl.textContent = `SSH 公開鍵「${label}」を削除しますか？`;
  }
  document.getElementById('det-ssh-key-delete-confirm')?.classList.remove('hidden');
}

/**
 * [hideDeleteUserSshKeyConfirm] SSH 公開鍵の削除確認インライン領域を閉じます。
 * @returns {void} なし
 */
function hideDeleteUserSshKeyConfirm() {
  sftpPendingDeleteKey = null;
  document.getElementById('det-ssh-key-delete-confirm')?.classList.add('hidden');
}

/**
 * [executeDeleteUserSshKey] 確認済みの SSH 公開鍵を削除 API へ送信し、一覧を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function executeDeleteUserSshKey() {
  const userId = sftpActiveDetailUserId || (typeof selectedUserId !== 'undefined' ? selectedUserId : null);
  const target = sftpPendingDeleteKey;
  hideDeleteUserSshKeyConfirm();
  if (!userId || !target || !target.id) return;

  const r = await api(`/api/v1/ftp-users/${encodeURIComponent(userId)}/ssh-keys/${encodeURIComponent(target.id)}`, 'DELETE');
  if (!r.ok) {
    const errs = extractApiErrorList(r);
    setSftpBoxMessage('det-ssh-keys-error', errs.length > 0 ? errs : 'SSH 公開鍵の削除に失敗しました。');
    return;
  }

  await loadUserSshKeys(userId, { preserveFeedback: true });
  setSftpBoxMessage('det-ssh-keys-feedback', 'SSH 公開鍵を削除しました。');
}

/**
 * [resetUserSshKeyForm] 詳細モーダル終了時に SSH 公開鍵管理の一時入力・確認状態・通知表示をクリアします。
 * @returns {void} なし
 */
function resetUserSshKeyForm() {
  sftpActiveDetailUserId = null;
  sftpUserSshKeysCache = [];
  hideDeleteUserSshKeyConfirm();
  setSftpBoxMessage('det-ssh-keys-error', '');
  setSftpBoxMessage('det-ssh-keys-feedback', '');
  const labelEl = document.getElementById('det-ssh-key-label');
  const pubkeyEl = document.getElementById('det-ssh-key-pubkey');
  if (labelEl) labelEl.value = '';
  if (pubkeyEl) pubkeyEl.value = '';
  renderUserSshKeysTable([]);
}

/**
 * [initSftpKeysUi] SSH ホスト鍵管理および FTP ユーザー SSH 公開鍵管理の全ボタンイベントを addEventListener で結線します。
 * @returns {void} なし
 */
function initSftpKeysUi() {
  const bind = (id, handler) => {
    const el = document.getElementById(id);
    if (el) el.addEventListener('click', handler);
  };
  bind('btn-sftp-host-keys-reload', () => { void loadSftpHostKeys({ showFeedback: true }); });
  bind('btn-sftp-host-keys-rotate', () => showSftpHostKeyRotateConfirm());
  bind('btn-sftp-host-keys-rotate-exec', () => { void executeSftpHostKeyRotate(); });
  bind('btn-sftp-host-keys-rotate-cancel', () => hideSftpHostKeyRotateConfirm());
  bind('btn-det-ssh-key-add', () => { void addUserSshKey(); });
  bind('btn-det-ssh-key-delete-exec', () => { void executeDeleteUserSshKey(); });
  bind('btn-det-ssh-key-delete-cancel', () => hideDeleteUserSshKeyConfirm());
  updateSftpHostKeyRoleUi();
}

