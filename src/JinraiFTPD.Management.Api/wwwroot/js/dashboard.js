/**
 * @file dashboard.js
 * @description ダッシュボード監視・ライブシステムログ・転送トラフィックグラフ・セッションツリー・OS サービス登録案内
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-21
 */

let dashTimer = null;
let dashSnapshot = null;
let dashLogsBuffer = [];
let dashLastLogId = 0;
let dashSelectedType = 'server'; // 'server' | 'client'
let dashSelectedToken = null;
let dashContextToken = null;

/**
 * [toggleDashboardAuto] ダッシュボード自動更新のチェック状態と間隔に応じて定期ポーリングタイマーを制御します。
 * @returns {void} なし
 * @note 未認証時または SCR-010 が非表示の間はポーリングを実行しません
 */
function toggleDashboardAuto() {
  if (dashTimer) { clearInterval(dashTimer); dashTimer = null; }
  const autoEl = document.getElementById('dash-auto');
  if (!isAuthenticated || !isServerConnected || !autoEl || !autoEl.checked) return;
  const ms = Number(document.getElementById('dash-interval')?.value || 2000);
  dashTimer = setInterval(() => {
    if (isAuthenticated && isServerConnected && !document.getElementById('SCR-010').classList.contains('hidden')) {
      loadDashboard();
    }
  }, ms);
}

/**
 * [clearDashboardLogs] ダッシュボード上のライブログバッファと表示領域をクリアします。
 * @returns {void} なし
 * @note dash-live-log 要素が存在する場合のみ表示を消去します
 */
function clearDashboardLogs() {
  dashLogsBuffer = [];
  const el = document.getElementById('dash-live-log');
  if (el) el.innerHTML = '';
}

const LOG_LEVEL_RANK = { TRACE: 0, DEBUG: 1, INFO: 2, NOTICE: 3, WARN: 4, ERROR: 5, FATAL: 6 };
const LOG_LEVEL_COLOR = {
  INFO: '#38bdf8',
  NOTICE: '#22c55e',
  WARN: '#f59e0b',
  ERROR: '#ef4444',
  FATAL: '#ef4444'
};

/**
 * [renderDashboardLogs] 選択された最小ログレベルでバッファを絞り込み、ダッシュボードのライブログ欄を描画します。
 * @returns {void} なし
 * @note dash-autoscroll が有効な場合は描画後に最下部へ自動スクロールします
 */
function renderDashboardLogs() {
  const logEl = document.getElementById('dash-live-log');
  if (!logEl) return;
  const minLvl = (document.getElementById('dash-log-level')?.value || 'INFO').toUpperCase();
  const minRank = LOG_LEVEL_RANK[minLvl] ?? 2;
  const visible = dashLogsBuffer.filter(l => (LOG_LEVEL_RANK[(l.level || 'INFO').toUpperCase()] ?? 2) >= minRank);
  logEl.innerHTML = visible.map(l => {
    const lvl = (l.level || 'INFO').toUpperCase();
    const col = LOG_LEVEL_COLOR[lvl] || '#38bdf8';
    return `<div style="white-space:nowrap; overflow:hidden; text-overflow:ellipsis;">` +
      `<span style="display:inline-block; min-width:58px; font-weight:700; color:${col};">[${esc(lvl)}]</span> ` +
      `<span style="color:var(--muted);">${esc(formatLogTimestamp(l.timestampUtc))}</span> ` +
      `<span style="color:#cbd5e1;">[${esc(l.category)}]</span> ` +
      `<span>${esc(l.message)}</span></div>`;
  }).join('');
  if (document.getElementById('dash-autoscroll')?.checked) {
    logEl.scrollTop = logEl.scrollHeight;
  }
}

/**
 * [loadDashboard] ダッシュボードスナップショット API を取得し、ヘルス状態・転送速度・ログ・ツリー・詳細表示を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note dashLastLogId 以降の差分ログを取得し、バッファ上限 200 件で古いログを切り捨てます
 */
