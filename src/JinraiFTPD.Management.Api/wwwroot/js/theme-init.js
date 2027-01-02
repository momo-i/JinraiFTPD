/**
 * @file theme-init.js
 * @description 管理画面のテーマ切替 (システム / ライト / ダーク) を初期描画前に同期適用し FOUC を防止します。
 * @author momo-i
 * @created 2027-01-02
 * @updated 2027-01-02
 */

(function () {
  'use strict';

  const STORAGE_KEY = 'jinrai.theme';
  const VALID_MODES = ['system', 'light', 'dark'];
  const darkMediaQuery = typeof window.matchMedia === 'function'
    ? window.matchMedia('(prefers-color-scheme: dark)')
    : null;

  /**
   * [normalizeThemeMode] 保存値や入力値を許可されたテーマモード (system / light / dark) へ正規化します。
   * @param {unknown} raw - 正規化対象の文字列
   * @returns {'system'|'light'|'dark'} 正規化済みテーマモード
   */
  function normalizeThemeMode(raw) {
    const val = String(raw || '').trim().toLowerCase();
    return VALID_MODES.includes(val) ? val : 'system';
  }

  /**
   * [readStoredThemeMode] localStorage から保存済みのテーマモードを安全に読み出します。
   * @returns {'system'|'light'|'dark'} 保存値または既定値 'system'
   */
  function readStoredThemeMode() {
    try {
      return normalizeThemeMode(window.localStorage.getItem(STORAGE_KEY));
    } catch {
      return 'system';
    }
  }

  /**
   * [resolveEffectiveTheme] 選択モードと OS カラースキーム設定から実効テーマ (light / dark) を決定します。
   * @param {'system'|'light'|'dark'} mode - テーマモード
   * @returns {'light'|'dark'} 実効テーマ
   */
  function resolveEffectiveTheme(mode) {
    if (mode === 'light' || mode === 'dark') {
      return mode;
    }
    return darkMediaQuery && darkMediaQuery.matches ? 'dark' : 'light';
  }

  /**
   * [syncThemeSelectors] デスクトップおよびモバイルヘッダーのテーマ選択ドロップダウン値を同期します。
   * @param {'system'|'light'|'dark'} mode - 現在のテーマモード
   * @returns {void} なし
   */
  function syncThemeSelectors(mode) {
    ['header-theme-select', 'mobile-theme-select'].forEach(id => {
      const el = document.getElementById(id);
      if (el && el.value !== mode) {
        el.value = mode;
      }
    });
  }

  /**
   * [applyThemeMode] ルート要素の data-theme / data-theme-mode 属性を更新し、必要に応じて localStorage へ保存します。
   * @param {unknown} rawMode - 適用するテーマモード
   * @param {boolean} [persist=false] - localStorage へ保存する場合は true
   * @returns {'system'|'light'|'dark'} 適用後のモード
   */
  function applyThemeMode(rawMode, persist) {
    const mode = normalizeThemeMode(rawMode);
    const effective = resolveEffectiveTheme(mode);
    const root = document.documentElement;
    if (root) {
      root.setAttribute('data-theme', effective);
      root.setAttribute('data-theme-mode', mode);
    }
    if (persist) {
      try {
        window.localStorage.setItem(STORAGE_KEY, mode);
      } catch {
        // Ignore storage quota or private mode restrictions
      }
    }
    syncThemeSelectors(mode);
    return mode;
  }

  /**
   * [initThemeControls] DOM 準備完了後にヘッダーおよびモバイルのテーマ切替要素へイベントを登録します。
   * @returns {void} なし
   */
  function initThemeControls() {
    const currentMode = readStoredThemeMode();
    applyThemeMode(currentMode, false);

    ['header-theme-select', 'mobile-theme-select'].forEach(id => {
      const el = document.getElementById(id);
      if (!el) return;
      el.addEventListener('change', () => {
        applyThemeMode(el.value, true);
      });
    });
  }

  // FOUC 防止のため <head> 読み込み直後に同期適用
  applyThemeMode(readStoredThemeMode(), false);

  if (darkMediaQuery) {
    const onOsThemeChange = () => {
      if (readStoredThemeMode() === 'system') {
        applyThemeMode('system', false);
      }
    };
    if (typeof darkMediaQuery.addEventListener === 'function') {
      darkMediaQuery.addEventListener('change', onOsThemeChange);
    }
  }

  window.JinraiTheme = {
    STORAGE_KEY,
    getMode: readStoredThemeMode,
    applyMode: mode => applyThemeMode(mode, true)
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initThemeControls);
  } else {
    initThemeControls();
  }
})();

