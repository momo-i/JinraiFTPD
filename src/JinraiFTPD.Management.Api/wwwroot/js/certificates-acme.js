/**
 * @file certificates-acme.js
 * @description ACME v2 証明書取得ウィザード・ドラフト保存/復元・ZeroSSL EAB・ドメイン検証実行
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-21
 */

let acmeWizardStep = 1;
let lastGeneratedHookFiles = [];
let acmeDraftListenersBound = false;
let acmeDraftAutoSaveTimer = null;
let suppressAcmeDraftAutoSave = false;
let acmeWizardLastSavedUtc = null;
let acmeWizardResumedUtc = null;
let savedReusableZeroSslEab = null;

/**
 * [renderAcmeWizardTimestampIndicators] 再開バナーおよび自動保存インジケーターを表示タイムゾーンで描画します。
 * @returns {void} なし
 */
function renderAcmeWizardTimestampIndicators() {
  const resumeEl = document.getElementById('acme-wiz-resume-banner');
  if (resumeEl) {
    if (acmeWizardResumedUtc) {
      resumeEl.textContent = `前回の作業途中から再開しています(最終保存: ${formatDisplayDateTime(acmeWizardResumedUtc, 'datetime-sec')})`;
      resumeEl.classList.remove('hidden');
    } else {
      resumeEl.textContent = '';
      resumeEl.classList.add('hidden');
    }
  }
  const autoEl = document.getElementById('acme-wiz-autosave-status');
  if (autoEl) {
    autoEl.textContent = acmeWizardLastSavedUtc
      ? `自動保存済み ${formatDisplayDateTime(acmeWizardLastSavedUtc, 'time-sec')}`
      : '';
  }
}

/**
 * [updateReusableZeroSslButton] 保存済みの再利用 ZeroSSL EAB ボタンの表示状態を更新します。
 * @returns {void} なし
 */
function updateReusableZeroSslButton() {
  const btn = document.getElementById('btn-acme-zssl-reuse');
  if (!btn) return;
  const available = !!(savedReusableZeroSslEab && savedReusableZeroSslEab.eabKid && savedReusableZeroSslEab.eabHmacKey);
  btn.classList.toggle('hidden', !available);
}

/**
 * [collectAcmeWizardDraftRequest] 現在のウィザード状態および全入力値をドラフト保存 DTO として収集します（ZeroSSL API キーは除外）。
 * @returns {object} PUT /api/v1/certificates/acme/wizard-draft 用ペイロード
 */
function collectAcmeWizardDraftRequest() {
  return {
    currentStep: acmeWizardStep,
    eabKid: v('acme-eab-kid').trim() || null,
    eabHmacKey: v('acme-eab-hmac').trim() || null,
    payload: {
      acmeProvider: v('acme-provider') || 'LetsEncrypt',
      customDirectoryUrl: v('acme-custom-url').trim(),
      usage: v('acme-usage') || 'Ftps',
      certName: v('acme-name').trim(),
      email: v('acme-email').trim(),
      domainsText: v('acme-domains').trim(),
      challengeType: v('acme-challenge-type') || 'Http01BuiltIn',
      httpPort: Number(v('acme-http-port') || 80),
      webrootPath: v('acme-webroot-path').trim(),
      useReverseProxyOnly: !!document.getElementById('acme-reverse-proxy-only')?.checked,
      isHookBuilderMode: v('acme-hook-mode') === 'builder',
      hookChallengeType: v('acme-hook-ctype') || 'dns-01',
      hookCreateScriptPath: v('acme-hook-create').trim(),
      hookCleanupScriptPath: v('acme-hook-cleanup').trim(),
      hookArguments: v('acme-hook-args').trim(),
      hookSelectedTemplate: v('acme-hook-template') || 'WindowsDns',
      hookDnsServer: v('acme-hb-dns-server'),
      hookDnsZone: v('acme-hb-dns-zone'),
      hookTsigKeyPath: v('acme-hb-tsig-key'),
      hookNsupdatePath: v('acme-hb-nsupdate'),
      hookHttpTransferMethod: v('acme-hb-http-method') || 'Smb',
      hookRemoteWebrootPath: v('acme-hb-remote-webroot'),
      hookScpSshKeyPath: v('acme-hb-scp-key'),
      hookTeraTermHost: v('acme-hb-tt-host'),
      hookTeraTermPort: Number(v('acme-hb-tt-port') || 22),
      hookTeraTermUsername: v('acme-hb-tt-user'),
      hookTeraTermAuthMode: v('acme-hb-tt-auth') || 'KeyFile',
      hookTeraTermKeyFilePath: v('acme-hb-tt-keyfile'),
      hookTeraTermPasswordFilePath: v('acme-hb-tt-passfile'),
      hookTeraTermMacroExePath: v('acme-hb-tt-exe'),
      hookTeraTermRemoteWebrootPath: v('acme-hb-tt-webroot'),
      hookTeraTermRemoteTsigKeyPath: v('acme-hb-tt-tsig'),
      hookGenericChallengeType: v('acme-hb-generic-ctype') || 'dns-01',
      hookDeployDirectory: v('acme-hook-deploy-dir'),
      autoRenewEnabled: !!document.getElementById('acme-auto-renew')?.checked,
      renewBeforeDays: Number(v('acme-renew-days') || 30),
      applyImmediately: !!document.getElementById('acme-apply-now')?.checked
    }
  };
}

/**
 * [setInputVal] 指定要素が存在する場合に値を設定します。
 * @param {string} id - 要素 ID
 * @param {string|number} val - 設定値
 * @returns {void} なし
 */
function setInputVal(id, val) {
  const el = document.getElementById(id);
  if (el) el.value = val ?? '';
}

/**
 * [applyAcmeWizardDraft] サーバーから取得したドラフト情報でウィザード全入力欄・ステップ・待機パネルを復元します。
 * @param {object} draft - GET /api/v1/certificates/acme/wizard-draft の応答
 * @returns {void} なし
 */
