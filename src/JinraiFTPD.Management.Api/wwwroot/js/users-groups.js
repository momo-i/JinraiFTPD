/**
 * @file users-groups.js
 * @description FTP ユーザー管理・追加ウィザード・詳細編集モーダル・FTP グループ管理
 * @author momo-i
 * @created 2026-12-21
 * @updated 2027-01-02
 */

let cachedUsers = [];
let cachedGroups = [];
let selectedUserId = null;
let userSortKey = 'username';
let userSortAsc = true;
let wizStep = 1;

/**
 * [resolveUserGroupLabel] ユーザーが所属するグループ ID 配列から表示用のグループ名一覧文字列を生成します。
 * @param {{groupIds?: string[]}} u - FTP ユーザーオブジェクト
 * @returns {string} カンマ区切りのグループ名文字列（所属なしの場合は '-'）
 * @note cachedGroups からグループ名を解決し、未一致時は ID をフォールバック表示します
 */
function resolveUserGroupLabel(u) {
  const gids = u.groupIds || [];
  if (gids.length === 0) return '-';
  const map = Object.fromEntries(cachedGroups.map(g => [g.id, g.name]));
  const names = gids.map(id => map[id] || id).filter(Boolean);
  return names.length > 0 ? names.join(', ') : '-';
}

/**
 * [sortUsers] ユーザー一覧テーブルのソートキーと昇順・降順を切り替えて再描画します。
 * @param {string} key - ソート対象のフィールド名
 * @returns {void} なし
 * @note 同一キーが指定された場合は昇順と降順を反転します
 */
function sortUsers(key) {
  if (userSortKey === key) userSortAsc = !userSortAsc;
  else { userSortKey = key; userSortAsc = true; }
  renderUsersTable();
}

/**
 * [resolveLockBadgeState] アカウントロック状態から共通ピルバッジの表示文言・CSS クラス・ロック有効有無を返します。
 * @param {boolean} isLocked - ロック中フラグ
 * @param {string|null} lockedUntilUtc - 自動解除予定の UTC ISO 8601 文字列（無期限時は null）
 * @returns {{label: string, cssClass: string, isCurrentlyLocked: boolean}} バッジ状態情報
 */
function resolveLockBadgeState(isLocked, lockedUntilUtc) {
  if (!isLocked) return { label: '正常', cssClass: 'badge-pill badge-muted', isCurrentlyLocked: false };
  let label = 'ロック中(無期限)';
  if (lockedUntilUtc) {
    const ms = new Date(lockedUntilUtc).getTime() - Date.now();
    if (ms <= 0) return { label: '正常', cssClass: 'badge-pill badge-muted', isCurrentlyLocked: false };
    const totalMin = Math.max(1, Math.ceil(ms / 60000));
    const hrs = Math.floor(totalMin / 60);
    const mins = totalMin % 60;
    label = `ロック中(残り ${hrs}時間${mins}分)`;
  }
  return { label, cssClass: 'badge-pill badge-danger', isCurrentlyLocked: true };
}

/**
 * [formatLockBadgeHtml] アカウントロック状態を表す共通ピル型バッジ HTML を生成します。
 * @param {boolean} isLocked - ロック中フラグ
 * @param {string|null} lockedUntilUtc - 自動解除予定の UTC ISO 8601 文字列（無期限時は null）
 * @returns {string} HTML 断片文字列
 */
function formatLockBadgeHtml(isLocked, lockedUntilUtc) {
  const st = resolveLockBadgeState(isLocked, lockedUntilUtc);
  return `<span class="${st.cssClass}">${esc(st.label)}</span>`;
}

/**
 * [showUsersError] SCR-020 テーブル直上の赤枠エラーボックスへ箇条書きエラーを表示（または非表示クリア）します。
 * @param {string[]|string} errors - 表示するエラーメッセージ一覧（空で非表示）
 * @returns {void} なし
 */
function showUsersError(errors) {
  const box = document.getElementById('users-error-box');
  const fb = document.getElementById('users-feedback-box');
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
  if (fb) {
    fb.classList.add('hidden');
    fb.textContent = '';
  }
  box.innerHTML = unique.map(e => `<div>・${esc(e)}</div>`).join('');
  box.classList.remove('hidden');
}

/**
 * [showUsersFeedback] SCR-020 テーブル直上の成功バナーへ通知メッセージを表示（または非表示クリア）します。
 * @param {string} message - 表示する成功通知メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showUsersFeedback(message) {
  const box = document.getElementById('users-feedback-box');
  const errBox = document.getElementById('users-error-box');
  if (!box) return;
  const text = String(message || '').trim();
  if (!text) {
    box.classList.add('hidden');
    box.textContent = '';
    return;
  }
  if (errBox) {
    errBox.classList.add('hidden');
    errBox.innerHTML = '';
  }
  box.textContent = text;
  box.classList.remove('hidden');
}

/**
 * [renderUsersTable] cachedUsers を現在のソート条件で並び替え、安全な DOM API でユーザー一覧テーブルを描画します。
 * @returns {void} なし
 * @note users-tbody 要素の存在を前提とし、選択中行には selected クラスを付与します
 */
