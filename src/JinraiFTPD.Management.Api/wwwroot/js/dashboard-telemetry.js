/**
 * @file dashboard-telemetry.js
 * @description ダッシュボード KPI サマリ・CPU/メモリ軽量ポーリング・ディスク容量/VFS ストレージ監視 (60 秒キャッシュ + 手動更新)
 * @author momo-i
 * @created 2027-01-02
 * @updated 2027-01-03
 */

let dashTelemetryTimer = null;
let dashStorageTimer = null;
let dashTelemetryIntervalMs = 3000;
let dashStorageBusy = false;
let lastStoragePhysicalDrives = [];
let showIgnoredStorageDrives = false;

/**
 * [isDashboardWidgetCurrentlyVisible] 指定したウィジェット ID が現在のレイアウト上で表示中かを判定します。
 * @param {string} widgetId - ウィジェット ID
 * @returns {boolean} 表示中の場合 true
 */
function isDashboardWidgetCurrentlyVisible(widgetId) {
  const el = document.querySelector(`.dash-widget[data-widget-id="${widgetId}"]`);
  return !el || !el.classList.contains('dash-widget-hidden');
}

/**
 * [stopDashboardTelemetryPolling] CPU/メモリおよびストレージ容量の定期ポーリングタイマーをすべて停止します。
 * @returns {void} なし
 */
function stopDashboardTelemetryPolling() {
  if (dashTelemetryTimer) {
    clearInterval(dashTelemetryTimer);
    dashTelemetryTimer = null;
  }
  if (dashStorageTimer) {
    clearInterval(dashStorageTimer);
    dashStorageTimer = null;
  }
}

/**
 * [startDashboardTelemetryPolling] 認証済みかつ SCR-010 表示中に CPU/メモリ (約 3 秒) とストレージ (60 秒) の分離ポーリングを開始します。
 * @returns {void} なし
 */
function startDashboardTelemetryPolling() {
  stopDashboardTelemetryPolling();
  if (!isAuthenticated || !isServerConnected || currentActiveScreenId !== 'SCR-010') return;

  if (isDashboardWidgetCurrentlyVisible('system-telemetry')) {
    void loadSystemTelemetry();
    dashTelemetryTimer = setInterval(() => {
      if (isAuthenticated && isServerConnected && currentActiveScreenId === 'SCR-010' && isDashboardWidgetCurrentlyVisible('system-telemetry')) {
        void loadSystemTelemetry();
      }
    }, dashTelemetryIntervalMs);
  }

  if (isDashboardWidgetCurrentlyVisible('today-stats') && typeof loadTodayStatsSummary === 'function') {
    void loadTodayStatsSummary();
  }

  if (isDashboardWidgetCurrentlyVisible('storage-capacity')) {
    void loadStorageTelemetry(false);
    dashStorageTimer = setInterval(() => {
      if (isAuthenticated && isServerConnected && currentActiveScreenId === 'SCR-010') {
        if (isDashboardWidgetCurrentlyVisible('storage-capacity')) void loadStorageTelemetry(false);
        if (isDashboardWidgetCurrentlyVisible('today-stats') && typeof loadTodayStatsSummary === 'function') void loadTodayStatsSummary();
      }
    }, 60000);
  }
}

/**
 * [updateDashboardKpiSummary] スナップショットおよびシステム状態から KPI サマリカードを更新します。
 * @param {object|null} srv - ダッシュボード server オブジェクト
 * @param {object|null} sysStatus - /api/v1/system/status 応答
 * @returns {void} なし
 */
function updateDashboardKpiSummary(srv, sysStatus) {
  const stateEl = document.getElementById('kpi-server-state');
  const connEl = document.getElementById('kpi-active-connections');
  const xferEl = document.getElementById('kpi-active-transfers');
  const pqcEl = document.getElementById('kpi-pqc-sessions');

  if (stateEl) {
    const running = srv ? srv.serverState === 'running' : false;
    stateEl.textContent = running ? '稼働中' : '停止 / 未接続';
    stateEl.classList.remove('badge-success', 'badge-danger', 'badge-muted');
    stateEl.classList.add(running ? 'badge-success' : 'badge-danger');
  }
  if (connEl) {
    const val = srv?.activeConnections ?? sysStatus?.activeConnections ?? 0;
    connEl.textContent = String(val);
  }
  if (xferEl) {
    const val = srv?.activeTransfers ?? sysStatus?.activeTransfers ?? 0;
    xferEl.textContent = String(val);
  }
  if (pqcEl) {
    pqcEl.textContent = String(srv?.postQuantumSessionCount ?? 0);
  }
}

