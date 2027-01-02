/**
 * @file backups.js
 * @description 設定バックアップ/リストア・定期自動バックアップ設定・サーバー内バックアップ一覧/削除/整理
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-29
 */

const BACKUP_CATEGORIES = [
  { key: 'serverSettings', label: 'サーバー設定' },
  { key: 'ftpUsersAndGroups', label: 'FTPユーザー & グループ' },
  { key: 'vfsAndAcl', label: 'VFS & マウント・ACL' },
  { key: 'tlsCertificates', label: 'TLS 証明書' },
  { key: 'adminAccounts', label: '管理者アカウント' }
];
let cachedBackupFileText = '';
let cachedBackupPreview = null;
let cachedAutoBackupSettings = null;
let cachedBackupFileList = null;
let backupFilesPage = 1;
let selectedServerBackupFileName = '';
let pendingDeleteServerBackupFileName = '';
let restoreSourceServerFileName = '';

/**
 * [initBackupRestoreScreen] SCR-044 画面を開いた際にメッセージ枠・入力状態・自動バックアップ設定・一覧を初期化します。
 * @returns {void} なし
 */
function initBackupRestoreScreen() {
  renderInlineErrorBox('backup-export-error', []);
  renderInlineFeedbackBox('backup-export-feedback', '');
  renderInlineErrorBox('backup-auto-error', []);
  renderInlineFeedbackBox('backup-auto-feedback', '');
  renderInlineErrorBox('backup-files-error', []);
  renderInlineFeedbackBox('backup-files-feedback', '');
  renderInlineErrorBox('backup-restore-error', []);
  renderInlineFeedbackBox('backup-restore-feedback', '');
  onBackupExportModeChanged();
  onBackupRestoreModeChanged();
  loadAutoBackupSettings();
  loadBackupFiles(1);
}

/**
 * [switchBackupTab] SCR-044 内のタブ(バックアップ作成 / 定期自動バックアップ / サーバー内バックアップ一覧 / リストア)を切り替えます。
 * @param {'export'|'auto'|'files'|'restore'} tab - 表示するタブ名
 * @returns {void} なし
 */
function switchBackupTab(tab) {
  const normalized = ['export', 'auto', 'files', 'restore'].includes(tab) ? tab : 'export';
  for (const key of ['export', 'auto', 'files', 'restore']) {
    document.getElementById(`backup-tab-${key}`)?.classList.toggle('hidden', key !== normalized);
    document.getElementById(`backup-tab-btn-${key}`)?.classList.toggle('active', key === normalized);
  }
  if (normalized === 'auto') {
    loadAutoBackupSettings();
  } else if (normalized === 'files') {
    loadBackupFiles(backupFilesPage || 1);
  }
}

/**
 * [onBackupExportModeChanged] 一括または個別選択ラジオボタンに応じてエクスポート対象チェックボックスの活性状態を更新します。
 * @returns {void} なし
 */
function onBackupExportModeChanged() {
  const mode = document.querySelector('input[name="backup-export-mode"]:checked')?.value || 'all';
  const isAll = mode === 'all';
  for (const cat of BACKUP_CATEGORIES) {
    const cb = document.getElementById(`bk-exp-${cat.key}`);
    if (!cb) continue;
    if (isAll) cb.checked = true;
    cb.disabled = isAll;
  }
}

/**
 * [executeBackupExport] 入力内容とパスフレーズを検証し、暗号化バックアップ(.jfbak)を作成してダウンロードします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function executeBackupExport() {
  renderInlineErrorBox('backup-export-error', []);
  renderInlineFeedbackBox('backup-export-feedback', '');

  const mode = document.querySelector('input[name="backup-export-mode"]:checked')?.value || 'all';
  const selected = BACKUP_CATEGORIES
    .filter(c => document.getElementById(`bk-exp-${c.key}`)?.checked)
    .map(c => c.key);
  const passphrase = document.getElementById('bk-exp-pass')?.value || '';
  const confirmPass = document.getElementById('bk-exp-pass-confirm')?.value || '';

  const errors = [];
  if (mode === 'custom' && selected.length === 0) {
    errors.push('対象カテゴリを 1 つ以上選択してください。');
  }
  if (!passphrase) {
    errors.push('暗号化パスフレーズを入力してください。');
  } else if (passphrase.length < 12) {
    errors.push('パスフレーズは 12 文字以上で入力してください。');
  }
  if (passphrase && passphrase !== confirmPass) {
    errors.push('確認用パスフレーズが一致しません。');
  }
  if (errors.length > 0) {
    renderInlineErrorBox('backup-export-error', errors);
    return;
  }

  const btn = document.getElementById('btn-backup-export');
  if (btn) btn.disabled = true;
  try {
    const headers = {
      'Content-Type': 'application/json',
      'X-Requested-With': 'JinraiFTPD'
    };
    if (accessToken) headers['Authorization'] = `Bearer ${accessToken}`;

    const resp = await fetch('/api/v1/backup/export', {
      method: 'POST',
      credentials: 'same-origin',
      headers,
      body: JSON.stringify({
        mode,
        categories: mode === 'all' ? BACKUP_CATEGORIES.map(c => c.key) : selected,
        passphrase,
        confirmPassphrase: confirmPass
      })
    });

    if (resp.status === 401) {
      handleSessionExpired('セッションがタイムアウトしました。再度ログインしてください。');
      return;
    }

    if (!resp.ok) {
      const text = await resp.text();
      let data = null;
      try { data = text ? JSON.parse(text) : null; } catch { data = text; }
      renderInlineErrorBox('backup-export-error', extractApiErrorList({ status: resp.status, statusText: resp.statusText, data }));
      return;
    }

    const blob = await resp.blob();
    const disp = resp.headers.get('Content-Disposition') || '';
    const match = /filename="?([^";]+)"?/i.exec(disp);
    const fileName = match ? match[1] : 'jinraiftpd-backup.jfbak';

    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);

    document.getElementById('bk-exp-pass').value = '';
    document.getElementById('bk-exp-pass-confirm').value = '';
    renderInlineFeedbackBox('backup-export-feedback', `暗号化バックアップを作成しました(${fileName})`);
  } catch (err) {
    renderInlineErrorBox('backup-export-error', [err?.message || 'バックアップの作成中に通信エラーが発生しました。']);
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [onAutoBackupScheduleChanged] 実行スケジュール(毎日/毎週)に応じて曜日セレクトの表示を切り替えます。
 * @returns {void} なし
 */