function applyAcmeWizardDraft(draft) {
  if (!draft) return;
  if (draft.hasSavedZeroSslEab && draft.savedZeroSslEabKid && draft.savedZeroSslEabHmacKey) {
    savedReusableZeroSslEab = { eabKid: draft.savedZeroSslEabKid, eabHmacKey: draft.savedZeroSslEabHmacKey };
  } else {
    savedReusableZeroSslEab = null;
  }
  updateReusableZeroSslButton();

  if (!draft.hasDraft || !draft.payload) {
    acmeWizardResumedUtc = null;
    renderAcmeWizardTimestampIndicators();
  if (cachedBackupPreview) {
    renderBackupPreviewMetadata();
  }
  if (cachedAutoBackupSettings) {
    renderAutoBackupLastRun();
  }
  if (cachedBackupFileList) {
    renderBackupFilesTable();
  }
    return;
  }

  suppressAcmeDraftAutoSave = true;
  try {
    const p = draft.payload;
    setInputVal('acme-provider', p.acmeProvider || 'LetsEncrypt');
    setInputVal('acme-custom-url', p.customDirectoryUrl || '');
    setInputVal('acme-eab-kid', draft.eabKid || '');
    setInputVal('acme-eab-hmac', draft.eabHmacKey || '');
    setInputVal('acme-usage', p.usage || 'Ftps');
    setInputVal('acme-name', p.certName || '');
    setInputVal('acme-email', p.email || '');
    setInputVal('acme-domains', p.domainsText || '');
    setInputVal('acme-challenge-type', p.challengeType || 'Http01BuiltIn');
    setInputVal('acme-http-port', p.httpPort || 80);
    setInputVal('acme-webroot-path', p.webrootPath || '');
    const rp = document.getElementById('acme-reverse-proxy-only');
    if (rp) rp.checked = !!p.useReverseProxyOnly;
    setInputVal('acme-hook-ctype', p.hookChallengeType || 'dns-01');
    setInputVal('acme-hook-create', p.hookCreateScriptPath || '');
    setInputVal('acme-hook-cleanup', p.hookCleanupScriptPath || '');
    setInputVal('acme-hook-args', p.hookArguments || '');
    setInputVal('acme-hook-template', p.hookSelectedTemplate || 'WindowsDns');
    setInputVal('acme-hb-dns-server', p.hookDnsServer ?? '192.168.1.10');
    setInputVal('acme-hb-dns-zone', p.hookDnsZone ?? 'example.com');
    setInputVal('acme-hb-tsig-key', p.hookTsigKeyPath ?? 'C:\\JinraiFTPD\\keys\\acme-tsig.key');
    setInputVal('acme-hb-nsupdate', p.hookNsupdatePath ?? 'C:\\Program Files\\ISC BIND 9\\bin\\nsupdate.exe');
    setInputVal('acme-hb-http-method', p.hookHttpTransferMethod || 'Smb');
    setInputVal('acme-hb-remote-webroot', p.hookRemoteWebrootPath ?? '\\\\web-pc\\webroot');
    setInputVal('acme-hb-scp-key', p.hookScpSshKeyPath ?? 'C:\\JinraiFTPD\\keys\\id_ed25519');
    setInputVal('acme-hb-tt-host', p.hookTeraTermHost ?? '192.168.1.20');
    setInputVal('acme-hb-tt-port', p.hookTeraTermPort || 22);
    setInputVal('acme-hb-tt-user', p.hookTeraTermUsername ?? 'acme');
    setInputVal('acme-hb-tt-auth', p.hookTeraTermAuthMode || 'KeyFile');
    setInputVal('acme-hb-tt-keyfile', p.hookTeraTermKeyFilePath ?? 'C:\\JinraiFTPD\\keys\\id_ed25519');
    setInputVal('acme-hb-tt-passfile', p.hookTeraTermPasswordFilePath ?? '');
    setInputVal('acme-hb-tt-exe', p.hookTeraTermMacroExePath ?? 'C:\\Program Files\\teraterm5\\ttpmacro.exe');
    setInputVal('acme-hb-tt-webroot', p.hookTeraTermRemoteWebrootPath ?? '/var/www/html');
    setInputVal('acme-hb-tt-tsig', p.hookTeraTermRemoteTsigKeyPath ?? '/etc/bind/acme-tsig.key');
    setInputVal('acme-hb-generic-ctype', p.hookGenericChallengeType || 'dns-01');
    setInputVal('acme-hook-deploy-dir', p.hookDeployDirectory ?? 'C:\\JinraiFTPD\\scripts');

    const ar = document.getElementById('acme-auto-renew');
    if (ar) ar.checked = p.autoRenewEnabled !== false;
    setInputVal('acme-renew-days', p.renewBeforeDays || 30);
    const ap = document.getElementById('acme-apply-now');
    if (ap) ap.checked = p.applyImmediately !== false;

    switchAcmeHookMode(p.isHookBuilderMode ? 'builder' : 'direct');
    setAcmeWizardStep(draft.currentStep || 1);

    if (draft.pendingCertificateId && Array.isArray(draft.pendingDnsChallenges) && draft.pendingDnsChallenges.length > 0) {
      renderPendingDnsPanel(draft.pendingCertificateId, draft.pendingDnsChallenges);
    }

    acmeWizardResumedUtc = draft.updatedAtUtc || null;
    acmeWizardLastSavedUtc = draft.updatedAtUtc || null;
    renderAcmeWizardTimestampIndicators();
  if (cachedBackupPreview) {
    renderBackupPreviewMetadata();
  }
  if (cachedAutoBackupSettings) {
    renderAutoBackupLastRun();
  }
  if (cachedBackupFileList) {
    renderBackupFilesTable();
  }
  } finally {
    suppressAcmeDraftAutoSave = false;
  }
}

/**
 * [resetAcmeWizardToInitialState] ウィザード全入力項目とステップ状態を Step 1 の既定値へ初期化します。
 * @returns {void} なし
 */
