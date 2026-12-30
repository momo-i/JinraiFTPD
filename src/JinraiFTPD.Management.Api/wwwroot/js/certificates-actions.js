/**
 * @file certificates-actions.js
 * @description 同一証明書上書き確認パネルおよび既定自己署名証明書への切替 UI（ゼロインライン・textContent 安全描画）
 * @author momo-i
 * @created 2026-12-30
 * @updated 2026-12-30
 */

let pendingManualCertDuplicate = null;

/**
 * [createCertActionEl] タグ名・クラス名・textContent のみで安全な DOM 要素を生成します。
 * @param {string} tag - HTML タグ名
 * @param {string} className - CSS クラス名
 * @param {string} text - 表示テキスト
 * @returns {HTMLElement} 生成された要素
 */
function createCertActionEl(tag, className, text) {
  const el = document.createElement(tag);
  if (className) el.className = className;
  if (text) el.textContent = text;
  return el;
}

/**
 * [clearElementChildren] 指定要素の子ノードをすべて安全に削除します。
 * @param {HTMLElement|null} el - クリア対象要素
 * @returns {void} なし
 */
function clearElementChildren(el) {
  if (!el) return;
  while (el.firstChild) {
    el.removeChild(el.firstChild);
  }
}

/**
 * [formatDuplicateCertActiveState] 重複検出された既存証明書の適用状態ラベルを返します。
 * @param {object} conflict - DuplicateCertificateConflictResponse 互換オブジェクト
 * @returns {string} 日本語状態文字列
 */
function formatDuplicateCertActiveState(conflict) {
  const tags = [];
  if (conflict?.isActiveForFtps) tags.push('FTPS 適用中');
  if (conflict?.isActiveForManagement) tags.push('管理画面適用中');
  return tags.length > 0 ? tags.join(' / ') : '待機中';
}

/**
 * [clearManualCertDuplicateConfirm] 手動インポートタブの同一証明書上書き確認パネルを閉じます。
 * @returns {void} なし
 */
function clearManualCertDuplicateConfirm() {
  pendingManualCertDuplicate = null;
  const box = document.getElementById('cert-manual-duplicate-confirm');
  if (!box) return;
  clearElementChildren(box);
  box.classList.add('hidden');
}

/**
 * [showManualCertDuplicateConfirm] 同一サムプリント検出時（HTTP 409）にインライン警告確認パネルを表示します。
 * @param {object} conflict - サーバー返却の DUPLICATE_CERTIFICATE 応答データ
 * @param {object} originalPayload - 再送元のアップロードリクエストペイロード
 * @returns {void} なし
 */
function showManualCertDuplicateConfirm(conflict, originalPayload) {
  const box = document.getElementById('cert-manual-duplicate-confirm');
  if (!box || !conflict) return;

  pendingManualCertDuplicate = { conflict, payload: originalPayload };
  clearElementChildren(box);

  const title = createCertActionEl(
    'div',
    'cert-duplicate-title',
    '同じ証明書 (サムプリント一致) がすでに登録されています。');
  const desc = createCertActionEl(
    'div',
    'cert-duplicate-desc',
    '既存の証明書を上書き更新しますか？適用中の場合は即座に再反映されます。');

  const meta = createCertActionEl('div', 'cert-duplicate-meta', '');
  const existingName = conflict.existingCertificateName || '(名称未設定)';
  const stateLabel = formatDuplicateCertActiveState(conflict);
  meta.appendChild(createCertActionEl('div', '', `既存登録名: ${existingName}`));
  meta.appendChild(createCertActionEl('div', '', `現在の適用状態: ${stateLabel}`));

  const existingCount = Number(conflict.existingChainCount) || 0;
  const incomingCount = Number(conflict.incomingChainCount) || 0;
  if (existingCount > 0 && incomingCount > 0) {
    meta.appendChild(createCertActionEl('div', '', `証明書チェーン枚数: ${existingCount} 枚 → ${incomingCount} 枚`));
  }

  const actions = createCertActionEl('div', 'cert-duplicate-actions', '');
  const overwriteBtn = createCertActionEl('button', 'primary cert-duplicate-btn', '既存の証明書を上書き更新する');
  overwriteBtn.id = 'btn-cert-duplicate-overwrite';
  overwriteBtn.type = 'button';
  overwriteBtn.addEventListener('click', () => confirmManualCertOverwrite(overwriteBtn));

  const cancelBtn = createCertActionEl('button', 'small cert-duplicate-btn', 'キャンセル');
  cancelBtn.id = 'btn-cert-duplicate-cancel';
  cancelBtn.type = 'button';
  cancelBtn.addEventListener('click', clearManualCertDuplicateConfirm);

  actions.appendChild(overwriteBtn);
  actions.appendChild(cancelBtn);

  box.appendChild(title);
  box.appendChild(desc);
  box.appendChild(meta);
  box.appendChild(actions);
  box.classList.remove('hidden');
}