function onAutoBackupScheduleChanged() {
  const freq = document.getElementById('bk-auto-freq')?.value || 'Daily';
  document.getElementById('bk-auto-dow-wrap')?.classList.toggle('hidden', freq !== 'Weekly');
}

/**
 * [onAutoBackupModeChanged] 定期自動バックアップの対象選択モード(一括/個別)を更新します。
 * @returns {void} なし
 */
function onAutoBackupModeChanged() {
  const mode = document.querySelector('input[name="backup-auto-mode"]:checked')?.value || 'all';
  const isAll = mode === 'all';
  for (const cat of BACKUP_CATEGORIES) {
    const cb = document.getElementById(`bk-auto-cat-${cat.key}`);
    if (!cb) continue;
    if (isAll) cb.checked = true;
    cb.disabled = isAll;
  }
}

/**
 * [onAutoBackupRetentionPresetChanged] 保持日数プリセット選択に応じて任意入力欄を表示・同期します。
 * @returns {void} なし
 */
function onAutoBackupRetentionPresetChanged() {
  const preset = document.getElementById('bk-auto-ret-preset')?.value || '30';
  const isCustom = preset === 'custom';
  document.getElementById('bk-auto-ret-custom-wrap')?.classList.toggle('hidden', !isCustom);
}

/**
 * [renderAutoBackupLastRun] 最終自動バックアップ実行結果とドライブ容量表示を更新します。
 * @returns {void} なし
 */
function renderAutoBackupLastRun() {
  const d = cachedAutoBackupSettings;
  if (!d) return;

  const labelEl = document.getElementById('bk-auto-drive-label');
  const pctEl = document.getElementById('bk-auto-drive-pct');
  const barEl = document.getElementById('bk-auto-drive-bar');
  const warnEl = document.getElementById('bk-auto-drive-warn');
  const lastEl = document.getElementById('bk-auto-last-run');

  const pct = Number(d.driveUsagePercent || 0);
  const availStr = formatBytes(d.driveAvailableBytes || 0);
  const totalStr = formatBytes(d.driveTotalBytes || 0);
  if (labelEl) {
    labelEl.textContent = `保存先ドライブ(${d.driveName || '-'})空き容量: ${availStr} / ${totalStr}`;
  }
  if (pctEl) {
    pctEl.textContent = `使用率 ${pct.toFixed(1)}%`;
  }
  if (barEl) {
    barEl.style.width = `${Math.max(0, Math.min(100, pct))}%`;
    barEl.classList.remove('bk-bar-ok', 'bk-bar-warn', 'bk-bar-danger');
    barEl.classList.add(pct >= 80 ? 'bk-bar-danger' : (pct >= 65 ? 'bk-bar-warn' : 'bk-bar-ok'));
  }
  if (warnEl) {
    if (d.driveCapacityWarning) {
      warnEl.textContent = `保存先ドライブの使用率が 80% 以上(現在 ${pct.toFixed(1)}%)のため、自動・即時バックアップは停止されます。古いバックアップを削除してください。`;
      warnEl.classList.remove('hidden');
    } else {
      warnEl.textContent = '';
      warnEl.classList.add('hidden');
    }
  }
  if (lastEl) {
    if (d.lastRunAtUtc) {
      const dt = formatDisplayDateTime(d.lastRunAtUtc, 'datetime-sec');
      lastEl.textContent = `最終実行(${dt}) / 状態: ${d.lastRunStatus || '-'} - ${d.lastRunMessage || ''}`;
    } else {
      lastEl.textContent = '最終実行: 未実行';
    }
  }
}