function renderUsersTable() {
  const tbody = document.getElementById('users-tbody');
  if (!tbody) return;
  const sorted = [...cachedUsers].sort((a, b) => {
    let va, vb;
    if (userSortKey === 'group') { va = resolveUserGroupLabel(a); vb = resolveUserGroupLabel(b); }
    else if (userSortKey === 'uploadedBytes' || userSortKey === 'downloadedBytes') { va = Number(a[userSortKey] || 0); vb = Number(b[userSortKey] || 0); }
    else if (userSortKey === 'isEnabled') { va = a.isEnabled ? 1 : 0; vb = b.isEnabled ? 1 : 0; }
    else if (userSortKey === 'expiresAtUtc' || userSortKey === 'lastOnlineAtUtc') {
      va = a[userSortKey] ? new Date(a[userSortKey]).getTime() : 0;
      vb = b[userSortKey] ? new Date(b[userSortKey]).getTime() : 0;
    }
    else { va = String(a[userSortKey] || '').toLowerCase(); vb = String(b[userSortKey] || '').toLowerCase(); }
    if (va < vb) return userSortAsc ? -1 : 1;
    if (va > vb) return userSortAsc ? 1 : -1;
    return 0;
  });

  tbody.replaceChildren();
  const makeCell = (label, text) => {
    const td = document.createElement('td');
    td.setAttribute('data-label', label);
    td.textContent = text;
    return td;
  };

  for (const u of sorted) {
    const tr = document.createElement('tr');
    tr.className = u.id === selectedUserId ? 'user-row selected' : 'user-row';
    tr.addEventListener('click', () => selectUserRow(u.id));
    tr.addEventListener('dblclick', () => {
      selectUserRow(u.id);
      openDetailModal();
    });

    const userTd = document.createElement('td');
    userTd.setAttribute('data-label', 'ユーザー名');
    userTd.textContent = u.username || '';
    tr.appendChild(userTd);
    tr.appendChild(makeCell('権限レベル', u.userLevel || 'Normal'));
    tr.appendChild(makeCell('グループ', resolveUserGroupLabel(u)));

    const statusTd = document.createElement('td');
    statusTd.setAttribute('data-label', '状態');
    const statusBadge = document.createElement('span');
    statusBadge.className = u.isEnabled ? 'badge-pill badge-success' : 'badge-pill badge-muted';
    statusBadge.textContent = u.isEnabled ? '有効' : '無効';
    statusTd.appendChild(statusBadge);
    tr.appendChild(statusTd);

    const expirationLabel = u.expiresAtUtc ? formatDateYmd(u.expiresAtUtc) : '無期限';
    const lastLoginLabel = u.lastOnlineAtUtc ? formatDateTimeYmdHm(u.lastOnlineAtUtc) : '-';
    tr.appendChild(makeCell('有効期限', expirationLabel));
    tr.appendChild(makeCell('最終ログイン', lastLoginLabel));
    tr.appendChild(makeCell('アップロード量', formatBytes(u.uploadedBytes)));
    tr.appendChild(makeCell('ダウンロード量', formatBytes(u.downloadedBytes)));

    const lockTd = document.createElement('td');
    lockTd.setAttribute('data-label', 'ロック状態 / 操作');
    const lockWrap = document.createElement('span');
    lockWrap.className = 'user-lock-cell';
    const lockState = resolveLockBadgeState(u.isLocked, u.lockedUntilUtc);
    const lockBadge = document.createElement('span');
    lockBadge.className = lockState.cssClass;
    lockBadge.textContent = lockState.label;
    lockWrap.appendChild(lockBadge);
    if (u.isEnabled && u.isLocked) {
      const unlockBtn = document.createElement('button');
      unlockBtn.type = 'button';
      unlockBtn.className = 'small u-st-383';
      unlockBtn.textContent = 'ロック解除';
      unlockBtn.addEventListener('click', ev => {
        ev.stopPropagation();
        void unlockFtpUser(u.id, u.username);
      });
      lockWrap.appendChild(unlockBtn);
    }
    lockTd.appendChild(lockWrap);
    tr.appendChild(lockTd);

    tbody.appendChild(tr);
  }
}

/**
 * [unlockFtpUser] ロック中の FTP ユーザーのアカウントロックを解除し一覧を更新します。
 * @param {string} id - FTP ユーザー GUID
 * @param {string} username - 表示用ユーザー名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function unlockFtpUser(id, username) {
  const r = await api('/api/v1/ftp/users/' + encodeURIComponent(id) + '/unlock', 'POST');
  if (!r.ok) {
    showUsersError(extractApiErrorList(r));
    return;
  }
  await loadUsers();
  showUsersFeedback(`ユーザー '${username}' のロックを解除しました。`);
}

/**
 * [selectUserRow] 指定した ID のユーザー行を選択状態にし、一覧テーブルのハイライトを更新します。
 * @param {string} id - 選択するユーザーの ID
 * @returns {void} なし
 */
function selectUserRow(id) {
  selectedUserId = id;
  renderUsersTable();
}

/**
 * [loadUsers] ユーザー一覧とグループ一覧を並列取得し、再読込ボタン制御・キャッシュ・一覧テーブルおよび完了フィードバックを更新します。
 * @param {{showReloadFeedback?: boolean, clearMessages?: boolean}} [options={}] - 表示制御オプション
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 選択中ユーザーが一覧から消えた場合は selectedUserId をリセットします
 */
