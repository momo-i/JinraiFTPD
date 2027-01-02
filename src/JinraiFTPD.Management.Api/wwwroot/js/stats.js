/**
 * @file stats.js
 * @description 統計情報一覧 (ユーザー別転送統計 / アクセスログ統計 / システムログ統計) および本日の統計サマリー・CSV/JSON エクスポート制御
 * @author momo-i
 * @created 2027-01-02
 * @updated 2027-01-02
 */

let statsActiveTab = 'transfers'; // 'transfers' | 'access' | 'system'
let statsBusy = false;
let statsDatesInitialized = false;

/**
 * [statsToDateInputValue] Date オブジェクトを input[type=date] 用の yyyy-MM-dd 文字列へ変換します。
 * @param {Date} dt - 日付オブジェクト
 * @returns {string} yyyy-MM-dd 文字列
 */
function statsToDateInputValue(dt) {
  const y = dt.getFullYear();
  const m = String(dt.getMonth() + 1).padStart(2, '0');
  const d = String(dt.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

/**
 * [ensureStatsDefaultDates] 統計画面の開始日・終了日入力欄が未設定の場合に直近 30 日を初期設定します。
 * @returns {void} なし
 */
function ensureStatsDefaultDates() {
  if (statsDatesInitialized) return;
  const fromEl = document.getElementById('stats-from-date');
  const toEl = document.getElementById('stats-to-date');
  if (!fromEl || !toEl) return;
  const now = new Date();
  const from = new Date(now);
  from.setDate(now.getDate() - 29);
  if (!toEl.value) toEl.value = statsToDateInputValue(now);
  if (!fromEl.value) fromEl.value = statsToDateInputValue(from);
  statsDatesInitialized = true;
}

/**
 * [setStatsQuickRange] クイック期間ボタンに応じて開始日・終了日入力欄を更新し、再集計を実行します。
 * @param {number} days - 本日を含む日数 (1 / 7 / 30)
 * @returns {void} なし
 */
function setStatsQuickRange(days) {
  const fromEl = document.getElementById('stats-from-date');
  const toEl = document.getElementById('stats-to-date');
  if (!fromEl || !toEl) return;
  const now = new Date();
  const from = new Date(now);
  from.setDate(now.getDate() - Math.max(0, days - 1));
  fromEl.value = statsToDateInputValue(from);
  toEl.value = statsToDateInputValue(now);
  statsDatesInitialized = true;
  void loadStatsScreen();
}

/**
 * [setStatsMessage] 統計画面のエラー枠または成功通知枠を更新します。
 * @param {string} msg - 表示メッセージ
 * @param {boolean} [isError=false] - エラー表示時は true
 * @returns {void} なし
 */
function setStatsMessage(msg, isError = false) {
  const errEl = document.getElementById('stats-error-box');
  const okEl = document.getElementById('stats-feedback-box');
  if (isError) {
    if (okEl) { okEl.textContent = ''; okEl.classList.add('hidden'); }
    if (errEl) {
      errEl.textContent = msg || '';
      errEl.classList.toggle('hidden', !msg);
    }
  } else {
    if (errEl) { errEl.textContent = ''; errEl.classList.add('hidden'); }
    if (okEl) {
      okEl.textContent = msg || '';
      okEl.classList.toggle('hidden', !msg);
    }
  }
}

/**
 * [switchStatsTab] 統計情報画面のアクティブタブとタブ別フィルタ欄・テーブル表示を切り替えます。
 * @param {string} tab - 'transfers' | 'access' | 'system'
 * @param {boolean} [reload=true] - 切替後に再取得する場合は true
 * @returns {void} なし
 */
function switchStatsTab(tab, reload = true) {
  statsActiveTab = ['transfers', 'access', 'system'].includes(tab) ? tab : 'transfers';
  document.querySelectorAll('.stats-tab-btn').forEach(btn => {
    const active = btn.dataset.statsTab === statsActiveTab;
    btn.classList.toggle('active', active);
    btn.setAttribute('aria-selected', active ? 'true' : 'false');
  });

  document.getElementById('stats-panel-transfers')?.classList.toggle('hidden', statsActiveTab !== 'transfers');
  document.getElementById('stats-panel-access')?.classList.toggle('hidden', statsActiveTab !== 'access');
  document.getElementById('stats-panel-system')?.classList.toggle('hidden', statsActiveTab !== 'system');

  document.getElementById('stats-filter-transfer-group')?.classList.toggle('hidden', statsActiveTab !== 'transfers');
  document.getElementById('stats-filter-log-group')?.classList.toggle('hidden', statsActiveTab === 'transfers');
  document.getElementById('stats-filter-level-wrap')?.classList.toggle('hidden', statsActiveTab !== 'system');

  if (reload) {
    void loadStatsScreen();
  }
}

/**
 * [openStatsScreen] ダッシュボード導線等から指定タブ・期間で統計情報画面を開きます。
 * @param {string} [tab='transfers'] - 初期表示タブ
 * @param {boolean} [presetToday=false] - 本日分のみへ絞り込む場合は true
 * @returns {void} なし
 */
function openStatsScreen(tab = 'transfers', presetToday = false) {
  showScreen('SCR-048');
  ensureStatsDefaultDates();
  if (presetToday) {
    const todayStr = statsToDateInputValue(new Date());
    const fromEl = document.getElementById('stats-from-date');
    const toEl = document.getElementById('stats-to-date');
    if (fromEl) fromEl.value = todayStr;
    if (toEl) toEl.value = todayStr;
  }
  switchStatsTab(tab, true);
}

/**
 * [buildStatsQueryParams] 現在の統計画面フィルタ入力からクエリパラメーターを構築します。
 * @returns {URLSearchParams} 構築済みクエリパラメーター
 */
function buildStatsQueryParams() {
  const params = new URLSearchParams();
  const gran = document.getElementById('stats-granularity')?.value || 'day';
  const from = document.getElementById('stats-from-date')?.value || '';
  const to = document.getElementById('stats-to-date')?.value || '';
  const user = document.getElementById('stats-filter-user')?.value?.trim() || '';
  const grp = document.getElementById('stats-filter-group')?.value || '';
  const proto = document.getElementById('stats-filter-protocol')?.value || '';
  const kw = document.getElementById('stats-filter-keyword')?.value?.trim() || '';
  const lvl = document.getElementById('stats-filter-level')?.value || '';

  params.set('granularity', gran);
  if (from) params.set('from', from);
  if (to) params.set('to', to);
  if (statsActiveTab === 'transfers') {
    if (user) params.set('user', user);
    if (grp && grp !== 'ALL') params.set('group', grp);
    if (proto && proto !== 'ALL') params.set('protocol', proto);
  } else {
    if (kw) params.set('keyword', kw);
    if (statsActiveTab === 'system' && lvl && lvl !== 'ALL') params.set('level', lvl);
  }
  return params;
}

/**
 * [formatAccessEventLabel] アクセスイベント識別子を日本語表示名とバッジクラスへ変換します。
 * @param {string} eventType - イベント種別コード
 * @returns {{ label: string, cls: string }} 表示名とバッジクラス
 */
function formatAccessEventLabel(eventType) {
  switch (String(eventType || '').toUpperCase()) {
    case 'LOGIN_SUCCESS': return { label: 'ログイン成功', cls: 'badge-success' };
    case 'LOGIN_FAILURE': return { label: 'ログイン失敗', cls: 'badge-danger' };
    case 'IP_BLOCK': return { label: 'IP ブロック', cls: 'badge-warning' };
    case 'ACL_DENIED': return { label: 'ACL 拒否', cls: 'badge-warning' };
    default: return { label: eventType || 'その他', cls: 'badge-muted' };
  }
}

/**
 * [formatLogLevelBadgeClass] ログレベル文字列に対応するピル型バッジクラスを返します。
 * @param {string} level - ログレベル
 * @returns {string} CSS クラス名
 */
function formatLogLevelBadgeClass(level) {
  switch (String(level || '').toUpperCase()) {
    case 'FATAL':
    case 'ERROR': return 'badge-danger';
    case 'WARN': return 'badge-warning';
    case 'NOTICE':
    case 'INFO': return 'badge-success';
    default: return 'badge-muted';
  }
}

/**
 * [statsCreateCell] textContent のみで安全なテーブルセルを生成します。
 * @param {string} label - モバイルカード表示用 data-label
 * @param {string} text - セルテキスト
 * @param {string} [extraCls] - 任意 CSS クラス
 * @returns {HTMLTableCellElement} td 要素
 */
function statsCreateCell(label, text, extraCls) {
  const td = document.createElement('td');
  td.setAttribute('data-label', label);
  if (extraCls) td.className = extraCls;
  td.textContent = text;
  return td;
}

/**
 * [statsCreateBadgeCell] ピル型バッジを含むテーブルセルを生成します。
 * @param {string} label - モバイルカード表示用 data-label
 * @param {string} text - バッジ文言
 * @param {string} badgeCls - バッジ色クラス
 * @returns {HTMLTableCellElement} td 要素
 */
function statsCreateBadgeCell(label, text, badgeCls) {
  const td = document.createElement('td');
  td.setAttribute('data-label', label);
  const span = document.createElement('span');
  span.className = `status-pill ${badgeCls}`;
  span.textContent = text;
  td.appendChild(span);
  return td;
}

/**
 * [statsAppendEmptyRow] データ 0 件時の案内行を tbody へ追加します。
 * @param {HTMLElement} tbody - 対象 tbody 要素
 * @param {number} colSpan - 列数
 * @param {string} message - 表示メッセージ
 * @returns {void} なし
 */
function statsAppendEmptyRow(tbody, colSpan, message) {
  const tr = document.createElement('tr');
  const td = document.createElement('td');
  td.colSpan = colSpan;
  td.className = 'muted';
  td.textContent = message;
  tr.appendChild(td);
  tbody.appendChild(tr);
}

/**
 * [updateStatsGroupOptions] API 応答のグループ一覧でドロップダウン候補を更新します。
 * @param {string[]} groups - 利用可能なグループ名一覧
 * @returns {void} なし
 */
function updateStatsGroupOptions(groups) {
  const sel = document.getElementById('stats-filter-group');
  if (!sel) return;
  const current = sel.value || 'ALL';
  sel.replaceChildren();
  const allOpt = document.createElement('option');
  allOpt.value = 'ALL';
  allOpt.textContent = 'すべてのグループ';
  sel.appendChild(allOpt);
  for (const g of groups || []) {
    const opt = document.createElement('option');
    opt.value = g;
    opt.textContent = g;
    sel.appendChild(opt);
  }
  sel.value = Array.from(sel.options).some(o => o.value === current) ? current : 'ALL';
}

/**
 * [loadStatsScreen] 現在のタブ・期間・フィルタ条件に応じて統計 API を呼び出し画面を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadStatsScreen() {
  if (!isAuthenticated || !isServerConnected || statsBusy) return;
  ensureStatsDefaultDates();
  const fromVal = document.getElementById('stats-from-date')?.value || '';
  const toVal = document.getElementById('stats-to-date')?.value || '';
  if (fromVal && toVal && fromVal > toVal) {
    setStatsMessage('開始日は終了日以前を指定してください。', true);
    return;
  }

  statsBusy = true;
  const reloadBtn = document.getElementById('btn-stats-reload');
  if (reloadBtn) reloadBtn.disabled = true;

  try {
    setStatsMessage('');
    const params = buildStatsQueryParams();
    const tzBadge = document.getElementById('stats-tz-badge');

    if (statsActiveTab === 'transfers') {
      const r = await api(`/api/v1/stats/transfers?${params.toString()}`);
      if (!r || !r.ok || !r.data) {
        setStatsMessage(extractApiErrorList(r).join(' / ') || '転送統計の取得に失敗しました。', true);
        return;
      }
      const d = r.data;
      if (tzBadge) tzBadge.textContent = `表示タイムゾーン: ${d.displayTimeZone} / 集計: ${d.generatedAtDisplay}`;
      updateStatsGroupOptions(d.availableGroups || []);
      const s = d.summary || {};
      const setTxt = (id, t) => { const el = document.getElementById(id); if (el) el.textContent = t; };
      setTxt('stats-tr-dl', formatBytes(s.totalDownloadBytes || 0));
      setTxt('stats-tr-ul', formatBytes(s.totalUploadBytes || 0));
      setTxt('stats-tr-count', `${Number(s.totalTransferCount || 0).toLocaleString()} 件`);
      setTxt('stats-tr-err', `${Number(s.totalErrorCount || 0).toLocaleString()} 件`);
      setTxt('stats-tr-users', `${Number(s.uniqueUsers || 0).toLocaleString()} 名`);

      const tbody = document.getElementById('stats-transfers-tbody');
      if (tbody) {
        tbody.replaceChildren();
        const items = Array.isArray(d.items) ? d.items : [];
        if (items.length === 0) {
          statsAppendEmptyRow(tbody, 8, '指定された期間・条件に一致する転送統計はありません。');
        } else {
          for (const row of items) {
            const tr = document.createElement('tr');
            tr.appendChild(statsCreateCell('期間', row.period, 'mono-cell'));
            tr.appendChild(statsCreateCell('ユーザー名', row.username));
            tr.appendChild(statsCreateCell('グループ', row.groupName || '-'));
            tr.appendChild(statsCreateBadgeCell('プロトコル', row.protocol || 'FTPS', 'badge-muted'));
            tr.appendChild(statsCreateCell('ダウンロード', formatBytes(row.downloadBytes || 0)));
            tr.appendChild(statsCreateCell('アップロード', formatBytes(row.uploadBytes || 0)));
            tr.appendChild(statsCreateCell('転送回数', Number(row.transferCount || 0).toLocaleString()));
            tr.appendChild(statsCreateBadgeCell(
              'エラー/中断',
              Number(row.errorCount || 0).toLocaleString(),
              Number(row.errorCount || 0) > 0 ? 'badge-danger' : 'badge-success'
            ));
            tbody.appendChild(tr);
          }
        }
      }
      return;
    }

    const r = await api(`/api/v1/stats/logs?${params.toString()}`);
    if (!r || !r.ok || !r.data) {
      setStatsMessage(extractApiErrorList(r).join(' / ') || 'ログ統計の取得に失敗しました。', true);
      return;
    }
    const d = r.data;
    if (tzBadge) tzBadge.textContent = `表示タイムゾーン: ${d.displayTimeZone} / 集計: ${d.generatedAtDisplay}`;
    const setTxt = (id, t) => { const el = document.getElementById(id); if (el) el.textContent = t; };

    if (statsActiveTab === 'access') {
      const a = d.accessSummary || {};
      setTxt('stats-acc-ok', `${Number(a.loginSuccessCount || 0).toLocaleString()} 件`);
      setTxt('stats-acc-fail', `${Number(a.loginFailureCount || 0).toLocaleString()} 件`);
      setTxt('stats-acc-block', `${Number(a.ipBlockCount || 0).toLocaleString()} 件`);
      setTxt('stats-acc-acl', `${Number(a.aclDeniedCount || 0).toLocaleString()} 件`);

      const tbody = document.getElementById('stats-access-tbody');
      if (tbody) {
        tbody.replaceChildren();
        const items = Array.isArray(d.accessItems) ? d.accessItems : [];
        if (items.length === 0) {
          statsAppendEmptyRow(tbody, 6, '指定された期間・条件に一致するアクセスログ統計はありません。');
        } else {
          for (const row of items) {
            const evMeta = formatAccessEventLabel(row.eventType);
            const tr = document.createElement('tr');
            tr.appendChild(statsCreateCell('期間', row.period, 'mono-cell'));
            tr.appendChild(statsCreateBadgeCell('イベント種別', evMeta.label, evMeta.cls));
            tr.appendChild(statsCreateCell('接続元 IP / パス', row.target || '-', 'mono-wrap-cell'));
            tr.appendChild(statsCreateCell('コンポーネント', row.component || '-'));
            tr.appendChild(statsCreateCell('件数', Number(row.eventCount || 0).toLocaleString()));
            tr.appendChild(statsCreateCell('エラー件数', Number(row.errorCount || 0).toLocaleString()));
            tbody.appendChild(tr);
          }
        }
      }
    } else {
      const sys = d.systemSummary || {};
      setTxt('stats-sys-info', `${Number((sys.infoCount || 0) + (sys.noticeCount || 0)).toLocaleString()} 件`);
      setTxt('stats-sys-warn', `${Number(sys.warnCount || 0).toLocaleString()} 件`);
      setTxt('stats-sys-err', `${Number((sys.errorCount || 0) + (sys.fatalCount || 0)).toLocaleString()} 件`);
      setTxt('stats-sys-total', `${Number(sys.totalEvents || 0).toLocaleString()} 件`);

      const tbody = document.getElementById('stats-system-tbody');
      if (tbody) {
        tbody.replaceChildren();
        const items = Array.isArray(d.systemItems) ? d.systemItems : [];
        if (items.length === 0) {
          statsAppendEmptyRow(tbody, 5, '指定された期間・条件に一致するシステムログ統計はありません。');
        } else {
          for (const row of items) {
            const tr = document.createElement('tr');
            tr.appendChild(statsCreateCell('期間', row.period, 'mono-cell'));
            tr.appendChild(statsCreateBadgeCell('レベル', row.level || 'INFO', formatLogLevelBadgeClass(row.level)));
            tr.appendChild(statsCreateCell('カテゴリ', row.component || '-'));
            tr.appendChild(statsCreateCell('件数', Number(row.eventCount || 0).toLocaleString()));
            tr.appendChild(statsCreateCell('警告/エラー件数', Number(row.errorCount || 0).toLocaleString()));
            tbody.appendChild(tr);
          }
        }
      }
    }
  } finally {
    statsBusy = false;
    if (reloadBtn) reloadBtn.disabled = false;
  }
}

/**
 * [exportStatsFile] 現在の統計タブ・期間・フィルタ条件のまま CSV (UTF-8 BOM 付) または JSON をダウンロードします。
 * @param {string} format - 'csv' | 'json'
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function exportStatsFile(format) {
  if (!isAuthenticated || !isServerConnected) return;
  const fromVal = document.getElementById('stats-from-date')?.value || '';
  const toVal = document.getElementById('stats-to-date')?.value || '';
  if (fromVal && toVal && fromVal > toVal) {
    setStatsMessage('開始日は終了日以前を指定してください。', true);
    return;
  }

  const params = buildStatsQueryParams();
  params.set('format', format);
  params.set('tab', statsActiveTab);

  const btn = document.getElementById(format === 'csv' ? 'btn-stats-export-csv' : 'btn-stats-export-json');
  if (btn) btn.disabled = true;
  try {
    const headers = { 'X-Requested-With': 'JinraiFTPD' };
    if (accessToken) headers['Authorization'] = `Bearer ${accessToken}`;
    const resp = await fetch(`/api/v1/stats/export?${params.toString()}`, {
      method: 'GET',
      credentials: 'same-origin',
      headers
    });
    if (resp.status === 401) {
      handleSessionExpired('セッションがタイムアウトしました。再度ログインしてください。');
      return;
    }
    if (!resp.ok) {
      const txt = await resp.text();
      let data = null;
      try { data = txt ? JSON.parse(txt) : null; } catch { data = txt; }
      setStatsMessage(extractApiErrorList({ status: resp.status, statusText: resp.statusText, data }).join(' / ') || 'エクスポートに失敗しました。', true);
      return;
    }

    const blob = await resp.blob();
    const disp = resp.headers.get('content-disposition') || '';
    const match = disp.match(/filename\*?=(?:UTF-8'')?"?([^";]+)"?/i);
    const fileName = match ? decodeURIComponent(match[1]) : `jinraiftpd-stats-${statsActiveTab}.${format}`;
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);
    setStatsMessage(`統計データ (${fileName}) を ${format.toUpperCase()} 形式で出力しました。`);
  } catch (err) {
    setStatsMessage(err?.message || '統計データのエクスポート中に通信エラーが発生しました。', true);
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [loadTodayStatsSummary] ダッシュボード「本日の統計サマリー」ウィジェットの値を GET /api/v1/stats/today から取得して更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadTodayStatsSummary() {
  if (!isAuthenticated || !isServerConnected) return;
  const r = await api('/api/v1/stats/today');
  if (!r || !r.ok || !r.data) return;
  const d = r.data;
  const setTxt = (id, t) => { const el = document.getElementById(id); if (el) el.textContent = t; };
  setTxt('today-stats-date', `${d.dateDisplay} (${d.displayTimeZone})`);
  setTxt('today-stats-transfer-bytes', `${formatBytes(d.downloadBytes || 0)} / ${formatBytes(d.uploadBytes || 0)}`);
  setTxt('today-stats-transfer-count', `完了 ${Number(d.transferCount || 0).toLocaleString()} 件 / エラー ${Number(d.transferErrorCount || 0).toLocaleString()} 件`);
  setTxt('today-stats-login', `${Number(d.loginSuccessCount || 0).toLocaleString()} / ${Number(d.loginFailureCount || 0).toLocaleString()}`);
  setTxt('today-stats-ipblock', `${Number(d.ipBlockCount || 0).toLocaleString()} 件`);
  setTxt('today-stats-warnerr', `${Number(d.warnErrorLogCount || 0).toLocaleString()} 件`);
}

document.addEventListener('DOMContentLoaded', () => {
  document.getElementById('nav-btn-scr048')?.addEventListener('click', () => openStatsScreen('transfers', false));
  document.getElementById('btn-dash-goto-stats')?.addEventListener('click', () => openStatsScreen('transfers', true));

  document.querySelectorAll('[data-dash-stats-tab]').forEach(el => {
    el.addEventListener('click', () => openStatsScreen(el.dataset.dashStatsTab || 'transfers', true));
  });

  document.querySelectorAll('.stats-tab-btn').forEach(btn => {
    btn.addEventListener('click', () => switchStatsTab(btn.dataset.statsTab || 'transfers', true));
  });

  document.getElementById('btn-stats-reload')?.addEventListener('click', () => { void loadStatsScreen(); });
  document.getElementById('btn-stats-range-1')?.addEventListener('click', () => setStatsQuickRange(1));
  document.getElementById('btn-stats-range-7')?.addEventListener('click', () => setStatsQuickRange(7));
  document.getElementById('btn-stats-range-30')?.addEventListener('click', () => setStatsQuickRange(30));
  document.getElementById('stats-granularity')?.addEventListener('change', () => { void loadStatsScreen(); });
  document.getElementById('stats-filter-group')?.addEventListener('change', () => { void loadStatsScreen(); });
  document.getElementById('stats-filter-protocol')?.addEventListener('change', () => { void loadStatsScreen(); });
  document.getElementById('stats-filter-level')?.addEventListener('change', () => { void loadStatsScreen(); });
  document.getElementById('btn-stats-export-csv')?.addEventListener('click', () => { void exportStatsFile('csv'); });
  document.getElementById('btn-stats-export-json')?.addEventListener('click', () => { void exportStatsFile('json'); });
});

