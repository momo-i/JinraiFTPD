using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualFTP.Desktop.Services;

namespace VirtualFTP.Desktop.ViewModels;

public sealed partial class LoginViewModel(ManagementApiClient apiClient) : ObservableObject
{
    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _totpCode = string.Empty;

    [ObservableProperty]
    private bool _requiresMfa;

    [ObservableProperty]
    private string? _mfaToken;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public event Action<string, string>? Authenticated;

    [RelayCommand]
    public async Task LoginAsync(CancellationToken ct = default)
    {
        AuthSessionResult res = await apiClient.LoginAsync(Username, Password, ct);
        if (!res.Success)
        {
            StatusMessage = res.ErrorMessage ?? "Authentication failed.";
            return;
        }

        if (res.RequiresMfa)
        {
            RequiresMfa = true;
            MfaToken = res.MfaToken;
            StatusMessage = "Enter 6-digit TOTP code.";
            return;
        }

        StatusMessage = "Authenticated.";
        Authenticated?.Invoke(res.Username ?? Username, res.Role ?? "Auditor");
    }
}