async function loadUsers(options = {}) {
  const showReloadFeedback = !!(options && options.showReloadFeedback);
  const clearMessages = !!(options && options.clearMessages);
  if (clearMessages || showReloadFeedback) {
    showUsersError([]);
    showUsersFeedback('');
  }
  const btn = document.getElementById('btn-users-reload');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '読込中...';
  }
  try {
    const [uRes, gRes] = await Promise.all([api('/api/v1/users'), api('/api/v1/groups')]);
    if (gRes.ok && Array.isArray(gRes.data)) cachedGroups = gRes.data;
    if (!uRes.ok || !Array.isArray(uRes.data)) {
      const errs = extractApiErrorList(uRes);
      showUsersError(errs.length > 0 ? errs : ['FTPユーザー一覧の取得に失敗しました。']);
      document.getElementById('users-tbody')?.replaceChildren();
      return;
    }
    cachedUsers = uRes.data;
    if (selectedUserId && !cachedUsers.some(u => u.id === selectedUserId)) selectedUserId = null;
    renderUsersTable();
    if (showReloadFeedback) {
      const updatedTime = formatDisplayDateTime(new Date().toISOString(), 'time-sec');
      showUsersFeedback(`FTPユーザー一覧を更新しました(${updatedTime})`);
    }
  } catch (ex) {
    showUsersError([`FTPユーザー一覧の取得に失敗しました: ${ex?.message || ex}`]);
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = '再読み込み';
    }
  }
}

/**
 * [deleteSelectedUser] 選択中の FTP ユーザーを確認ダイアログ後に削除し、一覧を再読み込みします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteSelectedUser() {
  if (!selectedUserId) {
    showUsersError('操作対象のユーザーを選択してください。');
    return;
  }
  const u = cachedUsers.find(x => x.id === selectedUserId);
  const targetName = u ? u.username : selectedUserId;
  if (!confirm(`ユーザー '${targetName}' を削除しますか？`)) return;
  const r = await api(`/api/v1/users/${selectedUserId}`, 'DELETE');
  if (!r.ok) {
    showUsersError(extractApiErrorList(r));
    return;
  }
  selectedUserId = null;
  await loadUsers();
  showUsersFeedback(`ユーザー '${targetName}' を削除しました。`);
}

/**
 * [setSelectedUserEnabled] 選択中 FTP ユーザーの有効・無効状態（許可/禁止）を更新します。
 * @param {boolean} enabled - 有効化する場合は true、無効化する場合は false
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function setSelectedUserEnabled(enabled) {
  if (!selectedUserId) {
    showUsersError('操作対象のユーザーを選択してください。');
    return;
  }
  const u = cachedUsers.find(x => x.id === selectedUserId);
  const targetName = u ? u.username : selectedUserId;
  const r = await api(`/api/v1/users/${selectedUserId}/status`, 'PATCH', { isEnabled: enabled });
  if (!r.ok) {
    showUsersError(extractApiErrorList(r));
    return;
  }
  await loadUsers();
  showUsersFeedback(enabled
    ? `ユーザー '${targetName}' を有効にしました。`
    : `ユーザー '${targetName}' を無効にしました。`);
}

/**
 * [populateGroupSelect] 指定した select 要素へグループ選択肢を描画します。
 * @param {string} selectId - 対象の select 要素 ID
 * @param {string} selectedGid - 初期選択するグループ ID
 * @returns {void} なし
 * @note cachedGroups の内容を基に選択肢を生成します
 */
function populateGroupSelect(selectId, selectedGid) {
  const sel = document.getElementById(selectId);
  const opts = ['<option value="">- (グループなし) -</option>'];
  for (const g of cachedGroups) {
    const s = g.id === selectedGid ? 'selected' : '';
    opts.push(`<option value="${esc(g.id)}" ${s}>${esc(g.name)}</option>`);
  }
  sel.innerHTML = opts.join('');
}

// 4-Step Add Wizard
/**
 * [openAddWizard] 新規 FTP ユーザー作成用の 4 ステップウィザードモーダルを初期化して開きます。
 * @returns {void} なし
 * @note add-wizard-modal および各入力要素の存在を前提とします
 */
function openAddWizard() {
  wizStep = 1;
  document.getElementById('wiz-user').value = '';
  document.getElementById('wiz-pass').value = '';
  document.getElementById('wiz-new-group').value = '';
  document.getElementById('wiz-home').value = '/';
  document.getElementById('wiz-home').disabled = true;
  document.querySelector('input[name="wiz-lvl"][value="Normal"]').checked = true;
  document.querySelector('input[name="wiz-fs"][value="default"]').checked = true;
  document.getElementById('wiz-ignore-ip').checked = false;
  document.getElementById('wiz-ignore-max').checked = false;
  document.getElementById('wiz-bw-enable').checked = false;
  document.getElementById('wiz-bw-kbps').value = '0';
  document.getElementById('wiz-bw-kbps').disabled = true;
  document.getElementById('wiz-temp-account').checked = false;
  document.getElementById('wiz-err').textContent = '';
  populateGroupSelect('wiz-group-select', '');
  updateWizStepUi();
  document.getElementById('add-wizard-modal').classList.remove('hidden');
}
/**
 * [closeAddWizard] 新規 FTP ユーザー作成ウィザードモーダルを閉じます。
 * @returns {void} なし
 * @note add-wizard-modal 要素の存在を前提とします
 */
function closeAddWizard() { document.getElementById('add-wizard-modal').classList.add('hidden'); }
/**
 * [toggleWizFs] ユーザー追加ウィザードのホームディレクトリ設定方式に応じてパス入力欄の有効状態を切り替えます。
 * @returns {void} なし
 * @note default 選択時はホームパスを '/' にリセットして入力不可にします
 */
