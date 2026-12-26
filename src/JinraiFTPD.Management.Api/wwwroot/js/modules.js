/**
 * @file modules.js
 * @description モジュール管理一覧描画・設定保存・共通疎通確認 (ClamAV / LDAP)
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-26
 */

let modulesLoading = false;
let clamAvHealthTesting = false;
let ldapHealthTesting = false;
let logForwarderHealthTesting = false;
let metricsHealthTesting = false;
let moduleConfigSaving = false;
let moduleCardHighlightTimer = null;

/**
 * [createModuleEditPanelElement] モジュール有効化トグルおよび設定編集(または閲覧専用)フォーム要素を構築します。
 * @param {object} mod - GET /api/v1/modules 応答要素
 * @param {object} effectiveSettings - マスク済み最新設定オブジェクト
 * @param {boolean} configuredEnabled - 保存済み有効化状態
 * @param {boolean} [isReadOnly=false] - 閲覧専用ロール(Operator/Auditor)向け表示の場合は true
 * @returns {{ panelEl: HTMLElement, resetInputs: () => void }} 編集パネル要素とリセット関数
 * @note すべての動的文字列描画に textContent のみを使用し、閲覧専用時もヘルプツールチップ(?)は操作可能にします。
 */
function createModuleEditPanelElement(mod, effectiveSettings, configuredEnabled, isReadOnly = false) {
  const moduleId = String(mod?.id || '');
  const normalizedId = moduleId.toLowerCase();

  const panel = document.createElement('div');
  panel.className = 'module-edit-panel hidden';

  if (isReadOnly) {
    const roTag = document.createElement('div');
    roTag.className = 'module-readonly-tag';
    roTag.textContent = '閲覧専用 (変更は最高管理者のみ可能)';
    panel.appendChild(roTag);
  }

  const cardErrBox = document.createElement('div');
  cardErrBox.className = 'danger-box hidden';
  cardErrBox.setAttribute('role', 'alert');
  cardErrBox.style.marginBottom = '10px';
  cardErrBox.style.padding = '8px 10px';
  cardErrBox.style.fontSize = '12px';
  panel.appendChild(cardErrBox);

  const enableWrap = document.createElement('label');
  enableWrap.className = 'module-check-label';
  enableWrap.style.marginBottom = '10px';
  enableWrap.style.fontSize = '13px';
  enableWrap.style.fontWeight = '600';

  const enabledChk = document.createElement('input');
  enabledChk.type = 'checkbox';
  enabledChk.checked = Boolean(configuredEnabled);
  enableWrap.appendChild(enabledChk);
  enableWrap.appendChild(document.createTextNode('モジュールを有効にする(次回起動時に反映)'));
  panel.appendChild(enableWrap);

  const addLabeledControl = (parent, labelText, controlEl, extraEl, helpText, labelBadgeEl) => {
    const row = document.createElement('div');
    row.className = 'module-field-row';
    const labelRow = document.createElement('div');
    labelRow.className = 'module-field-label-row';
    const lbl = document.createElement('label');
    lbl.className = 'module-field-label';
    lbl.textContent = labelText;
    labelRow.appendChild(lbl);
    if (helpText && typeof createFieldHelpTooltip === 'function') {
      labelRow.appendChild(createFieldHelpTooltip(labelText, helpText));
    }
    if (labelBadgeEl) {
      labelRow.appendChild(labelBadgeEl);
    }
    row.appendChild(labelRow);
    if (extraEl) row.appendChild(extraEl);
    row.appendChild(controlEl);
    parent.appendChild(row);
  };

  const makeInput = (type, value, placeholder = '') => {
    const inp = document.createElement('input');
    inp.type = type;
    inp.className = 'module-full-control';
    inp.value = value == null ? '' : String(value);
    if (placeholder) inp.placeholder = placeholder;
    return inp;
  };

  const uiHelpers = { addLabeledControl, makeInput };
  let editor;
  if (normalizedId === 'jinrai.notifications.webhook') {
    editor = buildWebhookModuleEditorFields(panel, effectiveSettings, uiHelpers);
  } else if (normalizedId === 'jinrai.security.clamav') {
    editor = buildClamAvModuleEditorFields(panel, effectiveSettings, uiHelpers);
  } else if (normalizedId === 'jinrai.storage.s3') {
    editor = buildS3ModuleEditorFields(panel, effectiveSettings, uiHelpers);
  } else if (normalizedId === 'jinrai.auth.ldap') {
    editor = buildLdapModuleEditorFields(panel, effectiveSettings, uiHelpers);
  } else if (normalizedId === 'jinrai.observability.logforwarder') {
    editor = buildLogForwarderModuleEditorFields(panel, effectiveSettings, uiHelpers);
  } else if (normalizedId === 'jinrai.observability.metrics') {
    editor = buildMetricsModuleEditorFields(panel, effectiveSettings, uiHelpers);
  } else {
    editor = buildGenericModuleEditorFields(panel, effectiveSettings, uiHelpers);
  }

  const applyReadOnlyDisabled = () => {
    if (!isReadOnly) return;
    panel.querySelectorAll('input, select, textarea').forEach((el) => {
      el.disabled = true;
    });
  };
  applyReadOnlyDisabled();

  const resetInputs = () => {
    enabledChk.checked = Boolean(configuredEnabled);
    editor.resetFields();
    applyReadOnlyDisabled();
    cardErrBox.classList.add('hidden');
    cardErrBox.replaceChildren();
  };

  if (!isReadOnly) {
    const btnRow = document.createElement('div');
    btnRow.className = 'module-edit-actions';
    btnRow.style.display = 'flex';
    btnRow.style.gap = '8px';
    btnRow.style.flexWrap = 'wrap';
    btnRow.style.marginTop = '10px';

    const saveBtn = document.createElement('button');
    saveBtn.type = 'button';
    saveBtn.className = 'primary small';
    saveBtn.style.margin = '0';
    saveBtn.textContent = '保存';

    const cancelBtn = document.createElement('button');
    cancelBtn.type = 'button';
    cancelBtn.className = 'small';
    cancelBtn.style.margin = '0';
    cancelBtn.textContent = 'キャンセル';

    cancelBtn.addEventListener('click', () => {
      resetInputs();
      panel.classList.add('hidden');
    });

    saveBtn.addEventListener('click', () => {
      let settingsPayload;
      try {
        settingsPayload = editor.collectSettings();
      } catch (err) {
        renderModuleInlineErrorBox(cardErrBox, [err?.message || '設定値の形式が不正です。']);
        return;
      }

      const payload = {
        enabled: Boolean(enabledChk.checked),
        settings: settingsPayload,
      };
      saveModuleConfiguration(moduleId, payload, saveBtn, cancelBtn, cardErrBox);
    });

    btnRow.appendChild(saveBtn);
    btnRow.appendChild(cancelBtn);
    panel.appendChild(btnRow);
  }

  return { panelEl: panel, resetInputs };
}

