/**
 * @file certificates-auto-reload.js
 * @description 手動インポート TLS 証明書のファイル監視による自動更新 UI（入力欄・一覧表示・編集モーダル・即時確認）
 * @author momo-i
 * @created 2026-12-29
 * @updated 2026-12-29
 */

let editingAutoReloadCertId = null;

/**
 * [toggleManualCertAutoReloadFields] 手動インポートタブのファイル監視入力欄表示をチェック状態に応じて切り替えます。
 * @returns {void} なし
 */
function toggleManualCertAutoReloadFields() {
  const chk = document.getElementById('c-auto-reload-enabled');
  const box = document.getElementById('c-auto-reload-fields');
  if (!chk || !box) return;
  box.classList.toggle('hidden', !chk.checked);
}

/**
 * [getManualCertAutoReloadPayload] 手動インポートフォームからファイル監視自動更新設定ペイロードを取得します。
 * @returns {{autoReloadEnabled: boolean, sourceCertFilePath: string|null, sourceKeyFilePath: string|null}} 設定ペイロード
 */
function getManualCertAutoReloadPayload() {
  const enabled = !!document.getElementById('c-auto-reload-enabled')?.checked;
  const certPath = (document.getElementById('c-source-cert-path')?.value || '').trim();
  const keyPath = (document.getElementById('c-source-key-path')?.value || '').trim();
  return {
    autoReloadEnabled: enabled,
    sourceCertFilePath: enabled && certPath ? certPath : (certPath || null),
    sourceKeyFilePath: enabled && keyPath ? keyPath : (keyPath || null),
  };
}

/**
 * [validateCertAutoReloadInputs] 自動更新有効時の証明書・秘密鍵監視ファイルパスをクライアント側で事前検証します。
 * @param {boolean} enabled - 自動更新有効フラグ
 * @param {string} certPath - 証明書ファイルパス
 * @param {string} keyPath - 秘密鍵ファイルパス
 * @returns {string[]} エラーメッセージ一覧（正常時は空配列）
 */
function validateCertAutoReloadInputs(enabled, certPath, keyPath) {
  const errors = [];
  if (!enabled) return errors;
  if (!certPath) {
    errors.push('ファイル監視による自動更新を有効にする場合は証明書ファイルパスを指定してください。');
  }
  if (!keyPath) {
    errors.push('ファイル監視による自動更新を有効にする場合は秘密鍵ファイルパスを指定してください。');
  }
  return errors;
}

/**
 * [validateManualCertAutoReloadInputs] 手動インポートフォームのファイル監視入力欄を検証します。
 * @returns {string[]} エラーメッセージ一覧
 */
function validateManualCertAutoReloadInputs() {
  const p = getManualCertAutoReloadPayload();
  return validateCertAutoReloadInputs(p.autoReloadEnabled, p.sourceCertFilePath || '', p.sourceKeyFilePath || '');
}

/**
 * [resetManualCertAutoReloadInputs] 手動インポート成功後にファイル監視入力欄を初期化します。
 * @returns {void} なし
 */
function resetManualCertAutoReloadInputs() {
  const chk = document.getElementById('c-auto-reload-enabled');
  const certEl = document.getElementById('c-source-cert-path');
  const keyEl = document.getElementById('c-source-key-path');
  if (chk) chk.checked = false;
  if (certEl) certEl.value = '';
  if (keyEl) keyEl.value = '';
  toggleManualCertAutoReloadFields();
}

/**
 * [createTextElement] 指定タグとクラス名・textContent で安全な DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} className - CSS クラス名
 * @param {string} text - 表示テキスト
 * @returns {HTMLElement} 生成された要素
 */
function createTextElement(tag, className, text) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  el.textContent = text;
  return el;
}

/**
 * [enhanceCertTableWithAutoReloadUi] 証明書一覧テーブルの手動インポート行へファイル監視状態表示と操作ボタンを安全に追記します。
 * @param {Array<object>} items - CertificateDetailDto 配列
 * @returns {void} なし
 * @note XSS 防止のため DOM 生成は createElement と textContent のみを使用し、イベントは addEventListener で登録します。
 */
