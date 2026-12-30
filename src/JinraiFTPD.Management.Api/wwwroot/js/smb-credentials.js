/**
 * @file smb-credentials.js
 * @description ストレージ管理の SMB / CIFS 資格情報プロファイル管理 UI（一覧・登録・編集・インライン確認削除・共有フォーム連携）
 * @author momo-i
 * @created 2026-12-30
 * @updated 2026-12-30
 */

let cachedSmbCredentialProfiles = [];
let editingSmbCredId = '';
let pendingDeleteSmbCred = null;
let smbCredBusy = false;
let smbCredEditingHasPassword = false;

/**
 * [smbCredCreateEl] タグ名・クラス名・textContent から XSS 安全な DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} [className] - CSS クラス名
 * @param {string} [text] - 設定するテキスト内容
 * @returns {HTMLElement} 生成した DOM 要素
 */
function smbCredCreateEl(tag, className, text) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text !== undefined && text !== null) el.textContent = text;
  return el;
}

/**
 * [showSmbCredFeedback] 資格情報プロファイルカード上部の成功通知バナーを更新します。
 * @param {string} message - 表示メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showSmbCredFeedback(message) {
  const el = document.getElementById('smb-cred-feedback-box');
  if (!el) return;
  el.textContent = message || '';
  el.classList.toggle('hidden', !message);
}

/**
 * [showSmbCredError] 資格情報プロファイルカード上部のエラー通知バナーを更新します。
 * @param {string|string[]} errors - エラーメッセージまたは配列（空で非表示）
 * @returns {void} なし
 */
function showSmbCredError(errors) {
  const box = document.getElementById('smb-cred-error-box');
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
    box.appendChild(smbCredCreateEl('div', '', list.length > 1 ? `・${msg}` : msg));
  }
  box.classList.remove('hidden');
}

/**
 * [applySmbCredRbacState] 現在のロールと処理中状態に応じて入力欄・ボタン・閲覧専用バナーを制御します。
 * @returns {void} なし
 */
function applySmbCredRbacState() {
  const isSuper = currentRole === 'SuperAdmin';
  const readonlyNotice = document.getElementById('smb-cred-readonly-notice');
  if (readonlyNotice) readonlyNotice.classList.toggle('hidden', isSuper);

  const canEdit = isSuper && !smbCredBusy;
  const clearChk = document.getElementById('smb-cred-clear-password');
  const clearingPassword = Boolean(clearChk && clearChk.checked && editingSmbCredId);

  const ids = [
    'smb-cred-name',
    'smb-cred-username',
    'smb-cred-memo',
    'smb-cred-clear-password',
    'btn-smb-cred-save',
    'btn-smb-cred-cancel-edit',
    'btn-smb-cred-confirm-delete',
  ];
  for (const id of ids) {
    const el = document.getElementById(id);
    if (el) el.disabled = !canEdit;
  }

  const pwEl = document.getElementById('smb-cred-password');
  if (pwEl) pwEl.disabled = !canEdit || clearingPassword;

  const refreshBtn = document.getElementById('btn-smb-cred-refresh');
  if (refreshBtn) refreshBtn.disabled = smbCredBusy;
}

/**
 * [resetSmbCredentialProfileForm] 資格情報プロファイルの登録・編集フォームを初期状態へ戻します。
 * @returns {void} なし
 */
function resetSmbCredentialProfileForm() {
  editingSmbCredId = '';
  smbCredEditingHasPassword = false;

  const titleEl = document.getElementById('smb-cred-form-title');
  if (titleEl) titleEl.textContent = '資格情報プロファイルの新規登録';
  const saveBtn = document.getElementById('btn-smb-cred-save');
  if (saveBtn) saveBtn.textContent = 'プロファイルを登録';
  document.getElementById('btn-smb-cred-cancel-edit')?.classList.add('hidden');

  const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val; };
  const setChk = (id, checked) => { const el = document.getElementById(id); if (el) el.checked = Boolean(checked); };
  setVal('smb-cred-name', '');
  setVal('smb-cred-username', '');
  setVal('smb-cred-password', '');
  setVal('smb-cred-memo', '');
  setChk('smb-cred-clear-password', false);

  document.getElementById('smb-cred-clear-password-wrap')?.classList.add('hidden');
  const pwHint = document.getElementById('smb-cred-password-hint');
  if (pwHint) pwHint.textContent = '暗号化保存されます。空パスワード共有の場合は空欄のまま登録できます。';
  applySmbCredRbacState();
}

