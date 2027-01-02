/**
 * @file certificates-acme-progress.js
 * @description ACME 証明書検証進捗パネル描画・ポーリング制御・ログコピー/クリア・ウィザード中止
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-21
 */

let acmeProgressPollTimer = null;
let acmeProgressLastStatus = '';
let acmeProgressLastLogText = '';
let selectedProgressCertId = null;

/**
 * [syncCertProgressRadioChecks] 一覧テーブル先頭列の進捗ラジオボタン選択状態を selectedProgressCertId と同期します。
 * @returns {void} なし
 */
function syncCertProgressRadioChecks() {
  document.querySelectorAll('.cert-progress-radio').forEach(el => {
    const cid = el.getAttribute('data-cert-id') || '';
    el.checked = !!(selectedProgressCertId && cid.toLowerCase() === String(selectedProgressCertId).toLowerCase());
  });
}

/**
 * [resetProgressPanelSelection] サーバー上の進捗データは消去せず、ラジオボタン選択を解除して進捗パネルを初期非表示へ戻します。
 * @returns {void} なし
 */
function resetProgressPanelSelection() {
  selectedProgressCertId = null;
  syncCertProgressRadioChecks();
  hideAcmeProgressPanel();
}

/**
 * [closeAcmeProgressPanel] 「パネルを閉じる（非表示）」ボタン押下時に進捗データを削除せずパネルとラジオ選択を解除します。
 * @returns {void} なし
 */
function closeAcmeProgressPanel() {
  resetProgressPanelSelection();
}

/**
 * [pauseAcmeProgressPolling] ACME 検証進捗のライブポーリングタイマーのみを一時停止します（表示中パネルは維持します）。
 * @returns {void} なし
 */
function pauseAcmeProgressPolling() {
  if (acmeProgressPollTimer) {
    clearInterval(acmeProgressPollTimer);
    acmeProgressPollTimer = null;
  }
}

/**
 * [startAcmeProgressPolling] SCR-041 表示中に 1.5 秒間隔で ACME 検証進捗を自動取得します。
 * @returns {void} なし
 */
function startAcmeProgressPolling() {
  if (acmeProgressPollTimer) return;
  acmeProgressPollTimer = setInterval(() => {
    const panelEl = document.getElementById('acme-progress-panel');
    if (currentActiveScreenId !== 'SCR-041' || !isAuthenticated || !isServerConnected || !panelEl || panelEl.classList.contains('hidden')) {
      pauseAcmeProgressPolling();
      return;
    }
    void refreshAcmeVerificationProgress(selectedProgressCertId);
  }, 1500);
}

/**
 * [hideAcmeProgressPanel] 画面上の ACME 検証進捗パネルを非表示へ戻します。
 * @returns {void} なし
 */
function hideAcmeProgressPanel() {
  pauseAcmeProgressPolling();
  acmeProgressLastStatus = '';
  acmeProgressLastLogText = '';
  document.getElementById('acme-progress-panel')?.classList.add('hidden');
  document.getElementById('acme-prog-empty-box')?.classList.add('hidden');
  document.getElementById('acme-prog-success-box')?.classList.add('hidden');
  document.getElementById('acme-prog-footer-actions')?.classList.add('hidden');
  document.getElementById('btn-acme-prog-clear')?.classList.add('hidden');
  const errorBox = document.getElementById('acme-prog-error-box');
  if (errorBox) {
    errorBox.classList.add('hidden');
    errorBox.textContent = '';
  }
  const logsPre = document.getElementById('acme-prog-logs-pre');
  if (logsPre) logsPre.textContent = '';
  const completeBtn = document.getElementById('btn-acme-complete-dns');
  if (completeBtn) completeBtn.disabled = false;
  const recheckBtn = document.getElementById('btn-acme-recheck-dns');
  if (recheckBtn) recheckBtn.disabled = false;
  document.getElementById('acme-dns-verifying-box')?.classList.add('hidden');
}

/**
 * [copyAcmeProgressLogs] ACME 検証進捗パネルの時系列診断ログをクリップボードへコピーします。
 * @returns {void} なし
 */
function copyAcmeProgressLogs() {
  if (!acmeProgressLastLogText) return;
  copyTextWithFeedback(acmeProgressLastLogText);
  showCertFeedback('ACME 検証診断ログをコピーしました。', false);
}

