/**
 * @file modules-editors.js
 * @description モジュール設定ビューア・共通ヘルプツールチップ・拒否/許可トーン表示・Webhook / ClamAV / S3 / LDAP 専用編集フォーム構築
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-26
 */

const MODULE_HELP_POPOVER_ID = 'module-help-tooltip-popover';
let moduleTooltipDismissBound = false;
let moduleTooltipPopoverEl = null;
let activeModuleTooltipBtn = null;
let moduleTooltipPinned = false;

/**
 * [MODULE_FIELD_HELP] 全モジュールの日本語項目ラベルおよび説明文ツールチップの共通定義マップです。
 */
const MODULE_FIELD_HELP = {
  webhook: {
    url: { label: '通知先 Webhook URL', help: 'イベント通知を JSON POST で送信する先 URL です。本番環境では https:// を指定してください。' },
    secret: { label: '署名シークレット (任意)', help: 'リクエストの HMAC-SHA256 署名生成に使用する秘密鍵です。受信側で送信元を検証できます。' },
    events: { label: '通知イベント', help: 'Webhook 通知を送信する対象イベントを選択します。未選択時は通知が送られません。' },
    timeout: { label: '送信タイムアウト (秒)', help: 'Webhook サーバーの応答を待つ最大秒数です。1〜60 秒で指定でき、既定値は 5 秒です。' },
    allowHttp: { label: '平文 HTTP 接続を許可する (開発・検証用)', help: '開発・検証向けに暗号化なしの http:// URL を許可します。本番環境ではオフを推奨します。' },
    serverName: { label: '送信元サーバー名 (任意)', help: '通知本文に含めるサーバー識別名です。空欄の場合はサーバーの既定名が使用されます。' },
  },
  clamav: {
    host: { label: '接続先ホスト', help: 'ClamAV (clamd) のホスト名または IP アドレスです。既定値は 127.0.0.1 です。' },
    port: { label: '接続先ポート', help: 'clamd の TCP 待受ポート番号です。1〜65535 で指定でき、既定値は 3310 です。' },
    unixSocket: { label: 'Unix ドメインソケットパス (任意)', help: 'Linux 環境で clamd とローカル通信する場合に指定します。指定時は TCP 接続より優先されます。' },
    timeout: { label: '接続・スキャンタイムアウト (秒)', help: 'clamd との接続およびスキャン完了を待つ最大秒数です。1〜300 秒で指定でき、既定値は 30 秒です。' },
    failurePolicy: { label: 'スキャン障害時の動作', help: 'clamd 停止・タイムアウト・エラー発生時の挙動を指定します。安全重視なら「アップロードを拒否(安全側)」を選択してください。' },
    maxScanSize: { label: '最大スキャンサイズ (バイト)', help: 'ウイルススキャンを実行するファイルサイズ上限です。既定値は 26214400 バイト(約 25 MiB)です。' },
    maxScanSizePolicy: { label: '最大サイズ超過時の動作', help: '最大スキャンサイズを超えるファイルがアップロードされた際の挙動を指定します。スキャンせず通す場合は「スキャンをスキップして許可」を選択してください。' },
    chunkSize: { label: '転送チャンクサイズ (バイト)', help: 'clamd へストリーミング送信する 1 回あたりのバイト数です。4096〜1048576 で指定でき、既定値は 65536 です。' },
  },
  s3: {
    endpoint: { label: '既定エンドポイント URL (任意)', help: 'MinIO や Wasabi 等の S3 互換ストレージ URL です。AWS S3 標準エンドポイント利用時は空欄にできます。' },
    region: { label: '既定リージョン', help: 'AWS SigV4 署名で使用する既定リージョン名です。既定値は us-east-1 です。例: ap-northeast-1。' },
    accessKey: { label: '既定アクセスキー ID (任意)', help: '各 S3 マウントで未指定時に使用されるアクセスキー ID です。マウントごとに個別設定することもできます。' },
    secretKey: { label: '既定シークレットアクセスキー (任意)', help: '各 S3 マウントで未指定時に使用されるシークレットキーです。保存時はマスク表示され、変更時のみ入力します。' },
    forcePathStyle: { label: '既定で Path-Style URL を使用する (MinIO 等向け)', help: 'endpoint/bucket 形式の URL を使用します。MinIO 等の自己ホスト型 S3 互換サービスではオンを推奨します。' },
    timeout: { label: '通信タイムアウト (秒)', help: 'S3 API リクエスト 1 回あたりのタイムアウト秒数です。5〜600 秒で指定でき、既定値は 60 秒です。' },
    multipartThreshold: { label: 'マルチパート開始しきい値 (バイト)', help: 'このサイズを超えるアップロードでマルチパート転送を開始します。既定値は 16777216 バイト(約 16 MiB)です。' },
    multipartPartSize: { label: 'マルチパート分割サイズ (バイト・最小 5 MiB)', help: 'マルチパート転送の 1 パートあたりのサイズです。S3 仕様により最小 5 MiB (5242880 バイト) 以上を指定してください。' },
    maxRenameObjects: { label: 'ディレクトリ移動の最大オブジェクト数', help: 'ディレクトリ名変更・移動時に一括コピー削除するオブジェクト数上限です。1〜100000 で指定でき、既定値は 1000 です。' },
  },
  ldap: {
    host: { label: '接続先ホスト (必須)', help: 'LDAP / Active Directory サーバーのホスト名または IP アドレスです。例: ldap.example.com。' },
    securityMode: { label: '接続暗号化方式', help: '通信暗号化方式を選択します。通常は「LDAPS (推奨・既定ポート 636)」または「StartTLS」を選択してください。' },
    port: { label: '接続先ポート', help: 'LDAP サーバーの TCP ポート番号です。既定値は LDAPS が 636、StartTLS / 平文が 389 です。' },
    allowUntrusted: { label: '自己署名・未検証の証明書を許可する', help: 'TLS 証明書検証をスキップします。検証環境以外での有効化は中間者攻撃のリスクがあるため非推奨です。' },
    timeout: { label: '接続・検索タイムアウト (秒)', help: 'LDAP サーバーとの接続・バインド・検索を待つ最大秒数です。1〜120 秒で指定でき、既定値は 10 秒です。' },
    baseDn: { label: 'ベース DN (検索起点)', help: 'ユーザー検索を開始するディレクトリ DN です。Search+Bind モードでは必須です。例: dc=example,dc=com。' },
    bindDn: { label: 'バインド DN (任意・サービスアカウント)', help: 'ユーザー検索時に使用する参照専用アカウントの DN です。匿名検索や Direct Bind では空欄にできます。' },
    bindPassword: { label: 'バインドパスワード (任意)', help: 'バインド DN 用のパスワードです。保存時はマスク表示され、変更時のみ入力します。' },
    userDnTemplate: { label: 'ユーザー DN テンプレート (任意・Direct Bind 用)', help: '指定すると検索を省略し {username} を展開した DN で直接認証します。空欄時は Search+Bind モードになります。' },
    userSearchFilter: { label: 'ユーザー検索フィルター', help: 'ログイン名からユーザーを検索する LDAP フィルターです。{username} プレースホルダーを含めてください。' },
    userSearchScope: { label: 'ユーザー検索範囲', help: 'ベース DN からの検索対象階層を指定します。通常は「配下すべて」を選択します。' },
    subjectAttr: { label: '外部ユーザー一意 ID 属性', help: 'ユーザーを永続識別する属性名です。OpenLDAP は entryUUID、AD は objectGUID が一般的です。' },
    displayNameAttr: { label: '表示名属性', help: '管理画面や監査ログに表示するユーザー名の LDAP 属性名です。既定値は displayName です。' },
    memberOfAttr: { label: '所属グループ参照属性', help: 'ユーザーエントリ上で所属グループ DN を保持する属性名です。既定値は memberOf です。' },
    groupSearchBase: { label: 'グループ検索ベース DN (任意)', help: 'グループを別途検索する場合の起点 DN です。空欄時はベース DN が使用されます。' },
    groupSearchFilter: { label: 'グループ検索フィルター (任意)', help: 'memberOf が使えない環境でグループ検索に用いるフィルターです。{userDn} 等を指定できます。' },
    groupNameAttr: { label: 'グループ名属性', help: 'グループエントリからグループ名を取り出す属性名です。既定値は cn です。' },
    groupMapping: { label: 'グループマッピング (任意)', help: '1 行 1 件で「外部グループ名または DN => JinraiFTPD グループ名」形式で対応付けます。' },
    defaultGroup: { label: '既定所属グループ (任意)', help: 'すべての LDAP 認証ユーザーに自動付与する JinraiFTPD グループ名です。' },
    requiredGroups: { label: 'ログイン必須グループ (任意)', help: '1 行 1 グループで指定します。1 件以上設定すると、いずれかに所属するユーザーのみログインできます。' },
    defaultUserLevel: { label: '既定ユーザー権限レベル', help: 'LDAP 認証ユーザーへ割り当てる既定の権限レベルです。通常は「一般ユーザー」を選択します。' },
    defaultHomePath: { label: '既定ホーム仮想パス', help: 'LDAP ユーザーのログイン直後に移動する仮想ディレクトリパスです。既定値は / です。' },
    priority: { label: '認証プロバイダ優先度', help: '値が小さいほど先に評価されます。ローカル認証 (100) の後に評価する場合は既定値 200 を維持してください。' },
  },
  generic: {
    json: { label: 'モジュール設定 (JSON 形式)', help: '専用フォームを持たないモジュールの設定を JSON オブジェクト形式で編集します。マスク値 "********" はそのまま送信すると既存値が維持されます。' },
  },
};

