/**
 * @file dashboard-layout.js
 * @description ダッシュボード動的レイアウト (追加/非表示/ドラッグ&ドロップおよび上下ボタン並び替え/永続化/初期化)
 * @author momo-i
 * @created 2027-01-02
 * @updated 2027-01-03
 */

let dashSavedLayout = null;
let dashDraftLayout = null;
let dashLayoutEditMode = false;
let dashDraggedWidgetId = null;
let dashLayoutInitialized = false;

/**
 * [getDashboardWidgetElements] コンテナ内の全ウィジェット DOM 要素を返します。
 * @returns {HTMLElement[]} ウィジェット要素配列
 */
function getDashboardWidgetElements() {
  const container = document.getElementById('dash-widgets-container');
  if (!container) return [];
  return Array.from(container.querySelectorAll(':scope > .dash-widget[data-widget-id]'));
}

/**
 * [getDefaultLayoutFromDom] DOM 上の初期定義から既定レイアウトオブジェクトを生成します。
 * @returns {{ schemaVersion: number, widgets: Array<{ id: string, visible: boolean, order: number }> }} 既定レイアウト
 */
function getDefaultLayoutFromDom() {
  const widgets = getDashboardWidgetElements().map((el, idx) => ({
    id: el.dataset.widgetId,
    visible: true,
    order: idx
  }));
  return { schemaVersion: 1, widgets, ignoredStorageMounts: [] };
}

/**
 * [normalizeIgnoredStorageMounts] 除外対象物理ドライブキー配列をトリム・重複排除して正規化します。
 * @param {unknown} raw - 入力値
 * @returns {string[]} 正規化済み配列
 */
function normalizeIgnoredStorageMounts(raw) {
  if (!Array.isArray(raw)) return [];
  const seen = new Set();
  const normalized = [];
  for (const item of raw) {
    if (typeof item !== 'string') continue;
    const trimmed = item.trim();
    if (!trimmed || seen.has(trimmed)) continue;
    seen.add(trimmed);
    normalized.push(trimmed);
  }
  return normalized;
}

/**
 * [getIgnoredStorageMounts] 現在有効なレイアウト上の除外済み物理ドライブキー一覧を返します。
 * @returns {string[]} 除外済みキー配列
 */
function getIgnoredStorageMounts() {
  const src = dashDraftLayout || dashSavedLayout;
  return normalizeIgnoredStorageMounts(src?.ignoredStorageMounts);
}

/**
 * [cloneLayout] レイアウトオブジェクトをディープコピーします。
 * @param {object} layout - コピー元レイアウト
 * @returns {object} コピー済みレイアウト
 */
function cloneLayout(layout) {
  return {
    schemaVersion: Number(layout?.schemaVersion || 1),
    widgets: Array.isArray(layout?.widgets)
      ? layout.widgets.map((w, idx) => ({ id: String(w.id), visible: w.visible !== false, order: typeof w.order === 'number' ? w.order : idx }))
      : [],
    ignoredStorageMounts: normalizeIgnoredStorageMounts(layout?.ignoredStorageMounts)
  };
}

/**
 * [setDashboardLayoutFeedback] レイアウト編集バーの通知メッセージを表示します。
 * @param {string} msg - 表示文言
 * @param {boolean} [isError=false] - エラー表示の場合 true
 * @returns {void} なし
 */
function setDashboardLayoutFeedback(msg, isError = false) {
  const el = document.getElementById('dash-layout-feedback');
  if (!el) return;
  el.textContent = msg || '';
  el.classList.toggle('is-error', !!isError);
  el.classList.toggle('hidden', !msg);
}

/**
 * [ensureWidgetEditBars] 各ウィジェット先頭へ編集モード用操作バー (ドラッグハンドル・上へ/下へ/非表示) を生成します。
 * @returns {void} なし
 */
