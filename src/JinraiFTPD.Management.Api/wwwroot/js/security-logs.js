/**
 * @file security-logs.js
 * @description 監査ログ閲覧/ページング/ハッシュ検証・自動 IP ブロック管理・ログファイルエクスポート/ダウンロード
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-29
 */

let cachedAudits = [];
let selectedAuditId = null;

/**
 * [classifyAuditCategory] 監査ログのアクション名から表示用カテゴリ（AUTH/SETTINGS/USER/VFS/OTHER）を判定します。
 * @param {string} action - 監査ログのアクション文字列
 * @returns {string} カテゴリ名
 */
function classifyAuditCategory(action) {
  const a = String(action || '').toUpperCase();
  if (a.includes('LOGIN') || a.includes('MFA') || a.includes('TOTP') || a.includes('PASSKEY') || a.includes('SESSION') || a.includes('BOOTSTRAP') || a.includes('LOGOUT') || a.includes('LOCK')) {
    return 'AUTH';
  }
  if (a.includes('SETTING') || a.includes('CERT') || a.includes('TLS') || a.includes('ACL_CLIENT')) {
    return 'SETTINGS';
  }
  if (a.includes('USER') || a.includes('GROUP') || a.includes('ADMIN')) {
    return 'USER';
  }
  if (a.includes('MOUNT') || a.includes('ACL') || a.includes('QUOTA') || a.includes('GC') || a.includes('VFS')) {
    return 'VFS';
  }
  return 'OTHER';
}

/**
 * [formatAuditCategoryBadgeHtml] 監査ログカテゴリの色分けバッジ HTML を返します。
 * @param {string} category - カテゴリ名
 * @returns {string} バッジ HTML 文字列
 */
function formatAuditCategoryBadgeHtml(category) {
  const palette = {
    AUTH: 'background:#1e3a8a;border:1px solid #3b82f6;color:#bfdbfe;',
    SETTINGS: 'background:#3b0764;border:1px solid #a855f7;color:#e9d5ff;',
    USER: 'background:#0f766e;border:1px solid #14b8a6;color:#ccfbf1;',
    VFS: 'background:#78350f;border:1px solid #f59e0b;color:#fef3c7;',
    OTHER: 'background:#1e293b;border:1px solid #475569;color:#cbd5e1;'
  };
  const st = palette[category] || palette.OTHER;
  return `<span style="display:inline-block;padding:2px 6px;border-radius:4px;font-size:11px;font-weight:600;${st}">${esc(category)}</span>`;
}

/**
 * [formatAuditResultBadgeHtml] 監査ログ結果文字列の成功/失敗バッジ HTML を返します。
 * @param {string} result - 結果文字列
 * @returns {string} バッジ HTML 文字列
 */
function formatAuditResultBadgeHtml(result) {
  const r = String(result || '');
  const upper = r.toUpperCase();
  const isFail = upper.includes('FAIL') || upper.includes('DENY') || upper.includes('DENIED') || upper.includes('ERROR') || upper.includes('BLOCK') || upper.includes('LOCK');
  const st = isFail
    ? 'background:#7f1d1d;border:1px solid #ef4444;color:#fecaca;'
    : 'background:#064e3b;border:1px solid #10b981;color:#a7f3d0;';
  return `<span style="display:inline-block;padding:2px 6px;border-radius:4px;font-size:11px;font-weight:600;${st}">${esc(r || 'Unknown')}</span>`;
}

/**
 * [resolveAuditActorDisplay] 監査ログの解決済み操作者表示名を取得します。
 * @param {object} item - 監査ログレコード
 * @returns {string} 表示用操作者名（未解決時は actorId または '-'）
 */
function resolveAuditActorDisplay(item) {
  if (!item) return '-';
  const displayName = String(item.actorDisplayName || '').trim();
  if (displayName) return displayName;
  const rawId = String(item.actorId || '').trim();
  return rawId || '-';
}

/**
 * [createAuditCategoryBadgeElement] 監査ログカテゴリの色分けバッジ要素を生成します。
 * @param {string} category - カテゴリ名
 * @returns {HTMLSpanElement} バッジ要素
 */
function createAuditCategoryBadgeElement(category) {
  const palette = {
    AUTH: { bg: '#1e3a8a', border: '#3b82f6', color: '#bfdbfe' },
    SETTINGS: { bg: '#3b0764', border: '#a855f7', color: '#e9d5ff' },
    USER: { bg: '#0f766e', border: '#14b8a6', color: '#ccfbf1' },
    VFS: { bg: '#78350f', border: '#f59e0b', color: '#fef3c7' },
    OTHER: { bg: '#1e293b', border: '#475569', color: '#cbd5e1' }
  };
  const st = palette[category] || palette.OTHER;
  const span = document.createElement('span');
  span.style.display = 'inline-block';
  span.style.padding = '2px 6px';
  span.style.borderRadius = '4px';
  span.style.fontSize = '11px';
  span.style.fontWeight = '600';
  span.style.background = st.bg;
  span.style.border = `1px solid ${st.border}`;
  span.style.color = st.color;
  span.textContent = String(category || 'OTHER');
  return span;
}

/**
 * [createAuditResultBadgeElement] 監査ログ結果文字列の成功/失敗バッジ要素を生成します。
 * @param {string} result - 結果文字列
 * @returns {HTMLSpanElement} バッジ要素
 */
function createAuditResultBadgeElement(result) {
  const r = String(result || '');
  const upper = r.toUpperCase();
  const isFail = upper.includes('FAIL') || upper.includes('DENY') || upper.includes('DENIED') || upper.includes('ERROR') || upper.includes('BLOCK') || upper.includes('LOCK');
  const span = document.createElement('span');
  span.style.display = 'inline-block';
  span.style.padding = '2px 6px';
  span.style.borderRadius = '4px';
  span.style.fontSize = '11px';
  span.style.fontWeight = '600';
  if (isFail) {
    span.style.background = '#7f1d1d';
    span.style.border = '1px solid #ef4444';
    span.style.color = '#fecaca';
  } else {
    span.style.background = '#064e3b';
    span.style.border = '1px solid #10b981';
    span.style.color = '#a7f3d0';
  }
  span.textContent = r || 'Unknown';
  return span;
}

/**
 * [appendAuditMetaRow] 監査ログ詳細パネルへラベルと値要素の 1 行を追加します。
 * @param {HTMLElement} container - 追加先の親要素
 * @param {string} label - 項目ラベル
 * @param {Node|string} valueNode - 値ノードまたは文字列
 * @returns {void} なし
 */