function resetAcmeWizardToInitialState() {
  suppressAcmeDraftAutoSave = true;
  try {
    if (acmeDraftAutoSaveTimer) {
      clearTimeout(acmeDraftAutoSaveTimer);
      acmeDraftAutoSaveTimer = null;
    }
    setInputVal('acme-provider', 'LetsEncrypt');
    setInputVal('acme-custom-url', '');
    setInputVal('acme-eab-kid', '');
    setInputVal('acme-eab-hmac', '');
    setInputVal('acme-zssl-apikey', '');
    setInputVal('acme-usage', 'Ftps');
    setInputVal('acme-name', '');
    setInputVal('acme-email', '');
    setInputVal('acme-domains', '');
    setInputVal('acme-challenge-type', 'Http01BuiltIn');
    setInputVal('acme-http-port', 80);
    setInputVal('acme-webroot-path', '');
    const rp = document.getElementById('acme-reverse-proxy-only');
    if (rp) rp.checked = false;
    setInputVal('acme-hook-ctype', 'dns-01');
    setInputVal('acme-hook-create', '');
    setInputVal('acme-hook-cleanup', '');
    setInputVal('acme-hook-args', '');
    setInputVal('acme-hook-template', 'WindowsDns');
    setInputVal('acme-hb-dns-server', '192.168.1.10');
    setInputVal('acme-hb-dns-zone', 'example.com');
    setInputVal('acme-hb-tsig-key', 'C:\\JinraiFTPD\\keys\\acme-tsig.key');
    setInputVal('acme-hb-nsupdate', 'C:\\Program Files\\ISC BIND 9\\bin\\nsupdate.exe');
    setInputVal('acme-hb-http-method', 'Smb');
    setInputVal('acme-hb-remote-webroot', '\\\\web-pc\\webroot');
    setInputVal('acme-hb-scp-key', 'C:\\JinraiFTPD\\keys\\id_ed25519');
    setInputVal('acme-hb-tt-host', '192.168.1.20');
    setInputVal('acme-hb-tt-port', 22);
    setInputVal('acme-hb-tt-user', 'acme');
    setInputVal('acme-hb-tt-auth', 'KeyFile');
    setInputVal('acme-hb-tt-keyfile', 'C:\\JinraiFTPD\\keys\\id_ed25519');
    setInputVal('acme-hb-tt-passfile', '');
    setInputVal('acme-hb-tt-exe', 'C:\\Program Files\\teraterm5\\ttpmacro.exe');
    setInputVal('acme-hb-tt-webroot', '/var/www/html');
    setInputVal('acme-hb-tt-tsig', '/etc/bind/acme-tsig.key');
    setInputVal('acme-hb-generic-ctype', 'dns-01');
    setInputVal('acme-hook-deploy-dir', 'C:\\JinraiFTPD\\scripts');
    const ar = document.getElementById('acme-auto-renew');
    if (ar) ar.checked = true;
    setInputVal('acme-renew-days', 30);
    const ap = document.getElementById('acme-apply-now');
    if (ap) ap.checked = true;
    showZeroSslEabFeedback('', false);
    switchAcmeHookMode('direct');
    setAcmeWizardStep(1);
    renderPendingDnsPanel(null, []);
    acmeWizardResumedUtc = null;
    acmeWizardLastSavedUtc = null;
    renderAcmeWizardTimestampIndicators();
  if (cachedBackupPreview) {
    renderBackupPreviewMetadata();
  }
  if (cachedAutoBackupSettings) {
    renderAutoBackupLastRun();
  }
  if (cachedBackupFileList) {
    renderBackupFilesTable();
  }
  } finally {
    suppressAcmeDraftAutoSave = false;
  }
}

/**
 * [saveAcmeWizardDraftNow] 現在のウィザード状態をサーバーへ即座に保存し、保存インジケーターを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveAcmeWizardDraftNow() {
  if (suppressAcmeDraftAutoSave || currentRole !== 'SuperAdmin') return;
  if (acmeDraftAutoSaveTimer) {
    clearTimeout(acmeDraftAutoSaveTimer);
    acmeDraftAutoSaveTimer = null;
  }
  const r = await api('/api/v1/certificates/acme/wizard-draft', 'PUT', collectAcmeWizardDraftRequest());
  if (r.ok && r.data?.updatedAtUtc) {
    acmeWizardLastSavedUtc = r.data.updatedAtUtc;
    renderAcmeWizardTimestampIndicators();
  if (cachedBackupPreview) {
    renderBackupPreviewMetadata();
  }
  if (cachedAutoBackupSettings) {
    renderAutoBackupLastRun();
  }
  if (cachedBackupFileList) {
    renderBackupFilesTable();
  }
  }
}

/**
 * [scheduleAcmeDraftAutoSave] 入力変更後に 900ms デバウンスしてウィザード状態を自動保存します。
 * @returns {void} なし
 */
function scheduleAcmeDraftAutoSave() {
  if (suppressAcmeDraftAutoSave || currentRole !== 'SuperAdmin') return;
  if (acmeDraftAutoSaveTimer) {
    clearTimeout(acmeDraftAutoSaveTimer);
  }
  acmeDraftAutoSaveTimer = setTimeout(() => {
    acmeDraftAutoSaveTimer = null;
    void saveAcmeWizardDraftNow();
  }, 900);
}

/**
 * [bindAcmeDraftAutoSaveListeners] #cert-tab-acme 内の入力要素へ自動保存リスナー（API キー欄を除く）を 1 回だけ登録します。
 * @returns {void} なし
 */
function bindAcmeDraftAutoSaveListeners() {
  if (acmeDraftListenersBound) return;
  const root = document.getElementById('cert-tab-acme');
  if (!root) return;
  acmeDraftListenersBound = true;
  root.addEventListener('input', ev => {
    const id = ev?.target?.id;
    if (id === 'acme-zssl-apikey') return;
    scheduleAcmeDraftAutoSave();
  });
  root.addEventListener('change', ev => {
    const id = ev?.target?.id;
    if (id === 'acme-zssl-apikey' || ev?.target?.name === 'acme-zssl-mode') return;
    scheduleAcmeDraftAutoSave();
  });
}

