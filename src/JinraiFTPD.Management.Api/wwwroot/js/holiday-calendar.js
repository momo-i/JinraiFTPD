/**
 * @file holiday-calendar.js
 * @description サーバー設定 (SCR-040) セクション 12「祝日カレンダー設定」のサマリー表示・内閣府 CSV 取り込み/取得/クリア・カスタム休日/除外日編集・年間プレビュー UI
 * @author momo-i
 * @created 2026-12-29
 * @updated 2026-12-29
 */

const HC_MAX_CSV_BYTES = 512 * 1024;
const HC_MAX_ENTRIES = 500;
const HC_MAX_RANGE_DAYS = 90;
const HC_MIN_YEAR = 1980;
const HC_MAX_YEAR = 2099;
const HC_DATE_RE = /^\d{4}-\d{2}-\d{2}$/;
const HC_WEEKDAY_LABELS = ['日', '月', '火', '水', '木', '金', '土'];

let hcSummary = null;
let hcCustomHolidays = [];
let hcExcludedDates = [];
let hcBusy = false;
let hcClearConfirmOpen = false;
let hcLastPreviewYear = new Date().getFullYear();

/**
 * [hcEl] 指定タグ・クラス名・テキストで安全に DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} [className=''] - 付与するクラス名
 * @param {string} [text=''] - 設定する textContent
 * @returns {HTMLElement} 生成された要素
 */
function hcEl(tag, className = '', text = '') {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text !== '') el.textContent = text;
  return el;
}

/**
 * [hcClearChildren] 指定要素の子ノードをすべて削除します。
 * @param {HTMLElement|null} el - クリア対象要素
 * @returns {void} なし
 */
function hcClearChildren(el) {
  if (!el) return;
  while (el.firstChild) el.removeChild(el.firstChild);
}

/**
 * [hcIsSuperAdmin] 現在のログインユーザーが最高管理者 (SuperAdmin) かどうかを判定します。
 * @returns {boolean} SuperAdmin の場合は true
 */
function hcIsSuperAdmin() {
  return typeof currentRole === 'string' && currentRole === 'SuperAdmin';
}

/**
 * [hcClearMessages] セクション 12 のエラー・完了メッセージ表示をクリアします。
 * @returns {void} なし
 */
function hcClearMessages() {
  const errEl = document.getElementById('hc-error-box');
  if (errEl) {
    errEl.textContent = '';
    errEl.classList.add('hidden');
  }
  const okEl = document.getElementById('hc-feedback-box');
  if (okEl) {
    okEl.textContent = '';
    okEl.classList.add('hidden');
  }
}

/**
 * [hcShowMessage] セクション 12 のエラーまたは完了メッセージを textContent のみで表示します。
 * @param {string} msg - 表示するメッセージ文字列
 * @param {boolean} isError - エラー表示時は true
 * @returns {void} なし
 */
function hcShowMessage(msg, isError) {
  hcClearMessages();
  const text = String(msg || '').trim();
  if (!text) return;
  const target = document.getElementById(isError ? 'hc-error-box' : 'hc-feedback-box');
  if (target) {
    target.textContent = text;
    target.classList.remove('hidden');
  }
}

/**
 * [hcSetClearConfirmVisible] 取り込み済み CSV クリアのインライン確認ボックス表示状態を切り替えます。
 * @param {boolean} visible - 表示する場合は true
 * @returns {void} なし
 */
function hcSetClearConfirmVisible(visible) {
  hcClearConfirmOpen = !!visible;
  const box = document.getElementById('hc-clear-csv-confirm');
  if (box) box.classList.toggle('hidden', !hcClearConfirmOpen);
}

/**
 * [hcUpdateControlStates] ロールおよび通信状態に応じてセクション 12 の変更系コントロール活性状態を一括更新します。
 * @returns {void} なし
 * @note 閲覧専用ロール (Operator / Auditor) では変更系操作を無効化し案内を表示します
 */
