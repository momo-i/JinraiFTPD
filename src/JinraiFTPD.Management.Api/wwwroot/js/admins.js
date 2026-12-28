/**
 * @file admins.js
 * @description 管理者アカウント管理・パスワード変更・アクティブセッション管理・パスキー管理
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-29
 */

let pendingAdminPasswordTarget = null;

/**
 * [formatAdminRoleLabel] 管理者ロール識別子（SuperAdmin / Operator / Auditor）を日本語表示名へ変換します。
 * @param {string} role - 内部ロール識別子
 * @returns {string} 日本語ロール表示名
 */
function formatAdminRoleLabel(role) {
  const normalized = String(role || '').trim();
  if (normalized === 'SuperAdmin') return '最高管理者';
  if (normalized === 'Operator') return '運用管理者';
  if (normalized === 'Auditor') return '監査閲覧者';
  return normalized;
}

/**
 * [validateAdminPasswordPolicy] 管理者作成・パスワード変更時のパスワードポリシー要件をクライアント側で検証します。
 * @param {string} password - 検証対象のパスワード
 * @param {string} username - 対象管理者のユーザー名
 * @returns {string[]} 日本語エラーメッセージ一覧（適合時は空配列）
 */
function validateAdminPasswordPolicy(password, username) {
  if (!password) {
    return ['パスワードを入力してください。'];
  }
  const errors = [];
  if (/[\x00-\x1f\x7f]/.test(password)) {
    errors.push('パスワードに制御文字は使用できません。');
  }
  if (/\s/.test(password)) {
    errors.push('パスワードに空白文字は使用できません。');
  }
  if (password.length < 12) {
    errors.push('パスワードは 12 文字以上で入力してください。');
  } else if (password.length > 128) {
    errors.push('パスワードは 128 文字以内で入力してください。');
  }
  let classes = 0;
  if (/[A-Z]/.test(password)) classes++;
  if (/[a-z]/.test(password)) classes++;
  if (/[0-9]/.test(password)) classes++;
  if (/[^A-Za-z0-9\s]/.test(password)) classes++;
  if (classes < 3) {
    errors.push('パスワードには英大文字(A-Z)・英小文字(a-z)・数字(0-9)・記号のうち 3 種類以上を含めてください。');
  }
  const trimmedUser = String(username || '').trim();
  if (trimmedUser && password.toLowerCase() === trimmedUser.toLowerCase()) {
    errors.push('パスワードにユーザー名と同じ文字列は設定できません。');
  }
  return errors;
}

/**
 * [showAdminUsersError] 管理者アカウント管理セクション内の赤枠インラインエラーボックスを表示またはクリアします。
 * @param {string[]|string} errors - 表示するエラー一覧（空で非表示）
 * @returns {void} なし
 */
