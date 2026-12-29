/**
 * @file access-control.js
 * @description IPv4/IPv6 CIDR アクセスルール・接続許可時間帯の共通エディター、グループ詳細編集モーダル、有効期限アラート UI
 * @author momo-i
 * @created 2026-12-27
 * @updated 2026-12-29
 */

const AC_MAX_IP_RULES = 256;
const AC_MAX_SCHEDULE_RULES = 64;
const AC_WEEKDAYS = [
  { val: 0, label: '日' },
  { val: 1, label: '月' },
  { val: 2, label: '火' },
  { val: 3, label: '水' },
  { val: 4, label: '木' },
  { val: 5, label: '金' },
  { val: 6, label: '土' }
];
const AC_START_TIME_RE = /^([01]\d|2[0-3]):[0-5]\d$/;
const AC_END_TIME_RE = /^(([01]\d|2[0-3]):[0-5]\d|24:00)$/;
const AC_IPV4_CIDR_RE = /^(\d{1,3}\.){3}\d{1,3}(\/([0-9]|[12]\d|3[0-2]))?$/;
const AC_IPV6_CIDR_RE = /^[0-9a-fA-F:]+(\/([0-9]|[1-9]\d|1[01]\d|12[0-8]))?$/;
const AC_HOLIDAY_POLICIES = [
  { val: 'Normal', label: '通常曜日として扱う (既定)' },
  { val: 'DenyAllDay', label: '祝日は終日接続を拒否する' },
  { val: 'TreatAsSunday', label: '祝日を日曜日と同じ時間帯で扱う' },
  { val: 'AllowAllDay', label: '祝日は終日接続を許可する' }
];

/**
 * [acNormalizeHolidayPolicy] API 応答の HolidayPolicy 値を既知の列挙文字列へ正規化します。
 * @param {string|null|undefined} raw - 入力文字列
 * @returns {string} 正規化済み HolidayPolicy 値 (既定は 'Normal')
 */
function acNormalizeHolidayPolicy(raw) {
  const s = String(raw || '').trim();
  const matched = AC_HOLIDAY_POLICIES.find(p => p.val === s);
  return matched ? matched.val : 'Normal';
}

const acEditors = {
  userIp: null,
  userSchedule: null,
  groupIp: null,
  groupSchedule: null,
  serverIp: null
};
let acEditingGroupId = null;

/**
 * [acEl] 指定タグ・クラス名・テキストで安全に DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} [className=''] - 付与するクラス名
 * @param {string} [text=''] - 設定する textContent
 * @returns {HTMLElement} 生成された要素
 */
function acEl(tag, className = '', text = '') {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text !== '') el.textContent = text;
  return el;
}

/**
 * [acClearChildren] 指定要素の子ノードをすべて削除します。
 * @param {HTMLElement|null} el - クリア対象要素
 * @returns {void} なし
 */
function acClearChildren(el) {
  if (!el) return;
  while (el.firstChild) el.removeChild(el.firstChild);
}

/**
 * [acIsLikelyValidCidr] IPv4/IPv6 アドレスまたは CIDR 表記の簡易形式チェックを行います。
 * @param {string} raw - 入力文字列
 * @returns {boolean} 妥当な形式に見える場合は true
 */
function acIsLikelyValidCidr(raw) {
  const s = String(raw || '').trim();
  if (!s) return false;
  if (s.includes(':')) {
    return AC_IPV6_CIDR_RE.test(s);
  }
  if (!AC_IPV4_CIDR_RE.test(s)) return false;
  const ipPart = s.split('/')[0];
  return ipPart.split('.').every(oct => {
    const n = Number(oct);
    return Number.isInteger(n) && n >= 0 && n <= 255;
  });
}

/**
 * [acSyncActionSelectTone] 許可/拒否セレクトボックスへセマンティック配色クラスを適用します。
 * @param {HTMLSelectElement} selectEl - 対象セレクト要素
 * @returns {void} なし
 */
function acSyncActionSelectTone(selectEl) {
  if (!selectEl) return;
  const isDeny = selectEl.value === 'deny';
  selectEl.classList.toggle('policy-tone-deny', isDeny);
  selectEl.classList.toggle('policy-tone-allow', !isDeny);
}

/**
 * [acNormalizeIpRules] API 応答の IP ルール配列を内部表現へ正規化します。
 * @param {Array<object>|null|undefined} rules - 入力ルール配列
 * @returns {Array<{action: string, cidr: string, description: string}>} 正規化済み配列
 */