/**
 * [applyMeterValue] progress 要素へ使用率 (0〜100) としきい値スタイルを反映します。
 * @param {string} id - progress 要素 ID
 * @param {number} percent - 使用率 (%)
 * @returns {void} なし
 */
function applyMeterValue(id, percent) {
  const el = document.getElementById(id);
  if (!el) return;
  const clamped = Math.max(0, Math.min(100, Number(percent || 0)));
  el.value = clamped;
  el.classList.remove('is-warn', 'is-danger');
  if (clamped >= 90) el.classList.add('is-danger');
  else if (clamped >= 75) el.classList.add('is-warn');
}

/**
 * [loadSystemTelemetry] GET /api/v1/system/telemetry を呼び出し、ホスト全体および Host / Engine 内訳を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadSystemTelemetry() {
  if (!isAuthenticated || !isServerConnected) return;
  const r = await api('/api/v1/system/telemetry');
  const errEl = document.getElementById('telemetry-error-msg');
  if (!r || !r.ok || !r.data) {
    if (errEl) {
      errEl.textContent = 'CPU / メモリ情報の取得に失敗しました。';
      errEl.classList.remove('hidden');
    }
    return;
  }
  if (errEl) {
    errEl.textContent = '';
    errEl.classList.add('hidden');
  }

  const d = r.data;
  const nextMs = Math.max(2000, Math.min(30000, Number(d.pollIntervalSeconds || 3) * 1000));
  if (nextMs !== dashTelemetryIntervalMs && dashTelemetryTimer) {
    dashTelemetryIntervalMs = nextMs;
    startDashboardTelemetryPolling();
  }

  const host = d.host || {};
  const proc = d.process || {};
  const combined = proc.combined || {};
  const hostProc = proc.host || {};
  const eng = proc.engine || {};

  const setText = (id, text) => {
    const el = document.getElementById(id);
    if (el) el.textContent = text;
  };

  setText('tel-host-cpu-val', `${Number(host.cpuUsagePercent || 0).toFixed(1)}%`);
  applyMeterValue('tel-host-cpu-bar', host.cpuUsagePercent);

  const hostMemUsed = formatBytes(host.memoryUsedBytes || 0);
  const hostMemTotal = formatBytes(host.memoryTotalBytes || 0);
  setText('tel-host-mem-val', `${Number(host.memoryUsagePercent || 0).toFixed(1)}% (${hostMemUsed} / ${hostMemTotal})`);
  applyMeterValue('tel-host-mem-bar', host.memoryUsagePercent);

  setText('tel-comb-cpu-val', `${Number(combined.cpuUsagePercent || 0).toFixed(1)}%`);
  applyMeterValue('tel-comb-cpu-bar', combined.cpuUsagePercent);
  setText('tel-comb-mem-val', `${formatBytes(combined.memoryBytes || 0)} (${Number(combined.memoryUsagePercentOfHost || 0).toFixed(1)}%)`);

  setText('tel-proc-host-val', `CPU ${Number(hostProc.cpuUsagePercent || 0).toFixed(1)}% / メモリ ${formatBytes(hostProc.memoryBytes || 0)}${hostProc.pid ? ` (PID ${hostProc.pid})` : ''}`);

  const engBadge = document.getElementById('tel-engine-conn-badge');
  if (engBadge) {
    engBadge.textContent = eng.connected ? '接続中' : '未接続';
    engBadge.classList.remove('badge-success', 'badge-danger', 'badge-muted');
    engBadge.classList.add(eng.connected ? 'badge-success' : 'badge-danger');
  }
  setText(
    'tel-proc-engine-val',
    eng.connected
      ? `CPU ${Number(eng.cpuUsagePercent || 0).toFixed(1)}% / RSS ${formatBytes(eng.memoryBytes || 0)}${eng.pid ? ` (PID ${eng.pid})` : ''}`
      : '未接続 (CPU 0.0% / RSS 0 B)'
  );
  setText('tel-updated-at', `更新: ${formatDisplayDateTime(d.timestampUtc, 'time-sec')} (${d.processorCount || 1} 論理コア)`);
}

/**
 * [createStorageBadgeCell] 状態コードに応じたピル型バッジ付き td 要素を生成します。
 * @param {string} label - data-label 値
 * @param {string} text - バッジ表示文言
 * @param {string} cls - バッジスタイルクラス
 * @returns {HTMLTableCellElement} 生成された td 要素
 */
