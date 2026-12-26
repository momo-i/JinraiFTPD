/**
 * @file retention.js
 * @description SCR-032 VFS ファイル保持ポリシー（定期アーカイブ設定・ポリシー CRUD・Dry-Run・手動削除確認・履歴）
 * @author momo-i
 * @created 2026-12-25
 * @updated 2026-12-26
 */

let cachedRetentionPolicies = [];
let cachedRetentionMounts = [];
let cachedRetentionHistory = [];
let editingRetentionPolicyId = '';
let pendingDeleteRunPolicy = null;
let retentionBusy = false;

/**
 * [showRetentionFeedback] 保持ポリシーカード内の成功通知を更新します。
 * @param {string} msg - 表示メッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showRetentionFeedback(msg) {
  const el = document.getElementById('retention-feedback-box');
  if (!el) return;
  el.textContent = msg || '';
  el.classList.toggle('hidden', !msg);
}

/**
 * [showRetentionError] 保持ポリシーカード内のエラー通知を更新します。
 * @param {string} msg - エラーメッセージ（空文字で非表示）
 * @returns {void} なし
 */
function showRetentionError(msg) {
  const el = document.getElementById('retention-error-box');
  if (!el) return;
  el.textContent = msg || '';
  el.classList.toggle('hidden', !msg);
}

/**
 * [formatRetentionBytes] バイト数を読みやすい単位文字列へ整形します。
 * @param {number} bytes - バイト数
 * @returns {string} 整形済みサイズ文字列
 */
function formatRetentionBytes(bytes) {
  const val = Number(bytes || 0);
  if (!Number.isFinite(val) || val <= 0) return '0 B';
  if (val >= 1073741824) return `${(val / 1073741824).toFixed(2)} GB`;
  if (val >= 1048576) return `${(val / 1048576).toFixed(2)} MB`;
  if (val >= 1024) return `${(val / 1024).toFixed(1)} KB`;
  return `${val} B`;
}

/**
 * [onRetentionMountSelected] マウント候補ドロップダウンの選択を対象 VFS パス入力欄へ反映します。
 * @param {string} path - 選択された仮想パス
 * @returns {void} なし
 */
function onRetentionMountSelected(path) {
  if (!path) return;
  const inp = document.getElementById('ret-target-path');
  if (inp) inp.value = path;
}

/**
 * [onRetentionActionChanged] アクション種別に応じてアーカイブ先入力欄と削除警告表示を切り替えます。
 * @returns {void} なし
 */
function onRetentionActionChanged() {
  const action = document.getElementById('ret-action')?.value || 'ArchiveZip';
  const isDelete = action === 'Delete';
  document.getElementById('ret-archive-dest-wrap')?.classList.toggle('hidden', isDelete);
  document.getElementById('ret-delete-policy-warn')?.classList.toggle('hidden', !isDelete);
  const lbl = document.getElementById('ret-enabled-label');
  if (lbl) {
    lbl.textContent = isDelete
      ? '有効化フラグ (※ 削除ポリシーは定期実行対象外・手動のみ)'
      : '定期アーカイブを有効にする';
  }
}

/**
 * [resetRetentionForm] 保持ポリシー作成・編集フォームを初期状態へ戻します。
 * @returns {void} なし
 */
function resetRetentionForm() {
  editingRetentionPolicyId = '';
  const titleEl = document.getElementById('ret-form-title');
  if (titleEl) titleEl.textContent = '保持ポリシーの新規作成';
  const saveBtn = document.getElementById('btn-ret-save-policy');
  if (saveBtn) saveBtn.textContent = 'ポリシーを作成';
  document.getElementById('btn-ret-cancel-edit')?.classList.add('hidden');

  const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val; };
  const setChk = (id, checked) => { const el = document.getElementById(id); if (el) el.checked = Boolean(checked); };

  setVal('ret-name', '');
  setVal('ret-target-path', '/');
  setVal('ret-days', '30');
  setVal('ret-age-basis', 'LastWriteTimeUtc');
  setVal('ret-action', 'ArchiveZip');
  setVal('ret-archive-dest', '');
  setVal('ret-file-pattern', '*');
  setVal('ret-exclude-patterns', '');
  setChk('ret-include-subdirs', true);
  setChk('ret-delete-empty-dirs', false);
  setChk('ret-enabled', false);
  onRetentionActionChanged();
}

