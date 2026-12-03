// ============================================================================
// ファイル名 : MainWindow.axaml.cs
// 機能概要   : メインウィンドウの初期化・クリップボード連携・ユーザー一覧操作イベント処理
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-03
// ============================================================================

using Avalonia.Controls;
using Avalonia.Input;
using VirtualFTP.Desktop.ViewModels;

namespace VirtualFTP.Desktop.Views;

/// <summary>
/// 管理コンソールのメインウィンドウコードビハインドクラスです。
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>
    /// [MainWindow] コンポーネントを初期化し、DataContext 変更時に ViewModel へクリップボードコピー処理を注入します。
    /// </summary>
    /// <remarks>
    /// 注意点：Clipboard プロパティが null の環境ではコピー処理はスキップされます。
    /// </remarks>
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.CopyToClipboardAsync = async text =>
                {
                    if (Clipboard is not null)
                    {
                        await Clipboard.SetTextAsync(text);
                    }
                };
                vm.GetWindowHandle = () => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            }
        };
    }

    /// <summary>
    /// [OnUserGridDoubleTapped] ユーザー一覧グリッドのダブルタップ時に詳細モーダル表示コマンドを実行します。
    /// </summary>
    /// <param name="sender">イベント送信元オブジェクト。</param>
    /// <param name="e">タップイベント引数。</param>
    /// <remarks>
    /// 注意点：DataContext が MainWindowViewModel であり、コマンドが実行可能な場合のみ動作します。
    /// </remarks>
    private void OnUserGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.OpenDetailModalCommand.CanExecute(null))
        {
            vm.OpenDetailModalCommand.Execute(null);
        }
    }
}

