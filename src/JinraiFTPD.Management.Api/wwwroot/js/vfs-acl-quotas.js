/**
 * @file vfs-acl-quotas.js
 * @description VFS ACL ルール管理・ストレージクォータ管理・一時ファイル手動 GC
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-30
 */

/**
 * [onSelectAclPrincipal] ACL 対象ユーザー・グループ選択ドロップダウン変更時に種別と内部 ID を隠しフィールドへ同期します。
 * @returns {void} なし
 * @note acl-principal-select の値が 'Type|Id' 形式であることを前提とします
 */
function onSelectAclPrincipal() {
  const val = v('acl-principal-select');
  if (!val) {
    document.getElementById('acl-ptype').value = 'User';
    document.getElementById('acl-pid').value = '';
    return;
  }
  const [ptype, pid] = val.split('|');
  document.getElementById('acl-ptype').value = ptype || 'User';
  document.getElementById('acl-pid').value = pid || '';
}

let cachedAcls = [];
let editingAclId = null;

/**
 * [clearAclFormMessages] ACL フォーム内のインラインエラーおよび成功通知をクリアします。
 * @returns {void} なし
 */
function clearAclFormMessages() {
  renderInlineErrorBox('acl-form-error', []);
  renderInlineFeedbackBox('acl-form-feedback', '');
}

/**
 * [showAclFormError] ACL フォーム内の赤枠インラインエラーを表示します。
 * @param {string[]|string} errors - エラー一覧または単一文字列
 * @returns {void} なし
 */
function showAclFormError(errors) {
  renderInlineFeedbackBox('acl-form-feedback', '');
  renderInlineErrorBox('acl-form-error', errors);
}

/**
 * [showAclFormFeedback] ACL フォーム内の成功通知バナーを表示します。
 * @param {string} message - 表示する成功メッセージ
 * @returns {void} なし
 */
function showAclFormFeedback(message) {
  renderInlineErrorBox('acl-form-error', []);
  renderInlineFeedbackBox('acl-form-feedback', message);
}

/**
 * [isValidClientVirtualPath] 仮想パスが "/" で始まり不正文字・パストラバーサルを含まないかを検証します。
 * @param {string} pathText - 検証対象の仮想パス文字列
 * @returns {boolean} 有効な場合は true
 */
function isValidClientVirtualPath(pathText) {
  const trimmed = String(pathText || '').trim();
  if (!trimmed || !trimmed.startsWith('/') || trimmed.includes('\\')) return false;
  const segs = trimmed.split('/').filter(Boolean);
  return !segs.some(s => s === '.' || s === '..');
}

/**
 * [loadAcls] ACL ルール・ユーザー・グループ・マウント一覧を並列取得し、対象選択肢と ACL テーブルを描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note principalNameMap と cachedAcls を更新し、一覧各行に「編集」「削除」操作ボタンを出力します
 */
