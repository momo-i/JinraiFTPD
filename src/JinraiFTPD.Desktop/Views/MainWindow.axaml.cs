// ============================================================================
// ファイル名 : MainWindow.axaml.cs
// 機能概要   : メインウィンドウの初期化・クリップボード連携・ユーザー一覧操作イベント処理
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.ViewModels;

namespace JinraiFTPD.Desktop.Views;

/// <summary>
/// 管理コンソールのメインウィンドウコードビハインドクラスです。
/// </summary>
public sealed partial class MainWindow : Window
{
    private DispatcherTimer? _settingsScrollTimer;
    private bool _isAutoScrollingSettings;

    /// <summary>
    /// [MainWindow] コンポーネントを初期化し、DataContext 変更時に ViewModel へクリップボード・HWND・フォーカス制御処理を注入します。
    /// </summary>
    /// <remarks>
    /// 注意点：Clipboard プロパティが null の環境ではコピー処理はスキップされます。
    /// </remarks>
    public MainWindow()
    {
        InitializeComponent();
        if (MainContentScrollViewer is not null)
        {
            MainContentScrollViewer.ScrollChanged += OnMainScrollViewerScrollChanged;
        }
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
                vm.SaveBinaryFileAsync = async (suggestedFileName, contentBytes) =>
                {
                    if (!StorageProvider.CanSave) return false;
                    IStorageFile? file = await StorageProvider.SaveFilePickerAsync(
                        new FilePickerSaveOptions
                        {
                            Title = "保存先ファイルを選択",
                            SuggestedFileName = suggestedFileName,
                        });
                    if (file is null) return false;
                    await using Stream stream = await file.OpenWriteAsync();
                    stream.SetLength(0);
                    await stream.WriteAsync(contentBytes);
                    await stream.FlushAsync();
                    return true;
                };
                vm.PickHolidayCsvFileAsync = async () =>
                {
                    if (!StorageProvider.CanOpen) return null;
                    IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(
                        new FilePickerOpenOptions
                        {
                            Title = "内閣府 syukujitsu.csv を選択",
                            AllowMultiple = false,
                            FileTypeFilter =
                            [
                                new FilePickerFileType("CSV ファイル (*.csv)") { Patterns = ["*.csv"] },
                            ],
                        });
                    if (files.Count == 0) return null;
                    await using Stream stream = await files[0].OpenReadAsync();
                    const int maxBytes = 512 * 1024;
                    using var ms = new MemoryStream();
                    byte[] buffer = new byte[8192];
                    int read;
                    while ((read = await stream.ReadAsync(buffer)) > 0)
                    {
                        if (ms.Length + read > maxBytes + 1)
                        {
                            ms.Write(buffer, 0, Math.Max(0, (maxBytes + 1) - (int)ms.Length));
                            break;
                        }

                        ms.Write(buffer, 0, read);
                    }

                    return (files[0].Name, ms.ToArray());
                };
                vm.ScrollToSettingsSection = sectionId => Dispatcher.UIThread.Post(
                    () => SmoothScrollToSettingsSection(sectionId),
                    DispatcherPriority.Loaded);
            }
        };
    }

    private Border? ResolveSettingsSectionControl(string sectionId) => sectionId switch
    {
        "scr040-sec-1" => Scr040Sec1,
        "scr040-sec-2" => Scr040Sec2,
        "scr040-sec-3" => Scr040Sec3,
        "scr040-sec-4" => Scr040Sec4,
        "scr040-sec-5" => Scr040Sec5,
        "scr040-sec-6" => Scr040Sec6,
        "scr040-sec-7" => Scr040Sec7,
        "scr040-sec-8" => Scr040Sec8,
        "scr040-sec-9" => Scr040Sec9,
        "scr040-sec-10" => Scr040Sec10,
        "scr040-sec-11" => Scr040Sec11,
        "scr040-sec-12" => Scr040Sec12,
        _ => null,
    };

    private void SmoothScrollToSettingsSection(string sectionId)
    {
        if (MainContentScrollViewer is null)
        {
            return;
        }

        Border? target = ResolveSettingsSectionControl(sectionId);
        if (target is null)
        {
            return;
        }

        Point? relativePos = target.TranslatePoint(new Point(0, 0), MainContentScrollViewer);
        if (relativePos is null)
        {
            return;
        }

        double maxY = Math.Max(0, MainContentScrollViewer.Extent.Height - MainContentScrollViewer.Viewport.Height);
        double destinationY = Math.Clamp(MainContentScrollViewer.Offset.Y + relativePos.Value.Y - 8, 0, maxY);
        double startY = MainContentScrollViewer.Offset.Y;

        _settingsScrollTimer?.Stop();
        if (Math.Abs(destinationY - startY) < 2)
        {
            MainContentScrollViewer.Offset = new Vector(MainContentScrollViewer.Offset.X, destinationY);
            return;
        }

        _isAutoScrollingSettings = true;
        int step = 0;
        const int totalSteps = 12;
        _settingsScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _settingsScrollTimer.Tick += (_, _) =>
        {
            step++;
            double t = Math.Min(1.0, (double)step / totalSteps);
            double eased = 1.0 - Math.Pow(1.0 - t, 3);
            double nextY = startY + ((destinationY - startY) * eased);
            MainContentScrollViewer.Offset = new Vector(MainContentScrollViewer.Offset.X, nextY);
            if (step >= totalSteps)
            {
                _settingsScrollTimer.Stop();
                _isAutoScrollingSettings = false;
            }
        };
        _settingsScrollTimer.Start();
    }

    private void OnMainScrollViewerScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_isAutoScrollingSettings
            || MainContentScrollViewer is null
            || DataContext is not MainWindowViewModel vm
            || !vm.IsScr040)
        {
            return;
        }

        (string Id, Border? Control)[] sections =
        [
            ("scr040-sec-1", Scr040Sec1),
            ("scr040-sec-2", Scr040Sec2),
            ("scr040-sec-3", Scr040Sec3),
            ("scr040-sec-4", Scr040Sec4),
            ("scr040-sec-5", Scr040Sec5),
            ("scr040-sec-6", Scr040Sec6),
            ("scr040-sec-7", Scr040Sec7),
            ("scr040-sec-8", Scr040Sec8),
            ("scr040-sec-9", Scr040Sec9),
            ("scr040-sec-10", Scr040Sec10),
            ("scr040-sec-11", Scr040Sec11),
            ("scr040-sec-12", Scr040Sec12),
        ];

        string currentId = "scr040-sec-1";
        foreach ((string id, Border? ctrl) in sections)
        {
            if (ctrl is null) continue;
            Point? pos = ctrl.TranslatePoint(new Point(0, 0), MainContentScrollViewer);
            if (pos is not null && pos.Value.Y <= 96)
            {
                currentId = id;
            }
        }

        vm.UpdateActiveSettingsSectionFromScroll(currentId);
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

