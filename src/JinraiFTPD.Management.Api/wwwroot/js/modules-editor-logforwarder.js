/**
 * @file modules-editor-logforwarder.js
 * @description SIEM & ログ転送モジュール (jinrai.observability.logforwarder) 専用設定フォーム構築
 * @author momo-i
 * @created 2026-12-26
 * @updated 2026-12-26
 */

/**
 * [LOG_FORWARDER_FIELD_HELP] SIEM & ログ転送モジュールの日本語ラベル・ヘルプツールチップ定義マップです。
 */
const LOG_FORWARDER_FIELD_HELP = {
  serverName: { label: '送信元サーバー名 (任意)', help: '転送イベントに含めるサーバー識別名です。空欄の場合はホストの既定名が使用されます。' },
  minSeverity: { label: '最小重要度', help: '転送対象とする最小のイベント重要度です。指定したレベル以上のイベントのみ転送します。' },
  events: { label: '転送対象イベント', help: 'Syslog / SIEM HTTP / Windows イベントログへ転送するイベント種別を選択します。' },
  queueCapacity: { label: '内部キュー容量', help: '非同期転送用チャネルの最大保持件数です。64〜65536 で指定でき、既定値は 4096 です。' },
  syslogEnabled: { label: 'Syslog 転送を有効にする', help: 'RFC 5424 / CEF / JSON 形式で外部 Syslog サーバーへ非同期送信します。' },
  syslogProtocol: { label: 'Syslog 転送プロトコル', help: '通常は暗号化される TLS (既定ポート 6514) を選択してください。TCP / UDP は平文許可フラグが必要です。' },
  syslogHost: { label: 'Syslog 接続先ホスト', help: 'Syslog サーバーのホスト名または IP アドレスです。例: syslog.example.com。' },
  syslogPort: { label: 'Syslog 接続先ポート', help: 'Syslog サーバーの待受ポート番号です。1〜65535 で指定でき、既定値は TLS が 6514、TCP / UDP が 514 です。' },
  syslogFormat: { label: 'Syslog 出力フォーマット', help: 'RFC 5424、CEF (Common Event Format)、または RFC 5424 ヘッダー付き JSON から選択します。' },
  syslogFacility: { label: 'Syslog Facility', help: 'RFC 5424 Facility 番号です。0〜23 で指定でき、既定値は 16 (local0) です。' },
  syslogAppName: { label: 'Syslog アプリ名 (APP-NAME)', help: 'RFC 5424 ヘッダーに出力する識別子です。1〜48 文字の空白なし印字可能 ASCII 文字で指定します。' },
  syslogOctetCounting: { label: 'RFC 6587 オクテットカウントを使用する', help: 'TCP / TLS 送信時にメッセージ長を先頭に付与して安全にフレーミングします。オフの場合は改行区切りで送信します。' },
  allowPlaintextSyslog: { label: '平文 Syslog (TCP / UDP) を許可する (非推奨)', help: '暗号化なしの TCP / UDP 転送を許可します。本番環境ではオフにして TLS を使用してください。' },
  syslogAllowUntrusted: { label: '自己署名・未検証の TLS 証明書を許可する', help: 'Syslog TLS 接続で証明書検証をスキップします。検証環境以外での有効化は非推奨です。' },
  syslogTimeout: { label: 'Syslog 送信タイムアウト (秒)', help: 'Syslog サーバーへの接続および送信を待つ最大秒数です。1〜60 秒で指定でき、既定値は 5 秒です。' },
  siemEnabled: { label: 'SIEM HTTP 転送を有効にする', help: 'SIEM の HTTP(S) 受信エンドポイントへ非同期バッチ送信します。' },
  siemUrl: { label: 'SIEM エンドポイント URL', help: 'イベント送信先の URL です。本番環境では https:// を指定してください。' },
  siemAuthMode: { label: 'SIEM 認証方式', help: 'なし、Bearer トークン、Splunk HEC、またはカスタムヘッダー認証から選択します。' },
  siemAuthHeader: { label: 'カスタム認証ヘッダー名', help: '認証方式が「カスタムヘッダー」の場合に使用する HTTP ヘッダー名です。例: X-API-Key。' },
  siemAuthToken: { label: '認証トークン / シークレット (任意)', help: 'Bearer / Splunk HEC / カスタムヘッダーで送信するトークンです。保存時はマスク表示され、変更時のみ入力します。' },
  siemPayloadFormat: { label: 'ペイロード形式', help: 'JSON 配列、NDJSON、または Splunk HEC JSON イベント形式から選択します。' },
  siemBatchSize: { label: '最大バッチ件数', help: '1 回の HTTP リクエストで送信する最大件数です。1〜500 で指定でき、既定値は 50 です。' },
  siemFlushInterval: { label: 'フラッシュ間隔 (秒)', help: 'バッチ件数に満たない場合に自動送信する周期です。1〜60 秒で指定でき、既定値は 5 秒です。' },
  siemTimeout: { label: 'SIEM 送信タイムアウト (秒)', help: 'SIEM HTTP エンドポイントの応答を待つ最大秒数です。1〜60 秒で指定でき、既定値は 10 秒です。' },
  allowPlaintextHttp: { label: '平文 HTTP 接続を許可する (開発・検証用)', help: '開発・検証向けに暗号化なしの http:// URL を許可します。本番環境ではオフを推奨します。' },
  winLogEnabled: { label: 'Windows イベントログ出力を有効にする', help: 'Windows 環境の Application イベントログへ advapi32.dll 経由で記録します。Linux 環境では安全にスキップされます。' },
  winLogSource: { label: 'イベントソース名', help: 'Windows イベントログに記録するソース識別名です。1〜64 文字の英数字・ハイフン・アンダースコアで指定します。' },
};

