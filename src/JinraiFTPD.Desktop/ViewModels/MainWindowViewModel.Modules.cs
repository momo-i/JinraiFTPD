// ============================================================================
// ファイル名 : MainWindowViewModel.Modules.cs
// 機能概要   : Desktop 管理画面（設定・モジュール管理タブ）のモジュール一覧状態・設定プレビュー管理
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using System.Collections.ObjectModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [DesktopModuleRowItem] Desktop のモジュール管理タブへ表示するモジュール 1 件分の表示モデルです。
/// </summary>
public sealed class DesktopModuleRowItem
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// [DesktopModuleRowItem] API 応答 DTO から Desktop 表示行モデルを初期化します。
    /// </summary>
    /// <param name="source">管理 API から取得したモジュール DTO。</param>
    public DesktopModuleRowItem(DesktopModuleStatusItem source)
    {
        ArgumentNullException.ThrowIfNull(source);

        Id = source.Id;
        Name = string.IsNullOrWhiteSpace(source.Name) ? source.Id : source.Name;
        Version = source.Version;
        VersionDisplay = string.IsNullOrWhiteSpace(source.Version) ? "-" : $"v{source.Version}";
        Category = string.IsNullOrWhiteSpace(source.Category) ? "General" : source.Category;
        Description = source.Description ?? string.Empty;
        DefaultEnabled = source.DefaultEnabled;
        DefaultEnabledDisplay = source.DefaultEnabled ? "有効" : "無効";

        IReadOnlyList<string> deps = source.Dependencies ?? [];
        HasDependencies = deps.Count > 0;
        DependenciesText = HasDependencies ? string.Join(", ", deps) : "-";

        State = source.State ?? "Disabled";
        (StateDisplay, StateBadgeBackground, StateBadgeBorder, StateBadgeForeground) =
            ResolveStateBadgeVisuals(State);

        ErrorMessage = source.ErrorMessage ?? string.Empty;
        HasErrorMessage = string.Equals(State, "Error", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(ErrorMessage);

        if (source.Settings is { ValueKind: JsonValueKind.Object } settingsElem
            && settingsElem.EnumerateObject().Any())
        {
            SettingsJson = JsonSerializer.Serialize(settingsElem, IndentedJsonOptions);
            HasSettings = true;
        }
        else
        {
            SettingsJson = string.Empty;
            HasSettings = false;
        }
    }

    /// <summary>モジュール一意識別子を取得します。</summary>
    public string Id { get; }

    /// <summary>モジュール表示名を取得します。</summary>
    public string Name { get; }

    /// <summary>セマンティックバージョン文字列を取得します。</summary>
    public string Version { get; }

    /// <summary>バッジ表示用のバージョン表記を取得します。</summary>
    public string VersionDisplay { get; }

    /// <summary>機能カテゴリを取得します。</summary>
    public string Category { get; }

    /// <summary>モジュール概要説明を取得します。</summary>
    public string Description { get; }

    /// <summary>既定有効状態を取得します。</summary>
    public bool DefaultEnabled { get; }

    /// <summary>日本語表記の既定状態を取得します。</summary>
    public string DefaultEnabledDisplay { get; }

    /// <summary>依存モジュール ID のカンマ区切り文字列を取得します。</summary>
    public string DependenciesText { get; }

    /// <summary>依存モジュールが存在するかを取得します。</summary>
    public bool HasDependencies { get; }

    /// <summary>稼働状態文字列（<c>Enabled</c> / <c>Disabled</c> / <c>Error</c>）を取得します。</summary>
    public string State { get; }

    /// <summary>状態バッジ表示テキストを取得します。</summary>
    public string StateDisplay { get; }

    /// <summary>状態バッジ背景色を取得します。</summary>
    public string StateBadgeBackground { get; }

    /// <summary>状態バッジ枠線色を取得します。</summary>
    public string StateBadgeBorder { get; }

    /// <summary>状態バッジ前景色を取得します。</summary>
    public string StateBadgeForeground { get; }

    /// <summary>異常発生時のエラーメッセージを取得します。</summary>
    public string ErrorMessage { get; }

    /// <summary>エラーメッセージ表示が必要かを取得します。</summary>
    public bool HasErrorMessage { get; }

    /// <summary>整形済みのマスク済みモジュール設定 JSON 文字列を取得します。</summary>
    public string SettingsJson { get; }

    /// <summary>設定項目が存在するかを取得します。</summary>
    public bool HasSettings { get; }

    /// <summary>設定項目が存在しないかを取得します。</summary>
    public bool HasNoSettings => !HasSettings;

    private static (string Label, string Background, string Border, string Foreground) ResolveStateBadgeVisuals(string state)
    {
        if (string.Equals(state, "Enabled", StringComparison.OrdinalIgnoreCase))
        {
            return ("有効 (Enabled)", "#064E3B", "#22C55E", "#86EFAC");
        }

        if (string.Equals(state, "Error", StringComparison.OrdinalIgnoreCase))
        {
            return ("異常 (Error)", "#7F1D1D", "#EF4444", "#FECACA");
        }

        return ("無効 (Disabled)", "#1E293B", "#64748B", "#CBD5E1");
    }
}