function appendAuditMetaRow(container, label, valueNode) {
  const row = document.createElement('div');
  const lblSpan = document.createElement('span');
  lblSpan.className = 'muted';
  lblSpan.textContent = `${label}:`;
  row.appendChild(lblSpan);
  row.appendChild(document.createTextNode(' '));
  if (typeof valueNode === 'string') {
    row.appendChild(document.createTextNode(valueNode));
  } else {
    row.appendChild(valueNode);
  }
  container.appendChild(row);
}

/**
 * [selectAuditRecord] 指定 ID の監査ログを選択状態にし、詳細パネルを描画します。
 * @param {string} id - 監査ログレコード GUID
 * @returns {void} なし
 */
function selectAuditRecord(id) {
  selectedAuditId = id;
  const item = cachedAudits.find(x => String(x.id) === String(id));
  const panel = document.getElementById('audit-detail-panel');
  const meta = document.getElementById('audit-detail-meta');
  if (!panel || !meta) return;
  if (!item) {
    panel.classList.add('hidden');
    return;
  }
  panel.classList.remove('hidden');
  const cat = classifyAuditCategory(item.action);
  const actorDisplay = resolveAuditActorDisplay(item);
  const rawActorId = String(item.actorId || '').trim();

  meta.replaceChildren();
  const idCode = document.createElement('code');
  idCode.textContent = item.id || '-';
  appendAuditMetaRow(meta, 'レコード ID', idCode);

  appendAuditMetaRow(meta, '発生日時', formatDisplayDateTime(item.occurredAtUtc, 'datetime-sec'));
  appendAuditMetaRow(meta, 'カテゴリ', createAuditCategoryBadgeElement(cat));
  appendAuditMetaRow(meta, '結果', createAuditResultBadgeElement(item.result));

  const actionCode = document.createElement('code');
  actionCode.textContent = item.action || '-';
  appendAuditMetaRow(meta, 'アクション', actionCode);

  const actorWrap = document.createElement('span');
  actorWrap.appendChild(document.createTextNode(`${item.actorType || '-'} / `));
  const actorStrong = document.createElement('strong');
  actorStrong.textContent = actorDisplay;
  actorWrap.appendChild(actorStrong);
  if (rawActorId && actorDisplay !== rawActorId) {
    const idNote = document.createElement('span');
    idNote.className = 'muted';
    idNote.textContent = ` (ID: ${rawActorId})`;
    actorWrap.appendChild(idNote);
  }
  appendAuditMetaRow(meta, '操作者', actorWrap);

  const ipCode = document.createElement('code');
  ipCode.textContent = item.sourceIp || '-';
  appendAuditMetaRow(meta, '接続元 IP', ipCode);

  const targetCode = document.createElement('code');
  targetCode.textContent = item.targetResource || '-';
  appendAuditMetaRow(meta, '対象リソース', targetCode);

  const prevHashCode = document.createElement('code');
  prevHashCode.style.wordBreak = 'break-all';
  prevHashCode.textContent = item.prevHash || '-';
  appendAuditMetaRow(meta, '直前ハッシュ', prevHashCode);

  const entryHashCode = document.createElement('code');
  entryHashCode.style.wordBreak = 'break-all';
  entryHashCode.textContent = item.entryHash || '-';
  appendAuditMetaRow(meta, 'エントリハッシュ', entryHashCode);

  renderAuditDetailStructured(item.detailJson);
  document.querySelectorAll('#audit-tbody tr').forEach(tr => {
    tr.classList.toggle('selected', tr.dataset.id === String(id));
  });
}

const AUDIT_DETAIL_KEY_LABELS = {
  mode: '認証方式',
  deviceName: 'デバイス名',
  kex: '鍵交換アルゴリズム',
  kexAlgorithm: '鍵交換アルゴリズム',
  reason: '理由',
  username: 'ユーザー名',
  userName: 'ユーザー名',
  role: 'ロール',
  ip: '接続元 IP',
  remoteIp: '接続元 IP',
  sourceIp: '接続元 IP',
  clientIp: '接続元 IP',
  format: '出力形式',
  from: '開始日時',
  to: '終了日時',
  count: '件数',
  totalCount: '合計件数',
  generation: '設定世代',
  protocol: 'プロトコル',
  port: 'ポート',
  virtualPath: '仮想パス',
  physicalPath: '物理パス',
  mountId: 'マウント ID',
  providerType: 'ストレージ種別',
  isReadOnly: '読み取り専用',
  isEnabled: '有効状態',
  enabled: '有効状態',
  status: '状態',
  message: 'メッセージ',
  error: 'エラー',
  fileName: 'ファイル名',
  sizeBytes: 'サイズ (バイト)',
  direction: '方向',
  peerName: 'ピア名',
  nodeId: 'ノード ID',
  shareId: '共有リンク ID',
  moduleId: 'モジュール ID',
  fingerprint: 'フィンガープリント',
  subject: 'サブジェクト',
  issuer: '発行者',
  category: 'カテゴリ',
  categories: '対象カテゴリ',
  retentionDays: '保持日数',
  backupDirectory: '保存先ディレクトリ',
  scheduleFrequency: '実行スケジュール',
  timeOfDay: '実行時刻',
  config: '設定内容'
};

/**
 * [resolveAuditDetailKeyLabel] 監査ログ詳細 JSON のキー名を日本語ラベルへ変換します。
 * @param {string} key - JSON オブジェクトのキー名
 * @returns {string} 日本語ラベル(未知のキーは元のキー名)
 */
function resolveAuditDetailKeyLabel(key) {
  if (Object.prototype.hasOwnProperty.call(AUDIT_DETAIL_KEY_LABELS, key)) {
    return AUDIT_DETAIL_KEY_LABELS[key];
  }
  return key;
}

/**
 * [formatAuditDetailValue] 監査ログ詳細 JSON の値を表示用文字列および複数行フラグへ整形します。
 * @param {*} value - JSON 値
 * @returns {{ text: string, isMultiline: boolean }} 整形済み表示データ
 */