function acNormalizeIpRules(rules) {
  if (!Array.isArray(rules)) return [];
  return rules
    .filter(r => r && typeof r.cidr === 'string' && r.cidr.trim().length > 0)
    .slice(0, AC_MAX_IP_RULES)
    .map(r => ({
      action: String(r.action || 'allow').toLowerCase() === 'deny' ? 'deny' : 'allow',
      cidr: String(r.cidr).trim(),
      description: String(r.description || '').trim()
    }));
}

/**
 * [acNormalizeSchedule] API 応答の接続許可時間帯オブジェクトを内部表現へ正規化します。
 * @param {object|null|undefined} schedule - 入力スケジュールオブジェクト
 * @returns {{enabled: boolean, timeZoneId: string, rules: Array<{daysOfWeek: number[], startTime: string, endTime: string}>, holidayPolicy: string}} 正規化済みオブジェクト
 */
function acNormalizeSchedule(schedule) {
  const s = schedule && typeof schedule === 'object' ? schedule : {};
  const rules = Array.isArray(s.rules)
    ? s.rules
        .filter(r => r && Array.isArray(r.daysOfWeek) && r.startTime && r.endTime)
        .slice(0, AC_MAX_SCHEDULE_RULES)
        .map(r => ({
          daysOfWeek: Array.from(new Set(r.daysOfWeek.map(Number).filter(d => d >= 0 && d <= 6))).sort((a, b) => a - b),
          startTime: String(r.startTime).trim(),
          endTime: String(r.endTime).trim()
        }))
        .filter(r => r.daysOfWeek.length > 0)
    : [];
  return {
    enabled: !!s.enabled,
    timeZoneId: String(s.timeZoneId || '').trim(),
    rules,
    holidayPolicy: acNormalizeHolidayPolicy(s.holidayPolicy)
  };
}

/**
 * [acFormatWeekdays] 曜日番号配列を「月・火・水」形式の文字列へ整形します。
 * @param {number[]} days - 曜日番号配列 (0=日〜6=土)
 * @returns {string} 整形済み曜日ラベル
 */
function acFormatWeekdays(days) {
  const set = new Set((days || []).map(Number));
  const labels = AC_WEEKDAYS.filter(w => set.has(w.val)).map(w => w.label);
  return labels.length > 0 ? labels.join('・') : '-';
}

/**
 * [createIpRuleEditor] ユーザー・グループ・サーバー全体で共有する IPv4/IPv6 CIDR ルールエディターを生成します。
 * @param {string} containerId - マウント先コンテナ要素 ID
 * @param {object} [options={}] - 表示オプション
 * @returns {{setRules: Function, getRules: Function, setReadOnly: Function}} エディター操作ハンドル
 */
