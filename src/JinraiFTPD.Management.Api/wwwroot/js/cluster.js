/**
 * @file cluster.js
 * @description 管理画面 (SCR-047) のクラスタ設定・ピア管理・疎通確認・手動同期・同期履歴およびダッシュボード概要制御
 * @author momo-i
 * @created 2026-12-28
 * @updated 2027-01-02
 */

(function () {
  'use strict';

  let clusterStatusCache = null;
  let clusterPeersCache = [];
  let clusterLogsCache = [];
  let clusterLogsPage = 1;
  let clusterLogsPageSize = 20;
  let clusterLogsResultFilter = 'all';
  let clusterLogsTotalCount = 0;
  let clusterLogsTotalPages = 0;
  let clusterLogsHasPrev = false;
  let clusterLogsHasNext = false;
  let clusterConfigBusy = false;
  let clusterSyncBusy = false;
  let clusterPeerSaveBusy = false;
  let editingPeerId = null;
  let pendingDeletePeer = null;

  /**
   * [byId] 指定 ID の DOM 要素を取得します。
   * @param {string} id - 要素 ID
   * @returns {HTMLElement|null} 対象要素
   */
  function byId(id) {
    return document.getElementById(id);
  }

  /**
   * [canManageCluster] 現在のログインロールがクラスタ構成・ピア変更を実行可能か判定します。
   * @returns {boolean} SuperAdmin の場合は true
   */
  function canManageCluster() {
    return currentRole === 'SuperAdmin';
  }

  /**
   * [formatRoleLabel] クラスタ役割識別子を日本語ラベルへ変換します。
   * @param {string} role - ロール識別子
   * @returns {string} 日本語表示ラベル
   */
  function formatRoleLabel(role) {
    const key = String(role || '').toLowerCase();
    if (key === 'primary') return 'プライマリ';
    if (key === 'replica') return 'レプリカ';
    return 'スタンドアロン';
  }

  /**
   * [formatPeerStatusMeta] ピア状態識別子を日本語ラベルと CSS クラスへ変換します。
   * @param {string} status - 状態識別子
   * @returns {{label: string, cssClass: string}} ラベルとクラス
   */
  function formatPeerStatusMeta(status) {
    const key = String(status || '').toLowerCase();
    if (key === 'healthy') return { label: '正常', cssClass: 'cluster-badge cluster-badge-ok' };
    if (key === 'syncing') return { label: '同期中', cssClass: 'cluster-badge cluster-badge-info' };
    if (key === 'error') return { label: 'エラー', cssClass: 'cluster-badge cluster-badge-err' };
    return { label: '未確認', cssClass: 'cluster-badge cluster-badge-muted' };
  }

  /**
   * [formatDirectionLabel] 同期履歴の方向識別子を日本語ラベルへ変換します。
   * @param {string} dir - 方向識別子
   * @returns {string} 日本語ラベル
   */
  function formatDirectionLabel(dir) {
    const key = String(dir || '').toLowerCase();
    if (key === 'push_notify') return 'Push 通知';
    if (key === 'pull_sync') return 'Pull 同期';
    if (key === 'serve_snapshot') return 'スナップショット配信';
    if (key === 'heartbeat') return '死活確認';
    return dir || '-';
  }

  /**
   * [formatTriggerLabel] 同期履歴のトリガー識別子を日本語ラベルへ変換します。
   * @param {string} trigger - トリガー識別子
   * @returns {string} 日本語ラベル
   */
  function formatTriggerLabel(trigger) {
    const key = String(trigger || '').toLowerCase();
    if (key === 'scheduled') return '定期';
    if (key === 'push') return 'Push';
    if (key === 'manual') return '手動';
    if (key === 'startup') return '起動時';
    return trigger || '-';
  }

  /**
   * [formatDateTime] ISO 日時文字列を表示用文字列へ変換します。
   * @param {string|null|undefined} iso - UTC ISO 日時文字列
   * @returns {string} 整形済み日時または '-'
   */
  function formatDateTime(iso) {
    if (!iso) return '-';
    if (typeof formatLocalDateTime === 'function') {
      return formatLocalDateTime(iso);
    }
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? String(iso) : d.toLocaleString();
  }

  /**
   * [formatBytes] バイト数を人間が読みやすい単位へ変換します。
   * @param {number} bytes - バイト数
   * @returns {string} 表示文字列
   */
  function formatBytes(bytes) {
    const num = Number(bytes || 0);
    if (!Number.isFinite(num) || num <= 0) return '0 B';
    if (num < 1024) return `${num} B`;
    if (num < 1024 * 1024) return `${(num / 1024).toFixed(1)} KB`;
    return `${(num / (1024 * 1024)).toFixed(2)} MB`;
  }

  /**
   * [showBanner] 指定要素へ安全にメッセージを表示します。
   * @param {string} id - 対象要素 ID
   * @param {string} message - 表示文言（空文字で非表示）
   * @returns {void} なし
   */
  function showBanner(id, message) {
    const el = byId(id);
    if (!el) return;
    const text = String(message || '').trim();
    el.textContent = text;
    el.classList.toggle('hidden', text.length === 0);
  }

  /**
   * [showClusterError] SCR-047 上部へエラーメッセージ配列を表示します。
   * @param {string[]|string} errors - エラー内容
   * @returns {void} なし
   */
  function showClusterError(errors) {
    showBanner('cluster-feedback-box', '');
    renderInlineErrorBox('cluster-error-box', Array.isArray(errors) ? errors : [String(errors || '')]);
  }

  /**
   * [showClusterFeedback] SCR-047 上部へ完了メッセージを表示します。
   * @param {string} message - 完了メッセージ
   * @returns {void} なし
   */
  function showClusterFeedback(message) {
    renderInlineErrorBox('cluster-error-box', []);
    showBanner('cluster-feedback-box', message);
  }

  /**
   * [copyTextSafely] テキストをクリップボードへコピーして結果メッセージを表示します。
   * @param {string} text - コピー対象文字列
   * @param {string} successMessage - 成功時フィードバック
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function copyTextSafely(text, successMessage) {
    const value = String(text || '');
    if (!value) return;
    try {
      if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
        await navigator.clipboard.writeText(value);
      } else {
        const ta = document.createElement('textarea');
        ta.value = value;
        ta.setAttribute('readonly', '');
        ta.className = 'cluster-offscreen-copy';
        document.body.appendChild(ta);
        ta.select();
        document.execCommand('copy');
        document.body.removeChild(ta);
      }
      showClusterFeedback(successMessage);
    } catch {
      showClusterError('クリップボードへのコピーに失敗しました。手動で選択してコピーしてください。');
    }
  }

  /**
   * [showOneTimeSecret] 作成またはローテーション直後の 1 回限り共有シークレットを表示します。
   * @param {string} secret - 共有シークレット平文
   * @param {string} peerName - 対象ピア名
   * @returns {void} なし
   */
  function showOneTimeSecret(secret, peerName) {
    const box = byId('cluster-onetime-secret-box');
    const title = byId('cluster-onetime-secret-title');
    const input = byId('cluster-onetime-secret-value');
    if (!box || !input) return;
    if (title) {
      title.textContent = `ピア「${peerName}」の共有シークレット (1 回限り表示)`;
    }
    input.value = secret || '';
    box.classList.remove('hidden');
  }

  /**
   * [hideOneTimeSecret] 1 回限り共有シークレット表示を消去して閉じます。
   * @returns {void} なし
   */
  function hideOneTimeSecret() {
    const box = byId('cluster-onetime-secret-box');
    const input = byId('cluster-onetime-secret-value');
    if (input) input.value = '';
    if (box) box.classList.add('hidden');
  }

  /**
   * [applyRbacState] 現在の権限ロールおよびノード役割に応じて操作ボタンの活性状態を更新します。
   * @returns {void} なし
   */
  function applyRbacState() {
    const selectedRole = String(byId('cluster-role-select')?.value || clusterStatusCache?.clusterRole || 'standalone').toLowerCase();
    const isReplica = selectedRole === 'replica';
    const isStandalone = selectedRole === 'standalone';
    const canManage = canManageCluster();
    const readonlyNotice = byId('cluster-readonly-notice');
    if (readonlyNotice) readonlyNotice.classList.toggle('hidden', canManage);

    const role = String(clusterStatusCache?.clusterRole || 'standalone').toLowerCase();
    const controlIds = [
      'cluster-role-select',
      'cluster-node-name-input',
      'cluster-sync-interval-input',
      'cluster-push-enabled-input',
      'btn-cluster-save-config',
      'btn-cluster-peer-add'
    ];
    controlIds.forEach(id => {
      const el = byId(id);
      if (el) el.disabled = !canManage || clusterConfigBusy;
    });

    const scopeIds = [
      'cluster-scope-settings',
      'cluster-scope-users',
      'cluster-scope-vfs',
      'cluster-scope-certs',
      'cluster-scope-ipblocks',
      'cluster-scope-sharelinks'
    ];
    scopeIds.forEach(id => {
      const el = byId(id);
      if (el) el.disabled = !canManage || clusterConfigBusy || isReplica;
    });

    const replicaNote = byId('cluster-scope-replica-note');
    if (replicaNote) replicaNote.classList.toggle('hidden', !isReplica);
    const standaloneNote = byId('cluster-scope-standalone-note');
    if (standaloneNote) standaloneNote.classList.toggle('hidden', !isStandalone);

    const mapSection = byId('cluster-path-mappings-section');
    if (mapSection) mapSection.classList.toggle('hidden', !isReplica);
    if (window.ClusterPathUi) {
      window.ClusterPathUi.setCanManage(canManage && !clusterConfigBusy);
    }

    const syncBtn = byId('btn-cluster-manual-sync');
    const syncHint = byId('cluster-standalone-hint');
    if (syncBtn) {
      if (role === 'primary') {
        syncBtn.textContent = '全レプリカへ即時 Push 通知';
        syncBtn.disabled = !canManage || clusterSyncBusy;
      } else if (role === 'replica') {
        syncBtn.textContent = 'プライマリから今すぐ同期';
        syncBtn.disabled = !canManage || clusterSyncBusy;
      } else {
        syncBtn.textContent = '手動同期 (単独稼働中は無効)';
        syncBtn.disabled = true;
      }
    }
    if (syncHint) {
      syncHint.classList.toggle('hidden', role !== 'standalone');
    }
  }

  /**
   * [renderClusterStatus] 自ノード情報・ステータスサマリー・設定フォームへ最新状態を反映します。
   * @param {object|null} status - GET /api/v1/cluster/status 応答
   * @returns {void} なし
   */
  function renderClusterStatus(status) {
    clusterStatusCache = status;
    const role = String(status?.clusterRole || 'standalone').toLowerCase();
    const roleBadge = byId('cluster-role-badge');
    if (roleBadge) {
      roleBadge.textContent = formatRoleLabel(role);
      roleBadge.className = role === 'primary'
        ? 'cluster-badge cluster-badge-primary'
        : role === 'replica'
          ? 'cluster-badge cluster-badge-info'
          : 'cluster-badge cluster-badge-muted';
    }

    const nodeIdEl = byId('cluster-self-node-id');
    if (nodeIdEl) nodeIdEl.textContent = status?.clusterNodeId || '-';
    const copyIdBtn = byId('btn-cluster-copy-node-id');
    if (copyIdBtn) copyIdBtn.disabled = !(status && status.clusterNodeId);

    const certSha = String(status?.managementCertSha256 || '').trim();
    const certShaEl = byId('cluster-self-cert-sha256');
    if (certShaEl) certShaEl.textContent = certSha || '(未取得)';
    const copyCertBtn = byId('btn-cluster-copy-cert-sha256');
    if (copyCertBtn) copyCertBtn.disabled = !certSha;
    const certMetaEl = byId('cluster-self-cert-meta');
    if (certMetaEl) {
      if (certSha) {
        const expText = status?.managementCertNotAfterUtc ? formatDateTime(status.managementCertNotAfterUtc) : '-';
        const selfText = status?.managementCertIsSelfSigned ? '自己署名証明書' : 'CA 署名証明書';
        certMetaEl.textContent = `${selfText} / 有効期限: ${expText}`;
      } else {
        certMetaEl.textContent = '管理 Web UI の HTTPS 証明書が未ロードです。';
      }
    }

    const revEl = byId('cluster-self-revision');
    if (revEl) revEl.textContent = String(status?.syncRevision ?? 0);
    const lastSyncEl = byId('cluster-self-last-sync');
    if (lastSyncEl) lastSyncEl.textContent = formatDateTime(status?.lastSyncedAtUtc);
    const peersEl = byId('cluster-self-peer-summary');
    if (peersEl) {
      const enabled = status?.enabledPeerCount ?? 0;
      const healthy = status?.healthyPeerCount ?? 0;
      const err = status?.errorPeerCount ?? 0;
      peersEl.textContent = `有効 ${enabled} 件 / 正常 ${healthy} 件 / エラー ${err} 件`;
    }

    const roleSelect = byId('cluster-role-select');
    if (roleSelect) roleSelect.value = role;
    const nodeNameInput = byId('cluster-node-name-input');
    if (nodeNameInput) nodeNameInput.value = status?.clusterNodeName || '';
    const intervalInput = byId('cluster-sync-interval-input');
    if (intervalInput) intervalInput.value = String(status?.clusterSyncIntervalSeconds ?? 300);
    const pushCheck = byId('cluster-push-enabled-input');
    if (pushCheck) pushCheck.checked = status?.clusterPushNotificationsEnabled ?? true;

    const scope = status?.clusterSyncScope || {};
    const setChk = (id, val) => {
      const el = byId(id);
      if (el) el.checked = val !== false;
    };
    setChk('cluster-scope-settings', scope.syncServerSettings);
    setChk('cluster-scope-users', scope.syncUsersAndGroups);
    setChk('cluster-scope-vfs', scope.syncVfsAndAcl);
    setChk('cluster-scope-certs', scope.syncCertificatesAndHostKeys);
    setChk('cluster-scope-ipblocks', scope.syncIpBlocks);
    setChk('cluster-scope-sharelinks', scope.syncShareLinks);

    const autoCreateChk = byId('cluster-auto-create-vfs-input');
    if (autoCreateChk) autoCreateChk.checked = !!status?.autoCreateMissingVfsSubdirectories;
    if (window.ClusterPathUi) {
      window.ClusterPathUi.setMappings(status?.localPathMappings || [], canManageCluster());
      window.ClusterPathUi.renderMissingPaths(status?.missingLocalVfsPaths || []);
    }

    applyRbacState();
    renderDashboardClusterCard(status);
  }

  /**
   * [renderDashboardClusterCard] ダッシュボードのクラスタ概要カードを更新します (standalone 時は非表示)。
   * @param {object|null} status - クラスタステータス
   * @returns {void} なし
   */
  function renderDashboardClusterCard(status) {
    const card = byId('dash-cluster-status-card');
    if (!card) return;
    const role = String(status?.clusterRole || 'standalone').toLowerCase();
    if (!status || role === 'standalone') {
      card.classList.add('hidden');
      return;
    }

    card.classList.remove('hidden');
    const roleEl = byId('dash-cluster-role-badge');
    if (roleEl) {
      roleEl.textContent = formatRoleLabel(role);
      roleEl.className = role === 'primary'
        ? 'cluster-badge cluster-badge-primary'
        : 'cluster-badge cluster-badge-info';
    }

    const summaryEl = byId('dash-cluster-summary-text');
    const healthy = status.healthyPeerCount ?? 0;
    const errorCount = status.errorPeerCount ?? 0;
    const enabled = status.enabledPeerCount ?? 0;
    if (summaryEl) {
      summaryEl.textContent = `有効ピア ${enabled} 件 / 正常 ${healthy} 件 / エラー ${errorCount} 件 (リビジョン: ${status.syncRevision ?? 0})`;
    }

    const errLink = byId('btn-dash-goto-cluster');
    const missingCount = Number(status.missingLocalVfsPathCount ?? 0);
    if (errLink) {
      const hasAlert = errorCount > 0 || missingCount > 0;
      errLink.textContent = hasAlert ? 'クラスタ / 同期を確認 (警告あり)' : 'クラスタ / 同期を開く';
      errLink.classList.toggle('danger', hasAlert);
    }

    const missingEl = byId('dash-cluster-missing-vfs-text');
    if (missingEl) {
      missingEl.textContent = missingCount > 0 ? `存在しないローカル VFS パスが ${missingCount} 件あります。` : '';
      missingEl.classList.toggle('hidden', missingCount <= 0);
    }
  }

  /**
   * [createTableCell] テーブルセル要素を安全に作成します。
   * @param {string} text - 表示テキスト
   * @param {string} [label] - モバイルカード表示用ラベル
   * @returns {HTMLTableCellElement} td 要素
   */
  function createTableCell(text, label) {
    const td = document.createElement('td');
    td.textContent = text;
    if (label) td.setAttribute('data-label', label);
    return td;
  }

  /**
   * [renderClusterPeers] ピアノード一覧テーブルを描画します。
   * @param {Array<object>} peers - ピア配列
   * @returns {void} なし
   */
  function renderClusterPeers(peers) {
    clusterPeersCache = Array.isArray(peers) ? peers : [];
    const tbody = byId('cluster-peers-tbody');
    const empty = byId('cluster-peers-empty');
    if (!tbody) return;
    while (tbody.firstChild) tbody.removeChild(tbody.firstChild);
    if (empty) empty.classList.toggle('hidden', clusterPeersCache.length > 0);

    const canManage = canManageCluster();
    clusterPeersCache.forEach(peer => {
      const tr = document.createElement('tr');

      const statusTd = document.createElement('td');
      statusTd.setAttribute('data-label', '状態');
      const meta = formatPeerStatusMeta(peer.lastStatus);
      const badge = document.createElement('span');
      badge.className = meta.cssClass;
      badge.textContent = meta.label;
      statusTd.appendChild(badge);
      tr.appendChild(statusTd);

      tr.appendChild(createTableCell(peer.isEnabled ? '有効' : '無効', '有効状態'));
      tr.appendChild(createTableCell(peer.name || '-', 'ピア名'));
      tr.appendChild(createTableCell(formatRoleLabel(peer.role), '役割'));

      const nodeIdTd = createTableCell(peer.peerNodeId || '-', 'ピアノード ID');
      nodeIdTd.className = 'cluster-mono';
      tr.appendChild(nodeIdTd);

      const urlTd = createTableCell(peer.endpointBaseUrl || '-', 'エンドポイント URL');
      urlTd.className = 'cluster-mono';
      tr.appendChild(urlTd);

      tr.appendChild(createTableCell(peer.pinnedCertSha256 ? '指定あり' : 'なし (OS CA)', '証明書ピン'));
      const prefixTd = createTableCell(peer.secretPrefix ? `${peer.secretPrefix}...` : '-', 'シークレット先頭');
      prefixTd.className = 'cluster-mono';
      tr.appendChild(prefixTd);

      tr.appendChild(createTableCell(`#${peer.lastSyncRevision ?? 0} / ${formatDateTime(peer.lastSyncedAtUtc)}`, '最終リビジョン / 同期日時'));

      const errTd = createTableCell(peer.lastErrorMessage || '-', '直近エラー');
      if (peer.lastErrorMessage) errTd.className = 'cluster-error-text';
      tr.appendChild(errTd);

      const actTd = document.createElement('td');
      actTd.setAttribute('data-label', '操作');
      const wrap = document.createElement('div');
      wrap.className = 'cluster-row-actions';

      const testBtn = document.createElement('button');
      testBtn.type = 'button';
      testBtn.className = 'small';
      testBtn.textContent = '疎通確認';
      testBtn.disabled = !canManage;
      testBtn.addEventListener('click', () => void runPeerTest(peer, testBtn));
      wrap.appendChild(testBtn);

      const editBtn = document.createElement('button');
      editBtn.type = 'button';
      editBtn.className = 'small';
      editBtn.textContent = '編集';
      editBtn.disabled = !canManage;
      editBtn.addEventListener('click', () => openPeerModal(peer));
      wrap.appendChild(editBtn);

      const delBtn = document.createElement('button');
      delBtn.type = 'button';
      delBtn.className = 'small danger';
      delBtn.textContent = '削除';
      delBtn.disabled = !canManage;
      delBtn.addEventListener('click', () => openInlineDeleteConfirm(peer));
      wrap.appendChild(delBtn);

      actTd.appendChild(wrap);
      tr.appendChild(actTd);
      tbody.appendChild(tr);
    });
  }

  /**
   * [updateClusterLogsPaginationUi] 同期履歴の件数サマリーおよび前後ページボタン活性状態を更新します。
   * @returns {void} なし
   */
  function updateClusterLogsPaginationUi() {
    const summaryEl = byId('cluster-logs-page-summary');
    const prevBtn = byId('btn-cluster-logs-prev');
    const nextBtn = byId('btn-cluster-logs-next');
    if (summaryEl) {
      if (clusterLogsTotalCount === 0) {
        summaryEl.textContent = '全 0 件 (ページ 0 / 0)';
      } else {
        const startIdx = ((clusterLogsPage - 1) * clusterLogsPageSize) + 1;
        const endIdx = Math.min(clusterLogsTotalCount, startIdx + clusterLogsCache.length - 1);
        summaryEl.textContent = `全 ${clusterLogsTotalCount} 件中 ${startIdx}〜${endIdx} 件を表示 (ページ ${clusterLogsPage} / ${clusterLogsTotalPages})`;
      }
    }
    if (prevBtn) prevBtn.disabled = !clusterLogsHasPrev;
    if (nextBtn) nextBtn.disabled = !clusterLogsHasNext;
  }

  /**
   * [renderClusterLogs] 同期・分散通知履歴テーブルを描画します。
   * @param {Array<object>} logs - 履歴配列
   * @returns {void} なし
   */
  function renderClusterLogs(logs) {
    clusterLogsCache = Array.isArray(logs) ? logs : [];
    const tbody = byId('cluster-logs-tbody');
    const empty = byId('cluster-logs-empty');
    if (!tbody) return;
    while (tbody.firstChild) tbody.removeChild(tbody.firstChild);
    if (empty) empty.classList.toggle('hidden', clusterLogsCache.length > 0);

    clusterLogsCache.forEach(log => {
      const tr = document.createElement('tr');
      tr.appendChild(createTableCell(formatDateTime(log.completedAtUtc || log.startedAtUtc), '完了日時'));
      tr.appendChild(createTableCell(formatDirectionLabel(log.direction), '方向'));
      tr.appendChild(createTableCell(formatTriggerLabel(log.trigger), 'トリガー'));
      tr.appendChild(createTableCell(log.peerName || log.peerNodeId || '-', 'ピア名'));
      tr.appendChild(createTableCell(String(log.revision ?? 0), 'リビジョン'));
      tr.appendChild(createTableCell(formatBytes(log.payloadBytes), 'サイズ'));

      const resTd = document.createElement('td');
      resTd.setAttribute('data-label', '結果');
      const badge = document.createElement('span');
      badge.className = log.succeeded ? 'badge-pill badge-success' : 'badge-pill badge-danger';
      badge.textContent = log.succeeded ? '成功' : '失敗';
      resTd.appendChild(badge);
      tr.appendChild(resTd);

      tr.appendChild(createTableCell(log.message || '-', 'メッセージ'));
      tbody.appendChild(tr);
    });
    updateClusterLogsPaginationUi();
  }

  /**
   * [loadClusterLogs] ページング・結果フィルタ指定付きで同期履歴 API を取得して描画します。
   * @param {number} [targetPage] - 取得対象ページ番号
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function loadClusterLogs(targetPage) {
    if (!isAuthenticated || !isServerConnected) return;
    const reqPage = Math.max(1, Number(targetPage || clusterLogsPage || 1));
    const sizeSel = byId('cluster-logs-page-size');
    const filterSel = byId('cluster-logs-result-filter');
    clusterLogsPageSize = Number(sizeSel?.value || clusterLogsPageSize || 20);
    clusterLogsResultFilter = String(filterSel?.value || clusterLogsResultFilter || 'all');

    const params = new URLSearchParams();
    params.set('page', String(reqPage));
    params.set('pageSize', String(clusterLogsPageSize));
    params.set('result', clusterLogsResultFilter);

    const logsRes = await api('/api/v1/cluster/logs?' + params.toString());
    if (!logsRes.ok || !logsRes.data) {
      clusterLogsTotalCount = 0;
      clusterLogsTotalPages = 0;
      clusterLogsHasPrev = false;
      clusterLogsHasNext = false;
      renderClusterLogs([]);
      return;
    }

    const payload = logsRes.data;
    if (Array.isArray(payload)) {
      clusterLogsPage = 1;
      clusterLogsTotalCount = payload.length;
      clusterLogsTotalPages = payload.length > 0 ? 1 : 0;
      clusterLogsHasPrev = false;
      clusterLogsHasNext = false;
      renderClusterLogs(payload);
    } else {
      clusterLogsPage = Number(payload.page ?? reqPage);
      clusterLogsPageSize = Number(payload.pageSize ?? clusterLogsPageSize);
      clusterLogsTotalCount = Number(payload.totalCount ?? 0);
      clusterLogsTotalPages = Number(payload.totalPages ?? 0);
      clusterLogsHasPrev = !!payload.hasPreviousPage;
      clusterLogsHasNext = !!payload.hasNextPage;
      renderClusterLogs(Array.isArray(payload.items) ? payload.items : []);
    }
  }

  /**
   * [loadClusterScreen] ステータス・ピア一覧・同期履歴を取得して SCR-047 を更新します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function loadClusterScreen() {
    if (!isAuthenticated || !isServerConnected) return;
    closeInlineDeleteConfirm();
    const [statusRes, peersRes] = await Promise.all([
      api('/api/v1/cluster/status'),
      api('/api/v1/cluster/peers')
    ]);

    if (statusRes.ok && statusRes.data) {
      renderClusterStatus(statusRes.data);
    } else {
      showClusterError(statusRes.data?.error || 'クラスタ状態の取得に失敗しました。');
    }

    if (peersRes.ok && Array.isArray(peersRes.data)) {
      renderClusterPeers(peersRes.data);
    }

    await loadClusterLogs(clusterLogsPage);
  }

  /**
   * [refreshDashboardClusterStatus] ダッシュボード用にクラスタ状態を取得し概要カードを更新します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function refreshDashboardClusterStatus() {
    if (!isAuthenticated || !isServerConnected) return;
    try {
      const statusRes = await api('/api/v1/cluster/status');
      if (statusRes.ok && statusRes.data) {
        renderDashboardClusterCard(statusRes.data);
      }
    } catch {
      // ダッシュボードの他表示を妨げない
    }
  }

  /**
   * [saveClusterConfig] クラスタ設定フォームの内容を PUT /api/v1/cluster/config へ保存します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function saveClusterConfig() {
    if (!canManageCluster() || clusterConfigBusy) return;
    clusterConfigBusy = true;
    applyRbacState();
    try {
      const interval = Number(byId('cluster-sync-interval-input')?.value || 300);
      const body = {
        clusterRole: byId('cluster-role-select')?.value || 'standalone',
        clusterNodeName: (byId('cluster-node-name-input')?.value || '').trim(),
        clusterSyncIntervalSeconds: Number.isFinite(interval) ? interval : 300,
        clusterPushNotificationsEnabled: !!byId('cluster-push-enabled-input')?.checked,
        clusterSyncScope: {
          syncServerSettings: !!byId('cluster-scope-settings')?.checked,
          syncUsersAndGroups: !!byId('cluster-scope-users')?.checked,
          syncVfsAndAcl: !!byId('cluster-scope-vfs')?.checked,
          syncCertificatesAndHostKeys: !!byId('cluster-scope-certs')?.checked,
          syncIpBlocks: !!byId('cluster-scope-ipblocks')?.checked,
          syncShareLinks: !!byId('cluster-scope-sharelinks')?.checked
        },
        localPathMappings: window.ClusterPathUi ? window.ClusterPathUi.getMappings() : [],
        autoCreateMissingVfsSubdirectories: !!byId('cluster-auto-create-vfs-input')?.checked
      };

      const res = await api('/api/v1/cluster/config', 'PUT', body);
      if (!res.ok) {
        showClusterError(res.data?.errors || res.data?.error || 'クラスタ設定の保存に失敗しました。');
        return;
      }

      showClusterFeedback('クラスタ設定を保存しました。');
      await loadClusterScreen();
    } finally {
      clusterConfigBusy = false;
      applyRbacState();
    }
  }

  /**
   * [triggerManualSync] 役割に応じて即時 Push 通知または Pull 同期を実行します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function triggerManualSync() {
    if (!canManageCluster() || clusterSyncBusy) return;
    clusterSyncBusy = true;
    applyRbacState();
    try {
      const res = await api('/api/v1/cluster/sync', 'POST');
      if (!res.ok) {
        showClusterError(res.data?.error || '手動同期の実行に失敗しました。');
        return;
      }

      if (res.data?.succeeded) {
        showClusterFeedback(res.data.message || '同期処理が完了しました。');
      } else {
        showClusterError(res.data?.message || '同期処理でエラーが発生しました。');
      }
      await loadClusterScreen();
    } finally {
      clusterSyncBusy = false;
      applyRbacState();
    }
  }

  /**
   * [runPeerTest] 対象ピアへ署名付きハートビートを送信して疎通結果を表示します。
   * @param {object} peer - 対象ピア
   * @param {HTMLButtonElement} btn - 押下されたボタン
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function runPeerTest(peer, btn) {
    if (!canManageCluster()) return;
    if (btn) btn.disabled = true;
    try {
      const res = await api(`/api/v1/cluster/peers/${encodeURIComponent(peer.id)}/test`, 'POST');
      if (!res.ok || !res.data) {
        showClusterError(res.data?.error || '疎通確認に失敗しました。');
        return;
      }

      if (res.data.succeeded) {
        showClusterFeedback(
          `ピア「${peer.name}」への疎通確認に成功しました。相手ノード: ${res.data.remoteNodeName || '-'} / ロール: ${formatRoleLabel(res.data.remoteRole)} / リビジョン: #${res.data.remoteRevision ?? 0} / バージョン: ${res.data.remoteVersion || '-'} / 応答時間: ${res.data.latencyMs ?? 0} ms`
        );
      } else {
        showClusterError(`ピア「${peer.name}」への疎通確認に失敗しました。詳細: ${res.data.message || '不明なエラー'}`);
      }
      await loadClusterScreen();
    } finally {
      if (btn) btn.disabled = !canManageCluster();
    }
  }

  /**
   * [openInlineDeleteConfirm] 対象ピアの削除確認パネルをインライン表示します。
   * @param {object} peer - 削除対象ピア
   * @returns {void} なし
   */
  function openInlineDeleteConfirm(peer) {
    pendingDeletePeer = peer;
    const box = byId('cluster-inline-delete-confirm');
    const text = byId('cluster-inline-delete-text');
    if (text) {
      text.textContent = `ピア「${peer.name}」(${peer.peerNodeId}) を削除しますか？過去の同期履歴は保持されます。`;
    }
    if (box) box.classList.remove('hidden');
  }

  /**
   * [closeInlineDeleteConfirm] インライン削除確認パネルを閉じます。
   * @returns {void} なし
   */
  function closeInlineDeleteConfirm() {
    pendingDeletePeer = null;
    const box = byId('cluster-inline-delete-confirm');
    if (box) box.classList.add('hidden');
  }

  /**
   * [executeInlineDelete] 確認済みピアを DELETE /api/v1/cluster/peers/{id} で削除します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function executeInlineDelete() {
    if (!canManageCluster() || !pendingDeletePeer) return;
    const target = pendingDeletePeer;
    closeInlineDeleteConfirm();
    const res = await api(`/api/v1/cluster/peers/${encodeURIComponent(target.id)}`, 'DELETE');
    if (!res.ok) {
      showClusterError(res.data?.error || 'ピアの削除に失敗しました。');
      return;
    }

    showClusterFeedback(`ピア「${target.name}」を削除しました。`);
    await loadClusterScreen();
  }

  /**
   * [openPeerModal] ピア追加または編集モーダルを開きます。
   * @param {object|null} peer - 編集時は対象ピア、新規登録時は null
   * @returns {void} なし
   */
  function openPeerModal(peer) {
    if (!canManageCluster()) return;
    editingPeerId = peer ? peer.id : null;
    renderInlineErrorBox('cluster-peer-modal-error', []);

    const title = byId('cluster-peer-modal-title');
    if (title) title.textContent = peer ? 'ピアノードの編集' : 'ピアノードの追加';

    const nameEl = byId('cluster-peer-name-input');
    const nodeIdEl = byId('cluster-peer-node-id-input');
    const roleEl = byId('cluster-peer-role-select');
    const urlEl = byId('cluster-peer-url-input');
    const pinEl = byId('cluster-peer-pin-input');
    const secretEl = byId('cluster-peer-secret-input');
    const secretHintEl = byId('cluster-peer-secret-hint');
    const enabledEl = byId('cluster-peer-enabled-input');
    const rotateWrap = byId('cluster-peer-rotate-wrap');
    const rotateChk = byId('cluster-peer-rotate-check');

    if (nameEl) nameEl.value = peer ? peer.name : '';
    if (nodeIdEl) {
      nodeIdEl.value = peer ? peer.peerNodeId : '';
      nodeIdEl.disabled = !!peer;
    }
    if (roleEl) {
      const selfRole = String(clusterStatusCache?.clusterRole || 'standalone').toLowerCase();
      roleEl.value = peer ? peer.role : (selfRole === 'replica' ? 'primary' : 'replica');
      roleEl.disabled = !!peer;
    }
    if (urlEl) urlEl.value = peer ? peer.endpointBaseUrl : '';
    if (pinEl) pinEl.value = peer ? (peer.pinnedCertSha256 || '') : '';
    if (secretEl) secretEl.value = '';
    if (secretHintEl) {
      secretHintEl.textContent = peer
        ? '空欄のまま保存すると現在の共有シークレットを維持します。新しい値を入力するとローテーションします。'
        : '空欄で 256-bit 乱数を自動生成します。相手ノードで発行済みの共有シークレットを貼り付けることもできます。';
    }
    if (enabledEl) enabledEl.checked = peer ? !!peer.isEnabled : true;
    if (rotateWrap) rotateWrap.classList.toggle('hidden', !peer);
    if (rotateChk) rotateChk.checked = false;

    const modal = byId('cluster-peer-modal');
    if (modal) modal.classList.remove('hidden');
  }

  /**
   * [closePeerModal] ピア追加・編集モーダルを閉じます。
   * @returns {void} なし
   */
  function closePeerModal() {
    editingPeerId = null;
    const modal = byId('cluster-peer-modal');
    if (modal) modal.classList.add('hidden');
  }

  /**
   * [savePeerModal] モーダル入力値を検証してピアを作成または更新します。
   * @returns {Promise<void>} 完了時に解決する Promise
   */
  async function savePeerModal() {
    if (!canManageCluster() || clusterPeerSaveBusy) return;
    clusterPeerSaveBusy = true;
    const saveBtn = byId('btn-cluster-peer-save');
    if (saveBtn) saveBtn.disabled = true;
    renderInlineErrorBox('cluster-peer-modal-error', []);

    try {
      const name = (byId('cluster-peer-name-input')?.value || '').trim();
      const peerNodeId = (byId('cluster-peer-node-id-input')?.value || '').trim();
      const role = byId('cluster-peer-role-select')?.value || 'replica';
      const endpointBaseUrl = (byId('cluster-peer-url-input')?.value || '').trim();
      const pinnedCertSha256 = (byId('cluster-peer-pin-input')?.value || '').trim() || null;
      const secretVal = (byId('cluster-peer-secret-input')?.value || '').trim() || null;
      const isEnabled = !!byId('cluster-peer-enabled-input')?.checked;

      if (!editingPeerId) {
        const res = await api('/api/v1/cluster/peers', 'POST', {
          peerNodeId,
          name,
          role,
          endpointBaseUrl,
          pinnedCertSha256,
          sharedSecret: secretVal,
          isEnabled
        });
        if (!res.ok) {
          renderInlineErrorBox('cluster-peer-modal-error', res.data?.errors || [res.data?.error || 'ピアの登録に失敗しました。']);
          return;
        }

        closePeerModal();
        showClusterFeedback(`ピア「${name}」を登録しました。`);
        if (res.data?.rawSharedSecret) {
          showOneTimeSecret(res.data.rawSharedSecret, res.data.peer?.name || name);
        }
      } else {
        const rotateSharedSecret = !!byId('cluster-peer-rotate-check')?.checked;
        const res = await api(`/api/v1/cluster/peers/${encodeURIComponent(editingPeerId)}`, 'PUT', {
          name,
          endpointBaseUrl,
          pinnedCertSha256,
          isEnabled,
          newSharedSecret: secretVal,
          rotateSharedSecret
        });
        if (!res.ok) {
          renderInlineErrorBox('cluster-peer-modal-error', res.data?.errors || [res.data?.error || 'ピアの更新に失敗しました。']);
          return;
        }

        closePeerModal();
        showClusterFeedback(`ピア「${name}」を更新しました。`);
        if (res.data?.rawSharedSecret) {
          showOneTimeSecret(res.data.rawSharedSecret, res.data.peer?.name || name);
        }
      }

      await loadClusterScreen();
    } finally {
      clusterPeerSaveBusy = false;
      if (saveBtn) saveBtn.disabled = false;
    }
  }

  /**
   * [initClusterUi] SCR-047 画面およびダッシュボード連携ボタンへイベントリスナーを登録します。
   * @returns {void} なし
   */
  function initClusterUi() {
    const navBtn = byId('nav-btn-scr047');
    if (navBtn) {
      navBtn.addEventListener('click', () => {
        showScreen('SCR-047');
        void loadClusterScreen();
      });
    }

    const dashGotoBtn = byId('btn-dash-goto-cluster');
    if (dashGotoBtn) {
      dashGotoBtn.addEventListener('click', () => {
        showScreen('SCR-047');
        void loadClusterScreen();
      });
    }

    const reloadBtn = byId('btn-cluster-reload');
    if (reloadBtn) reloadBtn.addEventListener('click', () => void loadClusterScreen());

    const logsReloadBtn = byId('btn-cluster-logs-reload');
    if (logsReloadBtn) logsReloadBtn.addEventListener('click', () => void loadClusterLogs(clusterLogsPage));

    const logsFilterSel = byId('cluster-logs-result-filter');
    if (logsFilterSel) {
      logsFilterSel.addEventListener('change', () => {
        clusterLogsPage = 1;
        void loadClusterLogs(1);
      });
    }

    const logsSizeSel = byId('cluster-logs-page-size');
    if (logsSizeSel) {
      logsSizeSel.addEventListener('change', () => {
        clusterLogsPage = 1;
        void loadClusterLogs(1);
      });
    }

    const logsPrevBtn = byId('btn-cluster-logs-prev');
    if (logsPrevBtn) {
      logsPrevBtn.addEventListener('click', () => {
        if (clusterLogsHasPrev) void loadClusterLogs(clusterLogsPage - 1);
      });
    }

    const logsNextBtn = byId('btn-cluster-logs-next');
    if (logsNextBtn) {
      logsNextBtn.addEventListener('click', () => {
        if (clusterLogsHasNext) void loadClusterLogs(clusterLogsPage + 1);
      });
    }

    const copyIdBtn = byId('btn-cluster-copy-node-id');
    if (copyIdBtn) {
      copyIdBtn.addEventListener('click', () => {
        void copyTextSafely(clusterStatusCache?.clusterNodeId || '', '自ノード ID をクリップボードへコピーしました。');
      });
    }

    const copyCertBtn = byId('btn-cluster-copy-cert-sha256');
    if (copyCertBtn) {
      copyCertBtn.addEventListener('click', () => {
        void copyTextSafely(clusterStatusCache?.managementCertSha256 || '', '管理 Web UI 証明書 SHA-256 をクリップボードへコピーしました。');
      });
    }

    const roleSelect = byId('cluster-role-select');
    if (roleSelect) {
      roleSelect.addEventListener('change', applyRbacState);
    }

    const saveCfgBtn = byId('btn-cluster-save-config');
    if (saveCfgBtn) saveCfgBtn.addEventListener('click', () => void saveClusterConfig());

    const syncBtn = byId('btn-cluster-manual-sync');
    if (syncBtn) syncBtn.addEventListener('click', () => void triggerManualSync());

    const addPeerBtn = byId('btn-cluster-peer-add');
    if (addPeerBtn) addPeerBtn.addEventListener('click', () => openPeerModal(null));

    const peerCancelBtn = byId('btn-cluster-peer-cancel');
    if (peerCancelBtn) peerCancelBtn.addEventListener('click', closePeerModal);

    const peerSaveBtn = byId('btn-cluster-peer-save');
    if (peerSaveBtn) peerSaveBtn.addEventListener('click', () => void savePeerModal());

    const delCancelBtn = byId('btn-cluster-delete-cancel');
    if (delCancelBtn) delCancelBtn.addEventListener('click', closeInlineDeleteConfirm);

    const delOkBtn = byId('btn-cluster-delete-ok');
    if (delOkBtn) delOkBtn.addEventListener('click', () => void executeInlineDelete());

    const copySecretBtn = byId('btn-cluster-copy-secret');
    if (copySecretBtn) {
      copySecretBtn.addEventListener('click', () => {
        const val = byId('cluster-onetime-secret-value')?.value || '';
        void copyTextSafely(val, '共有シークレットをクリップボードへコピーしました。');
      });
    }

    const closeSecretBtn = byId('btn-cluster-close-secret');
    if (closeSecretBtn) closeSecretBtn.addEventListener('click', hideOneTimeSecret);
  }

  window.loadClusterScreen = loadClusterScreen;
  window.refreshDashboardClusterStatus = refreshDashboardClusterStatus;

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initClusterUi);
  } else {
    initClusterUi();
  }
})();