function formatAuditDetailValue(value) {
  if (value === null || value === undefined) {
    return { text: '-', isMultiline: false };
  }
  if (typeof value === 'boolean') {
    return { text: value ? 'はい (true)' : 'いいえ (false)', isMultiline: false };
  }
  if (Array.isArray(value)) {
    if (value.length === 0) {
      return { text: '(なし)', isMultiline: false };
    }
    const allPrimitive = value.every(v => v === null || typeof v !== 'object');
    if (allPrimitive) {
      return { text: value.map(v => (v === null ? '-' : String(v))).join(', '), isMultiline: false };
    }
    return { text: JSON.stringify(value, null, 2), isMultiline: true };
  }
  if (typeof value === 'object') {
    return { text: JSON.stringify(value, null, 2), isMultiline: true };
  }
  const str = String(value);
  return { text: str, isMultiline: str.includes('\n') };
}

/**
 * [renderAuditDetailStructured] 監査ログ詳細 JSON を日本語ラベル付きキー/値リストとして安全な DOM API で描画します。
 * @param {string|null|undefined} rawDetailJson - DB に保存された詳細 JSON 文字列
 * @returns {void} なし
 */
function renderAuditDetailStructured(rawDetailJson) {
  const container = document.getElementById('audit-detail-structured');
  if (!container) return;
  container.replaceChildren();

  const trimmed = String(rawDetailJson || '').trim();
  if (!trimmed || trimmed === '{}' || trimmed === 'null') {
    const emptyEl = document.createElement('div');
    emptyEl.className = 'audit-detail-empty';
    emptyEl.textContent = '追加の詳細情報はありません。';
    container.appendChild(emptyEl);
    return;
  }

  let parsed = null;
  try {
    parsed = JSON.parse(trimmed);
  } catch {
    const fallbackPre = document.createElement('pre');
    fallbackPre.className = 'audit-detail-kv-pre';
    fallbackPre.textContent = trimmed;
    container.appendChild(fallbackPre);
    return;
  }

  if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
    const valInfo = formatAuditDetailValue(parsed);
    const valPre = document.createElement('pre');
    valPre.className = 'audit-detail-kv-pre';
    valPre.textContent = valInfo.text;
    container.appendChild(valPre);
    return;
  }

  const entries = Object.entries(parsed);
  if (entries.length === 0) {
    const emptyEl = document.createElement('div');
    emptyEl.className = 'audit-detail-empty';
    emptyEl.textContent = '追加の詳細情報はありません。';
    container.appendChild(emptyEl);
    return;
  }

  const dl = document.createElement('dl');
  dl.className = 'audit-detail-kv-list';
  for (const [key, value] of entries) {
    const row = document.createElement('div');
    row.className = 'audit-detail-kv-row';

    const dt = document.createElement('dt');
    dt.className = 'audit-detail-kv-key';
    dt.textContent = resolveAuditDetailKeyLabel(key);
    row.appendChild(dt);

    const dd = document.createElement('dd');
    dd.className = 'audit-detail-kv-val';
    const valInfo = formatAuditDetailValue(value);
    if (valInfo.isMultiline) {
      const pre = document.createElement('pre');
      pre.className = 'audit-detail-kv-pre';
      pre.textContent = valInfo.text;
      dd.appendChild(pre);
    } else {
      dd.textContent = valInfo.text;
    }
    row.appendChild(dd);
    dl.appendChild(row);
  }
  container.appendChild(dl);
}

let auditCurrentPage = 1;
let auditTotalPages = 0;
let auditTotalCount = 0;
let auditPageSize = 50;
let auditHasPreviousPage = false;
let auditHasNextPage = false;
let auditDateRangeInitialized = false;
let auditKeywordTimer = null;

/**
 * [getDateStringInTimeZone] 指定 Date を現在設定の表示タイムゾーンの YYYY-MM-DD 文字列へ変換します。
 * @param {Date} dateObj - 変換対象の日時オブジェクト
 * @param {string} [overrideTz] - 任意の一時指定タイムゾーン
 * @returns {string} YYYY-MM-DD 形式の日付文字列
 */
function getDateStringInTimeZone(dateObj, overrideTz) {
  const tz = resolveEffectiveTimeZone(overrideTz);
  try {
    const parts = new Intl.DateTimeFormat('en-US', {
      timeZone: tz,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit'
    }).formatToParts(dateObj);
    const get = t => (parts.find(p => p.type === t) || {}).value || '01';
    return `${get('year')}-${get('month')}-${get('day')}`;
  } catch {
    const p = n => String(n).padStart(2, '0');
    return `${dateObj.getFullYear()}-${p(dateObj.getMonth() + 1)}-${p(dateObj.getDate())}`;
  }
}

/**
 * [shiftYmdDays] YYYY-MM-DD 文字列に指定日数を加減算した YYYY-MM-DD 文字列を返します。
 * @param {string} ymd - YYYY-MM-DD 形式の基準日
 * @param {number} deltaDays - 加減算する日数
 * @returns {string} 加減算後の YYYY-MM-DD 文字列
 */
function shiftYmdDays(ymd, deltaDays) {
  const [y, m, d] = ymd.split('-').map(Number);
  const dt = new Date(Date.UTC(y, m - 1, d + deltaDays));
  const p = n => String(n).padStart(2, '0');
  return `${dt.getUTCFullYear()}-${p(dt.getUTCMonth() + 1)}-${p(dt.getUTCDate())}`;
}

/**
 * [getTimeZoneOffsetMs] 指定 UTC ミリ秒時刻における対象タイムゾーンの UTC からのオフセット（ミリ秒）を算出します。
 * @param {number} utcMs - UTC エポックミリ秒
 * @param {string} tz - IANA タイムゾーン識別子
 * @returns {number} UTC オフセットミリ秒
 */
function getTimeZoneOffsetMs(utcMs, tz) {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone: tz,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
    hourCycle: 'h23'
  }).formatToParts(new Date(utcMs));
  const get = t => Number((parts.find(p => p.type === t) || {}).value || 0);
  const hour = get('hour') === 24 ? 0 : get('hour');
  const wallAsUtc = Date.UTC(get('year'), get('month') - 1, get('day'), hour, get('minute'), get('second'), ((utcMs % 1000) + 1000) % 1000);
  return wallAsUtc - utcMs;
}

/**
 * [zonedWallClockToUtcIso] 表示タイムゾーンにおける日付境界（00:00:00.000 または 23:59:59.999）を UTC ISO 8601 文字列へ変換します。
 * @param {string} ymd - YYYY-MM-DD 形式の日付文字列
 * @param {boolean} isEndOfDay - 終了境界（23:59:59.999）の場合は true、開始境界（00:00:00.000）の場合は false
 * @param {string} [overrideTz] - 任意の一時指定タイムゾーン
 * @returns {string|null} UTC ISO 8601 文字列（未指定や不正値時は null）
 */