async function loadAcls() {
  const prevSelected = v('acl-principal-select');
  const [aRes, uRes, gRes, mRes] = await Promise.all([
    api('/api/v1/acls'), api('/api/v1/users'), api('/api/v1/groups'), api('/api/v1/mounts')
  ]);
  principalNameMap = {};
  const sel = document.getElementById('acl-principal-select');
  const opts = ['<option value="">-- ユーザー / グループを選択 --</option>'];
  if (uRes.ok && Array.isArray(uRes.data)) {
    for (const u of uRes.data) {
      principalNameMap['User:' + u.id] = `[ユーザー] ${u.username}`;
      opts.push(`<option value="User|${esc(u.id)}">[ユーザー] ${esc(u.username)}</option>`);
    }
  }
  if (gRes.ok && Array.isArray(gRes.data)) {
    for (const g of gRes.data) {
      principalNameMap['Group:' + g.id] = `[グループ] ${g.name}`;
      opts.push(`<option value="Group|${esc(g.id)}">[グループ] ${esc(g.name)}</option>`);
    }
  }
  sel.innerHTML = opts.join('');
  if (prevSelected && Array.from(sel.options).some(o => o.value === prevSelected)) {
    sel.value = prevSelected;
  }
  onSelectAclPrincipal();

  const dl = document.getElementById('mount-path-list');
  if (mRes.ok && Array.isArray(mRes.data)) {
    dl.innerHTML = ['<option value="/">', ...mRes.data.map(m => `<option value="${esc(m.virtualPath)}">`)].join('');
  }

  const tbody = document.getElementById('acls-tbody');
  if (!aRes.ok || !Array.isArray(aRes.data)) {
    cachedAcls = [];
    tbody.innerHTML = `<tr><td colspan="5">ACL 一覧の取得に失敗しました: ${esc(extractApiError(aRes))}</td></tr>`;
    return;
  }

  cachedAcls = aRes.data;
  tbody.innerHTML = cachedAcls.map(a => {
    const typeLabel = String(a.principalType || '').toLowerCase() === 'group' ? 'グループ' : 'ユーザー';
    const normType = String(a.principalType || '').toLowerCase() === 'group' ? 'Group' : 'User';
    const label = principalNameMap[`${normType}:${a.principalId}`] || principalNameMap[`${a.principalType}:${a.principalId}`] || `[${typeLabel}] ${a.principalId}`;
    return `<tr><td data-label="仮想パス">${esc(a.virtualPathPrefix)}</td><td data-label="対象ユーザー・グループ">${esc(label)}</td><td data-label="効果">${esc(a.effect)}</td><td data-label="権限マスク">${a.permissionsMask}</td><td data-label="操作" style="white-space:nowrap;"><button type="button" class="small" onclick="startEditAcl(${escJsAttr(a.id)})">編集</button> <button type="button" class="small danger" onclick="deleteAclEntry(${escJsAttr(a.id)})">削除</button></td></tr>`;
  }).join('');
}

/**
 * [startEditAcl] 登録済み ACL 一覧の「編集」ボタン押下時に対象エントリをフォームへ読み込み編集モードへ切り替えます。
 * @param {string} id - 編集対象の ACL ルール ID
 * @returns {void} なし
 */
function startEditAcl(id) {
  const entry = cachedAcls.find(x => x.id === id);
  if (!entry) return;
  clearAclFormMessages();
  editingAclId = entry.id;

  document.getElementById('acl-path').value = entry.virtualPathPrefix || '/';
  const normType = String(entry.principalType || '').toLowerCase() === 'group' ? 'Group' : 'User';
  const selectValue = `${normType}|${entry.principalId}`;
  const sel = document.getElementById('acl-principal-select');
  if (!Array.from(sel.options).some(o => o.value === selectValue)) {
    const fallbackLabel = principalNameMap[`${normType}:${entry.principalId}`] || `[${normType === 'Group' ? 'グループ' : 'ユーザー'}] ${entry.principalId}`;
    const opt = document.createElement('option');
    opt.value = selectValue;
    opt.textContent = fallbackLabel;
    sel.appendChild(opt);
  }
  sel.value = selectValue;
  onSelectAclPrincipal();

  document.getElementById('acl-effect').value = String(entry.effect || '').toLowerCase() === 'deny' ? 'Deny' : 'Allow';
  const mask = Number(entry.permissionsMask || 0);
  document.getElementById('p-read').checked = (mask & 1) !== 0;
  document.getElementById('p-list').checked = (mask & 2) !== 0;
  document.getElementById('p-write').checked = (mask & 4) !== 0;
  document.getElementById('p-del').checked = (mask & 8) !== 0;
  document.getElementById('p-ren').checked = (mask & 16) !== 0;
  document.getElementById('p-mkdir').checked = (mask & 32) !== 0;

  document.getElementById('acl-form-title').textContent = 'ACL 編集';
  document.getElementById('btn-acl-submit').textContent = 'ACL 更新';
  document.getElementById('btn-acl-cancel').classList.remove('hidden');
}

/**
 * [cancelEditAcl] ACL 編集モードを終了し、フォーム表示を「ACL 追加」モードへ戻します。
 * @param {boolean} [clearFeedback=true] - 呼び出し時に成功・エラー通知もクリアするかどうか
 * @returns {void} なし
 */