function createStorageBadgeCell(label, text, cls) {
  const td = document.createElement('td');
  td.setAttribute('data-label', label);
  const badge = document.createElement('span');
  badge.className = `status-pill ${cls}`;
  badge.textContent = text;
  td.appendChild(badge);
  return td;
}

/**
 * [createUsageBarCell] progress 要素と割合ラベルを含む容量使用率 td 要素を生成します。
 * @param {string} label - data-label 値
 * @param {number|null|undefined} percent - 使用率 (%)
 * @param {boolean} reachable - 到達可能フラグ
 * @returns {HTMLTableCellElement} 生成された td 要素
 */
function createUsageBarCell(label, percent, reachable) {
  const td = document.createElement('td');
  td.setAttribute('data-label', label);
  if (!reachable || percent === null || percent === undefined) {
    td.textContent = '-';
    return td;
  }
  const val = Math.max(0, Math.min(100, Number(percent)));
  const wrap = document.createElement('div');
  wrap.className = 'storage-usage-cell';
  const bar = document.createElement('progress');
  bar.className = 'telemetry-meter';
  bar.max = 100;
  bar.value = val;
  if (val >= 90) bar.classList.add('is-danger');
  else if (val >= 75) bar.classList.add('is-warn');
  const txt = document.createElement('span');
  txt.className = 'storage-usage-pct';
  txt.textContent = `${val.toFixed(1)}%`;
  wrap.appendChild(bar);
  wrap.appendChild(txt);
  td.appendChild(wrap);
  return td;
}

/**
 * [createTextCell] textContent のみで安全な td 要素を生成します。
 * @param {string} label - モバイルカード表示用 data-label
 * @param {string} text - 表示テキスト
 * @param {string} [extraClass] - 任意の CSS クラス
 * @returns {HTMLTableCellElement} td 要素
 */
function createTextCell(label, text, extraClass) {
  const td = document.createElement('td');
  td.setAttribute('data-label', label);
  if (extraClass) td.className = extraClass;
  td.textContent = text;
  return td;
}

/**
 * [renderEmptyStorageRow] 一覧が空のときの案内行を生成します。
 * @param {HTMLElement} tbody - 対象 tbody
 * @param {number} colSpan - 列数
 * @param {string} message - 表示メッセージ
 * @returns {void} なし
 */
function renderEmptyStorageRow(tbody, colSpan, message) {
  const tr = document.createElement('tr');
  const td = document.createElement('td');
  td.colSpan = colSpan;
  td.className = 'muted';
  td.textContent = message;
  tr.appendChild(td);
  tbody.appendChild(tr);
}

/**
 * [renderPhysicalDrivesTable] 最新の物理ドライブ一覧を手動除外設定でフィルタリングしてテーブルおよび除外済み管理 UI を描画します。
 * @returns {void} なし
 */