/**
 * [editRetentionPolicy] 指定されたポリシーの内容をフォームへロードして編集モードへ切り替えます。
 * @param {string} policyId - 編集対象ポリシー ID
 * @returns {void} なし
 */
function editRetentionPolicy(policyId) {
  const p = cachedRetentionPolicies.find(x => x.id === policyId);
  if (!p) return;
  editingRetentionPolicyId = p.id;
  const titleEl = document.getElementById('ret-form-title');
  if (titleEl) titleEl.textContent = `保持ポリシーを編集: ${p.name}`;
  const saveBtn = document.getElementById('btn-ret-save-policy');
  if (saveBtn) saveBtn.textContent = '変更を保存';
  document.getElementById('btn-ret-cancel-edit')?.classList.remove('hidden');

  const setVal = (id, val) => { const el = document.getElementById(id); if (el) el.value = val == null ? '' : String(val); };
  const setChk = (id, checked) => { const el = document.getElementById(id); if (el) el.checked = Boolean(checked); };

  setVal('ret-name', p.name);
  setVal('ret-target-path', p.targetVirtualPath);
  setVal('ret-days', String(p.retentionDays));
  setVal('ret-age-basis', p.ageBasis);
  setVal('ret-action', p.action);
  setVal('ret-archive-dest', p.archiveDestinationPath || '');
  setVal('ret-file-pattern', p.filePattern || '*');
  setVal('ret-exclude-patterns', p.excludePatterns || '');
  setChk('ret-include-subdirs', p.includeSubdirectories);
  setChk('ret-delete-empty-dirs', p.deleteEmptyDirectories);
  setChk('ret-enabled', p.enabled);
  onRetentionActionChanged();
}

/**
 * [loadRetentionData] スケジュール設定・ポリシー一覧・マウント候補・直近実行履歴を並列取得して描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadRetentionData() {
  if (!isAuthenticated) return;
  const [stRes, polRes, histRes] = await Promise.all([
    api('/api/v1/retention/settings'),
    api('/api/v1/retention/policies'),
    api('/api/v1/retention/history?limit=50'),
  ]);

  if (stRes.ok && stRes.data) {
    const chk = document.getElementById('ret-scheduler-enabled');
    const intInp = document.getElementById('ret-interval-minutes');
    const maxInp = document.getElementById('ret-max-files');
    if (chk) chk.checked = Boolean(stRes.data.schedulerEnabled);
    if (intInp) intInp.value = String(stRes.data.checkIntervalMinutes || 360);
    if (maxInp) maxInp.value = String(stRes.data.maxFilesPerRun || 1000);
  }

  if (polRes.ok && polRes.data) {
    cachedRetentionPolicies = Array.isArray(polRes.data.policies) ? polRes.data.policies : [];
    cachedRetentionMounts = Array.isArray(polRes.data.mountCandidates) ? polRes.data.mountCandidates : [];
    renderRetentionMountSelect();
    renderRetentionPoliciesTable();
  }

  if (histRes.ok && Array.isArray(histRes.data)) {
    cachedRetentionHistory = histRes.data;
    renderRetentionHistoryTable();
  }

  const isSuper = currentRole === 'SuperAdmin';
  ['btn-ret-save-settings', 'btn-ret-save-policy', 'btn-retention-run-all'].forEach(id => {
    const btn = document.getElementById(id);
    if (btn) btn.disabled = !isSuper || retentionBusy;
  });
}

/**
 * [renderRetentionMountSelect] マウント候補ドロップダウンを XSS 安全に再構築します。
 * @returns {void} なし
 */