function createIpRuleEditor(containerId, options = {}) {
  const container = document.getElementById(containerId);
  let rules = [];
  let readOnly = false;

  if (!container) {
    return {
      setRules(next) { rules = acNormalizeIpRules(next); },
      getRules() { return rules.map(r => ({ action: r.action, cidr: r.cidr, description: r.description || null })); },
      setReadOnly(ro) { readOnly = !!ro; }
    };
  }

  acClearChildren(container);
  const root = acEl('div', 'ac-editor-root');
  const hint = acEl('div', 'muted ac-editor-hint', options.hint || 'IPv4/IPv6 CIDR を指定します。拒否 (deny) ルールは許可 (allow) ルールより優先されます。最大 256 件まで登録できます。');
  root.appendChild(hint);

  const toolbar = acEl('div', 'ac-rule-toolbar');
  const actionSelect = acEl('select', 'policy-select ac-action-select');
  actionSelect.setAttribute('aria-label', 'アクセスルールの動作');
  const optAllow = acEl('option', '', '許可 (allow)');
  optAllow.value = 'allow';
  const optDeny = acEl('option', '', '拒否 (deny)');
  optDeny.value = 'deny';
  actionSelect.appendChild(optAllow);
  actionSelect.appendChild(optDeny);
  acSyncActionSelectTone(actionSelect);
  actionSelect.addEventListener('change', () => acSyncActionSelectTone(actionSelect));

  const cidrInput = acEl('input', 'ac-cidr-input');
  cidrInput.type = 'text';
  cidrInput.placeholder = '例: 192.168.1.0/24 または 2001:db8::/32';

  const descInput = acEl('input', 'ac-desc-input');
  descInput.type = 'text';
  descInput.maxLength = 128;
  descInput.placeholder = '説明 (任意)';

  const addBtn = acEl('button', 'small', '追加');
  addBtn.type = 'button';

  toolbar.appendChild(actionSelect);
  toolbar.appendChild(cidrInput);
  toolbar.appendChild(descInput);
  toolbar.appendChild(addBtn);
  root.appendChild(toolbar);

  const errBox = acEl('div', 'ac-inline-error hidden');
  errBox.setAttribute('role', 'alert');
  root.appendChild(errBox);

  const listWrap = acEl('div', 'ac-rule-list');
  root.appendChild(listWrap);
  container.appendChild(root);

  function showErr(msg) {
    if (!msg) {
      errBox.textContent = '';
      errBox.classList.add('hidden');
      return;
    }
    errBox.textContent = msg;
    errBox.classList.remove('hidden');
  }

  function applyReadOnly() {
    actionSelect.disabled = readOnly;
    cidrInput.disabled = readOnly;
    descInput.disabled = readOnly;
    addBtn.disabled = readOnly;
  }

  function renderList() {
    acClearChildren(listWrap);
    if (rules.length === 0) {
      listWrap.appendChild(acEl('div', 'muted ac-empty-row', 'ルールは未設定です。'));
      return;
    }
    rules.forEach((rule, idx) => {
      const row = acEl('div', 'ac-rule-row');
      const isDeny = rule.action === 'deny';
      const badge = acEl('span', isDeny ? 'policy-badge policy-tone-deny' : 'policy-badge policy-tone-allow', isDeny ? '拒否' : '許可');
      const code = acEl('code', 'ac-rule-cidr', rule.cidr);
      row.appendChild(badge);
      row.appendChild(code);
      if (rule.description) {
        row.appendChild(acEl('span', 'muted ac-rule-desc', rule.description));
      }
      const delBtn = acEl('button', 'small ac-rule-del-btn', '削除');
      delBtn.type = 'button';
      delBtn.disabled = readOnly;
      delBtn.addEventListener('click', () => {
        if (readOnly) return;
        rules.splice(idx, 1);
        showErr('');
        renderList();
      });
      row.appendChild(delBtn);
      listWrap.appendChild(row);
    });
  }

  addBtn.addEventListener('click', () => {
    if (readOnly) return;
    showErr('');
    if (rules.length >= AC_MAX_IP_RULES) {
      showErr('IP ルールは最大 256 件まで登録できます。');
      return;
    }
    const cidr = cidrInput.value.trim();
    if (!acIsLikelyValidCidr(cidr)) {
      showErr('有効な IPv4/IPv6 アドレスまたは CIDR 形式で入力してください。');
      return;
    }
    rules.push({
      action: actionSelect.value === 'deny' ? 'deny' : 'allow',
      cidr,
      description: descInput.value.trim()
    });
    cidrInput.value = '';
    descInput.value = '';
    renderList();
  });

  applyReadOnly();
  renderList();

  return {
    setRules(nextRules) {
      rules = acNormalizeIpRules(nextRules);
      showErr('');
      renderList();
    },
    getRules() {
      return rules.map(r => ({
        action: r.action,
        cidr: r.cidr,
        description: r.description ? r.description : null
      }));
    },
    setReadOnly(nextReadOnly) {
      readOnly = !!nextReadOnly;
      applyReadOnly();
      renderList();
    }
  };
}

/**
 * [createScheduleEditor] ユーザー・グループで共有する接続許可時間帯エディターを生成します。
 * @param {string} containerId - マウント先コンテナ要素 ID
 * @param {object} [options={}] - 表示オプション (inheritanceNote など)
 * @returns {{setSchedule: Function, getSchedule: Function, setReadOnly: Function}} エディター操作ハンドル
 */