/**
 * [renderModuleInlineErrorBox] カード内のエラー表示領域へ XSS 安全に箇条書きエラーを描画します。
 * @param {HTMLElement} boxEl - エラーボックス要素
 * @param {Array<string>} errors - エラーメッセージ配列
 * @returns {void} なし
 */
function renderModuleInlineErrorBox(boxEl, errors) {
  if (!boxEl) return;
  const list = Array.isArray(errors) ? errors.filter(e => String(e || '').trim().length > 0) : [];
  if (list.length === 0) {
    boxEl.classList.add('hidden');
    boxEl.replaceChildren();
    return;
  }

  boxEl.replaceChildren();
  if (list.length === 1) {
    boxEl.textContent = String(list[0]);
  } else {
    const ul = document.createElement('ul');
    ul.style.margin = '0';
    ul.style.paddingLeft = '18px';
    for (const msg of list) {
      const li = document.createElement('li');
      li.textContent = String(msg);
      ul.appendChild(li);
    }
    boxEl.appendChild(ul);
  }
  boxEl.classList.remove('hidden');
}

/**
 * [saveModuleConfiguration] PUT /api/v1/modules/{id} へモジュール設定を保存し、成功時は一覧を再取得します。
 * @param {string} moduleId - 対象モジュール ID
 * @param {{ enabled: boolean, settings: object }} payload - 更新ペイロード
 * @param {HTMLButtonElement} saveBtn - 保存ボタン要素
 * @param {HTMLButtonElement} cancelBtn - キャンセルボタン要素
 * @param {HTMLElement} errorBoxEl - カード内エラー表示要素
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function saveModuleConfiguration(moduleId, payload, saveBtn, cancelBtn, errorBoxEl) {
  if (moduleConfigSaving || modulesLoading) return;
  moduleConfigSaving = true;

  const reloadBtn = document.getElementById('btn-modules-reload');
  if (saveBtn) {
    saveBtn.disabled = true;
    saveBtn.textContent = '保存中...';
  }
  if (cancelBtn) cancelBtn.disabled = true;
  if (reloadBtn) reloadBtn.disabled = true;
  renderModuleInlineErrorBox(errorBoxEl, []);

  let succeeded = false;
  let successMsg = '';
  try {
    const r = await api(`/api/v1/modules/${encodeURIComponent(moduleId)}`, 'PUT', payload);
    if (!r.ok) {
      const errs = extractApiErrorList(r);
      renderModuleInlineErrorBox(errorBoxEl, errs.length > 0 ? errs : ['モジュール設定の保存に失敗しました。']);
      return;
    }

    succeeded = true;
    successMsg = 'モジュール設定を保存しました。';
  } catch (err) {
    renderModuleInlineErrorBox(errorBoxEl, [err?.message || 'モジュール設定の保存中に通信エラーが発生しました。']);
  } finally {
    moduleConfigSaving = false;
    if (saveBtn && saveBtn.isConnected) {
      saveBtn.disabled = false;
      saveBtn.textContent = '保存';
    }
    if (cancelBtn && cancelBtn.isConnected) {
      cancelBtn.disabled = false;
    }
    if (reloadBtn && !modulesLoading && !clamAvHealthTesting) {
      reloadBtn.disabled = false;
    }
  }

  if (succeeded) {
    await loadModules({ feedbackMessage: successMsg });
  }
}

/**
 * [renderModulesList] 取得したモジュール一覧を XSS 安全な DOM API のみでカード描画します。
 * @param {Array<object>} modules - GET /api/v1/modules 応答配列
 * @returns {void} なし
 */
