/**
 * @file vfs.js
 * @description VFS マウント管理・S3 互換ストレージ設定・マウント追加ウィザード・サーバーフォルダブラウザ
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-30
 */

let cachedMounts = [];
let cachedStorageProviders = [{ providerType: 'Local', displayName: 'ローカルディスク', description: '', supportsMultiplePaths: true }];
let selectedMountId = null;
let mwizStep = 1;
let vfsDetailHasExistingS3Secret = false;

/**
 * [readMask4] 4 つの権限チェックボックス（Read/Write/Delete/List）から VFS 権限ビットマスク値を算出します。
 * @param {string} rId - Read チェックボックスの要素 ID
 * @param {string} wId - Write チェックボックスの要素 ID
 * @param {string} dId - Delete チェックボックスの要素 ID
 * @param {string} lId - List チェックボックスの要素 ID
 * @returns {number} 合成された権限ビットマスク値
 * @note Write（bit 4）が有効な場合は Rename（16）と CreateDir（32）のビットも自動的に付与します
 */
function readMask4(rId, wId, dId, lId) {
  let m = 0;
  if (document.getElementById(rId).checked) m |= 1;
  if (document.getElementById(lId).checked) m |= 2;
  if (document.getElementById(wId).checked) m |= 4;
  if (document.getElementById(dId).checked) m |= 8;
  if ((m & 4) !== 0) m |= 16 | 32; // Write implies Rename/CreateDir in basic mode
  return m;
}
/**
 * [writeMask4] VFS 権限ビットマスク値を 4 つの権限チェックボックス（Read/Write/Delete/List）へ反映します。
 * @param {number} mask - 権限ビットマスク値
 * @param {string} rId - Read チェックボックスの要素 ID
 * @param {string} wId - Write チェックボックスの要素 ID
 * @param {string} dId - Delete チェックボックスの要素 ID
 * @param {string} lId - List チェックボックスの要素 ID
 * @returns {void} なし
 * @note 指定 ID の全チェックボックス要素が存在することを前提とします
 */
function writeMask4(mask, rId, wId, dId, lId) {
  document.getElementById(rId).checked = (mask & 1) !== 0;
  document.getElementById(lId).checked = (mask & 2) !== 0;
  document.getElementById(wId).checked = (mask & 4) !== 0;
  document.getElementById(dId).checked = (mask & 8) !== 0;
}
/**
 * [populateOwnerSelects] 所有ユーザーおよび所有グループの select 要素へ選択肢を設定します。
 * @param {string} uId - 所有ユーザー用 select 要素の ID
 * @param {string} gId - 所有グループ用 select 要素の ID
 * @param {string} selectedU - 初期選択するユーザー ID
 * @param {string} selectedG - 初期選択するグループ ID
 * @returns {void} なし
 * @note cachedUsers と cachedGroups の内容を基に選択肢を構築します
 */
function populateOwnerSelects(uId, gId, selectedU, selectedG) {
  document.getElementById(uId).innerHTML = ['<option value="">- (未指定) -</option>', ...cachedUsers.map(u => `<option value="${esc(u.id)}" ${u.id === selectedU ? 'selected' : ''}>${esc(u.username)}</option>`)].join('');
  document.getElementById(gId).innerHTML = ['<option value="">- (未指定) -</option>', ...cachedGroups.map(g => `<option value="${esc(g.id)}" ${g.id === selectedG ? 'selected' : ''}>${esc(g.name)}</option>`)].join('');
}
/**
 * [isStorageProviderRegistered] 指定されたプロバイダ種別が現在のサーバー上で利用可能かどうかを判定します。
 * @param {string} providerType - 判定対象のプロバイダ種別
 * @returns {boolean} 利用可能であれば true
 */
function isStorageProviderRegistered(providerType) {
  const target = String(providerType || 'Local').trim().toLowerCase();
  return cachedStorageProviders.some(p => String(p.providerType || '').toLowerCase() === target);
}

/**
 * [populateStorageProviderSelects] マウント詳細および追加ウィザードのストレージプロバイダ選択肢を更新します。
 * @param {string} [detailSelected] - 詳細フォームで選択維持したいプロバイダ種別
 * @returns {void} なし
 */
function populateStorageProviderSelects(detailSelected) {
  const detailSel = document.getElementById('vfs-provider-type');
  const wizSel = document.getElementById('mwiz-provider-type');
  const providers = Array.isArray(cachedStorageProviders) && cachedStorageProviders.length > 0
    ? cachedStorageProviders
    : [{ providerType: 'Local', displayName: 'ローカルディスク' }];

  if (detailSel) {
    const currentDetail = String(detailSelected || detailSel.value || 'Local').trim() || 'Local';
    const options = providers.map(p => ({
      value: p.providerType,
      label: p.displayName ? `${p.providerType} - ${p.displayName}` : p.providerType
    }));
    if (!options.some(o => o.value.toLowerCase() === currentDetail.toLowerCase())) {
      options.push({ value: currentDetail, label: `${currentDetail} (モジュール無効)` });
    }
    detailSel.innerHTML = options.map(o => `<option value="${esc(o.value)}">${esc(o.label)}</option>`).join('');
    const matched = options.find(o => o.value.toLowerCase() === currentDetail.toLowerCase());
    detailSel.value = matched ? matched.value : 'Local';
  }

  if (wizSel) {
    const prevWiz = wizSel.value || 'Local';
    wizSel.innerHTML = providers.map(p => {
      const label = p.displayName ? `${p.providerType} - ${p.displayName}` : p.providerType;
      return `<option value="${esc(p.providerType)}">${esc(label)}</option>`;
    }).join('');
    const matchedWiz = providers.find(p => String(p.providerType || '').toLowerCase() === prevWiz.toLowerCase());
    wizSel.value = matchedWiz ? matchedWiz.providerType : providers[0].providerType;
    const s3Hint = document.getElementById('mwiz-s3-hint');
    if (s3Hint) {
      s3Hint.classList.toggle('hidden', isStorageProviderRegistered('S3'));
    }
  }
}

/**
 * [parseS3MountConfigJson] S3 マウント設定 JSON 文字列を大文字・小文字非区別で安全にオブジェクトへ解析します。
 * @param {string} raw - RootPathOrConfig の JSON 文字列
 * @returns {{ bucket: string, prefix: string, endpoint: string, region: string, accessKeyId: string, secretAccessKey: string, forcePathStyle: string }} フィールド辞書
 */