function zonedWallClockToUtcIso(ymd, isEndOfDay, overrideTz) {
  if (!ymd || !/^\d{4}-\d{2}-\d{2}$/.test(ymd)) return null;
  const [y, m, d] = ymd.split('-').map(Number);
  const targetMs = Date.UTC(
    y,
    m - 1,
    d,
    isEndOfDay ? 23 : 0,
    isEndOfDay ? 59 : 0,
    isEndOfDay ? 59 : 0,
    isEndOfDay ? 999 : 0
  );
  const tz = resolveEffectiveTimeZone(overrideTz);
  try {
    const guess = targetMs - getTimeZoneOffsetMs(targetMs, tz);
    const utcMs = targetMs - getTimeZoneOffsetMs(guess, tz);
    return new Date(utcMs).toISOString();
  } catch {
    return new Date(targetMs).toISOString();
  }
}

/**
 * [ensureAuditDefaultDateRange] SCR-043 初回表示時に適用中表示タイムゾーンの当日（開始日＝本日・終了日＝本日）を設定します。
 * @returns {void} なし
 */
function ensureAuditDefaultDateRange() {
  if (auditDateRangeInitialized) return;
  const fromEl = document.getElementById('audit-from-date');
  const toEl = document.getElementById('audit-to-date');
  if (!fromEl || !toEl) return;
  const todayYmd = getDateStringInTimeZone(new Date());
  fromEl.value = todayYmd;
  toEl.value = todayYmd;
  auditDateRangeInitialized = true;
}

/**
 * [setAuditQuickRange] クイック期間ボタン（当日 / 直近7日間 / 全期間）に応じて日付入力欄を更新し、1ページ目を再取得します。
 * @param {'today'|'7d'|'all'} mode - クイック切替モード
 * @returns {void} なし
 */
function setAuditQuickRange(mode) {
  const fromEl = document.getElementById('audit-from-date');
  const toEl = document.getElementById('audit-to-date');
  if (!fromEl || !toEl) return;
  auditDateRangeInitialized = true;
  const todayYmd = getDateStringInTimeZone(new Date());
  if (mode === 'today') {
    fromEl.value = todayYmd;
    toEl.value = todayYmd;
  } else if (mode === '7d') {
    fromEl.value = shiftYmdDays(todayYmd, -6);
    toEl.value = todayYmd;
  } else {
    fromEl.value = '';
    toEl.value = '';
  }
  onAuditFilterChanged();
}

/**
 * [onAuditFilterChanged] 期間・フィルタ・表示件数変更時にページ番号を 1 へリセットしてサーバー再検索を実行します。
 * @returns {void} なし
 */
function onAuditFilterChanged() {
  auditDateRangeInitialized = true;
  auditCurrentPage = 1;
  loadAudits(1);
}

/**
 * [onAuditKeywordInput] キーワード入力時にデバウンスを掛けて 1 ページ目からサーバー再検索を実行します。
 * @returns {void} なし
 */
function onAuditKeywordInput() {
  if (auditKeywordTimer) clearTimeout(auditKeywordTimer);
  auditKeywordTimer = setTimeout(() => {
    auditCurrentPage = 1;
    loadAudits(1);
  }, 300);
}

/**
 * [changeAuditPage] ページネーションの前後ボタンから指定ページへ移動します。
 * @param {number} delta - ページ増減値（-1 または +1）
 * @returns {void} なし
 */
function changeAuditPage(delta) {
  const next = auditCurrentPage + delta;
  if (next < 1 || (auditTotalPages > 0 && next > auditTotalPages)) return;
  loadAudits(next);
}

/**
 * [updateAuditPaginationUi] ページネーションメタデータに基づきサマリ文言と前後ボタンの有効状態を更新します。
 * @returns {void} なし
 */
function updateAuditPaginationUi() {
  const infoEl = document.getElementById('audit-pagination-info');
  const countEl = document.getElementById('audit-count-label');
  const prevBtn = document.getElementById('btn-audit-prev');
  const nextBtn = document.getElementById('btn-audit-next');

  if (auditTotalCount === 0 || cachedAudits.length === 0) {
    if (infoEl) infoEl.textContent = '全 0 件(ページ 0 / 0)';
    if (countEl) countEl.textContent = '0 件';
  } else {
    const start = (auditCurrentPage - 1) * auditPageSize + 1;
    const end = start + cachedAudits.length - 1;
    const summary = `全 ${auditTotalCount} 件中 ${start}〜${end} 件を表示(ページ ${auditCurrentPage} / ${auditTotalPages})`;
    if (infoEl) infoEl.textContent = summary;
    if (countEl) countEl.textContent = summary;
  }

  if (prevBtn) prevBtn.disabled = !auditHasPreviousPage;
  if (nextBtn) nextBtn.disabled = !auditHasNextPage;
}

/**
 * [renderAuditsView] サーバーから取得した現在ページの監査ログ配列を指定タイムゾーンでテーブルへ描画します。
 * @returns {void} なし
 */