function renderRetentionMountSelect() {
  const sel = document.getElementById('ret-mount-select');
  if (!sel) return;
  sel.replaceChildren();
  const placeholder = document.createElement('option');
  placeholder.value = '';
  placeholder.textContent = '-- マウント選択 --';
  sel.appendChild(placeholder);
  for (const m of cachedRetentionMounts) {
    const opt = document.createElement('option');
    opt.value = m.virtualPath;
    const suffix = m.supported ? (m.isReadOnly ? ' (RO)' : '') : ` (${m.providerType}: 未対応)`;
    opt.textContent = `${m.virtualPath}${suffix}`;
    sel.appendChild(opt);
  }
}

/**
 * [renderRetentionPoliciesTable] 保持ポリシー一覧テーブルを textContent のみで描画します。
 * @returns {void} なし
 */
function renderRetentionPoliciesTable() {
  const tbody = document.getElementById('ret-policies-tbody');
  if (!tbody) return;
  tbody.replaceChildren();
  if (cachedRetentionPolicies.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 6;
    td.className = 'muted';
    td.textContent = '登録されている保持ポリシーはありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  const isSuper = currentRole === 'SuperAdmin';
  for (const p of cachedRetentionPolicies) {
    const tr = document.createElement('tr');

    const tdName = document.createElement('td');
    tdName.textContent = p.name;
    tr.appendChild(tdName);

    const tdPath = document.createElement('td');
    const codePath = document.createElement('code');
    codePath.textContent = p.targetVirtualPath;
    tdPath.appendChild(codePath);
    tr.appendChild(tdPath);

    const tdDays = document.createElement('td');
    tdDays.textContent = `${p.retentionDays} 日`;
    tr.appendChild(tdDays);

    const tdAction = document.createElement('td');
    const badge = document.createElement('span');
    badge.className = 'health-badge';
    if (p.action === 'Delete') {
      badge.classList.add('health-error');
      badge.textContent = 'Delete (手動のみ)';
    } else if (p.action === 'ArchiveMove') {
      badge.classList.add('health-ok');
      badge.textContent = 'ArchiveMove';
    } else {
      badge.classList.add('retention-badge-zip');
      badge.textContent = 'ArchiveZip';
    }
    tdAction.appendChild(badge);
    tr.appendChild(tdAction);

    const tdEnabled = document.createElement('td');
    tdEnabled.textContent = p.action === 'Delete'
      ? '対象外 (手動のみ)'
      : (p.enabled ? '有効' : '無効');
    tr.appendChild(tdEnabled);

    const tdOps = document.createElement('td');
    const opsWrap = document.createElement('div');
    opsWrap.className = 'retention-row-ops';

    const mkBtn = (text, cls, disabled, onClick) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = cls;
      b.textContent = text;
      b.disabled = disabled;
      b.addEventListener('click', onClick);
      return b;
    };

    opsWrap.appendChild(mkBtn('テスト実行', 'small', retentionBusy, () => void runRetentionDryRun(p.id)));
    opsWrap.appendChild(mkBtn('手動実行', p.action === 'Delete' ? 'danger' : 'small', !isSuper || retentionBusy, () => onClickManualRunRetention(p)));
    opsWrap.appendChild(mkBtn('編集', 'small', !isSuper || retentionBusy, () => editRetentionPolicy(p.id)));
    opsWrap.appendChild(mkBtn('削除', 'danger', !isSuper || retentionBusy, () => void deleteRetentionPolicy(p)));
    tdOps.appendChild(opsWrap);
    tr.appendChild(tdOps);

    tbody.appendChild(tr);
  }
}

/**
 * [renderRetentionHistoryTable] 直近の実行履歴テーブルを textContent のみで描画します。
 * @returns {void} なし
 */