function createScheduleEditor(containerId, options = {}) {
  const container = document.getElementById(containerId);
  let state = { enabled: false, timeZoneId: '', rules: [], holidayPolicy: 'Normal' };
  let readOnly = false;

  if (!container) {
    return {
      setSchedule(next) { state = acNormalizeSchedule(next); },
      getSchedule() { return { enabled: state.enabled, timeZoneId: state.timeZoneId, holidayPolicy: state.holidayPolicy, rules: state.rules.map(r => ({ daysOfWeek: [...r.daysOfWeek], startTime: r.startTime, endTime: r.endTime })) }; },
      setReadOnly(ro) { readOnly = !!ro; }
    };
  }

  acClearChildren(container);
  const root = acEl('div', 'ac-editor-root');

  const enableLabel = acEl('label', 'ac-schedule-enable-label');
  const enableChk = acEl('input');
  enableChk.type = 'checkbox';
  enableLabel.appendChild(enableChk);
  enableLabel.appendChild(document.createTextNode(' 時間帯制限を有効にする'));
  root.appendChild(enableLabel);

  if (options.inheritanceNote) {
    root.appendChild(acEl('div', 'muted ac-editor-hint', options.inheritanceNote));
  }

  const body = acEl('div', 'ac-schedule-body');

  const tzRow = acEl('div', 'ac-schedule-tz-row');
  const tzLabel = acEl('label', 'ac-field-label', 'タイムゾーン (任意): ');
  const tzInput = acEl('input', 'ac-tz-input');
  tzInput.type = 'text';
  tzInput.placeholder = '例: Asia/Tokyo';
  tzLabel.appendChild(tzInput);
  tzRow.appendChild(tzLabel);
  tzRow.appendChild(acEl('span', 'muted ac-editor-hint', '空欄時はサーバーのローカル時刻を使用します。'));
  body.appendChild(tzRow);

  const holidayRow = acEl('div', 'ac-schedule-holiday-row');
  const holidayLabel = acEl('label', 'ac-field-label', '祝日の扱い: ');
  const holidaySelect = acEl('select', 'ac-holiday-policy-select');
  holidaySelect.setAttribute('aria-label', '祝日の扱い');
  AC_HOLIDAY_POLICIES.forEach(opt => {
    const o = acEl('option', '', opt.label);
    o.value = opt.val;
    holidaySelect.appendChild(o);
  });
  holidayLabel.appendChild(holidaySelect);
  holidayRow.appendChild(holidayLabel);
  holidayRow.appendChild(acEl('span', 'muted ac-editor-hint', '祝日判定にはサーバー設定「12. 祝日カレンダー設定」の内容が使用されます。'));
  body.appendChild(holidayRow);

  const daysRow = acEl('div', 'ac-schedule-days');
  const dayCheckboxes = new Map();
  AC_WEEKDAYS.forEach(w => {
    const chip = acEl('label', 'ac-schedule-day-chip');
    const chk = acEl('input');
    chk.type = 'checkbox';
    chk.checked = w.val >= 1 && w.val <= 5;
    chip.appendChild(chk);
    chip.appendChild(document.createTextNode(w.label));
    dayCheckboxes.set(w.val, chk);
    daysRow.appendChild(chip);
  });

  const btnWeekday = acEl('button', 'small', '平日');
  btnWeekday.type = 'button';
  btnWeekday.addEventListener('click', () => {
    AC_WEEKDAYS.forEach(w => { dayCheckboxes.get(w.val).checked = w.val >= 1 && w.val <= 5; });
    showErr('');
  });
  const btnAllDays = acEl('button', 'small', '毎日');
  btnAllDays.type = 'button';
  btnAllDays.addEventListener('click', () => {
    AC_WEEKDAYS.forEach(w => { dayCheckboxes.get(w.val).checked = true; });
    showErr('');
  });
  const btnClearDays = acEl('button', 'small', '解除');
  btnClearDays.type = 'button';
  btnClearDays.addEventListener('click', () => {
    AC_WEEKDAYS.forEach(w => { dayCheckboxes.get(w.val).checked = false; });
    showErr('');
  });
  daysRow.appendChild(btnWeekday);
  daysRow.appendChild(btnAllDays);
  daysRow.appendChild(btnClearDays);
  body.appendChild(daysRow);

  const timeRow = acEl('div', 'ac-schedule-time-row');
  const startLabel = acEl('label', 'ac-field-label', '開始時刻: ');
  const startInput = acEl('input', 'ac-time-input');
  startInput.type = 'text';
  startInput.maxLength = 5;
  startInput.placeholder = '09:00';
  startInput.value = '09:00';
  startLabel.appendChild(startInput);

  const endLabel = acEl('label', 'ac-field-label', '終了時刻: ');
  const endInput = acEl('input', 'ac-time-input');
  endInput.type = 'text';
  endInput.maxLength = 5;
  endInput.placeholder = '18:00';
  endInput.value = '18:00';
  endLabel.appendChild(endInput);

  const btnAllDay = acEl('button', 'small', '終日');
  btnAllDay.type = 'button';
  btnAllDay.setAttribute('aria-label', '開始時刻と終了時刻を終日に設定');
  btnAllDay.addEventListener('click', () => {
    if (readOnly || !state.enabled) return;
    startInput.value = '00:00';
    endInput.value = '24:00';
    showErr('');
  });

  const addWinBtn = acEl('button', 'small', '時間帯を追加');
  addWinBtn.type = 'button';
  timeRow.appendChild(startLabel);
  timeRow.appendChild(acEl('span', 'muted', '〜'));
  timeRow.appendChild(endLabel);
  timeRow.appendChild(btnAllDay);
  timeRow.appendChild(addWinBtn);
  body.appendChild(timeRow);

  body.appendChild(acEl('div', 'muted ac-editor-hint', 'HH:mm 形式で指定します。22:00 〜 06:00 の日またぎ指定および 24:00 指定に対応しています。最大 64 件まで登録できます。'));

  const errBox = acEl('div', 'ac-inline-error hidden');
  errBox.setAttribute('role', 'alert');
  body.appendChild(errBox);

  const listWrap = acEl('div', 'ac-rule-list');
  body.appendChild(listWrap);

  root.appendChild(body);
  container.appendChild(root);

  function showErr(msg) {
    if (!msg) {
      errBox.textContent = '';
      errBox.classList.add('hidden');
      return;
    }
    errBox.textContent = msg;
    errBox.classList.remove('hidden');
  }

  function applyStateToControls() {
    enableChk.disabled = readOnly;
    enableChk.checked = state.enabled;
    tzInput.value = state.timeZoneId;
    holidaySelect.value = state.holidayPolicy;
    const controlsDisabled = readOnly || !state.enabled;
    tzInput.disabled = controlsDisabled;
    holidaySelect.disabled = controlsDisabled;
    dayCheckboxes.forEach(chk => { chk.disabled = controlsDisabled; });
    btnWeekday.disabled = controlsDisabled;
    btnAllDays.disabled = controlsDisabled;
    btnClearDays.disabled = controlsDisabled;
    startInput.disabled = controlsDisabled;
    endInput.disabled = controlsDisabled;
    btnAllDay.disabled = controlsDisabled;
    addWinBtn.disabled = controlsDisabled;
    body.classList.toggle('is-disabled', !state.enabled);
  }

  function renderList() {
    acClearChildren(listWrap);
    if (state.rules.length === 0) {
      listWrap.appendChild(acEl('div', 'muted ac-empty-row', '時間帯ルールは未設定です。'));
      return;
    }
    state.rules.forEach((rule, idx) => {
      const row = acEl('div', 'ac-rule-row');
      row.appendChild(acEl('span', 'policy-badge policy-tone-allow', acFormatWeekdays(rule.daysOfWeek)));
      row.appendChild(acEl('code', 'ac-rule-cidr', `${rule.startTime} 〜 ${rule.endTime}`));
      const delBtn = acEl('button', 'small ac-rule-del-btn', '削除');
      delBtn.type = 'button';
      delBtn.disabled = readOnly || !state.enabled;
      delBtn.addEventListener('click', () => {
        if (readOnly || !state.enabled) return;
        state.rules.splice(idx, 1);
        showErr('');
        renderList();
      });
      row.appendChild(delBtn);
      listWrap.appendChild(row);
    });
  }

  enableChk.addEventListener('change', () => {
    state.enabled = enableChk.checked;
    showErr('');
    applyStateToControls();
    renderList();
  });

  tzInput.addEventListener('input', () => {
    state.timeZoneId = tzInput.value.trim();
  });

  holidaySelect.addEventListener('change', () => {
    state.holidayPolicy = acNormalizeHolidayPolicy(holidaySelect.value);
  });

  dayCheckboxes.forEach(chk => {
    chk.addEventListener('change', () => showErr(''));
  });
  startInput.addEventListener('input', () => showErr(''));
  endInput.addEventListener('input', () => showErr(''));

  addWinBtn.addEventListener('click', () => {
    if (readOnly || !state.enabled) return;
    showErr('');
    if (state.rules.length >= AC_MAX_SCHEDULE_RULES) {
      showErr('時間帯ルールは最大 64 件まで登録できます。');
      return;
    }
    const selectedDays = AC_WEEKDAYS.filter(w => dayCheckboxes.get(w.val).checked).map(w => w.val);
    if (selectedDays.length === 0) {
      showErr('曜日を 1 つ以上選択してください。');
      return;
    }
    const startTime = startInput.value.trim();
    const endTime = endInput.value.trim();
    if (!AC_START_TIME_RE.test(startTime)) {
      showErr('開始時刻は 00:00 〜 23:59 の HH:mm 形式で入力してください。');
      return;
    }
    if (!AC_END_TIME_RE.test(endTime)) {
      showErr('終了時刻は 00:00 〜 24:00 の HH:mm 形式で入力してください。');
      return;
    }
    if (startTime === endTime) {
      showErr('開始時刻と終了時刻には異なる時刻を指定してください。');
      return;
    }
    const selectedDaySet = new Set(selectedDays);
    const overlapDays = Array.from(new Set(
      state.rules
        .filter(r => r.startTime === startTime && r.endTime === endTime)
        .flatMap(r => r.daysOfWeek)
        .filter(d => selectedDaySet.has(d))
    )).sort((a, b) => a - b);
    if (overlapDays.length > 0) {
      showErr(`同一の曜日・時間帯 (${acFormatWeekdays(overlapDays)} ${startTime} 〜 ${endTime}) は既に登録されています。`);
      return;
    }
    state.rules.push({ daysOfWeek: selectedDays, startTime, endTime });
    renderList();
  });

  applyStateToControls();
  renderList();

  return {
    setSchedule(nextSchedule) {
      state = acNormalizeSchedule(nextSchedule);
      showErr('');
      applyStateToControls();
      renderList();
    },
    getSchedule() {
      return {
        enabled: !!state.enabled,
        timeZoneId: tzInput.value.trim(),
        holidayPolicy: acNormalizeHolidayPolicy(holidaySelect.value),
        rules: state.rules.map(r => ({
          daysOfWeek: [...r.daysOfWeek],
          startTime: r.startTime,
          endTime: r.endTime
        }))
      };
    },
    setReadOnly(nextReadOnly) {
      readOnly = !!nextReadOnly;
      applyStateToControls();
      renderList();
    }
  };
}