function ensureWidgetEditBars() {
  for (const el of getDashboardWidgetElements()) {
    if (el.querySelector(':scope > .dash-widget-edit-bar')) continue;
    const widgetId = el.dataset.widgetId || '';
    const title = el.dataset.widgetTitle || widgetId;

    const bar = document.createElement('div');
    bar.className = 'dash-widget-edit-bar hidden';

    const left = document.createElement('div');
    left.className = 'dash-widget-edit-left';

    const grip = document.createElement('span');
    grip.className = 'dash-drag-handle';
    grip.textContent = '::';
    grip.setAttribute('aria-hidden', 'true');

    const titleEl = document.createElement('span');
    titleEl.className = 'dash-widget-edit-title';
    titleEl.textContent = title;

    left.appendChild(grip);
    left.appendChild(titleEl);

    const actions = document.createElement('div');
    actions.className = 'dash-widget-edit-actions';

    const upBtn = document.createElement('button');
    upBtn.type = 'button';
    upBtn.className = 'small dash-widget-btn-up';
    upBtn.textContent = '上へ';
    upBtn.addEventListener('click', () => moveDashboardWidget(widgetId, -1));

    const downBtn = document.createElement('button');
    downBtn.type = 'button';
    downBtn.className = 'small dash-widget-btn-down';
    downBtn.textContent = '下へ';
    downBtn.addEventListener('click', () => moveDashboardWidget(widgetId, 1));

    const hideBtn = document.createElement('button');
    hideBtn.type = 'button';
    hideBtn.className = 'small dash-widget-btn-hide';
    hideBtn.textContent = '非表示';
    hideBtn.addEventListener('click', () => setDashboardWidgetVisibility(widgetId, false));

    actions.appendChild(upBtn);
    actions.appendChild(downBtn);
    actions.appendChild(hideBtn);

    bar.appendChild(left);
    bar.appendChild(actions);
    el.insertBefore(bar, el.firstChild);

    el.addEventListener('dragstart', ev => {
      if (!dashLayoutEditMode) {
        ev.preventDefault();
        return;
      }
      dashDraggedWidgetId = widgetId;
      el.classList.add('is-dragging');
      if (ev.dataTransfer) {
        ev.dataTransfer.effectAllowed = 'move';
        ev.dataTransfer.setData('text/plain', widgetId);
      }
    });

    el.addEventListener('dragover', ev => {
      if (!dashLayoutEditMode || !dashDraggedWidgetId || dashDraggedWidgetId === widgetId) return;
      ev.preventDefault();
      el.classList.add('is-drag-over');
    });

    el.addEventListener('dragleave', () => {
      el.classList.remove('is-drag-over');
    });

    el.addEventListener('drop', ev => {
      if (!dashLayoutEditMode) return;
      ev.preventDefault();
      el.classList.remove('is-drag-over');
      const srcId = dashDraggedWidgetId || ev.dataTransfer?.getData('text/plain');
      if (!srcId || srcId === widgetId) return;
      reorderDashboardWidgetBefore(srcId, widgetId);
    });

    el.addEventListener('dragend', () => {
      dashDraggedWidgetId = null;
      for (const item of getDashboardWidgetElements()) {
        item.classList.remove('is-dragging', 'is-drag-over');
      }
    });
  }
}

/**
 * [normalizeClientLayout] 未知 ID を無視し欠損既定ウィジェットを末尾補完した正規化配列を返します。
 * @param {object|null} layout - 入力レイアウト
 * @returns {{ schemaVersion: number, widgets: Array<{ id: string, visible: boolean, order: number }> }} 正規化済みレイアウト
 */
function normalizeClientLayout(layout) {
  const known = getDefaultLayoutFromDom().widgets;
  const knownIds = new Set(known.map(w => w.id));
  const raw = Array.isArray(layout?.widgets) ? layout.widgets.slice() : [];
  raw.sort((a, b) => Number(a.order ?? 0) - Number(b.order ?? 0));

  const seen = new Set();
  const result = [];
  for (const w of raw) {
    if (!w || !knownIds.has(w.id) || seen.has(w.id)) continue;
    seen.add(w.id);
    result.push({ id: w.id, visible: w.visible !== false, order: result.length });
  }
  for (const def of known) {
    if (seen.has(def.id)) continue;
    seen.add(def.id);
    result.push({ id: def.id, visible: true, order: result.length });
  }
  return {
    schemaVersion: 1,
    widgets: result,
    ignoredStorageMounts: normalizeIgnoredStorageMounts(layout?.ignoredStorageMounts)
  };
}