/**
 * [loadAcmeWizardDraft] 保存済みウィザードドラフトおよび再利用可能 EAB 情報をサーバーから取得して反映します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function loadAcmeWizardDraft() {
  if (currentRole !== 'SuperAdmin') return;
  const r = await api('/api/v1/certificates/acme/wizard-draft');
  if (r.ok && r.data) {
    applyAcmeWizardDraft(r.data);
  }
}

/**
 * [reuseSavedZeroSslEab] サーバーへ保持されている前回の ZeroSSL EAB 認証情報を入力欄へ復元します。
 * @returns {void} なし
 */
function reuseSavedZeroSslEab() {
  if (!savedReusableZeroSslEab) return;
  setInputVal('acme-eab-kid', savedReusableZeroSslEab.eabKid || '');
  setInputVal('acme-eab-hmac', savedReusableZeroSslEab.eabHmacKey || '');
  showZeroSslEabFeedback('前回取得した ZeroSSL EAB 認証情報を入力欄へセットしました。', false);
  void saveAcmeWizardDraftNow();
}

/**
 * [openAcmeWizardAbortModal] ウィザード中止確認ダイアログを開きます。
 * @returns {void} なし
 */
function openAcmeWizardAbortModal() {
  document.getElementById('acme-wiz-abort-modal')?.classList.remove('hidden');
}

/**
 * [closeAcmeWizardAbortModal] ウィザード中止確認ダイアログを閉じます。
 * @returns {void} なし
 */
function closeAcmeWizardAbortModal() {
  document.getElementById('acme-wiz-abort-modal')?.classList.add('hidden');
}

/**
 * [onAcmeProviderOrChallengeChanged] CA プロバイダおよびチャレンジ方式選択に応じて警告バナーおよび設定入力欄の表示を切り替えます。
 * @returns {void} なし
 */
function onAcmeProviderOrChallengeChanged() {
  const provider = v('acme-provider');
  document.getElementById('acme-zerossl-warning')?.classList.toggle('hidden', provider !== 'ZeroSSL');
  document.getElementById('acme-custom-url-row')?.classList.toggle('hidden', provider !== 'Custom');
  document.getElementById('acme-eab-row')?.classList.toggle('hidden', provider !== 'ZeroSSL');
  if (provider === 'ZeroSSL') {
    onZeroSslEabModeChanged(false);
  }

  const ct = v('acme-challenge-type');
  document.getElementById('acme-cfg-http-builtin')?.classList.toggle('hidden', ct !== 'Http01BuiltIn');
  document.getElementById('acme-cfg-http-webroot')?.classList.toggle('hidden', ct !== 'Http01Webroot');
  document.getElementById('acme-cfg-dns-manual')?.classList.toggle('hidden', ct !== 'Dns01Manual');
  document.getElementById('acme-cfg-hook')?.classList.toggle('hidden', ct !== 'ExternalHook');

  ['Http01BuiltIn', 'Http01Webroot', 'Dns01Manual', 'ExternalHook'].forEach(key => {
    document.getElementById(`acme-card-${key}`)?.classList.toggle('selected', ct === key);
    const radio = document.getElementById(`acme-radio-${key}`);
    if (radio) radio.checked = (ct === key);
  });

  const autoRenewEl = document.getElementById('acme-auto-renew');
  const autoRenewNote = document.getElementById('acme-auto-renew-note');
  if (autoRenewEl) {
    if (ct === 'Dns01Manual') {
      autoRenewEl.checked = false;
      autoRenewEl.disabled = true;
      autoRenewNote?.classList.remove('hidden');
    } else {
      autoRenewEl.disabled = false;
      autoRenewNote?.classList.add('hidden');
    }
  }
  updateAcmeStep4ManagementNotice();
}

/**
 * [selectAcmeChallenge] Step 2 のカード選択からチャレンジ方式を更新し関連表示を同期します。
 * @param {string} challengeType - チャレンジ方式識別子
 * @returns {void} なし
 */
function selectAcmeChallenge(challengeType) {
  const hidden = document.getElementById('acme-challenge-type');
  if (hidden) hidden.value = challengeType;
  onAcmeProviderOrChallengeChanged();
}

/**
 * [onZeroSslEabModeChanged] ZeroSSL EAB 自動取得方式（email / apiKey）の切替に応じて入力欄を更新します。
 * @param {boolean} [clearFeedback=true] - 既存の通知メッセージを消去する場合は true
 * @returns {void} なし
 */
function onZeroSslEabModeChanged(clearFeedback = true) {
  const apiMode = !!document.getElementById('acme-zssl-mode-apikey')?.checked;
  document.getElementById('acme-zssl-apikey-row')?.classList.toggle('hidden', !apiMode);
  if (clearFeedback) {
    showZeroSslEabFeedback('', false);
  }
}

/**
 * [showZeroSslEabFeedback] ZeroSSL EAB 自動取得パネル内のインライン結果・エラーメッセージを表示します。
 * @param {string} message - 表示メッセージ（空文字で非表示）
 * @param {boolean} isError - エラー表示時は true
 * @returns {void} なし
 */
function showZeroSslEabFeedback(message, isError) {
  const el = document.getElementById('acme-zssl-feedback');
  if (!el) return;
  if (!message) {
    el.classList.add('hidden');
    el.textContent = '';
    return;
  }
  el.classList.remove('hidden');
  el.style.border = isError ? '1px solid #ef4444' : '1px solid #22c55e';
  el.style.background = isError ? 'rgba(127,29,29,0.28)' : 'rgba(6,78,59,0.28)';
  el.style.color = isError ? '#fecaca' : '#86efac';
  el.textContent = message;
}