/**
 * [confirmManualCertOverwrite] 同一証明書を上書き更新するフラグ付きで手動インポート API を再送信します。
 * @param {HTMLButtonElement} [triggerBtn] - 押下元ボタン
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmManualCertOverwrite(triggerBtn) {
  if (!pendingManualCertDuplicate) return;
  const { conflict, payload } = pendingManualCertDuplicate;
  const affectsMgmt = !!(
    conflict.isActiveForManagement ||
    (payload.isActive && isManagementUsage(payload.usage))
  );
  if (affectsMgmt) {
    isManagementTlsSwitching = true;
  }
  if (triggerBtn) {
    triggerBtn.disabled = true;
    triggerBtn.textContent = '上書き更新中...';
  }
  try {
    const r = await api('/api/v1/certificates', 'POST', {
      ...payload,
      overwriteExisting: true,
      overwriteCertificateId: conflict.existingCertificateId || null,
    });
    if (!r.ok) {
      if (affectsMgmt && (r.tlsChanged || r.networkError)) {
        clearManualCertDuplicateConfirm();
        showManagementTlsReloadNotice();
        showCertFeedback('既存の証明書を上書き更新しました。管理画面の TLS 証明書が切り替わったため、ページを再読み込みしてください。', false);
        return;
      }
      if (affectsMgmt) {
        isManagementTlsSwitching = false;
      }
      showManualCertError(extractApiErrorList(r));
      return;
    }

    clearManualCertDuplicateConfirm();
    showManualCertError([]);
    if (typeof resetManualCertAutoReloadInputs === 'function') {
      resetManualCertAutoReloadInputs();
    }
    const mgmtSwitched = !!r.data?.managementCertSwitched;
    const msg = r.data?.message || `既存の証明書 '${r.data?.name || conflict.existingCertificateName || ''}' を上書き更新しました。`;
    showCertFeedback(msg, false);
    if (mgmtSwitched) {
      showManagementTlsReloadNotice('管理画面の TLS 証明書を上書き更新しました。新しい証明書で再接続するため、ページを再読み込みしてください。');
    }
    await loadCerts({ skipDraftLoad: true, preserveManagementReloadBanner: mgmtSwitched });
  } finally {
    if (triggerBtn && document.body.contains(triggerBtn)) {
      triggerBtn.disabled = false;
      triggerBtn.textContent = '既存の証明書を上書き更新する';
    }
  }
}

/**
 * [enhanceActiveCertCardsWithFallbackUi] 上段 2 カードに「既定の自己署名証明書に戻す」ボタンとインライン確認パネルを追加します。
 * @param {object} overview - CertificatesOverviewResponse オブジェクト
 * @returns {void} なし
 */
function enhanceActiveCertCardsWithFallbackUi(overview) {
  attachFallbackUiToCard('cert-card-ftps', overview?.activeFtps, 'Ftps');
  attachFallbackUiToCard('cert-card-mgmt', overview?.activeManagement, 'ManagementHttps');
}

/**
 * [attachFallbackUiToCard] 指定ステータスカードがカスタム証明書適用中の場合のみ、自己署名切替 UI を安全に描画します。
 * @param {string} cardId - 対象カード要素 ID
 * @param {object|null} card - ActiveCertificateCardDto オブジェクト
 * @param {'Ftps'|'ManagementHttps'} target - 切替対象用途
 * @returns {void} なし
 */