/**
 * [applyDashboardLayout] レイアウトオブジェクトを DOM の並び順・表示状態・編集バー状態へ反映します。
 * @param {object} layout - 適用するレイアウト
 * @returns {void} なし
 */
function applyDashboardLayout(layout) {
  const container = document.getElementById('dash-widgets-container');
  if (!container) return;
  ensureWidgetEditBars();

  const normalized = normalizeClientLayout(layout);
  const elemMap = new Map(getDashboardWidgetElements().map(el => [el.dataset.widgetId, el]));
  const hiddenWidgets = [];

  for (let i = 0; i < normalized.widgets.length; i++) {
    const w = normalized.widgets[i];
    const el = elemMap.get(w.id);
    if (!el) continue;
    container.appendChild(el);
    el.classList.toggle('dash-widget-hidden', !w.visible);
    el.draggable = dashLayoutEditMode;
    el.classList.toggle('is-editing', dashLayoutEditMode);

    const editBar = el.querySelector(':scope > .dash-widget-edit-bar');
    if (editBar) {
      editBar.classList.toggle('hidden', !dashLayoutEditMode);
      const upBtn = editBar.querySelector('.dash-widget-btn-up');
      const downBtn = editBar.querySelector('.dash-widget-btn-down');
      if (upBtn) upBtn.disabled = i === 0;
      if (downBtn) downBtn.disabled = i === normalized.widgets.length - 1;
    }

    if (!w.visible) {
      hiddenWidgets.push({ id: w.id, title: el.dataset.widgetTitle || w.id });
    }
  }

  const hiddenBar = document.getElementById('dash-hidden-widgets-bar');
  const hiddenList = document.getElementById('dash-hidden-widgets-list');
  if (hiddenBar && hiddenList) {
    hiddenList.replaceChildren();
    if (dashLayoutEditMode && hiddenWidgets.length > 0) {
      for (const hw of hiddenWidgets) {
        const chip = document.createElement('button');
        chip.type = 'button';
        chip.className = 'small dash-restore-widget-btn';
        chip.textContent = `+ ${hw.title} を表示`;
        chip.addEventListener('click', () => setDashboardWidgetVisibility(hw.id, true));
        hiddenList.appendChild(chip);
      }
      hiddenBar.classList.remove('hidden');
    } else {
      hiddenBar.classList.add('hidden');
    }
  }

  if (typeof renderPhysicalDrivesTable === 'function') {
    renderPhysicalDrivesTable();
  }
  if (typeof scheduleTrafficChartRedraw === 'function') {
    scheduleTrafficChartRedraw();
  }
  if (typeof startDashboardTelemetryPolling === 'function' && currentActiveScreenId === 'SCR-010' && !dashLayoutEditMode) {
    startDashboardTelemetryPolling();
  }
}

/**
 * [moveDashboardWidget] 指定ウィジェットを編集ドラフト内で上下に 1 段階移動します。
 * @param {string} widgetId - 対象ウィジェット ID
 * @param {number} delta - 移動方向 (-1: 上へ, 1: 下へ)
 * @returns {void} なし
 */
function moveDashboardWidget(widgetId, delta) {
  if (!dashDraftLayout) return;
  const list = dashDraftLayout.widgets;
  const idx = list.findIndex(w => w.id === widgetId);
  const targetIdx = idx + delta;
  if (idx < 0 || targetIdx < 0 || targetIdx >= list.length) return;
  const [item] = list.splice(idx, 1);
  list.splice(targetIdx, 0, item);
  list.forEach((w, i) => { w.order = i; });
  applyDashboardLayout(dashDraftLayout);
}