function renderAuditsView() {
  const tbody = document.getElementById('audit-tbody');
  if (!tbody) return;
  updateAuditPaginationUi();
  tbody.replaceChildren();

  if (cachedAudits.length === 0) {
    const emptyTr = document.createElement('tr');
    const emptyTd = document.createElement('td');
    emptyTd.colSpan = 8;
    emptyTd.className = 'muted';
    emptyTd.textContent = '指定された期間・条件に一致する監査ログはありません。';
    emptyTr.appendChild(emptyTd);
    tbody.appendChild(emptyTr);
    return;
  }

  for (const item of cachedAudits) {
    const cat = classifyAuditCategory(item.action);
    const shortHash = item.entryHash ? `${String(item.entryHash).slice(0, 12)}...` : '-';
    const actorDisplay = resolveAuditActorDisplay(item);
    const tr = document.createElement('tr');
    tr.dataset.id = String(item.id || '');
    if (selectedAuditId && String(selectedAuditId) === String(item.id)) {
      tr.classList.add('selected');
    }
    tr.style.cursor = 'pointer';
    tr.addEventListener('click', () => selectAuditRecord(item.id));

    const tdTime = document.createElement('td');
    tdTime.setAttribute('data-label', '日時');
    tdTime.style.whiteSpace = 'nowrap';
    tdTime.textContent = formatDisplayDateTime(item.occurredAtUtc, 'datetime-sec');
    tr.appendChild(tdTime);

    const tdCat = document.createElement('td');
    tdCat.setAttribute('data-label', 'カテゴリ');
    tdCat.appendChild(createAuditCategoryBadgeElement(cat));
    tr.appendChild(tdCat);

    const tdAction = document.createElement('td');
    tdAction.setAttribute('data-label', 'アクション');
    const actionCode = document.createElement('code');
    actionCode.textContent = item.action || '';
    tdAction.appendChild(actionCode);
    tr.appendChild(tdAction);

    const tdResult = document.createElement('td');
    tdResult.setAttribute('data-label', '結果');
    tdResult.appendChild(createAuditResultBadgeElement(item.result));
    tr.appendChild(tdResult);

    const tdActor = document.createElement('td');
    tdActor.setAttribute('data-label', '操作者');
    tdActor.appendChild(document.createTextNode(`${item.actorType || ''}: `));
    const actorStrong = document.createElement('strong');
    actorStrong.textContent = actorDisplay;
    tdActor.appendChild(actorStrong);
    tr.appendChild(tdActor);

    const tdIp = document.createElement('td');
    tdIp.setAttribute('data-label', '接続元 IP');
    const ipCode = document.createElement('code');
    ipCode.textContent = item.sourceIp || '-';
    tdIp.appendChild(ipCode);
    tr.appendChild(tdIp);

    const tdTarget = document.createElement('td');
    tdTarget.setAttribute('data-label', '対象リソース');
    tdTarget.textContent = item.targetResource || '-';
    tr.appendChild(tdTarget);

    const tdHash = document.createElement('td');
    tdHash.setAttribute('data-label', 'エントリハッシュ');
    const hashCode = document.createElement('code');
    hashCode.title = item.entryHash || '';
    hashCode.textContent = shortHash;
    tdHash.appendChild(hashCode);
    tr.appendChild(tdHash);

    tbody.appendChild(tr);
  }
}

/**
 * [loadAudits] 期間・フィルタ・ページング条件を検証して監査ログ一覧 API を呼び出し、一覧テーブルと Raw JSON を更新します。
 * @param {number} [targetPage] - 取得対象ページ番号（省略時は auditCurrentPage）
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note audit-tbody 要素の存在を前提とします
 */
async function loadAudits(targetPage) {
  ensureAuditDefaultDateRange();
  const errEl = document.getElementById('audit-filter-error');
  const fromYmd = (v('audit-from-date') || '').trim();
  const toYmd = (v('audit-to-date') || '').trim();

  if (fromYmd && toYmd && fromYmd > toYmd) {
    if (errEl) {
      errEl.textContent = '開始日は終了日以前の日付を指定してください。';
      errEl.classList.remove('hidden');
    }
    return;
  }
  if (errEl) {
    errEl.textContent = '';
    errEl.classList.add('hidden');
  }

  const pageToLoad = Math.max(1, Number(targetPage || auditCurrentPage || 1));
  const pageSize = Number(v('audit-page-size') || 50);
  const category = v('audit-filter-category') || 'ALL';
  const result = v('audit-filter-result') || 'ALL';
  const keyword = (v('audit-filter-query') || '').trim();

  const params = new URLSearchParams();
  params.set('page', String(pageToLoad));
  params.set('pageSize', String(pageSize));
  const fromUtc = zonedWallClockToUtcIso(fromYmd, false);
  const toUtc = zonedWallClockToUtcIso(toYmd, true);
  if (fromUtc) params.set('fromUtc', fromUtc);
  if (toUtc) params.set('toUtc', toUtc);
  if (category && category !== 'ALL') params.set('category', category);
  if (result && result !== 'ALL') params.set('result', result);
  if (keyword) params.set('keyword', keyword);

  const r = await api('/api/v1/audit-logs?' + params.toString());
  if (!r.ok || !r.data) {
    cachedAudits = [];
    auditTotalCount = 0;
    auditTotalPages = 0;
    auditHasPreviousPage = false;
    auditHasNextPage = false;
    if (errEl && r.data && r.data.error) {
      errEl.textContent = r.data.error;
      errEl.classList.remove('hidden');
    }
    renderAuditsView();
    return;
  }

  const payload = r.data;
  if (Array.isArray(payload)) {
    cachedAudits = payload;
    auditTotalCount = payload.length;
    auditCurrentPage = 1;
    auditPageSize = pageSize;
    auditTotalPages = payload.length > 0 ? 1 : 0;
    auditHasPreviousPage = false;
    auditHasNextPage = false;
  } else {
    cachedAudits = Array.isArray(payload.items) ? payload.items : [];
    auditTotalCount = Number(payload.totalCount ?? cachedAudits.length);
    auditCurrentPage = Number(payload.page ?? pageToLoad);
    auditPageSize = Number(payload.pageSize ?? pageSize);
    auditTotalPages = Number(payload.totalPages ?? 0);
    auditHasPreviousPage = !!payload.hasPreviousPage;
    auditHasNextPage = !!payload.hasNextPage;
  }

  if (selectedAuditId && !cachedAudits.some(x => String(x.id) === String(selectedAuditId))) {
    selectedAuditId = null;
    const panel = document.getElementById('audit-detail-panel');
    if (panel) panel.classList.add('hidden');
  }
  renderAuditsView();
}

/**
 * [verifyAudit] 監査ログのハッシュチェーン整合性検証 API を実行し、検証ステータスカードを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note audit-verify-card 要素の存在を前提とします
 */