function cancelEditAcl(clearFeedback = true) {
  editingAclId = null;
  document.getElementById('acl-form-title').textContent = 'ACL 追加';
  document.getElementById('btn-acl-submit').textContent = 'ACL 追加';
  document.getElementById('btn-acl-cancel').classList.add('hidden');
  document.getElementById('acl-effect').value = 'Allow';
  document.getElementById('p-read').checked = true;
  document.getElementById('p-list').checked = true;
  document.getElementById('p-write').checked = false;
  document.getElementById('p-del').checked = false;
  document.getElementById('p-ren').checked = false;
  document.getElementById('p-mkdir').checked = false;
  renderInlineErrorBox('acl-form-error', []);
  if (clearFeedback) renderInlineFeedbackBox('acl-form-feedback', '');
}

/**
 * [saveAcl] フォーム入力を検証し、新規 ACL 追加または編集中 ACL の更新を API へ送信します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 重複エラー（409 Conflict）や検証エラーはインラインエラーボックスへ日本語で表示します
 */
async function saveAcl() {
  clearAclFormMessages();
  const virtualPathPrefix = v('acl-path').trim();
  const principalId = v('acl-pid').trim();
  const errors = [];
  if (!isValidClientVirtualPath(virtualPathPrefix)) {
    errors.push('対象仮想パスは "/" から始まる有効なパスを指定してください。');
  }
  if (!principalId) {
    errors.push('対象ユーザー・グループを選択してください。');
  }
  if (errors.length > 0) {
    showAclFormError(errors);
    return;
  }

  let mask = 0;
  if (document.getElementById('p-read').checked) mask |= 1;
  if (document.getElementById('p-list').checked) mask |= 2;
  if (document.getElementById('p-write').checked) mask |= 4;
  if (document.getElementById('p-del').checked) mask |= 8;
  if (document.getElementById('p-ren').checked) mask |= 16;
  if (document.getElementById('p-mkdir').checked) mask |= 32;

  const payload = {
    virtualPathPrefix,
    principalType: v('acl-ptype'),
    principalId,
    effect: v('acl-effect'),
    permissionsMask: mask,
    inheritToChildren: true
  };
  const isEdit = Boolean(editingAclId);
  const r = isEdit
    ? await api(`/api/v1/acls/${encodeURIComponent(editingAclId)}`, 'PUT', payload)
    : await api('/api/v1/acls', 'POST', payload);

  if (!r.ok) {
    showAclFormError(extractApiErrorList(r));
    return;
  }

  cancelEditAcl(false);
  await loadAcls();
  showAclFormFeedback(isEdit ? 'ACL ルールを更新しました。' : 'ACL ルールを追加しました。');
}

/**
 * [deleteAclEntry] 指定された ID の ACL ルールを確認ダイアログのうえで削除し一覧を更新します。
 * @param {string} id - 削除対象の ACL ルール ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteAclEntry(id) {
  const entry = cachedAcls.find(x => x.id === id);
  if (!entry) return;
  const normType = String(entry.principalType || '').toLowerCase() === 'group' ? 'Group' : 'User';
  const label = principalNameMap[`${normType}:${entry.principalId}`]
    || principalNameMap[`${entry.principalType}:${entry.principalId}`]
    || `[${normType === 'Group' ? 'グループ' : 'ユーザー'}] ${entry.principalId}`;
  if (!confirm(`仮想パス '${entry.virtualPathPrefix}' の対象 '${label}' の ACL を削除しますか？`)) {
    return;
  }

  clearAclFormMessages();
  const r = await api(`/api/v1/acls/${encodeURIComponent(id)}`, 'DELETE');
  if (!r.ok) {
    showAclFormError(extractApiErrorList(r));
    return;
  }

  if (editingAclId === id) {
    cancelEditAcl(false);
  }
  await loadAcls();
  showAclFormFeedback('ACL ルールを削除しました。');
}

let cachedQuotas = [];
let quotaUsersCache = [];
let quotaGroupsCache = [];
let lastTempGcResult = null;

/**
 * [quotaInputToBytes] 数値と単位（MB / GB / TB）または無制限フラグから保存用のバイト数を算出します。
 * @param {number|string} value - 入力数値
 * @param {string} unit - 単位（'MB' | 'GB' | 'TB'）
 * @param {boolean} isUnlimited - 無制限（0）チェック状態
 * @returns {number|null} 算出したバイト数（不正時は null）
 */