/**
 * [createLogForwarderSectionBox] 編集フォーム内のセクション見出し・コンテナ要素を生成します。
 * @param {HTMLElement} panel - 追加先パネル要素
 * @param {string} titleText - セクション見出し
 * @returns {HTMLDivElement} セクション本体コンテナ
 */
function createLogForwarderSectionBox(panel, titleText) {
  const box = document.createElement('div');
  box.style.marginTop = '12px';
  box.style.padding = '10px';
  box.style.borderRadius = '6px';
  box.style.border = '1px solid #334155';
  box.style.background = 'rgba(15,23,42,0.55)';

  const heading = document.createElement('div');
  heading.style.fontSize = '13px';
  heading.style.fontWeight = '700';
  heading.style.color = '#7dd3fc';
  heading.style.marginBottom = '8px';
  heading.textContent = titleText;
  box.appendChild(heading);

  panel.appendChild(box);
  return box;
}

/**
 * [buildLogForwarderModuleEditorFields] SIEM & ログ転送モジュール専用の設定入力欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function, makeInput: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 * @note すべての動的文字列描画に textContent / createTextNode のみを使用します。
 */
function buildLogForwarderModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl, makeInput } = ui;
  const h = LOG_FORWARDER_FIELD_HELP;

  const defaultEvents = ['LoginSuccess', 'LoginFailed', 'FileTransfer', 'FileChange', 'Security', 'Audit'];
  const serverNameInit = String(getModuleSettingValue(effectiveSettings, 'ServerName', '') ?? '');
  const minSevInit = String(getModuleSettingValue(effectiveSettings, 'MinimumSeverity', 'Info') ?? 'Info');
  const queueCapInit = Number(getModuleSettingValue(effectiveSettings, 'QueueCapacity', 4096)) || 4096;
  const rawEvents = getModuleSettingValue(effectiveSettings, 'Events', defaultEvents);
  const eventsInit = Array.isArray(rawEvents) ? rawEvents.map(e => String(e)) : defaultEvents;

  const syslogEnabledInit = Boolean(getModuleSettingValue(effectiveSettings, 'SyslogEnabled', false));
  const syslogProtoInit = String(getModuleSettingValue(effectiveSettings, 'SyslogProtocol', 'Tls') ?? 'Tls');
  const syslogHostInit = String(getModuleSettingValue(effectiveSettings, 'SyslogHost', '') ?? '');
  const syslogPortInit = Number(getModuleSettingValue(effectiveSettings, 'SyslogPort', 6514)) || 6514;
  const syslogFormatInit = String(getModuleSettingValue(effectiveSettings, 'SyslogFormat', 'Rfc5424') ?? 'Rfc5424');
  const syslogFacilityInit = getModuleSettingValue(effectiveSettings, 'SyslogFacility', 16);
  const syslogFacilityNum = Number.isFinite(Number(syslogFacilityInit)) ? Number(syslogFacilityInit) : 16;
  const syslogAppNameInit = String(getModuleSettingValue(effectiveSettings, 'SyslogAppName', 'jinraiftpd') ?? 'jinraiftpd');
  const syslogOctetInit = Boolean(getModuleSettingValue(effectiveSettings, 'SyslogUseOctetCounting', true));
  const allowPlainSyslogInit = Boolean(getModuleSettingValue(effectiveSettings, 'AllowPlaintextSyslog', false));
  const syslogUntrustedInit = Boolean(getModuleSettingValue(effectiveSettings, 'SyslogAllowUntrustedCertificate', false));
  const syslogTimeoutInit = Number(getModuleSettingValue(effectiveSettings, 'SyslogTimeoutSeconds', 5)) || 5;

  const siemEnabledInit = Boolean(getModuleSettingValue(effectiveSettings, 'SiemHttpEnabled', false));
  const siemUrlInit = String(getModuleSettingValue(effectiveSettings, 'SiemEndpointUrl', '') ?? '');
  const siemAuthModeInit = String(getModuleSettingValue(effectiveSettings, 'SiemAuthMode', 'None') ?? 'None');
  const siemAuthHeaderInit = String(getModuleSettingValue(effectiveSettings, 'SiemAuthHeaderName', 'X-API-Key') ?? 'X-API-Key');
  const siemTokenInit = String(getModuleSettingValue(effectiveSettings, 'SiemAuthToken', '') ?? '');
  const hasExistingToken = siemTokenInit === '********';
  const siemPayloadInit = String(getModuleSettingValue(effectiveSettings, 'SiemPayloadFormat', 'JsonArray') ?? 'JsonArray');
  const siemBatchInit = Number(getModuleSettingValue(effectiveSettings, 'SiemMaxBatchSize', 50)) || 50;
  const siemFlushInit = Number(getModuleSettingValue(effectiveSettings, 'SiemFlushIntervalSeconds', 5)) || 5;
  const siemTimeoutInit = Number(getModuleSettingValue(effectiveSettings, 'SiemTimeoutSeconds', 10)) || 10;
  const allowPlainHttpInit = Boolean(getModuleSettingValue(effectiveSettings, 'AllowPlaintextHttp', false));

  const winLogEnabledInit = Boolean(getModuleSettingValue(effectiveSettings, 'WindowsEventLogEnabled', false));
  const winLogSourceInit = String(getModuleSettingValue(effectiveSettings, 'WindowsEventSourceName', 'JinraiFTPD') ?? 'JinraiFTPD');

  // 1. 共通設定
  const commonBox = createLogForwarderSectionBox(panel, '共通設定・対象イベント');
  const serverNameInput = makeInput('text', serverNameInit, '未指定時はホスト既定名');
  addLabeledControl(commonBox, h.serverName.label, serverNameInput, null, h.serverName.help);

  const sevSel = document.createElement('select');
  sevSel.className = 'module-full-control';
  for (const [val, label] of [
    ['Info', 'Info (すべて)'],
    ['Notice', 'Notice 以上'],
    ['Warning', 'Warning 以上'],
    ['Error', 'Error のみ'],
  ]) {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    sevSel.appendChild(opt);
  }
  sevSel.value = minSevInit;
  addLabeledControl(commonBox, h.minSeverity.label, sevSel, null, h.minSeverity.help);

  const evWrap = document.createElement('div');
  evWrap.className = 'module-field-row';
  const evLblRow = document.createElement('div');
  evLblRow.className = 'module-field-label-row';
  const evLbl = document.createElement('span');
  evLbl.className = 'module-field-label';
  evLbl.textContent = h.events.label;
  evLblRow.appendChild(evLbl);
  evLblRow.appendChild(createFieldHelpTooltip(h.events.label, h.events.help));
  evWrap.appendChild(evLblRow);

  const eventDefs = [
    { value: 'LoginSuccess', label: 'ログイン成功' },
    { value: 'LoginFailed', label: 'ログイン失敗' },
    { value: 'FileTransfer', label: 'ファイル転送' },
    { value: 'FileChange', label: 'ファイル削除・変更' },
    { value: 'Security', label: 'セキュリティ・マルウェア検知' },
    { value: 'Audit', label: '監査イベント' },
  ];
  const evGrid = document.createElement('div');
  evGrid.className = 'module-events-grid';
  const eventCheckboxes = [];
  for (const def of eventDefs) {
    const lbl = document.createElement('label');
    const chk = document.createElement('input');
    chk.type = 'checkbox';
    chk.checked = eventsInit.some(x => x.toLowerCase() === def.value.toLowerCase());
    lbl.appendChild(chk);
    lbl.appendChild(document.createTextNode(def.label));
    evGrid.appendChild(lbl);
    eventCheckboxes.push({ value: def.value, chk });
  }
  evWrap.appendChild(evGrid);
  commonBox.appendChild(evWrap);

  const queueInput = makeInput('number', queueCapInit);
  queueInput.min = '64';
  queueInput.max = '65536';
  addLabeledControl(commonBox, h.queueCapacity.label, queueInput, null, h.queueCapacity.help);

  // 2. Syslog 設定
  const syslogBox = createLogForwarderSectionBox(panel, 'Syslog 転送');
  const syslogEnabledRow = createCheckRowWithHelp(h.syslogEnabled.label, h.syslogEnabled.help, syslogEnabledInit);
  syslogBox.appendChild(syslogEnabledRow.rowEl);

  let syslogPortUserEdited = syslogPortInit !== 6514 && syslogPortInit !== 514;
  const syslogProtoSel = document.createElement('select');
  syslogProtoSel.className = 'module-full-control';
  for (const [val, label] of [
    ['Tls', 'TLS (推奨・既定ポート 6514)'],
    ['Tcp', 'TCP (平文・既定ポート 514)'],
    ['Udp', 'UDP (平文・既定ポート 514)'],
  ]) {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    syslogProtoSel.appendChild(opt);
  }
  syslogProtoSel.value = syslogProtoInit;
  addLabeledControl(syslogBox, h.syslogProtocol.label, syslogProtoSel, null, h.syslogProtocol.help);

  const syslogHostInput = makeInput('text', syslogHostInit, 'syslog.example.com');
  addLabeledControl(syslogBox, h.syslogHost.label, syslogHostInput, null, h.syslogHost.help);

  const syslogPortInput = makeInput('number', syslogPortInit);
  syslogPortInput.min = '1';
  syslogPortInput.max = '65535';
  syslogPortInput.addEventListener('input', () => { syslogPortUserEdited = true; });
  addLabeledControl(syslogBox, h.syslogPort.label, syslogPortInput, null, h.syslogPort.help);

  syslogProtoSel.addEventListener('change', () => {
    if (!syslogPortUserEdited) {
      syslogPortInput.value = syslogProtoSel.value === 'Tls' ? '6514' : '514';
    }
  });

  const syslogFormatSel = document.createElement('select');
  syslogFormatSel.className = 'module-full-control';
  for (const [val, label] of [
    ['Rfc5424', 'RFC 5424 (推奨)'],
    ['Cef', 'CEF (Common Event Format)'],
    ['Json', 'JSON (RFC 5424 ヘッダー付き)'],
  ]) {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    syslogFormatSel.appendChild(opt);
  }
  syslogFormatSel.value = syslogFormatInit;
  addLabeledControl(syslogBox, h.syslogFormat.label, syslogFormatSel, null, h.syslogFormat.help);

  const syslogFacilityInput = makeInput('number', syslogFacilityNum);
  syslogFacilityInput.min = '0';
  syslogFacilityInput.max = '23';
  addLabeledControl(syslogBox, h.syslogFacility.label, syslogFacilityInput, null, h.syslogFacility.help);

  const syslogAppInput = makeInput('text', syslogAppNameInit, 'jinraiftpd');
  addLabeledControl(syslogBox, h.syslogAppName.label, syslogAppInput, null, h.syslogAppName.help);

  const syslogOctetRow = createCheckRowWithHelp(h.syslogOctetCounting.label, h.syslogOctetCounting.help, syslogOctetInit);
  syslogBox.appendChild(syslogOctetRow.rowEl);

  const allowPlainSyslogRow = createCheckRowWithHelp(
    h.allowPlaintextSyslog.label,
    h.allowPlaintextSyslog.help,
    allowPlainSyslogInit,
    { denyLabel: '平文拒否', allowLabel: '平文許可' }
  );
  syslogBox.appendChild(allowPlainSyslogRow.rowEl);

  const syslogUntrustedRow = createCheckRowWithHelp(
    h.syslogAllowUntrusted.label,
    h.syslogAllowUntrusted.help,
    syslogUntrustedInit,
    { denyLabel: '未検証拒否', allowLabel: '未検証許可' }
  );
  syslogBox.appendChild(syslogUntrustedRow.rowEl);

  const syslogTimeoutInput = makeInput('number', syslogTimeoutInit);
  syslogTimeoutInput.min = '1';
  syslogTimeoutInput.max = '60';
  addLabeledControl(syslogBox, h.syslogTimeout.label, syslogTimeoutInput, null, h.syslogTimeout.help);

  // 3. SIEM HTTP 設定
  const siemBox = createLogForwarderSectionBox(panel, 'SIEM HTTP 転送');
  const siemEnabledRow = createCheckRowWithHelp(h.siemEnabled.label, h.siemEnabled.help, siemEnabledInit);
  siemBox.appendChild(siemEnabledRow.rowEl);

  const siemUrlInput = makeInput('text', siemUrlInit, 'https://siem.example.com/services/collector/event');
  addLabeledControl(siemBox, h.siemUrl.label, siemUrlInput, null, h.siemUrl.help);

  const siemAuthModeSel = document.createElement('select');
  siemAuthModeSel.className = 'module-full-control';
  for (const [val, label] of [
    ['None', '認証なし'],
    ['Bearer', 'Bearer トークン'],
    ['SplunkHec', 'Splunk HEC'],
    ['CustomHeader', 'カスタムヘッダー'],
  ]) {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    siemAuthModeSel.appendChild(opt);
  }
  siemAuthModeSel.value = siemAuthModeInit;
  addLabeledControl(siemBox, h.siemAuthMode.label, siemAuthModeSel, null, h.siemAuthMode.help);

  const siemAuthHeaderInput = makeInput('text', siemAuthHeaderInit, 'X-API-Key');
  addLabeledControl(siemBox, h.siemAuthHeader.label, siemAuthHeaderInput, null, h.siemAuthHeader.help);

  const siemTokenField = createSecretFieldGroup(siemBox, {
    labelText: h.siemAuthToken.label,
    helpText: h.siemAuthToken.help,
    hasExisting: hasExistingToken,
    placeholderWhenExisting: '変更する場合のみ新しいトークンを入力',
    placeholderWhenEmpty: '任意(認証トークン)',
    clearLabelText: 'トークンをクリア',
    addLabeledControl,
    makeInput,
  });

  const siemPayloadSel = document.createElement('select');
  siemPayloadSel.className = 'module-full-control';
  for (const [val, label] of [
    ['JsonArray', 'JSON 配列'],
    ['Ndjson', 'NDJSON (改行区切り JSON)'],
    ['SplunkHecJson', 'Splunk HEC JSON'],
  ]) {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    siemPayloadSel.appendChild(opt);
  }
  siemPayloadSel.value = siemPayloadInit;
  addLabeledControl(siemBox, h.siemPayloadFormat.label, siemPayloadSel, null, h.siemPayloadFormat.help);

  const siemBatchInput = makeInput('number', siemBatchInit);
  siemBatchInput.min = '1';
  siemBatchInput.max = '500';
  addLabeledControl(siemBox, h.siemBatchSize.label, siemBatchInput, null, h.siemBatchSize.help);

  const siemFlushInput = makeInput('number', siemFlushInit);
  siemFlushInput.min = '1';
  siemFlushInput.max = '60';
  addLabeledControl(siemBox, h.siemFlushInterval.label, siemFlushInput, null, h.siemFlushInterval.help);

  const siemTimeoutInput = makeInput('number', siemTimeoutInit);
  siemTimeoutInput.min = '1';
  siemTimeoutInput.max = '60';
  addLabeledControl(siemBox, h.siemTimeout.label, siemTimeoutInput, null, h.siemTimeout.help);

  const allowPlainHttpRow = createCheckRowWithHelp(
    h.allowPlaintextHttp.label,
    h.allowPlaintextHttp.help,
    allowPlainHttpInit,
    { denyLabel: '平文拒否', allowLabel: '平文許可' }
  );
  siemBox.appendChild(allowPlainHttpRow.rowEl);

  // 4. Windows イベントログ設定
  const winBox = createLogForwarderSectionBox(panel, 'Windows イベントログ出力');
  const winEnabledRow = createCheckRowWithHelp(h.winLogEnabled.label, h.winLogEnabled.help, winLogEnabledInit);
  winBox.appendChild(winEnabledRow.rowEl);

  const winNote = document.createElement('div');
  winNote.className = 'module-field-hint';
  winNote.textContent = 'Windows 環境のみ利用可能です。Linux 環境では有効にしても安全にスキップされます。';
  winBox.appendChild(winNote);

  const winSourceInput = makeInput('text', winLogSourceInit, 'JinraiFTPD');
  addLabeledControl(winBox, h.winLogSource.label, winSourceInput, null, h.winLogSource.help);

  return {
    collectSettings: () => {
      const parseIntOr = (raw, fallback) => {
        const n = Number.parseInt(String(raw ?? ''), 10);
        return Number.isFinite(n) ? n : fallback;
      };
      return {
        ServerName: serverNameInput.value.trim(),
        MinimumSeverity: sevSel.value,
        Events: eventCheckboxes.filter(x => x.chk.checked).map(x => x.value),
        QueueCapacity: parseIntOr(queueInput.value, queueCapInit),
        SyslogEnabled: syslogEnabledRow.chkEl.checked,
        SyslogProtocol: syslogProtoSel.value,
        SyslogHost: syslogHostInput.value.trim(),
        SyslogPort: parseIntOr(syslogPortInput.value, syslogPortInit),
        SyslogFormat: syslogFormatSel.value,
        SyslogFacility: parseIntOr(syslogFacilityInput.value, syslogFacilityNum),
        SyslogAppName: syslogAppInput.value.trim() || 'jinraiftpd',
        SyslogUseOctetCounting: syslogOctetRow.chkEl.checked,
        AllowPlaintextSyslog: allowPlainSyslogRow.chkEl.checked,
        SyslogAllowUntrustedCertificate: syslogUntrustedRow.chkEl.checked,
        SyslogTimeoutSeconds: parseIntOr(syslogTimeoutInput.value, syslogTimeoutInit),
        SiemHttpEnabled: siemEnabledRow.chkEl.checked,
        SiemEndpointUrl: siemUrlInput.value.trim(),
        SiemAuthMode: siemAuthModeSel.value,
        SiemAuthHeaderName: siemAuthHeaderInput.value.trim() || 'X-API-Key',
        SiemAuthToken: siemTokenField.resolveValue(),
        SiemPayloadFormat: siemPayloadSel.value,
        SiemMaxBatchSize: parseIntOr(siemBatchInput.value, siemBatchInit),
        SiemFlushIntervalSeconds: parseIntOr(siemFlushInput.value, siemFlushInit),
        SiemTimeoutSeconds: parseIntOr(siemTimeoutInput.value, siemTimeoutInit),
        AllowPlaintextHttp: allowPlainHttpRow.chkEl.checked,
        WindowsEventLogEnabled: winEnabledRow.chkEl.checked,
        WindowsEventSourceName: winSourceInput.value.trim() || 'JinraiFTPD',
      };
    },
    resetFields: () => {
      serverNameInput.value = serverNameInit;
      sevSel.value = minSevInit;
      queueInput.value = String(queueCapInit);
      for (const item of eventCheckboxes) {
        item.chk.checked = eventsInit.some(x => x.toLowerCase() === item.value.toLowerCase());
      }
      syslogEnabledRow.chkEl.checked = syslogEnabledInit;
      syslogProtoSel.value = syslogProtoInit;
      syslogHostInput.value = syslogHostInit;
      syslogPortInput.value = String(syslogPortInit);
      syslogPortUserEdited = syslogPortInit !== 6514 && syslogPortInit !== 514;
      syslogFormatSel.value = syslogFormatInit;
      syslogFacilityInput.value = String(syslogFacilityNum);
      syslogAppInput.value = syslogAppNameInit;
      syslogOctetRow.chkEl.checked = syslogOctetInit;
      allowPlainSyslogRow.chkEl.checked = allowPlainSyslogInit;
      allowPlainSyslogRow.syncTone();
      syslogUntrustedRow.chkEl.checked = syslogUntrustedInit;
      syslogUntrustedRow.syncTone();
      syslogTimeoutInput.value = String(syslogTimeoutInit);
      siemEnabledRow.chkEl.checked = siemEnabledInit;
      siemUrlInput.value = siemUrlInit;
      siemAuthModeSel.value = siemAuthModeInit;
      siemAuthHeaderInput.value = siemAuthHeaderInit;
      siemTokenField.reset();
      siemPayloadSel.value = siemPayloadInit;
      siemBatchInput.value = String(siemBatchInit);
      siemFlushInput.value = String(siemFlushInit);
      siemTimeoutInput.value = String(siemTimeoutInit);
      allowPlainHttpRow.chkEl.checked = allowPlainHttpInit;
      allowPlainHttpRow.syncTone();
      winEnabledRow.chkEl.checked = winLogEnabledInit;
      winSourceInput.value = winLogSourceInit;
    },
  };
}