/**
 * [hideModuleHelpTooltip] 表示中の共有ヘルプツールチップを閉じ、関連する ARIA 属性とピン留め状態を初期化します。
 * @returns {void} なし
 */
function hideModuleHelpTooltip() {
  if (activeModuleTooltipBtn) {
    activeModuleTooltipBtn.setAttribute('aria-expanded', 'false');
    activeModuleTooltipBtn.removeAttribute('aria-describedby');
    activeModuleTooltipBtn.classList.remove('is-active');
    activeModuleTooltipBtn = null;
  }
  moduleTooltipPinned = false;
  if (moduleTooltipPopoverEl) {
    moduleTooltipPopoverEl.classList.remove('is-open');
    moduleTooltipPopoverEl.setAttribute('aria-hidden', 'true');
  }
}

/**
 * [bindGlobalModuleTooltipDismiss] ツールチップ外クリック・Escape キー・スクロール・リサイズでポップオーバーを閉じるリスナーを一度だけ登録します。
 * @returns {void} なし
 * @note main 等の内部スクロールコンテナを検知するため document の capture フェーズで scroll を監視します。
 */
function bindGlobalModuleTooltipDismiss() {
  if (moduleTooltipDismissBound) return;
  moduleTooltipDismissBound = true;

  document.addEventListener('click', (ev) => {
    const target = ev.target;
    if (target instanceof Element && (target.closest(`#${MODULE_HELP_POPOVER_ID}`) || target.closest('.module-help-btn'))) {
      return;
    }
    hideModuleHelpTooltip();
  });

  document.addEventListener('keydown', (ev) => {
    if (ev.key === 'Escape') {
      hideModuleHelpTooltip();
    }
  });

  document.addEventListener('scroll', hideModuleHelpTooltip, true);
  window.addEventListener('scroll', hideModuleHelpTooltip, { passive: true });
  window.addEventListener('resize', hideModuleHelpTooltip);
}

