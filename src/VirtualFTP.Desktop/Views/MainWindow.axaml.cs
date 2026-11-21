using Avalonia.Controls;
using Avalonia.Input;
using VirtualFTP.Desktop.ViewModels;

namespace VirtualFTP.Desktop.Views;

public sealed partial class MainWindow : Window
{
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
            }
        };
    }

    private void OnUserGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.OpenDetailModalCommand.CanExecute(null))
        {
            vm.OpenDetailModalCommand.Execute(null);
        }
    }
}

