/**
 * @file modules-editor-metrics.js
 * @description 監視メトリクス連携モジュール (jinrai.observability.metrics) 専用設定フォーム構築
 * @author momo-i
 * @created 2026-12-26
 * @updated 2026-12-26
 */

/**
 * [METRICS_FIELD_HELP] 監視メトリクス連携モジュールの日本語ラベル・ヘルプツールチップ定義マップです。
 */
const METRICS_FIELD_HELP = {
  prometheusEnabled: { label: 'Prometheus /metrics エンドポイントを有効にする', help: 'Prometheus / OpenMetrics テキスト形式 (0.0.4) のスクレイプ用エンドポイントを公開します。' },
  prometheusPath: { label: '公開パス', help: 'スクレイプを受け付ける URL パスです。先頭 / 必須で、/api/ や /docs/ 等の予約パスは指定できません。' },
  prometheusRequireAuth: { label: 'Bearer 認証を必須にする', help: 'Authorization: Bearer ヘッダーによるトークン検証を必須にします。セキュリティ確保のためオンを推奨します。' },
  prometheusBearerToken: { label: 'Bearer トークン', help: 'Prometheus や Zabbix HTTP エージェントの認証に使用するシークレットです。保存時はマスク表示され、変更時のみ入力します。' },
  prometheusAllowedCidrs: { label: '許可 IP / CIDR リスト', help: 'スクレイプを許可する接続元 IP または CIDR をカンマまたは改行区切りで指定します。既定値は 127.0.0.1, ::1 です。' },
  zabbixEnabled: { label: 'Zabbix Trapper 定期送信を有効にする', help: 'Zabbix Server / Proxy へ ZBXD ワイヤプロトコルでメトリクスを定期送信します。' },
  zabbixServerHost: { label: 'Zabbix 接続先ホスト', help: 'Zabbix Server または Zabbix Proxy のホスト名または IP アドレスです。例: zabbix.example.com。' },
  zabbixServerPort: { label: 'Zabbix 接続先ポート', help: 'Zabbix Trapper の待受ポート番号です。1〜65535 で指定でき、既定値は 10051 です。' },
  zabbixHostName: { label: 'Zabbix ホスト名 (任意)', help: 'Zabbix 上に登録された監視対象ホスト名です。空欄の場合はサーバー既定名が使用されます。' },
  zabbixKeyPrefix: { label: 'キープレフィックス', help: 'Zabbix アイテムキーの先頭に付与する文字列です。英数字・アンダースコア・ハイフン・ドットで指定でき、既定値は jinraiftpd. です。' },
  zabbixPushInterval: { label: '送信間隔 (秒)', help: 'Zabbix Trapper へ定期送信する間隔です。10〜3600 秒で指定でき、既定値は 60 秒です。' },
  zabbixTimeout: { label: 'タイムアウト (秒)', help: 'Zabbix Server への接続および応答を待つ最大秒数です。1〜60 秒で指定でき、既定値は 5 秒です。' },
  allowPlaintextZabbix: { label: '平文 TCP 送信を許可する (非推奨)', help: 'Zabbix Trapper は暗号化なしの平文 TCP 通信です。暗号化経路が必要な場合はオフにし、HTTPS /metrics と Zabbix HTTP エージェントを使用してください。' },
};

/**
 * [createMetricsSectionBox] 編集フォーム内のセクション見出し・コンテナ要素を生成します。
 * @param {HTMLElement} panel - 追加先パネル要素
 * @param {string} titleText - セクション見出し
 * @returns {HTMLDivElement} セクション本体コンテナ
 */