function enhanceCertTableWithAutoReloadUi(items) {
  if (typeof applyCertFileBrowserRbacState === 'function') {
    applyCertFileBrowserRbacState();
  }
  const tbody = document.getElementById('cert-tbody');
  if (!tbody || !Array.isArray(items)) return;

  items.forEach(c => {
    if (!c || c.sourceType === 'Acme' || !c.id) return;
    const tr = tbody.querySelector(`tr[data-cert-id="${CSS.escape(String(c.id))}"]`);
    if (!tr) return;

    const methodTd = tr.querySelector('td[data-label="取得方式"]');
    if (methodTd) {
      const infoWrap = createTextElement('div', 'cert-autoreload-meta', '');
      const badgeClass = c.autoReloadEnabled
        ? 'cert-autoreload-badge cert-autoreload-badge-on'
        : 'cert-autoreload-badge cert-autoreload-badge-off';
      const badgeText = c.autoReloadEnabled
        ? 'ファイル監視: 有効 (6時間 / 期限24時間以内10分)'
        : 'ファイル監視: 無効';
      infoWrap.appendChild(createTextElement('div', badgeClass, badgeText));

      if (c.sourceCertFilePath) {
        infoWrap.appendChild(createTextElement('div', 'cert-autoreload-path', `証明書: ${c.sourceCertFilePath}`));
      }
      if (c.sourceKeyFilePath) {
        infoWrap.appendChild(createTextElement('div', 'cert-autoreload-path', `秘密鍵: ${c.sourceKeyFilePath}`));
      }
      if (c.lastAutoReloadCheckAtUtc) {
        const dt = typeof formatDisplayDateTime === 'function'
          ? formatDisplayDateTime(c.lastAutoReloadCheckAtUtc, 'datetime-sec')
          : c.lastAutoReloadCheckAtUtc;
        infoWrap.appendChild(createTextElement('div', 'cert-autoreload-time', `最終確認: ${dt}`));
      }
      if (c.lastAutoReloadError) {
        infoWrap.appendChild(createTextElement('div', 'cert-autoreload-error-text', `直近エラー: ${c.lastAutoReloadError}`));
      }
      methodTd.appendChild(infoWrap);
    }

    if (c.status === 'Revoked') return;
    const opTd = tr.querySelector('td[data-label="操作"]');
    const btnGroup = opTd ? (opTd.firstElementChild || opTd) : null;
    if (!btnGroup) return;

    const editBtn = createTextElement('button', 'small cert-autoreload-action-btn', '自動更新設定');
    editBtn.type = 'button';
    editBtn.addEventListener('click', () => openCertAutoReloadModal(c));
    btnGroup.appendChild(editBtn);

    if (c.sourceCertFilePath && c.sourceKeyFilePath) {
      const checkBtn = createTextElement('button', 'small cert-autoreload-action-btn', '今すぐファイルを確認');
      checkBtn.type = 'button';
      checkBtn.addEventListener('click', () => checkCertAutoReloadNow(c.id, checkBtn));
      btnGroup.appendChild(checkBtn);
    }
  });
}

/**
 * [showCertAutoReloadModalError] 自動更新設定モーダル内のエラー表示枠を更新します。
 * @param {string|string[]} errors - エラーメッセージ（空で非表示）
 * @returns {void} なし
 */
function showCertAutoReloadModalError(errors) {
  const box = document.getElementById('cert-autoreload-modal-error');
  if (!box) return;
  while (box.firstChild) {
    box.removeChild(box.firstChild);
  }
  const list = (Array.isArray(errors) ? errors : [errors])
    .map(x => String(x || '').trim())
    .filter(Boolean);
  if (list.length === 0) {
    box.classList.add('hidden');
    return;
  }
  list.forEach(msg => {
    box.appendChild(createTextElement('div', '', `・${msg}`));
  });
  box.classList.remove('hidden');
}

/**
 * [openCertAutoReloadModal] 対象手動インポート証明書のファイル監視自動更新設定モーダルを開きます。
 * @param {object} cert - 証明書詳細 DTO
 * @returns {void} なし
 */
function openCertAutoReloadModal(cert) {
  editingAutoReloadCertId = cert.id;
  const targetName = document.getElementById('cert-autoreload-target-name');
  const chk = document.getElementById('cert-autoreload-edit-enabled');
  const certInput = document.getElementById('cert-autoreload-edit-cert-path');
  const keyInput = document.getElementById('cert-autoreload-edit-key-path');
  if (targetName) targetName.textContent = cert.name || '-';
  if (chk) chk.checked = !!cert.autoReloadEnabled;
  if (certInput) certInput.value = cert.sourceCertFilePath || '';
  if (keyInput) keyInput.value = cert.sourceKeyFilePath || '';
  showCertAutoReloadModalError([]);
  document.getElementById('cert-autoreload-modal')?.classList.remove('hidden');
}