async function loadDashboard() {
  const [r, sysRes] = await Promise.all([
    api(`/api/v1/dashboard/snapshot?sinceLogId=${dashLastLogId}`),
    api('/api/v1/system/status')
  ]);
  if (sysRes && sysRes.ok && sysRes.data) {
    dashSystemStatus = sysRes.data;
  }
  if (!r.ok || !r.data) {
    renderOsServiceInstallGuide();
    return;
  }
  dashSnapshot = r.data;
  const srv = r.data.server;
  if (srv) {
    updateConnectionStatusBadge(true, srv.serverState === 'running');
  }
  if (Array.isArray(r.data.logs) && r.data.logs.length > 0) {
    for (const l of r.data.logs) {
      dashLogsBuffer.push(l);
      if (l.id > dashLastLogId) dashLastLogId = l.id;
    }
    if (dashLogsBuffer.length > 200) dashLogsBuffer = dashLogsBuffer.slice(-200);
    renderDashboardLogs();
  }
  if (dashSelectedType === 'client' && dashSelectedToken && !(r.data.clients || []).some(c => c.sessionToken === dashSelectedToken)) {
    dashSelectedType = 'server';
    dashSelectedToken = null;
  }
  renderDashboardTree();
  renderDashboardInspector();
  renderOsServiceInstallGuide();
  if (currentRole === 'SuperAdmin') {
    loadMaintenanceStatus();
  } else {
    document.getElementById('dash-maintenance-card')?.classList.add('hidden');
  }
}

let trafficTimer = null;
let trafficHistoryData = null;
let trafficHoverIndex = -1;
let trafficChartLayout = null;
let trafficResizeTimer = null;

/**
 * [scheduleTrafficChartRedraw] リサイズや画面向き変更時にトラフィックグラフの再描画をデバウンス実行します。
 * @returns {void} なし
 */
function scheduleTrafficChartRedraw() {
  if (trafficResizeTimer) {
    clearTimeout(trafficResizeTimer);
  }
  trafficResizeTimer = setTimeout(() => {
    trafficResizeTimer = null;
    if (currentActiveScreenId === 'SCR-010' && trafficHistoryData) {
      renderTrafficChart();
    }
  }, 120);
}

/**
 * [formatTrafficRate] バイト毎秒の転送レートを B/s・KB/s・MB/s の読みやすい文字列へ変換します。
 * @param {number} bytesPerSec - 転送速度（bytes/sec）
 * @returns {string} 整形済み速度文字列
 */
function formatTrafficRate(bytesPerSec) {
  const val = Number(bytesPerSec || 0);
  if (!Number.isFinite(val) || val <= 0) return '0.00 KB/s';
  if (val >= 1024 * 1024) return `${(val / (1024 * 1024)).toFixed(2)} MB/s`;
  if (val >= 1024) return `${(val / 1024).toFixed(2)} KB/s`;
  return `${val.toFixed(0)} B/s`;
}

/**
 * [computeTrafficYAxisScale] 表示レンジ内の最大値に応じて Y 軸の単位・上限値を決定します。
 * @param {number} maxBps - サンプル内の最大 bytes/sec
 * @returns {{ maxBps: number, unit: string, divisor: number }} スケール情報
 */
function computeTrafficYAxisScale(maxBps) {
  if (!Number.isFinite(maxBps) || maxBps <= 0) {
    return { maxBps: 10 * 1024, unit: 'KB/s', divisor: 1024 };
  }
  let unit = 'B/s';
  let divisor = 1;
  if (maxBps >= 1024 * 1024) {
    unit = 'MB/s';
    divisor = 1024 * 1024;
  } else if (maxBps >= 1024) {
    unit = 'KB/s';
    divisor = 1024;
  }
  const scaled = maxBps / divisor;
  const magnitude = Math.pow(10, Math.floor(Math.log10(Math.max(scaled, 1e-6))));
  const normalized = scaled / magnitude;
  let niceNorm = 10;
  if (normalized <= 1) niceNorm = 1;
  else if (normalized <= 2) niceNorm = 2;
  else if (normalized <= 2.5) niceNorm = 2.5;
  else if (normalized <= 5) niceNorm = 5;
  const ceiling = Math.max(divisor === 1024 ? 10 : 1, niceNorm * magnitude);
  return { maxBps: ceiling * divisor, unit, divisor };
}

/**
 * [formatTrafficAxisTick] Y 軸目盛りラベルを指定単位で短く整形します。
 * @param {number} bps - 目盛り値（bytes/sec）
 * @param {{ unit: string, divisor: number }} scale - スケール設定
 * @returns {string} 目盛り文字列
 */