function renderModulesList(modules) {
  const container = document.getElementById('modules-list-container');
  const emptyEl = document.getElementById('modules-empty');
  const summaryEl = document.getElementById('modules-summary-text');
  const restartBannerEl = document.getElementById('modules-restart-banner');
  const readOnlyNoticeEl = document.getElementById('modules-readonly-notice');
  if (!container) return;

  container.replaceChildren();
  const list = Array.isArray(modules) ? modules : [];
  const isSuperAdmin = currentRole === 'SuperAdmin';
  const anyRestartRequired = list.some(m => m?.restartRequired === true);

  if (restartBannerEl) {
    restartBannerEl.classList.toggle('hidden', !anyRestartRequired);
  }
  const restartNowBtn = document.getElementById('btn-modules-restart-now');
  if (restartNowBtn) {
    restartNowBtn.classList.toggle('hidden', !(anyRestartRequired && isSuperAdmin));
    restartNowBtn.disabled = isServerRestartPolling;
  }
  if (!anyRestartRequired || !isSuperAdmin) {
    document.getElementById('modules-restart-confirm-box')?.classList.add('hidden');
  }
  if (readOnlyNoticeEl) {
    readOnlyNoticeEl.classList.toggle('hidden', isSuperAdmin);
  }

  const enabledCount = list.filter(m => String(m?.state || '').toLowerCase() === 'enabled').length;
  const disabledCount = list.filter(m => String(m?.state || '').toLowerCase() === 'disabled').length;
  const errorCount = list.filter(m => String(m?.state || '').toLowerCase() === 'error').length;

  if (summaryEl) {
    summaryEl.textContent = `合計 ${list.length} 件 (有効: ${enabledCount} / 無効: ${disabledCount} / 異常: ${errorCount})`;
  }

  if (list.length === 0) {
    emptyEl?.classList.remove('hidden');
    return;
  }

  emptyEl?.classList.add('hidden');
  for (const mod of list) {
    const card = document.createElement('div');
    card.className = 'card module-card';
    card.dataset.moduleId = String(mod?.id || '').toLowerCase();
    card.tabIndex = -1;
    card.style.marginBottom = '0';
    card.style.background = '#0f172a';
    card.style.border = '1px solid #334155';

    const header = document.createElement('div');
    header.className = 'module-card-header';
    header.style.display = 'flex';
    header.style.justifyContent = 'space-between';
    header.style.alignItems = 'center';
    header.style.flexWrap = 'wrap';
    header.style.gap = '8px';

    const titleWrap = document.createElement('div');
    titleWrap.className = 'module-card-title-wrap';
    titleWrap.style.display = 'flex';
    titleWrap.style.alignItems = 'center';
    titleWrap.style.flexWrap = 'wrap';
    titleWrap.style.gap = '8px';

    const titleEl = document.createElement('strong');
    titleEl.style.fontSize = '15px';
    titleEl.textContent = String(mod?.name || mod?.id || '');
    titleWrap.appendChild(titleEl);

    const verBadge = document.createElement('span');
    verBadge.style.padding = '2px 8px';
    verBadge.style.borderRadius = '999px';
    verBadge.style.fontSize = '11px';
    verBadge.style.fontWeight = '600';
    verBadge.style.background = 'rgba(2,132,199,0.22)';
    verBadge.style.border = '1px solid #38bdf8';
    verBadge.style.color = '#bae6fd';
    verBadge.textContent = `v${String(mod?.version || '-')}`;
    titleWrap.appendChild(verBadge);

    const catBadge = document.createElement('span');
    catBadge.style.padding = '2px 8px';
    catBadge.style.borderRadius = '999px';
    catBadge.style.fontSize = '11px';
    catBadge.style.fontWeight = '600';
    catBadge.style.background = 'rgba(51,65,85,0.65)';
    catBadge.style.border = '1px solid #475569';
    catBadge.style.color = '#e2e8f0';
    catBadge.textContent = String(mod?.category || 'General');
    titleWrap.appendChild(catBadge);

    header.appendChild(titleWrap);

    const badgeGroup = document.createElement('div');
    badgeGroup.className = 'module-card-badges';
    badgeGroup.style.display = 'flex';
    badgeGroup.style.alignItems = 'center';
    badgeGroup.style.flexWrap = 'wrap';
    badgeGroup.style.gap = '6px';

    const configuredEnabled = typeof mod?.configuredEnabled === 'boolean'
      ? mod.configuredEnabled
      : String(mod?.state || '').toLowerCase() === 'enabled';
    const isRuntimeEnabled = String(mod?.state || '').toLowerCase() === 'enabled';
    if (mod?.restartRequired === true || configuredEnabled !== isRuntimeEnabled) {
      const restartBadge = document.createElement('span');
      restartBadge.style.padding = '3px 10px';
      restartBadge.style.borderRadius = '999px';
      restartBadge.style.fontSize = '11px';
      restartBadge.style.fontWeight = '700';
      restartBadge.style.background = 'rgba(120,53,15,0.65)';
      restartBadge.style.border = '1px solid #f59e0b';
      restartBadge.style.color = '#fde68a';
      restartBadge.textContent = `再起動待ち (次回起動時: ${configuredEnabled ? '有効' : '無効'})`;
      badgeGroup.appendChild(restartBadge);
    }

    const stateStyle = formatModuleStateBadge(mod?.state);
    const stateBadge = document.createElement('span');
    stateBadge.style.padding = '3px 10px';
    stateBadge.style.borderRadius = '999px';
    stateBadge.style.fontSize = '12px';
    stateBadge.style.fontWeight = '700';
    stateBadge.style.background = stateStyle.bg;
    stateBadge.style.border = `1px solid ${stateStyle.border}`;
    stateBadge.style.color = stateStyle.color;
    stateBadge.textContent = stateStyle.label;
    badgeGroup.appendChild(stateBadge);

    header.appendChild(badgeGroup);
    card.appendChild(header);

    const metaRow = document.createElement('div');
    metaRow.className = 'muted';
    metaRow.style.fontSize = '12px';
    metaRow.style.marginTop = '6px';
    metaRow.appendChild(document.createTextNode('ID: '));
    const idCode = document.createElement('code');
    idCode.textContent = String(mod?.id || '');
    metaRow.appendChild(idCode);
    metaRow.appendChild(document.createTextNode(` / 既定状態: ${mod?.defaultEnabled ? '有効' : '無効'}`));
    card.appendChild(metaRow);

    if (mod?.description) {
      const descEl = document.createElement('div');
      descEl.style.marginTop = '6px';
      descEl.style.fontSize = '13px';
      descEl.style.color = '#e2e8f0';
      descEl.textContent = String(mod.description);
      card.appendChild(descEl);
    }

    if (String(mod?.id || '').toLowerCase() === 'jinrai.notifications.webhook') {
      const linkBox = document.createElement('div');
      linkBox.className = 'webhook-crosslink-box';

      const linkText = document.createElement('p');
      linkText.className = 'webhook-crosslink-text';
      linkText.textContent = 'Discord やメール等の一般的なイベント通知は、サーバー設定の「イベント通知(Webhook / メール)」から設定できます。';
      linkBox.appendChild(linkText);

      const linkBtn = document.createElement('button');
      linkBtn.id = 'btn-goto-settings-event-notifications';
      linkBtn.type = 'button';
      linkBtn.className = 'small webhook-crosslink-btn';
      linkBtn.textContent = 'イベント通知設定(サーバー設定)を開く';
      linkBtn.addEventListener('click', () => {
        if (typeof jumpToSettingsSection === 'function') {
          jumpToSettingsSection('scr040-sec-8');
        }
      });
      linkBox.appendChild(linkBtn);
      card.appendChild(linkBox);
    }

    if (Array.isArray(mod?.dependencies) && mod.dependencies.length > 0) {
      const depRow = document.createElement('div');
      depRow.className = 'muted';
      depRow.style.marginTop = '6px';
      depRow.style.fontSize = '12px';
      depRow.appendChild(document.createTextNode('依存モジュール: '));
      mod.dependencies.forEach((depId, idx) => {
        if (idx > 0) depRow.appendChild(document.createTextNode(', '));
        const depCode = document.createElement('code');
        depCode.textContent = String(depId);
        depRow.appendChild(depCode);
      });
      card.appendChild(depRow);
    }

    if (String(mod?.state || '').toLowerCase() === 'error' && mod?.errorMessage) {
      const errBox = document.createElement('div');
      errBox.className = 'danger-box';
      errBox.style.marginTop = '8px';
      errBox.style.padding = '8px 10px';
      errBox.style.fontSize = '12px';
      const errLabel = document.createElement('strong');
      errLabel.textContent = 'エラー詳細: ';
      errBox.appendChild(errLabel);
      errBox.appendChild(document.createTextNode(String(mod.errorMessage)));
      card.appendChild(errBox);
    }

    if (String(mod?.id || '').toLowerCase() === 'jinrai.security.clamav') {
      const isEnabled = String(mod?.state || '').toLowerCase() === 'enabled';
      const actionRow = document.createElement('div');
      actionRow.className = 'module-card-action-row';
      actionRow.style.display = 'flex';
      actionRow.style.alignItems = 'center';
      actionRow.style.flexWrap = 'wrap';
      actionRow.style.gap = '10px';
      actionRow.style.marginTop = '10px';

      const testBtn = document.createElement('button');
      testBtn.id = 'btn-clamav-health-test';
      testBtn.type = 'button';
      testBtn.className = 'small';
      testBtn.style.margin = '0';
      testBtn.textContent = '接続テスト (ClamAV 疎通確認)';
      testBtn.disabled = !isEnabled || clamAvHealthTesting;
      actionRow.appendChild(testBtn);

      if (!isEnabled) {
        const hintSpan = document.createElement('span');
        hintSpan.className = 'muted';
        hintSpan.style.fontSize = '12px';
        hintSpan.textContent = 'モジュールを有効にすると接続テストを実行できます。';
        actionRow.appendChild(hintSpan);
      }

      card.appendChild(actionRow);

      const healthResultBox = document.createElement('div');
      healthResultBox.id = 'clamav-health-result';
      healthResultBox.className = 'hidden';
      healthResultBox.setAttribute('role', 'status');
      healthResultBox.style.marginTop = '8px';
      healthResultBox.style.padding = '8px 10px';
      healthResultBox.style.borderRadius = '6px';
      healthResultBox.style.fontSize = '12px';
      card.appendChild(healthResultBox);

      testBtn.addEventListener('click', () => {
        testClamAvHealth(testBtn, healthResultBox);
      });
    }

    if (String(mod?.id || '').toLowerCase() === 'jinrai.auth.ldap') {
      const isEnabled = String(mod?.state || '').toLowerCase() === 'enabled';
      const actionRow = document.createElement('div');
      actionRow.className = 'module-card-action-row';
      actionRow.style.display = 'flex';
      actionRow.style.alignItems = 'center';
      actionRow.style.flexWrap = 'wrap';
      actionRow.style.gap = '10px';
      actionRow.style.marginTop = '10px';

      const testBtn = document.createElement('button');
      testBtn.id = 'btn-ldap-health-test';
      testBtn.type = 'button';
      testBtn.className = 'small';
      testBtn.style.margin = '0';
      testBtn.textContent = '接続テスト (LDAP 疎通確認)';
      testBtn.disabled = !isEnabled || ldapHealthTesting;
      actionRow.appendChild(testBtn);

      if (!isEnabled) {
        const hintSpan = document.createElement('span');
        hintSpan.className = 'muted';
        hintSpan.style.fontSize = '12px';
        hintSpan.textContent = 'モジュールを有効化して再起動すると接続テストを実行できます。';
        actionRow.appendChild(hintSpan);
      }

      card.appendChild(actionRow);

      const healthResultBox = document.createElement('div');
      healthResultBox.id = 'ldap-health-result';
      healthResultBox.className = 'hidden';
      healthResultBox.setAttribute('role', 'status');
      healthResultBox.style.marginTop = '8px';
      healthResultBox.style.padding = '8px 10px';
      healthResultBox.style.borderRadius = '6px';
      healthResultBox.style.fontSize = '12px';
      card.appendChild(healthResultBox);

      testBtn.addEventListener('click', () => {
        testLdapHealth(testBtn, healthResultBox);
      });
    }

    if (String(mod?.id || '').toLowerCase() === 'jinrai.observability.logforwarder') {
      const isEnabled = String(mod?.state || '').toLowerCase() === 'enabled';
      const actionRow = document.createElement('div');
      actionRow.className = 'module-card-action-row';
      actionRow.style.display = 'flex';
      actionRow.style.alignItems = 'center';
      actionRow.style.flexWrap = 'wrap';
      actionRow.style.gap = '10px';
      actionRow.style.marginTop = '10px';

      const testBtn = document.createElement('button');
      testBtn.id = 'btn-logforwarder-test';
      testBtn.type = 'button';
      testBtn.className = 'small';
      testBtn.style.margin = '0';
      testBtn.textContent = '接続テスト (SIEM & ログ転送 疎通確認)';
      testBtn.disabled = !isEnabled || logForwarderHealthTesting;
      actionRow.appendChild(testBtn);

      if (!isEnabled) {
        const hintSpan = document.createElement('span');
        hintSpan.className = 'muted';
        hintSpan.style.fontSize = '12px';
        hintSpan.textContent = 'モジュールを有効化して再起動すると接続テストを実行できます。';
        actionRow.appendChild(hintSpan);
      }

      card.appendChild(actionRow);

      const healthResultBox = document.createElement('div');
      healthResultBox.id = 'logforwarder-test-result';
      healthResultBox.className = 'hidden';
      healthResultBox.setAttribute('role', 'status');
      healthResultBox.style.marginTop = '8px';
      healthResultBox.style.padding = '8px 10px';
      healthResultBox.style.borderRadius = '6px';
      healthResultBox.style.fontSize = '12px';
      card.appendChild(healthResultBox);

      testBtn.addEventListener('click', () => {
        testLogForwarderHealth(testBtn, healthResultBox);
      });
    }

    if (String(mod?.id || '').toLowerCase() === 'jinrai.observability.metrics') {
      const isEnabled = String(mod?.state || '').toLowerCase() === 'enabled';
      const actionRow = document.createElement('div');
      actionRow.className = 'module-card-action-row';
      actionRow.style.display = 'flex';
      actionRow.style.alignItems = 'center';
      actionRow.style.gap = '10px';
      actionRow.style.flexWrap = 'wrap';

      const testBtn = document.createElement('button');
      testBtn.id = 'btn-metrics-test';
      testBtn.type = 'button';
      testBtn.className = 'small';
      testBtn.style.margin = '0';
      testBtn.textContent = '接続テスト (監視メトリクス連携 疎通確認)';
      testBtn.disabled = !isEnabled || metricsHealthTesting;
      actionRow.appendChild(testBtn);

      if (!isEnabled) {
        const hintSpan = document.createElement('span');
        hintSpan.className = 'muted';
        hintSpan.style.fontSize = '12px';
        hintSpan.textContent = 'モジュールを有効化して再起動すると接続テストを実行できます。';
        actionRow.appendChild(hintSpan);
      }

      card.appendChild(actionRow);

      const healthResultBox = document.createElement('div');
      healthResultBox.id = 'metrics-test-result';
      healthResultBox.className = 'hidden';
      healthResultBox.setAttribute('role', 'status');
      healthResultBox.style.marginTop = '8px';
      healthResultBox.style.padding = '8px 10px';
      healthResultBox.style.borderRadius = '6px';
      healthResultBox.style.fontSize = '12px';
      card.appendChild(healthResultBox);

      testBtn.addEventListener('click', () => {
        testMetricsHealth(testBtn, healthResultBox);
      });
    }

    const effectiveSettings = mod?.configuredSettings ?? mod?.settings;
    const isReadOnly = !isSuperAdmin;
    const openLabel = isReadOnly ? '設定詳細を表示' : '設定を編集';
    const closeLabel = isReadOnly ? '設定詳細を閉じる' : '編集を閉じる';
    const editToggleWrap = document.createElement('div');
    editToggleWrap.className = 'module-edit-toggle-wrap';
    editToggleWrap.style.marginTop = '10px';
    const editToggleBtn = document.createElement('button');
    editToggleBtn.type = 'button';
    editToggleBtn.className = 'small';
    editToggleBtn.style.margin = '0';
    editToggleBtn.textContent = openLabel;
    editToggleWrap.appendChild(editToggleBtn);
    card.appendChild(editToggleWrap);

    const editBundle = createModuleEditPanelElement(mod, effectiveSettings, configuredEnabled, isReadOnly);
    card.appendChild(editBundle.panelEl);

    editToggleBtn.addEventListener('click', () => {
      const isHidden = editBundle.panelEl.classList.contains('hidden');
      if (isHidden) {
        editBundle.resetInputs();
        editBundle.panelEl.classList.remove('hidden');
        editToggleBtn.textContent = closeLabel;
      } else {
        editBundle.panelEl.classList.add('hidden');
        editToggleBtn.textContent = openLabel;
      }
    });

    const settingsWrap = document.createElement('div');
    settingsWrap.style.marginTop = '8px';
    settingsWrap.appendChild(createModuleSettingsViewerElement(effectiveSettings));
    card.appendChild(settingsWrap);

    container.appendChild(card);
  }
}

