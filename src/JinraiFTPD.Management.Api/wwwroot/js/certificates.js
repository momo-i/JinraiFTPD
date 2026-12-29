/**
 * @file certificates.js
 * @description TLS 証明書管理・概要表示・手動インポート・適用/失効/削除・管理 TLS 再読み込み通知・DNS 待機表示
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-29
 */

/**
 * [isManagementUsage] 指定された証明書用途が管理画面 HTTPS 用証明書を切り替えるかどうかを判定します。
 * @param {string|null|undefined} usage - 証明書用途文字列
 * @returns {boolean} ManagementHttps / Management / Both の場合は true
 */
function isManagementUsage(usage) {
  return usage === 'ManagementHttps' || usage === 'Management' || usage === 'Both';
}

/**
 * [showManagementTlsReloadNotice] 管理画面 TLS 証明書切替直後の誤切断ポップアップを抑止し、ページ再読み込み案内バナーを表示します。
 * @param {string} [customMsg] - 任意の案内メッセージ
 * @returns {void} なし
 */
function showManagementTlsReloadNotice(customMsg) {
  isManagementTlsSwitching = true;
  isServerConnected = true;
  pauseAcmeProgressPolling();
  applyDisconnectedUiBlock(false);
  const msgEl = document.getElementById('mgmt-tls-reload-msg');
  if (msgEl) {
    msgEl.textContent = customMsg || '管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。';
  }
  document.getElementById('mgmt-tls-reload-banner')?.classList.remove('hidden');
  const healthEl = document.getElementById('status-health');
  if (healthEl) {
    healthEl.classList.remove('health-ok', 'health-error');
    healthEl.classList.add('health-warn');
    healthEl.textContent = 'Host: TLS切替完了(再読み込み推奨)';
  }
}

/**
 * [reloadForNewManagementCert] 新しい管理画面 TLS 証明書で再接続するため現在のページを再読み込みします。
 * @returns {void} なし
 */
function reloadForNewManagementCert() {
  window.location.reload();
}

/**
 * [dismissManagementTlsReloadNotice] 管理画面 TLS 証明書切替案内バナーを閉じ、切替中フラグを解除します。
 * @returns {void} なし
 */
function dismissManagementTlsReloadNotice() {
  document.getElementById('mgmt-tls-reload-banner')?.classList.add('hidden');
  isManagementTlsSwitching = false;
}

/**
 * [updateAcmeStep4ManagementNotice] Step 4 の管理画面用証明書即時適用に関する事前注記表示を更新します。
 * @returns {void} なし
 */
function updateAcmeStep4ManagementNotice() {
  const noteEl = document.getElementById('acme-wiz-mgmt-switch-note');
  if (!noteEl) return;
  const appliesMgmt = isManagementUsage(v('acme-usage')) && !!document.getElementById('acme-apply-now')?.checked;
  if (!appliesMgmt) {
    noteEl.classList.add('hidden');
    noteEl.textContent = '';
    return;
  }
  const isStaging = v('acme-provider') === 'LetsEncryptStaging';
  noteEl.textContent = isStaging
    ? "※ 管理画面の証明書が切り替わるため、取得完了後にページの再読み込みやブラウザでのステージング証明書確認が必要になる場合があります。Let's Encrypt ステージング環境のため、ブラウザでは警告が表示されます。"
    : '※ 管理画面の証明書が切り替わるため、取得完了後にページの再読み込みやブラウザの証明書確認が必要になる場合があります。';
  noteEl.classList.remove('hidden');
}

/**
 * [setCertReloadButtonBusy] SCR-041 右上「再読込」ボタンの無効化および「読込中...」表示を切り替えます。
 * @param {boolean} busy - 読み込み中の場合は true
 * @returns {void} なし
 */
function setCertReloadButtonBusy(busy) {
  const btn = document.getElementById('btn-cert-reload');
  if (!btn) return;
  btn.disabled = !!busy;
  btn.textContent = busy ? '読込中...' : '再読み込み';
}

/**
 * [showCertReloadInlineMessage] SCR-041 右上「再読込」ボタン横に更新完了または失敗のインラインフィードバックを表示します。
 * @param {string} msg - 表示メッセージ（空文字で非表示）
 * @param {boolean} [isError=false] - エラー表示時は true
 * @param {number} [autoHideMs=4500] - 自動非表示までのミリ秒（0 以下で維持）
 * @returns {void} なし
 */
function showCertReloadInlineMessage(msg, isError = false, autoHideMs = 4500) {
  if (certReloadToastTimer) {
    clearTimeout(certReloadToastTimer);
    certReloadToastTimer = null;
  }
  const el = document.getElementById('cert-reload-inline-msg');
  if (!el) return;
  if (!msg) {
    el.classList.add('hidden');
    el.classList.remove('error');
    el.textContent = '';
    return;
  }
  el.textContent = msg;
  el.classList.toggle('error', !!isError);
  el.classList.remove('hidden');
  if (autoHideMs > 0) {
    certReloadToastTimer = setTimeout(() => {
      el.classList.add('hidden');
      el.classList.remove('error');
      el.textContent = '';
      certReloadToastTimer = null;
    }, autoHideMs);
  }
}

let cachedCertOverview = null;
let activePendingDnsCertId = null;
let pendingRevokeCertId = null;

let lastCertDiagnosticLogText = '';

/**
 * [showCertFeedback] SCR-041 の結果通知バナーへメッセージを表示します。
 * @param {string} msg - 表示メッセージ（空文字で非表示）
 * @param {boolean} [isError=false] - エラー時は true
 * @returns {void} なし
 */
function showCertFeedback(msg, isError = false) {
  const el = document.getElementById('cert-op-msg');
  if (!el) return;
  if (!msg) {
    el.classList.add('hidden');
    el.textContent = '';
    return;
  }
  el.classList.remove('hidden');
  el.style.borderColor = isError ? '#ef4444' : '#22c55e';
  el.style.background = isError ? 'rgba(127,29,29,0.28)' : 'rgba(6,78,59,0.28)';
  el.style.color = isError ? '#fecaca' : '#86efac';
  el.textContent = msg;
}

