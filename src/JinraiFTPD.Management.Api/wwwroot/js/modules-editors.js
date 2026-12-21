/**
 * @file modules-editors.js
 * @description モジュール設定ビューア・シークレット共通入力欄・Webhook / ClamAV / S3 / LDAP 専用編集フォーム構築
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-21
 */

/**
 * [formatModuleStateBadge] モジュール稼働状態文字列に応じたバッジ表示文言と配色を返します。
 * @param {string} state - モジュール状態('Enabled'|'Disabled'|'Error')
 * @returns {{ label: string, bg: string, border: string, color: string }} バッジ装飾情報
 */
function formatModuleStateBadge(state) {
  const normalized = String(state || '').toLowerCase();
  if (normalized === 'enabled') {
    return { label: '有効 (Enabled)', bg: 'rgba(6,78,59,0.55)', border: '#22c55e', color: '#86efac' };
  }
  if (normalized === 'error') {
    return { label: '異常 (Error)', bg: 'rgba(127,29,29,0.55)', border: '#ef4444', color: '#fecaca' };
  }
  return { label: '無効 (Disabled)', bg: 'rgba(30,41,59,0.85)', border: '#64748b', color: '#cbd5e1' };
}

/**
 * [createModuleSettingsViewerElement] 汎用的な折りたたみ可能設定 JSON プレビュー DOM 要素を構築します。
 * @param {object|null|undefined} settings - マスク済みモジュール設定オブジェクト
 * @returns {HTMLElement} 生成されたプレビュー要素
 */
function createModuleSettingsViewerElement(settings) {
  const hasSettings = settings && typeof settings === 'object' && !Array.isArray(settings) && Object.keys(settings).length > 0;
  if (!hasSettings) {
    const emptyNote = document.createElement('div');
    emptyNote.className = 'muted';
    emptyNote.style.fontSize = '12px';
    emptyNote.textContent = '設定項目なし';
    return emptyNote;
  }

  const details = document.createElement('details');
  details.style.marginTop = '8px';

  const summary = document.createElement('summary');
  summary.style.cursor = 'pointer';
  summary.style.fontSize = '12px';
  summary.style.fontWeight = '600';
  summary.style.color = '#7dd3fc';
  summary.textContent = 'モジュール設定を表示(機密値はマスク済み)';
  details.appendChild(summary);

  const pre = document.createElement('pre');
  pre.style.margin = '8px 0 0 0';
  pre.style.padding = '10px';
  pre.style.borderRadius = '6px';
  pre.style.border = '1px solid #334155';
  pre.style.background = '#020617';
  pre.style.color = '#e2e8f0';
  pre.style.fontSize = '12px';
  pre.style.overflowX = 'auto';
  pre.style.whiteSpace = 'pre-wrap';
  pre.style.wordBreak = 'break-word';
  pre.textContent = JSON.stringify(settings, null, 2);
  details.appendChild(pre);

  return details;
}

/**
 * [getModuleSettingValue] モジュール設定オブジェクトから大文字・小文字を区別せず指定キーの値を取得します。
 * @param {object|null|undefined} settings - 設定オブジェクト
 * @param {string} key - 検索する設定キー名
 * @param {unknown} [fallback] - 未定義時の既定値
 * @returns {unknown} 見つかった設定値または既定値
 */
function getModuleSettingValue(settings, key, fallback) {
  if (!settings || typeof settings !== 'object' || Array.isArray(settings)) {
    return fallback;
  }
  if (Object.prototype.hasOwnProperty.call(settings, key)) {
    return settings[key];
  }
  const lowerKey = String(key || '').toLowerCase();
  for (const k of Object.keys(settings)) {
    if (k.toLowerCase() === lowerKey) {
      return settings[k];
    }
  }
  return fallback;
}

/**
 * [formatLdapGroupMappingText] GroupMapping オブジェクトを「外部グループ名またはDN => JinraiFTPDグループ名」形式の複数行テキストへ変換します。
 * @param {object|null|undefined} mappingObj - マッピング辞書オブジェクト
 * @returns {string} 改行区切りテキスト
 */
function formatLdapGroupMappingText(mappingObj) {
  if (!mappingObj || typeof mappingObj !== 'object' || Array.isArray(mappingObj)) {
    return '';
  }
  const lines = [];
  for (const [k, v] of Object.entries(mappingObj)) {
    const key = String(k || '').trim();
    const val = String(v || '').trim();
    if (key && val) {
      lines.push(`${key} => ${val}`);
    }
  }
  return lines.join('\n');
}

/**
 * [parseLdapGroupMappingText] 「=>」区切りの複数行テキストを GroupMapping オブジェクトへ変換・検証します。
 * @param {string} rawText - 入力テキスト
 * @returns {Record<string, string>} 検証済みマッピング辞書
 * @note DN に '=' が含まれるケースを安全に扱うため '=>' を区切り子とします。
 */
function parseLdapGroupMappingText(rawText) {
  const result = {};
  const lines = String(rawText || '').split(/\r?\n/);
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i].trim();
    if (!line) continue;
    const sepIdx = line.indexOf('=>');
    if (sepIdx < 0) {
      throw new Error(`GroupMapping ${i + 1} 行目の形式が不正です。「外部グループ名またはDN => JinraiFTPDグループ名」形式で入力してください。`);
    }
    const source = line.slice(0, sepIdx).trim();
    const target = line.slice(sepIdx + 2).trim();
    if (!source || !target) {
      throw new Error(`GroupMapping ${i + 1} 行目では「=>」の左右両方にグループ名または DN を指定してください。`);
    }
    result[source] = target;
  }
  return result;
}

/**
 * [parseLdapRequiredGroupsText] 改行区切りの必須グループテキストを重複除去済み配列へ変換します。
 * @param {string} rawText - 入力テキスト
 * @returns {string[]} 必須グループ配列
 */