function renderRetentionHistoryTable() {
  const tbody = document.getElementById('ret-history-tbody');
  if (!tbody) return;
  tbody.replaceChildren();
  if (cachedRetentionHistory.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 7;
    td.className = 'muted';
    td.textContent = '実行履歴はありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  for (const h of cachedRetentionHistory) {
    const tr = document.createElement('tr');
    const addCell = (text) => {
      const td = document.createElement('td');
      td.textContent = text;
      tr.appendChild(td);
    };
    addCell(h.startedAtUtc ? formatDisplayDateTime(h.startedAtUtc, 'datetime-sec') : '-');
    addCell(h.policyName || '-');
    addCell(h.action || '-');
    addCell(h.trigger || '-');
    addCell(h.status || '-');
    addCell(`${h.processedCount || 0} 件 / ${formatRetentionBytes(h.reclaimedBytes)}`);
    addCell(h.summaryMessage || '-');
    tbody.appendChild(tr);
  }
}

/**
 * [saveRetentionSettings] 全体定期アーカイブスケジュール設定を PUT /api/v1/retention/settings へ保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveRetentionSettings() {
  if (retentionBusy || currentRole !== 'SuperAdmin') return;
  const schedulerEnabled = Boolean(document.getElementById('ret-scheduler-enabled')?.checked);
  const checkIntervalMinutes = Number(document.getElementById('ret-interval-minutes')?.value || 360);
  const maxFilesPerRun = Number(document.getElementById('ret-max-files')?.value || 1000);

  retentionBusy = true;
  showRetentionFeedback('');
  showRetentionError('');
  try {
    const r = await api('/api/v1/retention/settings', 'PUT', {
      schedulerEnabled,
      checkIntervalMinutes,
      maxFilesPerRun,
    });
    if (!r.ok) {
      showRetentionError(extractApiError(r) || 'スケジュール設定の保存に失敗しました。');
      return;
    }
    showRetentionFeedback(schedulerEnabled
      ? `定期アーカイブ設定を保存しました。${checkIntervalMinutes} 分間隔・上限 ${maxFilesPerRun} 件で実行されます。削除ポリシーは常に手動のみです。`
      : '定期アーカイブ設定を無効として保存しました。');
    await loadRetentionData();
  } finally {
    retentionBusy = false;
  }
}

/**
 * [saveRetentionPolicy] 入力フォームの内容で保持ポリシーを新規作成または更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveRetentionPolicy() {
  if (retentionBusy || currentRole !== 'SuperAdmin') return;
  const payload = {
    name: (document.getElementById('ret-name')?.value || '').trim(),
    enabled: Boolean(document.getElementById('ret-enabled')?.checked),
    targetVirtualPath: (document.getElementById('ret-target-path')?.value || '/').trim(),
    includeSubdirectories: Boolean(document.getElementById('ret-include-subdirs')?.checked),
    filePattern: (document.getElementById('ret-file-pattern')?.value || '*').trim(),
    excludePatterns: (document.getElementById('ret-exclude-patterns')?.value || '').trim(),
    ageBasis: document.getElementById('ret-age-basis')?.value || 'LastWriteTimeUtc',
    retentionDays: Number(document.getElementById('ret-days')?.value || 30),
    action: document.getElementById('ret-action')?.value || 'ArchiveZip',
    archiveDestinationPath: (document.getElementById('ret-archive-dest')?.value || '').trim() || null,
    deleteEmptyDirectories: Boolean(document.getElementById('ret-delete-empty-dirs')?.checked),
  };

  retentionBusy = true;
  showRetentionFeedback('');
  showRetentionError('');
  try {
    const isEdit = Boolean(editingRetentionPolicyId);
    const url = isEdit
      ? `/api/v1/retention/policies/${encodeURIComponent(editingRetentionPolicyId)}`
      : '/api/v1/retention/policies';
    const r = await api(url, isEdit ? 'PUT' : 'POST', payload);
    if (!r.ok) {
      showRetentionError(extractApiError(r) || '保持ポリシーの保存に失敗しました。');
      return;
    }
    showRetentionFeedback(isEdit ? '保持ポリシーを更新しました。' : '保持ポリシーを作成しました。');
    resetRetentionForm();
    await loadRetentionData();
  } finally {
    retentionBusy = false;
  }
}

/**
 * [deleteRetentionPolicy] 指定された保持ポリシー定義を DB から削除します（実ファイルには触れません）。
 * @param {object} policy - 削除対象ポリシー
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteRetentionPolicy(policy) {
  if (retentionBusy || currentRole !== 'SuperAdmin') return;
  if (!confirm(`保持ポリシー「${policy.name}」の定義を削除しますか？(実ファイルは削除されません)`)) return;
  retentionBusy = true;
  showRetentionFeedback('');
  showRetentionError('');
  try {
    const r = await api(`/api/v1/retention/policies/${encodeURIComponent(policy.id)}`, 'DELETE');
    if (!r.ok) {
      showRetentionError(extractApiError(r) || '保持ポリシーの削除に失敗しました。');
      return;
    }
    if (editingRetentionPolicyId === policy.id) resetRetentionForm();
    showRetentionFeedback(`保持ポリシー「${policy.name}」を削除しました。`);
    await loadRetentionData();
  } finally {
    retentionBusy = false;
  }
}

/**
 * [runRetentionDryRun] 指定ポリシーの Dry-Run シミュレーションを実行し、対象プレビューを描画します。
 * @param {string} policyId - 対象ポリシー ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function runRetentionDryRun(policyId) {
  if (retentionBusy) return;
  retentionBusy = true;
  showRetentionFeedback('');
  showRetentionError('');
  try {
    const r = await api(`/api/v1/retention/policies/${encodeURIComponent(policyId)}/dry-run`, 'POST');
    if (!r.ok || !r.data) {
      showRetentionError(extractApiError(r) || 'テスト実行 (Dry-Run) に失敗しました。');
      return;
    }
    renderRetentionPreview(r.data);
    showRetentionFeedback(`テスト実行完了: ${r.data.summaryMessage}`);
  } finally {
    retentionBusy = false;
  }
}

/**
 * [renderRetentionPreview] Dry-Run プレビュー結果を textContent のみでテーブル描画します。
 * @param {object} result - 実行結果 DTO
 * @returns {void} なし
 */