async function verifyAudit() {
  const r = await api('/api/v1/audit-logs/verify-integrity', 'POST');
  const card = document.getElementById('audit-verify-card');
  const statusEl = document.getElementById('audit-verify-status');
  const metaEl = document.getElementById('audit-verify-meta');
  const detailEl = document.getElementById('audit-verify-detail');
  if (!card || !statusEl || !metaEl || !detailEl) return;

  if (!r.ok || !r.data) {
    card.style.borderColor = '#ef4444';
    card.style.background = 'rgba(127,29,29,0.25)';
    statusEl.textContent = '⚠ 整合性検証の実行に失敗しました。';
    statusEl.style.color = '#fecaca';
    metaEl.textContent = '';
    detailEl.textContent = extractApiError(r);
    return;
  }

  const d = r.data;
  const verifiedStr = d.verifiedAtUtc ? formatDisplayDateTime(d.verifiedAtUtc, 'datetime-sec') : '-';
  metaEl.textContent = `検証時刻: ${verifiedStr} / 検証件数: ${d.checkedCount ?? 0} 件`;

  if (d.isValid) {
    card.style.borderColor = '#22c55e';
    card.style.background = 'rgba(6,78,59,0.28)';
    statusEl.textContent = `✓ ハッシュチェーン整合性: 正常(全 ${d.checkedCount ?? 0} 件の改ざんなし)`;
    statusEl.style.color = '#86efac';
    detailEl.innerHTML = d.checkedCount > 0
      ? `先頭ハッシュ: <code>${esc(d.firstEntryHash || '-')}</code><br />末尾ハッシュ: <code>${esc(d.lastEntryHash || '-')}</code>`
      : '監査ログレコードはまだ 0 件です。ジェネシス状態で正常です。';
  } else {
    card.style.borderColor = '#ef4444';
    card.style.background = 'rgba(127,29,29,0.32)';
    statusEl.textContent = '⚠ ハッシュチェーン不整合(改ざんの可能性)を検出しました。';
    statusEl.style.color = '#fecaca';
    detailEl.innerHTML = `不整合レコード ID: <code>${esc(d.mismatchRecordId || '-')}</code><br />期待された直前ハッシュ: <code>${esc(d.expectedPrevHash || '-')}</code><br />記録されていた直前ハッシュ: <code>${esc(d.actualPrevHash || '-')}</code>`;
  }
}

let cachedIpBlocks = [];

/**
 * [applyIpBlockSettingsToUi] サーバー設定レスポンスの自動 IP ブロック設定値を SCR-040 セクション 9 UI へ反映します。
 * @param {object} d - GET/PUT /api/v1/settings 応答データ
 * @returns {void} なし
 */
function applyIpBlockSettingsToUi(d) {
  document.getElementById('s-ipblock-en').checked = d.autoIpBlockEnabled ?? true;
  document.getElementById('s-ipblock-max').value = d.autoIpBlockMaxFailures ?? 5;
  document.getElementById('s-ipblock-win').value = d.autoIpBlockWindowMinutes ?? 10;
  document.getElementById('s-ipblock-dur').value = d.autoIpBlockDurationMinutes ?? 30;
  document.getElementById('s-ipblock-ftp').checked = d.autoIpBlockMonitorFtp ?? true;
  document.getElementById('s-ipblock-mgmt').checked = d.autoIpBlockMonitorManagement ?? true;
  const wl = Array.isArray(d.autoIpBlockWhitelist) ? d.autoIpBlockWhitelist : ['127.0.0.1', '::1'];
  document.getElementById('s-ipblock-whitelist').value = wl.join(', ');
  const sprayEn = document.getElementById('s-spray-en');
  if (sprayEn) sprayEn.checked = d.passwordSprayProtectionEnabled ?? true;
  const sprayIpUsers = document.getElementById('s-spray-ip-users');
  if (sprayIpUsers) sprayIpUsers.value = d.passwordSprayUniqueUsersThreshold ?? 5;
  const sprayWin = document.getElementById('s-spray-win');
  if (sprayWin) sprayWin.value = d.passwordSprayWindowMinutes ?? 10;
  const sprayDist = document.getElementById('s-spray-dist-users');
  if (sprayDist) sprayDist.value = d.passwordSprayDistributedThreshold ?? 20;
}

/**
 * [readIpBlockSettingsFromUi] SCR-040 セクション 9 の自動 IP ブロック設定入力を API 送信用オブジェクトへ変換します。
 * @returns {object} 自動 IP ブロック設定フィールド群
 */
function readIpBlockSettingsFromUi() {
  const rawWl = v('s-ipblock-whitelist') || '';
  const whitelist = rawWl
    .split(/[\r\n,;]+/)
    .map(s => s.trim())
    .filter(s => s.length > 0);
  const sprayEnEl = document.getElementById('s-spray-en');
  const sprayIpEl = document.getElementById('s-spray-ip-users');
  const sprayWinEl = document.getElementById('s-spray-win');
  const sprayDistEl = document.getElementById('s-spray-dist-users');
  return {
    autoIpBlockEnabled: document.getElementById('s-ipblock-en').checked,
    autoIpBlockMaxFailures: Number(v('s-ipblock-max') || 5),
    autoIpBlockWindowMinutes: Number(v('s-ipblock-win') || 10),
    autoIpBlockDurationMinutes: Number(v('s-ipblock-dur') ?? 30),
    autoIpBlockMonitorFtp: document.getElementById('s-ipblock-ftp').checked,
    autoIpBlockMonitorManagement: document.getElementById('s-ipblock-mgmt').checked,
    autoIpBlockWhitelist: whitelist,
    passwordSprayProtectionEnabled: sprayEnEl ? sprayEnEl.checked : true,
    passwordSprayUniqueUsersThreshold: Number(sprayIpEl ? sprayIpEl.value : 5) || 5,
    passwordSprayWindowMinutes: Number(sprayWinEl ? sprayWinEl.value : 10) || 10,
    passwordSprayDistributedThreshold: Number(sprayDistEl ? sprayDistEl.value : 20) || 20
  };
}

/**
 * [loadIpBlocks] 現在ブロック中の IP 一覧を API から取得してテーブルを描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadIpBlocks() {
  const btn = document.getElementById('btn-ipblock-reload');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/security/ip-blocks');
    if (!r.ok) {
      renderInlineErrorBox('ipblock-error', extractApiErrorList(r));
      return;
    }
    renderInlineErrorBox('ipblock-error', []);
    cachedIpBlocks = Array.isArray(r.data) ? r.data : [];
    renderIpBlocksTable();
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [renderIpBlocksTable] キャッシュ済みブロック中 IP 一覧をテーブルへ描画します。
 * @returns {void} なし
 */