/**
 * [runModuleHealthCheck] モジュール疎通確認エンドポイントの排他制御・結果表示・ボタン復元を共通化します。
 * @param {object} options - 実行パラメータ
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note すべての動的文字列を textContent で描画し、実行中は二重押下・再読み込み競合を抑止します。
 */
async function runModuleHealthCheck({ setTesting, endpoint, method = 'GET', body = undefined, buttonEl, resultEl, idleButtonText, formatResult }) {
  if (clamAvHealthTesting || ldapHealthTesting || logForwarderHealthTesting || metricsHealthTesting || modulesLoading || moduleConfigSaving) return;
  setTesting(true);

  const reloadBtn = document.getElementById('btn-modules-reload');
  if (buttonEl) {
    buttonEl.disabled = true;
    buttonEl.textContent = '確認中...';
  }
  if (reloadBtn) reloadBtn.disabled = true;

  const showHealthResult = (isSuccess, text) => {
    if (!resultEl) return;
    resultEl.classList.remove('hidden');
    resultEl.style.border = isSuccess ? '1px solid #22c55e' : '1px solid #ef4444';
    resultEl.style.background = isSuccess ? 'rgba(6,78,59,0.28)' : 'rgba(127,29,29,0.32)';
    resultEl.style.color = isSuccess ? '#86efac' : '#fecaca';
    resultEl.textContent = text;
  };

  try {
    const r = await api(endpoint, method, body);
    const checkedIso = new Date().toISOString();
    const checkedAt = typeof formatDisplayDateTime === 'function'
      ? formatDisplayDateTime(checkedIso)
      : new Date().toLocaleTimeString('ja-JP');

    if (!r.ok || !r.data) {
      const errs = extractApiErrorList(r);
      const reason = errs.length > 0 ? errs.join(' / ') : '疎通確認に失敗しました。';
      showHealthResult(false, `接続テストに失敗しました: ${reason} (確認時刻: ${checkedAt})`);
      return;
    }

    const formatted = formatResult(r.data, checkedAt);
    showHealthResult(formatted.isSuccess, formatted.text);
  } catch (err) {
    const reason = err?.message ? String(err.message) : '通信エラーが発生しました。';
    showHealthResult(false, `接続テストに失敗しました: ${reason}`);
  } finally {
    setTesting(false);
    if (buttonEl && buttonEl.isConnected) {
      buttonEl.disabled = false;
      buttonEl.textContent = idleButtonText;
    }
    if (reloadBtn && !modulesLoading && !moduleConfigSaving) {
      reloadBtn.disabled = false;
    }
  }
}