/**
 * [clearCertErrorDetails] SCR-041 の検証エラー詳細ログ表示枠を非表示へ戻します。
 * @returns {void} なし
 */
function clearCertErrorDetails() {
  lastCertDiagnosticLogText = '';
  const wrap = document.getElementById('cert-error-details-wrap');
  const pre = document.getElementById('cert-error-details-pre');
  if (pre) pre.textContent = '';
  if (wrap) {
    wrap.open = false;
    wrap.classList.add('hidden');
  }
}

/**
 * [formatCertErrorDetailsText] バックエンドが返却した構造化エラーと診断ログをモノスペース表示文字列へ整形します。
 * @param {unknown} data - API レスポンスデータオブジェクト
 * @returns {string} 整形済み詳細ログ文字列（該当フィールドがない場合は空文字）
 */
function formatCertErrorDetailsText(data) {
  if (!data || typeof data !== 'object') return '';
  const lines = [];
  if (data.targetDomain) lines.push(`対象ドメイン      : ${data.targetDomain}`);
  if (data.expectedTxtRecordName) lines.push(`期待 TXT レコード : ${data.expectedTxtRecordName}`);
  if (data.expectedTxtValue) lines.push(`期待 TXT 値       : ${data.expectedTxtValue}`);
  if (data.acmeStatus) lines.push(`ACME ステータス   : ${data.acmeStatus}`);
  if (data.acmeErrorType) lines.push(`CA エラー種別     : ${data.acmeErrorType}`);
  if (data.acmeErrorDetail) lines.push(`CA エラー詳細     : ${data.acmeErrorDetail}`);
  if (Array.isArray(data.diagnosticLogs) && data.diagnosticLogs.length > 0) {
    if (lines.length > 0) lines.push('');
    lines.push('--- 時系列診断ログ ---');
    data.diagnosticLogs.forEach(item => lines.push(String(item)));
  }
  return lines.join('\n');
}

/**
 * [renderCertErrorDetails] ACME 検証・取得失敗時に詳細エラーログパネルを描画します。
 * @param {unknown} data - 構造化エラーレスポンスデータ
 * @returns {void} なし
 */
function renderCertErrorDetails(data) {
  const text = formatCertErrorDetailsText(data);
  if (!text) {
    clearCertErrorDetails();
    return;
  }
  lastCertDiagnosticLogText = text;
  const wrap = document.getElementById('cert-error-details-wrap');
  const pre = document.getElementById('cert-error-details-pre');
  if (pre) pre.textContent = text;
  if (wrap) {
    wrap.classList.remove('hidden');
    wrap.open = false;
  }
}

/**
 * [copyCertErrorDiagnosticLogs] 表示中の検証エラー詳細ログをクリップボードへコピーします。
 * @returns {void} なし
 */
function copyCertErrorDiagnosticLogs() {
  if (!lastCertDiagnosticLogText) return;
  copyTextWithFeedback(lastCertDiagnosticLogText);
  showCertFeedback('検証エラー詳細ログをコピーしました。', false);
}

/**
 * [formatRemainingDaysBadgeHtml] 有効期限の残日数に応じた色分けバッジ HTML を生成します。
 * @param {number} days - 残り日数
 * @param {string} status - 証明書状態文字列
 * @returns {string} HTML バッジ文字列
 */
function formatRemainingDaysBadgeHtml(days, status) {
  if (status === 'Revoked') {
    return '<span class="health-badge health-error">失効済 (Revoked)</span>';
  }
  if (status === 'PendingChallenge') {
    return '<span class="health-badge health-warn">認証待機中</span>';
  }
  if (days <= 0 || status === 'Expired') {
    return `<span class="health-badge health-error">期限切れ (${days}日)</span>`;
  }
  if (days < 30) {
    return `<span class="health-badge health-warn">残り ${days} 日(更新推奨)</span>`;
  }
  return `<span class="health-badge health-ok">残り ${days} 日</span>`;
}

/**
 * [formatCertStatusBadgeHtml] 証明書ステータスに対応する状態バッジ HTML を返します。
 * @param {string} status - 状態文字列
 * @returns {string} HTML バッジ文字列
 */
function formatCertStatusBadgeHtml(status) {
  switch (status) {
    case 'Active': return '<span class="health-badge health-ok">適用中</span>';
    case 'PendingChallenge': return '<span class="health-badge health-warn">待機中</span>';
    case 'Revoked': return '<span class="health-badge health-error">失効済</span>';
    case 'Expired': return '<span class="health-badge health-error">期限切れ</span>';
    default: return '<span class="health-badge" style="border:1px solid var(--border);color:var(--muted);">待機 / 非適用</span>';
  }
}

/**
 * [renderActiveCertCard] 上段の FTPS 用／管理画面用アクティブ証明書カードを描画します。
 * @param {string} elementId - 描画先カード要素 ID
 * @param {string} title - カード見出し
 * @param {object|null} card - ActiveCertificateCardDto オブジェクト
 * @returns {void} なし
 */
function renderActiveCertCard(elementId, title, card) {
  const el = document.getElementById(elementId);
  if (!el) return;
  if (!card) {
    el.innerHTML = `<h3 style="margin-top:0;color:#38bdf8;">${esc(title)}</h3><div class="muted">未設定(適用中の証明書はありません)</div>`;
    return;
  }
  const domainsText = (card.domains && card.domains.length > 0) ? card.domains.join(', ') : (card.subject || '-');
  const expText = card.notAfterUtc ? formatDisplayDateTime(card.notAfterUtc, 'datetime-sec') : '-';
  const srcBadge = card.isFallbackSelfSigned
    ? '<span class="health-badge health-warn">自己署名 (既定)</span>'
    : `<span class="health-badge" style="border:1px solid #38bdf8;color:#7dd3fc;">${esc(card.sourceType === 'Acme' ? 'ACME' : '手動')}</span>`;
  el.innerHTML = `
    <div style="display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:8px;">
      <h3 style="margin:0;color:#38bdf8;">${esc(title)}</h3>
      ${srcBadge}
    </div>
    <div style="font-size:13px;line-height:1.7;">
      <div><span class="muted">表示名:</span> <strong>${esc(card.name || '-')}</strong></div>
      <div><span class="muted">対象ドメイン (CN/SAN):</span> <code>${esc(domainsText)}</code></div>
      <div><span class="muted">発行者:</span> ${esc(card.issuer || '-')}</div>
      <div><span class="muted">有効期限 (${esc(getDisplayTimeZoneLabel())}):</span> <strong>${esc(expText)}</strong> ${formatRemainingDaysBadgeHtml(card.remainingDays ?? 0, card.status)}</div>
    </div>
  `;
}