/**
 * [fetchZeroSslEab] 管理 API (POST /api/v1/certificates/zerossl/eab) を呼び出して EAB KID / HMAC Key を自動取得します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function fetchZeroSslEab() {
  const isApiKeyMode = !!document.getElementById('acme-zssl-mode-apikey')?.checked;
  const mode = isApiKeyMode ? 'apiKey' : 'email';
  const email = v('acme-email').trim();
  const apiKey = v('acme-zssl-apikey').trim();

  if (mode === 'email') {
    if (!email || !email.includes('@') || !email.includes('.')) {
      showZeroSslEabFeedback('Step 1 右側の「連絡先メールアドレス」欄へ有効なメールアドレスを入力してから実行してください。', true);
      return;
    }
  } else if (!apiKey) {
    showZeroSslEabFeedback('ZeroSSL API キーを入力してから実行してください。', true);
    return;
  }

  const btn = document.getElementById('btn-acme-zssl-fetch');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '取得中...';
  }
  showZeroSslEabFeedback('ZeroSSL から EAB 認証情報を取得しています...', false);

  try {
    const r = await api('/api/v1/certificates/zerossl/eab', 'POST', {
      mode,
      email: mode === 'email' ? email : null,
      apiKey: mode === 'apiKey' ? apiKey : null
    });
    if (!r.ok || !r.data) {
      const errMsg = extractApiError(r) || 'EAB の自動取得に失敗しました。';
      showZeroSslEabFeedback(`${errMsg} 下部の「ZeroSSL 管理画面から手動で EAB を取得する手順」もご確認ください。`, true);
      return;
    }
    const kidEl = document.getElementById('acme-eab-kid');
    const hmacEl = document.getElementById('acme-eab-hmac');
    if (kidEl) kidEl.value = r.data.eabKid || '';
    if (hmacEl) hmacEl.value = r.data.eabHmacKey || '';
    savedReusableZeroSslEab = { eabKid: r.data.eabKid || '', eabHmacKey: r.data.eabHmacKey || '' };
    updateReusableZeroSslButton();
    showZeroSslEabFeedback('ZeroSSL EAB 認証情報を自動取得し、上の EAB KID / HMAC Key 欄へセットしました。', false);
    await saveAcmeWizardDraftNow();
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.textContent = 'EAB を自動取得';
    }
  }
}

/**
 * [showAcmeWizardError] ウィザード内インラインバリデーションエラーを表示または非表示にします。
 * @param {string[]} errors - エラーメッセージ一覧
 * @returns {void} なし
 */
function showAcmeWizardError(errors) {
  const box = document.getElementById('acme-wiz-error');
  if (!box) return;
  if (!errors || errors.length === 0) {
    box.classList.add('hidden');
    box.innerHTML = '';
    return;
  }
  box.innerHTML = errors.map(e => `<div>• ${esc(e)}</div>`).join('');
  box.classList.remove('hidden');
}

/**
 * [parseAcmeDomainsList] カンマまたは空白区切りのドメイン入力を正規化配列へ変換します。
 * @returns {string[]} 重複除去・小文字化済みのドメイン配列
 */
function parseAcmeDomainsList() {
  const raw = v('acme-domains').split(/[,\s;]+/).map(s => s.trim().toLowerCase()).filter(Boolean);
  return Array.from(new Set(raw));
}

/**
 * [isValidAcmeDomainPattern] ドメインまたはワイルドカード（*.example.com）の書式を簡易検証します。
 * @param {string} domain - ドメイン文字列
 * @returns {boolean} 妥当であれば true
 */
function isValidAcmeDomainPattern(domain) {
  if (!domain || domain.length > 253) return false;
  let target = domain.trim().replace(/\.+$/, '');
  if (target.startsWith('*.')) {
    target = target.slice(2);
  } else if (target.includes('*')) {
    return false;
  }
  if (!target.includes('.')) return false;
  return /^[a-z0-9\u0080-\uffff](?:[a-z0-9-\u0080-\uffff]{0,61}[a-z0-9\u0080-\uffff])?(?:\.[a-z0-9\u0080-\uffff](?:[a-z0-9-\u0080-\uffff]{0,61}[a-z0-9\u0080-\uffff])?)+$/i.test(target);
}

/**
 * [validateAcmeWizardStep] 指定ステップの入力内容を検証してエラー一覧を返します。
 * @param {number} step - 検証対象ステップ番号（1〜3）
 * @returns {string[]} エラーメッセージ配列（正常時は空配列）
 */