/**
 * [editSmbCredentialProfile] 指定 ID の資格情報プロファイルをフォームへ読み込み編集モードへ切り替えます。
 * @param {string} profileId - 編集対象のプロファイル ID
 * @returns {void} なし
 */
function editSmbCredentialProfile(profileId) {
  const item = cachedSmbCredentialProfiles.find(x => x.id === profileId);
  if (!item) return;

  editingSmbCredId = item.id;
  smbCredEditingHasPassword = Boolean(item.hasPassword);

  const titleEl = document.getElementById('smb-cred-form-title');
  if (titleEl) titleEl.textContent = `資格情報プロファイルを編集: ${item.name}`;
  const saveBtn = document.getElementById('btn-smb-cred-save');
  if (saveBtn) saveBtn.textContent = '変更を保存';
  document.getElementById('btn-smb-cred-cancel-edit')?.classList.remove('hidden');

  const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val == null ? '' : String(val); };
  const setChk = (id, checked) => { const el = document.getElementById(id); if (el) el.checked = Boolean(checked); };
  setVal('smb-cred-name', item.name);
  setVal('smb-cred-username', item.username);
  setVal('smb-cred-password', '');
  setVal('smb-cred-memo', item.memo || '');
  setChk('smb-cred-clear-password', false);

  document.getElementById('smb-cred-clear-password-wrap')?.classList.toggle('hidden', !item.hasPassword);
  const pwHint = document.getElementById('smb-cred-password-hint');
  if (pwHint) {
    pwHint.textContent = item.hasPassword
      ? '空欄のまま保存すると既存パスワードを維持します。変更する場合のみ新しいパスワードを入力してください。'
      : '現在パスワードは未登録です。必要な場合のみ入力してください。';
  }
  showSmbCredFeedback('');
  showSmbCredError([]);
  applySmbCredRbacState();
}

/**
 * [renderSmbCredentialProfilesTable] 登録済み資格情報プロファイル一覧テーブルを textContent のみで描画します。
 * @returns {void} なし
 */