function renderIpBlocksTable() {
  const tbody = document.getElementById('ipblock-tbody');
  if (!tbody) return;
  if (!Array.isArray(cachedIpBlocks) || cachedIpBlocks.length === 0) {
    tbody.innerHTML = '<tr><td colspan="6" class="muted" style="text-align:center;padding:12px;">現在ブロック中の IP アドレスはありません。</td></tr>';
    return;
  }

  tbody.innerHTML = cachedIpBlocks.map(item => {
    const isManual = String(item.blockType || '').toLowerCase() === 'manual';
    const typeLabel = isManual ? '手動' : '自動';
    const badgeStyle = isManual
      ? 'background:rgba(245,158,11,0.18);border:1px solid #f59e0b;color:#fde68a;'
      : 'background:rgba(239,68,68,0.22);border:1px solid #ef4444;color:#fecaca;';
    const blockedAt = formatDisplayDateTime(item.blockedAtUtc);
    const expiresAt = item.expiresAtUtc ? formatDisplayDateTime(item.expiresAtUtc) : '無期限';
    const safeIp = esc(item.ipAddress);
    return `<tr>
      <td data-label="IP アドレス"><code>${safeIp}</code></td>
      <td data-label="種別"><span class="health-badge" style="${badgeStyle}">${typeLabel}</span></td>
      <td data-label="理由">${esc(item.reason || '-')}</td>
      <td data-label="ブロック開始">${esc(blockedAt)}</td>
      <td data-label="解除予定">${esc(expiresAt)}</td>
      <td data-label="操作"><button type="button" class="small" onclick="unblockIpAddress(${escJsAttr(item.ipAddress || '')})">解除</button></td>
    </tr>`;
  }).join('');
}

/**
 * [addManualIpBlock] 手動ブロックフォームの入力内容で POST /api/v1/security/ip-blocks を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function addManualIpBlock() {
  renderInlineErrorBox('ipblock-error', []);
  renderInlineFeedbackBox('ipblock-feedback', '');
  const ip = v('ipblock-add-ip').trim();
  const reason = v('ipblock-add-reason').trim();
  const dur = Number(v('ipblock-add-dur') ?? 30);
  if (!ip) {
    renderInlineErrorBox('ipblock-error', ['ブロック対象の IP アドレスを入力してください。']);
    return;
  }

  const btn = document.getElementById('btn-ipblock-add');
  if (btn) btn.disabled = true;
  try {
    const r = await api('/api/v1/security/ip-blocks', 'POST', {
      ipAddress: ip,
      reason: reason || null,
      durationMinutes: Number.isFinite(dur) ? dur : 30
    });
    if (!r.ok) {
      renderInlineErrorBox('ipblock-error', extractApiErrorList(r));
      return;
    }
    document.getElementById('ipblock-add-ip').value = '';
    document.getElementById('ipblock-add-reason').value = '';
    renderInlineFeedbackBox('ipblock-feedback', r.data?.message || `IP '${ip}' をブロックしました。`);
    await loadIpBlocks();
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [unblockIpAddress] 指定した IP アドレスのブロックを解除します。
 * @param {string} ipAddress - 解除対象の IP アドレス
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function unblockIpAddress(ipAddress) {
  renderInlineErrorBox('ipblock-error', []);
  renderInlineFeedbackBox('ipblock-feedback', '');
  const r = await api(`/api/v1/security/ip-blocks/${encodeURIComponent(ipAddress)}`, 'DELETE');
  if (!r.ok) {
    renderInlineErrorBox('ipblock-error', extractApiErrorList(r));
    return;
  }
  renderInlineFeedbackBox('ipblock-feedback', r.data?.message || `IP '${ipAddress}' のブロックを解除しました。`);
  await loadIpBlocks();
}

/**
 * [requestClearAllIpBlocks] 全 IP ブロック一括解除の確認ボックスを表示します。
 * @returns {void} なし
 */
function requestClearAllIpBlocks() {
  document.getElementById('ipblock-clear-confirm')?.classList.remove('hidden');
}

/**
 * [cancelClearAllIpBlocks] 全 IP ブロック一括解除の確認ボックスを閉じます。
 * @returns {void} なし
 */
function cancelClearAllIpBlocks() {
  document.getElementById('ipblock-clear-confirm')?.classList.add('hidden');
}

/**
 * [confirmClearAllIpBlocks] 確認後にすべての IP ブロックを一括解除します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmClearAllIpBlocks() {
  renderInlineErrorBox('ipblock-error', []);
  renderInlineFeedbackBox('ipblock-feedback', '');
  document.getElementById('ipblock-clear-confirm')?.classList.add('hidden');
  const r = await api('/api/v1/security/ip-blocks', 'DELETE');
  if (!r.ok) {
    renderInlineErrorBox('ipblock-error', extractApiErrorList(r));
    return;
  }
  renderInlineFeedbackBox('ipblock-feedback', r.data?.message || 'すべての IP ブロックを解除しました。');
  await loadIpBlocks();
}

let cachedLogFiles = [];

/**
 * [clearAuditExportRange] 監査ログエクスポートの開始日・終了日入力欄をクリアします。
 * @returns {void} なし
 */
function clearAuditExportRange() {
  const fromEl = document.getElementById('audit-export-from');
  const toEl = document.getElementById('audit-export-to');
  if (fromEl) fromEl.value = '';
  if (toEl) toEl.value = '';
  renderInlineErrorBox('log-export-error', []);
  renderInlineFeedbackBox('log-export-feedback', '');
}

/**
 * [exportAuditLogs] 指定された期間・形式で監査ログ(CSV / JSON)をダウンロードします。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 開始日 &gt; 終了日の場合は API 送信前にエラーを表示して中断します
 */