function hcUpdateControlStates() {
  const isAdmin = hcIsSuperAdmin();
  const canEdit = isAdmin && !hcBusy;
  const hasCsv = !!(hcSummary && hcSummary.hasOfficialCsv);

  const readonlyNotice = document.getElementById('hc-readonly-notice');
  if (readonlyNotice) readonlyNotice.classList.toggle('hidden', isAdmin);

  const editIds = [
    'hc-csv-file',
    'btn-hc-upload-csv',
    'btn-hc-fetch-cao',
    'hc-custom-date',
    'hc-custom-end-date',
    'hc-custom-name',
    'btn-hc-add-custom',
    'hc-excluded-date',
    'hc-excluded-end-date',
    'hc-excluded-note',
    'btn-hc-add-excluded',
    'btn-hc-save-custom',
    'btn-hc-clear-csv-confirm',
    'btn-hc-clear-csv-cancel'
  ];
  editIds.forEach(id => {
    const el = document.getElementById(id);
    if (el) el.disabled = !canEdit;
  });

  const clearBtn = document.getElementById('btn-hc-clear-csv');
  if (clearBtn) clearBtn.disabled = !canEdit || !hasCsv;

  const refreshBtn = document.getElementById('btn-hc-refresh-preview');
  if (refreshBtn) refreshBtn.disabled = hcBusy;

  if (!isAdmin && hcClearConfirmOpen) {
    hcSetClearConfirmVisible(false);
  }
}

/**
 * [hcFormatDateTime] ISO 日時文字列を共通フォーマッタまたはローカル文字列へ整形します。
 * @param {string|null|undefined} isoStr - UTC ISO 日時文字列
 * @returns {string} 表示用日時文字列
 */
function hcFormatDateTime(isoStr) {
  if (!isoStr) return '-';
  if (typeof formatDateTimeYmdHm === 'function') {
    return formatDateTimeYmdHm(isoStr);
  }
  const d = new Date(isoStr);
  return Number.isNaN(d.getTime()) ? String(isoStr) : d.toLocaleString('ja-JP');
}

/**
 * [hcFormatWeekdayJa] YYYY-MM-DD 形式の日付文字列から日本の曜日 1 文字を算出します。
 * @param {string} isoDate - YYYY-MM-DD 形式の日付文字列
 * @returns {string} 曜日 1 文字 (不正時は '-')
 */
function hcFormatWeekdayJa(isoDate) {
  if (!HC_DATE_RE.test(String(isoDate || ''))) return '-';
  const parts = String(isoDate).split('-').map(Number);
  const dt = new Date(parts[0], parts[1] - 1, parts[2]);
  if (Number.isNaN(dt.getTime())) return '-';
  return HC_WEEKDAY_LABELS[dt.getDay()] || '-';
}

/**
 * [hcGetSourceBadgeMeta] 祝日の適用元列挙値を表示ラベルと CSS クラスへ変換します。
 * @param {string} source - API が返す source 値
 * @returns {{label: string, cls: string}} バッジ表示情報
 */
function hcGetSourceBadgeMeta(source) {
  switch (String(source || '')) {
    case 'OfficialCsv':
      return { label: '内閣府CSV', cls: 'hc-source-badge hc-source-official' };
    case 'Custom':
      return { label: 'カスタム', cls: 'hc-source-badge hc-source-custom' };
    case 'Excluded':
      return { label: '除外', cls: 'hc-source-badge hc-source-excluded' };
    default:
      return { label: '自動計算', cls: 'hc-source-badge hc-source-auto' };
  }
}

/**
 * [hcNormalizeCustomEntries] カスタム休日配列をソート済み内部配列へ正規化します。
 * @param {Array<object>|null|undefined} items - API またはローカルのカスタム休日配列
 * @returns {Array<{date: string, name: string}>} 正規化済み配列
 */
function hcNormalizeCustomEntries(items) {
  if (!Array.isArray(items)) return [];
  return items
    .filter(x => x && HC_DATE_RE.test(String(x.date || '').trim()))
    .map(x => ({ date: String(x.date).trim(), name: String(x.name || '').trim() }))
    .sort((a, b) => a.date.localeCompare(b.date));
}

/**
 * [hcNormalizeExcludedEntries] 祝日除外日配列をソート済み内部配列へ正規化します。
 * @param {Array<object>|null|undefined} items - API またはローカルの祝日除外日配列
 * @returns {Array<{date: string, note: string}>} 正規化済み配列
 */