/**
 * [ensureModuleHelpTooltipPopover] body 直下に共有の fixed ヘルプツールチップ要素を遅延生成し、グローバル閉じるリスナーを登録します。
 * @returns {HTMLElement} 共有ツールチップ要素
 */
function ensureModuleHelpTooltipPopover() {
  if (!moduleTooltipPopoverEl || !moduleTooltipPopoverEl.isConnected) {
    const existing = document.getElementById(MODULE_HELP_POPOVER_ID);
    if (existing instanceof HTMLElement) {
      moduleTooltipPopoverEl = existing;
    } else {
      const popover = document.createElement('div');
      popover.id = MODULE_HELP_POPOVER_ID;
      popover.className = 'module-help-popover';
      popover.setAttribute('role', 'tooltip');
      popover.setAttribute('aria-hidden', 'true');
      document.body.appendChild(popover);
      moduleTooltipPopoverEl = popover;
    }
  }
  bindGlobalModuleTooltipDismiss();
  return moduleTooltipPopoverEl;
}

/**
 * [computeModuleTooltipSafeBounds] サイドバーや固定ヘッダーを避けたツールチップ配置可能な安全領域(ビューポート座標)を算出します。
 * @returns {{ minLeft: number, maxRight: number, minTop: number, maxBottom: number }} 4 方向の安全境界(px)
 */
function computeModuleTooltipSafeBounds() {
  const margin = 12;
  let minLeft = margin;
  const maxRight = Math.max(margin, window.innerWidth - margin);

  const sidebar = document.getElementById('sidebar');
  if (sidebar) {
    const sStyle = window.getComputedStyle(sidebar);
    const sRect = sidebar.getBoundingClientRect();
    if (sStyle.display !== 'none' && sStyle.position !== 'fixed' && sRect.width > 0 && sRect.right > 0 && sRect.left <= 1) {
      minLeft = Math.max(margin, Math.ceil(sRect.right) + margin);
    }
  }

  let minTop = margin;
  const topBars = [document.querySelector('header'), document.getElementById('mobile-topbar')];
  topBars.forEach((bar) => {
    if (!bar) return;
    const bStyle = window.getComputedStyle(bar);
    const bRect = bar.getBoundingClientRect();
    if (bStyle.display !== 'none' && bRect.height > 0 && bRect.bottom > 0 && bRect.top <= 4) {
      minTop = Math.max(minTop, Math.ceil(bRect.bottom) + 8);
    }
  });

  const maxBottom = Math.max(minTop, window.innerHeight - margin);
  return { minLeft, maxRight, minTop, maxBottom };
}

/**
 * [positionModuleHelpPopover] 共有ツールチップを安全領域内へ 4 方向クランプし、上側に入りきらない場合は下側へ自動反転して配置します。
 * @param {HTMLElement} triggerEl - 基点となる「?」ボタン要素
 * @param {HTMLElement} popoverEl - 共有ツールチップ要素
 * @returns {void} なし
 */
function positionModuleHelpPopover(triggerEl, popoverEl) {
  if (!triggerEl || !popoverEl) return;
  const bounds = computeModuleTooltipSafeBounds();
  const availableW = Math.max(160, bounds.maxRight - bounds.minLeft);
  popoverEl.style.maxWidth = `${Math.min(340, availableW)}px`;
  popoverEl.style.left = '0px';
  popoverEl.style.top = '0px';

  const triggerRect = triggerEl.getBoundingClientRect();
  const tipRect = popoverEl.getBoundingClientRect();
  const tipW = tipRect.width;
  const tipH = tipRect.height;

  const preferredLeft = triggerRect.left - 12;
  const maxLeft = Math.max(bounds.minLeft, bounds.maxRight - tipW);
  const clampedLeft = Math.min(Math.max(preferredLeft, bounds.minLeft), maxLeft);

  const gap = 8;
  const aboveTop = triggerRect.top - tipH - gap;
  const belowTop = triggerRect.bottom + gap;
  let placement = 'top';
  let top = aboveTop;
  if (aboveTop < bounds.minTop) {
    const spaceAbove = Math.max(0, triggerRect.top - bounds.minTop);
    const spaceBelow = Math.max(0, bounds.maxBottom - triggerRect.bottom);
    if (belowTop + tipH <= bounds.maxBottom || spaceBelow >= spaceAbove) {
      placement = 'bottom';
      top = belowTop;
    }
  }
  const maxTop = Math.max(bounds.minTop, bounds.maxBottom - tipH);
  const clampedTop = Math.min(Math.max(top, bounds.minTop), maxTop);

  popoverEl.style.left = `${Math.round(clampedLeft)}px`;
  popoverEl.style.top = `${Math.round(clampedTop)}px`;
  popoverEl.dataset.placement = placement;
}

/**
 * [showModuleHelpTooltip] 指定した「?」ボタンの説明文を共有 fixed ポータルに表示し、動的クランプ配置を適用します。
 * @param {HTMLButtonElement} btnEl - 表示基点となる「?」ボタン要素
 * @param {boolean} [pinned=false] - クリック/タップによるピン留め表示の場合は true
 * @returns {void} なし
 * @note XSS 安全のため説明文は必ず textContent で設定します。
 */
function showModuleHelpTooltip(btnEl, pinned = false) {
  if (!btnEl || !btnEl.isConnected) {
    hideModuleHelpTooltip();
    return;
  }
  const text = String(btnEl.dataset.tooltip || '');
  if (!text) {
    hideModuleHelpTooltip();
    return;
  }

  if (activeModuleTooltipBtn && activeModuleTooltipBtn !== btnEl) {
    activeModuleTooltipBtn.setAttribute('aria-expanded', 'false');
    activeModuleTooltipBtn.removeAttribute('aria-describedby');
    activeModuleTooltipBtn.classList.remove('is-active');
  }

  const popover = ensureModuleHelpTooltipPopover();
  popover.textContent = text;
  activeModuleTooltipBtn = btnEl;
  moduleTooltipPinned = Boolean(pinned);

  positionModuleHelpPopover(btnEl, popover);

  popover.classList.add('is-open');
  popover.setAttribute('aria-hidden', 'false');
  btnEl.setAttribute('aria-expanded', 'true');
  btnEl.setAttribute('aria-describedby', MODULE_HELP_POPOVER_ID);
  btnEl.classList.toggle('is-active', moduleTooltipPinned);
}