function parseS3MountConfigJson(raw) {
  const result = {
    bucket: '',
    prefix: '',
    endpoint: '',
    region: '',
    accessKeyId: '',
    secretAccessKey: '',
    forcePathStyle: ''
  };
  if (!raw || typeof raw !== 'string') return result;
  try {
    const parsed = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return result;
    const getCI = (key) => {
      const matchedKey = Object.keys(parsed).find(k => k.toLowerCase() === key.toLowerCase());
      return matchedKey ? parsed[matchedKey] : undefined;
    };
    result.bucket = String(getCI('Bucket') ?? '');
    result.prefix = String(getCI('Prefix') ?? '');
    result.endpoint = String(getCI('Endpoint') ?? '');
    result.region = String(getCI('Region') ?? '');
    result.accessKeyId = String(getCI('AccessKeyId') ?? '');
    result.secretAccessKey = String(getCI('SecretAccessKey') ?? '');
    const fps = getCI('ForcePathStyle');
    if (fps === true || String(fps).toLowerCase() === 'true') result.forcePathStyle = 'true';
    else if (fps === false || String(fps).toLowerCase() === 'false') result.forcePathStyle = 'false';
  } catch (_) {
    // Return defaults if config JSON cannot be parsed
  }
  return result;
}

/**
 * [resolveSecretSubmissionValue] クリア指定・新規入力値・既存マスク有無から送信用シークレット値を解決します。
 * @param {boolean} clearChecked - クリアチェックボックスが有効か
 * @param {string} inputValue - 入力欄の文字列
 * @param {boolean} hadExisting - 既存保存値がマスク済み('********')で存在するか
 * @returns {string} 送信用シークレット値('' | 新規値 | '********')
 */
function resolveSecretSubmissionValue(clearChecked, inputValue, hadExisting) {
  if (clearChecked) return '';
  if (inputValue && inputValue.length > 0) return inputValue;
  return hadExisting ? '********' : '';
}

/**
 * [buildS3MountConfigJson] フォーム各フィールド値からバックエンド互換の S3MountConfig JSON 文字列を構築します。
 * @param {object} fields - 各入力値とシークレット制御情報
 * @returns {string} JSON 文字列
 */
function buildS3MountConfigJson(fields) {
  const secretVal = resolveSecretSubmissionValue(
    Boolean(fields.clearSecret),
    fields.secretInputValue || '',
    Boolean(fields.hasExistingSecret));

  const payload = {
    Bucket: String(fields.bucket || '').trim(),
    Prefix: String(fields.prefix || '').trim(),
    Endpoint: String(fields.endpoint || '').trim(),
    Region: String(fields.region || '').trim(),
    AccessKeyId: String(fields.accessKeyId || '').trim(),
    SecretAccessKey: secretVal
  };
  if (fields.forcePathStyle === 'true') payload.ForcePathStyle = true;
  else if (fields.forcePathStyle === 'false') payload.ForcePathStyle = false;
  else payload.ForcePathStyle = null;
  return JSON.stringify(payload);
}

/**
 * [onVfsProviderTypeChange] 詳細フォームのプロバイダ選択切替時に Local / S3 パネル表示を切り替えます。
 * @returns {void} なし
 */
function onVfsProviderTypeChange() {
  const pType = String(document.getElementById('vfs-provider-type')?.value || 'Local');
  const isS3 = pType.toLowerCase() === 's3';
  document.getElementById('vfs-local-config-panel')?.classList.toggle('hidden', isS3);
  document.getElementById('vfs-s3-config-panel')?.classList.toggle('hidden', !isS3);
  const warnEl = document.getElementById('vfs-s3-disabled-warn');
  if (warnEl) {
    warnEl.classList.toggle('hidden', !(isS3 && !isStorageProviderRegistered('S3')));
  }
}

/**
 * [onVfsS3ClearSecretChange] S3 詳細フォームの「シークレットをクリア」チェック変更時に入力欄を制御します。
 * @returns {void} なし
 */
function onVfsS3ClearSecretChange() {
  const chk = document.getElementById('vfs-s3-secret-clear');
  const inp = document.getElementById('vfs-s3-secret-key');
  if (!inp) return;
  const clearing = !!chk?.checked;
  inp.disabled = clearing;
  if (clearing) inp.value = '';
}

/**
 * [onMwizProviderTypeChange] 追加ウィザードのストレージプロバイダ選択切替時に Step 1 の入力パネルを切り替えます。
 * @returns {void} なし
 */
function onMwizProviderTypeChange() {
  const pType = String(document.getElementById('mwiz-provider-type')?.value || 'Local');
  const isS3 = pType.toLowerCase() === 's3';
  document.getElementById('mwiz-local-panel')?.classList.toggle('hidden', isS3);
  document.getElementById('mwiz-s3-panel')?.classList.toggle('hidden', !isS3);
  const s3Hint = document.getElementById('mwiz-s3-hint');
  if (s3Hint) {
    s3Hint.classList.toggle('hidden', isStorageProviderRegistered('S3'));
  }
}

/**
 * [loadMounts] マウント・ストレージプロバイダ・ユーザー・グループ一覧を並列取得し、仮想パス一覧と詳細フォームを更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note マウントが存在する場合は先頭または選択中マウントを自動的に選択状態にします
 */
async function loadMounts() {
  const [mRes, uRes, gRes, pRes] = await Promise.all([
    api('/api/v1/mounts'),
    api('/api/v1/users'),
    api('/api/v1/groups'),
    api('/api/v1/storage/providers')
  ]);
  if (uRes.ok && Array.isArray(uRes.data)) cachedUsers = uRes.data;
  if (gRes.ok && Array.isArray(gRes.data)) cachedGroups = gRes.data;
  if (mRes.ok && Array.isArray(mRes.data)) cachedMounts = mRes.data;
  if (pRes.ok && Array.isArray(pRes.data) && pRes.data.length > 0) cachedStorageProviders = pRes.data;
  populateStorageProviderSelects();
  if (!selectedMountId && cachedMounts.length > 0) selectedMountId = cachedMounts[0].id;
  if (selectedMountId && !cachedMounts.some(m => m.id === selectedMountId)) selectedMountId = cachedMounts[0]?.id || null;
  renderMountList();
  if (selectedMountId) selectMountRow(selectedMountId, false);
  else {
    populateOwnerSelects('vfs-owner-user', 'vfs-owner-group', '', '');
    onVfsProviderTypeChange();
  }
}
/**
 * [renderMountList] cachedMounts を基に VFS 画面左側の仮想パス一覧を描画します。
 * @returns {void} なし
 * @note vfs-mount-list 要素の存在を前提とし、選択中マウントとプロバイダ種別バッジを表示します
 */