function validateAcmeWizardStep(step) {
  const errors = [];
  const domains = parseAcmeDomainsList();
  if (step === 1) {
    const provider = v('acme-provider');
    if (provider === 'Custom') {
      const url = v('acme-custom-url').trim();
      if (!/^https:\/\/\S+/i.test(url)) {
        errors.push('カスタム CA を選択した場合は https:// から始まる有効な ACME Directory URL を入力してください。');
      }
    }
    if (provider === 'ZeroSSL') {
      if (!v('acme-eab-kid').trim() || !v('acme-eab-hmac').trim()) {
        errors.push('ZeroSSL を利用する場合は EAB KID および EAB HMAC Key の両方が必須です。');
      }
    }
    const email = v('acme-email').trim();
    if (!email || !email.includes('@') || !email.includes('.')) {
      errors.push('有効な連絡先メールアドレスを入力してください。');
    }
    if (domains.length === 0) {
      errors.push('証明書を取得するドメイン名を 1 つ以上入力してください。');
    } else {
      domains.forEach(d => {
        if (!isValidAcmeDomainPattern(d)) {
          errors.push(`不正なドメイン形式が含まれています: ${d}`);
        }
      });
    }
  } else if (step === 2) {
    const ct = v('acme-challenge-type');
    if (!['Http01BuiltIn', 'Http01Webroot', 'Dns01Manual', 'ExternalHook'].includes(ct)) {
      errors.push('認証(チャレンジ)方式を選択してください。');
    } else if (ct === 'Http01BuiltIn' || ct === 'Http01Webroot') {
      const wildcards = domains.filter(d => d.startsWith('*.'));
      if (wildcards.length > 0) {
        errors.push(`ワイルドカードドメイン (${wildcards.join(', ')}) は HTTP-01 では取得できません。DNS-01 手動または外部フックスクリプトを選択してください。`);
      }
    }
  } else if (step === 3) {
    const ct = v('acme-challenge-type');
    if (ct === 'Http01BuiltIn') {
      const port = Number(v('acme-http-port'));
      if (!Number.isInteger(port) || port < 1 || port > 65535) {
        errors.push('HTTP-01 内蔵待受ポートは 1 〜 65535 の整数で指定してください。');
      }
    } else if (ct === 'Http01Webroot') {
      const proxyOnly = !!document.getElementById('acme-reverse-proxy-only')?.checked;
      if (!proxyOnly && !v('acme-webroot-path').trim()) {
        errors.push('HTTP-01(Webroot / 共有フォルダ)では Webroot パスを指定するか、リバースプロキシ専用モードを有効にしてください。');
      }
    } else if (ct === 'ExternalHook') {
      const createPath = v('acme-hook-create').trim();
      if (!createPath) {
        errors.push('外部フックスクリプトの認証開始フック (create) パスを入力してください。モード B の「配置先パスをフック設定へ自動セット」も利用できます。');
      }
      const hookCt = v('acme-hook-ctype');
      if (hookCt === 'http-01' && domains.some(d => d.startsWith('*.'))) {
        errors.push('ワイルドカードドメインを含む場合、外部フックのチャレンジ種別は dns-01 を選択してください。');
      }
    }
  }
  return errors;
}

/**
 * [setAcmeWizardStep] ウィザードの表示ステップ・インジケーター・前後ボタン状態を更新します。
 * @param {number} step - 表示するステップ番号（1〜4）
 * @returns {void} なし
 */
function setAcmeWizardStep(step) {
  acmeWizardStep = Math.max(1, Math.min(4, step));
  showAcmeWizardError([]);
  for (let i = 1; i <= 4; i++) {
    document.getElementById(`acme-wiz-step-${i}`)?.classList.toggle('hidden', i !== acmeWizardStep);
    const pill = document.getElementById(`acme-step-pill-${i}`);
    if (pill) {
      pill.classList.toggle('active', i === acmeWizardStep);
      pill.classList.toggle('done', i < acmeWizardStep);
    }
  }
  onAcmeProviderOrChallengeChanged();
  if (acmeWizardStep === 4) {
    renderAcmeWizardSummary();
  }
  document.getElementById('btn-acme-wiz-prev')?.classList.toggle('hidden', acmeWizardStep === 1);
  document.getElementById('btn-acme-wiz-next')?.classList.toggle('hidden', acmeWizardStep === 4);
  document.getElementById('btn-acme-wiz-abort')?.classList.toggle('hidden', acmeWizardStep <= 1);
  const label = document.getElementById('acme-wiz-step-label');
  if (label) label.textContent = `ステップ ${acmeWizardStep} / 4`;
}

/**
 * [acmeWizardPrev] ウィザードを前のステップへ戻します。
 * @returns {void} なし
 */
function acmeWizardPrev() {
  if (acmeWizardStep > 1) {
    setAcmeWizardStep(acmeWizardStep - 1);
    void saveAcmeWizardDraftNow();
  }
}

/**
 * [acmeWizardNext] 現在ステップの検証を通過した場合に次ステップへ進みます。
 * @returns {void} なし
 */
function acmeWizardNext() {
  const errors = validateAcmeWizardStep(acmeWizardStep);
  if (errors.length > 0) {
    showAcmeWizardError(errors);
    return;
  }
  if (acmeWizardStep < 4) {
    setAcmeWizardStep(acmeWizardStep + 1);
    void saveAcmeWizardDraftNow();
  }
}

/**
 * [jumpAcmeWizardStep] 既に通過済みの前ステップへインジケータークリックで直接戻ります。
 * @param {number} targetStep - 移動先ステップ番号
 * @returns {void} なし
 */
function jumpAcmeWizardStep(targetStep) {
  if (targetStep < acmeWizardStep) {
    setAcmeWizardStep(targetStep);
    void saveAcmeWizardDraftNow();
  }
}

/**
 * [renderAcmeWizardSummary] Step 4 の設定内容確認サマリーテーブルを描画します。
 * @returns {void} なし
 */
function renderAcmeWizardSummary() {
  const tbody = document.getElementById('acme-wiz-summary-body');
  if (!tbody) return;
  const providerMap = {
    LetsEncrypt: "Let's Encrypt(本番: acme-v02)",
    LetsEncryptStaging: "Let's Encrypt(ステージング)",
    ZeroSSL: 'ZeroSSL(DV90 + EAB)',
    Custom: `カスタム (${v('acme-custom-url').trim()})`
  };
  const challengeMap = {
    Http01BuiltIn: `HTTP-01(内蔵待受 / ポート ${v('acme-http-port') || 80})`,
    Http01Webroot: document.getElementById('acme-reverse-proxy-only')?.checked
      ? 'HTTP-01(リバースプロキシ専用モード)'
      : `HTTP-01(Webroot: ${v('acme-webroot-path').trim() || '-'})`,
    Dns01Manual: 'DNS-01(手動 TXT レコード登録・2 ステップ)',
    ExternalHook: `外部フックスクリプト (${v('acme-hook-ctype')}: ${v('acme-hook-create').trim() || '-'})`
  };
  const rows = [
    ['CA プロバイダ', providerMap[v('acme-provider')] || v('acme-provider')],
    ['証明書表示名', v('acme-name').trim() || '(自動命名)'],
    ['適用用途', v('acme-usage')],
    ['連絡先メール', v('acme-email').trim()],
    ['対象ドメイン', parseAcmeDomainsList().join(', ')],
    ['認証方式・設定', challengeMap[v('acme-challenge-type')] || v('acme-challenge-type')]
  ];
  if (v('acme-challenge-type') === 'ExternalHook' && v('acme-hook-cleanup').trim()) {
    rows.push(['クリーンアップフック', v('acme-hook-cleanup').trim()]);
  }
  tbody.innerHTML = rows.map(([k, val]) =>
    `<tr><th style="width:180px;">${esc(k)}</th><td data-label="${esc(k)}"><code>${esc(val)}</code></td></tr>`
  ).join('');
  updateAcmeStep4ManagementNotice();
}