/**
 * [createFieldHelpTooltip] マウスオーバー・フォーカス・タップ開閉に対応した「?」ヘルプツールチップボタンラッパーを生成します。
 * @param {string} labelText - 対象項目の日本語ラベル
 * @param {string} helpText - ツールチップへ表示する説明文
 * @returns {HTMLElement} ツールチップラッパー要素
 * @note 説明文は data-tooltip へ保持し、表示時は body 直下の共有ポップオーバーへ textContent のみで描画します。
 */
function createFieldHelpTooltip(labelText, helpText) {
  ensureModuleHelpTooltipPopover();

  const wrap = document.createElement('span');
  wrap.className = 'module-help-tip-wrap';

  const btn = document.createElement('button');
  btn.type = 'button';
  btn.className = 'module-help-btn';
  btn.textContent = '?';
  btn.dataset.tooltip = String(helpText || '');
  btn.setAttribute('aria-label', `${labelText} の説明を表示`);
  btn.setAttribute('aria-expanded', 'false');

  btn.addEventListener('mouseenter', () => {
    if (!moduleTooltipPinned) showModuleHelpTooltip(btn, false);
  });
  btn.addEventListener('mouseleave', () => {
    if (!moduleTooltipPinned && activeModuleTooltipBtn === btn) hideModuleHelpTooltip();
  });
  btn.addEventListener('focus', () => {
    if (!moduleTooltipPinned) showModuleHelpTooltip(btn, false);
  });
  btn.addEventListener('blur', () => {
    if (!moduleTooltipPinned && activeModuleTooltipBtn === btn) hideModuleHelpTooltip();
  });
  btn.addEventListener('click', (ev) => {
    ev.preventDefault();
    ev.stopPropagation();
    if (moduleTooltipPinned && activeModuleTooltipBtn === btn) {
      hideModuleHelpTooltip();
    } else {
      showModuleHelpTooltip(btn, true);
    }
  });

  wrap.appendChild(btn);
  return wrap;
}

/**
 * [applyPolicyTone] 選択状態またはチェック状態に応じて拒否系(赤)/許可系(緑)のスタイルクラスとバッジ文言を更新します。
 * @param {HTMLElement|null} controlEl - アクセント枠線を付与する入力要素(任意)
 * @param {HTMLElement|null} badgeEl - ピル型ステータスバッジ要素
 * @param {boolean} isDeny - 拒否(安全側)の場合は true、許可(通過側)の場合は false
 * @param {string} [denyLabel='拒否'] - 拒否系表示文言
 * @param {string} [allowLabel='許可'] - 許可系表示文言
 * @returns {void} なし
 */
function applyPolicyTone(controlEl, badgeEl, isDeny, denyLabel = '拒否', allowLabel = '許可') {
  if (controlEl) {
    controlEl.classList.toggle('policy-tone-deny', Boolean(isDeny));
    controlEl.classList.toggle('policy-tone-allow', !isDeny);
  }
  if (badgeEl) {
    badgeEl.classList.toggle('policy-tone-deny', Boolean(isDeny));
    badgeEl.classList.toggle('policy-tone-allow', !isDeny);
    badgeEl.textContent = isDeny ? denyLabel : allowLabel;
  }
}

/**
 * [createPolicyBadgeElement] 拒否系(赤)/許可系(緑)のピル型ステータスバッジ要素を生成します。
 * @param {boolean} isDeny - 拒否系の場合は true
 * @param {string} [denyLabel='拒否'] - 拒否系表示文言
 * @param {string} [allowLabel='許可'] - 許可系表示文言
 * @returns {HTMLSpanElement} 生成されたバッジ要素
 */
function createPolicyBadgeElement(isDeny, denyLabel = '拒否', allowLabel = '許可') {
  const badge = document.createElement('span');
  badge.className = 'policy-badge';
  applyPolicyTone(null, badge, isDeny, denyLabel, allowLabel);
  return badge;
}

/**
 * [createCheckRowWithHelp] チェックボックス・日本語ラベル・ヘルプツールチップ・任意の拒否/許可バッジ付き行を生成します。
 * @param {string} labelText - 日本語ラベル
 * @param {string} helpText - ツールチップ説明文
 * @param {boolean} checked - 初期チェック状態
 * @param {{ denyLabel: string, allowLabel: string }} [toneConfig] - 反転トーン表示(チェックオフ=拒否/オン=許可)の文言設定
 * @returns {{ rowEl: HTMLDivElement, chkEl: HTMLInputElement, syncTone: () => void }} 要素群とトーン更新関数
 */