function toggleWizFs() {
  const custom = document.querySelector('input[name="wiz-fs"]:checked').value === 'custom';
  document.getElementById('wiz-home').disabled = !custom;
  if (!custom) document.getElementById('wiz-home').value = '/';
}
/**
 * [generateRandomFtpPassword] 暗号学的乱数を用いて 14 文字の FTP ユーザーパスワードを生成します。
 * @returns {string} 生成されたパスワード文字列
 */
function generateRandomFtpPassword() {
  const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%';
  const buf = new Uint32Array(14);
  crypto.getRandomValues(buf);
  let pwd = '';
  for (let i = 0; i < buf.length; i++) pwd += chars[buf[i] % chars.length];
  return pwd;
}

/**
 * [autoGenerateWizardPassword] ユーザー追加ウィザード用のランダムパスワードを暗号学的乱数で生成し入力欄へ設定します。
 * @returns {void} なし
 * @note crypto.getRandomValues と wiz-pass 要素の存在を前提とします
 */
function autoGenerateWizardPassword() {
  document.getElementById('wiz-pass').value = generateRandomFtpPassword();
  clearAddWizardError();
}

/**
 * [autoGenerateDetailPassword] FTPユーザー詳細編集モーダル用のランダムパスワードを生成し入力欄へ設定します。
 * @returns {void} なし
 * @note det-pass 要素の存在を前提とします
 */
function autoGenerateDetailPassword() {
  const el = document.getElementById('det-pass');
  if (!el) return;
  el.value = generateRandomFtpPassword();
  el.focus();
  el.select?.();
}
/**
 * [updateWizStepUi] ユーザー追加ウィザードの現在のステップ番号に応じて各ステップ領域とナビゲーションボタンを更新します。
 * @returns {void} なし
 * @note wiz-step-1〜4 および関連ボタン要素の存在を前提とします
 */
function updateWizStepUi() {
  for (let i = 1; i <= 4; i++) document.getElementById(`wiz-step-${i}`).classList.toggle('hidden', i !== wizStep);
  document.getElementById('wiz-step-label').textContent = `Step ${wizStep} / 4`;
  document.getElementById('wiz-btn-prev').disabled = wizStep === 1;
  document.getElementById('wiz-btn-next').classList.toggle('hidden', wizStep === 4);
  document.getElementById('wiz-btn-finish').classList.toggle('hidden', wizStep !== 4);
}
/**
 * [clearAddWizardError] 新規 FTP ユーザー追加ウィザードのエラー表示をクリアします。
 * @returns {void} なし
 */
function clearAddWizardError() {
  const errEl = document.getElementById('wiz-err');
  if (errEl) errEl.textContent = '';
}

/**
 * [validateAddWizardStep1] 新規 FTP ユーザー追加ウィザード Step 1 の入力値をバックエンド仕様と同一ルールで検証します。
 * @returns {{ fieldId: string, message: string } | null} エラー情報（問題ない場合は null）
 */
function validateAddWizardStep1() {
  const rawUser = v('wiz-user');
  const trimmedUser = rawUser.trim();
  const hasControlChar = str => /[\u0000-\u001F\u007F]/.test(str);

  if (!trimmedUser) {
    return { fieldId: 'wiz-user', message: 'ユーザー名は必須です。' };
  }
  if (hasControlChar(rawUser)) {
    return { fieldId: 'wiz-user', message: 'ユーザー名に制御文字は使用できません。' };
  }
  if (trimmedUser.length < 1 || trimmedUser.length > 128) {
    return { fieldId: 'wiz-user', message: 'ユーザー名は 1〜128 文字で入力してください。' };
  }
  if (!/^[a-zA-Z0-9._-]+$/.test(trimmedUser)) {
    return { fieldId: 'wiz-user', message: 'ユーザー名は半角英数字および記号 (._-) のみ使用できます。' };
  }
  const lowerUser = trimmedUser.toLowerCase();
  if (lowerUser === 'anonymous' || lowerUser === 'ftp') {
    return { fieldId: 'wiz-user', message: "ユーザー名 'anonymous' および 'ftp' は匿名ログイン禁止のため使用できません。" };
  }

  const pwd = v('wiz-pass');
  if (pwd.length < 8) {
    return { fieldId: 'wiz-pass', message: 'パスワードは 8 文字以上で入力してください。' };
  }
  if (pwd.length > 128) {
    return { fieldId: 'wiz-pass', message: 'パスワードは 128 文字以下で入力してください。' };
  }

  const rawGroup = v('wiz-new-group');
  const trimmedGroup = rawGroup.trim();
  if (trimmedGroup.length > 0) {
    if (hasControlChar(rawGroup)) {
      return { fieldId: 'wiz-new-group', message: 'グループ名に使用できない制御文字が含まれています。' };
    }
    if (trimmedGroup.length > 128) {
      return { fieldId: 'wiz-new-group', message: 'グループ名は 128 文字以内で入力してください。' };
    }
  }

  return null;
}

(function initAddWizardStep1Listeners() {
  for (const id of ['wiz-user', 'wiz-pass', 'wiz-new-group']) {
    const el = document.getElementById(id);
    if (el) el.addEventListener('input', clearAddWizardError);
  }
})();

/**
 * [wizPrev] ユーザー追加ウィザードのステップを 1 つ前へ戻します。
 * @returns {void} なし
 * @note ステップ 1 の場合は何もしません
 */