function renderRetentionPreview(result) {
  const panel = document.getElementById('ret-preview-panel');
  const titleEl = document.getElementById('ret-preview-title');
  const sumEl = document.getElementById('ret-preview-summary');
  const tbody = document.getElementById('ret-preview-tbody');
  if (!panel || !tbody) return;
  if (titleEl) titleEl.textContent = `Dry-Run プレビュー: ${result.policyName || '-'}`;
  if (sumEl) sumEl.textContent = result.summaryMessage || '';
  tbody.replaceChildren();
  const list = Array.isArray(result.previewFiles) ? result.previewFiles : [];
  if (list.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 4;
    td.className = 'muted';
    td.textContent = '対象となるファイルはありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
  } else {
    for (const f of list) {
      const tr = document.createElement('tr');
      const add = (t) => { const td = document.createElement('td'); td.textContent = t; tr.appendChild(td); };
      add(f.relativePath || '-');
      add(formatRetentionBytes(f.sizeBytes));
      add(f.basisTimestampUtc ? formatDisplayDateTime(f.basisTimestampUtc, 'datetime-sec') : '-');
      add(f.plannedAction || '-');
      tbody.appendChild(tr);
    }
  }
  panel.classList.remove('hidden');
}

/**
 * [closeRetentionPreview] Dry-Run プレビューパネルを閉じます。
 * @returns {void} なし
 */
function closeRetentionPreview() {
  document.getElementById('ret-preview-panel')?.classList.add('hidden');
}