function parseLdapRequiredGroupsText(rawText) {
  const groups = [];
  const seen = new Set();
  for (const raw of String(rawText || '').split(/\r?\n/)) {
    const trimmed = raw.trim();
    if (!trimmed) continue;
    const key = trimmed.toLowerCase();
    if (!seen.has(key)) {
      seen.add(key);
      groups.push(trimmed);
    }
  }
  return groups;
}

/**
 * [createSecretFieldGroup] 既存設定済みバッジ・クリアチェック・マスク維持/クリア解決を共通化したシークレット入力群を生成します。
 * @param {HTMLElement} parent - 追加先の親要素
 * @param {object} options - 入力群オプション
 * @returns {{ inputEl: HTMLInputElement, clearChkEl: HTMLInputElement, resolveValue: () => string, reset: () => void }} 入力制御ハンドル
 * @note すべての動的文字列描画に textContent / createTextNode のみを使用します。
 */
function createSecretFieldGroup(parent, options) {
  const {
    labelText,
    hasExisting,
    placeholderWhenExisting,
    placeholderWhenEmpty,
    clearLabelText,
    addLabeledControl,
    makeInput,
  } = options;

  const headerRow = document.createElement('div');
  headerRow.style.display = 'flex';
  headerRow.style.alignItems = 'center';
  headerRow.style.gap = '8px';
  headerRow.style.flexWrap = 'wrap';
  headerRow.style.marginBottom = '4px';

  if (hasExisting) {
    const setBadge = document.createElement('span');
    setBadge.style.padding = '1px 7px';
    setBadge.style.borderRadius = '999px';
    setBadge.style.fontSize = '11px';
    setBadge.style.background = 'rgba(6,78,59,0.5)';
    setBadge.style.border = '1px solid #22c55e';
    setBadge.style.color = '#86efac';
    setBadge.textContent = '設定済み(変更時のみ入力)';
    headerRow.appendChild(setBadge);
  }

  const inputEl = makeInput('password', '', hasExisting ? placeholderWhenExisting : placeholderWhenEmpty);
  const clearWrap = document.createElement('label');
  clearWrap.style.display = hasExisting ? 'inline-flex' : 'none';
  clearWrap.style.alignItems = 'center';
  clearWrap.style.gap = '4px';
  clearWrap.style.fontSize = '12px';
  clearWrap.style.color = '#fca5a5';
  clearWrap.style.cursor = 'pointer';

  const clearChkEl = document.createElement('input');
  clearChkEl.type = 'checkbox';
  clearChkEl.style.width = 'auto';
  clearChkEl.addEventListener('change', () => {
    inputEl.disabled = clearChkEl.checked;
    if (clearChkEl.checked) inputEl.value = '';
  });
  clearWrap.appendChild(clearChkEl);
  clearWrap.appendChild(document.createTextNode(clearLabelText));
  headerRow.appendChild(clearWrap);

  addLabeledControl(parent, labelText, inputEl, headerRow);

  return {
    inputEl,
    clearChkEl,
    resolveValue: () => resolveSecretSubmissionValue(clearChkEl.checked, inputEl.value, hasExisting),
    reset: () => {
      inputEl.value = '';
      inputEl.disabled = false;
      clearChkEl.checked = false;
    },
  };
}

/**
 * [buildWebhookModuleEditorFields] Webhook 通知モジュール専用の設定入力欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function, makeInput: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 */
function buildWebhookModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl, makeInput } = ui;
  const urlInit = String(getModuleSettingValue(effectiveSettings, 'WebhookUrl', '') ?? '');
  const secretInit = String(getModuleSettingValue(effectiveSettings, 'SigningSecret', '') ?? '');
  const hasExistingSecret = secretInit === '********';
  const timeoutInit = Number(getModuleSettingValue(effectiveSettings, 'TimeoutSeconds', 5)) || 5;
  const allowHttpInit = Boolean(getModuleSettingValue(effectiveSettings, 'AllowInsecureHttp', false));
  const serverNameInit = String(getModuleSettingValue(effectiveSettings, 'ServerName', '') ?? '');
  const rawEvents = getModuleSettingValue(effectiveSettings, 'Events', ['PostLogin', 'PostUpload', 'PostDelete', 'MalwareDetected']);
  const eventsInit = Array.isArray(rawEvents) && rawEvents.length > 0
    ? rawEvents.map(e => String(e))
    : ['PostLogin', 'PostUpload', 'PostDelete', 'MalwareDetected'];

  const urlInput = makeInput('text', urlInit, 'https://hooks.example.com/services/...');
  addLabeledControl(panel, 'WebhookUrl', urlInput);

  const secretField = createSecretFieldGroup(panel, {
    labelText: 'SigningSecret',
    hasExisting: hasExistingSecret,
    placeholderWhenExisting: '変更する場合のみ新しいシークレットを入力',
    placeholderWhenEmpty: '任意(HMAC-SHA256 署名シークレット)',
    clearLabelText: 'シークレットをクリア',
    addLabeledControl,
    makeInput,
  });

  const eventsWrap = document.createElement('div');
  eventsWrap.style.marginBottom = '8px';
  const eventsLbl = document.createElement('div');
  eventsLbl.style.fontSize = '12px';
  eventsLbl.style.color = '#cbd5e1';
  eventsLbl.style.marginBottom = '4px';
  eventsLbl.textContent = '通知イベント (Events)';
  eventsWrap.appendChild(eventsLbl);

  const eventCheckboxes = [];
  const knownEvents = [
    { value: 'PostLogin', label: 'PostLogin (ログイン)' },
    { value: 'PostUpload', label: 'PostUpload (アップロード)' },
    { value: 'PostDelete', label: 'PostDelete (削除)' },
    { value: 'MalwareDetected', label: 'MalwareDetected (マルウェア検知)' },
  ];
  const evGrid = document.createElement('div');
  evGrid.style.display = 'flex';
  evGrid.style.flexWrap = 'wrap';
  evGrid.style.gap = '10px';
  for (const evDef of knownEvents) {
    const evLabel = document.createElement('label');
    evLabel.style.display = 'inline-flex';
    evLabel.style.alignItems = 'center';
    evLabel.style.gap = '5px';
    evLabel.style.fontSize = '12px';
    evLabel.style.cursor = 'pointer';
    const evChk = document.createElement('input');
    evChk.type = 'checkbox';
    evChk.style.width = 'auto';
    evChk.checked = eventsInit.some(x => x.toLowerCase() === evDef.value.toLowerCase());
    evLabel.appendChild(evChk);
    evLabel.appendChild(document.createTextNode(evDef.label));
    evGrid.appendChild(evLabel);
    eventCheckboxes.push({ value: evDef.value, chk: evChk });
  }
  eventsWrap.appendChild(evGrid);
  panel.appendChild(eventsWrap);

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '1';
  timeoutInput.max = '60';
  addLabeledControl(panel, 'TimeoutSeconds (1〜60 秒)', timeoutInput);

  const insecureWrap = document.createElement('label');
  insecureWrap.style.display = 'flex';
  insecureWrap.style.alignItems = 'center';
  insecureWrap.style.gap = '8px';
  insecureWrap.style.marginBottom = '8px';
  insecureWrap.style.fontSize = '12px';
  insecureWrap.style.cursor = 'pointer';
  const insecureChk = document.createElement('input');
  insecureChk.type = 'checkbox';
  insecureChk.style.width = 'auto';
  insecureChk.checked = allowHttpInit;
  insecureWrap.appendChild(insecureChk);
  insecureWrap.appendChild(document.createTextNode('開発・検証用に平文 http:// を許可する(AllowInsecureHttp)'));
  panel.appendChild(insecureWrap);

  const serverNameInput = makeInput('text', serverNameInit, '任意(未指定時はサーバー既定名)');
  addLabeledControl(panel, 'ServerName (任意)', serverNameInput);

  return {
    collectSettings: () => {
      const selectedEvents = eventCheckboxes.filter(x => x.chk.checked).map(x => x.value);
      const parsedTimeout = Number.parseInt(timeoutInput.value, 10);
      return {
        WebhookUrl: urlInput.value.trim(),
        SigningSecret: secretField.resolveValue(),
        Events: selectedEvents,
        TimeoutSeconds: Number.isFinite(parsedTimeout) ? parsedTimeout : timeoutInit,
        AllowInsecureHttp: insecureChk.checked,
        ServerName: serverNameInput.value.trim(),
      };
    },
    resetFields: () => {
      urlInput.value = urlInit;
      secretField.reset();
      timeoutInput.value = String(timeoutInit);
      insecureChk.checked = allowHttpInit;
      serverNameInput.value = serverNameInit;
      for (const item of eventCheckboxes) {
        item.chk.checked = eventsInit.some(x => x.toLowerCase() === item.value.toLowerCase());
      }
    },
  };
}

/**
 * [buildClamAvModuleEditorFields] ClamAV ウイルススキャンモジュール専用の設定入力欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function, makeInput: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 */
function buildClamAvModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl, makeInput } = ui;
  const hostInit = String(getModuleSettingValue(effectiveSettings, 'Host', '127.0.0.1') ?? '127.0.0.1');
  const portInit = Number(getModuleSettingValue(effectiveSettings, 'Port', 3310)) || 3310;
  const unixInit = String(getModuleSettingValue(effectiveSettings, 'UnixSocketPath', '') ?? '');
  const timeoutInit = Number(getModuleSettingValue(effectiveSettings, 'TimeoutSeconds', 30)) || 30;
  const failureInit = String(getModuleSettingValue(effectiveSettings, 'FailurePolicy', 'FailClose') ?? 'FailClose');
  const maxSizeInit = Number(getModuleSettingValue(effectiveSettings, 'MaxScanSizeBytes', 26214400)) || 26214400;
  const maxSizePolicyInit = String(getModuleSettingValue(effectiveSettings, 'MaxScanSizePolicy', 'FailClose') ?? 'FailClose');
  const chunkInit = Number(getModuleSettingValue(effectiveSettings, 'ChunkSizeBytes', 65536)) || 65536;

  const hostInput = makeInput('text', hostInit, '127.0.0.1');
  addLabeledControl(panel, 'Host', hostInput);

  const portInput = makeInput('number', portInit);
  portInput.min = '1';
  portInput.max = '65535';
  addLabeledControl(panel, 'Port (1〜65535)', portInput);

  const unixInput = makeInput('text', unixInit, '任意(例: /run/clamav/clamd.ctl)');
  addLabeledControl(panel, 'UnixSocketPath (指定時は TCP より優先)', unixInput);

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '1';
  timeoutInput.max = '300';
  addLabeledControl(panel, 'TimeoutSeconds (1〜300 秒)', timeoutInput);

  const makePolicySelect = (val) => {
    const sel = document.createElement('select');
    sel.style.width = '100%';
    for (const optVal of ['FailClose', 'FailOpen']) {
      const opt = document.createElement('option');
      opt.value = optVal;
      opt.textContent = optVal === 'FailClose' ? 'FailClose (異常時は拒否)' : 'FailOpen (異常時は許可)';
      sel.appendChild(opt);
    }
    sel.value = String(val).toLowerCase() === 'failopen' ? 'FailOpen' : 'FailClose';
    return sel;
  };

  const failureSel = makePolicySelect(failureInit);
  addLabeledControl(panel, 'FailurePolicy', failureSel);

  const maxSizeInput = makeInput('number', maxSizeInit);
  maxSizeInput.min = '1';
  const maxSizeHint = document.createElement('div');
  maxSizeHint.className = 'muted';
  maxSizeHint.style.fontSize = '11px';
  maxSizeHint.style.marginBottom = '4px';
  const updateMaxSizeHint = () => {
    const n = Number(maxSizeInput.value);
    maxSizeHint.textContent = Number.isFinite(n) && n > 0
      ? `目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB`
      : '1 以上のバイト数を入力してください';
  };
  updateMaxSizeHint();
  maxSizeInput.addEventListener('input', updateMaxSizeHint);
  addLabeledControl(panel, 'MaxScanSizeBytes (バイト)', maxSizeInput, maxSizeHint);

  const maxSizePolicySel = makePolicySelect(maxSizePolicyInit);
  addLabeledControl(panel, 'MaxScanSizePolicy (上限超過時)', maxSizePolicySel);

  const chunkInput = makeInput('number', chunkInit);
  chunkInput.min = '4096';
  chunkInput.max = '1048576';
  addLabeledControl(panel, 'ChunkSizeBytes (4096〜1048576)', chunkInput);

  return {
    collectSettings: () => {
      const parsedPort = Number.parseInt(portInput.value, 10);
      const parsedTimeout = Number.parseInt(timeoutInput.value, 10);
      const parsedMaxSize = Number.parseInt(maxSizeInput.value, 10);
      const parsedChunk = Number.parseInt(chunkInput.value, 10);
      return {
        Host: hostInput.value.trim(),
        Port: Number.isFinite(parsedPort) ? parsedPort : portInit,
        UnixSocketPath: unixInput.value.trim(),
        TimeoutSeconds: Number.isFinite(parsedTimeout) ? parsedTimeout : timeoutInit,
        FailurePolicy: failureSel.value,
        MaxScanSizeBytes: Number.isFinite(parsedMaxSize) ? parsedMaxSize : maxSizeInit,
        MaxScanSizePolicy: maxSizePolicySel.value,
        ChunkSizeBytes: Number.isFinite(parsedChunk) ? parsedChunk : chunkInit,
      };
    },
    resetFields: () => {
      hostInput.value = hostInit;
      portInput.value = String(portInit);
      unixInput.value = unixInit;
      timeoutInput.value = String(timeoutInit);
      failureSel.value = failureInit.toLowerCase() === 'failopen' ? 'FailOpen' : 'FailClose';
      maxSizeInput.value = String(maxSizeInit);
      updateMaxSizeHint();
      maxSizePolicySel.value = maxSizePolicyInit.toLowerCase() === 'failopen' ? 'FailOpen' : 'FailClose';
      chunkInput.value = String(chunkInit);
    },
  };
}