/**
 * [testClamAvHealth] ClamAV 疎通確認エンドポイント(GET /api/v1/modules/clamav/health)を呼び出し、結果を XSS 安全に表示します。
 * @param {HTMLButtonElement} buttonEl - 疎通確認ボタン要素
 * @param {HTMLElement} resultEl - インライン結果表示コンテナ要素
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function testClamAvHealth(buttonEl, resultEl) {
  await runModuleHealthCheck({
    setTesting: (v) => { clamAvHealthTesting = v; },
    endpoint: '/api/v1/modules/clamav/health',
    buttonEl,
    resultEl,
    idleButtonText: '接続テスト (ClamAV 疎通確認)',
    formatResult: (data, checkedAt) => {
      const endpointType = String(data.endpointType || 'Tcp');
      if (data.reachable === true) {
        const ver = String(data.version || '不明');
        return {
          isSuccess: true,
          text: `接続正常 (ClamAV: ${ver} / 接続種別: ${endpointType} / 確認時刻: ${checkedAt})`,
        };
      }
      return {
        isSuccess: false,
        text: `接続失敗: ClamAV (clamd) へ接続できませんでした(接続種別: ${endpointType} / 確認時刻: ${checkedAt})`,
      };
    },
  });
}

/**
 * [testLdapHealth] LDAP 疎通確認エンドポイント(GET /api/v1/modules/ldap/health)を呼び出し、結果を XSS 安全に表示します。
 * @param {HTMLButtonElement} buttonEl - 疎通確認ボタン要素
 * @param {HTMLElement} resultEl - インライン結果表示コンテナ要素
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function testLdapHealth(buttonEl, resultEl) {
  await runModuleHealthCheck({
    setTesting: (v) => { ldapHealthTesting = v; },
    endpoint: '/api/v1/modules/ldap/health',
    buttonEl,
    resultEl,
    idleButtonText: '接続テスト (LDAP 疎通確認)',
    formatResult: (data, checkedAt) => {
      const secMode = String(data.securityMode || 'Ldaps');
      const endpoint = String(data.endpoint || '-');
      const bindText = data.bindSucceeded ? '成功' : '失敗';
      const baseDnText = data.baseDnChecked ? '確認済み' : '失敗';
      const latencyMs = Number.isFinite(Number(data.latencyMs)) ? Number(data.latencyMs) : 0;

      if (data.reachable === true) {
        return {
          isSuccess: true,
          text: `接続正常 (方式: ${secMode} / 接続先: ${endpoint} / Bind: ${bindText} / BaseDN: ${baseDnText} / 応答時間: ${latencyMs} ms / 確認時刻: ${checkedAt})`,
        };
      }
      const detail = String(data.message || 'LDAP サーバーへ接続できませんでした。');
      return {
        isSuccess: false,
        text: `接続失敗: ${detail} (方式: ${secMode} / 接続先: ${endpoint} / Bind: ${bindText} / BaseDN: ${baseDnText} / 確認時刻: ${checkedAt})`,
      };
    },
  });
}

/**
 * [testLogForwarderHealth] SIEM & ログ転送の接続テスト API を呼び出し、転送先ごとの結果を XSS 安全に表示します。
 * @param {HTMLButtonElement} buttonEl - 接続テストボタン要素
 * @param {HTMLElement} resultEl - 結果表示コンテナ要素
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function testLogForwarderHealth(buttonEl, resultEl) {
  await runModuleHealthCheck({
    setTesting: (v) => { logForwarderHealthTesting = v; },
    endpoint: '/api/v1/modules/jinrai.observability.logforwarder/test',
    method: 'POST',
    body: {},
    buttonEl,
    resultEl,
    idleButtonText: '接続テスト (SIEM & ログ転送 疎通確認)',
    formatResult: (data, checkedAt) => {
      const results = Array.isArray(data.results) ? data.results : [];
      const details = results
        .map(item => `${String(item.sink || '-')}: ${item.succeeded ? '成功' : '失敗'} (${Number(item.latencyMs) || 0} ms) - ${String(item.message || '')}`)
        .join(' / ');
      const summary = String(data.summary || (data.allSucceeded ? '接続テストに成功しました。' : '接続テストに失敗しました。'));
      return {
        isSuccess: data.allSucceeded === true,
        text: details ? `${summary} [${details}] (確認時刻: ${checkedAt})` : `${summary} (確認時刻: ${checkedAt})`,
      };
    },
  });
}

/**
 * [testMetricsHealth] 監視メトリクス連携の接続テスト API を呼び出し、各方式の結果を XSS 安全に表示します。
 * @param {HTMLButtonElement} buttonEl - 接続テストボタン要素
 * @param {HTMLElement} resultEl - 結果表示コンテナ要素
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function testMetricsHealth(buttonEl, resultEl) {
  await runModuleHealthCheck({
    setTesting: (v) => { metricsHealthTesting = v; },
    endpoint: '/api/v1/modules/jinrai.observability.metrics/test',
    method: 'POST',
    body: {},
    buttonEl,
    resultEl,
    idleButtonText: '接続テスト (監視メトリクス連携 疎通確認)',
    formatResult: (data, checkedAt) => {
      const results = Array.isArray(data.results) ? data.results : [];
      const details = results
        .map(item => `${String(item.sink || '-')}: ${item.succeeded ? '成功' : '失敗'} (${Number(item.latencyMs) || 0} ms) - ${String(item.message || '')}`)
        .join(' / ');
      const summary = String(data.summary || (data.allSucceeded ? '接続テストに成功しました。' : '接続テストに失敗しました。'));
      return {
        isSuccess: data.allSucceeded === true,
        text: details ? `${summary} [${details}] (確認時刻: ${checkedAt})` : `${summary} (確認時刻: ${checkedAt})`,
      };
    },
  });
}

/**
 * [focusAndHighlightModuleCard] 指定モジュール ID のカードへスムーズスクロールし、短時間ハイライトおよびフォーカスします。
 * @param {string} moduleId - 対象モジュール ID
 * @returns {void} なし
 */