/**
 * [loadAutoBackupSettings] 定期自動バックアップ設定とドライブ使用率を API から読み込みフォームへ反映します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadAutoBackupSettings() {
  const r = await api('/api/v1/backup/auto/settings');
  if (!r.ok || !r.data) {
    renderInlineErrorBox('backup-auto-error', extractApiErrorList(r));
    return;
  }

  const d = r.data;
  cachedAutoBackupSettings = d;

  const enabledEl = document.getElementById('bk-auto-enabled');
  const freqEl = document.getElementById('bk-auto-freq');
  const dowEl = document.getElementById('bk-auto-dow');
  const timeEl = document.getElementById('bk-auto-time');
  const dirEl = document.getElementById('bk-auto-dir');
  const passStatusEl = document.getElementById('bk-auto-pass-status');
  const retPresetEl = document.getElementById('bk-auto-ret-preset');
  const retCustomEl = document.getElementById('bk-auto-ret-custom');
  const keepOneEl = document.getElementById('bk-auto-keep-one');

  if (enabledEl) enabledEl.checked = !!d.enabled;
  if (freqEl) freqEl.value = d.scheduleFrequency === 'Weekly' ? 'Weekly' : 'Daily';
  if (dowEl) dowEl.value = String(d.dayOfWeek ?? 0);
  if (timeEl) timeEl.value = d.timeOfDay || '03:00';
  if (dirEl) dirEl.value = d.backupDirectory || d.defaultBackupDirectory || '';

  const modeVal = d.mode === 'custom' ? 'custom' : 'all';
  const radio = document.querySelector(`input[name="backup-auto-mode"][value="${modeVal}"]`);
  if (radio) radio.checked = true;
  const selectedSet = new Set(Array.isArray(d.categories) ? d.categories : []);
  for (const cat of BACKUP_CATEGORIES) {
    const cb = document.getElementById(`bk-auto-cat-${cat.key}`);
    if (cb) cb.checked = modeVal === 'all' || selectedSet.has(cat.key);
  }

  if (passStatusEl) {
    passStatusEl.textContent = d.passphraseConfigured
      ? '暗号化パスフレーズ: 設定済み(変更しない場合は空欄)'
      : '暗号化パスフレーズ: 未設定(有効化時に 12 文字以上必須)';
  }

  const retDays = Number(d.retentionDays ?? 30);
  if ([0, 7, 14, 30, 365].includes(retDays)) {
    if (retPresetEl) retPresetEl.value = String(retDays);
  } else {
    if (retPresetEl) retPresetEl.value = 'custom';
    if (retCustomEl) retCustomEl.value = String(retDays > 0 ? retDays : 30);
  }
  if (keepOneEl) keepOneEl.checked = d.keepAtLeastOne !== false;

  onAutoBackupScheduleChanged();
  onAutoBackupModeChanged();
  onAutoBackupRetentionPresetChanged();
  renderAutoBackupLastRun();
  updateRestoreStoredPassphraseVisibility();
}

/**
 * [saveAutoBackupSettings] 定期自動バックアップ設定を検証し API へ保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveAutoBackupSettings() {
  renderInlineErrorBox('backup-auto-error', []);
  renderInlineFeedbackBox('backup-auto-feedback', '');

  const enabled = !!document.getElementById('bk-auto-enabled')?.checked;
  const scheduleFrequency = document.getElementById('bk-auto-freq')?.value || 'Daily';
  const dayOfWeek = Number(document.getElementById('bk-auto-dow')?.value || 0);
  const timeOfDay = (document.getElementById('bk-auto-time')?.value || '03:00').trim();
  const backupDirectory = (document.getElementById('bk-auto-dir')?.value || '').trim();
  const mode = document.querySelector('input[name="backup-auto-mode"]:checked')?.value || 'all';
  const categories = mode === 'all'
    ? BACKUP_CATEGORIES.map(c => c.key)
    : BACKUP_CATEGORIES.filter(c => document.getElementById(`bk-auto-cat-${c.key}`)?.checked).map(c => c.key);
  const passphrase = document.getElementById('bk-auto-pass')?.value || '';
  const confirmPassphrase = document.getElementById('bk-auto-pass-confirm')?.value || '';
  const preset = document.getElementById('bk-auto-ret-preset')?.value || '30';
  const retentionDays = preset === 'custom'
    ? Number(document.getElementById('bk-auto-ret-custom')?.value || 0)
    : Number(preset);
  const keepAtLeastOne = !!document.getElementById('bk-auto-keep-one')?.checked;

  const errors = [];
  if (mode === 'custom' && categories.length === 0) {
    errors.push('バックアップ対象カテゴリを 1 つ以上選択してください。');
  }
  if (preset === 'custom' && (!Number.isInteger(retentionDays) || retentionDays < 1 || retentionDays > 3650)) {
    errors.push('保持日数は 1〜3650 日の範囲で入力してください。');
  }
  if (passphrase || confirmPassphrase) {
    if (passphrase.length < 12) errors.push('暗号化パスフレーズは 12 文字以上で入力してください。');
    if (passphrase !== confirmPassphrase) errors.push('確認用パスフレーズが一致しません。');
  }
  if (errors.length > 0) {
    renderInlineErrorBox('backup-auto-error', errors);
    return;
  }

  const btn = document.getElementById('btn-backup-auto-save');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/backup/auto/settings', 'PUT', {
      enabled,
      scheduleFrequency,
      dayOfWeek,
      timeOfDay,
      backupDirectory: backupDirectory || null,
      mode,
      categories,
      passphrase: passphrase || null,
      confirmPassphrase: confirmPassphrase || null,
      retentionDays,
      keepAtLeastOne
    });
    if (!r.ok || !r.data) {
      renderInlineErrorBox('backup-auto-error', extractApiErrorList(r));
      return;
    }

    document.getElementById('bk-auto-pass').value = '';
    document.getElementById('bk-auto-pass-confirm').value = '';
    cachedAutoBackupSettings = r.data;
    await loadAutoBackupSettings();
    renderInlineFeedbackBox('backup-auto-feedback', '定期自動バックアップ設定を保存しました。');
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [runAutoBackupNow] 現在の設定で即時バックアップを実行し、容量チェックと結果表示を行います。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function runAutoBackupNow() {
  renderInlineErrorBox('backup-auto-error', []);
  renderInlineFeedbackBox('backup-auto-feedback', '');
  const btn = document.getElementById('btn-backup-auto-run');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '実行中...';
  }
  try {
    const r = await api('/api/v1/backup/auto/run', 'POST');
    await loadAutoBackupSettings();
    await loadBackupFiles(1);
    if (!r.ok || !r.data) {
      renderInlineErrorBox('backup-auto-error', extractApiErrorList(r));
      return;
    }
    renderInlineFeedbackBox('backup-auto-feedback', r.data.message || 'バックアップを作成しました。');
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = '今すぐバックアップを実行';
    }
  }
}

/**
 * [renderBackupFilesTable] キャッシュ済みサーバー内バックアップ一覧およびページネーションを描画します。
 * @returns {void} なし
 */
