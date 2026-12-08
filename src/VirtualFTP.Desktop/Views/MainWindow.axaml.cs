// ============================================================================
// ファイル名 : MainWindow.axaml.cs
// 機能概要   : メインウィンドウの初期化・クリップボード連携・ユーザー一覧操作イベント処理
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-06
// ============================================================================

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VirtualFTP.Core;
using VirtualFTP.Desktop.ViewModels;

namespace VirtualFTP.Desktop.Views;

/// <summary>
/// 管理コンソールのメインウィンドウコードビハインドクラスです。
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>
    /// [MainWindow] コンポーネントを初期化し、DataContext 変更時に ViewModel へクリップボード・HWND・フォーカス制御処理を注入します。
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
                vm.FocusLoginTotpInput = () => Dispatcher.UIThread.Post(
                    () => LoginTotpBox?.Focus(),
                    DispatcherPriority.Loaded);
                vm.FocusPasskeyMfaButton = () => Dispatcher.UIThread.Post(
                    () => PasskeyMfaButton?.Focus(),
                    DispatcherPriority.Loaded);
                vm.ScrollAcmeProgressLogsToEnd = () => Dispatcher.UIThread.Post(
                    () => AcmeProgressLogsScrollViewer?.ScrollToEnd(),
                    DispatcherPriority.Background);
                vm.PickTextFileAsync = async title =>
                {
                    if (!StorageProvider.CanOpen) return null;
                    IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(
                        new FilePickerOpenOptions
                        {
                            Title = title,
                            AllowMultiple = false,
                        });
                    if (files.Count == 0) return null;
                    await using Stream stream = await files[0].OpenReadAsync();
                    using var reader = new StreamReader(stream);
                    return await reader.ReadToEndAsync();
                };
                vm.SaveTextFileAsync = async (suggestedFileName, content) =>
                {
                    if (!StorageProvider.CanSave) return false;
                    IStorageFile? file = await StorageProvider.SaveFilePickerAsync(
                        new FilePickerSaveOptions
                        {
                            Title = "生成されたスクリプトを保存",
                            SuggestedFileName = suggestedFileName,
                        });
                    if (file is null) return false;
                    await using Stream stream = await file.OpenWriteAsync();
                    string targetName = !string.IsNullOrWhiteSpace(file.Name) ? file.Name : suggestedFileName;
                    await AcmeHookScriptGenerator.WriteScriptFileAsync(stream, targetName, content);
                    return true;
                };
                vm.PickBackupFileAsync = async () =>
                {
                    if (!StorageProvider.CanOpen) return null;
                    IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(
                        new FilePickerOpenOptions
                        {
                            Title = "暗号化バックアップ (.jfbak) を選択",
                            AllowMultiple = false,
                            FileTypeFilter =
                            [
                                new FilePickerFileType("JinraiFTPD Backup (.jfbak)") { Patterns = ["*.jfbak", "*.json"] },
                            ],
                        });
                    if (files.Count == 0) return null;
                    await using Stream stream = await files[0].OpenReadAsync();
                    using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                    return (files[0].Name, await reader.ReadToEndAsync());
                };
                vm.SaveBackupFileAsync = async (suggestedFileName, contentUtf8) =>
                {
                    if (!StorageProvider.CanSave) return false;
                    IStorageFile? file = await StorageProvider.SaveFilePickerAsync(
                        new FilePickerSaveOptions
                        {
                            Title = "暗号化バックアップの保存先を選択",
                            SuggestedFileName = suggestedFileName,
                            DefaultExtension = "jfbak",
                            FileTypeChoices =
                            [
                                new FilePickerFileType("JinraiFTPD Backup (.jfbak)") { Patterns = ["*.jfbak"] },
                            ],
                        });
                    if (file is null) return false;
                    await using Stream stream = await file.OpenWriteAsync();
                    stream.SetLength(0);
                    await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    await writer.WriteAsync(contentUtf8);
                    await writer.FlushAsync();
                    return true;
                };
            }
        };
    }

    /// <summary>
    /// [OnLoginInputKeyDown] SCR-003 のユーザー名・パスワード入力欄での Enter キー押下時にログインコマンドを実行します。
    /// </summary>
    /// <param name="sender">イベント送信元オブジェクト。</param>
    /// <param name="e">キーイベント引数。</param>
    private void OnLoginInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm && vm.LoginCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.LoginCommand.Execute(null);
        }
    }

    /// <summary>
    /// [OnTotpInputKeyDown] SCR-003 の TOTP 入力欄での Enter キー押下時に MFA 検証コマンドを実行します。
    /// </summary>
    /// <param name="sender">イベント送信元オブジェクト。</param>
    /// <param name="e">キーイベント引数。</param>
    private void OnTotpInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm && vm.VerifyTotpCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.VerifyTotpCommand.Execute(null);
        }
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

    /// <summary>
    /// [OnFolderBrowserDoubleTapped] サーバー側フォルダ参照一覧のダブルタップ時に選択中のドライブまたはフォルダを開きます。
    /// </summary>
    /// <param name="sender">イベント送信元オブジェクト。</param>
    /// <param name="e">タップイベント引数。</param>
    /// <remarks>
    /// 注意点：行内の「開く」ボタン上での連打による二重実行を防ぐため、ボタン起点のイベントは除外します。
    /// </remarks>
    private void OnFolderBrowserDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsEventFromButton(e.Source))
        {
            return;
        }

        if (DataContext is MainWindowViewModel vm &&
            vm.OpenFolderBrowserEntryCommand.CanExecute(vm.FolderBrowserSelectedEntry))
        {
            vm.OpenFolderBrowserEntryCommand.Execute(vm.FolderBrowserSelectedEntry);
        }
    }

    /// <summary>
    /// [IsEventFromButton] イベント発生元要素またはその親に Button コントロールが含まれるかを判定します。
    /// </summary>
    /// <param name="source">イベント発生元オブジェクト。</param>
    /// <returns>ボタン内部から発生したイベントの場合は true。</returns>
    /// <remarks>
    /// 注意点：論理親（StyledElement.Parent）を遡って Button を検出します。
    /// </remarks>
    private static bool IsEventFromButton(object? source)
    {
        Avalonia.StyledElement? current = source as Avalonia.StyledElement;
        while (current is not null)
        {
            if (current is Button)
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }
}