function hcNormalizeExcludedEntries(items) {
  if (!Array.isArray(items)) return [];
  return items
    .filter(x => x && HC_DATE_RE.test(String(x.date || '').trim()))
    .map(x => ({ date: String(x.date).trim(), note: String(x.note || '').trim() }))
    .sort((a, b) => a.date.localeCompare(b.date));
}

/**
 * [hcRenderSummary] 祝日カレンダー稼働状態サマリー欄を更新します。
 * @param {object|null} summary - HolidayCalendarSummaryDto
 * @returns {void} なし
 */
function hcRenderSummary(summary) {
  hcSummary = summary || null;
  const statusEl = document.getElementById('hc-summary-csv-status');
  const rangeEl = document.getElementById('hc-summary-csv-range');
  const updatedEl = document.getElementById('hc-summary-csv-updated');
  const countsEl = document.getElementById('hc-summary-counts');

  if (summary && summary.hasOfficialCsv) {
    if (statusEl) {
      statusEl.textContent = '取り込み済み';
      statusEl.className = 'hc-summary-val hc-status-ok';
    }
    const minY = summary.officialCsvMinYear ?? '-';
    const maxY = summary.officialCsvMaxYear ?? '-';
    const cnt = Number(summary.officialCsvCount || 0);
    if (rangeEl) rangeEl.textContent = `${minY} 〜 ${maxY} 年 (${cnt} 件)`;
    if (updatedEl) updatedEl.textContent = hcFormatDateTime(summary.officialCsvImportedAtUtc);
  } else {
    if (statusEl) {
      statusEl.textContent = '未取り込み (オフライン自動計算を使用中)';
      statusEl.className = 'hc-summary-val hc-status-muted';
    }
    if (rangeEl) rangeEl.textContent = '-';
    if (updatedEl) updatedEl.textContent = '-';
  }

  const customCount = hcCustomHolidays.length;
  const excludedCount = hcExcludedDates.length;
  if (countsEl) {
    countsEl.textContent = `カスタム休日: ${customCount} 件 / 祝日除外日: ${excludedCount} 件`;
  }
  hcUpdateControlStates();
}

/**
 * [hcRenderCustomList] カスタム休日一覧を textContent のみで再描画します。
 * @returns {void} なし
 */
function hcRenderCustomList() {
  const wrap = document.getElementById('hc-custom-list');
  if (!wrap) return;
  hcClearChildren(wrap);
  if (hcCustomHolidays.length === 0) {
    wrap.appendChild(hcEl('div', 'muted hc-empty-row', 'カスタム休日は未登録です。'));
    return;
  }
  const canEdit = hcIsSuperAdmin() && !hcBusy;
  hcCustomHolidays.forEach((entry, idx) => {
    const row = hcEl('div', 'hc-entry-row');
    row.appendChild(hcEl('code', 'hc-entry-date', entry.date));
    row.appendChild(hcEl('span', 'hc-entry-text', entry.name));
    const delBtn = hcEl('button', 'small hc-entry-del-btn', '削除');
    delBtn.type = 'button';
    delBtn.disabled = !canEdit;
    delBtn.addEventListener('click', () => {
      if (!hcIsSuperAdmin() || hcBusy) return;
      hcCustomHolidays.splice(idx, 1);
      hcRenderCustomList();
      hcUpdateCountsSummary();
    });
    row.appendChild(delBtn);
    wrap.appendChild(row);
  });
}

/**
 * [hcUpdateCountsSummary] カスタム休日・祝日除外日の件数サマリー表示を更新します。
 * @returns {void} なし
 */
function hcUpdateCountsSummary() {
  const countsEl = document.getElementById('hc-summary-counts');
  if (countsEl) {
    countsEl.textContent = `カスタム休日: ${hcCustomHolidays.length} 件 / 祝日除外日: ${hcExcludedDates.length} 件`;
  }
}

/**
 * [hcFormatIsoDate] Date オブジェクトをローカル基準の YYYY-MM-DD 文字列へ整形します。
 * @param {Date} dt - 日付オブジェクト
 * @returns {string} YYYY-MM-DD 形式文字列
 */
