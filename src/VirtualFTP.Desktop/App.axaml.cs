using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using VirtualFTP.Desktop.ViewModels;
using VirtualFTP.Desktop.Views;

namespace VirtualFTP.Desktop;

public sealed class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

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