function getUserIpRulesEditor() {
  if (!acEditors.userIp) {
    acEditors.userIp = createIpRuleEditor('det-ip-rules-editor');
  }
  return acEditors.userIp;
}

function getUserScheduleEditor() {
  if (!acEditors.userSchedule) {
    acEditors.userSchedule = createScheduleEditor('det-schedule-editor', {
      inheritanceNote: '無効または未設定の場合、所属グループの時間帯設定を引き継ぎます。'
    });
  }
  return acEditors.userSchedule;
}

function getGroupIpRulesEditor() {
  if (!acEditors.groupIp) {
    acEditors.groupIp = createIpRuleEditor('grp-edit-ip-rules-editor');
  }
  return acEditors.groupIp;
}

function getGroupScheduleEditor() {
  if (!acEditors.groupSchedule) {
    acEditors.groupSchedule = createScheduleEditor('grp-edit-schedule-editor');
  }
  return acEditors.groupSchedule;
}

function getServerIpRulesEditor() {
  if (!acEditors.serverIp) {
    acEditors.serverIp = createIpRuleEditor('s-server-ip-rules-editor', {
      hint: 'サーバー全体の FTP 接続に適用される IPv4/IPv6 CIDR ルールです。拒否 (deny) ルールは許可 (allow) ルールより優先されます。最大 256 件まで登録できます。'
    });
  }
  return acEditors.serverIp;
}