function showAdminUsersError(errors) {
  const box = document.getElementById('admin-users-error');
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
 * [showAdminUsersFeedback] 管理者アカウント管理セクション内の成功通知メッセージを表示またはクリアします。
 * @param {string} message - 表示する通知メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showAdminUsersFeedback(message) {
  const box = document.getElementById('admin-users-feedback');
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
 * [showAdminPasswordModalError] パスワード変更モーダル内の赤枠インラインエラーボックスを表示またはクリアします。
 * @param {string[]|string} errors - 表示するエラー一覧（空で非表示）
 * @returns {void} なし
 */
function showAdminPasswordModalError(errors) {
  const box = document.getElementById('admin-pw-modal-error');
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
 * [loadAdmins] 管理ユーザー一覧 API を呼び出し、一覧テーブルと日本語ロール表示・操作ボタンを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadAdmins() {
  const panel = document.getElementById('scr042-admin-users-panel');
  const isSuperAdmin = currentRole === 'SuperAdmin';
  if (panel) panel.classList.toggle('hidden', !isSuperAdmin);
  if (!isSuperAdmin) return;
  const r = await api('/api/v1/admin-users');
  const tbody = document.getElementById('admins-tbody');
  if (!tbody) return;
  if (!r.ok) {
    showAdminUsersError(extractApiErrorList(r));
    tbody.innerHTML = '';
    return;
  }
  const list = Array.isArray(r.data) ? r.data : [];
  const superAdminCount = list.filter(x => x.role === 'SuperAdmin').length;
  const selfLower = String(currentUsername || '').trim().toLowerCase();
  tbody.innerHTML = list.map(a => {
    const username = String(a.username || '');
    const isSelf = !!selfLower && username.toLowerCase() === selfLower;
    const isLastSuper = a.role === 'SuperAdmin' && superAdminCount <= 1;
    const canUnlock = isSuperAdmin && !!a.isLocked;
    const canDelete = isSuperAdmin && !isSelf && !isLastSuper;
    const unlockAttr = canUnlock ? '' : 'disabled';
    let deleteTitle = '';
    if (isSelf) {
      deleteTitle = '現在ログイン中の自分自身のアカウントは削除できません。';
    } else if (isLastSuper) {
      deleteTitle = '最高管理者が 1 名のみのため削除できません。';
    }
    const deleteAttr = canDelete ? '' : `disabled title="${esc(deleteTitle)}"`;
    return `<tr>
      <td data-label="ユーザー名">${esc(username)}</td>
      <td data-label="ロール">${esc(formatAdminRoleLabel(a.role || ''))}</td>
      <td data-label="TOTP">${a.totpEnabled ? '有効' : '無効'}</td>
      <td data-label="失敗回数">${esc(String(a.failedLoginCount ?? 0))}</td>
      <td data-label="ロック状態">${formatLockBadgeHtml(!!a.isLocked, a.lockedUntilUtc)}</td>
      <td data-label="操作" class="admin-row-actions" style="white-space:nowrap;">
        <button type="button" class="small" ${unlockAttr} onclick="unlockAdminUser(${escJsAttr(a.id)}, ${escJsAttr(username)})">ロック解除</button>
        <button type="button" class="small" style="margin-left:4px;" onclick="openAdminPasswordModal(${escJsAttr(a.id)}, ${escJsAttr(username)})">パスワード変更</button>
        <button type="button" class="small danger" style="margin-left:4px;" ${deleteAttr} onclick="deleteAdminUser(${escJsAttr(a.id)}, ${escJsAttr(username)})">削除</button>
      </td>
    </tr>`;
  }).join('');
}

/**
 * [formatSessionClientBadgeHtml] クライアント種別（WebUI / Desktop）を人間可読なバッジ HTML に整形します。
 * @param {string} clientType - クライアント種別文字列
 * @returns {string} HTML 文字列
 */
function formatSessionClientBadgeHtml(clientType) {
  if (String(clientType).toLowerCase() === 'desktop') {
    return '<span style="display:inline-block;padding:2px 6px;border-radius:4px;background:#1e3a8a;border:1px solid #3b82f6;color:#bfdbfe;font-size:12px;">Desktop</span>';
  }
  return '<span style="display:inline-block;padding:2px 6px;border-radius:4px;background:#064e3b;border:1px solid #10b981;color:#a7f3d0;font-size:12px;">Web UI</span>';
}

/**
 * [createSessionClientBadgeElement] クライアント種別（WebUI / Desktop）を人間可読なバッジ要素として生成します。
 * @param {string} clientType - クライアント種別文字列
 * @returns {HTMLSpanElement} バッジ要素
 */
function createSessionClientBadgeElement(clientType) {
  const span = document.createElement('span');
  const isDesktop = String(clientType).toLowerCase() === 'desktop';
  span.style.display = 'inline-block';
  span.style.padding = '2px 6px';
  span.style.borderRadius = '4px';
  span.style.fontSize = '12px';
  if (isDesktop) {
    span.style.background = '#1e3a8a';
    span.style.border = '1px solid #3b82f6';
    span.style.color = '#bfdbfe';
    span.textContent = 'Desktop';
  } else {
    span.style.background = '#064e3b';
    span.style.border = '1px solid #10b981';
    span.style.color = '#a7f3d0';
    span.textContent = 'Web UI';
  }
  return span;
}

/**
 * [loadActiveSessions] 現在アクティブな管理セッション一覧を取得しテーブルを描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadActiveSessions() {
  const tbody = document.getElementById('active-sessions-tbody');
  const msgEl = document.getElementById('sessions-msg');
  if (!tbody) return;
  const r = await api('/api/v1/auth/sessions');
  if (!r.ok) {
    if (msgEl) msgEl.textContent = extractApiError(r);
    tbody.replaceChildren();
    return;
  }
  const list = Array.isArray(r.data) ? r.data : [];
  if (msgEl) msgEl.textContent = `アクティブセッション: ${list.length} 件`;
  tbody.replaceChildren();
  if (list.length === 0) {
    const emptyTr = document.createElement('tr');
    const emptyTd = document.createElement('td');
    emptyTd.colSpan = 7;
    emptyTd.className = 'muted';
    emptyTd.textContent = 'アクティブなセッションはありません。';
    emptyTr.appendChild(emptyTd);
    tbody.appendChild(emptyTr);
    return;
  }
  for (const s of list) {
    const created = s.createdAtUtc ? formatDisplayDateTime(s.createdAtUtc, 'datetime-sec') : '-';
    const lastAccess = s.lastAccessedAtUtc ? formatDisplayDateTime(s.lastAccessedAtUtc, 'datetime-sec') : '-';
    const displayName = s.adminUsername || s.username || '-';
    const tr = document.createElement('tr');

    const tdAdmin = document.createElement('td');
    tdAdmin.setAttribute('data-label', '管理者');
    const nameStrong = document.createElement('strong');
    nameStrong.textContent = displayName;
    tdAdmin.appendChild(nameStrong);
    tdAdmin.appendChild(document.createElement('br'));
    const sessSpan = document.createElement('span');
    sessSpan.className = 'muted';
    sessSpan.style.fontSize = '11px';
    sessSpan.textContent = s.sessionId || '';
    tdAdmin.appendChild(sessSpan);
    tr.appendChild(tdAdmin);

    const tdRole = document.createElement('td');
    tdRole.setAttribute('data-label', 'ロール');
    tdRole.textContent = formatAdminRoleLabel(s.role || '');
    tr.appendChild(tdRole);

    const tdClient = document.createElement('td');
    tdClient.setAttribute('data-label', 'クライアント種別');
    tdClient.appendChild(createSessionClientBadgeElement(s.clientType || 'WebUI'));
    tr.appendChild(tdClient);

    const tdIp = document.createElement('td');
    tdIp.setAttribute('data-label', '接続元 IP');
    const ipCode = document.createElement('code');
    ipCode.textContent = s.remoteIpAddress || '-';
    tdIp.appendChild(ipCode);
    tr.appendChild(tdIp);

    const tdCreated = document.createElement('td');
    tdCreated.setAttribute('data-label', 'ログイン日時 (UTC)');
    tdCreated.textContent = created;
    tr.appendChild(tdCreated);

    const tdLast = document.createElement('td');
    tdLast.setAttribute('data-label', '最終アクセス日時 (UTC)');
    tdLast.textContent = lastAccess;
    tr.appendChild(tdLast);

    const tdAction = document.createElement('td');
    tdAction.setAttribute('data-label', '操作');
    if (s.isCurrentSession) {
      const curSpan = document.createElement('span');
      curSpan.style.display = 'inline-block';
      curSpan.style.padding = '2px 8px';
      curSpan.style.borderRadius = '4px';
      curSpan.style.background = '#1e293b';
      curSpan.style.border = '1px solid #38bdf8';
      curSpan.style.color = '#7dd3fc';
      curSpan.style.fontSize = '12px';
      curSpan.style.fontWeight = '600';
      curSpan.textContent = '現在のセッション';
      tdAction.appendChild(curSpan);
    } else {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'small danger';
      btn.textContent = '強制ログアウト';
      btn.addEventListener('click', () => {
        void revokeSessionById(s.sessionId, displayName);
      });
      tdAction.appendChild(btn);
    }
    tr.appendChild(tdAction);

    tbody.appendChild(tr);
  }
}

/**
 * [revokeSessionById] 指定されたセッション ID を強制ログアウトし、アクティブセッション一覧を再読み込みします。
 * @param {string} sessionId - マスク済みセッション ID
 * @param {string} targetUsername - 対象管理者ユーザー名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function revokeSessionById(sessionId, targetUsername) {
  const r = await api('/api/v1/auth/sessions/' + encodeURIComponent(sessionId), 'DELETE');
  const msgEl = document.getElementById('sessions-msg');
  if (!r.ok) {
    if (msgEl) msgEl.textContent = extractApiError(r);
    return;
  }
  if (msgEl) msgEl.textContent = `ユーザー '${targetUsername}' のセッション (${sessionId}) を強制ログアウトしました。`;
  await loadActiveSessions();
}

/**
 * [revokeOtherSessions] 現在のセッション以外のすべての対象セッションを確認ダイアログ付きで一括ログアウトします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function revokeOtherSessions() {
  const promptText = currentRole === 'SuperAdmin'
    ? '現在のセッション以外の全管理者セッションを強制ログアウトしますか？'
    : '現在の端末以外の自分自身の他セッションをすべてログアウトしますか？';
  if (!window.confirm(promptText)) return;
  const r = await api('/api/v1/auth/sessions/revoke-others', 'POST');
  const msgEl = document.getElementById('sessions-msg');
  if (!r.ok) {
    if (msgEl) msgEl.textContent = extractApiError(r);
    return;
  }
  const count = r.data && typeof r.data.revokedCount === 'number' ? r.data.revokedCount : 0;
  if (msgEl) msgEl.textContent = `${count} 件の他セッションを強制ログアウトしました。`;
  await loadActiveSessions();
}

/**
 * [unlockAdminUser] ロック中の管理者アカウントをロック解除し、管理者一覧を再読み込みします。
 * @param {string} id - 管理者ユーザー GUID
 * @param {string} username - 表示用管理者名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function unlockAdminUser(id, username) {
  showAdminUsersError([]);
  showAdminUsersFeedback('');
  const r = await api('/api/v1/admin/users/' + encodeURIComponent(id) + '/unlock', 'POST');
  if (!r.ok) {
    showAdminUsersError(extractApiErrorList(r));
    return;
  }
  showAdminUsersError([]);
  showAdminUsersFeedback(`管理者 '${username}' のロックを解除しました。`);
  await loadAdmins();
}

/**
 * [createAdmin] 指定されたユーザー名・パスワード・ロールで新規管理ユーザーを作成します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function createAdmin() {
  showAdminUsersError([]);
  showAdminUsersFeedback('');
  const username = v('a-user').trim();
  const password = v('a-pass');
  const role = v('a-role');

  const errors = [];
  if (!username) {
    errors.push('ユーザー名を入力してください。');
  } else {
    if (/[\x00-\x1f\x7f]/.test(username)) {
      errors.push('ユーザー名に使用できない制御文字が含まれています。');
    }
    if (username.length > 128) {
      errors.push('ユーザー名は 128 文字以内で入力してください。');
    }
    if (!/^[a-zA-Z0-9._@-]+$/.test(username)) {
      errors.push('ユーザー名は半角英数字および記号 (._@-) のみ使用できます。');
    }
  }
  errors.push(...validateAdminPasswordPolicy(password, username));
  if (errors.length > 0) {
    showAdminUsersError(errors);
    return;
  }

  const r = await api('/api/v1/admin-users', 'POST', {
    username,
    password,
    role,
    ed25519PublicKeyBase64: null,
    keyIdentifier: null
  });
  if (!r.ok) {
    showAdminUsersError(extractApiErrorList(r));
    return;
  }

  document.getElementById('a-user').value = '';
  document.getElementById('a-pass').value = '';
  showAdminUsersError([]);
  showAdminUsersFeedback(`管理者アカウント '${username}' (${formatAdminRoleLabel(role)}) を作成しました。`);
  await loadAdmins();
}

/**
 * [openAdminPasswordModal] 指定した管理者のパスワード変更モーダルを開きます。
 * @param {string} id - 対象管理者の GUID
 * @param {string} username - 対象管理者のユーザー名
 * @returns {void} なし
 */
function openAdminPasswordModal(id, username) {
  pendingAdminPasswordTarget = { id, username };
  const nameEl = document.getElementById('admin-pw-target-name');
  if (nameEl) nameEl.textContent = username;
  const pwEl = document.getElementById('admin-pw-new');
  const cfEl = document.getElementById('admin-pw-confirm');
  if (pwEl) pwEl.value = '';
  if (cfEl) cfEl.value = '';
  showAdminPasswordModalError([]);
  document.getElementById('admin-password-modal')?.classList.remove('hidden');
  pwEl?.focus();
}

/**
 * [closeAdminPasswordModal] 管理者パスワード変更モーダルを閉じ、入力状態をリセットします。
 * @returns {void} なし
 */
function closeAdminPasswordModal() {
  pendingAdminPasswordTarget = null;
  const pwEl = document.getElementById('admin-pw-new');
  const cfEl = document.getElementById('admin-pw-confirm');
  if (pwEl) pwEl.value = '';
  if (cfEl) cfEl.value = '';
  showAdminPasswordModalError([]);
  document.getElementById('admin-password-modal')?.classList.add('hidden');
}

/**
 * [submitAdminPasswordChange] モーダル入力の新パスワードを検証し、管理 API へパスワード変更を送信します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function submitAdminPasswordChange() {
  if (!pendingAdminPasswordTarget) return;
  const target = pendingAdminPasswordTarget;
  showAdminPasswordModalError([]);

  const newPassword = v('admin-pw-new');
  const confirmPassword = v('admin-pw-confirm');
  const errors = [...validateAdminPasswordPolicy(newPassword, target.username)];
  if (!confirmPassword) {
    errors.push('確認用パスワードを入力してください。');
  } else if (newPassword && newPassword !== confirmPassword) {
    errors.push('新しいパスワードと確認用パスワードが一致しません。');
  }
  if (errors.length > 0) {
    showAdminPasswordModalError(errors);
    return;
  }

  const r = await api('/api/v1/admin-users/' + encodeURIComponent(target.id) + '/password', 'PUT', {
    newPassword,
    revokeExistingSessions: true
  });
  if (!r.ok) {
    showAdminPasswordModalError(extractApiErrorList(r));
    return;
  }

  const revokedCount = r.data && typeof r.data.revokedSessionsCount === 'number' ? r.data.revokedSessionsCount : 0;
  closeAdminPasswordModal();
  showAdminUsersError([]);
  const msg = revokedCount > 0
    ? `管理者 '${target.username}' のパスワードを変更し、既存セッション ${revokedCount} 件を無効化しました。`
    : `管理者 '${target.username}' のパスワードを変更しました。`;
  showAdminUsersFeedback(msg);
  await loadAdmins();
  await loadActiveSessions();
}

/**
 * [deleteAdminUser] 確認ダイアログ承認後、指定した管理者アカウントを削除し一覧およびセッション一覧を更新します。
 * @param {string} id - 削除対象管理者の GUID
 * @param {string} username - 削除対象管理者のユーザー名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteAdminUser(id, username) {
  if (!window.confirm(`管理者アカウント '${username}' を削除しますか？この操作は取り消せません。`)) {
    return;
  }
  showAdminUsersError([]);
  showAdminUsersFeedback('');
  const r = await api('/api/v1/admin-users/' + encodeURIComponent(id), 'DELETE');
  if (!r.ok) {
    showAdminUsersError(extractApiErrorList(r));
    return;
  }
  showAdminUsersError([]);
  showAdminUsersFeedback(`管理者アカウント '${username}' を削除しました。`);
  await loadAdmins();
  await loadActiveSessions();
}

/**
 * [updatePasskeyAvailabilityNotice] パスキー利用可否（IP アドレスアクセスや WebAuthn 非対応環境）を確認して案内バナーを更新します。
 * @returns {boolean} ブラウザで WebAuthn パスキーを登録可能な場合は true
 */
function updatePasskeyAvailabilityNotice() {
  const notice = document.getElementById('passkeys-ip-notice');
  const btn = document.getElementById('btn-register-passkey');
  if (!notice || !btn) return false;
  if (isIpAccessHost()) {
    notice.textContent = 'パスキーは https://localhost:8443/ またはドメイン名でアクセス時に利用できます。現在は IP アドレスでアクセスしているため新規登録できません。';
    notice.classList.remove('hidden');
    btn.disabled = true;
    return false;
  }
  if (!window.PublicKeyCredential) {
    notice.textContent = '現在お使いのブラウザまたは非セキュアコンテキスト(HTTP)では WebAuthn パスキーを利用できません。HTTPS(localhost またはドメイン)でアクセスしてください。';
    notice.classList.remove('hidden');
    btn.disabled = true;
    return false;
  }
  notice.classList.add('hidden');
  btn.disabled = false;
  return true;
}

/**
 * [loadPasskeys] ログイン中の管理者に登録されたパスキー一覧を取得し、テーブルへ描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadPasskeys() {
  updatePasskeyAvailabilityNotice();
  const msg = document.getElementById('passkeys-msg');
  const body = document.getElementById('passkeys-body');
  const r = await api('/api/v1/auth/passkeys');
  if (!r.ok) {
    if (msg) msg.textContent = (r.data && r.data.error) || 'パスキー一覧の取得に失敗しました。';
    if (body) body.innerHTML = '';
    return;
  }
  const items = Array.isArray(r.data) ? r.data : [];
  if (msg) msg.textContent = items.length === 0 ? '登録済みのパスキーはありません。' : `登録済みパスキー: ${items.length} 件`;
  if (body) {
    body.innerHTML = items.map(p => `<tr>
      <td data-label="デバイス名">${esc(p.deviceName || '')}</td>
      <td data-label="トランスポート"><code>${esc(p.transports || '-')}</code></td>
      <td data-label="署名回数">${esc(String(p.signCount ?? 0))}</td>
      <td data-label="登録日時 (UTC)">${esc(p.createdAtUtc ? formatDisplayDateTime(p.createdAtUtc, 'datetime-sec') : '-')}</td>
      <td data-label="最終使用日時 (UTC)">${esc(p.lastUsedAtUtc ? formatDisplayDateTime(p.lastUsedAtUtc, 'datetime-sec') : '-')}</td>
      <td data-label="操作"><button class="danger" onclick="deletePasskey(${escJsAttr(p.id)})">削除</button></td>
    </tr>`).join('');
  }
}

/**
 * [registerPasskey] ブラウザの navigator.credentials.create() を呼び出し、新しいパスキーを登録します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function registerPasskey() {
  const msg = document.getElementById('passkeys-msg');
  if (!updatePasskeyAvailabilityNotice()) return;
  const deviceName = v('passkey-device-name').trim() || 'ブラウザ パスキー';
  if (msg) msg.textContent = 'パスキー登録オプションを取得しています...';
  try {
    const optRes = await api('/api/v1/auth/passkeys/register/options', 'POST', { deviceName });
    if (!optRes.ok || !optRes.data || !optRes.data.options) {
      if (msg) msg.textContent = (optRes.data && optRes.data.error) || 'パスキー登録オプションの取得に失敗しました。';
      return;
    }
    const challengeId = optRes.data.challengeId;
    const publicKey = { ...optRes.data.options };
    publicKey.challenge = base64UrlToBuffer(publicKey.challenge);
    if (publicKey.user && publicKey.user.id) {
      publicKey.user = { ...publicKey.user, id: base64UrlToBuffer(publicKey.user.id) };
    }
    if (Array.isArray(publicKey.excludeCredentials)) {
      publicKey.excludeCredentials = publicKey.excludeCredentials.map(c => ({
        ...c,
        id: base64UrlToBuffer(c.id)
      }));
    }

    if (msg) msg.textContent = '認証器(Windows Hello / セキュリティキー)での承認をお待ちしています...';
    const credential = await navigator.credentials.create({ publicKey });
    if (!credential) {
      if (msg) msg.textContent = 'パスキー登録がキャンセルされました。';
      return;
    }

    const transports = credential.response && typeof credential.response.getTransports === 'function'
      ? credential.response.getTransports()
      : undefined;
    const attestationResponse = {
      id: credential.id,
      rawId: bufferToBase64Url(credential.rawId),
      type: credential.type,
      response: {
        attestationObject: bufferToBase64Url(credential.response.attestationObject),
        clientDataJSON: bufferToBase64Url(credential.response.clientDataJSON),
        ...(transports ? { transports } : {})
      }
    };

    const verifyRes = await api('/api/v1/auth/passkeys/register/verify', 'POST', {
      challengeId,
      deviceName,
      attestationResponse
    });
    if (!verifyRes.ok) {
      if (msg) msg.textContent = (verifyRes.data && verifyRes.data.error) || 'パスキーのサーバー検証に失敗しました。';
      return;
    }
    document.getElementById('passkey-device-name').value = '';
    await loadPasskeys();
    if (msg) msg.textContent = `パスキー「${deviceName}」を登録しました。`;
  } catch (err) {
    if (msg) msg.textContent = 'パスキー登録がキャンセルされたか失敗しました: ' + (err && err.message ? err.message : String(err));
  }
}

/**
 * [deletePasskey] 指定された ID の登録済みパスキーを削除し、一覧を更新します。
 * @param {string} id - 削除するパスキー資格情報の GUID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deletePasskey(id) {
  const msg = document.getElementById('passkeys-msg');
  const r = await api('/api/v1/auth/passkeys/' + encodeURIComponent(id), 'DELETE');
  if (!r.ok) {
    if (msg) msg.textContent = (r.data && r.data.error) || 'パスキー削除に失敗しました。';
    return;
  }
  await loadPasskeys();
  if (msg) msg.textContent = 'パスキーを削除しました。';
}