function quotaInputToBytes(value, unit, isUnlimited) {
  if (isUnlimited) return 0;
  const num = Number(value);
  if (!Number.isFinite(num) || num < 0) return null;
  const mul = unit === 'TB' ? 1024 ** 4 : (unit === 'MB' ? 1024 ** 2 : 1024 ** 3);
  return Math.round(num * mul);
}

/**
 * [bytesToQuotaInput] バイト数を編集フォーム用の数値・単位・無制限フラグへ逆変換します。
 * @param {number} bytes - 保存済み上限バイト数
 * @returns {{value: number, unit: string, isUnlimited: boolean}} 編集フォーム用オブジェクト
 */
function bytesToQuotaInput(bytes) {
  const b = Number(bytes || 0);
  if (b <= 0) return { value: 0, unit: 'GB', isUnlimited: true };
  const TB = 1024 ** 4;
  const GB = 1024 ** 3;
  const MB = 1024 ** 2;
  if (b >= TB) return { value: Number((b / TB).toFixed(2)), unit: 'TB', isUnlimited: false };
  if (b >= GB) return { value: Number((b / GB).toFixed(2)), unit: 'GB', isUnlimited: false };
  return { value: Number((b / MB).toFixed(2)), unit: 'MB', isUnlimited: false };
}

/**
 * [showQuotaFeedback] SCR-032 上段カードのインライン通知バナーへ成功またはエラーを表示します。
 * @param {string} message - 表示メッセージ（空文字で非表示）
 * @param {boolean} [isError=false] - エラー表示の場合は true
 * @returns {void} なし
 */
function showQuotaFeedback(message, isError = false) {
  const el = document.getElementById('quota-feedback');
  if (!el) return;
  if (!message) {
    el.textContent = '';
    el.classList.add('hidden');
    return;
  }
  el.textContent = message;
  el.style.border = isError ? '1px solid #ef4444' : '1px solid #22c55e';
  el.style.background = isError ? 'rgba(127,29,29,0.28)' : 'rgba(6,78,59,0.28)';
  el.style.color = isError ? '#fecaca' : '#86efac';
  el.classList.remove('hidden');
}

/**
 * [populateQuotaPrincipalSelect] 選択中の対象種別（User / Group）に応じて対象ドロップダウンの選択肢を構築します。
 * @param {string} [selectedId] - 初期選択状態にする Principal GUID
 * @returns {void} なし
 */
function populateQuotaPrincipalSelect(selectedId) {
  const ptype = v('q-ptype') || 'User';
  const sel = document.getElementById('q-principal-select');
  if (!sel) return;
  const source = ptype === 'Group' ? quotaGroupsCache : quotaUsersCache;
  if (!Array.isArray(source) || source.length === 0) {
    sel.innerHTML = `<option value="">${ptype === 'Group' ? 'グループが存在しません' : 'ユーザーが存在しません'}</option>`;
    return;
  }
  sel.innerHTML = source.map(x => {
    const label = ptype === 'Group' ? (x.name || x.id) : (x.username || x.id);
    return `<option value="${esc(x.id)}">${esc(label)}</option>`;
  }).join('');
  if (selectedId && Array.from(sel.options).some(o => o.value === selectedId)) {
    sel.value = selectedId;
  }
}

/**
 * [onQuotaPrincipalTypeChanged] 対象種別変更時に対象選択ドロップダウンを切り替えます。
 * @returns {void} なし
 */
function onQuotaPrincipalTypeChanged() {
  populateQuotaPrincipalSelect();
}

/**
 * [toggleQuotaUnlimited] 無制限チェックボックスの状態に応じて数値入力欄・単位選択の有効/無効を切り替えます。
 * @returns {void} なし
 */