function attachFallbackUiToCard(cardId, card, target) {
  const cardEl = document.getElementById(cardId);
  if (!cardEl) return;

  const isFtps = target === 'Ftps';
  const suffix = isFtps ? 'ftps' : 'mgmt';
  const existingWrap = cardEl.querySelector('.cert-fallback-wrap');
  if (existingWrap) {
    existingWrap.remove();
  }

  if (!card || card.isFallbackSelfSigned) {
    return;
  }

  const wrap = createCertActionEl('div', 'cert-fallback-wrap', '');
  const triggerBtn = createCertActionEl('button', 'small cert-fallback-trigger-btn', '既定の自己署名証明書に戻す');
  triggerBtn.id = `btn-cert-fallback-${suffix}`;
  triggerBtn.type = 'button';

  const confirmBox = createCertActionEl('div', 'cert-fallback-confirm hidden', '');
  confirmBox.id = `cert-fallback-confirm-${suffix}`;
  confirmBox.setAttribute('role', 'alert');

  const warnText = isFtps
    ? 'FTPS サーバー用証明書をシステム既定の自己署名証明書へ戻します。接続元 FTP クライアントで自己署名証明書の警告が表示される場合があります。'
    : '管理画面 (Web UI / API) 用証明書をシステム既定の自己署名証明書へ戻します。切替後はブラウザの再読み込みまたは再接続が必要になります。';
  confirmBox.appendChild(createCertActionEl('div', 'cert-fallback-warn-text', warnText));

  const btnRow = createCertActionEl('div', 'cert-fallback-actions', '');
  const execBtn = createCertActionEl('button', 'danger cert-fallback-exec-btn', '自己署名証明書に戻す');
  execBtn.id = `btn-cert-fallback-exec-${suffix}`;
  execBtn.type = 'button';
  execBtn.addEventListener('click', () => executeFallbackToDefaultSelfSigned(target, execBtn));

  const cancelBtn = createCertActionEl('button', 'small cert-fallback-cancel-btn', 'キャンセル');
  cancelBtn.id = `btn-cert-fallback-cancel-${suffix}`;
  cancelBtn.type = 'button';
  cancelBtn.addEventListener('click', () => {
    confirmBox.classList.add('hidden');
  });

  triggerBtn.addEventListener('click', () => {
    confirmBox.classList.remove('hidden');
  });

  btnRow.appendChild(execBtn);
  btnRow.appendChild(cancelBtn);
  confirmBox.appendChild(btnRow);

  wrap.appendChild(triggerBtn);
  wrap.appendChild(confirmBox);
  cardEl.appendChild(wrap);
}

/**
 * [executeFallbackToDefaultSelfSigned] 指定用途をシステム既定自己署名証明書へ戻す API を呼び出します。
 * @param {'Ftps'|'ManagementHttps'} target - 切替対象用途
 * @param {HTMLButtonElement} [triggerBtn] - 実行ボタン
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function executeFallbackToDefaultSelfSigned(target, triggerBtn) {
  const isMgmt = target === 'ManagementHttps';
  if (isMgmt) {
    isManagementTlsSwitching = true;
  }
  if (triggerBtn) {
    triggerBtn.disabled = true;
    triggerBtn.textContent = '切替中...';
  }
  try {
    const r = await api('/api/v1/certificates/fallback-self-signed', 'POST', { target });
    if (!r.ok) {
      if (isMgmt && (r.tlsChanged || r.networkError)) {
        const noticeMsg = '管理画面の TLS 証明書をシステム既定自己署名証明書へ戻しました。新しい証明書で再接続するため、ページを再読み込みしてください。';
        showManagementTlsReloadNotice(noticeMsg);
        showCertFeedback(noticeMsg, false);
        return;
      }
      if (isMgmt) {
        isManagementTlsSwitching = false;
      }
      showCertFeedback(extractApiError(r) || '既定の自己署名証明書への切替に失敗しました。', true);
      return;
    }

    const mgmtSwitched = !!r.data?.managementCertSwitched;
    const msg = r.data?.message || '既定の自己署名証明書へ戻しました。';
    showCertFeedback(msg, false);
    if (mgmtSwitched) {
      showManagementTlsReloadNotice('管理画面の TLS 証明書をシステム既定自己署名証明書へ戻しました。新しい証明書で再接続するため、ページを再読み込みしてください。');
    }
    await loadCerts({ skipDraftLoad: true, preserveManagementReloadBanner: mgmtSwitched });
  } finally {
    if (triggerBtn && document.body.contains(triggerBtn)) {
      triggerBtn.disabled = false;
      triggerBtn.textContent = '自己署名証明書に戻す';
    }
  }
}