function hcFormatIsoDate(dt) {
  const y = String(dt.getFullYear()).padStart(4, '0');
  const m = String(dt.getMonth() + 1).padStart(2, '0');
  const d = String(dt.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

/**
 * [hcGetLocalTodayIso] ローカルタイムゾーンにおける当日の YYYY-MM-DD 文字列を返します。
 * @returns {string} 当日日付文字列
 */
function hcGetLocalTodayIso() {
  return hcFormatIsoDate(new Date());
}

/**
 * [hcParseIsoDate] YYYY-MM-DD 形式の文字列を実在日付として厳密解析します。
 * @param {string} raw - 入力文字列
 * @returns {Date|null} 有効な場合はローカル午前 0 時の Date、不正時は null
 */
function hcParseIsoDate(raw) {
  const s = String(raw || '').trim();
  if (!HC_DATE_RE.test(s)) return null;
  const parts = s.split('-').map(Number);
  const dt = new Date(parts[0], parts[1] - 1, parts[2]);
  if (Number.isNaN(dt.getTime())) return null;
  if (dt.getFullYear() !== parts[0] || dt.getMonth() !== parts[1] - 1 || dt.getDate() !== parts[2]) {
    return null;
  }
  return dt;
}

/**
 * [hcApplyMinDateAttributes] 新規追加用の日付入力欄へ当日を min 属性として動的に設定します。
 * @returns {void} なし
 */
function hcApplyMinDateAttributes() {
  const todayIso = hcGetLocalTodayIso();
  ['hc-custom-date', 'hc-custom-end-date', 'hc-excluded-date', 'hc-excluded-end-date'].forEach(id => {
    const el = document.getElementById(id);
    if (el) el.min = todayIso;
  });
}

/**
 * [hcExpandDateRange] 開始日・終了日 (任意) を検証し、対象期間の日付配列 (両端含む) へ展開します。
 * @param {string} startRaw - 開始日文字列 (YYYY-MM-DD)
 * @param {string} endRaw - 終了日文字列 (任意・YYYY-MM-DD)
 * @returns {{dates: string[], error: string}} 展開結果またはエラーメッセージ
 */
function hcExpandDateRange(startRaw, endRaw) {
  const startStr = String(startRaw || '').trim();
  const endStr = String(endRaw || '').trim();
  if (!startStr) {
    return { dates: [], error: '開始日を指定してください。' };
  }
  const startDt = hcParseIsoDate(startStr);
  if (!startDt) {
    return { dates: [], error: '開始日は YYYY-MM-DD 形式で指定してください。' };
  }

  let endDt = startDt;
  if (endStr) {
    const parsedEnd = hcParseIsoDate(endStr);
    if (!parsedEnd) {
      return { dates: [], error: '終了日は YYYY-MM-DD 形式で指定してください。' };
    }
    endDt = parsedEnd;
  }

  if (endDt < startDt) {
    return { dates: [], error: '終了日は開始日以降の日付を指定してください。' };
  }

  const now = new Date();
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  if (startDt < today || endDt < today) {
    return { dates: [], error: '過去の日付は新規追加できません。当日以降の日付を指定してください。' };
  }

  const diffDays = Math.round((endDt.getTime() - startDt.getTime()) / 86400000) + 1;
  if (diffDays > HC_MAX_RANGE_DAYS) {
    return { dates: [], error: `1 回の範囲指定は最大 ${HC_MAX_RANGE_DAYS} 日間までです。` };
  }

  const dates = [];
  const cur = new Date(startDt.getFullYear(), startDt.getMonth(), startDt.getDate());
  while (cur <= endDt) {
    dates.push(hcFormatIsoDate(cur));
    cur.setDate(cur.getDate() + 1);
  }
  return { dates, error: '' };
}

/**
 * [hcRenderExcludedList] 祝日除外日一覧を textContent のみで再描画します。
 * @returns {void} なし
 */
function hcRenderExcludedList() {
  const wrap = document.getElementById('hc-excluded-list');
  if (!wrap) return;
  hcClearChildren(wrap);
  if (hcExcludedDates.length === 0) {
    wrap.appendChild(hcEl('div', 'muted hc-empty-row', '祝日除外日は未登録です。'));
    return;
  }
  const canEdit = hcIsSuperAdmin() && !hcBusy;
  hcExcludedDates.forEach((entry, idx) => {
    const row = hcEl('div', 'hc-entry-row');
    row.appendChild(hcEl('code', 'hc-entry-date', entry.date));
    row.appendChild(hcEl('span', 'hc-entry-text', entry.note || '(メモなし)'));
    const delBtn = hcEl('button', 'small hc-entry-del-btn', '削除');
    delBtn.type = 'button';
    delBtn.disabled = !canEdit;
    delBtn.addEventListener('click', () => {
      if (!hcIsSuperAdmin() || hcBusy) return;
      hcExcludedDates.splice(idx, 1);
      hcRenderExcludedList();
      hcUpdateCountsSummary();
    });
    row.appendChild(delBtn);
    wrap.appendChild(row);
  });
}

/**
 * [hcRenderPreview] 年間祝日プレビューテーブルを textContent のみで描画します。
 * @param {Array<object>} items - HolidayCalendarPreviewItemDto 配列
 * @returns {void} なし
 */
function hcRenderPreview(items) {
  const tbody = document.getElementById('hc-preview-tbody');
  if (!tbody) return;
  hcClearChildren(tbody);
  if (!Array.isArray(items) || items.length === 0) {
    const tr = hcEl('tr');
    const td = hcEl('td', 'muted', '該当する祝日データはありません。');
    td.colSpan = 4;
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  items.forEach(item => {
    const tr = hcEl('tr');
    const dateStr = String(item.date || '');
    const tdDate = hcEl('td', 'hc-mono', dateStr);
    tdDate.setAttribute('data-label', '日付');

    const tdDay = hcEl('td', '', hcFormatWeekdayJa(dateStr));
    tdDay.setAttribute('data-label', '曜日');

    const tdName = hcEl('td', '', String(item.name || '-'));
    tdName.setAttribute('data-label', '名称');

    const meta = hcGetSourceBadgeMeta(item.source);
    const tdSrc = hcEl('td');
    tdSrc.setAttribute('data-label', '適用元');
    tdSrc.appendChild(hcEl('span', meta.cls, meta.label));

    tr.appendChild(tdDate);
    tr.appendChild(tdDay);
    tr.appendChild(tdName);
    tr.appendChild(tdSrc);
    tbody.appendChild(tr);
  });
}

/**
 * [hcApplySummaryPayload] API 応答のサマリー DTO を状態と DOM 全体へ反映します。
 * @param {object} summary - HolidayCalendarSummaryDto
 * @returns {void} なし
 */
function hcApplySummaryPayload(summary) {
  hcCustomHolidays = hcNormalizeCustomEntries(summary?.customHolidays);
  hcExcludedDates = hcNormalizeExcludedEntries(summary?.excludedDates);
  hcRenderSummary(summary);
  hcRenderCustomList();
  hcRenderExcludedList();
}

/**
 * [hcReadPreviewYearInput] プレビュー対象年入力値を検証して返します。
 * @returns {number|null} 1980〜2099 の整数。範囲外の場合は null
 */
function hcReadPreviewYearInput() {
  const input = document.getElementById('hc-preview-year');
  const raw = input ? Number(input.value) : hcLastPreviewYear;
  if (!Number.isInteger(raw) || raw < HC_MIN_YEAR || raw > HC_MAX_YEAR) {
    return null;
  }
  return raw;
}

/**
 * [loadHolidayCalendarPreview] 指定年の適用済み祝日一覧プレビューを取得してテーブルへ描画します。
 * @param {number} [yearOverride] - 取得対象年 (省略時は入力欄の値)
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadHolidayCalendarPreview(yearOverride) {
  const year = typeof yearOverride === 'number' ? yearOverride : hcReadPreviewYearInput();
  if (year === null || year < HC_MIN_YEAR || year > HC_MAX_YEAR) {
    hcShowMessage(`対象年は ${HC_MIN_YEAR} 〜 ${HC_MAX_YEAR} の範囲で入力してください。`, true);
    return;
  }
  hcLastPreviewYear = year;
  const input = document.getElementById('hc-preview-year');
  if (input) input.value = String(year);

  const r = await api(`/api/v1/settings/holiday-calendar/preview?year=${encodeURIComponent(String(year))}`);
  if (!r.ok) {
    hcShowMessage(extractApiError(r) || '祝日プレビューの取得に失敗しました。', true);
    return;
  }
  hcRenderPreview(r.data?.items || []);
}

/**
 * [loadHolidayCalendarSection] 祝日カレンダー設定サマリーと年間プレビューを読み込みます。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadHolidayCalendarSection() {
  hcApplyMinDateAttributes();
  hcSetClearConfirmVisible(false);
  hcUpdateControlStates();
  const r = await api('/api/v1/settings/holiday-calendar');
  if (!r.ok) {
    hcShowMessage(extractApiError(r) || '祝日カレンダー設定の取得に失敗しました。', true);
    return;
  }
  hcApplySummaryPayload(r.data);
  await loadHolidayCalendarPreview(hcLastPreviewYear);
}

/**
 * [hcArrayBufferToBase64] ArrayBuffer をチャンク単位で Base64 文字列へ安全に変換します。
 * @param {ArrayBuffer} buffer - 変換元バイナリバッファ
 * @returns {string} Base64 エンコード済み文字列
 */
function hcArrayBufferToBase64(buffer) {
  const bytes = new Uint8Array(buffer);
  const chunkSize = 0x8000;
  let binary = '';
  for (let i = 0; i < bytes.length; i += chunkSize) {
    const slice = bytes.subarray(i, i + chunkSize);
    binary += String.fromCharCode.apply(null, slice);
  }
  return btoa(binary);
}

/**
 * [hcUploadCsvFile] 選択された syukujitsu.csv ファイルをサイズ検証のうえ API へアップロードします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function hcUploadCsvFile() {
  if (!hcIsSuperAdmin() || hcBusy) return;
  const fileInput = document.getElementById('hc-csv-file');
  const file = fileInput && fileInput.files && fileInput.files.length > 0 ? fileInput.files[0] : null;
  if (!file) {
    hcShowMessage('アップロードする CSV ファイルを選択してください。', true);
    return;
  }
  if (file.size > HC_MAX_CSV_BYTES) {
    hcShowMessage(`CSV ファイルサイズが上限 (${HC_MAX_CSV_BYTES / 1024} KB) を超えています。`, true);
    return;
  }

  hcBusy = true;
  hcClearMessages();
  hcUpdateControlStates();
  try {
    const buf = await file.arrayBuffer();
    const csvBase64 = hcArrayBufferToBase64(buf);
    const r = await api('/api/v1/settings/holiday-calendar/import-csv', 'POST', {
      csvBase64,
      sourceLabel: `upload:${file.name}`
    });
    if (!r.ok) {
      hcShowMessage(extractApiError(r) || 'CSV ファイルの取り込みに失敗しました。', true);
      return;
    }
    if (fileInput) fileInput.value = '';
    if (r.data && r.data.summary) hcApplySummaryPayload(r.data.summary);
    await loadHolidayCalendarPreview(hcLastPreviewYear);
    hcShowMessage(r.data?.message || '内閣府 CSV を取り込みました。', false);
  } finally {
    hcBusy = false;
    hcUpdateControlStates();
    hcRenderCustomList();
    hcRenderExcludedList();
  }
}

/**
 * [hcFetchCabinetOfficeCsv] 手動操作で内閣府公式サイトから最新 syukujitsu.csv を取得・反映します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function hcFetchCabinetOfficeCsv() {
  if (!hcIsSuperAdmin() || hcBusy) return;
  hcBusy = true;
  hcClearMessages();
  hcUpdateControlStates();
  try {
    const r = await api('/api/v1/settings/holiday-calendar/fetch-cao', 'POST', null, {
      timeoutMs: 25000,
      suppressDisconnectOnTimeout: true
    });
    if (!r.ok) {
      hcShowMessage(extractApiError(r) || '内閣府 CSV の取得に失敗しました。', true);
      return;
    }
    if (r.data && r.data.summary) hcApplySummaryPayload(r.data.summary);
    await loadHolidayCalendarPreview(hcLastPreviewYear);
    hcShowMessage(r.data?.message || '内閣府から最新 CSV を取得して取り込みました。', false);
  } finally {
    hcBusy = false;
    hcUpdateControlStates();
    hcRenderCustomList();
    hcRenderExcludedList();
  }
}

/**
 * [hcConfirmClearCsv] 取り込み済み内閣府 CSV を削除し、オフライン自動計算ベースへ戻します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function hcConfirmClearCsv() {
  if (!hcIsSuperAdmin() || hcBusy) return;
  hcBusy = true;
  hcClearMessages();
  hcSetClearConfirmVisible(false);
  hcUpdateControlStates();
  try {
    const r = await api('/api/v1/settings/holiday-calendar/csv', 'DELETE');
    if (!r.ok) {
      hcShowMessage(extractApiError(r) || '取り込み済み CSV のクリアに失敗しました。', true);
      return;
    }
    hcApplySummaryPayload(r.data);
    await loadHolidayCalendarPreview(hcLastPreviewYear);
    hcShowMessage('取り込み済みの内閣府 CSV をクリアしました。', false);
  } finally {
    hcBusy = false;
    hcUpdateControlStates();
    hcRenderCustomList();
    hcRenderExcludedList();
  }
}

/**
 * [hcAddCustomHoliday] カスタム休日エントリを範囲指定・過去日付・重複検証のうえローカル一覧へ追加します。
 * @returns {void} なし
 */
function hcAddCustomHoliday() {
  if (!hcIsSuperAdmin() || hcBusy) return;
  const dateEl = document.getElementById('hc-custom-date');
  const endDateEl = document.getElementById('hc-custom-end-date');
  const nameEl = document.getElementById('hc-custom-name');
  const range = hcExpandDateRange(dateEl ? dateEl.value : '', endDateEl ? endDateEl.value : '');
  if (range.error) {
    hcShowMessage(range.error, true);
    return;
  }
  const name = nameEl ? nameEl.value.trim() : '';
  if (!name) {
    hcShowMessage('カスタム休日の名称を入力してください。', true);
    return;
  }

  const existingSet = new Set(hcCustomHolidays.map(x => x.date));
  const newDates = range.dates.filter(d => !existingSet.has(d));
  const skippedCount = range.dates.length - newDates.length;
  if (newDates.length === 0) {
    hcShowMessage('指定した日付はすべて既にカスタム休日へ登録されています。', true);
    return;
  }
  if (hcCustomHolidays.length + newDates.length > HC_MAX_ENTRIES) {
    hcShowMessage(`カスタム休日は最大 ${HC_MAX_ENTRIES} 件まで登録できます。`, true);
    return;
  }

  hcClearMessages();
  newDates.forEach(date => hcCustomHolidays.push({ date, name }));
  hcCustomHolidays.sort((a, b) => a.date.localeCompare(b.date));
  if (dateEl) dateEl.value = '';
  if (endDateEl) endDateEl.value = '';
  if (nameEl) nameEl.value = '';
  hcRenderCustomList();
  hcUpdateCountsSummary();
  if (skippedCount > 0) {
    hcShowMessage(`${newDates.length} 件を追加しました。重複する ${skippedCount} 件はスキップしました。`, false);
  } else if (newDates.length > 1) {
    hcShowMessage(`${newDates.length} 件を追加しました。`, false);
  }
}

/**
 * [hcAddExcludedDate] 祝日除外日エントリを範囲指定・過去日付・重複検証のうえローカル一覧へ追加します。
 * @returns {void} なし
 */
function hcAddExcludedDate() {
  if (!hcIsSuperAdmin() || hcBusy) return;
  const dateEl = document.getElementById('hc-excluded-date');
  const endDateEl = document.getElementById('hc-excluded-end-date');
  const noteEl = document.getElementById('hc-excluded-note');
  const range = hcExpandDateRange(dateEl ? dateEl.value : '', endDateEl ? endDateEl.value : '');
  if (range.error) {
    hcShowMessage(range.error, true);
    return;
  }
  const note = noteEl ? noteEl.value.trim() : '';

  const existingSet = new Set(hcExcludedDates.map(x => x.date));
  const newDates = range.dates.filter(d => !existingSet.has(d));
  const skippedCount = range.dates.length - newDates.length;
  if (newDates.length === 0) {
    hcShowMessage('指定した日付はすべて既に祝日除外日へ登録されています。', true);
    return;
  }
  if (hcExcludedDates.length + newDates.length > HC_MAX_ENTRIES) {
    hcShowMessage(`祝日除外日は最大 ${HC_MAX_ENTRIES} 件まで登録できます。`, true);
    return;
  }

  hcClearMessages();
  newDates.forEach(date => hcExcludedDates.push({ date, note }));
  hcExcludedDates.sort((a, b) => a.date.localeCompare(b.date));
  if (dateEl) dateEl.value = '';
  if (endDateEl) endDateEl.value = '';
  if (noteEl) noteEl.value = '';
  hcRenderExcludedList();
  hcUpdateCountsSummary();
  if (skippedCount > 0) {
    hcShowMessage(`${newDates.length} 件を追加しました。重複する ${skippedCount} 件はスキップしました。`, false);
  } else if (newDates.length > 1) {
    hcShowMessage(`${newDates.length} 件を追加しました。`, false);
  }
}

/**
 * [hcSaveCustomAndExcluded] カスタム休日および祝日除外日一覧を PUT API へ保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function hcSaveCustomAndExcluded() {
  if (!hcIsSuperAdmin() || hcBusy) return;
  hcBusy = true;
  hcClearMessages();
  hcUpdateControlStates();
  try {
    const r = await api('/api/v1/settings/holiday-calendar', 'PUT', {
      customHolidays: hcCustomHolidays,
      excludedDates: hcExcludedDates
    });
    if (!r.ok) {
      hcShowMessage(extractApiErrorList(r).join(' / ') || 'カスタム休日・除外日の保存に失敗しました。', true);
      return;
    }
    hcApplySummaryPayload(r.data);
    await loadHolidayCalendarPreview(hcLastPreviewYear);
    hcShowMessage('カスタム休日・除外日を保存しました。', false);
  } finally {
    hcBusy = false;
    hcUpdateControlStates();
    hcRenderCustomList();
    hcRenderExcludedList();
  }
}

/**
 * [initHolidayCalendarUi] セクション 12 のナビ項目および全ボタンのイベントリスナーを初期化します。
 * @returns {void} なし
 */
function initHolidayCalendarUi() {
  const yearEl = document.getElementById('hc-preview-year');
  if (yearEl && !yearEl.value) {
    yearEl.value = String(hcLastPreviewYear);
  }
  hcApplyMinDateAttributes();

  const navSec12 = document.getElementById('nav-scr040-sec-12');
  if (navSec12) {
    navSec12.addEventListener('click', () => {
      if (typeof jumpToSettingsSection === 'function') {
        jumpToSettingsSection('scr040-sec-12');
      }
    });
  }

  document.getElementById('btn-hc-upload-csv')?.addEventListener('click', () => {
    void hcUploadCsvFile();
  });
  document.getElementById('btn-hc-fetch-cao')?.addEventListener('click', () => {
    void hcFetchCabinetOfficeCsv();
  });
  document.getElementById('btn-hc-clear-csv')?.addEventListener('click', () => {
    if (!hcIsSuperAdmin() || hcBusy || !hcSummary?.hasOfficialCsv) return;
    hcClearMessages();
    hcSetClearConfirmVisible(true);
  });
  document.getElementById('btn-hc-clear-csv-cancel')?.addEventListener('click', () => {
    hcSetClearConfirmVisible(false);
  });
  document.getElementById('btn-hc-clear-csv-confirm')?.addEventListener('click', () => {
    void hcConfirmClearCsv();
  });
  document.getElementById('btn-hc-add-custom')?.addEventListener('click', hcAddCustomHoliday);
  document.getElementById('btn-hc-add-excluded')?.addEventListener('click', hcAddExcludedDate);
  document.getElementById('btn-hc-save-custom')?.addEventListener('click', () => {
    void hcSaveCustomAndExcluded();
  });
  document.getElementById('btn-hc-refresh-preview')?.addEventListener('click', () => {
    hcClearMessages();
    void loadHolidayCalendarPreview();
  });

  hcUpdateControlStates();
}

document.addEventListener('DOMContentLoaded', initHolidayCalendarUi);

