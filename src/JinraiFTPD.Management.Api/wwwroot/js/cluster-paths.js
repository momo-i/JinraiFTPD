/**
 * @file cluster-paths.js
 * @description SCR-047 レプリカ用ローカル VFS 物理パス置換マップおよび欠損パス警告表示ヘルパー
 * @author momo-i
 * @created 2026-12-28
 * @updated 2026-12-28
 */

(function () {
  'use strict';

  const MAX_MAPPINGS = 64;
  let mappingsDraft = [];
  let canManageFlag = false;

  /**
   * [byId] 指定 ID の要素を返します。
   * @param {string} id - 要素 ID
   * @returns {HTMLElement|null} 対象要素
   */
  function byId(id) {
    return document.getElementById(id);
  }

  /**
   * [createCell] 安全に td 要素を生成します。
   * @param {string} text - 表示テキスト
   * @param {string} [label] - モバイルラベル
   * @param {string} [cls] - 任意クラス名
   * @returns {HTMLTableCellElement} td 要素
   */
  function createCell(text, label, cls) {
    const td = document.createElement('td');
    td.textContent = text;
    if (label) td.setAttribute('data-label', label);
    if (cls) td.className = cls;
    return td;
  }

  /**
   * [renderMappings] 置換マップ一覧テーブルを描画します。
   * @returns {void} なし
   */
  function renderMappings() {
    const tbody = byId('cluster-path-mappings-tbody');
    const empty = byId('cluster-path-mappings-empty');
    if (!tbody) return;
    while (tbody.firstChild) tbody.removeChild(tbody.firstChild);
    if (empty) empty.classList.toggle('hidden', mappingsDraft.length > 0);

    mappingsDraft.forEach((item, idx) => {
      const tr = document.createElement('tr');
      tr.appendChild(createCell(item.sourcePrefix || '-', '置換元プレフィックス', 'cluster-mono'));
      tr.appendChild(createCell(item.targetPrefix || '-', '置換先プレフィックス', 'cluster-mono'));
      tr.appendChild(createCell(item.note || '-', 'メモ'));

      const actTd = document.createElement('td');
      actTd.setAttribute('data-label', '操作');
      const delBtn = document.createElement('button');
      delBtn.type = 'button';
      delBtn.className = 'small danger';
      delBtn.textContent = '削除';
      delBtn.disabled = !canManageFlag;
      delBtn.addEventListener('click', () => {
        mappingsDraft.splice(idx, 1);
        renderMappings();
      });
      actTd.appendChild(delBtn);
      tr.appendChild(actTd);
      tbody.appendChild(tr);
    });
  }

  /**
   * [setMappings] サーバーから取得した置換マップ配列をドラフトへ反映します。
   * @param {Array<object>} list - 置換マップ配列
   * @param {boolean} canManage - 編集可否
   * @returns {void} なし
   */
  function setMappings(list, canManage) {
    canManageFlag = !!canManage;
    mappingsDraft = Array.isArray(list)
      ? list.map(m => ({
          sourcePrefix: String(m.sourcePrefix || ''),
          targetPrefix: String(m.targetPrefix || ''),
          note: m.note ? String(m.note) : null
        }))
      : [];
    renderMappings();
  }

  /**
   * [setCanManage] 権限ロールまたは保存中状態に応じて操作ボタンの活性を更新します。
   * @param {boolean} canManage - 編集可否
   * @returns {void} なし
   */
  function setCanManage(canManage) {
    canManageFlag = !!canManage;
    const ids = [
      'cluster-map-source-input',
      'cluster-map-target-input',
      'cluster-map-note-input',
      'btn-cluster-map-add',
      'cluster-auto-create-vfs-input'
    ];
    ids.forEach(id => {
      const el = byId(id);
      if (el) el.disabled = !canManageFlag;
    });
    renderMappings();
  }

  /**
   * [getMappings] 保存送信用の置換マップ配列コピーを返します。
   * @returns {Array<{sourcePrefix: string, targetPrefix: string, note: string|null}>} 配列
   */
  function getMappings() {
    return mappingsDraft.map(m => ({
      sourcePrefix: m.sourcePrefix,
      targetPrefix: m.targetPrefix,
      note: m.note
    }));
  }

  /**
   * [renderMissingPaths] 欠損ローカル VFS パス警告バナーを描画します。
   * @param {Array<object>} missingPaths - 欠損一覧
   * @returns {void} なし
   */
  function renderMissingPaths(missingPaths) {
    const box = byId('cluster-missing-vfs-box');
    const title = byId('cluster-missing-vfs-title');
    const listEl = byId('cluster-missing-vfs-list');
    if (!box || !title || !listEl) return;

    while (listEl.firstChild) listEl.removeChild(listEl.firstChild);
    const items = Array.isArray(missingPaths) ? missingPaths : [];
    if (items.length === 0) {
      box.classList.add('hidden');
      return;
    }

    title.textContent = `存在しないローカル VFS パスが ${items.length} 件あります。レプリカ用 VFS 物理パス置換マップを確認してください。`;
    items.forEach(m => {
      const row = document.createElement('div');
      row.className = 'cluster-missing-vfs-item';

      const main = document.createElement('div');
      main.className = 'cluster-mono';
      main.textContent = `${m.virtualPath || '/'} : ${m.originalPhysicalPath || '-'} → ${m.resolvedPhysicalPath || '-'}`;
      row.appendChild(main);

      const reason = document.createElement('div');
      reason.className = 'cluster-missing-vfs-reason';
      reason.textContent = m.reason || 'フォルダが見つかりません。';
      row.appendChild(reason);

      listEl.appendChild(row);
    });

    box.classList.remove('hidden');
  }

  /**
   * [handleAddMapping] 入力欄から 1 件の物理パス置換ルールをドラフトへ追加します。
   * @returns {void} なし
   */
  function handleAddMapping() {
    if (!canManageFlag) return;
    const srcEl = byId('cluster-map-source-input');
    const dstEl = byId('cluster-map-target-input');
    const noteEl = byId('cluster-map-note-input');
    const errEl = byId('cluster-map-error-box');
    const showErr = msg => {
      if (!errEl) return;
      errEl.textContent = msg;
      errEl.classList.toggle('hidden', !msg);
    };

    const src = (srcEl?.value || '').trim();
    const dst = (dstEl?.value || '').trim();
    const note = (noteEl?.value || '').trim();
    if (!src || !dst) {
      showErr('置換元プレフィックスと置換先プレフィックスはどちらも必須です。');
      return;
    }

    if (mappingsDraft.length >= MAX_MAPPINGS) {
      showErr(`物理パス置換マップは最大 ${MAX_MAPPINGS} 件まで登録できます。`);
      return;
    }

    showErr('');
    mappingsDraft.push({ sourcePrefix: src, targetPrefix: dst, note: note || null });
    if (srcEl) srcEl.value = '';
    if (dstEl) dstEl.value = '';
    if (noteEl) noteEl.value = '';
    renderMappings();
  }

  /**
   * [initClusterPathUi] 置換マップ追加ボタンのイベントリスナーを登録します。
   * @returns {void} なし
   */
  function initClusterPathUi() {
    const addBtn = byId('btn-cluster-map-add');
    if (addBtn) {
      addBtn.addEventListener('click', handleAddMapping);
    }
  }

  window.ClusterPathUi = {
    setMappings,
    setCanManage,
    getMappings,
    renderMissingPaths
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initClusterPathUi);
  } else {
    initClusterPathUi();
  }
})();

