// ============================================================================
// ファイル名 : LoginViewModel.cs
// 機能概要   : 管理コンソールのログイン認証および MFA 要求状態を管理する ViewModel
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualFTP.Desktop.Services;

namespace VirtualFTP.Desktop.ViewModels;

/// <summary>
/// 管理者ログインおよび TOTP 二要素認証フローを担当する ViewModel です。
/// </summary>
/// <param name="apiClient">認証 API リクエストを送信する管理 API クライアント。</param>
public sealed partial class LoginViewModel(ManagementApiClient apiClient) : ObservableObject
{
    /// <summary>入力された管理者ユーザー名。</summary>
    [ObservableProperty]
    private string _username = string.Empty;

    /// <summary>入力されたパスワード。</summary>
    [ObservableProperty]
    private string _password = string.Empty;

    /// <summary>入力された 6 桁の TOTP 認証コード。</summary>
    [ObservableProperty]
    private string _totpCode = string.Empty;

    /// <summary>二要素認証 (MFA) の追加入力が必要かどうかを示すフラグ。</summary>
    [ObservableProperty]
    private bool _requiresMfa;

    /// <summary>MFA 検証時に使用する一時トークン。</summary>
    [ObservableProperty]
    private string? _mfaToken;

    /// <summary>認証結果や案内メッセージを表示するステータステキスト。</summary>
    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>認証完了時にユーザー名とロールを通知するイベント。</summary>
    public event Action<string, string>? Authenticated;

    /// <summary>
    /// [LoginAsync] 入力された認証情報でログイン API を呼び出し、MFA 要求または認証完了イベントを発火します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期ログイン処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：通信例外は呼び出し側またはグローバル例外ハンドラで捕捉される前提です。
    /// </remarks>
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