function renderMountList() {
  document.getElementById('vfs-mount-list').innerHTML = cachedMounts.map(m => {
    const bg = m.id === selectedMountId ? 'background:rgba(56,189,248,0.25);' : '';
    const pType = String(m.providerType || 'Local');
    const isS3 = pType.toLowerCase() === 's3';
    const badgeStyle = isS3
      ? 'background:rgba(14,165,233,0.2);border:1px solid #38bdf8;color:#bae6fd;'
      : 'background:rgba(148,163,184,0.18);border:1px solid #64748b;color:#cbd5e1;';
    return `<div onclick="selectMountRow(${escJsAttr(m.id)})" style="padding:7px 10px;cursor:pointer;border-bottom:1px solid var(--border);display:flex;align-items:center;justify-content:space-between;gap:6px;${bg}"><strong>${esc(m.virtualPath)}</strong><span style="padding:1px 6px;border-radius:999px;font-size:11px;${badgeStyle}">${esc(pType)}</span></div>`;
  }).join('');
}
/**
 * [selectMountRow] 指定した ID の仮想パスマウントを選択し、右側の設定フォームへ各プロパティを反映します。
 * @param {string} id - 選択するマウントの ID
 * @param {boolean} [clearMessages=true] - 選択切り替え時にカード上部メッセージ領域をクリアするかどうか
 * @returns {void} なし
 * @note 選択した仮想パスを ACL 設定欄（acl-path）にも同期します
 */
function selectMountRow(id, clearMessages = true) {
  if (clearMessages) clearVfsDetailMessages();
  selectedMountId = id;
  renderMountList();
  const m = cachedMounts.find(x => x.id === id);
  if (!m) return;
  const pType = String(m.providerType || 'Local').trim() || 'Local';
  populateStorageProviderSelects(pType);

  if (pType.toLowerCase() === 's3') {
    const s3 = parseS3MountConfigJson(m.rootPathOrConfig || '');
    document.getElementById('vfs-phys-paths').value = '';
    document.getElementById('vfs-s3-bucket').value = s3.bucket;
    document.getElementById('vfs-s3-prefix').value = s3.prefix;
    document.getElementById('vfs-s3-endpoint').value = s3.endpoint;
    document.getElementById('vfs-s3-region').value = s3.region;
    document.getElementById('vfs-s3-access-key').value = s3.accessKeyId;
    vfsDetailHasExistingS3Secret = s3.secretAccessKey === '********';
    const secInp = document.getElementById('vfs-s3-secret-key');
    const secClear = document.getElementById('vfs-s3-secret-clear');
    const secClearWrap = document.getElementById('vfs-s3-secret-clear-wrap');
    const secBadge = document.getElementById('vfs-s3-secret-badge');
    if (secInp) {
      secInp.value = '';
      secInp.disabled = false;
      secInp.placeholder = vfsDetailHasExistingS3Secret
        ? '変更する場合のみ新しいシークレットを入力'
        : '空欄時は S3 モジュール既定値を使用';
    }
    if (secClear) secClear.checked = false;
    if (secBadge) secBadge.classList.toggle('hidden', !vfsDetailHasExistingS3Secret);
    if (secClearWrap) {
      secClearWrap.classList.toggle('hidden', !vfsDetailHasExistingS3Secret);
      secClearWrap.style.display = vfsDetailHasExistingS3Secret ? 'inline-flex' : '';
    }
    document.getElementById('vfs-s3-force-path-style').value = s3.forcePathStyle;
  } else {
    vfsDetailHasExistingS3Secret = false;
    document.getElementById('vfs-phys-paths').value = m.rootPathOrConfig || (m.physicalPaths || []).join(';');
  }

  onVfsProviderTypeChange();
  document.getElementById('vfs-vpath').value = m.virtualPath || '/';
  document.getElementById('vfs-ro').checked = !!m.isReadOnly;
  document.getElementById('vfs-enabled').checked = m.isEnabled !== false;
  populateOwnerSelects('vfs-owner-user', 'vfs-owner-group', m.ownerUserId || '', m.ownerGroupId || '');
  writeMask4(m.ownerPermissionsMask ?? 63, 'perm-o-read', 'perm-o-write', 'perm-o-del', 'perm-o-list');
  writeMask4(m.groupPermissionsMask ?? 0, 'perm-g-read', 'perm-g-write', 'perm-g-del', 'perm-g-list');
  writeMask4(m.otherPermissionsMask ?? 0, 'perm-x-read', 'perm-x-write', 'perm-x-del', 'perm-x-list');
  document.getElementById('vfs-quota-kb').value = m.diskQuotaKb || 0;
  document.getElementById('vfs-dl-kbps').value = m.downloadSpeedLimitKbps || 0;
  document.getElementById('vfs-ul-kbps').value = m.uploadSpeedLimitKbps || 0;
  document.getElementById('vfs-enforce-read').checked = !!m.enforceReadOnCwdAndList;
  document.getElementById('acl-path').value = m.virtualPath || '/';
}
let folderBrowserState = {
  targetInputId: '',
  feedbackElementId: '',
  currentPath: null,
  parentPath: null,
  selectedPath: null,
  entries: [],
  selectedIndex: -1,
  loading: false
};

/**
 * [normalizePathForCompare] 物理パス文字列を重複比較用の正規化キーへ変換します。
 * @param {string} pathStr - 比較対象のパス文字列
 * @returns {string} 重複判定用に正規化されたパス文字列
 * @note Windows パスは大小文字を区別せず末尾バックスラッシュ（ドライブルートを除く）を除去します
 */
