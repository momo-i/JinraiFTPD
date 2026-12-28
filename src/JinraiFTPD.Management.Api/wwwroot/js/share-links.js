/**
 * @file share-links.js
 * @description 管理画面 (SCR-046) のセキュア共有リンク一覧・作成・1 回限り URL 表示・詳細履歴・失効・削除制御
 * @author momo-i
 * @created 2026-12-28
 * @updated 2026-12-28
 */

(function () {
  'use strict';

  const MAX_SHARE_FILES = 100;
  let shareLinksCache = [];
  let selectedDownloadPaths = [];
  let vfsBrowserOpen = false;
  let vfsCurrentPath = '/';
  let vfsParentPath = null;
  let shareLinkDefaults = {
    enabled: false,
    defaultExpiryHours: 72,
    maxExpiryDays: 30,
    defaultMaxUploadSizeMb: 100
  };
  let pendingConfirmAction = null;

  /**
   * [byId] 指定 ID の DOM 要素を取得します。
   * @param {string} id - 要素 ID
   * @returns {HTMLElement|null} 対象要素
   */
  function byId(id) {
    return document.getElementById(id);
  }

  /**
   * [canManageShareLinks] 現在のロールが共有リンクの作成・失効・削除を許可されるか判定します。
   * @returns {boolean} Operator または SuperAdmin の場合は true
   */
  function canManageShareLinks() {
    return currentRole === 'Operator' || currentRole === 'SuperAdmin';
  }

  /**
   * [clearShareBannerMessages] SCR-046 上部のエラー・完了メッセージ領域をクリアします。
   * @returns {void} なし
   */
  function clearShareBannerMessages() {
    renderInlineErrorBox('share-links-error', []);
    renderInlineFeedbackBox('share-links-feedback', '');
  }

  /**
   * [showShareError] SCR-046 上部にエラーメッセージ配列を表示します。
   * @param {string[]|string} errors - 表示するエラー文言
   * @returns {void} なし
   */
  function showShareError(errors) {
    renderInlineFeedbackBox('share-links-feedback', '');
    renderInlineErrorBox('share-links-error', Array.isArray(errors) ? errors : [String(errors || '')]);
  }

  /**
   * [showShareFeedback] SCR-046 上部に完了メッセージを表示します。
   * @param {string} message - 表示する完了文言
   * @returns {void} なし
   */
  function showShareFeedback(message) {
    renderInlineErrorBox('share-links-error', []);
    const box = byId('share-links-feedback');
    if (!box) return;
    const text = String(message || '').trim();
    box.textContent = text;
    box.classList.toggle('hidden', text.length === 0);
  }

  /**
   * [formatStatusMeta] 共有リンクステータス識別子を日本語ラベルおよび CSS クラスへ変換します。
   * @param {string} status - ステータス識別子
   * @returns {{label: string, cssClass: string}} ラベルとクラス
   */
  function formatStatusMeta(status) {
    const key = String(status || '').toLowerCase();
    if (key === 'active') return { label: '有効', cssClass: 'share-badge share-badge-active' };
    if (key === 'expired') return { label: '期限切れ', cssClass: 'share-badge share-badge-expired' };
    if (key === 'revoked') return { label: '失効済み', cssClass: 'share-badge share-badge-revoked' };
    if (key === 'exhausted') return { label: '上限到達', cssClass: 'share-badge share-badge-exhausted' };
    return { label: status || '-', cssClass: 'share-badge' };
  }

  /**
   * [formatShareTypeLabel] 共有種別識別子を日本語表記へ変換します。
   * @param {string} shareType - download または upload
   * @returns {string} 日本語表示ラベル
   */
  function formatShareTypeLabel(shareType) {
    return String(shareType || '').toLowerCase() === 'upload' ? 'アップロード' : 'ダウンロード';
  }

  /**
   * [formatUsageText] 利用回数と上限を「used / max」または「used / 無制限」形式で返します。
   * @param {object} item - ShareLinkDto
   * @returns {string} 表示用文字列
   */
  function formatUsageText(item) {
    const used = Number(item.usedCount || 0);
    const max = Number(item.maxUses || 0);
    return max > 0 ? `${used} / ${max}` : `${used} / 無制限`;
  }

  /**
   * [updateRbacUi] 権限ロールと機能有効状態に応じてバナーおよび作成ボタンの表示・活性状態を更新します。
   * @returns {void} なし
   */
  function updateRbacUi() {
    const writable = canManageShareLinks();
    const disabledBanner = byId('share-links-disabled-banner');
    if (disabledBanner) disabledBanner.classList.toggle('hidden', !!shareLinkDefaults.enabled);
    const adminHint = byId('share-links-disabled-admin-hint');
    if (adminHint) adminHint.classList.toggle('hidden', currentRole === 'SuperAdmin');
    const readonlyBanner = byId('share-links-readonly-banner');
    if (readonlyBanner) readonlyBanner.classList.toggle('hidden', writable);
    const createBtn = byId('btn-share-links-create');
    if (createBtn) {
      createBtn.disabled = !writable;
      createBtn.classList.toggle('hidden', !writable);
    }
  }

  /**
   * [hideInlineConfirm] インライン確認バーを閉じて保留操作を破棄します。
   * @returns {void} なし
   */
  function hideInlineConfirm() {
    pendingConfirmAction = null;
    const bar = byId('share-links-inline-confirm');
    if (bar) bar.classList.add('hidden');
  }

  /**
   * [requestInlineConfirm] ブラウザー標準の確認ダイアログを使わずにインライン確認バーを表示します。
   * @param {string} message - 確認メッセージ
   * @param {string} okLabel - 実行ボタン文言
   * @param {Function} onConfirm - 承認時に実行する非同期関数
   * @returns {void} なし
   */
  function requestInlineConfirm(message, okLabel, onConfirm) {
    pendingConfirmAction = onConfirm;
    const textEl = byId('share-links-confirm-text');
    const okBtn = byId('btn-share-links-confirm-ok');
    const bar = byId('share-links-inline-confirm');
    if (textEl) textEl.textContent = message;
    if (okBtn) okBtn.textContent = okLabel;
    if (bar) bar.classList.remove('hidden');
  }

  /**
   * [createLabeledCell] data-label 属性付きの td 要素を生成します。
   * @param {string} label - モバイルカード化時の項目ラベル
   * @param {string} [text] - セルに設定するテキスト
   * @returns {HTMLTableCellElement} 生成された td 要素
   */
  function createLabeledCell(label, text) {
    const td = document.createElement('td');
    td.setAttribute('data-label', label);
    if (text !== undefined) td.textContent = text;
    return td;
  }

  /**
   * [renderShareLinksTable] キャッシュ済み一覧へステータスフィルターを適用しテーブルを描画します。
   * @returns {void} なし
   */
  function renderShareLinksTable() {
    const tbody = byId('share-links-tbody');
    const emptyEl = byId('share-links-empty');
    const countEl = byId('share-links-count');
    const filterVal = String(byId('share-links-status-filter')?.value || 'all').toLowerCase();
    if (!tbody) return;

    while (tbody.firstChild) tbody.removeChild(tbody.firstChild);

    const filtered = shareLinksCache.filter(item => {
      if (filterVal === 'all') return true;
      return String(item.status || '').toLowerCase() === filterVal;
    });

    if (countEl) countEl.textContent = `${filtered.length} 件`;
    if (emptyEl) emptyEl.classList.toggle('hidden', filtered.length > 0);
    const writable = canManageShareLinks();

    filtered.forEach(item => {
      const tr = document.createElement('tr');

      const statusTd = createLabeledCell('ステータス');
      const statusMeta = formatStatusMeta(item.status);
      const badge = document.createElement('span');
      badge.className = statusMeta.cssClass;
      badge.textContent = statusMeta.label;
      statusTd.appendChild(badge);
      tr.appendChild(statusTd);

      tr.appendChild(createLabeledCell('種別', formatShareTypeLabel(item.shareType)));

      const tokenTd = createLabeledCell('共有トークン');
      const codeEl = document.createElement('code');
      codeEl.textContent = `${item.tokenPrefix || ''}...`;
      tokenTd.appendChild(codeEl);
      tr.appendChild(tokenTd);

      tr.appendChild(createLabeledCell('表示名', item.displayName || '-'));
      tr.appendChild(createLabeledCell('オーナーユーザー', item.ownerUsername || '-'));

      const pathLabel = formatVirtualPathSummary(item);
      const pathTd = createLabeledCell('仮想パス', pathLabel);
      pathTd.className = 'share-wrap-cell';
      tr.appendChild(pathTd);

      tr.appendChild(createLabeledCell('パスワード', item.hasPassword ? 'あり' : 'なし'));
      tr.appendChild(createLabeledCell('利用回数', formatUsageText(item)));
      tr.appendChild(createLabeledCell('有効期限', formatDisplayDateTime(item.expiresAtUtc)));

      const actionsTd = createLabeledCell('操作');
      const wrap = document.createElement('div');
      wrap.className = 'share-row-actions';

      const detailBtn = document.createElement('button');
      detailBtn.type = 'button';
      detailBtn.className = 'small';
      detailBtn.textContent = '詳細・履歴';
      detailBtn.addEventListener('click', () => void openShareDetailModal(item.id));
      wrap.appendChild(detailBtn);

      if (writable) {
        if (!item.isRevoked && String(item.status || '').toLowerCase() === 'active') {
          const revokeBtn = document.createElement('button');
          revokeBtn.type = 'button';
          revokeBtn.className = 'small share-btn-warn';
          revokeBtn.textContent = '失効';
          revokeBtn.addEventListener('click', () => {
            requestInlineConfirm(
              `共有リンク「${item.displayName || item.tokenPrefix}」を失効しますか？失効後は元に戻せません。`,
              '失効を実行',
              () => executeRevokeShareLink(item.id)
            );
          });
          wrap.appendChild(revokeBtn);
        }

        const delBtn = document.createElement('button');
        delBtn.type = 'button';
        delBtn.className = 'small danger';
        delBtn.textContent = '削除';
        delBtn.addEventListener('click', () => {
          requestInlineConfirm(
            `共有リンク「${item.displayName || item.tokenPrefix}」と関連アクセス履歴を削除しますか？この操作は元に戻せません。`,
            '削除を実行',
            () => executeDeleteShareLink(item.id)
          );
        });
        wrap.appendChild(delBtn);
      }

      actionsTd.appendChild(wrap);
      tr.appendChild(actionsTd);
      tbody.appendChild(tr);
    });
  }

  /**
   * [loadShareLinksScreen] 設定状態・共有リンク一覧を取得して SCR-046 を最新化します。
   * @param {object} [options] - preserveFeedback オプション
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function loadShareLinksScreen(options) {
    const preserveFeedback = !!(options && options.preserveFeedback);
    if (!preserveFeedback) clearShareBannerMessages();
    hideInlineConfirm();

    const [settingsRes, listRes] = await Promise.all([
      api('/api/v1/settings'),
      api('/api/v1/share-links')
    ]);

    if (settingsRes.ok && settingsRes.data) {
      shareLinkDefaults = {
        enabled: !!settingsRes.data.shareLinksEnabled,
        defaultExpiryHours: Number(settingsRes.data.shareLinkDefaultExpiryHours || 72),
        maxExpiryDays: Number(settingsRes.data.shareLinkMaxExpiryDays || 30),
        defaultMaxUploadSizeMb: Number(settingsRes.data.shareLinkDefaultMaxUploadSizeMb || 100)
      };
    }

    updateRbacUi();

    if (!listRes.ok) {
      showShareError(extractApiErrorList(listRes));
      return;
    }

    shareLinksCache = Array.isArray(listRes.data) ? listRes.data : [];
    renderShareLinksTable();
  }

  /**
   * [executeRevokeShareLink] 共有リンク失効 API を実行して一覧を更新します。
   * @param {string} id - 共有リンク ID
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function executeRevokeShareLink(id) {
    hideInlineConfirm();
    const res = await api(`/api/v1/share-links/${encodeURIComponent(id)}/revoke`, 'POST');
    if (!res.ok) {
      showShareError(extractApiErrorList(res));
      return;
    }
    showShareFeedback('共有リンクを失効しました。');
    await loadShareLinksScreen({ preserveFeedback: true });
  }

  /**
   * [executeDeleteShareLink] 共有リンク削除 API を実行して一覧を更新します。
   * @param {string} id - 共有リンク ID
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function executeDeleteShareLink(id) {
    hideInlineConfirm();
    const res = await api(`/api/v1/share-links/${encodeURIComponent(id)}`, 'DELETE');
    if (!res.ok) {
      showShareError(extractApiErrorList(res));
      return;
    }
    showShareFeedback('共有リンクを削除しました。');
    await loadShareLinksScreen({ preserveFeedback: true });
  }

  /**
   * [formatVirtualPathSummary] 一覧表示向けに単一・複数ファイル・ZIP まとめ情報を整形します。
   * @param {object} item - ShareLinkDto
   * @returns {string} 表示用仮想パス概要
   */
  function formatVirtualPathSummary(item) {
    const primary = item.virtualPath || '-';
    const count = Number(item.fileCount || (Array.isArray(item.virtualPaths) ? item.virtualPaths.length : 1));
    if (count > 1) {
      return `${primary} 他 ${count - 1} 件${item.bundleAsZip ? ' [ZIP]' : ''}`;
    }
    return primary;
  }

  /**
   * [renderSelectedDownloadPaths] ダウンロード共有用に選択されたファイル一覧と ZIP オプション表示を更新します。
   * @returns {void} なし
   */
  function renderSelectedDownloadPaths() {
    const listEl = byId('share-selected-files-list');
    const countEl = byId('share-selected-files-count');
    const zipWrap = byId('share-bundle-zip-wrap');
    const typeVal = byId('share-create-type')?.value || 'download';
    const isUpload = typeVal === 'upload';

    if (countEl) countEl.textContent = `${selectedDownloadPaths.length} / ${MAX_SHARE_FILES} 件`;
    if (zipWrap) zipWrap.classList.toggle('hidden', isUpload || selectedDownloadPaths.length < 2);
    if (!listEl) return;

    while (listEl.firstChild) listEl.removeChild(listEl.firstChild);
    selectedDownloadPaths.forEach(vp => {
      const li = document.createElement('li');
      li.className = 'share-selected-item';
      const pathSpan = document.createElement('span');
      pathSpan.className = 'share-selected-item-path';
      pathSpan.textContent = vp;
      const removeBtn = document.createElement('button');
      removeBtn.type = 'button';
      removeBtn.className = 'small';
      removeBtn.textContent = '削除';
      removeBtn.addEventListener('click', () => {
        selectedDownloadPaths = selectedDownloadPaths.filter(x => x !== vp);
        renderSelectedDownloadPaths();
      });
      li.appendChild(pathSpan);
      li.appendChild(removeBtn);
      listEl.appendChild(li);
    });
  }

  /**
   * [addDownloadPath] 仮想パスを選択済みファイル一覧へ重複排除しつつ追加します。
   * @param {string} rawPath - 追加する仮想パス
   * @returns {void} なし
   */
  function addDownloadPath(rawPath) {
    const normalized = String(rawPath || '').trim();
    if (!normalized) return;
    if (!normalized.startsWith('/')) {
      renderInlineErrorBox('share-create-error', ['仮想パスは / で始まる形式で指定してください。']);
      return;
    }
    if (selectedDownloadPaths.includes(normalized)) {
      return;
    }
    if (selectedDownloadPaths.length >= MAX_SHARE_FILES) {
      renderInlineErrorBox('share-create-error', [`1 つの共有リンクで指定できるファイルは最大 ${MAX_SHARE_FILES} 件です。`]);
      return;
    }

    const prevCount = selectedDownloadPaths.length;
    selectedDownloadPaths.push(normalized);
    if (prevCount < 2 && selectedDownloadPaths.length >= 2) {
      const zipCheck = byId('share-create-bundle-zip');
      if (zipCheck) zipCheck.checked = true;
    }
    renderInlineErrorBox('share-create-error', []);
    renderSelectedDownloadPaths();
  }

  /**
   * [loadVfsBrowser] 選択中のオーナーユーザー権限で VFS ディレクトリ一覧を取得・描画します。
   * @param {string} [targetPath] - 移動先の仮想ディレクトリパス
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function loadVfsBrowser(targetPath) {
    const errEl = byId('share-vfs-browser-error');
    const entriesEl = byId('share-vfs-entries');
    const pathEl = byId('share-vfs-current-path');
    const upBtn = byId('btn-share-vfs-up');
    const ownerId = byId('share-create-owner')?.value || '';
    const isUpload = (byId('share-create-type')?.value || 'download') === 'upload';

    if (errEl) {
      errEl.textContent = '';
      errEl.classList.add('hidden');
    }
    if (!entriesEl) return;
    while (entriesEl.firstChild) entriesEl.removeChild(entriesEl.firstChild);

    if (!ownerId) {
      if (errEl) {
        errEl.textContent = '先にオーナーユーザーを選択してください。';
        errEl.classList.remove('hidden');
      }
      return;
    }

    const queryPath = targetPath !== undefined ? targetPath : vfsCurrentPath;
    const url = `/api/v1/share-links/vfs-browse?ownerUserId=${encodeURIComponent(ownerId)}&path=${encodeURIComponent(queryPath || '/')}`;
    const res = await api(url);
    if (!res.ok || !res.data) {
      if (errEl) {
        errEl.textContent = extractApiErrorList(res).join(' / ') || 'VFS 一覧の取得に失敗しました。';
        errEl.classList.remove('hidden');
      }
      return;
    }

    vfsCurrentPath = res.data.currentPath || '/';
    vfsParentPath = res.data.parentPath || null;
    if (pathEl) pathEl.textContent = vfsCurrentPath;
    if (upBtn) upBtn.disabled = !vfsParentPath;

    const entries = Array.isArray(res.data.entries) ? res.data.entries : [];
    if (entries.length === 0) {
      const empty = document.createElement('div');
      empty.className = 'muted';
      empty.textContent = 'このディレクトリに表示可能な項目はありません。';
      entriesEl.appendChild(empty);
      return;
    }

    entries.forEach(entry => {
      const row = document.createElement('div');
      row.className = 'share-vfs-entry';

      const main = document.createElement('div');
      main.className = 'share-vfs-entry-main';

      if (entry.isDirectory) {
        const dirBtn = document.createElement('button');
        dirBtn.type = 'button';
        dirBtn.className = 'share-vfs-entry-dir';
        dirBtn.textContent = `[DIR] ${entry.name}`;
        dirBtn.addEventListener('click', () => void loadVfsBrowser(entry.virtualPath));
        main.appendChild(dirBtn);
      } else {
        const nameSpan = document.createElement('span');
        nameSpan.className = 'share-vfs-entry-name';
        nameSpan.textContent = entry.name;
        const sizeSpan = document.createElement('span');
        sizeSpan.className = 'share-vfs-entry-meta';
        sizeSpan.textContent = formatBytes(entry.sizeBytes);
        main.appendChild(nameSpan);
        main.appendChild(sizeSpan);
      }
      row.appendChild(main);

      if (isUpload && entry.isDirectory) {
        const pickDirBtn = document.createElement('button');
        pickDirBtn.type = 'button';
        pickDirBtn.className = 'small';
        pickDirBtn.textContent = '選択';
        pickDirBtn.disabled = !entry.canWrite;
        pickDirBtn.addEventListener('click', () => {
          const inp = byId('share-create-vpath');
          if (inp) inp.value = entry.virtualPath;
        });
        row.appendChild(pickDirBtn);
      } else if (!isUpload && !entry.isDirectory) {
        const isSelected = selectedDownloadPaths.includes(entry.virtualPath);
        const toggleBtn = document.createElement('button');
        toggleBtn.type = 'button';
        toggleBtn.className = 'small';
        toggleBtn.textContent = isSelected ? '解除' : '追加';
        toggleBtn.disabled = !entry.canRead && !isSelected;
        toggleBtn.addEventListener('click', () => {
          if (selectedDownloadPaths.includes(entry.virtualPath)) {
            selectedDownloadPaths = selectedDownloadPaths.filter(x => x !== entry.virtualPath);
            renderSelectedDownloadPaths();
          } else {
            addDownloadPath(entry.virtualPath);
          }
          const nowSelected = selectedDownloadPaths.includes(entry.virtualPath);
          toggleBtn.textContent = nowSelected ? '解除' : '追加';
        });
        row.appendChild(toggleBtn);
      }

      entriesEl.appendChild(row);
    });
  }

  /**
   * [syncCreateFormFields] 新規作成モーダルの共有種別・有効期限指定方式に応じて表示欄を切り替えます。
   * @returns {void} なし
   */
  function syncCreateFormFields() {
    const typeVal = byId('share-create-type')?.value || 'download';
    const isUpload = typeVal === 'upload';
    const uploadOpts = byId('share-create-upload-options');
    if (uploadOpts) uploadOpts.classList.toggle('hidden', !isUpload);

    const addPathBtn = byId('btn-share-add-path');
    if (addPathBtn) addPathBtn.classList.toggle('hidden', isUpload);
    const selectDirBtn = byId('btn-share-vfs-select-dir');
    if (selectDirBtn) selectDirBtn.classList.toggle('hidden', !isUpload);
    const selectedWrap = byId('share-selected-files-wrap');
    if (selectedWrap) selectedWrap.classList.toggle('hidden', isUpload);

    const vpathInp = byId('share-create-vpath');
    const vpathHint = byId('share-create-vpath-hint');
    if (vpathInp) {
      vpathInp.placeholder = isUpload ? '/incoming' : '/reports/sample.pdf';
    }
    if (vpathHint) {
      vpathHint.textContent = isUpload
        ? 'アップロード共有では保存先ディレクトリの仮想パスを指定してください。例: /incoming'
        : 'ダウンロード共有では対象ファイルを直接入力または「VFS から選択」で最大 100 件まで追加できます。';
    }

    const expMode = byId('share-create-expiry-mode')?.value || 'hours';
    const hoursWrap = byId('share-create-expiry-hours-wrap');
    const atWrap = byId('share-create-expiry-at-wrap');
    if (hoursWrap) hoursWrap.classList.toggle('hidden', expMode !== 'hours');
    if (atWrap) atWrap.classList.toggle('hidden', expMode !== 'datetime');
    renderSelectedDownloadPaths();
    if (vfsBrowserOpen) void loadVfsBrowser(vfsCurrentPath);
  }

  /**
   * [populateOwnerSelect] 作成モーダルのオーナーユーザー選択肢を FTP ユーザー一覧から読み込みます。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function populateOwnerSelect() {
    const sel = byId('share-create-owner');
    if (!sel) return;
    while (sel.firstChild) sel.removeChild(sel.firstChild);

    const res = await api('/api/v1/users');
    if (!res.ok || !Array.isArray(res.data)) {
      const errOpt = document.createElement('option');
      errOpt.value = '';
      errOpt.textContent = 'ユーザー一覧を取得できませんでした。';
      sel.appendChild(errOpt);
      return;
    }

    const users = res.data.filter(u => u && u.isEnabled !== false);
    if (users.length === 0) {
      const emptyOpt = document.createElement('option');
      emptyOpt.value = '';
      emptyOpt.textContent = '有効な FTP ユーザーがありません。';
      sel.appendChild(emptyOpt);
      return;
    }

    users.forEach(u => {
      const opt = document.createElement('option');
      opt.value = u.id;
      opt.textContent = u.username;
      sel.appendChild(opt);
    });
  }

  /**
   * [openShareCreateModal] 新規作成モーダルを既定値で初期化して開きます。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function openShareCreateModal() {
    if (!canManageShareLinks()) return;
    renderInlineErrorBox('share-create-error', []);
    byId('share-create-form-pane')?.classList.remove('hidden');
    byId('share-created-url-pane')?.classList.add('hidden');
    const copyMsg = byId('share-created-copy-msg');
    if (copyMsg) copyMsg.textContent = '';
    const urlInp = byId('share-created-url-input');
    if (urlInp) urlInp.value = '';

    const typeSel = byId('share-create-type');
    if (typeSel) typeSel.value = 'download';
    const vpathInp = byId('share-create-vpath');
    if (vpathInp) vpathInp.value = '';
    const nameInp = byId('share-create-name');
    if (nameInp) nameInp.value = '';
    const pwInp = byId('share-create-password');
    if (pwInp) pwInp.value = '';
    const expMode = byId('share-create-expiry-mode');
    if (expMode) expMode.value = 'hours';
    const expHours = byId('share-create-expiry-hours');
    if (expHours) expHours.value = String(shareLinkDefaults.defaultExpiryHours || 72);
    const expAt = byId('share-create-expiry-at');
    if (expAt) {
      const defaultDate = new Date(Date.now() + (shareLinkDefaults.defaultExpiryHours || 72) * 3600 * 1000);
      const pad = n => String(n).padStart(2, '0');
      expAt.value = `${defaultDate.getFullYear()}-${pad(defaultDate.getMonth() + 1)}-${pad(defaultDate.getDate())}T${pad(defaultDate.getHours())}:${pad(defaultDate.getMinutes())}`;
    }
    const maxUses = byId('share-create-max-uses');
    if (maxUses) maxUses.value = '0';
    const maxUl = byId('share-create-max-upload-mb');
    if (maxUl) maxUl.value = String(shareLinkDefaults.defaultMaxUploadSizeMb || 100);
    const overwrite = byId('share-create-allow-overwrite');
    if (overwrite) overwrite.checked = false;
    const note = byId('share-create-note');
    if (note) note.value = '';
    selectedDownloadPaths = [];
    vfsBrowserOpen = false;
    vfsCurrentPath = '/';
    vfsParentPath = null;
    byId('share-vfs-browser-panel')?.classList.add('hidden');
    const zipCheck = byId('share-create-bundle-zip');
    if (zipCheck) zipCheck.checked = true;

    syncCreateFormFields();
    byId('share-create-modal')?.classList.remove('hidden');
    await populateOwnerSelect();
  }

  /**
   * [closeShareCreateModal] 新規作成モーダルを閉じ、1 回限り URL 入力欄を確実に消去します。
   * @returns {void} なし
   */
  function closeShareCreateModal() {
    const urlInp = byId('share-created-url-input');
    if (urlInp) urlInp.value = '';
    const pwInp = byId('share-create-password');
    if (pwInp) pwInp.value = '';
    byId('share-create-modal')?.classList.add('hidden');
  }

  /**
   * [submitShareCreate] 新規作成フォームを検証して POST /api/v1/share-links を呼び出します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function submitShareCreate() {
    renderInlineErrorBox('share-create-error', []);
    const shareType = byId('share-create-type')?.value || 'download';
    const ownerId = byId('share-create-owner')?.value || '';
    const virtualPath = (byId('share-create-vpath')?.value || '').trim();
    const displayName = (byId('share-create-name')?.value || '').trim();
    const password = byId('share-create-password')?.value || '';
    const expMode = byId('share-create-expiry-mode')?.value || 'hours';
    const expHours = Number(byId('share-create-expiry-hours')?.value || 72);
    const expAtRaw = byId('share-create-expiry-at')?.value || '';
    const maxUses = Number(byId('share-create-max-uses')?.value || 0);
    const maxUlMb = Number(byId('share-create-max-upload-mb')?.value || 100);
    const allowOverwrite = !!byId('share-create-allow-overwrite')?.checked;
    const note = (byId('share-create-note')?.value || '').trim();

    if (!ownerId) {
      renderInlineErrorBox('share-create-error', ['オーナーユーザーを選択してください。']);
      return;
    }

    let targetPaths = [];
    if (shareType === 'upload') {
      if (!virtualPath.startsWith('/')) {
        renderInlineErrorBox('share-create-error', ['仮想パスは / で始まる形式で指定してください。']);
        return;
      }
      targetPaths = [virtualPath];
    } else {
      targetPaths = [...selectedDownloadPaths];
      if (targetPaths.length === 0 && virtualPath) {
        if (!virtualPath.startsWith('/')) {
          renderInlineErrorBox('share-create-error', ['仮想パスは / で始まる形式で指定してください。']);
          return;
        }
        targetPaths = [virtualPath];
      }
      if (targetPaths.length === 0) {
        renderInlineErrorBox('share-create-error', ['対象ファイルを 1 件以上指定してください。']);
        return;
      }
      if (targetPaths.length > MAX_SHARE_FILES) {
        renderInlineErrorBox('share-create-error', [`1 つの共有リンクで指定できるファイルは最大 ${MAX_SHARE_FILES} 件です。`]);
        return;
      }
    }

    if (!Number.isInteger(maxUses) || maxUses < 0 || maxUses > 100000) {
      renderInlineErrorBox('share-create-error', ['最大利用回数は 0〜100000 の整数で指定してください。']);
      return;
    }

    const bundleAsZip = shareType === 'download' && targetPaths.length > 1 && !!byId('share-create-bundle-zip')?.checked;
    const payload = {
      shareType,
      ownerFtpUserId: ownerId,
      virtualPath: targetPaths[0],
      virtualPaths: shareType === 'download' ? targetPaths : null,
      bundleAsZip,
      displayName: displayName || (targetPaths.length > 1 ? `共有ファイル (${targetPaths.length} 件)` : (targetPaths[0].split('/').filter(Boolean).pop() || '共有リンク')),
      password: password.length > 0 ? password : null,
      expiresAtUtc: null,
      expiresInHours: null,
      maxUses,
      maxUploadSizeBytes: shareType === 'upload' ? Math.max(1, Math.round(maxUlMb)) * 1024 * 1024 : null,
      allowOverwrite: shareType === 'upload' ? allowOverwrite : false,
      note: note.length > 0 ? note : null
    };

    if (expMode === 'datetime') {
      const parsed = new Date(expAtRaw);
      if (!expAtRaw || Number.isNaN(parsed.getTime())) {
        renderInlineErrorBox('share-create-error', ['有効期限の日時を正しく指定してください。']);
        return;
      }
      payload.expiresAtUtc = parsed.toISOString();
    } else {
      if (!Number.isInteger(expHours) || expHours < 1 || expHours > 8760) {
        renderInlineErrorBox('share-create-error', ['有効期限は 1〜8760 時間の範囲で指定してください。']);
        return;
      }
      payload.expiresInHours = expHours;
    }

    const submitBtn = byId('btn-share-create-submit');
    if (submitBtn) submitBtn.disabled = true;
    try {
      const res = await api('/api/v1/share-links', 'POST', payload);
      if (!res.ok || !res.data) {
        renderInlineErrorBox('share-create-error', extractApiErrorList(res));
        return;
      }

      const urlInp = byId('share-created-url-input');
      if (urlInp) urlInp.value = res.data.shareUrl || '';
      const pwInp = byId('share-create-password');
      if (pwInp) pwInp.value = '';
      byId('share-create-form-pane')?.classList.add('hidden');
      byId('share-created-url-pane')?.classList.remove('hidden');
      await loadShareLinksScreen({ preserveFeedback: true });
      showShareFeedback('セキュア共有リンクを作成しました。');
    } finally {
      if (submitBtn) submitBtn.disabled = false;
    }
  }

  /**
   * [appendMetaRow] 詳細モーダルのメタ情報グリッドへ 1 項目を追加します。
   * @param {HTMLElement} container - 追加先要素
   * @param {string} label - 項目名
   * @param {string} value - 表示値
   * @returns {void} なし
   */
  function appendMetaRow(container, label, value) {
    const item = document.createElement('div');
    item.className = 'share-meta-item';
    const dt = document.createElement('div');
    dt.className = 'share-meta-label';
    dt.textContent = label;
    const dd = document.createElement('div');
    dd.className = 'share-meta-value';
    dd.textContent = value;
    item.appendChild(dt);
    item.appendChild(dd);
    container.appendChild(item);
  }

  /**
   * [formatActionLabel] アクセスログ操作種別を日本語表記へ変換します。
   * @param {string} action - API 返却操作名
   * @returns {string} 日本語表示名
   */
  function formatActionLabel(action) {
    const key = String(action || '').toLowerCase();
    if (key === 'info') return '情報参照';
    if (key === 'verify') return 'パスワード認証';
    if (key === 'download') return 'ダウンロード';
    if (key === 'upload') return 'アップロード';
    return action || '-';
  }

  /**
   * [openShareDetailModal] 共有リンク詳細および直近アクセス履歴モーダルを表示します。
   * @param {string} id - 共有リンク ID
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function openShareDetailModal(id) {
    const res = await api(`/api/v1/share-links/${encodeURIComponent(id)}`);
    if (!res.ok || !res.data || !res.data.link) {
      showShareError(extractApiErrorList(res));
      return;
    }

    const link = res.data.link;
    const logs = Array.isArray(res.data.recentAccessLogs) ? res.data.recentAccessLogs : [];
    const meta = byId('share-detail-meta');
    if (meta) {
      while (meta.firstChild) meta.removeChild(meta.firstChild);
      appendMetaRow(meta, '表示名', link.displayName || '-');
      appendMetaRow(meta, 'ステータス', formatStatusMeta(link.status).label);
      appendMetaRow(meta, '種別', formatShareTypeLabel(link.shareType));
      appendMetaRow(meta, '共有トークン', `${link.tokenPrefix || ''}...`);
      appendMetaRow(meta, 'オーナーユーザー', link.ownerUsername || '-');
      appendMetaRow(meta, '対象形式', Number(link.fileCount || 1) > 1 ? (link.bundleAsZip ? `複数ファイル (${link.fileCount} 件 / ZIP まとめ)` : `複数ファイル (${link.fileCount} 件 / 個別)`) : '単一');
      appendMetaRow(meta, '仮想パス', formatVirtualPathSummary(link));
      if (Array.isArray(link.virtualPaths) && link.virtualPaths.length > 1) {
        const listWrap = document.createElement('div');
        listWrap.className = 'share-meta-item share-form-row-full';
        const listLabel = document.createElement('div');
        listLabel.className = 'share-meta-label';
        listLabel.textContent = '全対象仮想パス';
        const ul = document.createElement('ul');
        ul.className = 'share-detail-paths-list';
        link.virtualPaths.forEach(vp => {
          const li = document.createElement('li');
          li.textContent = vp;
          ul.appendChild(li);
        });
        listWrap.appendChild(listLabel);
        listWrap.appendChild(ul);
        meta.appendChild(listWrap);
      }
      appendMetaRow(meta, 'パスワード保護', link.hasPassword ? 'あり' : 'なし');
      appendMetaRow(meta, '利用回数', formatUsageText(link));
      appendMetaRow(meta, '有効期限', formatDisplayDateTime(link.expiresAtUtc));
      appendMetaRow(meta, '作成者', link.createdByAdminUsername || '-');
      appendMetaRow(meta, '作成日時', formatDisplayDateTime(link.createdAtUtc));
      appendMetaRow(meta, '管理者メモ', link.note || '-');
    }

    const tbody = byId('share-detail-logs-tbody');
    const emptyEl = byId('share-detail-logs-empty');
    if (tbody) {
      while (tbody.firstChild) tbody.removeChild(tbody.firstChild);
      logs.forEach(log => {
        const tr = document.createElement('tr');
        tr.appendChild(createLabeledCell('日時', formatDisplayDateTime(log.accessedAtUtc)));
        tr.appendChild(createLabeledCell('接続元 IP', log.clientIp || '-'));
        tr.appendChild(createLabeledCell('操作', formatActionLabel(log.action)));
        const fnTd = createLabeledCell('ファイル名', log.fileName || '-');
        fnTd.className = 'share-wrap-cell';
        tr.appendChild(fnTd);
        tr.appendChild(createLabeledCell('転送サイズ', log.bytesTransferred > 0 ? formatBytes(log.bytesTransferred) : '-'));
        const resultText = log.succeeded ? '成功' : (log.failureReason ? `失敗 (${log.failureReason})` : '失敗');
        const resTd = createLabeledCell('結果', resultText);
        resTd.className = log.succeeded ? 'share-log-ok' : 'share-log-fail';
        tr.appendChild(resTd);
        tbody.appendChild(tr);
      });
    }
    if (emptyEl) emptyEl.classList.toggle('hidden', logs.length > 0);
    byId('share-detail-modal')?.classList.remove('hidden');
  }

  /**
   * [closeShareDetailModal] 詳細モーダルを閉じます。
   * @returns {void} なし
   */
  function closeShareDetailModal() {
    byId('share-detail-modal')?.classList.add('hidden');
  }

  /**
   * [initShareLinksUi] SCR-046 関連ボタン・フィルター・モーダルのイベントを結線します。
   * @returns {void} なし
   */
  function initShareLinksUi() {
    const navBtn = byId('nav-btn-scr046');
    if (navBtn) {
      navBtn.addEventListener('click', () => {
        showScreen('SCR-046');
        void loadShareLinksScreen();
      });
    }

    byId('btn-share-links-reload')?.addEventListener('click', () => void loadShareLinksScreen());
    byId('btn-share-links-create')?.addEventListener('click', () => void openShareCreateModal());
    byId('btn-share-goto-settings-sec11')?.addEventListener('click', () => {
      if (typeof jumpToSettingsSection === 'function') {
        jumpToSettingsSection('scr040-sec-11');
      }
    });
    byId('share-links-status-filter')?.addEventListener('change', () => renderShareLinksTable());
    byId('btn-share-links-confirm-cancel')?.addEventListener('click', () => hideInlineConfirm());
    byId('btn-share-links-confirm-ok')?.addEventListener('click', () => {
      if (typeof pendingConfirmAction === 'function') {
        const fn = pendingConfirmAction;
        pendingConfirmAction = null;
        void fn();
      }
    });

    byId('share-create-type')?.addEventListener('change', () => syncCreateFormFields());
    byId('share-create-owner')?.addEventListener('change', () => {
      selectedDownloadPaths = [];
      renderSelectedDownloadPaths();
      vfsCurrentPath = '/';
      if (vfsBrowserOpen) void loadVfsBrowser('/');
    });
    byId('btn-share-add-path')?.addEventListener('click', () => {
      const inp = byId('share-create-vpath');
      if (!inp) return;
      addDownloadPath(inp.value);
      inp.value = '';
    });
    byId('btn-share-vfs-browse-toggle')?.addEventListener('click', () => {
      vfsBrowserOpen = !vfsBrowserOpen;
      byId('share-vfs-browser-panel')?.classList.toggle('hidden', !vfsBrowserOpen);
      if (vfsBrowserOpen) void loadVfsBrowser(vfsCurrentPath || '/');
    });
    byId('btn-share-vfs-up')?.addEventListener('click', () => {
      if (vfsParentPath) void loadVfsBrowser(vfsParentPath);
    });
    byId('btn-share-vfs-reload')?.addEventListener('click', () => void loadVfsBrowser(vfsCurrentPath || '/'));
    byId('btn-share-vfs-select-dir')?.addEventListener('click', () => {
      const inp = byId('share-create-vpath');
      if (inp) inp.value = vfsCurrentPath || '/';
    });
    byId('share-create-expiry-mode')?.addEventListener('change', () => syncCreateFormFields());
    byId('btn-share-create-cancel')?.addEventListener('click', () => closeShareCreateModal());
    byId('btn-share-create-submit')?.addEventListener('click', () => void submitShareCreate());
    byId('btn-share-created-done')?.addEventListener('click', () => closeShareCreateModal());
    byId('btn-share-created-url-copy')?.addEventListener('click', async () => {
      const url = byId('share-created-url-input')?.value || '';
      const msgEl = byId('share-created-copy-msg');
      if (!url) return;
      const ok = typeof copyTextWithFeedback === 'function' ? await copyTextWithFeedback(url) : false;
      if (msgEl) {
        msgEl.textContent = ok
          ? '共有 URL をクリップボードにコピーしました。'
          : '自動コピーに失敗しました。入力欄を選択して手動でコピーしてください。';
      }
    });

    byId('btn-share-detail-close')?.addEventListener('click', () => closeShareDetailModal());
  }

  window.loadShareLinksScreen = loadShareLinksScreen;
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initShareLinksUi);
  } else {
    initShareLinksUi();
  }
})();