function formatTrafficAxisTick(bps, scale) {
  if (bps <= 0) return `0 ${scale.unit}`;
  const vNum = bps / scale.divisor;
  if (vNum >= 100) return `${vNum.toFixed(0)} ${scale.unit}`;
  if (vNum >= 10) return `${vNum.toFixed(1)} ${scale.unit}`;
  return `${vNum.toFixed(2)} ${scale.unit}`;
}

/**
 * [stopTrafficAuto] 転送トラフィックグラフの自動更新タイマーを停止します。
 * @returns {void} なし
 */
function stopTrafficAuto() {
  if (trafficTimer) {
    clearInterval(trafficTimer);
    trafficTimer = null;
  }
}

/**
 * [toggleTrafficAuto] トラフィックグラフの自動更新チェック状態と間隔に応じて定期ポーリングを制御します。
 * @returns {void} なし
 * @note 未認証時・未接続時または SCR-010 以外の画面表示中はタイマーを起動しません
 */
function toggleTrafficAuto() {
  stopTrafficAuto();
  const autoEl = document.getElementById('traffic-auto');
  if (!isAuthenticated || !isServerConnected || currentActiveScreenId !== 'SCR-010' || !autoEl || !autoEl.checked) {
    return;
  }
  const ms = Number(document.getElementById('traffic-interval')?.value || 2000);
  trafficTimer = setInterval(() => {
    if (isAuthenticated && isServerConnected && currentActiveScreenId === 'SCR-010') {
      loadTrafficHistory();
    } else {
      stopTrafficAuto();
    }
  }, ms);
}

/**
 * [loadTrafficHistory] トラフィック履歴 API を呼び出し、数値サマリと折れ線グラフを再描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadTrafficHistory() {
  if (!isAuthenticated || !isServerConnected) return;
  const sec = Number(document.getElementById('traffic-range')?.value || 300);
  const r = await api(`/api/v1/dashboard/traffic-history?seconds=${encodeURIComponent(sec)}`);
  if (!r.ok || !r.data) return;
  trafficHistoryData = r.data;

  const outEl = document.getElementById('traffic-out-rate');
  const inEl = document.getElementById('traffic-in-rate');
  const totalOutEl = document.getElementById('traffic-total-out');
  const totalInEl = document.getElementById('traffic-total-in');
  if (outEl) outEl.textContent = formatTrafficRate(r.data.currentOutBytesPerSec);
  if (inEl) inEl.textContent = formatTrafficRate(r.data.currentInBytesPerSec);
  if (totalOutEl) totalOutEl.textContent = formatBytes(r.data.totalOutBytes);
  if (totalInEl) totalInEl.textContent = formatBytes(r.data.totalInBytes);

  renderTrafficChart();
}

/**
 * [renderTrafficChart] 蓄積された時系列データを用いて HTML5 Canvas 上に高 DPI 対応の 2 系列トラフィックグラフを描画します。
 * @returns {void} なし
 */