/**
 * [selectCertProgress] 証明書一覧テーブルのラジオボタン選択時に該当証明書 ID の検証進捗を取得・表示します。
 * @param {string} certId - 選択された証明書 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function selectCertProgress(certId) {
  if (!certId) {
    resetProgressPanelSelection();
    return;
  }
  pauseAcmeProgressPolling();
  selectedProgressCertId = certId;
  syncCertProgressRadioChecks();
  await refreshAcmeVerificationProgress(certId, { allowEmptyPanel: true });
}

/**
 * [showEmptyAcmeProgressPanel] 選択した証明書に検証進捗ログが存在しない場合の空状態パネルを表示します。
 * @param {string|null|undefined} certId - 選択中の証明書 ID
 * @returns {void} なし
 */
function showEmptyAcmeProgressPanel(certId) {
  pauseAcmeProgressPolling();
  acmeProgressLastStatus = '';
  acmeProgressLastLogText = '';
  const panel = document.getElementById('acme-progress-panel');
  if (panel) panel.classList.remove('hidden');

  const matched = (cachedCertOverview?.items || []).find(c => String(c.id).toLowerCase() === String(certId || '').toLowerCase());
  const badge = document.getElementById('acme-prog-badge');
  if (badge) {
    badge.className = 'health-badge acme-prog-badge-muted';
    badge.textContent = '進捗ログなし';
  }

  document.getElementById('acme-prog-empty-box')?.classList.remove('hidden');
  document.getElementById('acme-prog-success-box')?.classList.add('hidden');
  document.getElementById('acme-prog-error-box')?.classList.add('hidden');
  document.getElementById('btn-acme-prog-clear')?.classList.add('hidden');
  document.getElementById('acme-prog-footer-actions')?.classList.add('hidden');

  const domainEl = document.getElementById('acme-prog-domain');
  if (domainEl) domainEl.textContent = (matched?.domains && matched.domains.length > 0) ? matched.domains.join(', ') : (matched?.name || '-');
  const attemptEl = document.getElementById('acme-prog-attempt');
  if (attemptEl) attemptEl.textContent = '#0';
  const elapsedEl = document.getElementById('acme-prog-elapsed');
  if (elapsedEl) elapsedEl.textContent = '0 秒 / 180 秒';
  const acmeStatusEl = document.getElementById('acme-prog-acme-status');
  if (acmeStatusEl) acmeStatusEl.textContent = '-';
  const fill = document.getElementById('acme-prog-bar-fill');
  if (fill) {
    fill.style.width = '0%';
    fill.classList.remove('acme-prog-fill-ok', 'acme-prog-fill-fail', 'acme-prog-fill-run');
    fill.classList.add('acme-prog-fill-idle');
  }
  const logsPre = document.getElementById('acme-prog-logs-pre');
  if (logsPre) logsPre.textContent = '';
}

/**
 * [renderAcmeProgressPanel] バックエンドから取得した進捗 DTO に応じて ACME 検証進捗パネルと完了／失敗状態を描画します。
 * @param {object|null} prog - AcmeVerificationProgressResponse オブジェクト
 * @param {{triggerCompletionReload?: boolean, allowEmptyPanel?: boolean}} [options={}] - Succeeded 遷移時の再読込や空状態表示制御
 * @returns {void} なし
 */
