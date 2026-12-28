/**
 * @file share-public.js
 * @description 外部利用者向け公開共有ページ (/share/{token}) の情報取得・パスワード認証・送受信制御
 * @author momo-i
 * @created 2026-12-28
 * @updated 2026-12-28
 */

(function () {
  'use strict';

  const GENERIC_INVALID_MESSAGE = 'この共有リンクは無効、有効期限切れ、または利用上限に達しています。';
  const TOKEN_PATH_REGEX = /^\/share\/([A-Za-z0-9_-]{32,128})$/;

  let shareToken = '';
  let currentInfo = null;
  let selectedFile = null;
  let isUploading = false;
  let isDownloadStarting = false;
  let isInfoLoading = false;
  let lastInfoLoadedAtMs = 0;
  let refreshTimerId = null;
  let downloadCooldownTimerId = null;

  /**
   * [byId] 指定 ID の DOM 要素を取得します。
   * @param {string} id - 要素 ID
   * @returns {HTMLElement|null} 対象要素
   */
  function byId(id) {
    return document.getElementById(id);
  }

  /**
   * [setHidden] 要素の hidden クラスを切り替えます。
   * @param {HTMLElement|null} el - 対象要素
   * @param {boolean} hidden - 非表示にする場合は true
   * @returns {void} なし
   */
  function setHidden(el, hidden) {
    if (el) el.classList.toggle('hidden', !!hidden);
  }

  /**
   * [setAlert] 指定されたメッセージ領域にテキストを安全に表示または非表示にします。
   * @param {string} id - メッセージ要素 ID
   * @param {string} message - 表示する文言（空文字時は非表示）
   * @returns {void} なし
   */
  function setAlert(id, message) {
    const el = byId(id);
    if (!el) return;
    const text = String(message || '').trim();
    el.textContent = text;
    setHidden(el, text.length === 0);
  }

  /**
   * [showOnlyPanel] 指定されたパネルのみを表示し、他パネルを非表示にします。
   * @param {string} panelId - 表示するパネル ID
   * @returns {void} なし
   */
  function showOnlyPanel(panelId) {
    const panels = ['share-loading', 'share-error', 'share-auth-panel', 'share-download-panel', 'share-upload-panel'];
    panels.forEach(id => setHidden(byId(id), id !== panelId));
  }

  /**
   * [showInvalidState] 内部詳細を露出せず汎用無効メッセージを表示します。
   * @param {string} [message] - 表示文言（省略時は汎用文言）
   * @returns {void} なし
   */
  function showInvalidState(message) {
    currentInfo = null;
    const msgEl = byId('share-error-message');
    if (msgEl) msgEl.textContent = message || GENERIC_INVALID_MESSAGE;
    showOnlyPanel('share-error');
  }

  /**
   * [formatBytes] バイト数を人間が読みやすい単位へ整形します。
   * @param {number|null|undefined} bytes - バイト数
   * @returns {string} 整形済みサイズ文字列
   */
  function formatBytes(bytes) {
    if (typeof bytes !== 'number' || !Number.isFinite(bytes) || bytes < 0) return '-';
    if (bytes < 1024) return `${bytes} B`;
    const units = ['KB', 'MB', 'GB', 'TB'];
    let value = bytes / 1024;
    let idx = 0;
    while (value >= 1024 && idx < units.length - 1) {
      value /= 1024;
      idx += 1;
    }
    return `${value.toFixed(value >= 100 ? 0 : value >= 10 ? 1 : 2)} ${units[idx]}`;
  }

  /**
   * [formatLocalDateTime] ISO 日時文字列をブラウザーのローカル日時文字列へ変換します。
   * @param {string|null|undefined} isoText - ISO-8601 日時文字列
   * @returns {string} ローカル日時文字列
   */
  function formatLocalDateTime(isoText) {
    if (!isoText) return '-';
    const date = new Date(isoText);
    if (Number.isNaN(date.getTime())) return '-';
    return date.toLocaleString();
  }

  /**
   * [formatRemainingUses] 残り利用回数を表示文字列へ変換します。
   * @param {number|null|undefined} remainingUses - 残り回数（null/undefined は無制限）
   * @returns {string} 表示用文字列
   */
  function formatRemainingUses(remainingUses) {
    if (remainingUses === null || remainingUses === undefined) return '無制限';
    return `${Math.max(0, Number(remainingUses))} 回`;
  }

  /**
   * [extractTokenFromPath] URL パス (/share/{token}) から共有トークンを安全に抽出します。
   * @returns {string} 抽出されたトークン（不正時は空文字）
   */
  function extractTokenFromPath() {
    const match = TOKEN_PATH_REGEX.exec(window.location.pathname || '');
    return match ? match[1] : '';
  }

  /**
   * [buildApiUrl] 公開共有 API エンドポイント URL を構築します。
   * @param {string} suffix - エンドポイント末尾（info / verify / download / upload）
   * @returns {string} 相対 API URL
   */
  function buildApiUrl(suffix) {
    return `/api/public/shares/${encodeURIComponent(shareToken)}/${suffix}`;
  }

  /**
   * [safeParseError] JSON エラー応答からエラーメッセージ文字列を安全に抽出します。
   * @param {string} rawText - 応答本文
   * @returns {string} 抽出されたエラー文言（存在しない場合は空文字）
   */
  function safeParseError(rawText) {
    if (!rawText) return '';
    try {
      const obj = JSON.parse(rawText);
      if (obj && typeof obj.error === 'string') return obj.error.trim();
    } catch {
      // 非 JSON 応答時は空文字を返却
    }
    return '';
  }

  /**
   * [renderInfo] /info API 応答に応じて認証・ダウンロード・アップロードの各画面を描画します。
   * @param {object} data - PublicShareInfoResponse JSON
   * @returns {void} なし
   */
  function renderInfo(data) {
    currentInfo = data;
    if (!data || typeof data !== 'object') {
      showInvalidState();
      return;
    }

    if (data.requiresPassword && !data.isVerified) {
      setAlert('share-auth-error', '');
      showOnlyPanel('share-auth-panel');
      const pw = byId('share-password-input');
      if (pw) pw.focus();
      return;
    }

    if (data.shareType === 'download') {
      const nameEl = byId('share-dl-name');
      const countRow = byId('share-dl-file-count-row');
      const countEl = byId('share-dl-file-count');
      const sizeLabelEl = byId('share-dl-size-label');
      const sizeEl = byId('share-dl-size');
      const expEl = byId('share-dl-expires');
      const remEl = byId('share-dl-remaining');
      const listWrap = byId('share-dl-file-list-wrap');
      const listEl = byId('share-dl-file-list');
      const btn = byId('share-dl-btn');

      const files = Array.isArray(data.files) ? data.files : [];
      const fileCount = typeof data.fileCount === 'number' && data.fileCount > 0 ? data.fileCount : (files.length || 1);
      const isMulti = fileCount > 1;
      const isZip = isMulti && !!data.bundleAsZip;
      const totalSize = typeof data.totalSizeBytes === 'number' ? data.totalSizeBytes : data.fileSizeBytes;
      const exhausted = data.remainingUses === 0;

      if (nameEl) nameEl.textContent = data.displayName || '共有ファイル';
      setHidden(countRow, !isMulti);
      if (countEl) countEl.textContent = `${fileCount} 件`;
      if (sizeLabelEl) sizeLabelEl.textContent = isMulti ? '合計サイズ' : 'ファイルサイズ';
      if (sizeEl) sizeEl.textContent = formatBytes(totalSize);
      if (expEl) expEl.textContent = formatLocalDateTime(data.expiresAtUtc);
      if (remEl) remEl.textContent = formatRemainingUses(data.remainingUses);

      if (listEl) {
        while (listEl.firstChild) listEl.removeChild(listEl.firstChild);
        if (isMulti && files.length > 0) {
          files.forEach(item => {
            const li = document.createElement('li');
            li.className = 'share-file-item';

            const meta = document.createElement('div');
            meta.className = 'share-file-item-meta';
            const fn = document.createElement('span');
            fn.className = 'share-file-item-name';
            fn.textContent = item.fileName || '-';
            const sz = document.createElement('span');
            sz.className = 'share-file-item-size';
            sz.textContent = formatBytes(item.sizeBytes);
            meta.appendChild(fn);
            meta.appendChild(sz);
            li.appendChild(meta);

            if (!isZip) {
              const dlItemBtn = document.createElement('button');
              dlItemBtn.type = 'button';
              dlItemBtn.className = 'share-btn share-btn-primary share-file-dl-btn';
              dlItemBtn.textContent = 'ダウンロード';
              dlItemBtn.disabled = exhausted;
              dlItemBtn.addEventListener('click', () => void triggerDownload(item.index, dlItemBtn));
              li.appendChild(dlItemBtn);
            }

            listEl.appendChild(li);
          });
        }
      }
      setHidden(listWrap, !(isMulti && files.length > 0));

      if (btn) {
        setHidden(btn, isMulti && !isZip);
        btn.textContent = isZip ? 'まとめてダウンロード (.zip)' : 'ファイルをダウンロード';
        btn.disabled = exhausted;
      }

      showOnlyPanel('share-download-panel');
      return;
    }

    if (data.shareType === 'upload') {
      const nameEl = byId('share-ul-name');
      const maxEl = byId('share-ul-max-size');
      const expEl = byId('share-ul-expires');
      const remEl = byId('share-ul-remaining');
      if (nameEl) nameEl.textContent = data.displayName || 'アップロード先';
      if (maxEl) maxEl.textContent = formatBytes(data.maxUploadSizeBytes);
      if (expEl) expEl.textContent = formatLocalDateTime(data.expiresAtUtc);
      if (remEl) remEl.textContent = formatRemainingUses(data.remainingUses);
      updateUploadButtonState();
      showOnlyPanel('share-upload-panel');
      return;
    }

    showInvalidState();
  }

  /**
   * [loadInfo] 公開共有リンクのメタ情報を取得し画面状態を更新します。
   * @param {object} [options] - 更新オプション（preserveFeedback / force）
   * @returns {Promise<object|null>} 取得した情報オブジェクト（失敗時は null）
   */
  async function loadInfo(options) {
    const preserveFeedback = !!(options && options.preserveFeedback);
    const force = !!(options && options.force);
    if (isInfoLoading && !force) {
      return currentInfo;
    }

    if (!preserveFeedback) {
      setAlert('share-dl-feedback', '');
      setAlert('share-dl-error', '');
      setAlert('share-ul-feedback', '');
      setAlert('share-ul-error', '');
    }

    isInfoLoading = true;
    try {
      const resp = await fetch(buildApiUrl('info'), {
        method: 'GET',
        credentials: 'same-origin',
        cache: 'no-store'
      });

      if (resp.status === 404 || resp.status === 410) {
        showInvalidState();
        return null;
      }

      if (resp.status === 403) {
        showInvalidState('この接続元 IP アドレスからは共有リンクにアクセスできません。');
        return null;
      }

      if (!resp.ok) {
        showInvalidState();
        return null;
      }

      const data = await resp.json();
      lastInfoLoadedAtMs = Date.now();
      renderInfo(data);
      return data;
    } catch {
      showInvalidState();
      return null;
    } finally {
      isInfoLoading = false;
    }
  }

  /**
   * [handleVerifySubmit] パスワード認証フォーム送信を処理し、検証成功後に /info を再取得します。
   * @param {SubmitEvent} event - submit イベント
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function handleVerifySubmit(event) {
    event.preventDefault();
    const input = byId('share-password-input');
    const submitBtn = byId('share-auth-submit');
    const password = input ? input.value : '';
    setAlert('share-auth-error', '');

    if (!password) {
      setAlert('share-auth-error', 'パスワードを入力してください。');
      return;
    }

    if (submitBtn) submitBtn.disabled = true;
    try {
      const resp = await fetch(buildApiUrl('verify'), {
        method: 'POST',
        credentials: 'same-origin',
        cache: 'no-store',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ password })
      });

      if (resp.ok) {
        if (input) input.value = '';
        await loadInfo();
        return;
      }

      const bodyText = await resp.text();
      const apiMsg = safeParseError(bodyText);
      if (resp.status === 429) {
        setAlert('share-auth-error', apiMsg || 'パスワード認証に連続して失敗したため、一時的にロックされています。しばらくしてから再度お試しください。');
      } else if (resp.status === 401) {
        setAlert('share-auth-error', apiMsg || 'パスワードが正しくありません。');
      } else if (resp.status === 404 || resp.status === 410) {
        showInvalidState();
      } else {
        setAlert('share-auth-error', apiMsg || '認証処理に失敗しました。');
      }
    } catch {
      setAlert('share-auth-error', '通信エラーが発生しました。接続状態を確認して再度お試しください。');
    } finally {
      if (submitBtn) submitBtn.disabled = false;
    }
  }

  /**
   * [triggerDownload] 事前状態確認のうえで単一ファイル・ZIP まとめ・個別ファイルのダウンロードを開始します。
   * @param {number|null} fileIndex - 個別ダウンロード時のファイルインデックス（全体または単一時は null）
   * @param {HTMLButtonElement|null} btn - 操作元ボタン
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function triggerDownload(fileIndex, btn) {
    if (isDownloadStarting) return;
    isDownloadStarting = true;
    setAlert('share-dl-error', '');
    setAlert('share-dl-feedback', '');
    if (btn) btn.disabled = true;

    let started = false;
    try {
      const latest = currentInfo || await loadInfo({ preserveFeedback: true, force: true });
      if (!latest) return;
      if (latest.requiresPassword && !latest.isVerified) {
        setAlert('share-auth-error', '認証の有効期限が切れました。再度パスワードを入力してください。');
        return;
      }
      if (latest.remainingUses === 0) {
        setAlert('share-dl-error', '利用回数の上限に達しているためダウンロードできません。');
        return;
      }

      const downloadUrl = fileIndex !== null && fileIndex !== undefined
        ? `${buildApiUrl('download')}?fileIndex=${encodeURIComponent(String(fileIndex))}`
        : buildApiUrl('download');

      const link = document.createElement('a');
      link.href = downloadUrl;
      link.setAttribute('download', '');
      link.rel = 'noopener noreferrer';
      link.className = 'hidden';
      document.body.appendChild(link);
      link.click();
      document.body.removeChild(link);
      started = true;

      setAlert('share-dl-feedback', 'ダウンロードを開始しました。完了後に残り利用回数が更新されます。');
      if (refreshTimerId !== null) window.clearTimeout(refreshTimerId);
      refreshTimerId = window.setTimeout(() => {
        refreshTimerId = null;
        void loadInfo({ preserveFeedback: true });
      }, 3000);
    } finally {
      if (started) {
        if (downloadCooldownTimerId !== null) window.clearTimeout(downloadCooldownTimerId);
        downloadCooldownTimerId = window.setTimeout(() => {
          downloadCooldownTimerId = null;
          isDownloadStarting = false;
          if (btn && currentInfo && currentInfo.remainingUses !== 0) {
            btn.disabled = false;
          }
        }, 1000);
      } else {
        isDownloadStarting = false;
        if (btn && currentInfo && currentInfo.remainingUses !== 0) {
          btn.disabled = false;
        }
      }
    }
  }

  /**
   * [handleDownloadClick] メインダウンロードボタン押下時のハンドラです。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function handleDownloadClick() {
    await triggerDownload(null, byId('share-dl-btn'));
  }

  /**
   * [updateUploadButtonState] 選択ファイル・上限サイズ・残り回数・送信中フラグに応じてアップロード操作の活性状態を更新します。
   * @returns {void} なし
   */
  function updateUploadButtonState() {
    const ulBtn = byId('share-ul-btn');
    const pickBtn = byId('share-file-pick-btn');
    const fileInput = byId('share-file-input');
    const exhausted = !!(currentInfo && currentInfo.remainingUses === 0);
    const overLimit = !!(selectedFile && currentInfo && typeof currentInfo.maxUploadSizeBytes === 'number' && selectedFile.size > currentInfo.maxUploadSizeBytes);
    if (pickBtn) pickBtn.disabled = isUploading || exhausted;
    if (fileInput) fileInput.disabled = isUploading || exhausted;
    if (ulBtn) ulBtn.disabled = isUploading || exhausted || !selectedFile || overLimit;
  }

  /**
   * [setSelectedFile] 単一選択されたファイルを検証して表示状態へ反映します。
   * @param {File|null} file - 選択されたファイル
   * @returns {void} なし
   */
  function setSelectedFile(file) {
    setAlert('share-ul-error', '');
    setAlert('share-ul-feedback', '');
    const label = byId('share-selected-file');

    if (!file) {
      selectedFile = null;
      if (label) label.textContent = '選択中のファイル: なし';
      updateUploadButtonState();
      return;
    }

    selectedFile = file;
    if (label) {
      label.textContent = `選択中のファイル: ${file.name} (${formatBytes(file.size)})`;
    }

    if (currentInfo && typeof currentInfo.maxUploadSizeBytes === 'number' && file.size > currentInfo.maxUploadSizeBytes) {
      setAlert('share-ul-error', `ファイルサイズが上限 (${formatBytes(currentInfo.maxUploadSizeBytes)}) を超えています。`);
    }

    updateUploadButtonState();
  }

  /**
   * [setProgress] アップロード進捗バーとパーセント表示を更新します。
   * @param {boolean} visible - 表示する場合は true
   * @param {number} percent - 進捗率 (0〜100)
   * @returns {void} なし
   */
  function setProgress(visible, percent) {
    const wrap = byId('share-upload-progress-wrap');
    const bar = byId('share-upload-progress');
    const text = byId('share-upload-progress-text');
    const clamped = Math.max(0, Math.min(100, Math.round(percent)));
    setHidden(wrap, !visible);
    if (bar) bar.value = clamped;
    if (text) text.textContent = `${clamped}%`;
  }

  /**
   * [handleUploadClick] XMLHttpRequest を用いて進捗表示付きで単一ファイルをアップロードします。
   * @returns {void} なし
   */
  function handleUploadClick() {
    if (isUploading || !selectedFile || !currentInfo) return;
    setAlert('share-ul-error', '');
    setAlert('share-ul-feedback', '');

    if (selectedFile.size > currentInfo.maxUploadSizeBytes) {
      setAlert('share-ul-error', `ファイルサイズが上限 (${formatBytes(currentInfo.maxUploadSizeBytes)}) を超えています。`);
      return;
    }

    isUploading = true;
    updateUploadButtonState();
    setProgress(true, 0);

    const formData = new FormData();
    formData.append('file', selectedFile);

    const xhr = new XMLHttpRequest();
    xhr.open('POST', buildApiUrl('upload'), true);
    xhr.withCredentials = true;

    xhr.upload.addEventListener('progress', ev => {
      if (ev.lengthComputable && ev.total > 0) {
        setProgress(true, (ev.loaded / ev.total) * 100);
      }
    });

    xhr.addEventListener('load', () => {
      isUploading = false;
      const apiMsg = safeParseError(xhr.responseText);

      if (xhr.status === 200 || xhr.status === 201) {
        setProgress(true, 100);
        const uploadedName = selectedFile ? selectedFile.name : 'ファイル';
        const fileInput = byId('share-file-input');
        if (fileInput) fileInput.value = '';
        setSelectedFile(null);
        setAlert('share-ul-feedback', `「${uploadedName}」はアップロード済みです。`);
        void loadInfo({ preserveFeedback: true });
        return;
      }

      setProgress(false, 0);
      if (xhr.status === 401) {
        void loadInfo();
        setAlert('share-auth-error', '認証の有効期限が切れました。再度パスワードを入力してください。');
      } else if (xhr.status === 404 || xhr.status === 410) {
        showInvalidState();
      } else if (xhr.status === 409) {
        setAlert('share-ul-error', apiMsg || '同名のファイルが既に存在するため上書きできません。');
      } else if (xhr.status === 413) {
        setAlert('share-ul-error', apiMsg || 'ファイルサイズが上限を超えているためアップロードできません。');
      } else if (xhr.status === 422) {
        setAlert('share-ul-error', apiMsg || 'セキュリティ検証またはウイルススキャンによりファイルが拒否されました。');
      } else {
        setAlert('share-ul-error', apiMsg || 'アップロードに失敗しました。');
      }
      updateUploadButtonState();
    });

    xhr.addEventListener('error', () => {
      isUploading = false;
      setProgress(false, 0);
      setAlert('share-ul-error', '通信エラーが発生しました。接続状態を確認して再度お試しください。');
      updateUploadButtonState();
    });

    xhr.send(formData);
  }

  /**
   * [bindEvents] 公開共有ページ内の各フォーム・ボタン・ドラッグ & ドロップ領域へイベントを登録します。
   * @returns {void} なし
   */
  function bindEvents() {
    const authForm = byId('share-auth-form');
    if (authForm) authForm.addEventListener('submit', ev => void handleVerifySubmit(ev));

    const dlBtn = byId('share-dl-btn');
    if (dlBtn) dlBtn.addEventListener('click', () => void handleDownloadClick());

    const pickBtn = byId('share-file-pick-btn');
    const fileInput = byId('share-file-input');
    if (pickBtn && fileInput) {
      pickBtn.addEventListener('click', () => fileInput.click());
      fileInput.addEventListener('change', () => {
        const files = fileInput.files;
        setSelectedFile(files && files.length > 0 ? files[0] : null);
      });
    }

    const dropzone = byId('share-dropzone');
    if (dropzone) {
      dropzone.addEventListener('dragover', ev => {
        ev.preventDefault();
        if (!isUploading) dropzone.classList.add('drag-over');
      });
      dropzone.addEventListener('dragleave', () => {
        dropzone.classList.remove('drag-over');
      });
      dropzone.addEventListener('drop', ev => {
        ev.preventDefault();
        dropzone.classList.remove('drag-over');
        if (isUploading) return;
        const files = ev.dataTransfer ? ev.dataTransfer.files : null;
        if (files && files.length > 0) {
          if (files.length > 1) {
            setAlert('share-ul-error', '一度に選択できるファイルは 1 件のみです。先頭のファイルを選択しました。');
          }
          setSelectedFile(files[0]);
        }
      });
    }

    const ulBtn = byId('share-ul-btn');
    if (ulBtn) ulBtn.addEventListener('click', () => handleUploadClick());

    window.addEventListener('focus', () => {
      if (!currentInfo || currentInfo.shareType !== 'download') return;
      if (isUploading || isDownloadStarting || isInfoLoading) return;
      if (Date.now() - lastInfoLoadedAtMs < 3000) return;
      void loadInfo({ preserveFeedback: true });
    });
  }

  document.addEventListener('DOMContentLoaded', () => {
    bindEvents();
    shareToken = extractTokenFromPath();
    if (!shareToken) {
      showInvalidState();
      return;
    }
    void loadInfo();
  });
})();