/**
 * [renderCertificatesView] cachedCertOverview の内容をもとに SCR-041 の上段カードおよび中段一覧テーブルを描画します。
 * @returns {void} なし
 */
/**
 * [formatVerificationStatusMini] 証明書の検証進捗ステータスをテーブル先頭列向けの短縮ラベル＆色へ変換します。
 * @param {string|null|undefined} status - 進捗ステータス（Running / Succeeded / Failed / Cancelled）
 * @returns {string} 短縮ステータス表示 HTML（未存在時は空文字）
 */
function formatVerificationStatusMini(status) {
  switch (status) {
    case 'Running': return '<div style="font-size:10px;color:#fde68a;font-weight:600;margin-top:2px;">実行中</div>';
    case 'Succeeded': return '<div style="font-size:10px;color:#86efac;font-weight:600;margin-top:2px;">完了</div>';
    case 'Failed': return '<div style="font-size:10px;color:#fecaca;font-weight:600;margin-top:2px;">失敗</div>';
    case 'Cancelled': return '<div style="font-size:10px;color:#cbd5e1;font-weight:600;margin-top:2px;">中止</div>';
    default: return '';
  }
}

/**
 * [renderCertificatesView] cachedCertOverview の内容をもとに SCR-041 の上段カードおよび中段一覧テーブルを描画します。
 * @returns {void} なし
 */
function renderCertificatesView() {
  const ov = cachedCertOverview;
  if (!ov) return;
  renderActiveCertCard('cert-card-ftps', 'FTPS サーバー用アクティブ証明書', ov.activeFtps);
  renderActiveCertCard('cert-card-mgmt', '管理画面(Web UI / API)用アクティブ証明書', ov.activeManagement);

  const tbody = document.getElementById('cert-tbody');
  if (!tbody) return;
  const items = Array.isArray(ov.items) ? ov.items : [];
  if (items.length === 0) {
    tbody.innerHTML = '<tr><td colspan="9" class="muted">登録済みの証明書はありません(上段の既定自己署名証明書で稼働中)</td></tr>';
    return;
  }

  const activeFtpsId = ov.activeFtps?.certificateId ? String(ov.activeFtps.certificateId).toLowerCase() : null;
  const activeMgmtId = ov.activeManagement?.certificateId ? String(ov.activeManagement.certificateId).toLowerCase() : null;

  tbody.innerHTML = items.map(c => {
    const usageTags = [];
    if (c.isActiveForFtps) usageTags.push('FTPS適用中');
    if (c.isActiveForManagement) usageTags.push('管理画面適用中');
    const usageLabel = usageTags.length > 0 ? usageTags.join(' / ') : (c.usage || '-');
    const domains = (c.domains && c.domains.length > 0) ? c.domains.join(', ') : (c.subject || '-');
    const method = c.sourceType === 'Acme'
      ? `ACME (${c.acmeProvider || '-'} / ${c.challengeType || '-'})`
      : '手動インポート';
    const expStr = c.notAfterUtc ? formatDisplayDateTime(c.notAfterUtc, 'datetime-sec') : '-';
    const remHtml = formatRemainingDaysBadgeHtml(c.remainingDays ?? 0, c.status);
    const canSelectProg = c.sourceType === 'Acme' || !!c.hasVerificationProgress;
    const isChecked = selectedProgressCertId && String(selectedProgressCertId).toLowerCase() === String(c.id).toLowerCase();
    const progMini = formatVerificationStatusMini(c.verificationStatus);
    const certIdLower = String(c.id || '').toLowerCase();
    const isAppliedFtps = activeFtpsId ? (certIdLower === activeFtpsId) : !!c.isActiveForFtps;
    const isAppliedMgmt = activeMgmtId ? (certIdLower === activeMgmtId) : !!c.isActiveForManagement;
    const radioCell = `<td data-label="進捗" style="text-align:center;vertical-align:middle;">
      <input type="radio"
             name="cert-progress-radio"
             class="cert-progress-radio"
             data-cert-id="${esc(c.id)}"
             ${isChecked ? 'checked' : ''}
             ${canSelectProg ? '' : 'disabled'}
             title="${canSelectProg ? '選択した証明書の検証進捗ログを表示します' : 'ACME 証明書以外には進捗ログはありません'}"
             onchange="selectCertProgress(${escJsAttr(c.id)})" />
      ${progMini}
    </td>`;

    const actions = [];
    if (c.status !== 'Revoked' && c.status !== 'PendingChallenge') {
      actions.push(`<button type="button" class="small" ${isAppliedFtps ? 'disabled title="FTPS 用として適用済みです"' : ''} onclick="applyCertificate(${escJsAttr(c.id)}, 'Ftps')">FTPSへ適用</button>`);
      actions.push(`<button type="button" class="small" ${isAppliedMgmt ? 'disabled title="管理画面用として適用済みです"' : ''} onclick="applyCertificate(${escJsAttr(c.id)}, 'ManagementHttps')">管理画面へ適用</button>`);
    }
    if (c.sourceType === 'Acme' && c.status === 'PendingChallenge') {
      actions.push(`<button type="button" class="primary" style="padding:3px 8px;font-size:11px;" onclick="completeAcmeDns01(${escJsAttr(c.id)})">DNS検証完了</button>`);
      actions.push(`<button type="button" class="small" style="background:#0284c7;padding:3px 8px;font-size:11px;" onclick="recheckAcmeCertificate(${escJsAttr(c.id)})">認証状況を再確認</button>`);
    } else if (c.sourceType === 'Acme') {
      actions.push(`<button type="button" class="small" onclick="reissueCertificate(${escJsAttr(c.id)})">今すぐ更新/再取得</button>`);
    }
    if (c.sourceType === 'Acme' && c.status !== 'Revoked') {
      actions.push(`<button type="button" class="danger" style="padding:3px 8px;font-size:11px;" onclick="openRevokeCertModal(${escJsAttr(c.id)})">失効 (Revoke)</button>`);
    }
    if (!(c.isActiveForFtps || c.isActiveForManagement) || c.status === 'Revoked') {
      actions.push(`<button type="button" class="small" onclick="deleteCertificate(${escJsAttr(c.id)})">削除</button>`);
    }

    return `<tr data-cert-id="${esc(c.id)}">
      ${radioCell}
      <td data-label="表示名"><strong>${esc(c.name)}</strong></td>
      <td data-label="用途">${esc(usageLabel)}</td>
      <td data-label="ドメイン (CN / SAN)"><code>${esc(domains)}</code></td>
      <td data-label="発行者">${esc(c.issuer || '-')}</td>
      <td data-label="取得方式">${esc(method)}</td>
      <td data-label="有効期限(残り日数)">${esc(expStr)}<br />${remHtml}</td>
      <td data-label="状態">${formatCertStatusBadgeHtml(c.status)}</td>
      <td data-label="操作" style="white-space:nowrap;"><div style="display:flex;flex-wrap:wrap;gap:4px;">${actions.join('')}</div></td>
    </tr>`;
  }).join('');

  const pendingCert = items.find(i => i.status === 'PendingChallenge' && i.pendingDnsChallenges && i.pendingDnsChallenges.length > 0);
  if (pendingCert) {
    renderPendingDnsPanel(pendingCert.id, pendingCert.pendingDnsChallenges);
  }
  if (typeof enhanceCertTableWithAutoReloadUi === 'function') {
    enhanceCertTableWithAutoReloadUi(items);
  }
}