function wizPrev() {
  clearAddWizardError();
  if (wizStep > 1) { wizStep--; updateWizStepUi(); }
}
/**
 * [wizNext] ユーザー追加ウィザードの現在ステップを検証し、問題なければ次のステップへ進みます。
 * @returns {void} なし
 * @note ステップ 1 ではユーザー名（文字種・長さ・予約名）・パスワード（8〜128 文字）・新規グループ名（任意）を検証します
 */
function wizNext() {
  clearAddWizardError();
  if (wizStep === 1) {
    const err = validateAddWizardStep1();
    if (err) {
      const errEl = document.getElementById('wiz-err');
      if (errEl) errEl.textContent = err.message;
      const targetEl = document.getElementById(err.fieldId);
      if (targetEl && typeof targetEl.focus === 'function') targetEl.focus();
      return;
    }
  }
  if (wizStep < 4) { wizStep++; updateWizStepUi(); }
}
/**
 * [finishAddWizard] ウィザードの入力内容で必要に応じた新規グループ作成と FTP ユーザー作成を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 完了後はモーダルを閉じ、ユーザー一覧を再取得して作成ユーザーを選択状態にします
 */
async function finishAddWizard() {
  document.getElementById('wiz-err').textContent = '';
  let gid = v('wiz-group-select');
  const newGrp = v('wiz-new-group').trim();
  if (newGrp) {
    const gr = await api('/api/v1/groups', 'POST', { name: newGrp, description: '', isEnabled: true });
    if (!gr.ok) { document.getElementById('wiz-err').textContent = extractApiError(gr); return; }
    gid = gr.data.id;
  }
  const bwEnabled = document.getElementById('wiz-bw-enable').checked;
  const kbps = bwEnabled ? Number(v('wiz-bw-kbps') || 0) : 0;
  const isTemp = document.getElementById('wiz-temp-account').checked;
  const expiresAtUtc = isTemp ? new Date(Date.now() + 3 * 86400 * 1000).toISOString() : null;
  const lvl = document.querySelector('input[name="wiz-lvl"]:checked').value;
  const home = document.querySelector('input[name="wiz-fs"]:checked').value === 'custom' ? (v('wiz-home').trim() || '/') : '/';
  const r = await api('/api/v1/users', 'POST', {
    username: v('wiz-user').trim(),
    password: v('wiz-pass'),
    isEnabled: true,
    homeVirtualPath: home || '/',
    maxConcurrentSessions: 0,
    maxConcurrentTransfers: 0,
    bandwidthLimitBps: kbps * 1024,
    groupIds: gid ? [gid] : null,
    groupId: gid || null,
    userLevel: lvl || 'Normal',
    expiresAtUtc: expiresAtUtc || null,
    uploadSpeedLimitKbps: kbps,
    downloadSpeedLimitKbps: kbps,
    ignoreIpCheck: document.getElementById('wiz-ignore-ip').checked,
    ignoreMaxUsersLimit: document.getElementById('wiz-ignore-max').checked,
    allowedIpPatterns: [],
    memo: ''
  });
  if (!r.ok) { document.getElementById('wiz-err').textContent = extractApiError(r); return; }
  closeAddWizard();
  await loadUsers();
  selectUserRow(r.data.id);
  showUsersFeedback(`ユーザー '${r.data.username}' を作成しました。`);
}

// Group Modal
/**
 * [showGroupModalError] グループ管理モーダル内の赤枠エラーボックスへ箇条書きエラーを表示（または非表示クリア）します。
 * @param {string[]|string} errors - 表示するエラーメッセージ一覧（空で非表示）
 * @returns {void} なし
 */
function showGroupModalError(errors) {
  const box = document.getElementById('group-modal-error');
  const fb = document.getElementById('group-modal-feedback');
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
  if (fb) {
    fb.classList.add('hidden');
    fb.textContent = '';
  }
  box.innerHTML = unique.map(e => `<div>・${esc(e)}</div>`).join('');
  box.classList.remove('hidden');
}

/**
 * [showGroupModalFeedback] グループ管理モーダル内の成功バナーへ通知メッセージを表示（または非表示クリア）します。
 * @param {string} message - 表示する成功メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showGroupModalFeedback(message) {
  const box = document.getElementById('group-modal-feedback');
  const errBox = document.getElementById('group-modal-error');
  if (!box) return;
  const text = String(message || '').trim();
  if (!text) {
    box.classList.add('hidden');
    box.textContent = '';
    return;
  }
  if (errBox) {
    errBox.classList.add('hidden');
    errBox.innerHTML = '';
  }
  box.textContent = text;
  box.classList.remove('hidden');
}

/**
 * [openGroupModal] 選択中ユーザーの所属グループ編集・グループ管理モーダルを開きます。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note ユーザー未選択時はインラインエラーを表示してモーダルを開きません
 */
async function openGroupModal() {
  if (!selectedUserId) {
    showUsersError('操作対象のユーザーを選択してください。');
    return;
  }
  showGroupModalError([]);
  showGroupModalFeedback('');
  const u = cachedUsers.find(x => x.id === selectedUserId);
  document.getElementById('grp-target-user').textContent = u ? u.username : '';
  await renderGroupModalTable(u ? (u.groupIds || [])[0] || '' : '');
  document.getElementById('group-modal').classList.remove('hidden');
}
/**
 * [closeGroupModal] グループ管理モーダルを閉じ、モーダル内のメッセージをクリアします。
 * @returns {void} なし
 * @note group-modal 要素の存在を前提とします
 */