function renderTrafficChart() {
  const canvas = document.getElementById('traffic-chart-canvas');
  const wrap = document.getElementById('traffic-chart-wrap');
  if (!canvas || !wrap) return;

  const width = Math.max(200, wrap.clientWidth || 720);
  const height = Math.max(140, wrap.clientHeight || 190);
  const isCompact = width < 420;
  const dpr = window.devicePixelRatio || 1;
  canvas.width = Math.round(width * dpr);
  canvas.height = Math.round(height * dpr);

  const ctx = canvas.getContext('2d');
  if (!ctx) return;
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, width, height);

  const padLeft = isCompact ? 58 : 74;
  const padRight = 16;
  const padTop = 14;
  const padBottom = 26;
  const plotW = Math.max(40, width - padLeft - padRight);
  const plotH = Math.max(40, height - padTop - padBottom);

  const rawPoints = Array.isArray(trafficHistoryData?.points) ? trafficHistoryData.points : [];
  let points = rawPoints;
  if (points.length === 1) {
    points = [points[0], points[0]];
  }

  let maxVal = 0;
  for (const p of points) {
    maxVal = Math.max(maxVal, Number(p.outBytesPerSec || 0), Number(p.inBytesPerSec || 0));
  }
  const scale = computeTrafficYAxisScale(maxVal);

  // グリッド線・Y 軸目盛り
  ctx.strokeStyle = 'rgba(148, 163, 184, 0.16)';
  ctx.lineWidth = 1;
  ctx.font = '11px ui-monospace, Consolas, monospace';
  ctx.fillStyle = '#94a3b8';
  ctx.textAlign = 'right';
  ctx.textBaseline = 'middle';

  const gridSteps = 4;
  for (let i = 0; i <= gridSteps; i++) {
    const ratio = i / gridSteps;
    const y = padTop + plotH - ratio * plotH;
    const bps = scale.maxBps * ratio;
    ctx.beginPath();
    ctx.moveTo(padLeft, y);
    ctx.lineTo(padLeft + plotW, y);
    ctx.stroke();
    ctx.fillText(formatTrafficAxisTick(bps, scale), padLeft - 8, y);
  }

  if (points.length === 0) {
    ctx.fillStyle = '#64748b';
    ctx.textAlign = 'center';
    ctx.fillText('トラフィックデータを収集中です...', padLeft + plotW / 2, padTop + plotH / 2);
    trafficChartLayout = null;
    return;
  }

  const toX = idx => (points.length <= 1 ? padLeft : padLeft + (idx / (points.length - 1)) * plotW);
  const toY = val => padTop + plotH - (Math.max(0, Number(val || 0)) / scale.maxBps) * plotH;

  // X 軸時刻ラベル（displayTimeZone 適用）
  ctx.fillStyle = '#94a3b8';
  ctx.textAlign = 'center';
  ctx.textBaseline = 'top';
  const labelSlots = Math.min(isCompact ? 4 : 6, points.length);
  for (let s = 0; s < labelSlots; s++) {
    const idx = labelSlots === 1 ? 0 : Math.round((s / (labelSlots - 1)) * (points.length - 1));
    const x = toX(idx);
    const tsText = formatDisplayDateTime(points[idx].timestampUtc, 'time-sec');
    ctx.fillText(tsText, x, padTop + plotH + 6);
  }

  const drawSeries = (getter, strokeColor, fillColor) => {
    ctx.beginPath();
    for (let i = 0; i < points.length; i++) {
      const x = toX(i);
      const y = toY(getter(points[i]));
      if (i === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
    }
    ctx.strokeStyle = strokeColor;
    ctx.lineWidth = 2;
    ctx.stroke();

    ctx.lineTo(toX(points.length - 1), padTop + plotH);
    ctx.lineTo(toX(0), padTop + plotH);
    ctx.closePath();
    ctx.fillStyle = fillColor;
    ctx.fill();
  };

  drawSeries(p => p.inBytesPerSec, '#10b981', 'rgba(16, 185, 129, 0.16)');
  drawSeries(p => p.outBytesPerSec, '#38bdf8', 'rgba(56, 189, 248, 0.20)');

  trafficChartLayout = { padLeft, padTop, plotW, plotH, points, rawCount: rawPoints.length, rawPoints };

  if (trafficHoverIndex >= 0 && trafficHoverIndex < points.length) {
    const hx = toX(trafficHoverIndex);
    const pt = points[trafficHoverIndex];
    const hyOut = toY(pt.outBytesPerSec);
    const hyIn = toY(pt.inBytesPerSec);

    ctx.save();
    ctx.strokeStyle = 'rgba(226, 232, 240, 0.35)';
    ctx.setLineDash([4, 3]);
    ctx.beginPath();
    ctx.moveTo(hx, padTop);
    ctx.lineTo(hx, padTop + plotH);
    ctx.stroke();
    ctx.restore();

    ctx.fillStyle = '#38bdf8';
    ctx.beginPath();
    ctx.arc(hx, hyOut, 3.5, 0, Math.PI * 2);
    ctx.fill();

    ctx.fillStyle = '#10b981';
    ctx.beginPath();
    ctx.arc(hx, hyIn, 3.5, 0, Math.PI * 2);
    ctx.fill();

    const tip = document.getElementById('traffic-chart-tooltip');
    if (tip) {
      const timeText = formatDisplayDateTime(pt.timestampUtc, 'time-sec');
      tip.innerHTML = `<div>${esc(timeText)}</div><div style="color:#38bdf8;">送信(Out): ${esc(formatTrafficRate(pt.outBytesPerSec))}</div><div style="color:#10b981;">受信(In): ${esc(formatTrafficRate(pt.inBytesPerSec))}</div>`;
      tip.classList.remove('hidden');
      const tipW = tip.offsetWidth || 160;
      const leftPos = Math.min(Math.max(8, hx + 12), Math.max(8, width - tipW - 8));
      tip.style.left = `${leftPos}px`;
      tip.style.top = '10px';
    }
  } else {
    const tip = document.getElementById('traffic-chart-tooltip');
    if (tip) tip.classList.add('hidden');
  }
}