function renderAcmeProgressPanel(prog, options = {}) {
  if (!prog || !prog.hasProgress) {
    if (options.allowEmptyPanel) {
      showEmptyAcmeProgressPanel(prog?.certificateId || selectedProgressCertId);
      return;
    }
    hideAcmeProgressPanel();
    return;
  }

  document.getElementById('acme-prog-empty-box')?.classList.add('hidden');
  if (prog.certificateId) {
    selectedProgressCertId = prog.certificateId;
    syncCertProgressRadioChecks();
  }

  const panel = document.getElementById('acme-progress-panel');
  if (panel) panel.classList.remove('hidden');

  const status = prog.status || 'Running';
  const isRunning = status === 'Running';
  const prevStatus = acmeProgressLastStatus;
  acmeProgressLastStatus = status;

  const badge = document.getElementById('acme-prog-badge');
  if (badge) {
    badge.className = 'health-badge ' + (
      status === 'Succeeded' ? 'health-ok' : (status === 'Failed' ? 'health-error' : 'health-warn')
    );
    badge.textContent = status === 'Succeeded'
      ? '検証成功・発行完了'
      : status === 'Failed'
        ? '検証失敗'
        : status === 'Cancelled'
          ? '中止済み'
          : '検証実行中...';
  }

  const clearLabel = status === 'Succeeded' ? '完了ログを閉じる(クリア)' : 'ログをクリア';
  const clearBtn = document.getElementById('btn-acme-prog-clear');
  if (clearBtn) {
    clearBtn.disabled = isRunning;
    clearBtn.classList.toggle('hidden', isRunning);
    clearBtn.textContent = clearLabel;
    clearBtn.className = status === 'Succeeded' ? 'primary' : 'danger';
    clearBtn.style.margin = '0';
    clearBtn.style.padding = '5px 12px';
    clearBtn.style.fontSize = '12px';
    if (isRunning) clearBtn.classList.add('hidden');
  }

  const footerEl = document.getElementById('acme-prog-footer-actions');
  const bottomClearBtn = document.getElementById('btn-acme-prog-clear-bottom');
  if (footerEl) footerEl.classList.toggle('hidden', isRunning);
  if (bottomClearBtn) {
    bottomClearBtn.disabled = isRunning;
    bottomClearBtn.textContent = status === 'Succeeded' ? '完了ログを閉じる(クリア)' : 'エラーログを閉じる(クリア)';
    bottomClearBtn.className = status === 'Succeeded' ? 'primary' : 'danger';
    bottomClearBtn.style.margin = '0';
    bottomClearBtn.style.padding = '6px 14px';
    bottomClearBtn.style.fontSize = '12px';
  }

  document.getElementById('acme-prog-success-box')?.classList.toggle('hidden', status !== 'Succeeded');

  const completeBtn = document.getElementById('btn-acme-complete-dns');
  if (completeBtn) completeBtn.disabled = isRunning;
  const recheckBtn = document.getElementById('btn-acme-recheck-dns');
  if (recheckBtn) recheckBtn.disabled = isRunning;
  document.getElementById('acme-dns-verifying-box')?.classList.toggle('hidden', !isRunning);

  const domainEl = document.getElementById('acme-prog-domain');
  if (domainEl) domainEl.textContent = prog.targetDomain || '-';
  const attemptEl = document.getElementById('acme-prog-attempt');
  if (attemptEl) attemptEl.textContent = `#${prog.currentAttempt ?? 0}`;

  const timeoutSec = Math.max(1, Number(prog.timeoutSeconds) || 180);
  const elapsedSec = Math.max(0, Number(prog.elapsedSeconds) || 0);
  const elapsedEl = document.getElementById('acme-prog-elapsed');
  if (elapsedEl) elapsedEl.textContent = `${elapsedSec} 秒 / ${timeoutSec} 秒`;

  const acmeStatusEl = document.getElementById('acme-prog-acme-status');
  if (acmeStatusEl) acmeStatusEl.textContent = prog.lastAcmeStatus || '-';

  const fill = document.getElementById('acme-prog-bar-fill');
  if (fill) {
    const pct = status === 'Succeeded'
      ? 100
      : Math.min(100, Math.max(isRunning ? 5 : 0, Math.round((elapsedSec / timeoutSec) * 100)));
    fill.style.width = `${pct}%`;
    fill.classList.remove('acme-prog-fill-idle', 'acme-prog-fill-ok', 'acme-prog-fill-fail', 'acme-prog-fill-run');
    fill.classList.add(status === 'Succeeded' ? 'acme-prog-fill-ok' : (status === 'Failed' ? 'acme-prog-fill-fail' : 'acme-prog-fill-run'));
  }

  const errBox = document.getElementById('acme-prog-error-box');
  if (errBox) {
    if (status === 'Failed') {
      const lines = [];
      if (prog.errorSummary) lines.push(prog.errorSummary);
      if (prog.acmeErrorType || prog.acmeErrorDetail) {
        lines.push(`CA 詳細: ${prog.acmeErrorDetail || ''} ${prog.acmeErrorType ? `(${prog.acmeErrorType})` : ''}`.trim());
      }
      lines.push('案内: ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。しばらく待ってから一覧の「認証状況を再確認」ボタンをお試しください。');
      errBox.textContent = lines.join('\n');
      errBox.classList.remove('hidden');
    } else {
      errBox.classList.add('hidden');
      errBox.textContent = '';
    }
  }

  const logsPre = document.getElementById('acme-prog-logs-pre');
  const nextLogText = Array.isArray(prog.diagnosticLogs) ? prog.diagnosticLogs.join('\n') : '';
  const appended = nextLogText !== acmeProgressLastLogText;
  acmeProgressLastLogText = nextLogText;
  if (logsPre) {
    logsPre.textContent = nextLogText;
    if (appended) {
      logsPre.scrollTop = logsPre.scrollHeight;
    }
  }

  if (isRunning) {
    if (currentActiveScreenId === 'SCR-041') {
      startAcmeProgressPolling();
    }
    return;
  }

  pauseAcmeProgressPolling();
  if (status === 'Succeeded' && (options.triggerCompletionReload || prevStatus === 'Running')) {
    const appliedCert = (cachedCertOverview?.items || []).find(c => String(c.id).toLowerCase() === String(prog.certificateId || '').toLowerCase());
    const shouldShowReload = pendingAcmeJobAppliesManagementTls
      || (appliedCert && isManagementUsage(appliedCert.usage) && !!document.getElementById('acme-apply-now')?.checked)
      || (isManagementUsage(v('acme-usage')) && !!document.getElementById('acme-apply-now')?.checked);
    pendingAcmeJobAppliesManagementTls = false;
    clearCertErrorDetails();
    if (prog.operationType === 'Dns01Complete' || prog.operationType === 'AcmeOrder' || prog.operationType === 'AcmeRecheck') {
      renderPendingDnsPanel(null, []);
      resetAcmeWizardToInitialState();
    }
    showCertFeedback(prog.summaryMessage || 'ACME 検証に成功し、証明書を発行しました。', false);
    if (shouldShowReload) {
      showManagementTlsReloadNotice();
    }
    void loadCerts({ skipDraftLoad: true, skipProgressLoad: true, keepProgressSelection: true });
  } else if ((status === 'Failed' || status === 'Cancelled') && (options.triggerCompletionReload || prevStatus === 'Running')) {
    pendingAcmeJobAppliesManagementTls = false;
    if (status === 'Failed') {
      showCertFeedback(prog.errorSummary || 'ACME 検証に失敗しました。詳細は進捗ログをご確認ください。', true);
      renderCertErrorDetails({
        targetDomain: prog.targetDomain,
        expectedTxtRecordName: prog.expectedTxtRecordName,
        expectedTxtValue: prog.expectedTxtValue,
        acmeStatus: prog.lastAcmeStatus,
        acmeErrorType: prog.acmeErrorType,
        acmeErrorDetail: prog.acmeErrorDetail,
        diagnosticLogs: prog.diagnosticLogs
      });
      void loadCerts({ skipDraftLoad: true, skipProgressLoad: true, keepProgressSelection: true });
    }
  } else if (!isRunning) {
    pendingAcmeJobAppliesManagementTls = false;
  }
}