/**
 * [reorderDashboardWidgetBefore] ドラッグしたウィジェットをドロップ先の位置へ移動します。
 * @param {string} srcId - 移動元ウィジェット ID
 * @param {string} targetId - ドロップ先ウィジェット ID
 * @returns {void} なし
 */
function reorderDashboardWidgetBefore(srcId, targetId) {
  if (!dashDraftLayout) return;
  const list = dashDraftLayout.widgets;
  const srcIdx = list.findIndex(w => w.id === srcId);
  const targetIdx = list.findIndex(w => w.id === targetId);
  if (srcIdx < 0 || targetIdx < 0 || srcIdx === targetIdx) return;
  const [item] = list.splice(srcIdx, 1);
  const insertIdx = srcIdx < targetIdx ? targetIdx : targetIdx;
  list.splice(insertIdx, 0, item);
  list.forEach((w, i) => { w.order = i; });
  applyDashboardLayout(dashDraftLayout);
}

/**
 * [setDashboardWidgetVisibility] 指定ウィジェットの表示・非表示状態を切り替えます。
 * @param {string} widgetId - 対象ウィジェット ID
 * @param {boolean} visible - 表示する場合 true
 * @returns {void} なし
 */
function setDashboardWidgetVisibility(widgetId, visible) {
  if (!dashDraftLayout) return;
  const item = dashDraftLayout.widgets.find(w => w.id === widgetId);
  if (!item) return;
  item.visible = !!visible;
  applyDashboardLayout(dashDraftLayout);
}

/**
 * [setDashboardLayoutEditMode] レイアウト編集モードの ON/OFF を切り替えます。
 * @param {boolean} editing - 編集モードにする場合 true
 * @returns {void} なし
 */
function setDashboardLayoutEditMode(editing) {
  dashLayoutEditMode = !!editing;
  const toolbar = document.getElementById('dash-layout-toolbar');
  const toggleBtn = document.getElementById('btn-dash-edit-layout');
  if (toolbar) toolbar.classList.toggle('hidden', !dashLayoutEditMode);
  if (toggleBtn) toggleBtn.textContent = dashLayoutEditMode ? '編集をキャンセル' : 'レイアウト編集';

  if (dashLayoutEditMode) {
    dashDraftLayout = cloneLayout(dashSavedLayout || getDefaultLayoutFromDom());
    setDashboardLayoutFeedback('');
    applyDashboardLayout(dashDraftLayout);
  } else {
    dashDraftLayout = null;
    applyDashboardLayout(dashSavedLayout || getDefaultLayoutFromDom());
  }
}