function renderBackupFilesTable() {
  const data = cachedBackupFileList;
  const tbody = document.getElementById('bk-files-tbody');
  const driveSummaryEl = document.getElementById('bk-files-drive-summary');
  const pageSummaryEl = document.getElementById('bk-files-page-summary');
  const pageNavEl = document.getElementById('bk-files-pagination');
  if (!data || !tbody) return;

  const pct = Number(data.driveUsagePercent || 0);
  if (driveSummaryEl) {
    driveSummaryEl.textContent = `保存先(${data.backupDirectory || '-'}) / ドライブ ${data.driveName || '-'} 使用率 ${pct.toFixed(1)}% (空き: ${formatBytes(data.driveAvailableBytes || 0)})`;
  }

  const items = Array.isArray(data.items) ? data.items : [];
  if (items.length === 0) {
    tbody.innerHTML = '<tr><td colspan="6" class="muted">サーバー内にバックアップファイルはありません。</td></tr>';
  } else {
    tbody.innerHTML = items.map(item => {
      const checked = selectedServerBackupFileName === item.fileName ? 'checked' : '';
      const kindCls = item.kind === 'PreRestore' ? 'u-bk-kind-prerestore' : 'u-bk-kind-default';
      const dt = formatDisplayDateTime(item.createdAtUtc, 'datetime-sec');
      return `<tr>
        <td data-label="選択" class="u-st-407"><input type="radio" name="bk-server-file-radio" value="${esc(item.fileName)}" ${checked} data-ui-change="selectServerBackupFile" /></td>
        <td data-label="ファイル名"><code>${esc(item.fileName)}</code></td>
        <td data-label="作成日時">${esc(dt)}</td>
        <td data-label="サイズ">${esc(formatBytes(item.sizeBytes))}</td>
        <td data-label="種別"><span class="u-bk-kind-badge ${kindCls}">${esc(item.kindDisplay)}</span></td>
        <td data-label="操作" class="u-st-404">
          <button type="button" class="small" data-ui-click="downloadServerBackupFile" data-ui-arg0="${esc(item.fileName)}">ダウンロード</button>
          <button type="button" class="small danger" data-ui-click="requestDeleteServerBackupFile" data-ui-arg0="${esc(item.fileName)}">削除</button>
        </td>
      </tr>`;
    }).join('');
  }

  const total = Number(data.totalCount || 0);
  const totalPages = Number(data.totalPages || 0);
  const current = Number(data.page || 1);
  const pageSize = Number(data.pageSize || 20);
  if (pageSummaryEl) {
    if (total === 0) {
      pageSummaryEl.textContent = '全 0 件';
    } else {
      const from = (current - 1) * pageSize + 1;
      const to = Math.min(total, current * pageSize);
      pageSummaryEl.textContent = `全 ${total} 件中 ${from}〜${to} 件を表示(ページ ${current} / ${totalPages})`;
    }
  }

  if (pageNavEl) {
    if (totalPages <= 1) {
      pageNavEl.innerHTML = '';
    } else {
      const btns = [];
      btns.push(`<button type="button" class="small" data-ui-click="loadBackupFiles" data-ui-arg0="${esc(current - 1)}" ${current <= 1 ? 'disabled' : ''}>前へ</button>`);
      const startP = Math.max(1, current - 2);
      const endP = Math.min(totalPages, current + 2);
      if (startP > 1) {
        btns.push(`<button type="button" class="small" data-ui-click="act_278_loadBackupFiles_1">1</button>`);
        if (startP > 2) btns.push('<span class="muted">...</span>');
      }
      for (let p = startP; p <= endP; p++) {
        const cls = p === current ? 'small primary' : 'small';
        btns.push(`<button type="button" class="${cls}" data-ui-click="loadBackupFiles" data-ui-arg0="${esc(p)}">${p}</button>`);
      }
      if (endP < totalPages) {
        if (endP < totalPages - 1) btns.push('<span class="muted">...</span>');
        btns.push(`<button type="button" class="small" data-ui-click="loadBackupFiles" data-ui-arg0="${esc(totalPages)}">${totalPages}</button>`);
      }
      btns.push(`<button type="button" class="small" data-ui-click="loadBackupFiles" data-ui-arg0="${esc(current + 1)}" ${current >= totalPages ? 'disabled' : ''}>次へ</button>`);
      pageNavEl.innerHTML = btns.join('');
    }
  }

  updateSelectedServerBackupControls();
}