function toggleQuotaUnlimited() {
  const unlim = !!document.getElementById('q-unlimited')?.checked;
  const valEl = document.getElementById('q-limit-value');
  const unitEl = document.getElementById('q-limit-unit');
  if (valEl) valEl.disabled = unlim;
  if (unitEl) unitEl.disabled = unlim;
}

/**
 * [applyQuotaPreset] プリセットボタンクリック時に数値・単位を入力欄へ反映します。
 * @param {number} val - 容量数値
 * @param {string} unit - 容量単位（'MB' | 'GB' | 'TB'）
 * @returns {void} なし
 */
function applyQuotaPreset(val, unit) {
  const unlimEl = document.getElementById('q-unlimited');
  const valEl = document.getElementById('q-limit-value');
  const unitEl = document.getElementById('q-limit-unit');
  if (unlimEl) unlimEl.checked = false;
  if (valEl) valEl.value = String(val);
  if (unitEl) unitEl.value = unit;
  toggleQuotaUnlimited();
}

/**
 * [resolveQuotaPrincipalName] クォータ対象の Principal GUID からユーザー名またはグループ名を解決します。
 * @param {string} principalType - 'User' または 'Group'
 * @param {string} principalId - 解決対象の Principal GUID
 * @returns {string} 解決済み表示名（未解決時は短縮 GUID 括弧書き）
 */
function resolveQuotaPrincipalName(principalType, principalId) {
  const isGroup = String(principalType).toLowerCase() === 'group';
  const list = isGroup ? quotaGroupsCache : quotaUsersCache;
  const found = (list || []).find(x => String(x.id).toLowerCase() === String(principalId).toLowerCase());
  if (found) return isGroup ? found.name : found.username;
  const shortId = String(principalId || '').slice(0, 8);
  return `未登録 (${shortId}...)`;
}

/**
 * [renderQuotasTable] キャッシュ済み Quota 一覧をスティッキーヘッダ付きテーブルへ描画します。
 * @returns {void} なし
 */
function renderQuotasTable() {
  const tbody = document.getElementById('quotas-tbody');
  if (!tbody) return;
  if (!Array.isArray(cachedQuotas) || cachedQuotas.length === 0) {
    tbody.innerHTML = '<tr><td colspan="6" class="muted">設定されているクォータはありません。</td></tr>';
    return;
  }

  const canEdit = currentRole === 'Operator' || currentRole === 'SuperAdmin';
  tbody.innerHTML = cachedQuotas.map(q => {
    const isGroup = String(q.principalType).toLowerCase() === 'group';
    const badgeStyle = isGroup
      ? 'background:#3b0764;border:1px solid #a855f7;color:#e9d5ff;'
      : 'background:#0f766e;border:1px solid #14b8a6;color:#ccfbf1;';
    const badge = `<span style="display:inline-block;padding:2px 6px;border-radius:4px;font-size:11px;font-weight:600;${badgeStyle}">${esc(isGroup ? 'Group' : 'User')}</span>`;
    const name = resolveQuotaPrincipalName(q.principalType, q.principalId);
    const maxLabel = formatStorageBytes(q.maxBytes, true);
    const usedBytes = Number(q.usedBytesCached || 0);
    const usedLabel = formatStorageBytes(usedBytes, false);
    let usageHtml = `<span>${esc(usedLabel)}</span>`;
    if (Number(q.maxBytes || 0) > 0) {
      const pct = Math.min(100, Math.max(0, (usedBytes * 100) / Number(q.maxBytes)));
      const barColor = pct >= 90 ? '#ef4444' : (pct >= 75 ? '#f59e0b' : '#38bdf8');
      usageHtml = `<div style="min-width:140px;">
        <div style="display:flex;justify-content:space-between;font-size:11px;margin-bottom:3px;">
          <span>${esc(usedLabel)}</span><span>${pct.toFixed(1)}%</span>
        </div>
        <div style="height:6px;background:#1e293b;border-radius:3px;overflow:hidden;">
          <div style="width:${pct.toFixed(1)}%;height:100%;background:${barColor};"></div>
        </div>
      </div>`;
    }
    const updatedStr = q.updatedAtUtc ? formatDisplayDateTime(q.updatedAtUtc, 'datetime-sec') : '-';
    const disabledAttr = canEdit ? '' : 'disabled';
    return `<tr>
      <td data-label="対象種別">${badge}</td>
      <td data-label="対象名"><strong>${esc(name)}</strong></td>
      <td data-label="上限容量"><code>${esc(maxLabel)}</code></td>
      <td data-label="現在使用量・使用率">${usageHtml}</td>
      <td data-label="更新日時" style="white-space:nowrap;">${esc(updatedStr)}</td>
      <td data-label="操作" style="white-space:nowrap;">
        <button type="button" class="small" ${disabledAttr} onclick="editQuotaRecord(${escJsAttr(q.id)})">編集</button>
        <button type="button" class="small" style="background:#991B1B;color:#fff;margin-left:4px;" ${disabledAttr} onclick="deleteQuotaRecord(${escJsAttr(q.id)})">削除</button>
      </td>
    </tr>`;
  }).join('');
}