function closeGroupModal() {
  showGroupModalError([]);
  showGroupModalFeedback('');
  document.getElementById('group-modal').classList.add('hidden');
}
/**
 * [renderGroupModalTable] 最新のグループ一覧を取得し、グループ管理モーダル内のセレクトボックスと説明付き一覧テーブルを描画します。
 * @param {string} selectedGid - セレクトボックスで初期選択するグループ ID
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note cachedUsers から各グループのメンバー数を集計して表示します
 */
async function renderGroupModalTable(selectedGid) {
  const gRes = await api('/api/v1/groups');
  if (!gRes.ok) {
    showGroupModalError(extractApiErrorList(gRes));
  } else if (Array.isArray(gRes.data)) {
    cachedGroups = gRes.data;
  }
  populateGroupSelect('grp-user-select', selectedGid);
  const memberCounts = {};
  for (const u of cachedUsers) for (const gid of (u.groupIds || [])) memberCounts[gid] = (memberCounts[gid] || 0) + 1;
  const tbody = document.getElementById('groups-tbody');
  if (!tbody) return;
  while (tbody.firstChild) tbody.removeChild(tbody.firstChild);
  const canEdit = currentRole === 'Operator' || currentRole === 'SuperAdmin';
  for (const g of cachedGroups) {
    const tr = document.createElement('tr');

    const tdName = document.createElement('td');
    tdName.setAttribute('data-label', 'グループ名');
    tdName.textContent = g.name || '';
    tr.appendChild(tdName);

    const tdDesc = document.createElement('td');
    tdDesc.setAttribute('data-label', '説明');
    const descDiv = document.createElement('div');
    descDiv.textContent = (g.description || '').trim() || '-';
    tdDesc.appendChild(descDiv);
    if (typeof formatGroupAccessSummary === 'function') {
      const sumDiv = document.createElement('div');
      sumDiv.className = 'muted ac-group-summary';
      sumDiv.textContent = formatGroupAccessSummary(g);
      tdDesc.appendChild(sumDiv);
    }
    tr.appendChild(tdDesc);

    const tdCount = document.createElement('td');
    tdCount.setAttribute('data-label', 'メンバー数');
    tdCount.textContent = String(memberCounts[g.id] || 0);
    tr.appendChild(tdCount);

    const tdOps = document.createElement('td');
    tdOps.setAttribute('data-label', '操作');
    const opsWrap = document.createElement('div');
    opsWrap.className = 'ac-row-actions';
    const editBtn = document.createElement('button');
    editBtn.type = 'button';
    editBtn.className = 'small';
    editBtn.textContent = '編集';
    editBtn.disabled = !canEdit;
    editBtn.addEventListener('click', () => {
      if (typeof openGroupEditModal === 'function') openGroupEditModal(g.id);
    });
    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.className = 'danger small';
    delBtn.textContent = '削除';
    delBtn.disabled = !canEdit;
    delBtn.addEventListener('click', () => { void deleteGroupFromModal(g.id, g.name); });
    opsWrap.appendChild(editBtn);
    opsWrap.appendChild(delBtn);
    tdOps.appendChild(opsWrap);
    tr.appendChild(tdOps);

    tbody.appendChild(tr);
  }
}
/**
 * [applyUserGroupChange] 選択中ユーザーの所属グループ変更を API へ保存し、モーダル内および一覧へ結果を通知します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note selectedUserId が未設定の場合は何もしません
 */
async function applyUserGroupChange() {
  if (!selectedUserId) return;
  showGroupModalError([]);
  showGroupModalFeedback('');
  const u = cachedUsers.find(x => x.id === selectedUserId);
  const targetName = u ? u.username : selectedUserId;
  const gid = v('grp-user-select');
  const r = await api(`/api/v1/users/${selectedUserId}/groups`, 'PUT', { groupIds: gid ? [gid] : [] });
  if (!r.ok) {
    showGroupModalError(extractApiErrorList(r));
    return;
  }
  const grp = cachedGroups.find(g => g.id === gid);
  const msg = grp
    ? `ユーザー '${targetName}' の所属グループを '${grp.name}' に変更しました。`
    : `ユーザー '${targetName}' の所属グループを解除しました。`;
  await loadUsers();
  await renderGroupModalTable(gid);
  showGroupModalFeedback(msg);
  showUsersFeedback(msg);
}
/**
 * [createGroupFromModal] グループ管理モーダルの入力欄から新規グループ（説明含む）を作成し、一覧テーブルと結果メッセージを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function createGroupFromModal() {
  showGroupModalError([]);
  showGroupModalFeedback('');
  const name = v('g-name').trim();
  const description = v('g-desc').trim();
  if (!name) {
    showGroupModalError('グループ名を入力してください。');
    return;
  }
  const r = await api('/api/v1/groups', 'POST', { name, description, isEnabled: true, failOnDuplicate: true });
  if (!r.ok) {
    showGroupModalError(extractApiErrorList(r));
    return;
  }
  const createdName = r.data?.name || name;
  document.getElementById('g-name').value = '';
  document.getElementById('g-desc').value = '';
  await loadUsers();
  await renderGroupModalTable(v('grp-user-select'));
  showGroupModalFeedback(`グループ '${createdName}' を作成しました。`);
}
/**
 * [deleteGroupFromModal] 指定した ID のグループを削除し、ユーザー一覧とグループモーダルを再描画して通知を表示します。
 * @param {string} gid - 削除対象のグループ ID
 * @param {string} [gname=''] - 表示用のグループ名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteGroupFromModal(gid, gname = '') {
  showGroupModalError([]);
  showGroupModalFeedback('');
  const resolvedName = gname || cachedGroups.find(g => g.id === gid)?.name || gid;
  const r = await api(`/api/v1/groups/${encodeURIComponent(gid)}`, 'DELETE');
  if (!r.ok) {
    showGroupModalError(extractApiErrorList(r));
    return;
  }
  const nextGid = v('grp-user-select') === gid ? '' : v('grp-user-select');
  await loadUsers();
  await renderGroupModalTable(nextGid);
  showGroupModalFeedback(`グループ '${resolvedName}' を削除しました。`);
}

// 2-Column User Management Detail Modal
/**
 * [openDetailModal] 選択中ユーザーの詳細設定モーダルを開き、ユーザー切替選択肢と詳細フィールドを読み込みます。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note ユーザー未選択時はインラインエラーを表示してモーダルを開きません
 */