/**
 * [closeCertAutoReloadModal] ファイル監視自動更新設定モーダルを閉じます。
 * @returns {void} なし
 */
function closeCertAutoReloadModal() {
  editingAutoReloadCertId = null;
  showCertAutoReloadModalError([]);
  document.getElementById('cert-autoreload-modal')?.classList.add('hidden');
}

/**
 * [saveCertAutoReloadSettings] モーダルで編集したファイル監視設定を管理 API へ保存します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveCertAutoReloadSettings() {
  if (!editingAutoReloadCertId) return;
  const enabled = !!document.getElementById('cert-autoreload-edit-enabled')?.checked;
  const certPath = (document.getElementById('cert-autoreload-edit-cert-path')?.value || '').trim();
  const keyPath = (document.getElementById('cert-autoreload-edit-key-path')?.value || '').trim();
  const errs = validateCertAutoReloadInputs(enabled, certPath, keyPath);
  if (errs.length > 0) {
    showCertAutoReloadModalError(errs);
    return;
  }

  const saveBtn = document.getElementById('btn-cert-autoreload-save');
  if (saveBtn) saveBtn.disabled = true;
  try {
    const r = await api(`/api/v1/certificates/${encodeURIComponent(editingAutoReloadCertId)}/auto-reload`, 'PUT', {
      autoReloadEnabled: enabled,
      sourceCertFilePath: certPath || null,
      sourceKeyFilePath: keyPath || null,
    });
    if (!r.ok) {
      showCertAutoReloadModalError(extractApiErrorList(r));
      return;
    }
    closeCertAutoReloadModal();
    showCertFeedback('証明書のファイル監視による自動更新設定を保存しました。', false);
    await loadCerts({ skipDraftLoad: true });
  } finally {
    if (saveBtn) saveBtn.disabled = false;
  }
}

/**
 * [checkCertAutoReloadNow] 指定された手動インポート証明書の監視ファイルを即時確認・安全検証して更新を試行します。
 * @param {string} certId - 証明書 ID
 * @param {HTMLButtonElement} [triggerBtn] - 押下元ボタン（処理中無効化用）
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function checkCertAutoReloadNow(certId, triggerBtn) {
  if (triggerBtn) {
    triggerBtn.disabled = true;
    triggerBtn.textContent = '確認中...';
  }
  try {
    const r = await api(`/api/v1/certificates/${encodeURIComponent(certId)}/auto-reload/check`, 'POST', {});
    if (!r.ok) {
      showCertFeedback(extractApiError(r) || '監視ファイルの確認に失敗しました。', true);
      return;
    }
    const d = r.data || {};
    const hasErr = !d.reloaded && !d.skipped;
    showCertFeedback(d.message || '監視ファイルの確認が完了しました。', hasErr);
    if (d.managementCertSwitched) {
      showManagementTlsReloadNotice();
    }
    await loadCerts({ skipDraftLoad: true, preserveManagementReloadBanner: !!d.managementCertSwitched });
  } finally {
    if (triggerBtn) {
      triggerBtn.disabled = false;
      triggerBtn.textContent = '今すぐファイルを確認';
    }
  }
}

/**
 * [bindCertAutoReloadUi] SCR-041 ファイル監視 UI のイベントリスナーを初期化します。
 * @returns {void} なし
 */
function bindCertAutoReloadUi() {
  const chk = document.getElementById('c-auto-reload-enabled');
  if (chk && !chk.dataset.boundAutoReload) {
    chk.dataset.boundAutoReload = '1';
    chk.addEventListener('change', toggleManualCertAutoReloadFields);
  }
  const cancelBtn = document.getElementById('btn-cert-autoreload-cancel');
  if (cancelBtn && !cancelBtn.dataset.boundAutoReload) {
    cancelBtn.dataset.boundAutoReload = '1';
    cancelBtn.addEventListener('click', closeCertAutoReloadModal);
  }
  const saveBtn = document.getElementById('btn-cert-autoreload-save');
  if (saveBtn && !saveBtn.dataset.boundAutoReload) {
    saveBtn.dataset.boundAutoReload = '1';
    saveBtn.addEventListener('click', saveCertAutoReloadSettings);
  }
  toggleManualCertAutoReloadFields();
}

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', bindCertAutoReloadUi);
} else {
  bindCertAutoReloadUi();
}

