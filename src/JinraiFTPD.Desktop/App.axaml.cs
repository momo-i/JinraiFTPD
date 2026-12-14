// ============================================================================
// ファイル名 : App.axaml.cs
// 機能概要   : Avalonia アプリケーションの初期化とメインウィンドウ起動・未処理例外処理を行うクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Desktop.Views;

namespace JinraiFTPD.Desktop;

/// <summary>
/// Avalonia デスクトップ管理コンソールのアプリケーションルートクラスです。
/// </summary>
public sealed class App : Application
{
    /// <summary>
    /// [Initialize] App.axaml から XAML リソースおよびアプリケーション構成を読み込みます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// [OnFrameworkInitializationCompleted] フレームワーク初期化完了時にメイン ViewModel と MainWindow を生成し、初期画面遷移を開始します。
    /// </summary>
    /// <remarks>
    /// 注意点：UI スレッドの未処理例外を捕捉してフィードバック文字列へ設定し、Handled を true にしてアプリ終了を抑止します。
    /// </remarks>
    public override void OnFrameworkInitializationCompleted()
    {
        var vm = new MainWindowViewModel();

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            vm.OperationFeedback = $"UIエラー: {e.Exception.Message}";
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = vm,
            };

            Dispatcher.UIThread.Post(async () => await vm.CheckBootstrapAndNavigateAsync());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