function createCheckRowWithHelp(labelText, helpText, checked, toneConfig) {
  const rowEl = document.createElement('div');
  rowEl.className = 'module-check-row';

  const labelEl = document.createElement('label');
  labelEl.className = 'module-check-label';

  const chkEl = document.createElement('input');
  chkEl.type = 'checkbox';
  chkEl.checked = Boolean(checked);

  labelEl.appendChild(chkEl);
  labelEl.appendChild(document.createTextNode(labelText));
  rowEl.appendChild(labelEl);

  if (helpText) {
    rowEl.appendChild(createFieldHelpTooltip(labelText, helpText));
  }

  let badgeEl = null;
  const syncTone = () => {
    if (!toneConfig || !badgeEl) return;
    applyPolicyTone(null, badgeEl, !chkEl.checked, toneConfig.denyLabel, toneConfig.allowLabel);
  };

  if (toneConfig) {
    badgeEl = createPolicyBadgeElement(!chkEl.checked, toneConfig.denyLabel, toneConfig.allowLabel);
    rowEl.appendChild(badgeEl);
    chkEl.addEventListener('change', syncTone);
  }

  return { rowEl, chkEl, syncTone };
}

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
      throw new Error(`グループマッピング ${i + 1} 行目の形式が不正です。「外部グループ名またはDN => JinraiFTPDグループ名」形式で入力してください。`);
    }
    const source = line.slice(0, sepIdx).trim();
    const target = line.slice(sepIdx + 2).trim();
    if (!source || !target) {
      throw new Error(`グループマッピング ${i + 1} 行目では「=>」の左右両方にグループ名または DN を指定してください。`);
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
    helpText,
    hasExisting,
    placeholderWhenExisting,
    placeholderWhenEmpty,
    clearLabelText,
    addLabeledControl,
    makeInput,
  } = options;

  const headerRow = document.createElement('div');
  headerRow.className = 'module-secret-meta';

  if (hasExisting) {
    const setBadge = document.createElement('span');
    setBadge.className = 'module-secret-set-badge';
    setBadge.textContent = '設定済み(変更時のみ入力)';
    headerRow.appendChild(setBadge);
  }

  const inputEl = makeInput('password', '', hasExisting ? placeholderWhenExisting : placeholderWhenEmpty);
  const clearWrap = document.createElement('label');
  clearWrap.className = 'module-secret-clear-label';
  clearWrap.style.display = hasExisting ? 'inline-flex' : 'none';

  const clearChkEl = document.createElement('input');
  clearChkEl.type = 'checkbox';
  clearChkEl.addEventListener('change', () => {
    inputEl.disabled = clearChkEl.checked;
    if (clearChkEl.checked) inputEl.value = '';
  });
  clearWrap.appendChild(clearChkEl);
  clearWrap.appendChild(document.createTextNode(clearLabelText));
  headerRow.appendChild(clearWrap);

  addLabeledControl(parent, labelText, inputEl, headerRow, helpText);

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
  const h = MODULE_FIELD_HELP.webhook;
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
  addLabeledControl(panel, h.url.label, urlInput, null, h.url.help);

  const secretField = createSecretFieldGroup(panel, {
    labelText: h.secret.label,
    helpText: h.secret.help,
    hasExisting: hasExistingSecret,
    placeholderWhenExisting: '変更する場合のみ新しいシークレットを入力',
    placeholderWhenEmpty: '任意(HMAC-SHA256 署名シークレット)',
    clearLabelText: 'シークレットをクリア',
    addLabeledControl,
    makeInput,
  });

  const eventsWrap = document.createElement('div');
  eventsWrap.className = 'module-field-row';
  const eventsLblRow = document.createElement('div');
  eventsLblRow.className = 'module-field-label-row';
  const eventsLbl = document.createElement('span');
  eventsLbl.className = 'module-field-label';
  eventsLbl.textContent = h.events.label;
  eventsLblRow.appendChild(eventsLbl);
  eventsLblRow.appendChild(createFieldHelpTooltip(h.events.label, h.events.help));
  eventsWrap.appendChild(eventsLblRow);

  const eventCheckboxes = [];
  const knownEvents = [
    { value: 'PostLogin', label: 'ログイン' },
    { value: 'PostUpload', label: 'アップロード' },
    { value: 'PostDelete', label: 'ファイル削除' },
    { value: 'MalwareDetected', label: 'マルウェア検知' },
  ];
  const evGrid = document.createElement('div');
  evGrid.className = 'module-events-grid';
  for (const evDef of knownEvents) {
    const evLabel = document.createElement('label');
    const evChk = document.createElement('input');
    evChk.type = 'checkbox';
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
  addLabeledControl(panel, h.timeout.label, timeoutInput, null, h.timeout.help);

  const allowHttpRow = createCheckRowWithHelp(
    h.allowHttp.label,
    h.allowHttp.help,
    allowHttpInit,
    { denyLabel: '平文拒否', allowLabel: '平文許可' }
  );
  panel.appendChild(allowHttpRow.rowEl);

  const serverNameInput = makeInput('text', serverNameInit, '任意(未指定時はサーバー既定名)');
  addLabeledControl(panel, h.serverName.label, serverNameInput, null, h.serverName.help);

  return {
    collectSettings: () => {
      const selectedEvents = eventCheckboxes.filter(x => x.chk.checked).map(x => x.value);
      const parsedTimeout = Number.parseInt(timeoutInput.value, 10);
      return {
        WebhookUrl: urlInput.value.trim(),
        SigningSecret: secretField.resolveValue(),
        Events: selectedEvents,
        TimeoutSeconds: Number.isFinite(parsedTimeout) ? parsedTimeout : timeoutInit,
        AllowInsecureHttp: allowHttpRow.chkEl.checked,
        ServerName: serverNameInput.value.trim(),
      };
    },
    resetFields: () => {
      urlInput.value = urlInit;
      secretField.reset();
      timeoutInput.value = String(timeoutInit);
      allowHttpRow.chkEl.checked = allowHttpInit;
      allowHttpRow.syncTone();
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
  const h = MODULE_FIELD_HELP.clamav;
  const hostInit = String(getModuleSettingValue(effectiveSettings, 'Host', '127.0.0.1') ?? '127.0.0.1');
  const portInit = Number(getModuleSettingValue(effectiveSettings, 'Port', 3310)) || 3310;
  const unixInit = String(getModuleSettingValue(effectiveSettings, 'UnixSocketPath', '') ?? '');
  const timeoutInit = Number(getModuleSettingValue(effectiveSettings, 'TimeoutSeconds', 30)) || 30;
  const failureInit = String(getModuleSettingValue(effectiveSettings, 'FailurePolicy', 'FailClose') ?? 'FailClose').toLowerCase() === 'failopen'
    ? 'FailOpen'
    : 'FailClose';
  const maxSizeInit = Number(getModuleSettingValue(effectiveSettings, 'MaxScanSizeBytes', 26214400)) || 26214400;
  const maxSizePolicyInit = String(getModuleSettingValue(effectiveSettings, 'MaxScanSizePolicy', 'FailClose') ?? 'FailClose').toLowerCase() === 'failopen'
    ? 'FailOpen'
    : 'FailClose';
  const chunkInit = Number(getModuleSettingValue(effectiveSettings, 'ChunkSizeBytes', 65536)) || 65536;

  const hostInput = makeInput('text', hostInit, '127.0.0.1');
  addLabeledControl(panel, h.host.label, hostInput, null, h.host.help);

  const portInput = makeInput('number', portInit);
  portInput.min = '1';
  portInput.max = '65535';
  addLabeledControl(panel, h.port.label, portInput, null, h.port.help);

  const unixInput = makeInput('text', unixInit, '任意(例: /run/clamav/clamd.ctl)');
  addLabeledControl(panel, h.unixSocket.label, unixInput, null, h.unixSocket.help);

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '1';
  timeoutInput.max = '300';
  addLabeledControl(panel, h.timeout.label, timeoutInput, null, h.timeout.help);

  const makePolicyField = (val, denyOptionLabel, allowOptionLabel) => {
    const row = document.createElement('div');
    row.className = 'module-policy-row';

    const sel = document.createElement('select');
    sel.className = 'policy-select module-full-control';
    for (const [optVal, optLabel] of [
      ['FailClose', denyOptionLabel],
      ['FailOpen', allowOptionLabel],
    ]) {
      const opt = document.createElement('option');
      opt.value = optVal;
      opt.textContent = optLabel;
      sel.appendChild(opt);
    }
    sel.value = val;

    const badge = createPolicyBadgeElement(val === 'FailClose', '拒否', '許可');
    const sync = () => applyPolicyTone(sel, badge, sel.value === 'FailClose', '拒否', '許可');
    sync();
    sel.addEventListener('change', sync);

    row.appendChild(sel);
    row.appendChild(badge);
    return { rowEl: row, selEl: sel, sync };
  };

  const failurePolicy = makePolicyField(
    failureInit,
    'アップロードを拒否(安全側)',
    'スキャンせずアップロードを許可'
  );
  addLabeledControl(panel, h.failurePolicy.label, failurePolicy.rowEl, null, h.failurePolicy.help);

  const maxSizeInput = makeInput('number', maxSizeInit);
  maxSizeInput.min = '1';
  const maxSizeHint = document.createElement('div');
  maxSizeHint.className = 'module-field-hint';
  const updateMaxSizeHint = () => {
    const n = Number(maxSizeInput.value);
    maxSizeHint.textContent = Number.isFinite(n) && n > 0
      ? `目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB`
      : '1 以上のバイト数を入力してください。';
  };
  updateMaxSizeHint();
  maxSizeInput.addEventListener('input', updateMaxSizeHint);
  addLabeledControl(panel, h.maxScanSize.label, maxSizeInput, maxSizeHint, h.maxScanSize.help);

  const maxSizePolicy = makePolicyField(
    maxSizePolicyInit,
    '上限超過ファイルを拒否',
    'スキャンをスキップして許可'
  );
  addLabeledControl(panel, h.maxScanSizePolicy.label, maxSizePolicy.rowEl, null, h.maxScanSizePolicy.help);

  const chunkInput = makeInput('number', chunkInit);
  chunkInput.min = '4096';
  chunkInput.max = '1048576';
  addLabeledControl(panel, h.chunkSize.label, chunkInput, null, h.chunkSize.help);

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
        FailurePolicy: failurePolicy.selEl.value,
        MaxScanSizeBytes: Number.isFinite(parsedMaxSize) ? parsedMaxSize : maxSizeInit,
        MaxScanSizePolicy: maxSizePolicy.selEl.value,
        ChunkSizeBytes: Number.isFinite(parsedChunk) ? parsedChunk : chunkInit,
      };
    },
    resetFields: () => {
      hostInput.value = hostInit;
      portInput.value = String(portInit);
      unixInput.value = unixInit;
      timeoutInput.value = String(timeoutInit);
      failurePolicy.selEl.value = failureInit;
      failurePolicy.sync();
      maxSizeInput.value = String(maxSizeInit);
      updateMaxSizeHint();
      maxSizePolicy.selEl.value = maxSizePolicyInit;
      maxSizePolicy.sync();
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
  const h = MODULE_FIELD_HELP.s3;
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
  addLabeledControl(panel, h.endpoint.label, endpointInput, null, h.endpoint.help);

  const regionInput = makeInput('text', regionInit, 'us-east-1');
  addLabeledControl(panel, h.region.label, regionInput, null, h.region.help);

  const accessKeyInput = makeInput('text', accessKeyInit, '任意(IAM アクセスキー ID)');
  addLabeledControl(panel, h.accessKey.label, accessKeyInput, null, h.accessKey.help);

  const secretField = createSecretFieldGroup(panel, {
    labelText: h.secretKey.label,
    helpText: h.secretKey.help,
    hasExisting: hasExistingSecret,
    placeholderWhenExisting: '変更する場合のみ新しいシークレットを入力',
    placeholderWhenEmpty: '任意(シークレットアクセスキー)',
    clearLabelText: 'シークレットをクリア',
    addLabeledControl,
    makeInput,
  });

  const forcePathRow = createCheckRowWithHelp(h.forcePathStyle.label, h.forcePathStyle.help, forcePathInit);
  panel.appendChild(forcePathRow.rowEl);

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '5';
  timeoutInput.max = '600';
  addLabeledControl(panel, h.timeout.label, timeoutInput, null, h.timeout.help);

  const thresholdInput = makeInput('number', thresholdInit);
  thresholdInput.min = '1';
  const thresholdHint = document.createElement('div');
  thresholdHint.className = 'module-field-hint';
  const updateThresholdHint = () => {
    const n = Number(thresholdInput.value);
    thresholdHint.textContent = Number.isFinite(n) && n > 0
      ? `目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB`
      : '1 以上のバイト数を入力してください。';
  };
  updateThresholdHint();
  thresholdInput.addEventListener('input', updateThresholdHint);
  addLabeledControl(panel, h.multipartThreshold.label, thresholdInput, thresholdHint, h.multipartThreshold.help);

  const partSizeInput = makeInput('number', partSizeInit);
  partSizeInput.min = '5242880';
  const partSizeHint = document.createElement('div');
  partSizeHint.className = 'module-field-hint';
  const updatePartSizeHint = () => {
    const n = Number(partSizeInput.value);
    partSizeHint.textContent = Number.isFinite(n) && n >= 5242880
      ? `目安: 約 ${(n / (1024 * 1024)).toFixed(2)} MiB (最小 5 MiB = 5242880 バイト以上)`
      : 'S3 仕様により最小 5 MiB (5242880 バイト) 以上が必要です。';
  };
  updatePartSizeHint();
  partSizeInput.addEventListener('input', updatePartSizeHint);
  addLabeledControl(panel, h.multipartPartSize.label, partSizeInput, partSizeHint, h.multipartPartSize.help);

  const maxRenameInput = makeInput('number', maxRenameInit);
  maxRenameInput.min = '1';
  maxRenameInput.max = '100000';
  addLabeledControl(panel, h.maxRenameObjects.label, maxRenameInput, null, h.maxRenameObjects.help);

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
        DefaultForcePathStyle: forcePathRow.chkEl.checked,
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
      forcePathRow.chkEl.checked = forcePathInit;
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
  const h = MODULE_FIELD_HELP.ldap;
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
    const heading = document.createElement('div');
    heading.className = 'module-section-heading';
    heading.textContent = text;
    panel.appendChild(heading);
  };

  const makeWarnBox = (text) => {
    const box = document.createElement('div');
    box.className = 'module-warn-box hidden';
    box.setAttribute('role', 'alert');
    box.textContent = text;
    return box;
  };

  const makeSelect = (options, selectedValue) => {
    const sel = document.createElement('select');
    sel.className = 'module-full-control';
    for (const [val, label] of options) {
      const opt = document.createElement('option');
      opt.value = val;
      opt.textContent = label;
      opt.selected = val === selectedValue;
      sel.appendChild(opt);
    }
    return sel;
  };

  // ① 接続・TLS 設定
  addSectionHeading('① 接続・TLS 設定');
  const hostInput = makeInput('text', hostInit, '例: ldap.example.com');
  addLabeledControl(panel, h.host.label, hostInput, null, h.host.help);

  const secModeSel = makeSelect([
    ['Ldaps', 'LDAPS (推奨・既定ポート 636)'],
    ['StartTls', 'StartTLS (暗号化昇格・既定ポート 389)'],
    ['Plain', '平文通信 (非推奨・既定ポート 389)'],
  ], secModeInit);
  addLabeledControl(panel, h.securityMode.label, secModeSel, null, h.securityMode.help);

  const plainWarnBox = makeWarnBox('平文 LDAP はパスワードが暗号化されません。LDAPS または StartTLS の利用を強く推奨します。');
  panel.appendChild(plainWarnBox);

  const portInput = makeInput('number', portInit);
  portInput.min = '1';
  portInput.max = '65535';
  addLabeledControl(panel, h.port.label, portInput, null, h.port.help);

  let portUserEdited = portInit !== 636 && portInit !== 389;
  portInput.addEventListener('input', () => {
    const v = Number.parseInt(portInput.value, 10);
    portUserEdited = v !== 636 && v !== 389;
  });

  const allowUntrustedRow = createCheckRowWithHelp(
    h.allowUntrusted.label,
    h.allowUntrusted.help,
    allowUntrustedInit,
    { denyLabel: '未検証拒否', allowLabel: '未検証許可' }
  );
  panel.appendChild(allowUntrustedRow.rowEl);

  const untrustedWarnBox = makeWarnBox('サーバー証明書の検証が無効化されます。テスト環境以外での利用は非推奨です。');
  panel.appendChild(untrustedWarnBox);

  const updateSecurityWarnings = () => {
    plainWarnBox.classList.toggle('hidden', secModeSel.value !== 'Plain');
    untrustedWarnBox.classList.toggle('hidden', !allowUntrustedRow.chkEl.checked);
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
  allowUntrustedRow.chkEl.addEventListener('change', updateSecurityWarnings);
  updateSecurityWarnings();

  const timeoutInput = makeInput('number', timeoutInit);
  timeoutInput.min = '1';
  timeoutInput.max = '120';
  addLabeledControl(panel, h.timeout.label, timeoutInput, null, h.timeout.help);

  // ② ディレクトリ検索・バインド設定
  addSectionHeading('② ディレクトリ検索・バインド設定');
  const baseDnInput = makeInput('text', baseDnInit, '例: dc=example,dc=com');
  addLabeledControl(panel, h.baseDn.label, baseDnInput, null, h.baseDn.help);

  const bindDnInput = makeInput('text', bindDnInit, '例: cn=readonly,dc=example,dc=com');
  addLabeledControl(panel, h.bindDn.label, bindDnInput, null, h.bindDn.help);

  const bindPwdField = createSecretFieldGroup(panel, {
    labelText: h.bindPassword.label,
    helpText: h.bindPassword.help,
    hasExisting: hasExistingBindPwd,
    placeholderWhenExisting: '変更する場合のみ新しいパスワードを入力',
    placeholderWhenEmpty: '任意(バインド DN 指定時に使用)',
    clearLabelText: 'パスワードをクリア',
    addLabeledControl,
    makeInput,
  });

  const userDnTemplateInput = makeInput('text', userDnTemplateInit, '空欄時は Search+Bind モード (例: uid={username},ou=users,dc=example,dc=com)');
  addLabeledControl(panel, h.userDnTemplate.label, userDnTemplateInput, null, h.userDnTemplate.help);

  const userFilterInput = makeInput('text', userFilterInit, '(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))');
  addLabeledControl(panel, h.userSearchFilter.label, userFilterInput, null, h.userSearchFilter.help);

  const scopeSel = makeSelect([
    ['Subtree', '配下すべて'],
    ['OneLevel', '直下のみ'],
    ['Base', '基準 DN のみ'],
  ], scopeInit);
  addLabeledControl(panel, h.userSearchScope.label, scopeSel, null, h.userSearchScope.help);

  const subjectAttrInput = makeInput('text', subjectAttrInit, '例: entryUUID / objectGUID');
  addLabeledControl(panel, h.subjectAttr.label, subjectAttrInput, null, h.subjectAttr.help);

  const displayNameAttrInput = makeInput('text', displayNameAttrInit, 'displayName');
  addLabeledControl(panel, h.displayNameAttr.label, displayNameAttrInput, null, h.displayNameAttr.help);

  // ③ グループ・権限マッピング
  addSectionHeading('③ グループ・権限マッピング');
  const memberOfAttrInput = makeInput('text', memberOfAttrInit, 'memberOf');
  addLabeledControl(panel, h.memberOfAttr.label, memberOfAttrInput, null, h.memberOfAttr.help);

  const groupSearchBaseInput = makeInput('text', groupSearchBaseInit, '空欄時はベース DN を使用');
  addLabeledControl(panel, h.groupSearchBase.label, groupSearchBaseInput, null, h.groupSearchBase.help);

  const groupSearchFilterInput = makeInput('text', groupSearchFilterInit, '例: (&(objectClass=groupOfNames)(member={userDn}))');
  addLabeledControl(panel, h.groupSearchFilter.label, groupSearchFilterInput, null, h.groupSearchFilter.help);

  const groupNameAttrInput = makeInput('text', groupNameAttrInit, 'cn');
  addLabeledControl(panel, h.groupNameAttr.label, groupNameAttrInput, null, h.groupNameAttr.help);

  const groupMappingHint = document.createElement('div');
  groupMappingHint.className = 'module-field-hint';
  groupMappingHint.textContent = '1 行 1 件で「外部グループ名または DN => JinraiFTPD グループ名」形式で入力してください。DN 内に = が含まれるため => で区切ります。';
  const groupMappingTextarea = document.createElement('textarea');
  groupMappingTextarea.className = 'module-textarea';
  groupMappingTextarea.rows = 4;
  groupMappingTextarea.value = groupMappingInitText;
  groupMappingTextarea.placeholder = '例: CN=FTP Admins,OU=Groups,DC=example,DC=com => ftp-admins';
  addLabeledControl(panel, h.groupMapping.label, groupMappingTextarea, groupMappingHint, h.groupMapping.help);

  const defaultGroupInput = makeInput('text', defaultGroupInit, '任意(全 LDAP ユーザーに付与する既定グループ)');
  addLabeledControl(panel, h.defaultGroup.label, defaultGroupInput, null, h.defaultGroup.help);

  const reqGroupsHint = document.createElement('div');
  reqGroupsHint.className = 'module-field-hint';
  reqGroupsHint.textContent = '1 行 1 グループで入力してください。1 件以上指定すると、いずれかに所属するユーザーのみログインできます。';
  const reqGroupsTextarea = document.createElement('textarea');
  reqGroupsTextarea.className = 'module-textarea';
  reqGroupsTextarea.rows = 3;
  reqGroupsTextarea.value = requiredGroupsInitText;
  reqGroupsTextarea.placeholder = '例: ftp-users';
  addLabeledControl(panel, h.requiredGroups.label, reqGroupsTextarea, reqGroupsHint, h.requiredGroups.help);

  const userLevelSel = makeSelect([
    ['Normal', '一般ユーザー'],
    ['Guest', 'ゲスト'],
    ['Super', '上位ユーザー'],
    ['Root', '管理者権限'],
  ], userLevelInit);
  addLabeledControl(panel, h.defaultUserLevel.label, userLevelSel, null, h.defaultUserLevel.help);

  const defaultHomeInput = makeInput('text', defaultHomeInit, '/');
  addLabeledControl(panel, h.defaultHomePath.label, defaultHomeInput, null, h.defaultHomePath.help);

  const priorityInput = makeInput('number', effectivePriorityInit);
  addLabeledControl(panel, h.priority.label, priorityInput, null, h.priority.help);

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
        AllowUntrustedCertificate: allowUntrustedRow.chkEl.checked,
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
      allowUntrustedRow.chkEl.checked = allowUntrustedInit;
      allowUntrustedRow.syncTone();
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
  const h = MODULE_FIELD_HELP.generic;
  const jsonInitText = JSON.stringify(effectiveSettings && typeof effectiveSettings === 'object' ? effectiveSettings : {}, null, 2);
  const jsonHint = document.createElement('div');
  jsonHint.className = 'module-field-hint';
  jsonHint.textContent = '機密値が "********" の項目はそのまま送信すると既存のシークレットが保持されます。';

  const jsonTextarea = document.createElement('textarea');
  jsonTextarea.className = 'module-textarea';
  jsonTextarea.rows = 6;
  jsonTextarea.value = jsonInitText;
  addLabeledControl(panel, h.json.label, jsonTextarea, jsonHint, h.json.help);

  return {
    collectSettings: () => {
      const parsed = JSON.parse(jsonTextarea.value || '{}');
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
        throw new Error('モジュール設定は JSON オブジェクト形式で入力してください。');
      }
      return parsed;
    },
    resetFields: () => {
      jsonTextarea.value = jsonInitText;
    },
  };
}
