// ============================================================================
// ファイル名 : MainWindowViewModel.Modules.cs
// 機能概要   : Desktop 管理画面（設定・モジュール管理タブ）のモジュール一覧状態・設定プレビュー管理
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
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
public sealed partial class DesktopModuleRowItem : ObservableObject
{
    /// <summary>ClamAV モジュールのマニフェスト識別子。</summary>
    public const string ClamAvModuleId = "jinrai.security.clamav";

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Func<DesktopModuleRowItem, Task>? _testClamAvHealthAction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestClamAvHealth))]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthButtonText))]
    private bool _isTestingClamAvHealth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClamAvHealthResult))]
    private string _clamAvHealthResultMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthBannerBackground))]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthBannerBorder))]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthBannerForeground))]
    private bool _isClamAvHealthSuccess;

    /// <summary>
    /// [DesktopModuleRowItem] API 応答 DTO から Desktop 表示行モデルを初期化します。
    /// </summary>
    /// <param name="source">管理 API から取得したモジュール DTO。</param>
    /// <param name="testClamAvHealthAction">ClamAV 疎通確認ボタン押下時に実行する非同期ハンドラ（任意）。</param>
    public DesktopModuleRowItem(
        DesktopModuleStatusItem source,
        Func<DesktopModuleRowItem, Task>? testClamAvHealthAction = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _testClamAvHealthAction = testClamAvHealthAction;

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

        IsClamAvModule = string.Equals(Id, ClamAvModuleId, StringComparison.OrdinalIgnoreCase);
        IsEnabledState = string.Equals(State, "Enabled", StringComparison.OrdinalIgnoreCase);
        if (IsClamAvModule)
        {
            TestClamAvHealthCommand = new AsyncRelayCommand(
                () => _testClamAvHealthAction is not null ? _testClamAvHealthAction(this) : Task.CompletedTask,
                () => CanTestClamAvHealth);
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

    /// <summary>本行が ClamAV モジュール（<c>jinrai.security.clamav</c>）かどうかを取得します。</summary>
    public bool IsClamAvModule { get; }

    /// <summary>現在モジュールが <c>Enabled</c> 状態かどうかを取得します。</summary>
    public bool IsEnabledState { get; }

    /// <summary>無効/異常時に接続テスト前提案内を表示すべきかを取得します。</summary>
    public bool ShowClamAvHealthHint => IsClamAvModule && !IsEnabledState;

    /// <summary>ClamAV 接続テストボタンを実行可能かどうかを取得します。</summary>
    public bool CanTestClamAvHealth => IsClamAvModule && IsEnabledState && !IsTestingClamAvHealth;

    /// <summary>ClamAV 接続テストボタンに表示するラベル文字列を取得します。</summary>
    public string ClamAvHealthButtonText => IsTestingClamAvHealth ? "確認中..." : "接続テスト (ClamAV 疎通確認)";

    /// <summary>ClamAV 接続テスト結果バナーを表示すべきかを取得します。</summary>
    public bool HasClamAvHealthResult => !string.IsNullOrWhiteSpace(ClamAvHealthResultMessage);

    /// <summary>ClamAV 接続テスト結果バナーの背景色を取得します。</summary>
    public string ClamAvHealthBannerBackground => IsClamAvHealthSuccess ? "#064E3B" : "#450A0A";

    /// <summary>ClamAV 接続テスト結果バナーの枠線色を取得します。</summary>
    public string ClamAvHealthBannerBorder => IsClamAvHealthSuccess ? "#22C55E" : "#EF4444";

    /// <summary>ClamAV 接続テスト結果バナーの文字色を取得します。</summary>
    public string ClamAvHealthBannerForeground => IsClamAvHealthSuccess ? "#86EFAC" : "#FECACA";

    /// <summary>ClamAV 接続テストを実行するコマンドを取得します。</summary>
    public IAsyncRelayCommand? TestClamAvHealthCommand { get; }

    partial void OnIsTestingClamAvHealthChanged(bool value)
    {
        TestClamAvHealthCommand?.NotifyCanExecuteChanged();
    }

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
    /// <summary>モジュール管理画面に表示する組み込みモジュール一覧コレクションを取得します。</summary>
    public ObservableCollection<DesktopModuleRowItem> ModuleItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoModules))]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isModulesLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isClamAvHealthTesting;

    /// <summary>「再読み込み」ボタンが押下可能かどうかを取得します。</summary>
    public bool CanReloadModules => !IsModulesLoading && !IsClamAvHealthTesting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModulesError))]
    [NotifyPropertyChangedFor(nameof(HasNoModules))]
    private string _modulesErrorMessage = string.Empty;

    /// <summary>モジュール管理画面にエラーメッセージを表示すべきかを取得します。</summary>
    public bool HasModulesError => !string.IsNullOrWhiteSpace(ModulesErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModulesFeedback))]
    private string _modulesFeedbackMessage = string.Empty;

    /// <summary>モジュール管理画面に成功通知バナーを表示すべきかを取得します。</summary>
    public bool HasModulesFeedback => !string.IsNullOrWhiteSpace(ModulesFeedbackMessage);

    [ObservableProperty]
    private string _modulesSummaryText = string.Empty;

    /// <summary>読み込み完了済み・エラーなし状態でモジュールが 0 件かを取得します。</summary>
    public bool HasNoModules => !IsModulesLoading && !HasModulesError && ModuleItems.Count == 0;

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
        if (IsModulesLoading || IsClamAvHealthTesting)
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
                ModuleItems.Add(new DesktopModuleRowItem(item, r => TestClamAvHealthAsync(r)));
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

    /// <summary>
    /// [TestClamAvHealthAsync] ClamAV 疎通確認 API（<c>GET /api/v1/modules/clamav/health</c>）を呼び出し、対象行の結果表示を更新します。
    /// </summary>
    /// <param name="row">対象の ClamAV モジュール行モデル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task TestClamAvHealthAsync(DesktopModuleRowItem row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanTestClamAvHealth || IsModulesLoading || IsClamAvHealthTesting)
        {
            return;
        }

        IsClamAvHealthTesting = true;
        row.IsTestingClamAvHealth = true;

        try
        {
            DesktopClamAvHealthResult? res = await _apiClient.GetClamAvHealthAsync(ct);
            string checkedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            if (res is null)
            {
                string reason = string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage)
                    ? "疎通確認に失敗しました。"
                    : _apiClient.LastErrorMessage!;
                row.IsClamAvHealthSuccess = false;
                row.ClamAvHealthResultMessage = $"接続テストに失敗しました: {reason} (確認時刻: {checkedAt})";
                return;
            }

            string endpointType = string.IsNullOrWhiteSpace(res.EndpointType) ? "Tcp" : res.EndpointType;
            if (res.Reachable)
            {
                string versionText = string.IsNullOrWhiteSpace(res.Version) ? "不明" : res.Version;
                row.IsClamAvHealthSuccess = true;
                row.ClamAvHealthResultMessage = $"接続正常 (ClamAV: {versionText} / 接続種別: {endpointType} / 確認時刻: {checkedAt})";
            }
            else
            {
                row.IsClamAvHealthSuccess = false;
                row.ClamAvHealthResultMessage = $"接続失敗: ClamAV (clamd) へ接続できませんでした(接続種別: {endpointType} / 確認時刻: {checkedAt})";
            }
        }
        catch (Exception ex)
        {
            row.IsClamAvHealthSuccess = false;
            row.ClamAvHealthResultMessage = $"接続テストに失敗しました: {ex.Message}";
        }
        finally
        {
            row.IsTestingClamAvHealth = false;
            IsClamAvHealthTesting = false;
        }
    }
}