/**
 * [submitAcmeOrder] ACME v2 証明書取得オーダーを実行し、結果に応じて適用・更新または DNS-01 待機表示を行います。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function submitAcmeOrder() {
  for (const s of [1, 2, 3]) {
    const errs = validateAcmeWizardStep(s);
    if (errs.length > 0) {
      setAcmeWizardStep(s);
      showAcmeWizardError(errs);
      return;
    }
  }
  const btn = document.getElementById('btn-acme-submit');
  const domains = parseAcmeDomainsList();
  const challengeType = v('acme-challenge-type');
  const payload = {
    name: v('acme-name').trim() || null,
    usage: v('acme-usage'),
    acmeProvider: v('acme-provider'),
    customDirectoryUrl: v('acme-custom-url').trim() || null,
    email: v('acme-email').trim(),
    domains,
    challengeType,
    eabKid: v('acme-eab-kid').trim() || null,
    eabHmacKey: v('acme-eab-hmac').trim() || null,
    autoRenewEnabled: challengeType !== 'Dns01Manual' && !!document.getElementById('acme-auto-renew')?.checked,
    renewBeforeDays: Number(v('acme-renew-days') || 30),
    applyImmediately: !!document.getElementById('acme-apply-now')?.checked,
    challengeConfig: {
      httpPort: Number(v('acme-http-port') || 80),
      webrootPath: v('acme-webroot-path').trim() || null,
      useReverseProxyOnly: !!document.getElementById('acme-reverse-proxy-only')?.checked,
      createScriptPath: v('acme-hook-create').trim() || null,
      cleanupScriptPath: v('acme-hook-cleanup').trim() || null,
      hookArguments: v('acme-hook-args').trim() || null,
      hookChallengeType: v('acme-hook-ctype') || 'dns-01'
    }
  };

  const affectsMgmt = isManagementUsage(payload.usage) && payload.applyImmediately;
  pendingAcmeJobAppliesManagementTls = affectsMgmt;

  if (btn) btn.disabled = true;
  clearCertErrorDetails();
  showCertFeedback('ACME 検証ジョブを開始しています...', false);
  try {
    const r = await api('/api/v1/certificates/acme/order', 'POST', payload, {
      timeoutMs: 60000,
      suppressDisconnectOnTimeout: true
    });
    if (!r.ok) {
      if (affectsMgmt && (r.tlsChanged || r.networkError)) {
        pendingAcmeJobAppliesManagementTls = false;
        showManagementTlsReloadNotice();
        showCertFeedback('管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。', false);
        return;
      }
      pendingAcmeJobAppliesManagementTls = false;
      showCertFeedback(extractApiError(r), true);
      renderCertErrorDetails(r.data);
      return;
    }
    if (r.status === 202 || r.data?.hasProgress) {
      renderAcmeProgressPanel(r.data);
      showCertFeedback(r.data?.summaryMessage || 'バックグラウンドで ACME 検証を実行中です...', false);
      return;
    }
    clearCertErrorDetails();
    showCertFeedback(r.data?.message || 'ACME 処理が完了しました。', false);
    if (r.data?.pendingDnsChallenges && r.data.pendingDnsChallenges.length > 0) {
      pendingAcmeJobAppliesManagementTls = false;
      renderPendingDnsPanel(r.data.certificate.id, r.data.pendingDnsChallenges);
      await saveAcmeWizardDraftNow();
    } else {
      pendingAcmeJobAppliesManagementTls = false;
      renderPendingDnsPanel(null, []);
      resetAcmeWizardToInitialState();
      if (affectsMgmt) {
        showManagementTlsReloadNotice();
      }
    }
    await loadCerts({ skipDraftLoad: true, preserveManagementReloadBanner: affectsMgmt && !(r.data?.pendingDnsChallenges && r.data.pendingDnsChallenges.length > 0) });
  } catch (err) {
    pendingAcmeJobAppliesManagementTls = false;
    showCertFeedback(err?.message || 'ACME 証明書取得処理で予期しないエラーが発生しました。', true);
  } finally {
    if (btn) btn.disabled = false;
  }
}

/**
 * [recheckActivePendingDns] 待機パネル上の DNS-01 証明書に対して CA 側の認証状況再確認を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function recheckActivePendingDns() {
  if (!activePendingDnsCertId) return;
  await recheckAcmeCertificate(activePendingDnsCertId);
}

/**
 * [recheckAcmeCertificate] 指定された待機中証明書に対して POST /api/v1/certificates/{id}/acme/recheck を実行し、対象証明書のラジオボタンを選択して進捗パネルを表示します。
 * @param {string} certId - 対象証明書 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function recheckAcmeCertificate(certId) {
  if (!certId) return;
  const completeBtn = document.getElementById('btn-acme-complete-dns');
  const recheckBtn = document.getElementById('btn-acme-recheck-dns');
  const verifyingBox = document.getElementById('acme-dns-verifying-box');
  if (completeBtn) completeBtn.disabled = true;
  if (recheckBtn) recheckBtn.disabled = true;
  if (verifyingBox) verifyingBox.classList.remove('hidden');

  selectedProgressCertId = certId;
  syncCertProgressRadioChecks();
  clearCertErrorDetails();
  showCertFeedback('CA 側の認証状況を再確認しています...', false);

  const applyImmediately = !!document.getElementById('acme-apply-now')?.checked;
  const targetCert = (cachedCertOverview?.items || []).find(c => String(c.id).toLowerCase() === String(certId).toLowerCase());
  const affectsMgmt = applyImmediately && isManagementUsage(targetCert?.usage || v('acme-usage'));
  pendingAcmeJobAppliesManagementTls = affectsMgmt;
  let isRunningAsync = false;
  try {
    const r = await api(`/api/v1/certificates/${certId}/acme/recheck`, 'POST', {
      applyImmediately
    }, {
      timeoutMs: 60000,
      suppressDisconnectOnTimeout: true
    });
    if (!r.ok) {
      if (affectsMgmt && (r.tlsChanged || r.networkError)) {
        pendingAcmeJobAppliesManagementTls = false;
        showManagementTlsReloadNotice();
        showCertFeedback('管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。', false);
        return;
      }
      pendingAcmeJobAppliesManagementTls = false;
      showCertFeedback(extractApiError(r) || '認証状況の再確認に失敗しました。', true);
      renderCertErrorDetails(r.data);
      return;
    }
    if (r.status === 202 || r.data?.hasProgress) {
      selectedProgressCertId = r.data?.certificateId || certId;
      syncCertProgressRadioChecks();
      renderAcmeProgressPanel(r.data);
      isRunningAsync = r.data?.status === 'Running';
      showCertFeedback(r.data?.summaryMessage || 'CA 側の認証状況を再確認しています...', false);
      return;
    }
    pendingAcmeJobAppliesManagementTls = false;
    clearCertErrorDetails();
    renderPendingDnsPanel(null, []);
    resetAcmeWizardToInitialState();
    showCertFeedback(r.data?.message || '認証状況を再確認し、証明書の発行を完了しました。', false);
    if (affectsMgmt) {
      showManagementTlsReloadNotice();
    }
    await loadCerts({ skipDraftLoad: true, preserveManagementReloadBanner: affectsMgmt });
  } catch (err) {
    pendingAcmeJobAppliesManagementTls = false;
    showCertFeedback(err?.message || '状況の再確認中にエラーが発生しました。', true);
  } finally {
    if (!isRunningAsync) {
      if (completeBtn) completeBtn.disabled = false;
      if (recheckBtn) recheckBtn.disabled = false;
      if (verifyingBox) verifyingBox.classList.add('hidden');
    }
  }
}

/**
 * [completeActivePendingDns] 待機パネル上の DNS-01 証明書に対して検証・発行完了を実行します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function completeActivePendingDns() {
  if (!activePendingDnsCertId) return;
  await completeAcmeDns01(activePendingDnsCertId);
}

/**
 * [completeAcmeDns01] 指定された DNS-01 待機中証明書の検証・発行完了（ステップ 2）API を呼び出します。
 * @param {string} certId - 証明書 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 202 Accepted 応答時はバックグラウンド進捗パネルとライブポーリングを開始し、失敗時も待機状態を保持します。
 */