async function openDetailModal() {
  if (!selectedUserId) {
    showUsersError('操作対象のユーザーを選択してください。');
    return;
  }
  const sw = document.getElementById('det-user-switch');
  sw.innerHTML = cachedUsers.map(u => `<option value="${esc(u.id)}" ${u.id === selectedUserId ? 'selected' : ''}>${esc(u.username)}</option>`).join('');
  await loadDetailFields(selectedUserId);
  document.getElementById('detail-modal').classList.remove('hidden');
}
/**
 * [closeDetailModal] ユーザー詳細設定モーダルを閉じます。
 * @returns {void} なし
 * @note detail-modal 要素の存在を前提とします
 */
function closeDetailModal() {
  if (typeof resetUserSshKeyForm === 'function') resetUserSshKeyForm();
  document.getElementById('detail-modal').classList.add('hidden');
}
/**
 * [switchDetailUser] 詳細モーダル内で表示対象ユーザーを切り替え、一覧選択状態と詳細フィールドを更新します。
 * @param {string} uid - 切り替え先のユーザー ID
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 特になし
 */
async function switchDetailUser(uid) {
  selectedUserId = uid;
  renderUsersTable();
  await loadDetailFields(uid);
}
/**
 * [loadDetailFields] 指定ユーザーの詳細情報・IP パターン・関連マウント/ACL サマリーを取得してモーダルへ反映します。
 * @param {string} uid - 対象ユーザーの ID
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note cachedUsers に該当ユーザーが存在しない場合は何もしません
 */
async function loadDetailFields(uid) {
  const u = cachedUsers.find(x => x.id === uid);
  if (!u) return;
  document.getElementById('det-err').textContent = '';
  document.getElementById('det-pass').value = '';
  document.getElementById('det-last-online').textContent = u.lastOnlineAtUtc ? formatDateTimeYmdHm(u.lastOnlineAtUtc) : '-';
  populateGroupSelect('det-group-select', (u.groupIds || [])[0] || '');
  document.getElementById('det-level').value = u.userLevel || 'Normal';
  document.getElementById('det-memo').value = u.memo || '';
  const hasExp = !!u.expiresAtUtc;
  document.getElementById('det-exp-enable').checked = hasExp;
  document.getElementById('det-exp-date').disabled = !hasExp;
  document.getElementById('det-exp-date').value = hasExp ? new Date(u.expiresAtUtc).toISOString().slice(0, 10) : '';
  document.getElementById('det-enabled').checked = !!u.isEnabled;
  document.getElementById('det-ignore-ip').checked = !!u.ignoreIpCheck;
  document.getElementById('det-ignore-max').checked = !!u.ignoreMaxUsersLimit;
  document.getElementById('det-dl-kbps').value = u.downloadSpeedLimitKbps || 0;
  document.getElementById('det-ul-kbps').value = u.uploadSpeedLimitKbps || 0;
  const detMaxConn = document.getElementById('det-max-concurrent');
  if (detMaxConn) detMaxConn.value = String(u.maxConcurrentConnections ?? 0);
  document.getElementById('det-up-bytes').textContent = formatBytes(u.uploadedBytes);
  document.getElementById('det-down-bytes').textContent = formatBytes(u.downloadedBytes);
  const canEdit = currentRole === 'Operator' || currentRole === 'SuperAdmin';
  if (typeof getUserIpRulesEditor === 'function') {
    const ipEd = getUserIpRulesEditor();
    ipEd.setReadOnly(!canEdit);
    ipEd.setRules(u.ipAccessRules || []);
  }
  if (typeof getUserScheduleEditor === 'function') {
    const schedEd = getUserScheduleEditor();
    schedEd.setReadOnly(!canEdit);
    schedEd.setSchedule(u.accessSchedule || null);
  }
  const customFs = u.homeVirtualPath && u.homeVirtualPath !== '/';
  document.querySelector(`input[name="det-fs"][value="${customFs ? 'custom' : 'default'}"]`).checked = true;
  document.getElementById('det-home').value = u.homeVirtualPath || '/';
  document.getElementById('det-home').disabled = !customFs;
  const [mRes, aRes] = await Promise.all([api('/api/v1/mounts'), api('/api/v1/acls')]);
  const userAcls = (aRes.ok && Array.isArray(aRes.data)) ? aRes.data.filter(a => a.principalId === u.id || (u.groupIds || []).includes(a.principalId)) : [];
  const mounts = (mRes.ok && Array.isArray(mRes.data)) ? mRes.data.map(m => `${m.virtualPath} (${m.isReadOnly ? 'RO' : 'RW'})`) : [];
  document.getElementById('det-vfs-summary').textContent = `Mounts: ${mounts.join(', ') || 'None'}\nACL Rules: ${userAcls.length}`;
  if (typeof loadUserSshKeys === 'function') void loadUserSshKeys(uid);
}
/**
 * [toggleDetFs] ユーザー詳細モーダルのホームパス設定方式に応じて入力欄の有効状態を切り替え、既定時は '/' へ戻します。
 * @returns {void} なし
 * @note name="det-fs" のラジオボタンと det-home 要素の存在を前提とします
 */