/**
 * [editQuotaRecord] 指定 ID の Quota 設定を上部フォームへ読み込み、すぐ再編集できる状態にします。
 * @param {string} quotaId - 編集対象の Quota GUID
 * @returns {void} なし
 */
function editQuotaRecord(quotaId) {
  const item = cachedQuotas.find(x => String(x.id) === String(quotaId));
  if (!item) return;
  const ptypeEl = document.getElementById('q-ptype');
  if (ptypeEl) ptypeEl.value = String(item.principalType).toLowerCase() === 'group' ? 'Group' : 'User';
  populateQuotaPrincipalSelect(item.principalId);
  const parsed = bytesToQuotaInput(item.maxBytes);
  const unlimEl = document.getElementById('q-unlimited');
  const valEl = document.getElementById('q-limit-value');
  const unitEl = document.getElementById('q-limit-unit');
  if (unlimEl) unlimEl.checked = parsed.isUnlimited;
  if (valEl) valEl.value = String(parsed.value);
  if (unitEl) unitEl.value = parsed.unit;
  toggleQuotaUnlimited();
  showQuotaFeedback(`対象「${resolveQuotaPrincipalName(item.principalType, item.principalId)}」を編集フォームへ読み込みました。`, false);
}

/**
 * [deleteQuotaRecord] 指定 ID の Quota 設定を確認ダイアログ付きで削除し、一覧を再取得します。
 * @param {string} quotaId - 削除対象の Quota GUID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteQuotaRecord(quotaId) {
  const item = cachedQuotas.find(x => String(x.id) === String(quotaId));
  const label = item ? resolveQuotaPrincipalName(item.principalType, item.principalId) : quotaId;
  if (!confirm(`「${label}」のクォータ設定を削除しますか？`)) return;
  const r = await api('/api/v1/quotas/' + encodeURIComponent(quotaId), 'DELETE');
  if (!r.ok) {
    showQuotaFeedback(extractApiError(r) || 'クォータの削除に失敗しました。', true);
    return;
  }
  showQuotaFeedback(`「${label}」のクォータ設定を削除しました。`, false);
  await loadQuotas();
}

/**
 * [loadQuotas] Quota 一覧・FTP ユーザー一覧・FTP グループ一覧を並列取得し、ドロップダウンと一覧テーブルを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadQuotas() {
  const selectedPid = v('q-principal-select');
  const [qRes, uRes, gRes] = await Promise.all([
    api('/api/v1/quotas'),
    api('/api/v1/users'),
    api('/api/v1/groups')
  ]);
  if (uRes.ok && Array.isArray(uRes.data)) {
    quotaUsersCache = uRes.data;
    cachedUsers = uRes.data;
  }
  if (gRes.ok && Array.isArray(gRes.data)) {
    quotaGroupsCache = gRes.data;
    cachedGroups = gRes.data;
  }
  populateQuotaPrincipalSelect(selectedPid);
  if (!qRes.ok) {
    cachedQuotas = [];
    showQuotaFeedback(extractApiError(qRes) || 'クォータ一覧の取得に失敗しました。', true);
    renderQuotasTable();
    return;
  }
  cachedQuotas = Array.isArray(qRes.data) ? qRes.data : [];
  renderQuotasTable();
  if (typeof loadRetentionData === 'function') void loadRetentionData();
  if (typeof loadSmbCredentialProfiles === 'function') void loadSmbCredentialProfiles();
  if (typeof loadSmbShares === 'function') void loadSmbShares();
}

/**
 * [saveQuota] フォームの種別・対象・単位換算済みバイト数で Quota 設定を保存し、一覧を再読み込みします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveQuota() {
  const principalType = v('q-ptype') || 'User';
  const principalId = (v('q-principal-select') || '').trim();
  if (!principalId) {
    showQuotaFeedback('対象ユーザーまたはグループを選択してください。', true);
    return;
  }
  const isUnlimited = !!document.getElementById('q-unlimited')?.checked;
  const maxBytes = quotaInputToBytes(v('q-limit-value'), v('q-limit-unit') || 'GB', isUnlimited);
  if (maxBytes === null) {
    showQuotaFeedback('上限容量は 0 以上の数値を指定してください。', true);
    return;
  }

  const r = await api('/api/v1/quotas', 'PUT', {
    principalType,
    principalId,
    mountId: null,
    maxBytes
  });
  if (!r.ok) {
    showQuotaFeedback(extractApiError(r) || 'クォータ設定の保存に失敗しました。', true);
    return;
  }
  const name = resolveQuotaPrincipalName(principalType, principalId);
  showQuotaFeedback(`「${name}」のクォータ上限(${formatStorageBytes(maxBytes, true)})を保存しました。`, false);
  await loadQuotas();
}

/**
 * [renderTempGcResult] 保持中の手動 GC 実行結果を下段サマリーカードへ描画します。
 * @returns {void} なし
 */