function renderSmbCredentialProfilesTable() {
  const tbody = document.getElementById('smb-credentials-tbody');
  if (!tbody) return;
  tbody.replaceChildren();

  if (!Array.isArray(cachedSmbCredentialProfiles) || cachedSmbCredentialProfiles.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 6;
    td.className = 'muted';
    td.textContent = '登録されている資格情報プロファイルはありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  const isSuper = currentRole === 'SuperAdmin';
  for (const p of cachedSmbCredentialProfiles) {
    const tr = document.createElement('tr');

    const tdName = smbCredCreateEl('td', '', '');
    tdName.dataset.label = 'プロファイル名';
    tdName.appendChild(smbCredCreateEl('strong', 'smb-cell-wrap', p.name || '-'));
    tr.appendChild(tdName);

    const tdUser = smbCredCreateEl('td', '', '');
    tdUser.dataset.label = 'ユーザー名';
    tdUser.appendChild(smbCredCreateEl('div', 'smb-cell-wrap', p.username || '-'));
    tr.appendChild(tdUser);

    const tdPw = smbCredCreateEl('td', '', '');
    tdPw.dataset.label = 'パスワード';
    tdPw.appendChild(smbCredCreateEl(
      'span',
      p.hasPassword ? 'smb-cred-badge smb-cred-set' : 'smb-cred-badge smb-cred-none',
      p.hasPassword ? '登録済み' : '未登録'
    ));
    tr.appendChild(tdPw);

    const tdRef = smbCredCreateEl('td', '', '');
    tdRef.dataset.label = '参照共有数';
    tdRef.appendChild(smbCredCreateEl('span', '', `${Number(p.referencedShareCount || 0)} 件`));
    tr.appendChild(tdRef);

    const tdMemo = smbCredCreateEl('td', '', '');
    tdMemo.dataset.label = 'メモ';
    tdMemo.appendChild(smbCredCreateEl('div', 'smb-cell-wrap', p.memo || '-'));
    tr.appendChild(tdMemo);

    const tdOps = smbCredCreateEl('td', '', '');
    tdOps.dataset.label = '操作';
    const opsWrap = smbCredCreateEl('div', 'smb-row-ops');
    const opDisabled = !isSuper || smbCredBusy;

    const editBtn = smbCredCreateEl('button', 'small smb-op-btn', '編集');
    editBtn.type = 'button';
    editBtn.disabled = opDisabled;
    editBtn.addEventListener('click', () => editSmbCredentialProfile(p.id));
    opsWrap.appendChild(editBtn);

    const delBtn = smbCredCreateEl('button', 'danger small smb-op-btn', '削除');
    delBtn.type = 'button';
    delBtn.disabled = opDisabled;
    delBtn.addEventListener('click', () => requestDeleteSmbCredentialProfile(p));
    opsWrap.appendChild(delBtn);

    tdOps.appendChild(opsWrap);
    tr.appendChild(tdOps);
    tbody.appendChild(tr);
  }
}

/**
 * [loadSmbCredentialProfiles] サーバーから SMB 資格情報プロファイル一覧を取得しテーブルと共有フォーム選択肢を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadSmbCredentialProfiles() {
  if (!isAuthenticated) return;
  const r = await api('/api/v1/storage/smb-credentials');
  if (!r.ok) {
    cachedSmbCredentialProfiles = [];
    showSmbCredError(extractApiErrorList(r));
    renderSmbCredentialProfilesTable();
    if (typeof refreshSmbCredentialProfileOptions === 'function') {
      refreshSmbCredentialProfileOptions([]);
    }
    applySmbCredRbacState();
    return;
  }
  cachedSmbCredentialProfiles = Array.isArray(r.data) ? r.data : [];
  renderSmbCredentialProfilesTable();
  if (typeof refreshSmbCredentialProfileOptions === 'function') {
    refreshSmbCredentialProfileOptions(cachedSmbCredentialProfiles);
  }
  applySmbCredRbacState();
}

/**
 * [saveSmbCredentialProfile] 資格情報プロファイルを新規登録または更新し、共有フォーム選択肢と一覧を同期します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveSmbCredentialProfile() {
  if (smbCredBusy || currentRole !== 'SuperAdmin') return;
  const name = (document.getElementById('smb-cred-name')?.value || '').trim();
  const username = (document.getElementById('smb-cred-username')?.value || '').trim();
  const passwordRaw = document.getElementById('smb-cred-password')?.value || '';
  const memo = (document.getElementById('smb-cred-memo')?.value || '').trim();
  const clearPassword = Boolean(editingSmbCredId && document.getElementById('smb-cred-clear-password')?.checked);

  const clientErrors = [];
  if (!name) clientErrors.push('プロファイル名を入力してください。');
  if (!username) clientErrors.push('ユーザー名を入力してください。');
  if (clientErrors.length > 0) {
    showSmbCredFeedback('');
    showSmbCredError(clientErrors);
    return;
  }

  const payload = {
    name,
    username,
    password: (!clearPassword && passwordRaw.length > 0) ? passwordRaw : null,
    clearPassword,
    memo: memo || null,
  };

  smbCredBusy = true;
  applySmbCredRbacState();
  showSmbCredFeedback('');
  showSmbCredError([]);
  try {
    const isEdit = Boolean(editingSmbCredId);
    const url = isEdit
      ? `/api/v1/storage/smb-credentials/${encodeURIComponent(editingSmbCredId)}`
      : '/api/v1/storage/smb-credentials';
    const r = await api(url, isEdit ? 'PUT' : 'POST', payload);
    if (!r.ok) {
      showSmbCredError(extractApiErrorList(r));
      return;
    }
    showSmbCredFeedback(isEdit ? '資格情報プロファイルを更新しました。' : '資格情報プロファイルを登録しました。');
    resetSmbCredentialProfileForm();
    await loadSmbCredentialProfiles();
    if (typeof loadSmbShares === 'function') {
      await loadSmbShares();
    }
  } finally {
    smbCredBusy = false;
    applySmbCredRbacState();
    renderSmbCredentialProfilesTable();
  }
}

/**
 * [requestDeleteSmbCredentialProfile] 資格情報プロファイル削除のインライン確認ボックスを表示します。
 * @param {object} profile - 削除対象プロファイル DTO
 * @returns {void} なし
 */
function requestDeleteSmbCredentialProfile(profile) {
  if (smbCredBusy || currentRole !== 'SuperAdmin' || !profile) return;
  pendingDeleteSmbCred = profile;
  const msgEl = document.getElementById('smb-cred-delete-confirm-msg');
  if (msgEl) {
    msgEl.textContent = `資格情報プロファイル「${profile.name}」(${profile.username}) を削除しますか？ネットワーク共有から参照されている場合は削除できません。`;
  }
  document.getElementById('smb-cred-delete-confirm-box')?.classList.remove('hidden');
}

/**
 * [cancelDeleteSmbCredentialProfile] 資格情報プロファイルのインライン削除確認ボックスを閉じます。
 * @returns {void} なし
 */
function cancelDeleteSmbCredentialProfile() {
  pendingDeleteSmbCred = null;
  document.getElementById('smb-cred-delete-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmDeleteSmbCredentialProfile] インライン確認で確定された資格情報プロファイルを削除します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmDeleteSmbCredentialProfile() {
  const target = pendingDeleteSmbCred;
  if (!target || smbCredBusy || currentRole !== 'SuperAdmin') return;
  cancelDeleteSmbCredentialProfile();

  smbCredBusy = true;
  applySmbCredRbacState();
  showSmbCredFeedback('');
  showSmbCredError([]);
  try {
    const r = await api(`/api/v1/storage/smb-credentials/${encodeURIComponent(target.id)}`, 'DELETE');
    if (!r.ok) {
      showSmbCredError(extractApiErrorList(r));
      return;
    }
    if (editingSmbCredId === target.id) {
      resetSmbCredentialProfileForm();
    }
    showSmbCredFeedback(`資格情報プロファイル「${target.name}」を削除しました。`);
    await loadSmbCredentialProfiles();
    if (typeof loadSmbShares === 'function') {
      await loadSmbShares();
    }
  } finally {
    smbCredBusy = false;
    applySmbCredRbacState();
    renderSmbCredentialProfilesTable();
  }
}

/**
 * [bindSmbCredentialsUi] 資格情報プロファイル管理 UI のボタン・入力イベントを addEventListener で結線します。
 * @returns {void} なし
 */
function bindSmbCredentialsUi() {
  const bind = (id, eventName, handler) => {
    const el = document.getElementById(id);
    if (!el || el.dataset.smbCredBound === '1') return;
    el.dataset.smbCredBound = '1';
    el.addEventListener(eventName, handler);
  };

  bind('btn-smb-cred-refresh', 'click', () => void loadSmbCredentialProfiles());
  bind('btn-smb-cred-save', 'click', () => void saveSmbCredentialProfile());
  bind('btn-smb-cred-cancel-edit', 'click', () => resetSmbCredentialProfileForm());
  bind('btn-smb-cred-confirm-delete', 'click', () => void confirmDeleteSmbCredentialProfile());
  bind('btn-smb-cred-cancel-delete', 'click', () => cancelDeleteSmbCredentialProfile());
  bind('smb-cred-clear-password', 'change', () => {
    const chk = document.getElementById('smb-cred-clear-password');
    const pwEl = document.getElementById('smb-cred-password');
    if (chk && chk.checked && pwEl) pwEl.value = '';
    applySmbCredRbacState();
  });

  applySmbCredRbacState();
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', bindSmbCredentialsUi);
} else {
  bindSmbCredentialsUi();
}