/**
 * [selectDashboardNode] ダッシュボードのサーバーまたはクライアントセッションノードを選択し、表示を更新します。
 * @param {string} type - ノード種別（'server' または 'client'）
 * @param {string|null} token - クライアント選択時のセッショントークン
 * @returns {void} なし
 * @note コンテキストメニューを閉じた上でツリーとインスペクターを再描画します
 */
function selectDashboardNode(type, token) {
  dashSelectedType = type;
  dashSelectedToken = token || null;
  hideDashContextMenu();
  renderDashboardTree();
  renderDashboardInspector();
}
/**
 * [showDashContextMenu] クライアントノードの右クリック時にセッション操作用コンテキストメニューを表示します。
 * @param {MouseEvent} ev - 右クリック時のマウスイベント
 * @param {string} token - 対象クライアントのセッショントークン
 * @returns {void} なし
 * @note dash-context-menu 要素の存在を前提とし、対象ノードも同時に選択状態へ変更します
 */
function showDashContextMenu(ev, token) {
  ev.preventDefault();
  dashSelectedType = 'client';
  dashSelectedToken = token;
  dashContextToken = token;
  renderDashboardTree();
  renderDashboardInspector();
  const menu = document.getElementById('dash-context-menu');
  menu.style.left = `${ev.clientX}px`;
  menu.style.top = `${ev.clientY}px`;
  menu.classList.remove('hidden');
}

/**
 * [hideDashContextMenu] ダッシュボードのセッション操作用コンテキストメニューを非表示にします。
 * @returns {void} なし
 * @note dash-context-menu 要素が存在する場合のみクラスを切り替えます
 */
function hideDashContextMenu() {
  const menu = document.getElementById('dash-context-menu');
  if (menu) menu.classList.add('hidden');
}

/**
 * [renderDashboardTree] スナップショット情報からサーバーおよび接続中クライアントのツリーを描画します。
 * @returns {void} なし
 * @note SuperAdmin または Operator 権限かつクライアント選択時のみ強制切断ボタンを表示します
 */
function renderDashboardTree() {
  const tree = document.getElementById('dash-tree');
  const kickBtn = document.getElementById('btn-dash-kick');
  if (!tree || !dashSnapshot) return;
  const srv = dashSnapshot.server;
  const clients = dashSnapshot.clients || [];
  const rootSel = dashSelectedType === 'server';
  const canKick = currentRole === 'SuperAdmin' || currentRole === 'Operator';
  if (kickBtn) kickBtn.classList.toggle('hidden', !(dashSelectedType === 'client' && dashSelectedToken && canKick));

  const statusIcon = srv.serverState === 'running' ? '●' : '■';
  const statusColor = srv.serverState === 'running' ? '#22c55e' : '#ef4444';
  let html = `<div class="dash-tree-server" onclick="selectDashboardNode('server', null)" style="padding:5px 8px; border-radius:4px; cursor:pointer; background:${rootSel ? 'rgba(56,189,248,0.22)' : 'transparent'}; font-weight:600;">
    <span style="color:${statusColor}; margin-right:4px;">${statusIcon}</span>[${esc(srv.serverName)}] FTP
  </div>`;
  html += `<div class="dash-tree-count" style="padding:3px 8px 3px 22px; color:var(--muted); font-size:12px;">└ ${clients.length} clients</div>`;
  for (const c of clients) {
    const sel = dashSelectedType === 'client' && dashSelectedToken === c.sessionToken;
    const mobileKickBtn = canKick
      ? `<button type="button" class="danger small dash-client-mobile-kick" onclick="event.stopPropagation(); kickSessionByToken(${escJsAttr(c.sessionToken)})">強制切断 (Kick)</button>`
      : '';
    html += `<div class="dash-tree-client${sel ? ' selected' : ''}" onclick="selectDashboardNode('client', ${escJsAttr(c.sessionToken)})" oncontextmenu="showDashContextMenu(event, ${escJsAttr(c.sessionToken)})"
      style="padding:4px 8px 4px 36px; border-radius:4px; cursor:pointer; background:${sel ? 'rgba(56,189,248,0.25)' : 'transparent'}; font-family:ui-monospace,Consolas,monospace; font-size:12px;">
      <span class="dash-client-title">├ ${esc(c.username)} : ${esc(c.lastCommand || 'IDLE')}</span>
      <span class="dash-client-meta"><span>IP: ${esc(c.clientIp || '-')}</span><span>転送: ${esc(c.transferDisplay || '0/0 bytes')}</span></span>
      ${mobileKickBtn}
    </div>`;
  }
  tree.innerHTML = html;
}