/**
 * [formatGroupAccessSummary] グループ一覧行に表示するアクセス制御設定の要約文言を生成します。
 * @param {object} g - グループ DTO
 * @returns {string} 要約文字列
 */
function formatGroupAccessSummary(g) {
  const maxConn = Number(g?.maxConcurrentConnections || 0);
  const connText = maxConn > 0 ? `${maxConn}` : '無制限';
  const ipCount = Array.isArray(g?.ipAccessRules) ? g.ipAccessRules.length : 0;
  const sched = g?.accessSchedule;
  const schedRules = sched && Array.isArray(sched.rules) ? sched.rules.length : 0;
  const schedText = sched && sched.enabled ? `有効 (${schedRules} 件)` : '無効';
  return `同時接続上限: ${connText} / IP ルール: ${ipCount} 件 / 時間帯制限: ${schedText}`;
}

/**
 * [setGroupEditError] グループ詳細編集モーダル内のエラー表示を更新します。
 * @param {string} msg - 表示するエラー文字列 (空文字で非表示)
 * @returns {void} なし
 */
function setGroupEditError(msg) {
  const box = document.getElementById('grp-edit-error');
  if (!box) return;
  const text = String(msg || '').trim();
  box.textContent = text;
  box.classList.toggle('hidden', !text);
}