function focusAndHighlightModuleCard(moduleId) {
  const normalized = String(moduleId || '').trim().toLowerCase();
  if (!normalized) return;

  const cards = Array.from(document.querySelectorAll('#modules-list-container .module-card'));
  cards.forEach(c => c.classList.remove('module-card-highlight'));
  const target = cards.find(c => c.dataset.moduleId === normalized);
  if (!target) return;

  if (moduleCardHighlightTimer) {
    clearTimeout(moduleCardHighlightTimer);
    moduleCardHighlightTimer = null;
  }

  target.classList.add('module-card-highlight');
  if (typeof target.scrollIntoView === 'function') {
    target.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }
  if (typeof target.focus === 'function') {
    target.focus({ preventScroll: true });
  }

  moduleCardHighlightTimer = setTimeout(() => {
    target.classList.remove('module-card-highlight');
    moduleCardHighlightTimer = null;
  }, 2600);
}

/**
 * [navigateToModuleCard] モジュール管理画面（SCR-045）へ遷移し、一覧描画完了後に対象モジュールカードへスクロール・強調表示します。
 * @param {string} moduleId - 対象モジュール ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function navigateToModuleCard(moduleId) {
  if (!isServerConnected) return;
  showScreen('SCR-045');
  const startedLoad = await loadModules({ focusModuleId: moduleId });
  if (!startedLoad) {
    requestAnimationFrame(() => focusAndHighlightModuleCard(moduleId));
  }
}

/**
 * [loadModules] サーバーの GET /api/v1/modules エンドポイントからモジュール一覧を取得して表示します。
 * @param {{ manualRefresh?: boolean, feedbackMessage?: string, focusModuleId?: string }} [options] - 手動再読み込み・保存完了・強調表示対象オプション
 * @returns {Promise<boolean>} 読み込み処理を実行した場合は true、他処理実行中でスキップした場合は false
 */