/**
 * [refreshAcmeVerificationProgress] GET /api/v1/certificates/acme/verification-progress を取得し進捗パネルを復元・更新します。
 * @param {string|null} [certificateId=selectedProgressCertId] - 取得対象の証明書 ID
 * @param {{allowEmptyPanel?: boolean}} [options={}] - 進捗未存在時にも空メッセージパネルを表示するか
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function refreshAcmeVerificationProgress(certificateId = selectedProgressCertId, options = {}) {
  if (currentRole !== 'SuperAdmin') return;
  const query = certificateId ? `?certificateId=${encodeURIComponent(certificateId)}` : '';
  const r = await api(`/api/v1/certificates/acme/verification-progress${query}`);
  if (r.tlsChanged) {
    pauseAcmeProgressPolling();
    showManagementTlsReloadNotice();
    return;
  }
  if (r.ok && r.data) {
    const wasRunning = acmeProgressLastStatus === 'Running';
    renderAcmeProgressPanel(r.data, {
      triggerCompletionReload: wasRunning && r.data.status !== 'Running',
      allowEmptyPanel: !!options.allowEmptyPanel
    });
  }
}

/**
 * [clearAcmeVerificationProgress] DELETE /api/v1/certificates/acme/verification-progress を呼び出し進捗ログを削除して一覧を再読込します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function clearAcmeVerificationProgress() {
  const targetId = selectedProgressCertId;
  const query = targetId ? `?certificateId=${encodeURIComponent(targetId)}` : '';
  const r = await api(`/api/v1/certificates/acme/verification-progress${query}`, 'DELETE');
  if (!r.ok) {
    showCertFeedback(extractApiError(r) || '検証進捗のクリアに失敗しました。', true);
    return;
  }
  resetProgressPanelSelection();
  clearCertErrorDetails();
  showCertFeedback('', false);
  await loadCerts({ skipDraftLoad: true, skipProgressLoad: true });
}

/**
 * [confirmAbortAcmeWizard] DELETE /api/v1/certificates/acme/wizard-draft を実行しウィザードと進捗表示・DNS-01 待機状態を完全初期化します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmAbortAcmeWizard() {
  closeAcmeWizardAbortModal();
  const r = await api('/api/v1/certificates/acme/wizard-draft', 'DELETE');
  if (!r.ok) {
    showCertFeedback(extractApiError(r) || 'ウィザードの中止処理に失敗しました。', true);
    return;
  }
  resetProgressPanelSelection();
  clearCertErrorDetails();
  resetAcmeWizardToInitialState();
  showCertFeedback('ウィザードを中止し、入力内容・検証進捗および待機中の DNS-01 チャレンジをリセットしました。', false);
  await loadCerts({ skipDraftLoad: true, skipProgressLoad: true });
}