/**
 * [buildS3ModuleEditorFields] S3 互換ストレージモジュール専用の既定設定入力欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function, makeInput: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 */
function buildS3ModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl, makeInput } = ui;
  const endpointInit = String(getModuleSettingValue(effectiveSettings, 'DefaultEndpoint', '') ?? '');
  const regionInit = String(getModuleSettingValue(effectiveSettings, 'DefaultRegion', 'us-east-1') ?? 'us-east-1');
  const accessKeyInit = String(getModuleSettingValue(effectiveSettings, 'DefaultAccessKeyId', '') ?? '');
  const secretInit = String(getModuleSettingValue(effectiveSettings, 'DefaultSecretAccessKey', '') ?? '');
  const hasExistingSecret = secretInit === '********';
  const forcePathInit = Boolean(getModuleSettingValue(effectiveSettings, 'DefaultForcePathStyle', true));
  const timeoutInit = Number(getModuleSettingValue(effectiveSettings, 'TimeoutSeconds', 60)) || 60;
  const thresholdInit = Number(getModuleSettingValue(effectiveSettings, 'MultipartThresholdBytes', 16777216)) || 16777216;
  const partSizeInit = Number(getModuleSettingValue(effectiveSettings, 'MultipartPartSizeBytes', 8388608)) || 8388608;
  const maxRenameInit = Number(getModuleSettingValue(effectiveSettings, 'MaxRenameObjects', 1000)) || 1000;

  const endpointInput = makeInput('text', endpointInit, '例: https://s3.ap-northeast-1.amazonaws.com / http://127.0.0.1:9000');
  addLabeledControl(panel, 'DefaultEndpoint (任意)', endpointInput);

  const regionInput = makeInput('text', regionInit, 'us-east-1');
  addLabeledControl(panel, 'DefaultRegion', regionInput);

  const accessKeyInput = makeInput('text', accessKeyInit, '任意(IAM アクセスキー ID)');
  addLabeledControl(panel, 'DefaultAccessKeyId (任意)', accessKeyInput);

  const secretField = createSecretFieldGroup(panel, {
    labelText: 'DefaultSecretAccessKey (任意)',
    hasExisting: hasExistingSecret,
    placeholderWhenExisting: '変更する場合のみ新しいシークレットを入力',
    placeholderWhenEmpty: '任意(シークレットアクセスキー)',
    clearLabelText: 'シークレットをクリア',
    addLabeledControl,
    makeInput,
  });

  const forcePathWrap = document.createElement('label');
  forcePathWrap.style.display = 'flex';
  forcePathWrap.style.alignItems = 'center';
  forcePathWrap.style.gap = '8px';
  forcePathWrap.style.marginBottom = '8px';
  forcePathWrap.style.fontSize = '12px';
  forcePathWrap.style.cursor = 'pointer';
  const forcePathChk = document.createElement('input');
  forcePathChk.type = 'checkbox';
  forcePathChk.style.width = 'auto';
  forcePathChk.checked = forcePathInit;
  forcePathWrap.appendChild(forcePathChk);
  forcePathWrap.appendChild(document.createTextNode('Path-Style URL を既定で有効にする (MinIO 等向け: DefaultForcePathStyle)'));
  panel.appendChild(forcePathWrap);

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '5';
  timeoutInput.max = '600';
  addLabeledControl(panel, 'TimeoutSeconds (5〜600 秒)', timeoutInput);

  const thresholdInput = makeInput('number', thresholdInit);
  thresholdInput.min = '1';
  const thresholdHint = document.createElement('div');
  thresholdHint.className = 'muted';
  thresholdHint.style.fontSize = '11px';
  thresholdHint.style.marginBottom = '4px';
  const updateThresholdHint = () => {
    const n = Number(thresholdInput.value);
    thresholdHint.textContent = Number.isFinite(n) && n > 0
      ? `目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB`
      : '1 以上のバイト数を入力してください';
  };
  updateThresholdHint();
  thresholdInput.addEventListener('input', updateThresholdHint);
  addLabeledControl(panel, 'MultipartThresholdBytes (バイト)', thresholdInput, thresholdHint);

  const partSizeInput = makeInput('number', partSizeInit);
  partSizeInput.min = '5242880';
  const partSizeHint = document.createElement('div');
  partSizeHint.className = 'muted';
  partSizeHint.style.fontSize = '11px';
  partSizeHint.style.marginBottom = '4px';
  const updatePartSizeHint = () => {
    const n = Number(partSizeInput.value);
    partSizeHint.textContent = Number.isFinite(n) && n >= 5242880
      ? `目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB (最小 5 MiB = 5242880 バイト以上)`
      : 'S3 仕様により最小 5 MiB (5242880 バイト)以上が必要です';
  };
  updatePartSizeHint();
  partSizeInput.addEventListener('input', updatePartSizeHint);
  addLabeledControl(panel, 'MultipartPartSizeBytes (最小 5 MiB 以上)', partSizeInput, partSizeHint);

  const maxRenameInput = makeInput('number', maxRenameInit);
  maxRenameInput.min = '1';
  maxRenameInput.max = '100000';
  addLabeledControl(panel, 'MaxRenameObjects (ディレクトリ移動上限)', maxRenameInput);

  return {
    collectSettings: () => {
      const parsedTimeout = Number.parseInt(timeoutInput.value, 10);
      const parsedThreshold = Number.parseInt(thresholdInput.value, 10);
      const parsedPartSize = Number.parseInt(partSizeInput.value, 10);
      const parsedMaxRename = Number.parseInt(maxRenameInput.value, 10);
      return {
        DefaultEndpoint: endpointInput.value.trim(),
        DefaultRegion: regionInput.value.trim(),
        DefaultAccessKeyId: accessKeyInput.value.trim(),
        DefaultSecretAccessKey: secretField.resolveValue(),
        DefaultForcePathStyle: forcePathChk.checked,
        TimeoutSeconds: Number.isFinite(parsedTimeout) ? parsedTimeout : timeoutInit,
        MultipartThresholdBytes: Number.isFinite(parsedThreshold) ? parsedThreshold : thresholdInit,
        MultipartPartSizeBytes: Number.isFinite(parsedPartSize) ? parsedPartSize : partSizeInit,
        MaxRenameObjects: Number.isFinite(parsedMaxRename) ? parsedMaxRename : maxRenameInit,
      };
    },
    resetFields: () => {
      endpointInput.value = endpointInit;
      regionInput.value = regionInit;
      accessKeyInput.value = accessKeyInit;
      secretField.reset();
      forcePathChk.checked = forcePathInit;
      timeoutInput.value = String(timeoutInit);
      thresholdInput.value = String(thresholdInit);
      updateThresholdHint();
      partSizeInput.value = String(partSizeInit);
      updatePartSizeHint();
      maxRenameInput.value = String(maxRenameInit);
    },
  };
}