/**
 * [formatHostingModeLabel] ホストの動作モード識別子をユーザー表示用の日本語ラベルへ変換します。
 * @param {string|undefined|null} mode - 動作モード("WindowsService" / "Systemd" / "Console")
 * @returns {string} 日本語表示ラベル
 */
function formatHostingModeLabel(mode) {
  if (mode === 'WindowsService') return 'Windows サービス稼働中';
  if (mode === 'Systemd') return 'systemd 稼働中';
  return 'コンソール起動中';
}

/**
 * [renderOsServiceInstallGuide] コンソール起動中かつ OS サービス未登録の場合に SuperAdmin 向けの登録コマンド案内を表示します。
 * @returns {void} なし
 */
function renderOsServiceInstallGuide() {
  const box = document.getElementById('dash-service-install-guide');
  const cmdEl = document.getElementById('dash-service-install-cmd');
  const descEl = document.getElementById('dash-service-install-desc');
  if (!box || !cmdEl) return;
  const d = dashSystemStatus;
  const shouldShow = currentRole === 'SuperAdmin'
    && d
    && d.hostingMode === 'Console'
    && d.isServiceInstalled === false;
  box.classList.toggle('hidden', !shouldShow);
  if (!shouldShow) return;

  const osPlatform = String(d.osPlatform || '').toLowerCase();
  const isWindows = osPlatform
    ? osPlatform === 'windows'
    : String(d.serviceName || '') === 'JinraiFTPD';
  const serverCmd = String(d.serviceInstallCommand || '').trim();
  cmdEl.textContent = serverCmd || (isWindows
    ? '.\\JinraiFTPD.Host.exe service install'
    : 'sudo /opt/jinraiftpd/JinraiFTPD.Host service install');
  if (descEl) {
    descEl.textContent = isWindows
      ? '常駐運用を行う場合は、管理者権限の PowerShell またはコマンドプロンプトから以下のサービス登録コマンドを実行してください(セキュリティ保護のため Web 管理画面からの直接登録は無効化されています)。'
      : '常駐運用を行う場合は、管理者権限のターミナルから以下のサービス登録コマンドを実行してください(セキュリティ保護のため Web 管理画面からの直接登録は無効化されています)。';
  }
}

/**
 * [copyServiceInstallCommand] ダッシュボードに表示中の OS サービス登録コマンドをクリップボードへコピーします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyServiceInstallCommand() {
  const cmdEl = document.getElementById('dash-service-install-cmd');
  const msgEl = document.getElementById('dash-service-copy-msg');
  if (!cmdEl) return;
  const cmdText = (cmdEl.textContent || '').trim();
  try {
    await navigator.clipboard.writeText(cmdText);
    if (msgEl) {
      msgEl.textContent = 'サービス登録コマンドをコピーしました。';
      msgEl.classList.remove('hidden');
    }
  } catch {
    if (msgEl) {
      msgEl.textContent = 'クリップボードへコピーできませんでした。コマンドを選択して手動でコピーしてください。';
      msgEl.classList.remove('hidden');
    }
  }
}

/**
 * [renderDashboardInspector] 選択中のサーバーまたはクライアントセッションの詳細情報テーブルを描画します。
 * @returns {void} なし
 * @note クライアント未選択時または該当セッションが見つからない場合はサーバー詳細ステータスを表示します
 */