/**
 * [loadBackupFiles] 指定ページのサーバー内バックアップ一覧を API から取得します。
 * @param {number} page - 取得対象ページ番号(1 始まり)
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadBackupFiles(page = 1) {
  renderInlineErrorBox('backup-files-error', []);
  const btn = document.getElementById('btn-backup-files-reload');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '読込中...';
  }
  try {
    const targetPage = Math.max(1, Number(page || 1));
    const r = await api(`/api/v1/backup/files?page=${targetPage}&pageSize=20`);
    if (!r.ok || !r.data) {
      renderInlineErrorBox('backup-files-error', extractApiErrorList(r));
      return;
    }
    cachedBackupFileList = r.data;
    backupFilesPage = Number(r.data.page || 1);
    const visibleNames = new Set((r.data.items || []).map(i => i.fileName));
    if (selectedServerBackupFileName && !visibleNames.has(selectedServerBackupFileName)) {
      selectedServerBackupFileName = '';
    }
    renderBackupFilesTable();
    updateRestoreStoredPassphraseVisibility();
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = '再読み込み';
    }
  }
}

/**
 * [selectServerBackupFile] 一覧テーブルでラジオ選択されたファイル名を記録します。
 * @param {string} fileName - 選択された .jfbak ファイル名
 * @returns {void} なし
 */
function selectServerBackupFile(fileName) {
  selectedServerBackupFileName = fileName || '';
  updateSelectedServerBackupControls();
}

/**
 * [updateSelectedServerBackupControls] 選択中ファイル表示と「選択したバックアップをプレビュー・リストア」ボタン活性状態を更新します。
 * @returns {void} なし
 */
function updateSelectedServerBackupControls() {
  const lbl = document.getElementById('bk-files-selected-name');
  const btn = document.getElementById('btn-backup-files-to-restore');
  if (lbl) lbl.textContent = selectedServerBackupFileName || 'なし';
  if (btn) btn.disabled = !selectedServerBackupFileName;
}

/**
 * [proceedSelectedServerBackupToRestore] 一覧で選択したサーバー内バックアップをリストアタブへ引き継ぎます。
 * @returns {void} なし
 */
function proceedSelectedServerBackupToRestore() {
  if (!selectedServerBackupFileName) {
    renderInlineErrorBox('backup-files-error', ['リストア対象のバックアップを一覧から選択してください。']);
    return;
  }
  restoreSourceServerFileName = selectedServerBackupFileName;
  cachedBackupFileText = '';
  cachedBackupPreview = null;
  document.getElementById('bk-res-preview-panel')?.classList.add('hidden');
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
  document.getElementById('bk-res-server-filename').textContent = restoreSourceServerFileName;
  document.getElementById('bk-res-server-banner')?.classList.remove('hidden');
  document.getElementById('bk-res-local-file-wrap')?.classList.add('hidden');
  renderInlineErrorBox('backup-restore-error', []);
  renderInlineFeedbackBox('backup-restore-feedback', '');
  updateRestoreStoredPassphraseVisibility();
  switchBackupTab('restore');
}

/**
 * [switchRestoreToLocalFileMode] リストアタブをローカルファイルアップロード選択モードへ戻します。
 * @returns {void} なし
 */
function switchRestoreToLocalFileMode() {
  restoreSourceServerFileName = '';
  cachedBackupPreview = null;
  document.getElementById('bk-res-server-banner')?.classList.add('hidden');
  document.getElementById('bk-res-local-file-wrap')?.classList.remove('hidden');
  document.getElementById('bk-res-preview-panel')?.classList.add('hidden');
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
  const useStored = document.getElementById('bk-res-use-stored');
  if (useStored) useStored.checked = false;
  onUseStoredRestorePassphraseChanged();
  updateRestoreStoredPassphraseVisibility();
}

/**
 * [updateRestoreStoredPassphraseVisibility] サーバー内バックアップ選択時かつ自動バックアップパスフレーズ設定済み時に保存済みパスフレーズ使用チェックを表示します。
 * @returns {void} なし
 */
function updateRestoreStoredPassphraseVisibility() {
  const configured = !!(cachedBackupFileList?.passphraseConfigured || cachedAutoBackupSettings?.passphraseConfigured);
  const wrap = document.getElementById('bk-res-use-stored-wrap');
  const cb = document.getElementById('bk-res-use-stored');
  const show = !!restoreSourceServerFileName && configured;
  wrap?.classList.toggle('hidden', !show);
  if (!show && cb) {
    cb.checked = false;
    onUseStoredRestorePassphraseChanged();
  }
}

/**
 * [onUseStoredRestorePassphraseChanged] 「保存済みパスフレーズを使用する」チェック状態に応じてパスフレーズ入力欄を切り替えます。
 * @returns {void} なし
 */
