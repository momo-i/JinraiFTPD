/**
 * @file app.js
 * @description 初期イベントリスナー登録 (visibilitychange / グラフ / クリック / スクロールスパイ) および DOMContentLoaded 起動シーケンス
 * @author momo-i
 * @created 2026-12-21
 * @updated 2026-12-29
 */

document.addEventListener('visibilitychange', () => {
  scheduleHealthCheck();
  if (!document.hidden) {
    runHealthCheck();
    if (typeof handleUpdateVisibilityResume === 'function') handleUpdateVisibilityResume();
  }
});

(function bindTrafficChartEvents() {
  const canvas = document.getElementById('traffic-chart-canvas');
  if (!canvas) return;
  canvas.addEventListener('mousemove', ev => {
    if (!trafficChartLayout || !trafficChartLayout.points || trafficChartLayout.points.length === 0) return;
    const rect = canvas.getBoundingClientRect();
    const x = ev.clientX - rect.left;
    const { padLeft, plotW, points } = trafficChartLayout;
    if (x < padLeft || x > padLeft + plotW) {
      if (trafficHoverIndex !== -1) {
        trafficHoverIndex = -1;
        renderTrafficChart();
      }
      return;
    }
    const ratio = (x - padLeft) / plotW;
    const idx = Math.max(0, Math.min(points.length - 1, Math.round(ratio * (points.length - 1))));
    if (idx !== trafficHoverIndex) {
      trafficHoverIndex = idx;
      renderTrafficChart();
    }
  });
  canvas.addEventListener('mouseleave', () => {
    if (trafficHoverIndex !== -1) {
      trafficHoverIndex = -1;
      renderTrafficChart();
    } else {
      const tip = document.getElementById('traffic-chart-tooltip');
      if (tip) tip.classList.add('hidden');
    }
  });
  window.addEventListener('resize', scheduleTrafficChartRedraw);
  window.addEventListener('orientationchange', scheduleTrafficChartRedraw);
  const wrap = document.getElementById('traffic-chart-wrap');
  if (wrap && typeof ResizeObserver === 'function') {
    const trafficResizeObserver = new ResizeObserver(() => {
      scheduleTrafficChartRedraw();
    });
    trafficResizeObserver.observe(wrap);
  }
})();

document.addEventListener('click', () => hideDashContextMenu());

initMobileNavigation();
if (typeof initUpdateNotificationsUi === 'function') initUpdateNotificationsUi();
if (typeof initSftpKeysUi === 'function') initSftpKeysUi();
if (typeof initSettingsSectionActions === 'function') initSettingsSectionActions();

(function bindWebhookCrossLinks() {
  const gotoCustomBtn = document.getElementById('btn-goto-custom-webhook-module');
  if (!gotoCustomBtn) return;
  gotoCustomBtn.addEventListener('click', () => {
    if (typeof navigateToModuleCard === 'function') {
      void navigateToModuleCard('jinrai.notifications.webhook');
    }
  });
})();

(function bindHelpDocsLinks() {
  const onlineBtn = document.getElementById('btn-docs-online');
  if (onlineBtn) {
    onlineBtn.addEventListener('click', () => {
      if (typeof openOnlineDocs === 'function') openOnlineDocs();
    });
  }
  const glossaryBtn = document.getElementById('btn-docs-glossary');
  if (glossaryBtn) {
    glossaryBtn.addEventListener('click', () => {
      if (typeof openGlossaryDocs === 'function') openGlossaryDocs();
    });
  }
  const localBtn = document.getElementById('btn-docs-local');
  if (localBtn) {
    localBtn.addEventListener('click', () => {
      if (typeof openLocalDocs === 'function') openLocalDocs();
    });
  }
  const releaseBtn = document.getElementById('btn-docs-release');
  if (releaseBtn) {
    releaseBtn.addEventListener('click', () => {
      if (typeof openDocsReleasePage === 'function') openDocsReleasePage();
    });
  }
  const copyDataDirBtn = document.getElementById('btn-docs-copy-datadir');
  if (copyDataDirBtn) {
    copyDataDirBtn.addEventListener('click', () => {
      if (typeof copyDataDirectoryPath === 'function') void copyDataDirectoryPath();
    });
  }
  const dashKickBtn = document.getElementById('btn-dash-kick');
  if (dashKickBtn) {
    dashKickBtn.addEventListener('click', () => {
      if (typeof kickSelectedSession === 'function') void kickSelectedSession();
    });
  }
  const dashCtxKickBtn = document.getElementById('btn-dash-context-kick');
  if (dashCtxKickBtn) {
    dashCtxKickBtn.addEventListener('click', () => {
      if (typeof kickContextSession === 'function') void kickContextSession();
    });
  }
})();

(function initSettingsScrollSpy() {
  const mainEl = document.querySelector('main');
  if (!mainEl) return;
  mainEl.addEventListener('scroll', () => {
    if (currentActiveScreenId !== 'SCR-040') return;
    const sections = Array.from(document.querySelectorAll('.scr040-section'));
    if (sections.length === 0) return;
    const mainTop = mainEl.getBoundingClientRect().top;
    let currentId = sections[0].id;
    for (const sec of sections) {
      const rect = sec.getBoundingClientRect();
      if (rect.top - mainTop <= 96) {
        currentId = sec.id;
      }
    }
    highlightSettingsSubmenu(currentId);
  }, { passive: true });
})();

window.addEventListener('DOMContentLoaded', async () => {
  try {
    await runHealthCheck();
    scheduleHealthCheck();
    if (!isServerConnected) {
      return;
    }

    try {
      const r = await api('/api/v1/system/bootstrap-status');
      if (!isServerConnected) {
        return;
      }
      if (r.ok && r.data) {
        serverHasPasskeys = !!r.data.hasPasskeys;
        updatePasswordlessPasskeyLoginUi();
      }
      if (r.ok && r.data && r.data.isInitialized === false) {
        isInitialized = false;
        isAuthenticated = false;
        updateSidebar();
        showScreen('SCR-002');
        return;
      }
    } catch {
      // Fallback to login state
    }

    isInitialized = true;
    try {
      const sess = await api('/api/v1/auth/session');
      if (!isServerConnected) {
        return;
      }
      if (sess.ok && sess.data && sess.data.authenticated) {
        setAuth(sess.data.username, sess.data.role);
        return;
      }
    } catch {
      // Ignore and fall back to login
    }

    isAuthenticated = false;
    updateSidebar();
    showScreen('SCR-003');
  } catch {
    if (isServerConnected) {
      isInitialized = true;
      isAuthenticated = false;
      updateSidebar();
      showScreen('SCR-003');
    }
  } finally {
    if (typeof finishAuthInitialization === 'function') {
      finishAuthInitialization();
    } else if (document.body) {
      document.body.classList.remove('auth-initializing');
    }
  }
});