/**
 * [openGroupEditModal] 指定グループのアクセス制御詳細編集モーダルを開きます。
 * @param {string} groupId - 編集対象グループ ID
 * @returns {void} なし
 */
function openGroupEditModal(groupId) {
  const g = (Array.isArray(cachedGroups) ? cachedGroups : []).find(x => x.id === groupId);
  if (!g) return;
  acEditingGroupId = g.id;
  setGroupEditError('');
  const nameEl = document.getElementById('grp-edit-name');
  const descEl = document.getElementById('grp-edit-desc');
  const enabledEl = document.getElementById('grp-edit-enabled');
  const maxConnEl = document.getElementById('grp-edit-max-concurrent');
  const saveBtn = document.getElementById('btn-grp-edit-save');
  const canEdit = currentRole === 'Operator' || currentRole === 'SuperAdmin';

  if (nameEl) { nameEl.value = g.name || ''; nameEl.disabled = !canEdit; }
  if (descEl) { descEl.value = g.description || ''; descEl.disabled = !canEdit; }
  if (enabledEl) { enabledEl.checked = g.isEnabled !== false; enabledEl.disabled = !canEdit; }
  if (maxConnEl) { maxConnEl.value = String(g.maxConcurrentConnections ?? 0); maxConnEl.disabled = !canEdit; }
  if (saveBtn) saveBtn.disabled = !canEdit;

  const ipEd = getGroupIpRulesEditor();
  ipEd.setReadOnly(!canEdit);
  ipEd.setRules(g.ipAccessRules || []);

  const schedEd = getGroupScheduleEditor();
  schedEd.setReadOnly(!canEdit);
  schedEd.setSchedule(g.accessSchedule || null);

  document.getElementById('group-edit-modal')?.classList.remove('hidden');
}

/**
 * [closeGroupEditModal] グループ詳細編集モーダルを閉じます。
 * @returns {void} なし
 */
function closeGroupEditModal() {
  acEditingGroupId = null;
  setGroupEditError('');
  document.getElementById('group-edit-modal')?.classList.add('hidden');
}

/**
 * [saveGroupEditModal] グループ詳細編集モーダルの内容を PUT /api/v1/groups/{id} へ保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveGroupEditModal() {
  if (!acEditingGroupId) return;
  setGroupEditError('');
  const name = v('grp-edit-name').trim();
  if (!name) {
    setGroupEditError('グループ名を入力してください。');
    return;
  }
  const maxConnRaw = parseInt(v('grp-edit-max-concurrent') || '0', 10);
  const maxConcurrentConnections = Number.isFinite(maxConnRaw) ? Math.max(0, Math.min(10000, maxConnRaw)) : 0;
  const payload = {
    name,
    description: v('grp-edit-desc').trim(),
    isEnabled: !!document.getElementById('grp-edit-enabled')?.checked,
    maxConcurrentConnections,
    ipAccessRules: getGroupIpRulesEditor().getRules(),
    accessSchedule: getGroupScheduleEditor().getSchedule()
  };
  const r = await api(`/api/v1/groups/${encodeURIComponent(acEditingGroupId)}`, 'PUT', payload);
  if (!r.ok) {
    setGroupEditError(extractApiErrorList(r).join(' / ') || 'グループの保存に失敗しました。');
    return;
  }
  closeGroupEditModal();
  await loadUsers();
  await renderGroupModalTable(v('grp-user-select'));
  showGroupModalFeedback(`グループ '${name}' の設定を保存しました。`);
}

/**
 * [renderDashboardExpiringAlert] ダッシュボードスナップショットの期限件数に応じて警告バナーを更新します。
 * @param {object|null|undefined} srv - dashboard/snapshot の server オブジェクト
 * @returns {void} なし
 */