function onUseStoredRestorePassphraseChanged() {
  const useStored = !!document.getElementById('bk-res-use-stored')?.checked;
  const passEl = document.getElementById('bk-res-pass');
  if (passEl) {
    passEl.disabled = useStored;
    if (useStored) passEl.value = '';
  }
}

/**
 * [downloadServerBackupFile] サーバー内バックアップファイルをブラウザへダウンロードします。
 * @param {string} fileName - 対象ファイル名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function downloadServerBackupFile(fileName) {
  renderInlineErrorBox('backup-files-error', []);
  try {
    const headers = { 'X-Requested-With': 'JinraiFTPD' };
    if (accessToken) headers['Authorization'] = `Bearer ${accessToken}`;
    const resp = await fetch(`/api/v1/backup/files/${encodeURIComponent(fileName)}/download`, {
      method: 'GET',
      credentials: 'same-origin',
      headers
    });
    if (resp.status === 401) {
      handleSessionExpired('セッションがタイムアウトしました。再度ログインしてください。');
      return;
    }
    if (!resp.ok) {
      const text = await resp.text();
      let data = null;
      try { data = text ? JSON.parse(text) : null; } catch { data = text; }
      renderInlineErrorBox('backup-files-error', extractApiErrorList({ status: resp.status, statusText: resp.statusText, data }));
      return;
    }
    const blob = await resp.blob();
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  } catch (err) {
    renderInlineErrorBox('backup-files-error', [err?.message || 'ダウンロード中に通信エラーが発生しました。']);
  }
}

/**
 * [requestDeleteServerBackupFile] 個別バックアップファイル削除の確認パネルを表示します。
 * @param {string} fileName - 削除対象ファイル名
 * @returns {void} なし
 */
function requestDeleteServerBackupFile(fileName) {
  pendingDeleteServerBackupFileName = fileName;
  document.getElementById('bk-file-del-confirm-msg').textContent =
    `バックアップファイル '${fileName}' を削除しますか？この操作は取り消せません。`;
  document.getElementById('bk-file-del-confirm-box')?.classList.remove('hidden');
}

/**
 * [cancelDeleteServerBackupFile] 個別バックアップファイル削除確認パネルを閉じます。
 * @returns {void} なし
 */