/**
 * [loadDashboardLayout] GET /api/v1/dashboard/layout から保存済み配置を取得して画面へ適用します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadDashboardLayout() {
  ensureWidgetEditBars();
  if (!isAuthenticated || !isServerConnected) {
    dashSavedLayout = getDefaultLayoutFromDom();
    applyDashboardLayout(dashSavedLayout);
    return;
  }
  const r = await api('/api/v1/dashboard/layout');
  if (r && r.ok && r.data && Array.isArray(r.data.widgets)) {
    dashSavedLayout = normalizeClientLayout(r.data);
  } else if (!dashSavedLayout) {
    dashSavedLayout = getDefaultLayoutFromDom();
  }
  dashLayoutInitialized = true;
  if (!dashLayoutEditMode) {
    applyDashboardLayout(dashSavedLayout);
  }
}

/**
 * [saveDashboardLayout] PUT /api/v1/dashboard/layout へ編集内容を保存し、編集モードを終了します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveDashboardLayout() {
  if (!dashDraftLayout) return;
  const payload = normalizeClientLayout(dashDraftLayout);
  const r = await api('/api/v1/dashboard/layout', 'PUT', payload);
  if (!r || !r.ok || !r.data) {
    setDashboardLayoutFeedback('レイアウトの保存に失敗しました。', true);
    return;
  }
  dashSavedLayout = normalizeClientLayout(r.data);
  dashLayoutEditMode = false;
  dashDraftLayout = null;
  document.getElementById('dash-layout-toolbar')?.classList.add('hidden');
  const toggleBtn = document.getElementById('btn-dash-edit-layout');
  if (toggleBtn) toggleBtn.textContent = 'レイアウト編集';
  applyDashboardLayout(dashSavedLayout);
  setDashboardLayoutFeedback('レイアウトを保存しました。');
}

/**
 * [resetDashboardLayout] DELETE /api/v1/dashboard/layout を呼び出し、ウィジェット配置を初期状態へ戻します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function resetDashboardLayout() {
  const r = await api('/api/v1/dashboard/layout', 'DELETE');
  if (!r || !r.ok || !r.data) {
    setDashboardLayoutFeedback('初期配置への復元に失敗しました。', true);
    return;
  }
  dashSavedLayout = normalizeClientLayout(r.data);
  dashDraftLayout = dashLayoutEditMode ? cloneLayout(dashSavedLayout) : null;
  applyDashboardLayout(dashDraftLayout || dashSavedLayout);
  setDashboardLayoutFeedback('初期配置に戻しました。');
}

/**
 * [updateIgnoredStorageMounts] 現在のウィジェット配置を保持したまま除外済み物理ドライブ一覧を更新・永続化します。
 * @param {string[]} nextIgnored - 更新後の除外キー一覧
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function updateIgnoredStorageMounts(nextIgnored) {
  const base = normalizeClientLayout(dashSavedLayout || getDefaultLayoutFromDom());
  const payload = {
    schemaVersion: base.schemaVersion,
    widgets: base.widgets,
    ignoredStorageMounts: normalizeIgnoredStorageMounts(nextIgnored)
  };
  const r = await api('/api/v1/dashboard/layout', 'PUT', payload);
  if (!r || !r.ok || !r.data) {
    setDashboardLayoutFeedback('除外設定の保存に失敗しました。', true);
    return;
  }
  dashSavedLayout = normalizeClientLayout(r.data);
  if (dashDraftLayout) {
    dashDraftLayout.ignoredStorageMounts = normalizeIgnoredStorageMounts(dashSavedLayout.ignoredStorageMounts);
  }
  if (typeof renderPhysicalDrivesTable === 'function') {
    renderPhysicalDrivesTable();
  }
}

/**
 * [ignoreStorageDrive] 指定の物理ドライブを手動除外リストへ追加して保存します。
 * @param {string} driveKey - 対象ドライブキー
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function ignoreStorageDrive(driveKey) {
  const key = String(driveKey || '').trim();
  if (!key) return;
  const current = getIgnoredStorageMounts();
  if (current.includes(key)) return;
  await updateIgnoredStorageMounts([...current, key]);
}

/**
 * [unignoreStorageDrive] 指定の物理ドライブを手動除外リストから解除して保存します。
 * @param {string} driveKey - 対象ドライブキー
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function unignoreStorageDrive(driveKey) {
  const key = String(driveKey || '').trim();
  if (!key) return;
  await updateIgnoredStorageMounts(getIgnoredStorageMounts().filter(k => k !== key));
}

/**
 * [clearIgnoredStorageDrives] 手動除外リストをすべて解除して保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function clearIgnoredStorageDrives() {
  await updateIgnoredStorageMounts([]);
}

document.addEventListener('DOMContentLoaded', () => {
  ensureWidgetEditBars();
  const editBtn = document.getElementById('btn-dash-edit-layout');
  const saveBtn = document.getElementById('btn-dash-layout-save');
  const resetBtn = document.getElementById('btn-dash-layout-reset');
  const cancelBtn = document.getElementById('btn-dash-layout-cancel');

  if (editBtn) {
    editBtn.addEventListener('click', () => setDashboardLayoutEditMode(!dashLayoutEditMode));
  }
  if (saveBtn) {
    saveBtn.addEventListener('click', () => { void saveDashboardLayout(); });
  }
  if (resetBtn) {
    resetBtn.addEventListener('click', () => { void resetDashboardLayout(); });
  }
  if (cancelBtn) {
    cancelBtn.addEventListener('click', () => {
      setDashboardLayoutFeedback('');
      setDashboardLayoutEditMode(false);
    });
  }
});