/**
 * [onClickManualRunRetention] 手動実行ボタン押下時の分岐。Delete の場合は必ず専用警告確認ボックスを表示します。
 * @param {object} policy - 実行対象ポリシー
 * @returns {void} なし
 */
function onClickManualRunRetention(policy) {
  if (retentionBusy || currentRole !== 'SuperAdmin') return;
  if (policy.action === 'Delete') {
    pendingDeleteRunPolicy = policy;
    const box = document.getElementById('ret-delete-confirm-box');
    const title = document.getElementById('ret-delete-confirm-title');
    const chk = document.getElementById('ret-delete-confirm-chk');
    const btn = document.getElementById('btn-ret-confirm-delete-run');
    if (title) title.textContent = `手動削除の最終確認: 「${policy.name}」 (${policy.targetVirtualPath})`;
    if (chk) chk.checked = false;
    if (btn) btn.disabled = true;
    box?.classList.remove('hidden');
    return;
  }
  void executeRetentionPolicy(policy.id, false);
}

/**
 * [onRetentionDeleteConfirmChanged] 削除確認チェックボックスの状態に応じて実行ボタンの有効状態を同期します。
 * @returns {void} なし
 */
function onRetentionDeleteConfirmChanged() {
  const checked = Boolean(document.getElementById('ret-delete-confirm-chk')?.checked);
  const btn = document.getElementById('btn-ret-confirm-delete-run');
  if (btn) btn.disabled = !checked;
}

/**
 * [cancelRetentionDeleteConfirm] 手動削除確認ボックスを閉じます。
 * @returns {void} なし
 */
function cancelRetentionDeleteConfirm() {
  pendingDeleteRunPolicy = null;
  document.getElementById('ret-delete-confirm-box')?.classList.add('hidden');
}

/**
 * [executeConfirmedRetentionDelete] 明示確認後に confirmDelete: true を付けて Delete ポリシーを手動実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function executeConfirmedRetentionDelete() {
  const target = pendingDeleteRunPolicy;
  const checked = Boolean(document.getElementById('ret-delete-confirm-chk')?.checked);
  if (!target || !checked) return;
  cancelRetentionDeleteConfirm();
  await executeRetentionPolicy(target.id, true);
}

/**
 * [executeRetentionPolicy] 指定ポリシーの手動本番実行 API を呼び出します。
 * @param {string} policyId - 対象ポリシー ID
 * @param {boolean} confirmDelete - Delete 実行確認フラグ
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function executeRetentionPolicy(policyId, confirmDelete) {
  if (retentionBusy || currentRole !== 'SuperAdmin') return;
  retentionBusy = true;
  showRetentionFeedback('');
  showRetentionError('');
  try {
    const r = await api(`/api/v1/retention/policies/${encodeURIComponent(policyId)}/run`, 'POST', {
      confirmDelete: Boolean(confirmDelete),
    });
    if (!r.ok || !r.data) {
      showRetentionError(extractApiError(r) || '保持ポリシーの実行に失敗しました。');
      return;
    }
    showRetentionFeedback(r.data.summaryMessage || '実行を完了しました。');
    await loadRetentionData();
  } finally {
    retentionBusy = false;
  }
}

/**
 * [runAllArchivePolicies] 有効なアーカイブ系ポリシーのみ一括手動実行します（Delete は常にスキップ）。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function runAllArchivePolicies() {
  if (retentionBusy || currentRole !== 'SuperAdmin') return;
  retentionBusy = true;
  showRetentionFeedback('');
  showRetentionError('');
  try {
    const r = await api('/api/v1/retention/run-all', 'POST', { dryRun: false });
    if (!r.ok || !Array.isArray(r.data)) {
      showRetentionError(extractApiError(r) || 'アーカイブ一括実行に失敗しました。');
      return;
    }
    showRetentionFeedback(`有効なアーカイブポリシーを一括実行しました。${r.data.length} 件を評価しました。削除ポリシーは常に対象外です。`);
    await loadRetentionData();
  } finally {
    retentionBusy = false;
  }
}