function cancelDeleteServerBackupFile() {
  pendingDeleteServerBackupFileName = '';
  document.getElementById('bk-file-del-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmDeleteServerBackupFile] 個別バックアップファイル削除 API を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmDeleteServerBackupFile() {
  const fileName = pendingDeleteServerBackupFileName;
  if (!fileName) return;
  renderInlineErrorBox('backup-files-error', []);
  renderInlineFeedbackBox('backup-files-feedback', '');
  const btn = document.getElementById('btn-backup-file-del-exec');
  if (btn) btn.disabled = true;
  try {
    const r = await api(`/api/v1/backup/files/${encodeURIComponent(fileName)}`, 'DELETE');
    document.getElementById('bk-file-del-confirm-box')?.classList.add('hidden');
    pendingDeleteServerBackupFileName = '';
    if (!r.ok) {
      renderInlineErrorBox('backup-files-error', extractApiErrorList(r));
      return;
    }
    if (selectedServerBackupFileName === fileName) {
      selectedServerBackupFileName = '';
    }
    renderInlineFeedbackBox('backup-files-feedback', r.data?.message || `'${fileName}' を削除しました。`);
    await loadBackupFiles(backupFilesPage);
    await loadAutoBackupSettings();
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [requestPruneBackupFiles] 古いバックアップ手動一括削除の確認パネルを表示します。
 * @returns {void} なし
 */
function requestPruneBackupFiles() {
  renderInlineErrorBox('backup-files-error', []);
  renderInlineFeedbackBox('backup-files-feedback', '');
  const days = Number(document.getElementById('bk-prune-days')?.value || 0);
  if (!Number.isInteger(days) || days < 1 || days > 3650) {
    renderInlineErrorBox('backup-files-error', ['削除対象の日数は 1〜3650 日の範囲で入力してください。']);
    return;
  }
  const keepOne = !!document.getElementById('bk-prune-keep-one')?.checked;
  document.getElementById('bk-prune-confirm-msg').textContent = keepOne
    ? `${days} 日より古いバックアップファイルを一括削除しますか？(最新の 1 世代は保護されます)`
    : `${days} 日より古いバックアップファイルをすべて一括削除しますか？この操作は取り消せません。`;
  document.getElementById('bk-prune-confirm-box')?.classList.remove('hidden');
}

/**
 * [cancelPruneBackupFiles] 手動一括削除の確認パネルを閉じます。
 * @returns {void} なし
 */
function cancelPruneBackupFiles() {
  document.getElementById('bk-prune-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmPruneBackupFiles] 手動一括削除 API を呼び出し、削除件数・解放容量を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmPruneBackupFiles() {
  const days = Number(document.getElementById('bk-prune-days')?.value || 0);
  const keepOne = !!document.getElementById('bk-prune-keep-one')?.checked;
  const btn = document.getElementById('btn-backup-prune-exec');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/backup/files/prune', 'POST', {
      olderThanDays: days,
      keepAtLeastOne: keepOne
    });
    document.getElementById('bk-prune-confirm-box')?.classList.add('hidden');
    if (!r.ok || !r.data) {
      renderInlineErrorBox('backup-files-error', extractApiErrorList(r));
      return;
    }
    renderInlineFeedbackBox('backup-files-feedback', r.data.message || '古いバックアップを削除しました。');
    await loadBackupFiles(1);
    await loadAutoBackupSettings();
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [onBackupFileSelected] ファイル入力変更時に既存プレビュー表示をリセットして .jfbak 本文を読み込みます。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function onBackupFileSelected() {
  restoreSourceServerFileName = '';
  cachedBackupFileText = '';
  cachedBackupPreview = null;
  document.getElementById('bk-res-server-banner')?.classList.add('hidden');
  document.getElementById('bk-res-preview-panel')?.classList.add('hidden');
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
  renderInlineErrorBox('backup-restore-error', []);
  renderInlineFeedbackBox('backup-restore-feedback', '');
  updateRestoreStoredPassphraseVisibility();
  const file = document.getElementById('bk-res-file')?.files?.[0];
  if (file) {
    cachedBackupFileText = await file.text();
  }
}

/**
 * [renderBackupPreviewMetadata] プレビュー中のバックアップ日時とバージョン情報を適用中タイムゾーンで描画します。
 * @returns {void} なし
 */
function renderBackupPreviewMetadata() {
  if (!cachedBackupPreview) return;
  const createdEl = document.getElementById('bk-prev-created');
  const appEl = document.getElementById('bk-prev-appver');
  const fmtEl = document.getElementById('bk-prev-fmtver');
  if (createdEl) createdEl.textContent = formatDisplayDateTime(cachedBackupPreview.createdAtUtc, 'datetime-sec');
  if (appEl) appEl.textContent = cachedBackupPreview.appVersion || '-';
  if (fmtEl) fmtEl.textContent = `v${cachedBackupPreview.formatVersion ?? 1}`;
}

/**
 * [previewBackupFile] 選択されたローカルまたはサーバー内 .jfbak ファイルとパスフレーズを検証・復号し、含まれるカテゴリ・件数を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function previewBackupFile() {
  renderInlineErrorBox('backup-restore-error', []);
  renderInlineFeedbackBox('backup-restore-feedback', '');
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');

  const useStored = !!restoreSourceServerFileName && !!document.getElementById('bk-res-use-stored')?.checked;
  const passphrase = document.getElementById('bk-res-pass')?.value || '';
  const errors = [];

  if (!restoreSourceServerFileName) {
    const fileEl = document.getElementById('bk-res-file');
    if (!cachedBackupFileText && fileEl?.files?.[0]) {
      cachedBackupFileText = await fileEl.files[0].text();
    }
    if (!cachedBackupFileText) {
      errors.push('バックアップファイル(.jfbak)を選択してください。');
    }
  }
  if (!useStored && !passphrase) {
    errors.push('復号パスフレーズを入力してください。');
  }
  if (errors.length > 0) {
    renderInlineErrorBox('backup-restore-error', errors);
    return;
  }

  const btn = document.getElementById('btn-backup-preview');
  if (btn) btn.disabled = true;
  try {
    const r = restoreSourceServerFileName
      ? await api(`/api/v1/backup/files/${encodeURIComponent(restoreSourceServerFileName)}/preview`, 'POST', {
          passphrase: useStored ? null : passphrase,
          useStoredPassphrase: useStored
        })
      : await api('/api/v1/backup/preview', 'POST', {
          backupFileContent: cachedBackupFileText,
          passphrase
        });
    if (!r.ok || !r.data) {
      cachedBackupPreview = null;
      document.getElementById('bk-res-preview-panel')?.classList.add('hidden');
      renderInlineErrorBox('backup-restore-error', extractApiErrorList(r));
      return;
    }

    cachedBackupPreview = r.data;
    renderBackupPreviewMetadata();

    const cats = Array.isArray(r.data.categories) ? r.data.categories : [];
    const sumEl = document.getElementById('bk-prev-summaries');
    if (sumEl) {
      sumEl.innerHTML = cats.map(c =>
        `<div>・<strong>${esc(c.displayName)}</strong>: ${esc(c.countSummary)}</div>`
      ).join('');
    }

    const allRadio = document.querySelector('input[name="backup-restore-mode"][value="all"]');
    if (allRadio) allRadio.checked = true;
    onBackupRestoreModeChanged();
    document.getElementById('bk-res-preview-panel')?.classList.remove('hidden');
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [onBackupRestoreModeChanged] プレビュー後のリストア範囲モードおよび各カテゴリの選択可否を更新します。
 * @returns {void} なし
 */
function onBackupRestoreModeChanged() {
  const mode = document.querySelector('input[name="backup-restore-mode"]:checked')?.value || 'all';
  const isAll = mode === 'all';
  const available = new Set((cachedBackupPreview?.categories || []).map(c => c.key));

  for (const cat of BACKUP_CATEGORIES) {
    const cb = document.getElementById(`bk-res-cat-${cat.key}`);
    const note = document.getElementById(`bk-res-note-${cat.key}`);
    if (!cb) continue;
    const hasCat = available.has(cat.key);
    if (!hasCat) {
      cb.checked = false;
      cb.disabled = true;
      if (note) note.textContent = '(バックアップに含まれていません)';
    } else {
      if (isAll) cb.checked = true;
      cb.disabled = isAll;
      if (note) note.textContent = '';
    }
  }
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
}

/**
 * [onBackupRestoreCatChanged] リストアカテゴリ変更時に開いている確認ボックスを閉じます。
 * @returns {void} なし
 */
function onBackupRestoreCatChanged() {
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
}

/**
 * [requestBackupRestoreConfirm] リストア対象の事前検証を行い、上書き・セッション注意喚起を含む確認パネルを表示します。
 * @returns {void} なし
 */
function requestBackupRestoreConfirm() {
  renderInlineErrorBox('backup-restore-error', []);
  renderInlineFeedbackBox('backup-restore-feedback', '');
  if (!cachedBackupPreview) {
    renderInlineErrorBox('backup-restore-error', ['先に「内容を確認(プレビュー)」を実行してください。']);
    return;
  }

  const mode = document.querySelector('input[name="backup-restore-mode"]:checked')?.value || 'all';
  const available = new Set((cachedBackupPreview.categories || []).map(c => c.key));
  const targetCats = mode === 'all'
    ? BACKUP_CATEGORIES.filter(c => available.has(c.key))
    : BACKUP_CATEGORIES.filter(c => available.has(c.key) && document.getElementById(`bk-res-cat-${c.key}`)?.checked);

  if (targetCats.length === 0) {
    renderInlineErrorBox('backup-restore-error', ['リストアするカテゴリを 1 つ以上選択してください。']);
    return;
  }

  const names = targetCats.map(c => c.label).join(' / ');
  const includesAdmins = targetCats.some(c => c.key === 'adminAccounts');
  let msg = `選択したカテゴリ(${names})をバックアップの内容で上書きリストアしますか？実行前に現在の設定はサーバー側へ自動退避されます。`;
  if (includesAdmins) {
    msg += ' なお、管理者アカウントが含まれるため、現在ログイン中のセッションが切れて再ログインが必要になる場合があります。';
  }

  document.getElementById('bk-res-confirm-msg').textContent = msg;
  document.getElementById('bk-res-confirm-box')?.classList.remove('hidden');
}

/**
 * [cancelBackupRestoreConfirm] リストア実行確認パネルを閉じます。
 * @returns {void} なし
 */
function cancelBackupRestoreConfirm() {
  document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
}

/**
 * [confirmBackupRestore] リストア API を呼び出し、完了メッセージ・再読み込み/再起動案内を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmBackupRestore() {
  renderInlineErrorBox('backup-restore-error', []);
  renderInlineFeedbackBox('backup-restore-feedback', '');

  const mode = document.querySelector('input[name="backup-restore-mode"]:checked')?.value || 'all';
  const available = new Set((cachedBackupPreview?.categories || []).map(c => c.key));
  const targetKeys = mode === 'all'
    ? BACKUP_CATEGORIES.filter(c => available.has(c.key)).map(c => c.key)
    : BACKUP_CATEGORIES.filter(c => available.has(c.key) && document.getElementById(`bk-res-cat-${c.key}`)?.checked).map(c => c.key);

  const useStored = !!restoreSourceServerFileName && !!document.getElementById('bk-res-use-stored')?.checked;
  const passphrase = document.getElementById('bk-res-pass')?.value || '';
  const execBtn = document.getElementById('btn-backup-restore-exec');
  if (execBtn) execBtn.disabled = true;
  try {
    const r = restoreSourceServerFileName
      ? await api(`/api/v1/backup/files/${encodeURIComponent(restoreSourceServerFileName)}/restore`, 'POST', {
          passphrase: useStored ? null : passphrase,
          useStoredPassphrase: useStored,
          mode,
          categories: targetKeys
        })
      : await api('/api/v1/backup/restore', 'POST', {
          backupFileContent: cachedBackupFileText,
          passphrase,
          mode,
          categories: targetKeys
        });
    document.getElementById('bk-res-confirm-box')?.classList.add('hidden');
    if (!r.ok || !r.data) {
      renderInlineErrorBox('backup-restore-error', extractApiErrorList(r));
      return;
    }

    const notices = Array.isArray(r.data.notices) ? r.data.notices.join(' / ') : '';
    const text = notices ? `${r.data.message} - ${notices}` : r.data.message;
    renderInlineFeedbackBox('backup-restore-feedback', text);

    loadBackupFiles(1);
    if (Array.isArray(r.data.restoredCategories) && r.data.restoredCategories.includes('serverSettings')) {
      loadDisplayTimeZonePreference().then(() => refreshAllTimeDisplays());
      loadAutoBackupSettings();
    }
  } finally {
    if (execBtn) execBtn.disabled = false;
  }
}

/**
 * [initAutoBackupBrowseUi] 定期自動バックアップ保存先ディレクトリのフォルダ参照ボタンイベントを登録します。
 * @returns {void} なし
 */
function initAutoBackupBrowseUi() {
  const btn = document.getElementById('btn-bk-auto-dir-browse');
  if (!btn) return;
  btn.addEventListener('click', () => {
    if (typeof openFolderBrowser === 'function') {
      void openFolderBrowser('bk-auto-dir', 'backup-auto-feedback', {
        replaceMode: true,
        excludeSystemDirs: true
      });
    }
  });
}

initAutoBackupBrowseUi();