function normalizePathForCompare(pathStr) {
  const trimmed = String(pathStr || '').trim();
  if (!trimmed) return '';
  const looksWindows = (/^[A-Za-z]:/.test(trimmed)) || trimmed.startsWith('\\\\') || trimmed.startsWith('//') || trimmed.includes('\\');
  if (looksWindows) {
    let unified = trimmed.replace(/\//g, '\\');
    if (unified.length === 2 && /^[A-Za-z]:$/.test(unified)) {
      unified += '\\';
    }
    if (unified.length === 3 && /^[A-Za-z]:\\$/.test(unified)) {
      return unified.toLowerCase();
    }
    if (unified.length > 3) {
      unified = unified.replace(/\\+$/, '');
      if (unified.length === 2 && /^[A-Za-z]:$/.test(unified)) {
        unified += '\\';
      }
    }
    return unified.toLowerCase();
  }
  return trimmed.length > 1 ? trimmed.replace(/\/+$/, '') : trimmed;
}

/**
 * [appendPhysicalPathValue] 既存のセミコロン区切り物理パス文字列へ新しいパスを正規化して連結し重複を防止します。
 * @param {string} existingValue - 既存の物理パス文字列
 * @param {string} pathToAdd - 追加する物理パス文字列
 * @returns {{ value: string, added: boolean, isDuplicate: boolean }} 連結結果と追加・重複フラグ
 * @note 前後の余分な空白や末尾セミコロン（例: "A; "）を正規化してから連結し、A;;B を防ぎます
 */
function appendPhysicalPathValue(existingValue, pathToAdd) {
  const segments = String(existingValue || '')
    .split(';')
    .map(s => s.trim())
    .filter(Boolean);
  const candidate = String(pathToAdd || '').trim();
  if (!candidate) {
    return { value: segments.join(';'), added: false, isDuplicate: false };
  }
  const candidateKey = normalizePathForCompare(candidate);
  const isDuplicate = segments.some(seg => normalizePathForCompare(seg) === candidateKey);
  if (isDuplicate) {
    return { value: segments.join(';'), added: false, isDuplicate: true };
  }
  segments.push(candidate);
  return { value: segments.join(';'), added: true, isDuplicate: false };
}

/**
 * [openFolderBrowser] 指定された物理パス入力欄向けにサーバー側フォルダ参照モーダルを開きます。
 * @param {string} targetInputId - 確定したパスを反映する入力要素 ID
 * @param {string} [feedbackElementId] - 追加・設定結果通知を表示する要素 ID
 * @param {{ replaceMode?: boolean, excludeSystemDirs?: boolean }} [options] - 単一置換モードおよび OS 重要システム領域除外オプション
 * @returns {Promise<void>} 初回ルートドライブ一覧取得完了時に解決する Promise
 * @note folder-browser-modal が DOM 上に存在することを前提とします
 */
async function openFolderBrowser(targetInputId, feedbackElementId, options = {}) {
  folderBrowserState = {
    targetInputId,
    feedbackElementId: feedbackElementId || '',
    replaceMode: Boolean(options.replaceMode),
    excludeSystemDirs: Boolean(options.excludeSystemDirs),
    currentPath: null,
    parentPath: null,
    selectedPath: null,
    entries: [],
    selectedIndex: -1,
    loading: false
  };
  document.getElementById('fb-error').classList.add('hidden');
  document.getElementById('fb-error').textContent = '';
  const directInput = document.getElementById('fb-direct-path-input');
  if (directInput) directInput.value = '';
  document.getElementById('folder-browser-modal').classList.remove('hidden');
  await browseServerFolder(null);
}

/**
 * [closeFolderBrowser] サーバー側フォルダ参照モーダルを閉じます。
 * @returns {void} なし
 * @note 選択中の変更は破棄され、対象入力欄は変更されません
 */
function closeFolderBrowser() {
  document.getElementById('folder-browser-modal').classList.add('hidden');
}

/**
 * [browseServerFolder] サーバー API GET /api/v1/system/filesystem/browse を呼び出し指定パスのフォルダ一覧を取得します。
 * @param {string|null} path - 参照対象パス（null または空文字でルートドライブ一覧）
 * @returns {Promise<void>} API 応答および描画完了時に解決する Promise
 * @note サブフォルダ以外は API 側で除外されます。権限エラーや存在しないパス時はエラー枠に表示します
 */
async function browseServerFolder(path) {
  if (folderBrowserState.loading) return;
  folderBrowserState.loading = true;
  const errEl = document.getElementById('fb-error');
  const listEl = document.getElementById('fb-list');
  errEl.classList.add('hidden');
  errEl.textContent = '';
  listEl.replaceChildren();
  const loadingDiv = document.createElement('div');
  loadingDiv.className = 'muted fb-loading-note';
  loadingDiv.textContent = '読み込み中...';
  listEl.appendChild(loadingDiv);

  try {
    const qsParams = new URLSearchParams();
    if (path) qsParams.set('path', path);
    if (folderBrowserState.excludeSystemDirs) qsParams.set('excludeSystemDirs', 'true');
    const qs = qsParams.toString() ? `?${qsParams.toString()}` : '';
    const r = await api(`/api/v1/system/filesystem/browse${qs}`);
    if (!r.ok) {
      errEl.textContent = extractApiError(r) || 'フォルダ一覧の取得に失敗しました。';
      errEl.classList.remove('hidden');
      renderFolderBrowserEntries();
      updateFolderBrowserFooter();
      return;
    }
    const data = r.data || {};
    folderBrowserState.currentPath = data.currentPath || null;
    folderBrowserState.parentPath = data.parentPath || null;
    folderBrowserState.entries = Array.isArray(data.entries) ? data.entries : [];
    folderBrowserState.selectedIndex = -1;
    folderBrowserState.selectedPath = folderBrowserState.currentPath || null;
    document.getElementById('fb-current-path').textContent = folderBrowserState.currentPath || 'サーバーのドライブ一覧';
    const directInput = document.getElementById('fb-direct-path-input');
    if (directInput) directInput.value = folderBrowserState.currentPath || '';
    document.getElementById('fb-btn-up').disabled = !folderBrowserState.currentPath;
    renderFolderBrowserBreadcrumbs(folderBrowserState.currentPath);
    renderFolderBrowserEntries();
    updateFolderBrowserFooter();
  } finally {
    folderBrowserState.loading = false;
  }
}

/**
 * [navigateFolderBrowserDirectPath] 直接入力欄のローカルパスまたは UNC パス（\\server\share\folder）へ移動します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 先頭のバックスラッシュ '\\' を損なわないよう trim() のみを行い API へ渡します。
 */
async function navigateFolderBrowserDirectPath() {
  const inputEl = document.getElementById('fb-direct-path-input');
  const raw = inputEl ? inputEl.value.trim() : '';
  await browseServerFolder(raw || null);
}

/**
 * [bindFolderBrowserDirectPathUi] フォルダブラウザーの直接パス移動ボタンと Enter キー操作を addEventListener で登録します。
 * @returns {void} なし
 */
function bindFolderBrowserDirectPathUi() {
  const goBtn = document.getElementById('fb-btn-go-path');
  if (goBtn && goBtn.dataset.fbBound !== '1') {
    goBtn.dataset.fbBound = '1';
    goBtn.addEventListener('click', () => void navigateFolderBrowserDirectPath());
  }
  const inputEl = document.getElementById('fb-direct-path-input');
  if (inputEl && inputEl.dataset.fbBound !== '1') {
    inputEl.dataset.fbBound = '1';
    inputEl.addEventListener('keydown', (ev) => {
      if (ev.key === 'Enter') {
        ev.preventDefault();
        void navigateFolderBrowserDirectPath();
      }
    });
  }
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', bindFolderBrowserDirectPathUi);
} else {
  bindFolderBrowserDirectPathUi();
}

/**
 * [navigateFolderBrowserUp] 1 つ上の親フォルダ（ドライブ直下の場合はドライブ一覧）へ移動します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note ルートドライブ一覧表示中は何もしません
 */
async function navigateFolderBrowserUp() {
  if (!folderBrowserState.currentPath) return;
  await browseServerFolder(folderBrowserState.parentPath || null);
}

/**
 * [refreshFolderBrowser] 現在表示中のフォルダ一覧を再読み込みします。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note folderBrowserState.currentPath を再取得します
 */
async function refreshFolderBrowser() {
  await browseServerFolder(folderBrowserState.currentPath || null);
}

/**
 * [renderFolderBrowserBreadcrumbs] 現在パスを階層ボタンのパンくずリストとして描画します。
 * @param {string|null} currentPath - 現在のフルパス
 * @returns {void} なし
 * @note Windows（C:\a\b / \\srv\share\a）および POSIX（/a/b）双方に対応します
 */
function renderFolderBrowserBreadcrumbs(currentPath) {
  const container = document.getElementById('fb-breadcrumbs');
  const crumbs = [{ label: 'ドライブ一覧', path: null }];
  if (currentPath) {
    if (/^[A-Za-z]:\\/.test(currentPath)) {
      const driveRoot = currentPath.slice(0, 3);
      crumbs.push({ label: driveRoot, path: driveRoot });
      const rest = currentPath.slice(3).split('\\').filter(Boolean);
      let acc = driveRoot;
      for (const seg of rest) {
        acc = acc.endsWith('\\') ? `${acc}${seg}` : `${acc}\\${seg}`;
        crumbs.push({ label: seg, path: acc });
      }
    } else if (currentPath.startsWith('\\\\')) {
      const parts = currentPath.slice(2).split('\\').filter(Boolean);
      let acc = parts.length >= 2 ? `\\\\${parts[0]}\\${parts[1]}` : currentPath;
      crumbs.push({ label: acc, path: acc });
      for (let i = 2; i < parts.length; i++) {
        acc = `${acc}\\${parts[i]}`;
        crumbs.push({ label: parts[i], path: acc });
      }
    } else {
      crumbs.push({ label: '/', path: '/' });
      const parts = currentPath.split('/').filter(Boolean);
      let acc = '';
      for (const seg of parts) {
        acc += `/${seg}`;
        crumbs.push({ label: seg, path: acc });
      }
    }
  }
  container.replaceChildren();
  crumbs.forEach((c, idx) => {
    if (idx > 0) {
      const sep = document.createElement('span');
      sep.className = 'muted';
      sep.textContent = '/';
      container.appendChild(sep);
    }
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'fb-crumb';
    btn.textContent = c.label;
    btn.addEventListener('click', () => void browseServerFolder(c.path));
    container.appendChild(btn);
  });
}

/**
 * [renderFolderBrowserEntries] 取得済みドライブ・登録済み SMB 共有・サブディレクトリ一覧を textContent のみで描画します。
 * @returns {void} なし
 * @note シングルクリックで選択状態更新、ダブルクリックまたは「開く」ボタンで下位階層へ移動します
 */
function renderFolderBrowserEntries() {
  const listEl = document.getElementById('fb-list');
  const entries = folderBrowserState.entries || [];
  listEl.replaceChildren();
  if (entries.length === 0) {
    const emptyMsg = folderBrowserState.currentPath
      ? 'サブフォルダがありません(現在のフォルダを追加する場合は「追加」を押してください)'
      : '利用可能なドライブが見つかりませんでした。';
    const emptyDiv = document.createElement('div');
    emptyDiv.className = 'muted fb-loading-note';
    emptyDiv.textContent = emptyMsg;
    listEl.appendChild(emptyDiv);
    return;
  }
  entries.forEach((e, idx) => {
    const row = document.createElement('div');
    row.className = idx === folderBrowserState.selectedIndex ? 'fb-row selected' : 'fb-row';
    row.addEventListener('click', () => selectFolderBrowserEntry(idx));
    row.addEventListener('dblclick', () => void openFolderBrowserEntry(idx));

    const left = document.createElement('div');
    left.className = 'fb-row-left';

    const kind = String(e.kind || '');
    const isNetworkShare = kind === 'NetworkShare';
    const isDrive = kind === 'Drive';
    const labelText = e.label || e.name || '';
    const isVirtualDrive = isNetworkShare && /^[A-Za-z]:\\/.test(String(e.fullPath || ''));
    const isNetworkDrive = isDrive && labelText.includes('\\\\');

    const badge = document.createElement('span');
    if (isVirtualDrive) {
      badge.className = 'fb-kind-badge fb-kind-vdrive';
      badge.textContent = '仮想ドライブ';
    } else if (isNetworkShare) {
      badge.className = 'fb-kind-badge fb-kind-smb';
      badge.textContent = 'SMB共有';
    } else if (isNetworkDrive) {
      badge.className = 'fb-kind-badge fb-kind-net';
      badge.textContent = 'ネットワーク';
    } else if (isDrive) {
      badge.className = 'fb-kind-badge fb-kind-drive';
      badge.textContent = 'ドライブ';
    } else {
      badge.className = 'fb-kind-badge fb-kind-dir';
      badge.textContent = 'フォルダ';
    }
    left.appendChild(badge);

    const nameEl = document.createElement('strong');
    nameEl.className = 'fb-row-name';
    nameEl.textContent = labelText;
    left.appendChild(nameEl);

    if (isDrive || isNetworkShare) {
      const subEl = document.createElement('span');
      subEl.className = 'muted fb-row-subpath';
      subEl.textContent = e.fullPath || '';
      left.appendChild(subEl);
    }

    const openBtn = document.createElement('button');
    openBtn.type = 'button';
    openBtn.className = 'small fb-row-open-btn';
    openBtn.textContent = '開く ▸';
    openBtn.addEventListener('click', (ev) => {
      ev.stopPropagation();
      void openFolderBrowserEntry(idx);
    });

    row.appendChild(left);
    row.appendChild(openBtn);
    listEl.appendChild(row);
  });
}

/**
 * [selectFolderBrowserEntry] 指定インデックスのエントリをシングルクリック選択状態にします。
 * @param {number} index - folderBrowserState.entries 内のインデックス
 * @returns {void} なし
 * @note 下部の「選択中のパス」および OK ボタン有効状態を同期更新します
 */
function selectFolderBrowserEntry(index) {
  const entry = folderBrowserState.entries[index];
  if (!entry) return;
  folderBrowserState.selectedIndex = index;
  folderBrowserState.selectedPath = entry.fullPath;
  renderFolderBrowserEntries();
  updateFolderBrowserFooter();
}

/**
 * [openFolderBrowserEntry] 指定インデックスのドライブ・フォルダの下位階層を開きます。
 * @param {number} index - folderBrowserState.entries 内のインデックス
 * @returns {Promise<void>} 下位フォルダ取得完了時に解決する Promise
 * @note ダブルクリックまたは行内「開く」ボタンから呼び出されます
 */
async function openFolderBrowserEntry(index) {
  const entry = folderBrowserState.entries[index];
  if (!entry) return;
  await browseServerFolder(entry.fullPath);
}

/**
 * [isBlockedAutoBackupFolderSelection] OS 重要システム領域除外モード時に確定不可のパス（ルート直下等）かを判定します。
 * @param {string} selectedPath - 判定対象のパス
 * @returns {boolean} 確定を禁止すべきパスの場合 true
 */
function isBlockedAutoBackupFolderSelection(selectedPath) {
  const s = String(selectedPath || '').trim();
  if (!s) return true;
  if (s === '/') return true;
  if (/^[A-Za-z]:\\?$/.test(s)) return true;
  if (/^[A-Za-z]:\\(ProgramData|Users)\\?$/i.test(s)) return true;
  if (/^[A-Za-z]:\\(Windows|Program Files|Program Files \(x86\)|Recovery|\$Recycle\.Bin|System Volume Information|Boot|EFI)(\\.*)?$/i.test(s)) return true;
  if (/^[A-Za-z]:\\ProgramData\\Microsoft(\\.*)?$/i.test(s)) return true;
  if (/^\/(bin|sbin|usr|lib|lib64|etc|boot|dev|proc|sys|run|root)(\/.*)?$/.test(s)) return true;
  return false;
}

/**
 * [updateFolderBrowserFooter] モーダル下部の「選択中のパス」表示と OK ボタンの有効状態を更新します。
 * @returns {void} なし
 * @note selectedPath が未設定またはシステム除外モードで保護ルートが選択されている間は OK ボタンを無効化します
 */
function updateFolderBrowserFooter() {
  const sp = folderBrowserState.selectedPath;
  const pathEl = document.getElementById('fb-selected-path');
  const okBtn = document.getElementById('fb-btn-ok');
  if (sp) {
    const blocked = folderBrowserState.excludeSystemDirs && isBlockedAutoBackupFolderSelection(sp);
    pathEl.textContent = blocked ? `${sp} (サブフォルダを選択してください)` : sp;
    okBtn.disabled = blocked;
  } else {
    pathEl.textContent = '(未選択)';
    okBtn.disabled = true;
  }
}

/**
 * [confirmFolderBrowser] 選択中のフォルダを確定して対象入力欄へ反映しモーダルを閉じます。
 * @returns {void} なし
 * @note 重複時は「すでに追加済みのパスです。」を対象フィードバック要素に表示します
 */
function confirmFolderBrowser() {
  const selected = folderBrowserState.selectedPath;
  const inputEl = document.getElementById(folderBrowserState.targetInputId);
  if (!selected || !inputEl) return;

  if (folderBrowserState.excludeSystemDirs && isBlockedAutoBackupFolderSelection(selected)) {
    const errEl = document.getElementById('fb-error');
    if (errEl) {
      errEl.textContent = 'ドライブルートおよび OS の重要システム領域は選択できません。配下の専用サブフォルダを選択してください。';
      errEl.classList.remove('hidden');
    }
    return;
  }

  if (folderBrowserState.replaceMode
      || folderBrowserState.targetInputId === 'acme-webroot-path'
      || folderBrowserState.targetInputId === 'acme-hook-deploy-dir') {
    inputEl.value = selected;
    closeFolderBrowser();
    if (folderBrowserState.feedbackElementId) {
      if (folderBrowserState.feedbackElementId === 'backup-auto-feedback') {
        renderInlineFeedbackBox('backup-auto-feedback', `保存先ディレクトリを設定しました: ${selected}`);
      } else {
        const fbEl = document.getElementById(folderBrowserState.feedbackElementId);
        if (fbEl) {
          fbEl.style.color = '#86efac';
          fbEl.textContent = `フォルダパスを設定しました: ${selected}`;
        }
      }
    }
    return;
  }

  const res = appendPhysicalPathValue(inputEl.value, selected);
  inputEl.value = res.value;
  closeFolderBrowser();

  if (folderBrowserState.feedbackElementId) {
    if (folderBrowserState.feedbackElementId === 'vfs-detail-feedback') {
      if (res.isDuplicate) {
        showVfsDetailFeedback('すでに追加済みのパスです。');
      } else if (res.added) {
        showVfsDetailFeedback(`物理パスを追加しました: ${selected}`);
      }
    } else {
      const fbEl = document.getElementById(folderBrowserState.feedbackElementId);
      if (fbEl) {
        if (res.isDuplicate) {
          fbEl.style.color = '#fde68a';
          fbEl.textContent = 'すでに追加済みのパスです。';
        } else if (res.added) {
          fbEl.style.color = '#86efac';
          fbEl.textContent = `物理パスを追加しました: ${selected}`;
        }
      }
    }
  }
}

/**
 * [clearVfsDetailMessages] SCR-030「選択中の仮想パス詳細設定」カード上部のエラーおよび成功通知をクリアします。
 * @returns {void} なし
 */
function clearVfsDetailMessages() {
  renderInlineErrorBox('vfs-detail-error', []);
  renderInlineFeedbackBox('vfs-detail-feedback', '');
}

/**
 * [showVfsDetailError] SCR-030「選択中の仮想パス詳細設定」カード上部に赤枠インラインエラーを表示します。
 * @param {string[]|string} errors - エラーメッセージ一覧または単一文字列
 * @returns {void} なし
 */
function showVfsDetailError(errors) {
  renderInlineFeedbackBox('vfs-detail-feedback', '');
  renderInlineErrorBox('vfs-detail-error', errors);
}

/**
 * [showVfsDetailFeedback] SCR-030「選択中の仮想パス詳細設定」カード上部に成功メッセージバナーを表示します。
 * @param {string} message - 表示する成功メッセージ
 * @returns {void} なし
 */
function showVfsDetailFeedback(message) {
  renderInlineErrorBox('vfs-detail-error', []);
  renderInlineFeedbackBox('vfs-detail-feedback', message);
}

/**
 * [collectVfsDetailProviderPayload] 現在選択中プロバイダに応じた接続設定ペイロード（providerType, rootPathOrConfig, physicalPaths）を収集します。
 * @returns {{ providerType: string, rootPathOrConfig: string, physicalPaths: string[] }} ペイロード
 */
function collectVfsDetailProviderPayload() {
  const pType = String(document.getElementById('vfs-provider-type')?.value || 'Local').trim() || 'Local';
  if (pType.toLowerCase() === 's3') {
    const configJson = buildS3MountConfigJson({
      bucket: v('vfs-s3-bucket'),
      prefix: v('vfs-s3-prefix'),
      endpoint: v('vfs-s3-endpoint'),
      region: v('vfs-s3-region'),
      accessKeyId: v('vfs-s3-access-key'),
      secretInputValue: v('vfs-s3-secret-key'),
      hasExistingSecret: vfsDetailHasExistingS3Secret,
      clearSecret: !!document.getElementById('vfs-s3-secret-clear')?.checked,
      forcePathStyle: v('vfs-s3-force-path-style')
    });
    return { providerType: 'S3', rootPathOrConfig: configJson, physicalPaths: [] };
  }

  const phys = v('vfs-phys-paths').split(';').map(s => s.trim()).filter(Boolean);
  return { providerType: pType, rootPathOrConfig: phys.join(';'), physicalPaths: phys };
}

/**
 * [testVfsMount] 入力中のプロバイダ設定に対するマウント接続テスト API を実行しカード上部に結果を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function testVfsMount() {
  clearVfsDetailMessages();
  const target = collectVfsDetailProviderPayload();
  const r = await api('/api/v1/mounts/test-connection', 'POST', {
    providerType: target.providerType,
    rootPathOrConfig: target.rootPathOrConfig,
    mountId: selectedMountId || null
  });
  if (r.ok && r.data?.success) {
    showVfsDetailFeedback(r.data.message || '接続テストに成功しました。');
  } else {
    showVfsDetailError(r.data?.message ? [r.data.message] : extractApiErrorList(r));
  }
}

/**
 * [saveSelectedMount] 選択中仮想パスマウントの編集内容を API へ保存し、マウントと ACL 一覧を再読み込みします。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note selectedMountId が未設定の場合は何もしません
 */
async function saveSelectedMount() {
  if (!selectedMountId) return;
  clearVfsDetailMessages();
  const target = collectVfsDetailProviderPayload();
  const r = await api(`/api/v1/mounts/${selectedMountId}`, 'PUT', {
    virtualPath: v('vfs-vpath').trim(),
    providerType: target.providerType,
    rootPathOrConfig: target.rootPathOrConfig,
    physicalPaths: target.physicalPaths,
    isReadOnly: document.getElementById('vfs-ro').checked,
    isEnabled: document.getElementById('vfs-enabled').checked,
    ownerUserId: v('vfs-owner-user') || null,
    ownerGroupId: v('vfs-owner-group') || null,
    ownerPermissionsMask: readMask4('perm-o-read', 'perm-o-write', 'perm-o-del', 'perm-o-list'),
    groupPermissionsMask: readMask4('perm-g-read', 'perm-g-write', 'perm-g-del', 'perm-g-list'),
    otherPermissionsMask: readMask4('perm-x-read', 'perm-x-write', 'perm-x-del', 'perm-x-list'),
    diskQuotaKb: Number(v('vfs-quota-kb') || 0),
    downloadSpeedLimitKbps: Number(v('vfs-dl-kbps') || 0),
    uploadSpeedLimitKbps: Number(v('vfs-ul-kbps') || 0),
    enforceReadOnCwdAndList: document.getElementById('vfs-enforce-read').checked
  });
  if (r.ok) {
    await loadMounts();
    await loadAcls();
    showVfsDetailFeedback('仮想パス設定を保存しました。');
  } else {
    showVfsDetailError(extractApiErrorList(r));
  }
}

/**
 * [deleteSelectedMount] 選択中の仮想パスマウントを削除し、マウント一覧を再読み込みします。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note selectedMountId が未設定の場合は何もしません
 */
async function deleteSelectedMount() {
  if (!selectedMountId) return;
  clearVfsDetailMessages();
  const r = await api(`/api/v1/mounts/${selectedMountId}`, 'DELETE');
  if (!r.ok) {
    showVfsDetailError(extractApiErrorList(r));
    return;
  }
  selectedMountId = null;
  await loadMounts();
  showVfsDetailFeedback('仮想パスを削除しました。');
}
/**
 * [openMountWizard] 新規仮想パスマウント追加用の 2 ステップウィザードモーダルを初期化して開きます。
 * @returns {void} なし
 * @note mount-wizard-modal およびウィザード内入力要素の存在を前提とします
 */
function openMountWizard() {
  mwizStep = 1;
  populateStorageProviderSelects();
  const wizSel = document.getElementById('mwiz-provider-type');
  if (wizSel) wizSel.value = 'Local';
  document.getElementById('mwiz-phys').value = '';
  document.getElementById('mwiz-s3-bucket').value = '';
  document.getElementById('mwiz-s3-prefix').value = '';
  document.getElementById('mwiz-s3-endpoint').value = '';
  document.getElementById('mwiz-s3-region').value = '';
  document.getElementById('mwiz-s3-access-key').value = '';
  document.getElementById('mwiz-s3-secret-key').value = '';
  document.getElementById('mwiz-s3-force-path-style').value = '';
  document.getElementById('mwiz-vpath').value = '/document';
  document.getElementById('mwiz-err').textContent = '';
  const mwizPathMsg = document.getElementById('mwiz-path-msg');
  if (mwizPathMsg) mwizPathMsg.textContent = '';
  populateOwnerSelects('mwiz-owner-user', 'mwiz-owner-group', '', '');
  onMwizProviderTypeChange();
  updateMountWizUi();
  document.getElementById('mount-wizard-modal').classList.remove('hidden');
}
/**
 * [closeMountWizard] 新規仮想パスマウント追加ウィザードモーダルを閉じます。
 * @returns {void} なし
 * @note mount-wizard-modal 要素の存在を前提とします
 */
function closeMountWizard() { document.getElementById('mount-wizard-modal').classList.add('hidden'); }
/**
 * [updateMountWizUi] マウント追加ウィザードの現在ステップに応じて表示領域とボタン状態を更新します。
 * @returns {void} なし
 * @note mwiz-step-1/2 およびナビゲーションボタン要素の存在を前提とします
 */
function updateMountWizUi() {
  document.getElementById('mwiz-step-1').classList.toggle('hidden', mwizStep !== 1);
  document.getElementById('mwiz-step-2').classList.toggle('hidden', mwizStep !== 2);
  document.getElementById('mwiz-step-label').textContent = `Step ${mwizStep} / 2`;
  document.getElementById('mwiz-btn-prev').disabled = mwizStep === 1;
  document.getElementById('mwiz-btn-next').classList.toggle('hidden', mwizStep === 2);
  document.getElementById('mwiz-btn-finish').classList.toggle('hidden', mwizStep !== 2);
}
/**
 * [mwizPrev] マウント追加ウィザードのステップを 1 つ前へ戻します。
 * @returns {void} なし
 * @note ステップ 1 の場合は何もしません
 */
function mwizPrev() { if (mwizStep > 1) { mwizStep--; updateMountWizUi(); } }
/**
 * [mwizNext] マウント追加ウィザードの Step 1 入力を検証し、問題なければ Step 2 へ進みます。
 * @returns {void} なし
 */
function mwizNext() {
  document.getElementById('mwiz-err').textContent = '';
  const pType = String(document.getElementById('mwiz-provider-type')?.value || 'Local').trim() || 'Local';
  if (!v('mwiz-vpath').trim()) {
    document.getElementById('mwiz-err').textContent = '仮想パスを入力してください。';
    return;
  }
  if (pType.toLowerCase() === 's3') {
    if (!v('mwiz-s3-bucket').trim()) {
      document.getElementById('mwiz-err').textContent = 'S3 バケット名 (Bucket) を入力してください。';
      return;
    }
  } else if (!v('mwiz-phys').trim()) {
    document.getElementById('mwiz-err').textContent = '物理パスと仮想パスを入力してください。';
    return;
  }
  mwizStep = 2; updateMountWizUi();
}
/**
 * [finishMountWizard] マウント追加ウィザードの入力内容で新規マウントを作成し、モーダルを閉じて一覧を更新します。
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 作成成功時は新規マウントを選択状態にして loadMounts() と loadAcls() を実行します
 */
async function finishMountWizard() {
  const pType = String(document.getElementById('mwiz-provider-type')?.value || 'Local').trim() || 'Local';
  let rootConfig = '';
  let phys = [];
  if (pType.toLowerCase() === 's3') {
    rootConfig = buildS3MountConfigJson({
      bucket: v('mwiz-s3-bucket'),
      prefix: v('mwiz-s3-prefix'),
      endpoint: v('mwiz-s3-endpoint'),
      region: v('mwiz-s3-region'),
      accessKeyId: v('mwiz-s3-access-key'),
      secretInputValue: v('mwiz-s3-secret-key'),
      hasExistingSecret: false,
      clearSecret: false,
      forcePathStyle: v('mwiz-s3-force-path-style')
    });
  } else {
    phys = v('mwiz-phys').split(';').map(s => s.trim()).filter(Boolean);
    rootConfig = phys.join(';');
  }

  const r = await api('/api/v1/mounts', 'POST', {
    virtualPath: v('mwiz-vpath').trim(),
    providerType: pType,
    rootPathOrConfig: rootConfig,
    physicalPaths: phys,
    isReadOnly: false,
    isEnabled: true,
    ownerUserId: v('mwiz-owner-user') || null,
    ownerGroupId: v('mwiz-owner-group') || null,
    ownerPermissionsMask: readMask4('mwiz-o-read', 'mwiz-o-write', 'mwiz-o-del', 'mwiz-o-list'),
    groupPermissionsMask: readMask4('mwiz-g-read', 'mwiz-g-write', 'mwiz-g-del', 'mwiz-g-list'),
    otherPermissionsMask: readMask4('mwiz-x-read', 'mwiz-x-write', 'mwiz-x-del', 'mwiz-x-list'),
    diskQuotaKb: 0,
    downloadSpeedLimitKbps: 0,
    uploadSpeedLimitKbps: 0,
    enforceReadOnCwdAndList: false
  });
  if (!r.ok) { document.getElementById('mwiz-err').textContent = extractApiError(r); return; }
  closeMountWizard();
  selectedMountId = r.data.id;
  await loadMounts();
  await loadAcls();
}