function toggleDetFs() {
  const custom = document.querySelector('input[name="det-fs"]:checked').value === 'custom';
  document.getElementById('det-home').disabled = !custom;
  if (!custom) document.getElementById('det-home').value = '/';
}
/**
 * [inlineCreateGroupInDetail] ユーザー詳細モーダル上からプロンプト入力で新規グループを作成し、選択肢へ即座に反映します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note キャンセルまたは空文字入力時は API を呼び出しません
 */
async function inlineCreateGroupInDetail() {
  const name = prompt('新規グループ名を入力してください:');
  if (!name || !name.trim()) return;
  const gr = await api('/api/v1/groups', 'POST', { name: name.trim(), description: '', isEnabled: true });
  if (gr.ok) {
    const gRes = await api('/api/v1/groups');
    if (gRes.ok && Array.isArray(gRes.data)) cachedGroups = gRes.data;
    populateGroupSelect('det-group-select', gr.data.id);
  }
}
/**
 * [resetDetailTransferStats] 選択中ユーザーの累計転送量統計をリセットし、画面表示とユーザー一覧を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note selectedUserId が未設定の場合は何もしません
 */
async function resetDetailTransferStats() {
  if (!selectedUserId) return;
  const r = await api(`/api/v1/users/${selectedUserId}/reset-stats`, 'POST');
  if (r.ok) {
    document.getElementById('det-up-bytes').textContent = '0.00 KB';
    document.getElementById('det-down-bytes').textContent = '0.00 KB';
    await loadUsers();
  }
}
/**
 * [jumpToAclFromDetail] ユーザー詳細モーダルを閉じて VFS・ACL 管理画面（SCR-030）へ遷移し ACL 詳細を開きます。
 * @returns {void} なし
 * @note 遷移と同時に loadMounts() と loadAcls() を非同期で開始します
 */
function jumpToAclFromDetail() {
  closeDetailModal();
  showScreen('SCR-030');
  loadMounts();
  loadAcls();
  document.getElementById('vfs-acl-details').open = true;
}
/**
 * [saveDetailModal] ユーザー詳細モーダルの編集内容を API へ保存し、一覧を再読み込みします。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 有効期限日は UTC の 23:59:59 として ISO 文字列に変換して送信します
 */
async function saveDetailModal() {
  const u = cachedUsers.find(x => x.id === selectedUserId);
  if (!u) return;
  const expEnabled = document.getElementById('det-exp-enable').checked;
  const expDate = v('det-exp-date');
  const expiresAtUtc = expEnabled && expDate ? new Date(expDate + 'T23:59:59Z').toISOString() : null;
  const gid = v('det-group-select');
  const dlKbps = Number(v('det-dl-kbps') || 0);
  const ulKbps = Number(v('det-ul-kbps') || 0);
  const home = document.querySelector('input[name="det-fs"]:checked').value === 'custom' ? (v('det-home').trim() || '/') : '/';
  const r = await api(`/api/v1/users/${u.id}`, 'PUT', {
    username: u.username,
    password: v('det-pass') || null,
    isEnabled: document.getElementById('det-enabled').checked,
    homeVirtualPath: home,
    maxConcurrentSessions: u.maxConcurrentSessions || 0,
    maxConcurrentTransfers: u.maxConcurrentTransfers || 0,
    bandwidthLimitBps: Math.max(dlKbps, ulKbps) * 1024,
    groupIds: gid ? [gid] : [],
    userLevel: v('det-level'),
    expiresAtUtc,
    uploadSpeedLimitKbps: ulKbps,
    downloadSpeedLimitKbps: dlKbps,
    ignoreIpCheck: document.getElementById('det-ignore-ip').checked,
    ignoreMaxUsersLimit: document.getElementById('det-ignore-max').checked,
    allowedIpPatterns: [],
    maxConcurrentConnections: Math.max(0, Math.min(10000, parseInt(v('det-max-concurrent') || '0', 10) || 0)),
    ipAccessRules: typeof getUserIpRulesEditor === 'function' ? getUserIpRulesEditor().getRules() : [],
    accessSchedule: typeof getUserScheduleEditor === 'function' ? getUserScheduleEditor().getSchedule() : null,
    memo: v('det-memo'),
    resetTransferStats: false
  });
  if (!r.ok) { document.getElementById('det-err').textContent = extractApiError(r); return; }
  closeDetailModal();
  await loadUsers();
  selectUserRow(u.id);
  showUsersFeedback(`ユーザー '${u.username}' の設定を保存しました。`);
}