/**
 * [buildLdapModuleEditorFields] LDAP / Active Directory 認証モジュール専用の設定入力欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function, makeInput: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 */
function buildLdapModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl, makeInput } = ui;
  const hostInit = String(getModuleSettingValue(effectiveSettings, 'Host', '') ?? '');
  const portInit = Number(getModuleSettingValue(effectiveSettings, 'Port', 636)) || 636;
  const rawSecModeInit = String(getModuleSettingValue(effectiveSettings, 'SecurityMode', 'Ldaps') ?? 'Ldaps');
  const secModeInit = ['ldaps', 'starttls', 'plain'].includes(rawSecModeInit.toLowerCase())
    ? (rawSecModeInit.toLowerCase() === 'starttls' ? 'StartTls' : (rawSecModeInit.toLowerCase() === 'plain' ? 'Plain' : 'Ldaps'))
    : 'Ldaps';
  const allowUntrustedInit = Boolean(getModuleSettingValue(effectiveSettings, 'AllowUntrustedCertificate', false));
  const timeoutInit = Number(getModuleSettingValue(effectiveSettings, 'TimeoutSeconds', 10)) || 10;

  const baseDnInit = String(getModuleSettingValue(effectiveSettings, 'BaseDn', '') ?? '');
  const bindDnInit = String(getModuleSettingValue(effectiveSettings, 'BindDn', '') ?? '');
  const bindPwdInit = String(getModuleSettingValue(effectiveSettings, 'BindPassword', '') ?? '');
  const hasExistingBindPwd = bindPwdInit === '********';
  const userDnTemplateInit = String(getModuleSettingValue(effectiveSettings, 'UserDnTemplate', '') ?? '');
  const userFilterInit = String(getModuleSettingValue(effectiveSettings, 'UserSearchFilter', '(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))') ?? '(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))');
  const rawScopeInit = String(getModuleSettingValue(effectiveSettings, 'UserSearchScope', 'Subtree') ?? 'Subtree');
  const scopeInit = ['subtree', 'onelevel', 'base'].includes(rawScopeInit.toLowerCase())
    ? (rawScopeInit.toLowerCase() === 'onelevel' ? 'OneLevel' : (rawScopeInit.toLowerCase() === 'base' ? 'Base' : 'Subtree'))
    : 'Subtree';
  const subjectAttrInit = String(getModuleSettingValue(effectiveSettings, 'SubjectIdAttribute', 'entryUUID') ?? 'entryUUID');
  const displayNameAttrInit = String(getModuleSettingValue(effectiveSettings, 'DisplayNameAttribute', 'displayName') ?? 'displayName');

  const memberOfAttrInit = String(getModuleSettingValue(effectiveSettings, 'GroupMemberOfAttribute', 'memberOf') ?? 'memberOf');
  const groupSearchBaseInit = String(getModuleSettingValue(effectiveSettings, 'GroupSearchBaseDn', '') ?? '');
  const groupSearchFilterInit = String(getModuleSettingValue(effectiveSettings, 'GroupSearchFilter', '') ?? '');
  const groupNameAttrInit = String(getModuleSettingValue(effectiveSettings, 'GroupNameAttribute', 'cn') ?? 'cn');
  const groupMappingInitText = formatLdapGroupMappingText(getModuleSettingValue(effectiveSettings, 'GroupMapping', {}));
  const defaultGroupInit = String(getModuleSettingValue(effectiveSettings, 'DefaultGroup', '') ?? '');
  const rawReqGroups = getModuleSettingValue(effectiveSettings, 'RequiredGroups', []);
  const requiredGroupsInitText = Array.isArray(rawReqGroups)
    ? rawReqGroups.map((x) => String(x || '').trim()).filter(Boolean).join('\n')
    : '';
  const rawLevelInit = String(getModuleSettingValue(effectiveSettings, 'DefaultUserLevel', 'Normal') ?? 'Normal');
  const userLevelInit = ['root', 'super', 'normal', 'guest'].includes(rawLevelInit.toLowerCase())
    ? rawLevelInit.charAt(0).toUpperCase() + rawLevelInit.slice(1).toLowerCase()
    : 'Normal';
  const defaultHomeInit = String(getModuleSettingValue(effectiveSettings, 'DefaultHomeVirtualPath', '/') ?? '/');
  const priorityInit = Number(getModuleSettingValue(effectiveSettings, 'Priority', 200));
  const effectivePriorityInit = Number.isFinite(priorityInit) ? priorityInit : 200;

  const addSectionHeading = (text) => {
    const h = document.createElement('div');
    h.style.fontSize = '12px';
    h.style.fontWeight = '700';
    h.style.color = '#7dd3fc';
    h.style.margin = '12px 0 6px 0';
    h.style.paddingBottom = '4px';
    h.style.borderBottom = '1px solid #1e293b';
    h.textContent = text;
    panel.appendChild(h);
  };

  const makeWarnBox = (text) => {
    const box = document.createElement('div');
    box.className = 'hidden';
    box.setAttribute('role', 'alert');
    box.style.marginBottom = '8px';
    box.style.padding = '8px 10px';
    box.style.borderRadius = '6px';
    box.style.border = '1px solid #f59e0b';
    box.style.background = 'rgba(245,158,11,0.12)';
    box.style.color = '#fde68a';
    box.style.fontSize = '12px';
    box.textContent = text;
    return box;
  };

  // ① 接続・TLS 設定
  addSectionHeading('① 接続・TLS 設定');
  const hostInput = makeInput('text', hostInit, '例: ldap.example.com');
  addLabeledControl(panel, 'Host (必須)', hostInput);

  const secModeSel = document.createElement('select');
  secModeSel.style.width = '100%';
  secModeSel.style.boxSizing = 'border-box';
  [
    ['Ldaps', 'Ldaps (推奨 / 既定ポート 636)'],
    ['StartTls', 'StartTls (暗号化昇格 / 既定ポート 389)'],
    ['Plain', 'Plain (非推奨: 平文通信)'],
  ].forEach(([val, label]) => {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    opt.selected = val === secModeInit;
    secModeSel.appendChild(opt);
  });
  addLabeledControl(panel, 'SecurityMode', secModeSel);

  const plainWarnBox = makeWarnBox('平文 LDAP はパスワードが暗号化されません。LDAPS または StartTLS の利用を強く推奨します。');
  panel.appendChild(plainWarnBox);

  const portInput = makeInput('number', portInit);
  portInput.min = '1';
  portInput.max = '65535';
  addLabeledControl(panel, 'Port (1〜65535)', portInput);

  let portUserEdited = portInit !== 636 && portInit !== 389;
  portInput.addEventListener('input', () => {
    const v = Number.parseInt(portInput.value, 10);
    portUserEdited = v !== 636 && v !== 389;
  });

  const allowUntrustedWrap = document.createElement('label');
  allowUntrustedWrap.style.display = 'flex';
  allowUntrustedWrap.style.alignItems = 'center';
  allowUntrustedWrap.style.gap = '8px';
  allowUntrustedWrap.style.marginBottom = '8px';
  allowUntrustedWrap.style.fontSize = '12px';
  allowUntrustedWrap.style.cursor = 'pointer';
  const allowUntrustedChk = document.createElement('input');
  allowUntrustedChk.type = 'checkbox';
  allowUntrustedChk.style.width = 'auto';
  allowUntrustedChk.checked = allowUntrustedInit;
  allowUntrustedWrap.appendChild(allowUntrustedChk);
  allowUntrustedWrap.appendChild(document.createTextNode('自己署名証明書を許可 (AllowUntrustedCertificate)'));
  panel.appendChild(allowUntrustedWrap);

  const untrustedWarnBox = makeWarnBox('サーバー証明書の検証が無効化されます。テスト環境以外での利用は非推奨です。');
  panel.appendChild(untrustedWarnBox);

  const updateSecurityWarnings = () => {
    plainWarnBox.classList.toggle('hidden', secModeSel.value !== 'Plain');
    untrustedWarnBox.classList.toggle('hidden', !allowUntrustedChk.checked);
  };
  secModeSel.addEventListener('change', () => {
    if (!portUserEdited) {
      const curPort = Number.parseInt(portInput.value, 10);
      if (secModeSel.value === 'Ldaps' && curPort === 389) {
        portInput.value = '636';
      } else if ((secModeSel.value === 'StartTls' || secModeSel.value === 'Plain') && curPort === 636) {
        portInput.value = '389';
      }
    }
    updateSecurityWarnings();
  });
  allowUntrustedChk.addEventListener('change', updateSecurityWarnings);
  updateSecurityWarnings();

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '1';
  timeoutInput.max = '120';
  addLabeledControl(panel, 'TimeoutSeconds (1〜120 秒)', timeoutInput);

  // ② ディレクトリ検索・バインド設定
  addSectionHeading('② ディレクトリ検索・バインド設定');
  const baseDnInput = makeInput('text', baseDnInit, '例: dc=example,dc=com');
  addLabeledControl(panel, 'BaseDn (Search+Bind モード時は必須)', baseDnInput);

  const bindDnInput = makeInput('text', bindDnInit, '例: cn=readonly,dc=example,dc=com');
  addLabeledControl(panel, 'BindDn (任意: サービスアカウント DN)', bindDnInput);

  const bindPwdField = createSecretFieldGroup(panel, {
    labelText: 'BindPassword (任意)',
    hasExisting: hasExistingBindPwd,
    placeholderWhenExisting: '変更する場合のみ新しいパスワードを入力',
    placeholderWhenEmpty: '任意(BindDn 指定時に使用)',
    clearLabelText: 'パスワードをクリア',
    addLabeledControl,
    makeInput,
  });

  const userDnTemplateInput = makeInput('text', userDnTemplateInit, '空欄時は Search+Bind モード (例: uid={username},ou=users,dc=example,dc=com)');
  addLabeledControl(panel, 'UserDnTemplate (任意: Direct Bind 用)', userDnTemplateInput);

  const userFilterInput = makeInput('text', userFilterInit, '(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))');
  addLabeledControl(panel, 'UserSearchFilter ({username} プレースホルダ必須)', userFilterInput);

  const scopeSel = document.createElement('select');
  scopeSel.style.width = '100%';
  scopeSel.style.boxSizing = 'border-box';
  ['Subtree', 'OneLevel', 'Base'].forEach((sc) => {
    const opt = document.createElement('option');
    opt.value = sc;
    opt.textContent = sc;
    opt.selected = sc === scopeInit;
    scopeSel.appendChild(opt);
  });
  addLabeledControl(panel, 'UserSearchScope', scopeSel);

  const subjectAttrInput = makeInput('text', subjectAttrInit, '例: entryUUID / objectGUID');
  addLabeledControl(panel, 'SubjectIdAttribute', subjectAttrInput);

  const displayNameAttrInput = makeInput('text', displayNameAttrInit, 'displayName');
  addLabeledControl(panel, 'DisplayNameAttribute', displayNameAttrInput);

  // ③ グループ・権限マッピング
  addSectionHeading('③ グループ・権限マッピング');
  const memberOfAttrInput = makeInput('text', memberOfAttrInit, 'memberOf');
  addLabeledControl(panel, 'GroupMemberOfAttribute', memberOfAttrInput);

  const groupSearchBaseInput = makeInput('text', groupSearchBaseInit, '空欄時は BaseDn を使用');
  addLabeledControl(panel, 'GroupSearchBaseDn (任意)', groupSearchBaseInput);

  const groupSearchFilterInput = makeInput('text', groupSearchFilterInit, '例: (&(objectClass=groupOfNames)(member={userDn}))');
  addLabeledControl(panel, 'GroupSearchFilter (任意)', groupSearchFilterInput);

  const groupNameAttrInput = makeInput('text', groupNameAttrInit, 'cn');
  addLabeledControl(panel, 'GroupNameAttribute', groupNameAttrInput);

  const groupMappingHint = document.createElement('div');
  groupMappingHint.className = 'muted';
  groupMappingHint.style.fontSize = '11px';
  groupMappingHint.style.marginBottom = '4px';
  groupMappingHint.textContent = '1 行 1 件で「外部グループ名またはDN => JinraiFTPDグループ名」形式で入力してください(DN 内に = が含まれるため => で区切ります)。';
  const groupMappingTextarea = document.createElement('textarea');
  groupMappingTextarea.rows = 4;
  groupMappingTextarea.value = groupMappingInitText;
  groupMappingTextarea.placeholder = '例: CN=FTP Admins,OU=Groups,DC=example,DC=com => ftp-admins';
  groupMappingTextarea.style.width = '100%';
  groupMappingTextarea.style.boxSizing = 'border-box';
  groupMappingTextarea.style.fontFamily = 'Consolas, Courier New, monospace';
  groupMappingTextarea.style.fontSize = '12px';
  addLabeledControl(panel, 'GroupMapping (任意)', groupMappingTextarea, groupMappingHint);

  const defaultGroupInput = makeInput('text', defaultGroupInit, '任意(全 LDAP ユーザーに付与する既定グループ)');
  addLabeledControl(panel, 'DefaultGroup (任意)', defaultGroupInput);

  const reqGroupsHint = document.createElement('div');
  reqGroupsHint.className = 'muted';
  reqGroupsHint.style.fontSize = '11px';
  reqGroupsHint.style.marginBottom = '4px';
  reqGroupsHint.textContent = '1 行 1 グループで入力してください(1 件以上指定すると、いずれかに所属するユーザーのみログイン可能です)。';
  const reqGroupsTextarea = document.createElement('textarea');
  reqGroupsTextarea.rows = 3;
  reqGroupsTextarea.value = requiredGroupsInitText;
  reqGroupsTextarea.placeholder = '例: ftp-users';
  reqGroupsTextarea.style.width = '100%';
  reqGroupsTextarea.style.boxSizing = 'border-box';
  reqGroupsTextarea.style.fontFamily = 'Consolas, Courier New, monospace';
  reqGroupsTextarea.style.fontSize = '12px';
  addLabeledControl(panel, 'RequiredGroups (任意)', reqGroupsTextarea, reqGroupsHint);

  const userLevelSel = document.createElement('select');
  userLevelSel.style.width = '100%';
  userLevelSel.style.boxSizing = 'border-box';
  ['Normal', 'Guest', 'Super', 'Root'].forEach((lvl) => {
    const opt = document.createElement('option');
    opt.value = lvl;
    opt.textContent = lvl;
    opt.selected = lvl === userLevelInit;
    userLevelSel.appendChild(opt);
  });
  addLabeledControl(panel, 'DefaultUserLevel', userLevelSel);

  const defaultHomeInput = makeInput('text', defaultHomeInit, '/');
  addLabeledControl(panel, 'DefaultHomeVirtualPath', defaultHomeInput);

  const priorityInput = makeInput('number', effectivePriorityInit);
  addLabeledControl(panel, 'Priority (既定: 200 / ローカル認証 100 の後に評価)', priorityInput);

  return {
    collectSettings: () => {
      const parsedMapping = parseLdapGroupMappingText(groupMappingTextarea.value);
      const parsedReqGroups = parseLdapRequiredGroupsText(reqGroupsTextarea.value);
      const parsedPort = Number.parseInt(portInput.value, 10);
      const parsedTimeout = Number.parseInt(timeoutInput.value, 10);
      const parsedPriority = Number.parseInt(priorityInput.value, 10);
      return {
        Host: hostInput.value.trim(),
        Port: Number.isFinite(parsedPort) ? parsedPort : portInit,
        SecurityMode: secModeSel.value,
        AllowUntrustedCertificate: allowUntrustedChk.checked,
        TimeoutSeconds: Number.isFinite(parsedTimeout) ? parsedTimeout : timeoutInit,
        BaseDn: baseDnInput.value.trim(),
        BindDn: bindDnInput.value.trim(),
        BindPassword: bindPwdField.resolveValue(),
        UserDnTemplate: userDnTemplateInput.value.trim(),
        UserSearchFilter: userFilterInput.value.trim(),
        UserSearchScope: scopeSel.value,
        SubjectIdAttribute: subjectAttrInput.value.trim(),
        DisplayNameAttribute: displayNameAttrInput.value.trim(),
        GroupMemberOfAttribute: memberOfAttrInput.value.trim(),
        GroupSearchBaseDn: groupSearchBaseInput.value.trim(),
        GroupSearchFilter: groupSearchFilterInput.value.trim(),
        GroupNameAttribute: groupNameAttrInput.value.trim(),
        GroupMapping: parsedMapping,
        DefaultGroup: defaultGroupInput.value.trim(),
        RequiredGroups: parsedReqGroups,
        DefaultUserLevel: userLevelSel.value,
        DefaultHomeVirtualPath: defaultHomeInput.value.trim() || '/',
        Priority: Number.isFinite(parsedPriority) ? parsedPriority : effectivePriorityInit,
      };
    },
    resetFields: () => {
      hostInput.value = hostInit;
      secModeSel.value = secModeInit;
      portInput.value = String(portInit);
      portUserEdited = portInit !== 636 && portInit !== 389;
      allowUntrustedChk.checked = allowUntrustedInit;
      timeoutInput.value = String(timeoutInit);
      updateSecurityWarnings();
      baseDnInput.value = baseDnInit;
      bindDnInput.value = bindDnInit;
      bindPwdField.reset();
      userDnTemplateInput.value = userDnTemplateInit;
      userFilterInput.value = userFilterInit;
      scopeSel.value = scopeInit;
      subjectAttrInput.value = subjectAttrInit;
      displayNameAttrInput.value = displayNameAttrInit;
      memberOfAttrInput.value = memberOfAttrInit;
      groupSearchBaseInput.value = groupSearchBaseInit;
      groupSearchFilterInput.value = groupSearchFilterInit;
      groupNameAttrInput.value = groupNameAttrInit;
      groupMappingTextarea.value = groupMappingInitText;
      defaultGroupInput.value = defaultGroupInit;
      reqGroupsTextarea.value = requiredGroupsInitText;
      userLevelSel.value = userLevelInit;
      defaultHomeInput.value = defaultHomeInit;
      priorityInput.value = String(effectivePriorityInit);
    },
  };
}