function renderDashboardInspector() {
  const tbody = document.getElementById('dash-inspector-body');
  const title = document.getElementById('dash-inspector-title');
  if (!tbody || !dashSnapshot) return;
  let rows = [];
  if (dashSelectedType === 'client' && dashSelectedToken) {
    const c = (dashSnapshot.clients || []).find(x => x.sessionToken === dashSelectedToken);
    if (c) {
      title.textContent = `セッション詳細情報: ${c.username} (${c.clientIp})`;
      rows = [
        ['接続元 IP', c.clientIp],
        ['ドメイン', c.domainName || 'N/A'],
        ['コメント', c.memo || 'NOT SET'],
        ['今のバーチャルディレクトリ', c.currentVirtualDirectory || '/'],
        ['最後のダウンロードスピード', `${Number(c.lastDownloadSpeedKbps || 0).toFixed(2)} KB/s`],
        ['最後のアップロードスピード', `${Number(c.lastUploadSpeedKbps || 0).toFixed(2)} KB/s`],
        ['トータルダウンロード', formatBytes(c.sessionDownloadBytes)],
        ['トータルアップロード', formatBytes(c.sessionUploadBytes)],
        ['トランスファー', c.transferDisplay || '0/0 bytes'],
        ['クライアントタイプ', c.clientType || 'Unknown'],
        ['リアルタイムの速度', `${Number(c.realtimeSpeedKbps || 0).toFixed(2)} KB/s`],
        ['転送残り時間', c.estimatedRemainingDisplay || '-'],
        ['接続時間', c.connectedDurationDisplay || '0sec'],
        ['無活動時間', c.idleDurationDisplay || '0sec'],
        ['レート', c.rateLimitDisplay || 'unlimited'],
        ['ダウンロードされました', formatBytes(c.userDownloadedBytes)],
        ['アップロードされました', formatBytes(c.userUploadedBytes)],
        ['レベル', c.userLevel || 'Normal'],
        ['グループ', c.groupNames || '-']
      ];
    }
  }
  if (rows.length === 0) {
    const s = dashSnapshot.server;
    const hostingLabel = formatHostingModeLabel(dashSystemStatus?.hostingMode);
    const svcRegisteredText = dashSystemStatus
      ? (dashSystemStatus.isServiceInstalled
          ? `登録済み(${dashSystemStatus.serviceName || 'JinraiFTPD'})`
          : '未登録')
      : '-';
    title.textContent = `サーバー詳細ステータス: [${s.serverName}] FTP`;
    rows = [
      ['動作モード', hostingLabel],
      ['OS サービス登録', svcRegisteredText],
      ['アドレス', s.address || '0.0.0.0'],
      ['LAN IP', s.lanIps || '127.0.0.1'],
      ['ポート', s.portsDisplay || '21 (Explicit FTPS)'],
      ['最大ユーザー', String(s.maxUsers ?? 100)],
      ['タイムアウト', `${s.timeoutSeconds ?? 300} sec`],
      ['スタートアップ時間', formatLogTimestamp(s.startupTimeUtc)],
      ['サーバー状態', s.serverState || 'running'],
      ['アウトプット', formatBytes(s.outputBytesTotal)],
      ['インプット', formatBytes(s.inputBytesTotal)]
    ];
  }
  tbody.innerHTML = rows.map(([k, v]) => `<tr><td data-label="設定">${esc(k)}</td><td data-label="数(値)"><code>${esc(v)}</code></td></tr>`).join('');
}

/**
 * [kickSessionByToken] 指定されたセッショントークンのクライアントを強制切断し、ダッシュボードを更新します。
 * @param {string} token - 切断対象のセッショントークン
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function kickSessionByToken(token) {
  if (!token) return;
  const r = await api(`/api/v1/sessions/${encodeURIComponent(token)}/disconnect`, 'POST');
  if (r.ok) {
    dashSelectedType = 'server';
    dashSelectedToken = null;
    await loadDashboard();
  }
}

/**
 * [kickSelectedSession] ダッシュボード上で現在選択されているクライアントセッションを強制切断します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 成功時は選択状態をサーバーへ戻し、loadDashboard() で一覧を再取得します
 */
async function kickSelectedSession() {
  if (!dashSelectedToken) return;
  await kickSessionByToken(dashSelectedToken);
}

/**
 * [kickContextSession] コンテキストメニューから指定されたクライアントセッションを強制切断します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note dashContextToken を優先し、未設定時は dashSelectedToken を対象とします
 */
async function kickContextSession() {
  hideDashContextMenu();
  const tok = dashContextToken || dashSelectedToken;
  if (!tok) return;
  await kickSessionByToken(tok);
}