function renderPhysicalDrivesTable() {
  const physBody = document.getElementById('storage-physical-tbody');
  const ignoredSet = new Set(typeof getIgnoredStorageMounts === 'function' ? getIgnoredStorageMounts() : []);
  const drives = Array.isArray(lastStoragePhysicalDrives) ? lastStoragePhysicalDrives : [];
  const visibleDrives = drives.filter(drv => !ignoredSet.has(drv.driveKey));

  if (physBody) {
    physBody.replaceChildren();
    if (visibleDrives.length === 0) {
      const msg = drives.length > 0 && ignoredSet.size > 0
        ? '表示対象の物理ドライブはすべて除外されています。'
        : '表示可能な物理ドライブはありません。';
      renderEmptyStorageRow(physBody, 7, msg);
    } else {
      for (const drv of visibleDrives) {
        const tr = document.createElement('tr');
        tr.appendChild(createTextCell('ドライブ', drv.label || drv.driveKey, 'mono-cell'));
        tr.appendChild(createTextCell('種別 / FS', [drv.driveType, drv.fileSystem].filter(Boolean).join(' / ') || '-'));
        tr.appendChild(createTextCell('使用済み / 総容量', drv.reachable ? `${formatBytes(drv.usedBytes)} / ${formatBytes(drv.totalBytes)}` : '-'));
        tr.appendChild(createTextCell('空き容量', drv.reachable ? formatBytes(drv.freeBytes) : '-'));
        tr.appendChild(createUsageBarCell('使用率', drv.usagePercent, drv.reachable));
        const statusCls = !drv.reachable ? 'badge-danger' : (drv.status === 'HIGH' ? 'badge-warning' : 'badge-success');
        const statusTxt = !drv.reachable ? '取得不可' : (drv.status === 'HIGH' ? '容量注意' : '正常');
        tr.appendChild(createStorageBadgeCell('状態', statusTxt, statusCls));

        const opTd = document.createElement('td');
        opTd.setAttribute('data-label', '操作');
        const ignoreBtn = document.createElement('button');
        ignoreBtn.type = 'button';
        ignoreBtn.className = 'small';
        ignoreBtn.textContent = '除外';
        ignoreBtn.addEventListener('click', () => {
          if (typeof ignoreStorageDrive === 'function') {
            void ignoreStorageDrive(drv.driveKey);
          }
        });
        opTd.appendChild(ignoreBtn);
        tr.appendChild(opTd);
        physBody.appendChild(tr);
      }
    }
  }

  const ignoredList = Array.from(ignoredSet);
  const bar = document.getElementById('storage-ignored-bar');
  const countEl = document.getElementById('storage-ignored-count');
  const toggleBtn = document.getElementById('btn-storage-ignored-toggle');
  const listEl = document.getElementById('storage-ignored-list');
  if (bar && countEl && toggleBtn && listEl) {
    if (ignoredList.length === 0) {
      showIgnoredStorageDrives = false;
      bar.classList.add('hidden');
      listEl.classList.add('hidden');
      listEl.replaceChildren();
      return;
    }

    bar.classList.remove('hidden');
    countEl.textContent = `手動で除外されたドライブ: ${ignoredList.length} 件`;
    toggleBtn.textContent = showIgnoredStorageDrives ? '除外済みを隠す' : '除外済みを表示';
    listEl.classList.toggle('hidden', !showIgnoredStorageDrives);
    listEl.replaceChildren();
    if (showIgnoredStorageDrives) {
      for (const key of ignoredList) {
        const row = document.createElement('div');
        row.className = 'dash-storage-ignored-row';
        const label = document.createElement('code');
        const matched = drives.find(d => d.driveKey === key);
        label.textContent = matched ? (matched.label || key) : key;
        const restoreBtn = document.createElement('button');
        restoreBtn.type = 'button';
        restoreBtn.className = 'small';
        restoreBtn.textContent = '解除';
        restoreBtn.addEventListener('click', () => {
          if (typeof unignoreStorageDrive === 'function') {
            void unignoreStorageDrive(key);
          }
        });
        row.appendChild(label);
        row.appendChild(restoreBtn);
        listEl.appendChild(row);
      }
    }
  }
}