public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingsGeneralTab))]
    [NotifyPropertyChangedFor(nameof(IsSettingsModulesTab))]
    private string _activeSettingsTab = "general";

    /// <summary>設定画面の「サーバー設定」タブが選択されているかを取得します。</summary>
    public bool IsSettingsGeneralTab => ActiveSettingsTab == "general";

    /// <summary>設定画面の「モジュール管理」タブが選択されているかを取得します。</summary>
    public bool IsSettingsModulesTab => ActiveSettingsTab == "modules";

    /// <summary>モジュール管理タブに表示する組み込みモジュール一覧コレクションを取得します。</summary>
    public ObservableCollection<DesktopModuleRowItem> ModuleItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoModules))]
    private bool _isModulesLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModulesError))]
    [NotifyPropertyChangedFor(nameof(HasNoModules))]
    private string _modulesErrorMessage = string.Empty;

    /// <summary>モジュール管理タブにエラーメッセージを表示すべきかを取得します。</summary>
    public bool HasModulesError => !string.IsNullOrWhiteSpace(ModulesErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModulesFeedback))]
    private string _modulesFeedbackMessage = string.Empty;

    /// <summary>モジュール管理タブに成功通知バナーを表示すべきかを取得します。</summary>
    public bool HasModulesFeedback => !string.IsNullOrWhiteSpace(ModulesFeedbackMessage);

    [ObservableProperty]
    private string _modulesSummaryText = string.Empty;

    /// <summary>読み込み完了済み・エラーなし状態でモジュールが 0 件かを取得します。</summary>
    public bool HasNoModules => !IsModulesLoading && !HasModulesError && ModuleItems.Count == 0;

    /// <summary>
    /// [SelectSettingsTabAsync] 設定画面内のタブ（サーバー設定 / モジュール管理）を切り替えます。
    /// </summary>
    /// <param name="tab">遷移先タブ識別子（<c>general</c> または <c>modules</c>）。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    private async Task SelectSettingsTabAsync(string? tab)
    {
        ActiveSettingsTab = string.Equals(tab, "modules", StringComparison.OrdinalIgnoreCase)
            ? "modules"
            : "general";

        if (IsSettingsModulesTab)
        {
            await LoadModulesAsync(manualRefresh: false);
        }
    }

    /// <summary>
    /// [ReloadModulesAsync] モジュール一覧を「再読み込み」ボタン押下時モードで再取得します。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    private Task ReloadModulesAsync() => LoadModulesAsync(manualRefresh: true);

    /// <summary>
    /// [LoadModulesAsync] 管理 API <c>GET /api/v1/modules</c> を呼び出して <see cref="ModuleItems"/> を更新します。
    /// </summary>
    /// <param name="manualRefresh">手動再読み込み操作による更新通知を出す場合は <see langword="true"/>。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task LoadModulesAsync(bool manualRefresh = false, CancellationToken ct = default)
    {
        if (IsModulesLoading)
        {
            return;
        }

        IsModulesLoading = true;
        ModulesErrorMessage = string.Empty;
        if (manualRefresh)
        {
            ModulesFeedbackMessage = string.Empty;
        }

        try
        {
            IReadOnlyList<DesktopModuleStatusItem>? items = await _apiClient.GetModulesAsync(ct);
            if (items is null)
            {
                ModuleItems.Clear();
                ModulesSummaryText = string.Empty;
                ModulesErrorMessage = string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage)
                    ? "モジュール一覧の取得に失敗しました。"
                    : _apiClient.LastErrorMessage!;
                return;
            }

            ModuleItems.Clear();
            int enabledCount = 0;
            int disabledCount = 0;
            int errorCount = 0;
            foreach (DesktopModuleStatusItem item in items)
            {
                ModuleItems.Add(new DesktopModuleRowItem(item));
                if (string.Equals(item.State, "Enabled", StringComparison.OrdinalIgnoreCase))
                {
                    enabledCount++;
                }
                else if (string.Equals(item.State, "Error", StringComparison.OrdinalIgnoreCase))
                {
                    errorCount++;
                }
                else
                {
                    disabledCount++;
                }
            }

            ModulesSummaryText = $"合計 {items.Count} 件 (有効: {enabledCount} / 無効: {disabledCount} / 異常: {errorCount})";
            if (manualRefresh)
            {
                ModulesFeedbackMessage = $"モジュール一覧を更新しました({items.Count} 件)";
            }
        }
        catch (Exception ex)
        {
            ModuleItems.Clear();
            ModulesSummaryText = string.Empty;
            ModulesErrorMessage = $"モジュール一覧の取得に失敗しました: {ex.Message}";
        }
        finally
        {
            IsModulesLoading = false;
            OnPropertyChanged(nameof(HasNoModules));
        }
    }
}