async function loadModules(options = {}) {
  if (modulesLoading || clamAvHealthTesting || ldapHealthTesting || moduleConfigSaving) return false;
  modulesLoading = true;

  const btn = document.getElementById('btn-modules-reload');
  const loadingEl = document.getElementById('modules-loading');
  const emptyEl = document.getElementById('modules-empty');
  const container = document.getElementById('modules-list-container');
  const summaryEl = document.getElementById('modules-summary-text');

  renderInlineErrorBox('modules-error-box', []);
  if (options.manualRefresh || options.feedbackMessage) {
    renderInlineFeedbackBox('modules-feedback-box', '');
  }
  emptyEl?.classList.add('hidden');
  loadingEl?.classList.remove('hidden');
  if (btn) {
    btn.disabled = true;
    btn.textContent = '読込中...';
  }

  try {
    const r = await api('/api/v1/modules');
    if (!r.ok || !Array.isArray(r.data)) {
      if (container) container.replaceChildren();
      if (summaryEl) summaryEl.textContent = '';
      const errs = extractApiErrorList(r);
      renderInlineErrorBox('modules-error-box', errs.length > 0 ? errs : ['モジュール一覧の取得に失敗しました。']);
      return true;
    }

    if (typeof hideModuleHelpTooltip === 'function') hideModuleHelpTooltip();
    renderModulesList(r.data);
    if (options.focusModuleId) {
      requestAnimationFrame(() => focusAndHighlightModuleCard(options.focusModuleId));
    }
    if (options.feedbackMessage) {
      renderInlineFeedbackBox('modules-feedback-box', options.feedbackMessage);
    } else if (options.manualRefresh) {
      renderInlineFeedbackBox('modules-feedback-box', `モジュール一覧を更新しました(${r.data.length} 件)`);
    }
    return true;
  } catch (err) {
    if (container) container.replaceChildren();
    if (summaryEl) summaryEl.textContent = '';
    renderInlineErrorBox('modules-error-box', [err?.message || 'モジュール一覧の取得中に通信エラーが発生しました。']);
    return true;
  } finally {
    modulesLoading = false;
    loadingEl?.classList.add('hidden');
    if (btn) {
      btn.disabled = false;
      btn.textContent = '再読み込み';
    }
  }
}