let activePendingBind9Text = '';
let activePendingDigCommand = '';

/**
 * [formatBind9TxtRecordLine] 単一の DNS-01 チャレンジ情報を BIND9 ゾーンファイル追記用の FQDN 形式 1 行へ整形します。
 * @param {string} recordName - TXT レコード名（末尾ドット有無を問わず FQDN 化）
 * @param {string} txtValue - TXT レコード値
 * @param {number} [ttlSeconds=60] - TTL 秒数
 * @returns {string} BIND9 ゾーンレコード行
 */
function formatBind9TxtRecordLine(recordName, txtValue, ttlSeconds = 60) {
  const normalized = String(recordName ?? '').trim().replace(/\.+$/, '');
  if (!normalized) return '';
  const ttl = Math.max(1, Number(ttlSeconds) || 60);
  const escapedVal = String(txtValue ?? '').trim().replace(/\\/g, '\\\\').replace(/"/g, '\\"');
  return `${normalized}. ${ttl} IN TXT "${escapedVal}"`;
}

/**
 * [formatBind9TxtZoneBlock] 複数の DNS-01 チャレンジ項目を改行区切りの BIND9 ゾーンレコード群へ整形します。
 * @param {Array<object>} challenges - TXT レコード項目配列
 * @returns {string} 改行区切りの BIND9 テキスト
 */
function formatBind9TxtZoneBlock(challenges) {
  if (!Array.isArray(challenges) || challenges.length === 0) return '';
  return challenges
    .map(ch => formatBind9TxtRecordLine(ch.recordName, ch.txtValue, 60))
    .filter(Boolean)
    .join('\n');
}

/**
 * [formatDigVerifyCommands] 待機中 TXT レコードの反映確認用 dig コマンド群を生成します。
 * @param {Array<object>} challenges - TXT レコード項目配列
 * @returns {string} dig コマンド文字列
 */
function formatDigVerifyCommands(challenges) {
  if (!Array.isArray(challenges) || challenges.length === 0) return '';
  const seen = new Set();
  const cmds = [];
  challenges.forEach(ch => {
    const name = String(ch.recordName ?? '').trim().replace(/\.+$/, '');
    if (!name || seen.has(name.toLowerCase())) return;
    seen.add(name.toLowerCase());
    cmds.push(`dig +short TXT ${name}`);
  });
  return cmds.join('\n');
}

/**
 * [copyPendingDnsBind9Block] BIND9 ゾーンファイル形式の全レコード行をクリップボードへコピーします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyPendingDnsBind9Block() {
  if (!activePendingBind9Text) return;
  await copyTextWithFeedback(activePendingBind9Text);
  showCertFeedback('BIND9 ゾーンファイル形式の TXT レコードをコピーしました。', false);
}

/**
 * [copyPendingDnsDigCommand] 反映確認用 dig コマンド例をクリップボードへコピーします。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function copyPendingDnsDigCommand() {
  if (!activePendingDigCommand) return;
  await copyTextWithFeedback(activePendingDigCommand);
  showCertFeedback('反映確認用 dig コマンドをコピーしました。', false);
}

/**
 * [renderPendingDnsPanel] DNS-01 手動チャレンジで登録すべき TXT レコード一覧および BIND9 形式パネルを描画します。
 * @param {string} certId - 待機中証明書 ID
 * @param {Array<object>} challenges - TXT レコード項目配列
 * @returns {void} なし
 */
function renderPendingDnsPanel(certId, challenges) {
  const box = document.getElementById('acme-pending-dns-box');
  const list = document.getElementById('acme-pending-dns-list');
  const bind9El = document.getElementById('acme-pending-dns-bind9-code');
  const digEl = document.getElementById('acme-pending-dns-dig-code');
  if (!box || !list) return;
  if (!challenges || challenges.length === 0) {
    activePendingDnsCertId = null;
    activePendingBind9Text = '';
    activePendingDigCommand = '';
    box.classList.add('hidden');
    list.innerHTML = '';
    if (bind9El) bind9El.textContent = '';
    if (digEl) digEl.textContent = '';
    return;
  }
  activePendingDnsCertId = certId;
  activePendingBind9Text = formatBind9TxtZoneBlock(challenges);
  activePendingDigCommand = formatDigVerifyCommands(challenges);
  box.classList.remove('hidden');
  list.innerHTML = challenges.map(ch => `
    <div style="border:1px solid var(--border);border-radius:6px;padding:8px 10px;background:var(--bg);margin-bottom:6px;font-size:13px;">
      <div><strong>対象ドメイン:</strong> <code>${esc(ch.domain)}</code></div>
      <div style="margin-top:4px;"><strong>TXT レコード名:</strong> <code>${esc(ch.recordName)}</code>
        <button type="button" class="small" style="margin-left:6px;" onclick="copyTextWithFeedback(${escJsAttr(ch.recordName)}); showCertFeedback('レコード名をコピーしました');">コピー</button>
      </div>
      <div style="margin-top:4px;"><strong>TXT レコード値:</strong> <code>${esc(ch.txtValue)}</code>
        <button type="button" class="small" style="margin-left:6px;" onclick="copyTextWithFeedback(${escJsAttr(ch.txtValue)}); showCertFeedback('TXT 値をコピーしました');">コピー</button>
      </div>
    </div>
  `).join('');
  if (bind9El) bind9El.textContent = activePendingBind9Text;
  if (digEl) digEl.textContent = activePendingDigCommand;
}

/**
 * [loadCerts] GET /api/v1/certificates/overview を呼び出して SCR-041 の整合性チェック・ステータスカードおよび一覧を更新します。
 * @param {{skipDraftLoad?: boolean, skipProgressLoad?: boolean, manualRefresh?: boolean, keepProgressSelection?: boolean}} [options] - ドラフトや進捗パネル制御オプション
 * @returns {Promise<void>} 完了時に解決する Promise
 * @note 初期表示・手動再読込・画面遷移直後はサーバー上の進捗データを消さずにパネルとラジオ選択を非表示へリセットし、フォールバック発生時は切替通知を表示します。
 */
async function loadCerts(options = {}) {
  if (options.manualRefresh && certReloadInFlight) return;
  certReloadInFlight = true;
  setCertReloadButtonBusy(true);
  let loadErrorMsg = '';
  try {
    if (!options.keepProgressSelection) {
      resetProgressPanelSelection();
    }
    bindAcmeDraftAutoSaveListeners();
    setAcmeWizardStep(acmeWizardStep);
    renderAcmeHookBuilder();
    if (!options.skipDraftLoad) {
      try {
        await loadAcmeWizardDraft();
      } catch (draftErr) {
        console.warn('ACME wizard draft load warning:', draftErr);
      }
    }
    if (options.keepProgressSelection && selectedProgressCertId && !options.skipProgressLoad) {
      try {
        await refreshAcmeVerificationProgress(selectedProgressCertId);
      } catch (progErr) {
        console.warn('ACME progress load warning:', progErr);
      }
    }

    const r = await api('/api/v1/certificates/overview');
    if (r.tlsChanged) {
      showManagementTlsReloadNotice();
      return;
    }
    if (!r.ok) {
      loadErrorMsg = extractApiError(r) || '証明書一覧の取得に失敗しました。';
      showCertFeedback(loadErrorMsg, true);
      if (options.manualRefresh) {
        showCertReloadInlineMessage(loadErrorMsg, true, 7000);
      }
      renderCertErrorDetails(r.data);
      renderCertificatesLoadError(loadErrorMsg);
      return;
    }

    const payload = r.data && typeof r.data === 'object'
      ? r.data
      : { activeFtps: null, activeManagement: null, items: [] };
    cachedCertOverview = {
      activeFtps: payload.activeFtps || null,
      activeManagement: payload.activeManagement || null,
      items: Array.isArray(payload.items) ? payload.items : []
    };
    renderCertificatesView();

    if (payload.managementCertSwitched) {
      const noticeMsg = payload.fallbackTriggered
        ? (payload.fallbackManagementCertificateName
            ? `管理画面の TLS 証明書が無効状態だったため、フォールバック証明書 ${payload.fallbackManagementCertificateName} へ切り替えました。新しい証明書で再接続するため、ページを再読み込みしてください。`
            : '管理画面の TLS 証明書が無効状態だったため、フォールバック証明書へ切り替えました。新しい証明書で再接続するため、ページを再読み込みしてください。')
        : '管理画面の TLS 証明書を再反映しました。新しい証明書で再接続するため、ページを再読み込みしてください。';
      showManagementTlsReloadNotice(noticeMsg);
      showCertFeedback(payload.fallbackMessage || noticeMsg, false);
      if (options.manualRefresh) {
        showCertReloadInlineMessage(noticeMsg, false, 7000);
      }
    } else {
      if (!options.preserveManagementReloadBanner) {
        dismissManagementTlsReloadNotice();
      }
      if (payload.fallbackTriggered) {
        const ftpsTarget = payload.fallbackFtpsCertificateName || 'システム既定自己署名証明書';
        const fallbackMsg = payload.fallbackMessage
          || `無効な FTPS 証明書を検出し、フォールバック証明書(${ftpsTarget})へ切り替えました。`;
        showCertFeedback(fallbackMsg, false);
        if (options.manualRefresh) {
          showCertReloadInlineMessage(fallbackMsg, false, 7000);
        }
      } else if (options.manualRefresh) {
        const updatedTimeStr = formatDisplayDateTime(new Date().toISOString(), 'time-sec');
        showCertReloadInlineMessage(`証明書一覧を更新しました(${updatedTimeStr})`, false, 4500);
      }
    }
  } catch (err) {
    loadErrorMsg = err?.message || '証明書画面の初期化中に予期しないエラーが発生しました。';
    showCertFeedback(loadErrorMsg, true);
    if (options.manualRefresh) {
      showCertReloadInlineMessage(loadErrorMsg, true, 7000);
    }
    renderCertificatesLoadError(loadErrorMsg);
  } finally {
    certReloadInFlight = false;
    setCertReloadButtonBusy(false);
    clearStaleCertLoadingPlaceholders(loadErrorMsg);
  }
}

/**
 * [renderCertificatesLoadError] 証明書概要取得失敗時に上段カード・一覧テーブルへ明示的なエラー状態を描画します。
 * @param {string} errMsg - エラーメッセージ
 * @returns {void} なし
 */
function renderCertificatesLoadError(errMsg) {
  const safeErr = esc(errMsg || '証明書情報の取得に失敗しました。');
  const ftpsEl = document.getElementById('cert-card-ftps');
  if (ftpsEl) {
    ftpsEl.innerHTML = `<h3 style="margin-top:0;color:#38bdf8;">FTPS サーバー用アクティブ証明書</h3><div style="color:#fecaca;">読み込み失敗: ${safeErr}</div>`;
  }
  const mgmtEl = document.getElementById('cert-card-mgmt');
  if (mgmtEl) {
    mgmtEl.innerHTML = `<h3 style="margin-top:0;color:#38bdf8;">管理画面(Web UI / API)用アクティブ証明書</h3><div style="color:#fecaca;">読み込み失敗: ${safeErr}</div>`;
  }
  const tbody = document.getElementById('cert-tbody');
  if (tbody) {
    tbody.innerHTML = `<tr><td colspan="9" style="color:#fecaca;">証明書一覧の読み込みに失敗しました: ${safeErr}(「再読み込み」ボタンでお試しください)</td></tr>`;
  }
}

/**
 * [clearStaleCertLoadingPlaceholders] 予期しない経路で「読み込み中...」が残存した場合にフォールバック表示へ置き換えます。
 * @param {string} errMsg - 直近のエラーメッセージ（正常時は空文字）
 * @returns {void} なし
 */
function clearStaleCertLoadingPlaceholders(errMsg) {
  const ftpsEl = document.getElementById('cert-card-ftps');
  if (ftpsEl && ftpsEl.textContent && ftpsEl.textContent.includes('読み込み中...')) {
    renderActiveCertCard('cert-card-ftps', 'FTPS サーバー用アクティブ証明書', null);
  }
  const mgmtEl = document.getElementById('cert-card-mgmt');
  if (mgmtEl && mgmtEl.textContent && mgmtEl.textContent.includes('読み込み中...')) {
    renderActiveCertCard('cert-card-mgmt', '管理画面(Web UI / API)用アクティブ証明書', null);
  }
  const tbody = document.getElementById('cert-tbody');
  if (tbody && tbody.textContent && tbody.textContent.includes('読み込み中...')) {
    tbody.innerHTML = errMsg
      ? `<tr><td colspan="9" style="color:#fecaca;">証明書一覧の読み込みに失敗しました: ${esc(errMsg)}</td></tr>`
      : '<tr><td colspan="9" class="muted">登録済みの証明書はありません(上段の既定自己署名証明書で稼働中)</td></tr>';
  }
}

/**
 * [showManualCertError] 既存証明書の手動インポートタブ上部へインライン検証エラーを箇条書き表示（またはクリア）します。
 * @param {string[]|string} errors - 表示するエラーメッセージ一覧（空で非表示）
 * @returns {void} なし
 */
function showManualCertError(errors) {
  const box = document.getElementById('cert-manual-error');
  if (!box) return;
  const list = (Array.isArray(errors) ? errors : [errors])
    .map(x => String(x || '').trim().replace(/^[・•]\s*/, ''))
    .filter(Boolean);
  const unique = Array.from(new Set(list));
  if (unique.length === 0) {
    box.classList.add('hidden');
    box.innerHTML = '';
    return;
  }
  box.innerHTML = unique.map(e => `<div>・${esc(e)}</div>`).join('');
  box.classList.remove('hidden');
}

/**
 * [switchCertTab] SCR-041 下段の証明書追加タブ（ACME / 手動インポート）を切り替えます。
 * @param {'acme'|'manual'} tab - 表示するタブ識別子
 * @returns {void} なし
 */
function switchCertTab(tab) {
  const isAcme = tab !== 'manual';
  document.getElementById('cert-tab-acme')?.classList.toggle('hidden', !isAcme);
  document.getElementById('cert-tab-manual')?.classList.toggle('hidden', isAcme);
  document.getElementById('cert-tab-btn-acme')?.classList.toggle('active', isAcme);
  document.getElementById('cert-tab-btn-manual')?.classList.toggle('active', !isAcme);
  showManualCertError([]);
}

/**
 * [applyCertificate] 指定証明書を指定用途（Ftps / ManagementHttps）へ適用します。
 * @param {string} certId - 証明書 ID
 * @param {string} usage - 適用用途
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function applyCertificate(certId, usage) {
  const affectsMgmt = isManagementUsage(usage);
  if (affectsMgmt) {
    isManagementTlsSwitching = true;
  }
  const r = await api(`/api/v1/certificates/${certId}/apply`, 'POST', { usage });
  if (!r.ok) {
    if (affectsMgmt && (r.tlsChanged || r.networkError)) {
      showManagementTlsReloadNotice();
      showCertFeedback('管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。', false);
      return;
    }
    if (affectsMgmt) {
      isManagementTlsSwitching = false;
    }
    showCertFeedback(extractApiError(r), true);
    renderCertErrorDetails(r.data);
    return;
  }
  clearCertErrorDetails();
  showCertFeedback(`証明書を ${usage} へ適用しました。`, false);
  if (affectsMgmt) {
    showManagementTlsReloadNotice();
  }
  await loadCerts({ preserveManagementReloadBanner: affectsMgmt });
}

/**
 * [reissueCertificate] 指定された ACME 証明書を新しい秘密鍵で今すぐ更新／再取得します。
 * @param {string} certId - 証明書 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function reissueCertificate(certId) {
  const targetCert = (cachedCertOverview?.items || []).find(c => String(c.id).toLowerCase() === String(certId).toLowerCase());
  const affectsMgmt = !!(targetCert?.isActiveForManagement || isManagementUsage(targetCert?.usage));
  pendingAcmeJobAppliesManagementTls = affectsMgmt;
  clearCertErrorDetails();
  showCertFeedback('ACME 証明書の更新・再取得ジョブを開始しています...', false);
  const r = await api(`/api/v1/certificates/${certId}/reissue`, 'POST', { applyAfterReissue: true }, {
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
    selectedProgressCertId = r.data?.certificateId || certId;
    syncCertProgressRadioChecks();
    renderAcmeProgressPanel(r.data);
    showCertFeedback(r.data?.summaryMessage || 'バックグラウンドで証明書を更新中です...', false);
    return;
  }
  pendingAcmeJobAppliesManagementTls = false;
  clearCertErrorDetails();
  if (r.data?.pendingDnsChallenges && r.data.pendingDnsChallenges.length > 0) {
    renderPendingDnsPanel(r.data.certificate.id, r.data.pendingDnsChallenges);
  } else if (affectsMgmt) {
    showManagementTlsReloadNotice();
  }
  showCertFeedback(r.data?.message || '証明書を再取得しました。', false);
  await loadCerts({ preserveManagementReloadBanner: affectsMgmt && !(r.data?.pendingDnsChallenges && r.data.pendingDnsChallenges.length > 0) });
}

/**
 * [openRevokeCertModal] 失効確認モーダルを開きます。
 * @param {string} certId - 失効対象の証明書 ID
 * @returns {void} なし
 */
function openRevokeCertModal(certId) {
  pendingRevokeCertId = certId;
  document.getElementById('revoke-reason').value = 'Unspecified';
  document.getElementById('revoke-reissue-after').checked = false;
  document.getElementById('cert-revoke-modal').classList.remove('hidden');
}

/**
 * [closeRevokeCertModal] 失効確認モーダルを閉じます。
 * @returns {void} なし
 */
function closeRevokeCertModal() {
  pendingRevokeCertId = null;
  document.getElementById('cert-revoke-modal').classList.add('hidden');
}

/**
 * [confirmRevokeCertificate] 失効確認モーダルで選択した理由・再取得オプションで Revoke API を実行し、管理画面証明書フォールバック時は再読み込み案内を表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function confirmRevokeCertificate() {
  if (!pendingRevokeCertId) return;
  const certId = pendingRevokeCertId;
  const reason = v('revoke-reason') || 'Unspecified';
  const reissueAfterRevoke = !!document.getElementById('revoke-reissue-after')?.checked;
  const targetCert = (cachedCertOverview?.items || []).find(
    c => String(c.id).toLowerCase() === String(certId).toLowerCase()
  );
  const affectsMgmt = !!(targetCert?.isActiveForManagement || (reissueAfterRevoke && isManagementUsage(targetCert?.usage)));
  if (affectsMgmt) {
    isManagementTlsSwitching = true;
  }

  closeRevokeCertModal();
  clearCertErrorDetails();
  showCertFeedback('CA へ証明書失効 (Revoke) を要求中です...', false);
  const r = await api(`/api/v1/certificates/${certId}/revoke`, 'POST', {
    reason,
    reissueAfterRevoke,
    applyAfterReissue: true
  }, {
    timeoutMs: 120000,
    suppressDisconnectOnTimeout: true
  });
  if (!r.ok) {
    if (affectsMgmt && (r.tlsChanged || r.networkError)) {
      const fallbackMsg = '管理画面の TLS 証明書がフォールバック証明書へ切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。';
      showManagementTlsReloadNotice(fallbackMsg);
      showCertFeedback(fallbackMsg, false);
      return;
    }
    if (affectsMgmt) {
      isManagementTlsSwitching = false;
    }
    showCertFeedback(extractApiError(r), true);
    renderCertErrorDetails(r.data);
    return;
  }
  clearCertErrorDetails();
  if (r.data?.pendingDnsChallenges && r.data.pendingDnsChallenges.length > 0 && r.data?.reissuedCertificate) {
    renderPendingDnsPanel(r.data.reissuedCertificate.id, r.data.pendingDnsChallenges);
  }

  const mgmtSwitched = !!r.data?.managementCertSwitched;
  if (mgmtSwitched) {
    const fallbackMgmtName = r.data?.fallbackManagementCertificateName
      ? `(切替先: ${r.data.fallbackManagementCertificateName})`
      : '';
    const noticeMsg = `管理画面の TLS 証明書がフォールバック証明書へ切り替わりました${fallbackMgmtName}。新しい証明書で再接続するため、ページを再読み込みしてください。`;
    showManagementTlsReloadNotice(noticeMsg);
    showCertFeedback(r.data?.message || noticeMsg, false);
  } else {
    if (affectsMgmt) {
      isManagementTlsSwitching = false;
    }
    let feedbackMsg = r.data?.message || '証明書を失効しました。';
    if (r.data?.fallbackApplied && r.data?.fallbackFtpsCertificateName && !feedbackMsg.includes(r.data.fallbackFtpsCertificateName)) {
      feedbackMsg += `(FTPS フォールバック先: ${r.data.fallbackFtpsCertificateName})`;
    }
    showCertFeedback(feedbackMsg, false);
  }
  await loadCerts({ preserveManagementReloadBanner: mgmtSwitched });
}

/**
 * [deleteCertificate] 適用中でない証明書または失効済み証明書を削除します。
 * @param {string} certId - 証明書 ID
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function deleteCertificate(certId) {
  const r = await api(`/api/v1/certificates/${certId}`, 'DELETE');
  if (!r.ok) {
    showCertFeedback(extractApiError(r), true);
    return;
  }
  showCertFeedback('証明書を削除しました。', false);
  await loadCerts();
}

/**
 * [loadPemFromFileInput] ローカルファイル選択（.pem / .crt / .key）の内容をテキストエリアへ読み込みプレビューを更新します。
 * @param {HTMLInputElement} fileInput - ファイル入力要素
 * @param {string} targetTextareaId - 読み込み先テキストエリア ID
 * @param {boolean} triggerPreview - 読み込み後にプレビューを実行するかどうか
 * @returns {Promise<void>} 読み込み完了時に解決する Promise
 */
async function loadPemFromFileInput(fileInput, targetTextareaId, triggerPreview) {
  const file = fileInput?.files?.[0];
  if (!file) return;
  const text = await file.text();
  const target = document.getElementById(targetTextareaId);
  if (target) target.value = text;
  fileInput.value = '';
  if (triggerPreview) {
    await previewManualCert();
  }
}

/**
 * [previewManualCert] 手動インポート欄の PEM 証明書・秘密鍵をサーバーで解析し、ドメイン・有効期限・鍵整合性をプレビュー表示します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function previewManualCert() {
  const previewEl = document.getElementById('cert-manual-preview');
  if (!previewEl) return;
  const certPem = v('c-cert').trim();
  if (!certPem) {
    previewEl.innerHTML = '<span class="muted">PEM 証明書を入力するとメタデータをプレビューできます。</span>';
    return;
  }
  const r = await api('/api/v1/certificates/preview', 'POST', {
    certPem,
    privateKeyPem: v('c-key').trim() || null
  });
  if (!r.ok || !r.data) {
    previewEl.innerHTML = `<span style="color:#fecaca;">${esc(extractApiError(r) || 'プレビューに失敗しました。')}</span>`;
    return;
  }
  const d = r.data;
  if (!d.isValid) {
    previewEl.innerHTML = `<span style="color:#fecaca;">${esc(d.errorMessage || '無効な PEM 証明書です。')}</span>`;
    return;
  }
  const keyStatus = d.keyMatched === null
    ? '<span class="muted">秘密鍵未入力</span>'
    : (d.keyMatched ? '<span style="color:#86efac;">一致 (OK)</span>' : `<span style="color:#fecaca;">不一致: ${esc(d.errorMessage || '')}</span>`);
  previewEl.innerHTML = `
    <div style="font-size:13px;line-height:1.7;">
      <div><strong>Subject:</strong> <code>${esc(d.subject)}</code></div>
      <div><strong>対象ドメイン:</strong> <code>${esc((d.domains || []).join(', ') || '-')}</code></div>
      <div><strong>発行者:</strong> ${esc(d.issuer || '-')}</div>
      <div><strong>有効期限 (${esc(getDisplayTimeZoneLabel())}):</strong> ${esc(formatDisplayDateTime(d.notAfterUtc, 'datetime-sec'))} ${formatRemainingDaysBadgeHtml(d.remainingDays ?? 0, d.remainingDays <= 0 ? 'Expired' : 'Active')}</div>
      <div><strong>秘密鍵チェック:</strong> ${keyStatus}</div>
    </div>
  `;
}

/**
 * [validateManualCertInput] 手動インポート入力欄の必須項目および PEM ヘッダー形式を事前検証します。
 * @returns {string[]} 日本語エラーメッセージ一覧（正常時は空配列）
 */
function validateManualCertInput() {
  const errors = [];
  const name = v('c-name').trim();
  const certPem = v('c-cert').trim();
  const keyPem = v('c-key').trim();
  if (!name) {
    errors.push('証明書表示名を入力してください。');
  } else if (name.length > 256) {
    errors.push('証明書表示名は 256 文字以内で入力してください。');
  }
  if (!certPem) {
    errors.push('PEM 証明書を入力してください。');
  } else if (!certPem.includes('-----BEGIN CERTIFICATE-----')) {
    errors.push('PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。');
  }
  if (!keyPem) {
    errors.push('PEM 秘密鍵を入力してください。');
  } else if (!keyPem.includes('PRIVATE KEY-----')) {
    errors.push('PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。');
  }
  if (typeof validateManualCertAutoReloadInputs === 'function') {
    errors.push(...validateManualCertAutoReloadInputs());
  }
  return errors;
}

/**
 * [uploadCert] 手動インポートタブの PEM 証明書と秘密鍵を API へアップロードして登録します。
 * @returns {Promise<void>} 完了時に解決する Promise
 */
async function uploadCert() {
  showManualCertError([]);
  const clientErrors = validateManualCertInput();
  if (clientErrors.length > 0) {
    showManualCertError(clientErrors);
    return;
  }

  const usage = v('c-usage');
  const applyNow = !!document.getElementById('c-apply')?.checked;
  const affectsMgmt = applyNow && isManagementUsage(usage);
  if (affectsMgmt) {
    isManagementTlsSwitching = true;
  }
  const autoReload = typeof getManualCertAutoReloadPayload === 'function'
    ? getManualCertAutoReloadPayload()
    : { autoReloadEnabled: false, sourceCertFilePath: null, sourceKeyFilePath: null };
  const r = await api('/api/v1/certificates', 'POST', {
    name: v('c-name'),
    usage,
    certPem: v('c-cert'),
    privateKeyPem: v('c-key'),
    isActive: applyNow,
    autoReloadEnabled: autoReload.autoReloadEnabled,
    sourceCertFilePath: autoReload.sourceCertFilePath,
    sourceKeyFilePath: autoReload.sourceKeyFilePath
  });
  if (!r.ok) {
    if (affectsMgmt && (r.tlsChanged || r.networkError)) {
      showManagementTlsReloadNotice();
      showCertFeedback('管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続するため、ページを再読み込みしてください。', false);
      return;
    }
    if (affectsMgmt) {
      isManagementTlsSwitching = false;
    }
    showManualCertError(extractApiErrorList(r));
    return;
  }
  showManualCertError([]);
  if (typeof resetManualCertAutoReloadInputs === 'function') {
    resetManualCertAutoReloadInputs();
  }
  showCertFeedback(`証明書 '${r.data?.name || ''}' をインポートしました。`, false);
  if (affectsMgmt) {
    showManagementTlsReloadNotice();
  }
  await loadCerts({ preserveManagementReloadBanner: affectsMgmt });
}