async function completeAcmeDns01(certId) {
  const btn = document.getElementById('btn-acme-complete-dns');
  const recheckBtn = document.getElementById('btn-acme-recheck-dns');
  const verifyingBox = document.getElementById('acme-dns-verifying-box');
  if (btn) btn.disabled = true;
  if (recheckBtn) recheckBtn.disabled = true;
  if (verifyingBox) verifyingBox.classList.remove('hidden');
  selectedProgressCertId = certId;
  syncCertProgressRadioChecks();
  clearCertErrorDetails();
  showCertFeedback('DNS-01 バックグラウンド検証を開始しています...', false);
  const applyImmediately = !!document.getElementById('acme-apply-now')?.checked;
  const targetCert = (cachedCertOverview?.items || []).find(c => String(c.id).toLowerCase() === String(certId).toLowerCase());
  const affectsMgmt = applyImmediately && isManagementUsage(targetCert?.usage || v('acme-usage'));
  pendingAcmeJobAppliesManagementTls = affectsMgmt;
  let isRunningAsync = false;
  try {
    const r = await api(`/api/v1/certificates/${certId}/acme/complete`, 'POST', {
      applyImmediately
    }, {
      timeoutMs: 60000,
      suppressDisconnectOnTimeout: true
    });
    if (!r.ok) {
      if (affectsMgmt && (r.tlsChanged || r.networkError)) {
        pendingAcmeJobAppliesManagementTls = false;
        showManagementTlsReloadNotice();
        showCertFeedback('管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。', false);
        return;
      }
      pendingAcmeJobAppliesManagementTls = false;
      showCertFeedback(extractApiError(r) || 'ACME サーバーによる DNS-01 検証の開始に失敗しました。', true);
      renderCertErrorDetails(r.data);
      return;
    }
    if (r.status === 202 || r.data?.hasProgress) {
      selectedProgressCertId = r.data?.certificateId || certId;
      syncCertProgressRadioChecks();
      renderAcmeProgressPanel(r.data);
      isRunningAsync = r.data?.status === 'Running';
      showCertFeedback(r.data?.summaryMessage || 'DNS 反映と ACME 検証をバックグラウンドで実行中...', false);
      return;
    }
    pendingAcmeJobAppliesManagementTls = false;
    clearCertErrorDetails();
    renderPendingDnsPanel(null, []);
    resetAcmeWizardToInitialState();
    showCertFeedback(r.data?.message || 'DNS-01 証明書の発行が完了しました。', false);
    if (affectsMgmt) {
      showManagementTlsReloadNotice();
    }
    await loadCerts({ skipDraftLoad: true, preserveManagementReloadBanner: affectsMgmt });
  } catch (err) {
    pendingAcmeJobAppliesManagementTls = false;
    showCertFeedback(err?.message || 'DNS-01 検証完了処理中にエラーが発生しました。', true);
  } finally {
    if (!isRunningAsync) {
      if (btn) btn.disabled = false;
      if (recheckBtn) recheckBtn.disabled = false;
      if (verifyingBox) verifyingBox.classList.add('hidden');
    }
  }
}