function renderDashboardExpiringAlert(srv) {
  const banner = document.getElementById('dash-expiring-alert');
  const textEl = document.getElementById('dash-expiring-alert-text');
  if (!banner || !textEl) return;
  const expiring = Number(srv?.expiringUsersCount || 0);
  const expired = Number(srv?.expiredUsersCount || 0);
  if (expiring <= 0 && expired <= 0) {
    banner.classList.add('hidden');
    textEl.textContent = '';
    return;
  }
  textEl.textContent = `有効期限切れ: ${expired} 件 / 期限間近: ${expiring} 件の FTP アカウントがあります。`;
  banner.classList.remove('hidden');
}

/**
 * [openExpiringUsersModal] 期限切れ・期限間近の FTP アカウント一覧を取得し、モーダルへ安全に描画します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function openExpiringUsersModal() {
  const modal = document.getElementById('expiring-users-modal');
  const errBox = document.getElementById('expiring-users-error');
  const tbody = document.getElementById('expiring-users-tbody');
  if (!modal || !tbody) return;

  if (errBox) {
    errBox.textContent = '';
    errBox.classList.add('hidden');
  }
  acClearChildren(tbody);
  const loadingTr = acEl('tr');
  const loadingTd = acEl('td', 'muted', '読み込み中...');
  loadingTd.colSpan = 4;
  loadingTr.appendChild(loadingTd);
  tbody.appendChild(loadingTr);
  modal.classList.remove('hidden');

  const r = await api('/api/v1/ftp-users/expiring');
  acClearChildren(tbody);
  if (!r.ok) {
    if (errBox) {
      errBox.textContent = extractApiError(r) || '対象アカウント一覧の取得に失敗しました。';
      errBox.classList.remove('hidden');
    }
    return;
  }
  const items = Array.isArray(r.data) ? r.data : [];
  if (items.length === 0) {
    const emptyTr = acEl('tr');
    const emptyTd = acEl('td', 'muted', '該当するアカウントはありません。');
    emptyTd.colSpan = 4;
    emptyTr.appendChild(emptyTd);
    tbody.appendChild(emptyTr);
    return;
  }

  items.forEach(item => {
    const tr = acEl('tr');

    const tdUser = acEl('td', '', String(item.username || '-'));
    tdUser.setAttribute('data-label', 'ユーザー名');

    const expDisplay = typeof formatDateTimeYmdHm === 'function' && item.expiresAtUtc
      ? formatDateTimeYmdHm(item.expiresAtUtc)
      : String(item.expiresAtUtc || '-');
    const tdExp = acEl('td', '', expDisplay);
    tdExp.setAttribute('data-label', '有効期限');

    const rem = Number(item.remainingDays ?? 0);
    const remText = rem < 0 ? `${Math.abs(rem)} 日超過` : `${rem} 日`;
    const tdRem = acEl('td', '', remText);
    tdRem.setAttribute('data-label', '残り日数');

    const isExpired = String(item.status || '').toLowerCase() === 'expired';
    const tdStatus = acEl('td');
    tdStatus.setAttribute('data-label', '状態');
    const badge = acEl(
      'span',
      isExpired ? 'policy-badge policy-tone-deny' : 'health-badge health-warn',
      isExpired ? '期限切れ' : '期限間近'
    );
    tdStatus.appendChild(badge);

    tr.appendChild(tdUser);
    tr.appendChild(tdExp);
    tr.appendChild(tdRem);
    tr.appendChild(tdStatus);
    tbody.appendChild(tr);
  });
}

/**
 * [closeExpiringUsersModal] 期限切れ・期限間近アカウント一覧モーダルを閉じます。
 * @returns {void} なし
 */
function closeExpiringUsersModal() {
  document.getElementById('expiring-users-modal')?.classList.add('hidden');
}

/**
 * [initAccessControlUi] アクセス制御関連ボタンのイベントリスナーとエディターを初期化します。
 * @returns {void} なし
 */
function initAccessControlUi() {
  document.getElementById('btn-dash-expiring-view')?.addEventListener('click', () => {
    void openExpiringUsersModal();
  });
  document.getElementById('btn-expiring-modal-close')?.addEventListener('click', closeExpiringUsersModal);
  document.getElementById('btn-grp-edit-cancel')?.addEventListener('click', closeGroupEditModal);
  document.getElementById('btn-grp-edit-save')?.addEventListener('click', () => {
    void saveGroupEditModal();
  });
}

document.addEventListener('DOMContentLoaded', initAccessControlUi);