function renderTempGcResult() {
  const card = document.getElementById('gc-result-card');
  const badge = document.getElementById('gc-status-badge');
  const execEl = document.getElementById('gc-executed-at');
  const delEl = document.getElementById('gc-deleted-count');
  const freedEl = document.getElementById('gc-freed-space');
  const errEl = document.getElementById('gc-error-msg');
  if (!card || !lastTempGcResult) return;

  card.classList.remove('hidden');
  const ok = !!lastTempGcResult.ok;
  card.style.borderColor = ok ? '#22c55e' : '#ef4444';
  card.style.background = ok ? 'rgba(6,78,59,0.25)' : 'rgba(127,29,29,0.25)';
  if (badge) {
    badge.textContent = ok ? '成功' : 'エラー';
    badge.style.background = ok ? '#064e3b' : '#7f1d1d';
    badge.style.border = ok ? '1px solid #10b981' : '1px solid #ef4444';
    badge.style.color = ok ? '#a7f3d0' : '#fecaca';
  }
  const d = lastTempGcResult.data || {};
  if (execEl) execEl.textContent = formatDisplayDateTime(d.executedAtUtc || lastTempGcResult.clientExecutedAt, 'datetime-sec');
  if (delEl) delEl.textContent = `${Number(d.deletedTempFiles ?? 0)} 件`;
  if (freedEl) freedEl.textContent = formatStorageBytes(Number(d.freedBytes ?? 0), false);
  if (errEl) {
    if (ok) {
      errEl.textContent = '';
      errEl.classList.add('hidden');
    } else {
      errEl.textContent = lastTempGcResult.error || '手動 GC の実行に失敗しました。';
      errEl.classList.remove('hidden');
    }
  }
}

/**
 * [runTempGc] 一時ファイル手動 GC API を実行し、処理中制御と結果サマリーカード表示を行います。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function runTempGc() {
  const btn = document.getElementById('btn-run-temp-gc');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '手動 GC を実行中...';
  }
  try {
    const r = await api('/api/v1/maintenance/gc-temp', 'POST');
    lastTempGcResult = {
      ok: r.ok,
      data: r.data,
      error: r.ok ? '' : extractApiError(r),
      clientExecutedAt: new Date().toISOString()
    };
    renderTempGcResult();
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = '手動 GC を実行';
    }
  }
}