function createMetricsSectionBox(panel, titleText) {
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
 * [buildMetricsModuleEditorFields] 監視メトリクス連携モジュール専用の設定入力欄を構築します。
 * @param {HTMLElement} panel - 編集パネル要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {{ addLabeledControl: Function, makeInput: Function }} ui - 共通入力生成ヘルパー
 * @returns {{ collectSettings: () => object, resetFields: () => void }} 収集・リセット関数
 * @note すべての動的文字列描画に textContent / createTextNode のみを使用します。
 */
function buildMetricsModuleEditorFields(panel, effectiveSettings, ui) {
  const { addLabeledControl, makeInput } = ui;
  const h = METRICS_FIELD_HELP;

  const promEnabledInit = Boolean(getModuleSettingValue(effectiveSettings, 'PrometheusEnabled', false));
  const promPathInit = String(getModuleSettingValue(effectiveSettings, 'PrometheusPath', '/metrics') ?? '/metrics');
  const promReqAuthInit = Boolean(getModuleSettingValue(effectiveSettings, 'PrometheusRequireAuth', true));
  const promTokenInit = String(getModuleSettingValue(effectiveSettings, 'PrometheusBearerToken', '') ?? '');
  const hasExistingToken = promTokenInit === '********';
  const promCidrsInit = String(getModuleSettingValue(effectiveSettings, 'PrometheusAllowedCidrs', '127.0.0.1, ::1') ?? '127.0.0.1, ::1');

  const zbxEnabledInit = Boolean(getModuleSettingValue(effectiveSettings, 'ZabbixEnabled', false));
  const zbxHostInit = String(getModuleSettingValue(effectiveSettings, 'ZabbixServerHost', '') ?? '');
  const zbxPortInit = Number(getModuleSettingValue(effectiveSettings, 'ZabbixServerPort', 10051)) || 10051;
  const zbxHostNameInit = String(getModuleSettingValue(effectiveSettings, 'ZabbixHostName', '') ?? '');
  const zbxPrefixInit = String(getModuleSettingValue(effectiveSettings, 'ZabbixKeyPrefix', 'jinraiftpd.') ?? 'jinraiftpd.');
  const zbxIntervalInit = Number(getModuleSettingValue(effectiveSettings, 'ZabbixPushIntervalSeconds', 60)) || 60;
  const zbxTimeoutInit = Number(getModuleSettingValue(effectiveSettings, 'ZabbixTimeoutSeconds', 5)) || 5;
  const zbxAllowPlainInit = Boolean(getModuleSettingValue(effectiveSettings, 'AllowPlaintextZabbix', false));

  // 1. Prometheus / OpenMetrics セクション
  const promBox = createMetricsSectionBox(panel, 'Prometheus / OpenMetrics (Pull 型)');
  const promEnabledRow = createCheckRowWithHelp(h.prometheusEnabled.label, h.prometheusEnabled.help, promEnabledInit);
  promBox.appendChild(promEnabledRow.rowEl);

  const promPathInput = makeInput('text', promPathInit, '/metrics');
  addLabeledControl(promBox, h.prometheusPath.label, promPathInput, null, h.prometheusPath.help);

  const promAuthRow = createCheckRowWithHelp(
    h.prometheusRequireAuth.label,
    h.prometheusRequireAuth.help,
    promReqAuthInit,
    { denyLabel: '認証なし', allowLabel: '認証必須' }
  );
  promBox.appendChild(promAuthRow.rowEl);

  const promTokenField = createSecretFieldGroup(promBox, {
    labelText: h.prometheusBearerToken.label,
    helpText: h.prometheusBearerToken.help,
    hasExisting: hasExistingToken,
    placeholderWhenExisting: '変更する場合のみ新しいトークンを入力',
    placeholderWhenEmpty: '8 文字以上のシークレットトークン',
    clearLabelText: 'トークンをクリア',
    addLabeledControl,
    makeInput,
  });

  const promCidrsArea = document.createElement('textarea');
  promCidrsArea.className = 'module-full-control';
  promCidrsArea.rows = 2;
  promCidrsArea.value = promCidrsInit;
  promCidrsArea.placeholder = '127.0.0.1, ::1';
  addLabeledControl(promBox, h.prometheusAllowedCidrs.label, promCidrsArea, null, h.prometheusAllowedCidrs.help);

  const zabbixAgentHint = document.createElement('div');
  zabbixAgentHint.className = 'module-field-hint';
  zabbixAgentHint.textContent = '暗号化された Zabbix 監視を行う場合は、HTTPS の /metrics を Zabbix HTTP エージェントと Prometheus パターン前処理で取得する方式を推奨します。';
  promBox.appendChild(zabbixAgentHint);

  // 2. Zabbix Trapper セクション
  const zbxBox = createMetricsSectionBox(panel, 'Zabbix Trapper (Push 型)');
  const zbxEnabledRow = createCheckRowWithHelp(h.zabbixEnabled.label, h.zabbixEnabled.help, zbxEnabledInit);
  zbxBox.appendChild(zbxEnabledRow.rowEl);

  const zbxHostInput = makeInput('text', zbxHostInit, 'zabbix.example.com');
  addLabeledControl(zbxBox, h.zabbixServerHost.label, zbxHostInput, null, h.zabbixServerHost.help);

  const zbxPortInput = makeInput('number', zbxPortInit);
  zbxPortInput.min = '1';
  zbxPortInput.max = '65535';
  addLabeledControl(zbxBox, h.zabbixServerPort.label, zbxPortInput, null, h.zabbixServerPort.help);

  const zbxHostNameInput = makeInput('text', zbxHostNameInit, '未指定時はサーバー既定名');
  addLabeledControl(zbxBox, h.zabbixHostName.label, zbxHostNameInput, null, h.zabbixHostName.help);

  const zbxPrefixInput = makeInput('text', zbxPrefixInit, 'jinraiftpd.');
  addLabeledControl(zbxBox, h.zabbixKeyPrefix.label, zbxPrefixInput, null, h.zabbixKeyPrefix.help);

  const zbxIntervalInput = makeInput('number', zbxIntervalInit);
  zbxIntervalInput.min = '10';
  zbxIntervalInput.max = '3600';
  addLabeledControl(zbxBox, h.zabbixPushInterval.label, zbxIntervalInput, null, h.zabbixPushInterval.help);

  const zbxTimeoutInput = makeInput('number', zbxTimeoutInit);
  zbxTimeoutInput.min = '1';
  zbxTimeoutInput.max = '60';
  addLabeledControl(zbxBox, h.zabbixTimeout.label, zbxTimeoutInput, null, h.zabbixTimeout.help);

  const zbxPlainRow = createCheckRowWithHelp(
    h.allowPlaintextZabbix.label,
    h.allowPlaintextZabbix.help,
    zbxAllowPlainInit,
    { denyLabel: '平文拒否', allowLabel: '平文許可' }
  );
  zbxBox.appendChild(zbxPlainRow.rowEl);

  return {
    collectSettings: () => {
      const parseIntOr = (raw, fallback) => {
        const n = Number.parseInt(String(raw ?? ''), 10);
        return Number.isFinite(n) ? n : fallback;
      };
      return {
        PrometheusEnabled: promEnabledRow.chkEl.checked,
        PrometheusPath: promPathInput.value.trim() || '/metrics',
        PrometheusRequireAuth: promAuthRow.chkEl.checked,
        PrometheusBearerToken: promTokenField.collectValue(),
        PrometheusAllowedCidrs: promCidrsArea.value.trim(),
        ZabbixEnabled: zbxEnabledRow.chkEl.checked,
        ZabbixServerHost: zbxHostInput.value.trim(),
        ZabbixServerPort: parseIntOr(zbxPortInput.value, zbxPortInit),
        ZabbixHostName: zbxHostNameInput.value.trim(),
        ZabbixKeyPrefix: zbxPrefixInput.value.trim() || 'jinraiftpd.',
        ZabbixPushIntervalSeconds: parseIntOr(zbxIntervalInput.value, zbxIntervalInit),
        ZabbixTimeoutSeconds: parseIntOr(zbxTimeoutInput.value, zbxTimeoutInit),
        AllowPlaintextZabbix: zbxPlainRow.chkEl.checked,
      };
    },
    resetFields: () => {
      promEnabledRow.chkEl.checked = promEnabledInit;
      if (promEnabledRow.syncTone) promEnabledRow.syncTone();
      promPathInput.value = promPathInit;
      promAuthRow.chkEl.checked = promReqAuthInit;
      if (promAuthRow.syncTone) promAuthRow.syncTone();
      promTokenField.reset();
      promCidrsArea.value = promCidrsInit;

      zbxEnabledRow.chkEl.checked = zbxEnabledInit;
      if (zbxEnabledRow.syncTone) zbxEnabledRow.syncTone();
      zbxHostInput.value = zbxHostInit;
      zbxPortInput.value = String(zbxPortInit);
      zbxHostNameInput.value = zbxHostNameInit;
      zbxPrefixInput.value = zbxPrefixInit;
      zbxIntervalInput.value = String(zbxIntervalInit);
      zbxTimeoutInput.value = String(zbxTimeoutInit);
      zbxPlainRow.chkEl.checked = zbxAllowPlainInit;
      if (zbxPlainRow.syncTone) zbxPlainRow.syncTone();
    },
  };
}