/**
 * [loadStorageTelemetry] GET /api/v1/system/telemetry/storage を取得し、物理ドライブ・VFS マウント容量を描画します。
 * @param {boolean} [forceRefresh=false] - キャッシュをバイパスして再計測する場合は true
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadStorageTelemetry(forceRefresh = false) {
  if (!isAuthenticated || !isServerConnected || dashStorageBusy) return;
  dashStorageBusy = true;
  const refreshBtn = document.getElementById('btn-storage-refresh');
  if (refreshBtn) refreshBtn.disabled = true;

  try {
    const url = forceRefresh ? '/api/v1/system/telemetry/storage?refresh=true' : '/api/v1/system/telemetry/storage';
    const r = await api(url);
    const metaEl = document.getElementById('storage-meta-msg');
    const errEl = document.getElementById('storage-error-msg');
    if (!r || !r.ok || !r.data) {
      if (errEl) {
        errEl.textContent = 'ディスク容量情報の取得に失敗しました。';
        errEl.classList.remove('hidden');
      }
      return;
    }
    if (errEl) {
      errEl.textContent = '';
      errEl.classList.add('hidden');
    }

    const d = r.data;
    if (metaEl) {
      const ts = formatDisplayDateTime(d.sampledAtUtc, 'datetime-sec');
      const cacheTag = d.fromCache ? 'キャッシュ' : '最新計測';
      metaEl.textContent = `取得: ${ts} (${cacheTag} / キャッシュ ${d.cacheSeconds} 秒・SMB タイムアウト ${d.smbTimeoutSeconds} 秒)`;
    }

    lastStoragePhysicalDrives = Array.isArray(d.physicalDrives) ? d.physicalDrives : [];
    renderPhysicalDrivesTable();

    const mountBody = document.getElementById('storage-mounts-tbody');
    if (mountBody) {
      mountBody.replaceChildren();
      const mounts = Array.isArray(d.vfsMounts) ? d.vfsMounts : [];
      if (mounts.length === 0) {
        renderEmptyStorageRow(mountBody, 6, '有効な VFS マウントはありません。');
      } else {
        for (const m of mounts) {
          const tr = document.createElement('tr');
          tr.appendChild(createTextCell('仮想パス', m.virtualPath || '/', 'mono-cell'));
          tr.appendChild(createTextCell('種別', m.storageKind || m.providerType || '-'));
          tr.appendChild(createTextCell('接続先', m.targetDisplay || '-', 'mono-wrap-cell'));
          tr.appendChild(createTextCell('空き / 総容量', m.reachable && m.totalBytes !== null ? `${formatBytes(m.freeBytes || 0)} / ${formatBytes(m.totalBytes)}` : '-'));
          tr.appendChild(createUsageBarCell('使用率', m.usagePercent, m.reachable));
          let statusCls = 'badge-success';
          let statusTxt = '到達可能';
          if (!m.reachable) {
            if (m.status === 'TIMEOUT' || m.errorCode === 'TIMEOUT') {
              statusCls = 'badge-warning';
              statusTxt = m.errorMessage || 'タイムアウト';
            } else {
              statusCls = 'badge-danger';
              statusTxt = m.errorMessage || '到達不可';
            }
          } else if (m.status === 'HIGH') {
            statusCls = 'badge-warning';
            statusTxt = '容量注意';
          }
          tr.appendChild(createStorageBadgeCell('状態', statusTxt, statusCls));
          mountBody.appendChild(tr);
        }
      }
    }
  } finally {
    dashStorageBusy = false;
    if (refreshBtn) refreshBtn.disabled = false;
  }
}

document.addEventListener('DOMContentLoaded', () => {
  const btn = document.getElementById('btn-storage-refresh');
  if (btn) {
    btn.addEventListener('click', () => {
      void loadStorageTelemetry(true);
    });
  }
  const toggleIgnoredBtn = document.getElementById('btn-storage-ignored-toggle');
  if (toggleIgnoredBtn) {
    toggleIgnoredBtn.addEventListener('click', () => {
      showIgnoredStorageDrives = !showIgnoredStorageDrives;
      renderPhysicalDrivesTable();
    });
  }
  const clearIgnoredBtn = document.getElementById('btn-storage-ignored-clear');
  if (clearIgnoredBtn) {
    clearIgnoredBtn.addEventListener('click', () => {
      if (typeof clearIgnoredStorageDrives === 'function') {
        void clearIgnoredStorageDrives();
      }
    });
  }
});