/**
 * [buildGenericModuleEditorFields] 汎用モジュール用の JSON 設定編集欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 */
function buildGenericModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl } = ui;
  const jsonInitText = JSON.stringify(effectiveSettings && typeof effectiveSettings === 'object' ? effectiveSettings : {}, null, 2);
  const jsonHint = document.createElement('div');
  jsonHint.className = 'muted';
  jsonHint.style.fontSize = '11px';
  jsonHint.style.marginBottom = '4px';
  jsonHint.textContent = '機密値が "********" の項目はそのまま送信すると既存のシークレットが保持されます。';

  const jsonTextarea = document.createElement('textarea');
  jsonTextarea.rows = 6;
  jsonTextarea.value = jsonInitText;
  jsonTextarea.style.width = '100%';
  jsonTextarea.style.boxSizing = 'border-box';
  jsonTextarea.style.fontFamily = 'Consolas, Courier New, monospace';
  jsonTextarea.style.fontSize = '12px';
  addLabeledControl(panel, '設定 JSON (Settings)', jsonTextarea, jsonHint);

  return {
    collectSettings: () => {
      const parsed = JSON.parse(jsonTextarea.value || '{}');
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
        throw new Error('Settings は JSON オブジェクト形式で入力してください。');
      }
      return parsed;
    },
    resetFields: () => {
      jsonTextarea.value = jsonInitText;
    },
  };
}