async function exportAuditLogs() {
  renderInlineErrorBox('log-export-error', []);
  renderInlineFeedbackBox('log-export-feedback', '');
  const fromVal = (v('audit-export-from') || '').trim();
  const toVal = (v('audit-export-to') || '').trim();
  const format = (v('audit-export-format') || 'csv').trim().toLowerCase();
  if (fromVal && toVal && fromVal > toVal) {
    renderInlineErrorBox('log-export-error', ['開始日は終了日以前を指定してください。']);
    return;
  }

  const params = new URLSearchParams();
  params.set('format', format);
  if (fromVal) params.set('from', fromVal);
  if (toVal) params.set('to', toVal);

  const btn = document.getElementById('btn-audit-export');
  if (btn) btn.disabled = true;
  try {
    const headers = { 'X-Requested-With': 'JinraiFTPD' };
    if (accessToken) headers['Authorization'] = `Bearer ${accessToken}`;
    const resp = await fetch(`/api/v1/audit-logs/export?${params.toString()}`, {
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
      renderInlineErrorBox('log-export-error', extractApiErrorList({ status: resp.status, statusText: resp.statusText, data }));
      return;
    }

    const blob = await resp.blob();
    const disp = resp.headers.get('content-disposition') || '';
    const match = disp.match(/filename\*?=(?:UTF-8'')?"?([^";]+)"?/i);
    const fileName = match ? decodeURIComponent(match[1]) : `jinraiftpd-audit-logs.${format}`;
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);

    const okMsg = `監査ログ(${fileName})を ${format.toUpperCase()} 形式でエクスポートしました。`;
    renderInlineFeedbackBox('log-export-feedback', okMsg);
    if (typeof showToast === 'function') showToast(okMsg);
  } catch (err) {
    renderInlineErrorBox('log-export-error', [err?.message || '監査ログのエクスポート中に通信エラーが発生しました。']);
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [resolveLogFilesFeedbackIds] タブ 2 内のメッセージ表示領域 ID を優先して返却します。
 * @returns {{ errorId: string, feedbackId: string }} エラー欄および完了通知欄の DOM ID
 */
function resolveLogFilesFeedbackIds() {
  const errEl = document.getElementById('log-files-error');
  const fbEl = document.getElementById('log-files-feedback');
  return {
    errorId: errEl ? 'log-files-error' : 'log-export-error',
    feedbackId: fbEl ? 'log-files-feedback' : 'log-export-feedback'
  };
}

/**
 * [renderLogFilesTable] 取得済みのアクセスログ・システムログファイル一覧を安全な DOM API でテーブルへ描画します。
 * @returns {void} なし
 */
function renderLogFilesTable() {
  const tbody = document.getElementById('log-files-tbody');
  if (!tbody) return;
  tbody.textContent = '';

  if (!Array.isArray(cachedLogFiles) || cachedLogFiles.length === 0) {
    const tr = document.createElement('tr');
    const td = document.createElement('td');
    td.colSpan = 5;
    td.className = 'muted';
    td.textContent = 'ログファイルはありません。';
    tr.appendChild(td);
    tbody.appendChild(tr);
    return;
  }

  for (const f of cachedLogFiles) {
    const fileName = String(f.fileName || '');
    const tr = document.createElement('tr');

    const nameTd = document.createElement('td');
    nameTd.setAttribute('data-label', 'ファイル名');
    const codeEl = document.createElement('code');
    codeEl.textContent = fileName;
    nameTd.appendChild(codeEl);
    tr.appendChild(nameTd);

    const catTd = document.createElement('td');
    catTd.setAttribute('data-label', '種別');
    const badge = document.createElement('span');
    badge.className = f.category === 'Access'
      ? 'log-file-badge log-file-badge-access'
      : 'log-file-badge log-file-badge-system';
    badge.textContent = String(f.categoryDisplay || 'システム');
    catTd.appendChild(badge);
    tr.appendChild(catTd);

    const modTd = document.createElement('td');
    modTd.setAttribute('data-label', '最終更新日時');
    modTd.textContent = f.lastModifiedUtc ? formatDisplayDateTime(f.lastModifiedUtc, 'datetime-sec') : '-';
    tr.appendChild(modTd);

    const sizeTd = document.createElement('td');
    sizeTd.setAttribute('data-label', 'サイズ');
    sizeTd.textContent = formatBytes(f.sizeBytes ?? 0);
    tr.appendChild(sizeTd);

    const actTd = document.createElement('td');
    actTd.setAttribute('data-label', '操作');
    const actions = document.createElement('div');
    actions.className = 'log-file-row-actions';

    const viewBtn = document.createElement('button');
    viewBtn.type = 'button';
    viewBtn.className = 'small primary';
    viewBtn.textContent = '表示';
    viewBtn.addEventListener('click', () => {
      if (typeof openLogFileViewer === 'function') {
        void openLogFileViewer(fileName);
      }
    });
    actions.appendChild(viewBtn);

    const dlBtn = document.createElement('button');
    dlBtn.type = 'button';
    dlBtn.className = 'small';
    dlBtn.textContent = 'ダウンロード';
    dlBtn.addEventListener('click', () => {
      void downloadLogFile(fileName);
    });
    actions.appendChild(dlBtn);

    actTd.appendChild(actions);
    tr.appendChild(actTd);

    tbody.appendChild(tr);
  }
}

/**
 * [loadLogFiles] ログディレクトリ内のアクセスログ・システムログファイル一覧を取得します。
 * @param {{ manualRefresh?: boolean }} [options] - 手動再読み込みフィードバックオプション
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadLogFiles(options = {}) {
  const { errorId, feedbackId } = resolveLogFilesFeedbackIds();
  renderInlineErrorBox(errorId, []);
  if (options.manualRefresh) {
    renderInlineFeedbackBox(feedbackId, '');
  }
  const btn = document.getElementById('btn-log-files-reload');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '読込中...';
  }
  try {
    const r = await api('/api/v1/logs/files');
    if (!r.ok || !r.data) {
      cachedLogFiles = [];
      renderLogFilesTable();
      renderInlineErrorBox(errorId, extractApiErrorList(r));
      return;
    }
    const dirLabel = document.getElementById('log-files-dir-label');
    if (dirLabel) {
      dirLabel.textContent = `保存先: ${r.data.logDirectory || 'logs'} (${Array.isArray(r.data.files) ? r.data.files.length : 0} 件)`;
    }
    cachedLogFiles = Array.isArray(r.data.files) ? r.data.files : [];
    renderLogFilesTable();
    if (options.manualRefresh) {
      const ts = formatDisplayDateTime(new Date().toISOString(), 'time');
      renderInlineFeedbackBox(feedbackId, `ログファイル一覧を更新しました。更新時刻: ${ts}`);
    }
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = '再読み込み';
    }
  }
}

/**
 * [downloadLogFile] 指定したアクセスログまたはシステムログファイル(.log / .gz)をダウンロードします。
 * @param {string} fileName - ダウンロード対象のファイル名
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function downloadLogFile(fileName) {
  const { errorId, feedbackId } = resolveLogFilesFeedbackIds();
  renderInlineErrorBox(errorId, []);
  renderInlineFeedbackBox(feedbackId, '');
  try {
    const headers = { 'X-Requested-With': 'JinraiFTPD' };
    if (accessToken) headers['Authorization'] = `Bearer ${accessToken}`;
    const resp = await fetch(`/api/v1/logs/files/${encodeURIComponent(fileName)}/download`, {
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
      renderInlineErrorBox(errorId, extractApiErrorList({ status: resp.status, statusText: resp.statusText, data }));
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

    const okMsg = `ログファイル '${fileName}' をダウンロードしました。`;
    renderInlineFeedbackBox(feedbackId, okMsg);
    if (typeof showToast === 'function') showToast(okMsg);
  } catch (err) {
    renderInlineErrorBox(errorId, [err?.message || 'ログファイルのダウンロード中に通信エラーが発生しました。']);
  }
}
