// ============================================================================
// ファイル名 : MainWindowViewModel.Sftp.cs
// 機能概要   : SFTP サーバー設定・SSH ホスト鍵管理・FTP ユーザー別 SSH 公開鍵管理ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// SFTP サーバー設定・SSH ホスト鍵管理・FTP ユーザー別 SSH 公開鍵管理ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const int MaxSshKeysPerUser = 32;

    /// <summary>
    /// [DesktopSshHostKeyRow] SSH ホスト鍵一覧の表示行レコードです。
    /// </summary>
    public sealed record DesktopSshHostKeyRow(
        Guid Id,
        string Algorithm,
        string FingerprintSha256,
        string PublicKeyOpenSsh,
        string CreatedAtDisplay);

    /// <summary>
    /// [DesktopFtpUserSshKeyRow] FTP ユーザー別 SSH 公開鍵一覧の表示行レコードです。
    /// </summary>
    public sealed record DesktopFtpUserSshKeyRow(
        Guid Id,
        string Label,
        string Algorithm,
        string FingerprintSha256,
        string CreatedAtDisplay,
        string LastUsedAtDisplay);

    // SCR-040: SFTP サーバー設定
    [ObservableProperty] private bool _settingSftpEnabled;
    [ObservableProperty] private int _settingSftpPort = 2222;
    [ObservableProperty] private bool _settingSftpAllowPasswordAuth = true;
    [ObservableProperty] private bool _settingSftpAllowPublicKeyAuth = true;
    [ObservableProperty] private bool _settingSftpRequirePublicKey;
    [ObservableProperty] private string _settingSftpBanner = string.Empty;

    // SCR-040: SSH ホスト鍵管理
    public ObservableCollection<DesktopSshHostKeyRow> SshHostKeys { get; } = [];

    /// <summary>
    /// [SshHostKeyAlgorithmOption] SSH ホスト鍵再生成時に選択可能なアルゴリズム選択肢レコードです。
    /// </summary>
    public sealed record SshHostKeyAlgorithmOption(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>
    /// SSH ホスト鍵再生成時に選択可能なアルゴリズム選択肢です。
    /// </summary>
    public IReadOnlyList<SshHostKeyAlgorithmOption> SshHostKeyAlgorithmOptions { get; } =
    [
        new("ssh-ed25519", "ssh-ed25519 (推奨)"),
        new("ecdsa-sha2-nistp256", "ecdsa-sha2-nistp256"),
    ];

    [ObservableProperty]
    private SshHostKeyAlgorithmOption? _selectedSshHostKeyAlgorithmOption = new("ssh-ed25519", "ssh-ed25519 (推奨)");

    /// <summary>
    /// [GetSelectedSshHostKeyAlgorithm] 選択中の SSH ホスト鍵再生成アルゴリズム文字列を返します（未選択時は <c>ssh-ed25519</c>）。
    /// </summary>
    private string GetSelectedSshHostKeyAlgorithm() =>
        SelectedSshHostKeyAlgorithmOption?.Value ?? "ssh-ed25519";

    [ObservableProperty]
    private bool _hasNoSshHostKeys = true;

    [ObservableProperty]
    private bool _isSshHostKeyRotateConfirmOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSshHostKeyError))]
    private string _sshHostKeyErrorMessage = string.Empty;

    /// <summary>SSH ホスト鍵管理のエラーメッセージ有無を取得します。</summary>
    public bool HasSshHostKeyError => !string.IsNullOrWhiteSpace(SshHostKeyErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSshHostKeyFeedback))]
    private string _sshHostKeyFeedbackMessage = string.Empty;

    /// <summary>SSH ホスト鍵管理の成功メッセージ有無を取得します。</summary>
    public bool HasSshHostKeyFeedback => !string.IsNullOrWhiteSpace(SshHostKeyFeedbackMessage);

    // SCR-020: FTP ユーザー別 SSH 公開鍵管理
    public ObservableCollection<DesktopFtpUserSshKeyRow> DetailUserSshKeys { get; } = [];

    [ObservableProperty]
    private bool _hasNoDetailUserSshKeys = true;

    [ObservableProperty]
    private string _detailUserSshKeyCountText = $"0 / {MaxSshKeysPerUser} 件";

    [ObservableProperty]
    private string _detailNewSshKeyLabel = string.Empty;

    [ObservableProperty]
    private string _detailNewSshKeyPublicKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailSshKeyError))]
    private string _detailSshKeyErrorMessage = string.Empty;

    /// <summary>ユーザー SSH 公開鍵管理のエラーメッセージ有無を取得します。</summary>
    public bool HasDetailSshKeyError => !string.IsNullOrWhiteSpace(DetailSshKeyErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailSshKeyFeedback))]
    private string _detailSshKeyFeedbackMessage = string.Empty;

    /// <summary>ユーザー SSH 公開鍵管理の成功メッセージ有無を取得します。</summary>
    public bool HasDetailSshKeyFeedback => !string.IsNullOrWhiteSpace(DetailSshKeyFeedbackMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeleteSshKeyConfirmOpen))]
    [NotifyPropertyChangedFor(nameof(DeleteSshKeyConfirmMessage))]
    private DesktopFtpUserSshKeyRow? _pendingDeleteSshKey;

    /// <summary>SSH 公開鍵削除のインライン確認 UI 表示有無を取得します。</summary>
    public bool IsDeleteSshKeyConfirmOpen => PendingDeleteSshKey is not null;

    /// <summary>SSH 公開鍵削除の確認メッセージを取得します。</summary>
    public string DeleteSshKeyConfirmMessage => PendingDeleteSshKey is { } key
        ? $"SSH 公開鍵「{key.Label}」を削除しますか？"
        : string.Empty;

    /// <summary>
    /// [ApplySftpSettingsToUi] 取得・保存されたサーバー設定の SFTP 6 項目を ViewModel へ反映します。
    /// </summary>
    /// <param name="d">サーバー設定 DTO。</param>
    private void ApplySftpSettingsToUi(DesktopServerSettings d)
    {
        SettingSftpEnabled = d.SftpEnabled;
        SettingSftpPort = d.SftpPort is >= 1 and <= 65535 ? d.SftpPort : 2222;
        SettingSftpAllowPasswordAuth = d.SftpAllowPasswordAuth;
        SettingSftpAllowPublicKeyAuth = d.SftpAllowPublicKeyAuth;
        SettingSftpRequirePublicKey = d.SftpRequirePublicKey;
        SettingSftpBanner = d.SftpBanner ?? string.Empty;
    }

    /// <summary>
    /// [AttachSftpSettings] 現在の SFTP 6 項目を保存用サーバー設定 DTO へ付与します。
    /// </summary>
    /// <param name="baseSettings">基本設定 DTO。</param>
    /// <returns>SFTP 設定を付与した DTO。</returns>
    private DesktopServerSettings AttachSftpSettings(DesktopServerSettings baseSettings) =>
        baseSettings with
        {
            SftpEnabled = SettingSftpEnabled,
            SftpPort = SettingSftpPort,
            SftpAllowPasswordAuth = SettingSftpAllowPasswordAuth,
            SftpAllowPublicKeyAuth = SettingSftpAllowPublicKeyAuth,
            SftpRequirePublicKey = SettingSftpRequirePublicKey,
            SftpBanner = (SettingSftpBanner ?? string.Empty).Trim(),
        };

    /// <summary>
    /// [LoadSshHostKeysAsync] SSH ホスト鍵一覧を再読み込みします。
    /// </summary>
    [RelayCommand]
    public Task LoadSshHostKeysAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        await LoadSshHostKeysInternalAsync(ct, showFeedback: true);
    });

    /// <summary>
    /// [LoadSshHostKeysInternalAsync] SSH ホスト鍵一覧 API を取得してコレクションを更新します。
    /// </summary>
    private async Task LoadSshHostKeysInternalAsync(
        CancellationToken ct,
        bool showFeedback = false,
        bool preserveFeedback = false)
    {
        SshHostKeyErrorMessage = string.Empty;
        if (!preserveFeedback)
        {
            SshHostKeyFeedbackMessage = string.Empty;
        }
        IsSshHostKeyRotateConfirmOpen = false;

        IReadOnlyList<DesktopSshHostKey> keys = await _apiClient.GetSshHostKeysAsync(ct);
        if (!string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage))
        {
            SshHostKeyErrorMessage = _apiClient.LastErrorMessage;
        }

        SshHostKeys.Clear();
        foreach (DesktopSshHostKey k in keys)
        {
            SshHostKeys.Add(new DesktopSshHostKeyRow(
                k.Id,
                k.Algorithm,
                k.FingerprintSha256,
                k.PublicKeyOpenSsh,
                FormatUiDateTime(k.CreatedAtUtc, "yyyy/MM/dd HH:mm")));
        }

        HasNoSshHostKeys = SshHostKeys.Count == 0;
        if (showFeedback && string.IsNullOrWhiteSpace(SshHostKeyErrorMessage))
        {
            SshHostKeyFeedbackMessage = "SSH ホスト鍵一覧を再読み込みしました。";
        }
    }

    /// <summary>
    /// [RequestRotateSshHostKey] SSH ホスト鍵ローテーションのインライン確認 UI を開きます（SuperAdmin 専用）。
    /// </summary>
    [RelayCommand]
    public void RequestRotateSshHostKey()
    {
        if (!CanAdminister)
        {
            SshHostKeyErrorMessage = "SSH ホスト鍵のローテーションは最高管理者のみ実行できます。";
            return;
        }

        SshHostKeyErrorMessage = string.Empty;
        SshHostKeyFeedbackMessage = string.Empty;
        IsSshHostKeyRotateConfirmOpen = true;
    }

    /// <summary>
    /// [CancelRotateSshHostKey] SSH ホスト鍵ローテーションの確認 UI を閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelRotateSshHostKey() => IsSshHostKeyRotateConfirmOpen = false;

    /// <summary>
    /// [ConfirmRotateSshHostKeyAsync] SSH ホスト鍵をローテーションし、一覧を更新します（SuperAdmin 専用）。
    /// </summary>
    [RelayCommand]
    public Task ConfirmRotateSshHostKeyAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsSshHostKeyRotateConfirmOpen = false;
        if (!CanAdminister)
        {
            SshHostKeyErrorMessage = "SSH ホスト鍵のローテーションは最高管理者のみ実行できます。";
            return;
        }

        SshHostKeyErrorMessage = string.Empty;
        SshHostKeyFeedbackMessage = string.Empty;

        string selectedAlg = GetSelectedSshHostKeyAlgorithm();
        DesktopSshHostKey? rotated = await _apiClient.RotateSshHostKeyAsync(selectedAlg, ct);
        if (rotated is null)
        {
            SshHostKeyErrorMessage = _apiClient.LastErrorMessage ?? "SSH ホスト鍵のローテーションに失敗しました。";
            return;
        }

        await LoadSshHostKeysInternalAsync(ct, showFeedback: false, preserveFeedback: true);
        SshHostKeyFeedbackMessage = $"アルゴリズム {selectedAlg} で SSH ホスト鍵をローテーションしました。";
    });

    /// <summary>
    /// [CopySshHostPublicKeyAsync] OpenSSH 形式の SSH ホスト公開鍵をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopySshHostPublicKeyAsync(string? publicKeyOpenSsh)
    {
        SshHostKeyErrorMessage = string.Empty;
        string text = (publicKeyOpenSsh ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            SshHostKeyErrorMessage = "コピー対象の SSH 公開鍵が空です。";
            return;
        }

        if (CopyToClipboardAsync is null)
        {
            SshHostKeyErrorMessage = "クリップボードへコピーできませんでした。";
            return;
        }

        await CopyToClipboardAsync(text);
        SshHostKeyFeedbackMessage = "SSH ホスト公開鍵をクリップボードへコピーしました。";
    }

    /// <summary>
    /// [LoadDetailUserSshKeysInternalAsync] 指定 FTP ユーザーの SSH 公開鍵一覧を読み込みます。
    /// </summary>
    private async Task LoadDetailUserSshKeysInternalAsync(
        Guid userId,
        CancellationToken ct,
        bool preserveFeedback = false)
    {
        PendingDeleteSshKey = null;
        DetailSshKeyErrorMessage = string.Empty;
        if (!preserveFeedback)
        {
            DetailSshKeyFeedbackMessage = string.Empty;
        }

        IReadOnlyList<DesktopFtpUserSshKey> keys = await _apiClient.GetFtpUserSshKeysAsync(userId, ct);
        if (!string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage))
        {
            DetailSshKeyErrorMessage = _apiClient.LastErrorMessage;
        }

        DetailUserSshKeys.Clear();
        foreach (DesktopFtpUserSshKey k in keys)
        {
            DetailUserSshKeys.Add(new DesktopFtpUserSshKeyRow(
                k.Id,
                k.Label,
                k.Algorithm,
                k.FingerprintSha256,
                FormatUiDateTime(k.CreatedAtUtc, "yyyy/MM/dd HH:mm"),
                k.LastUsedAtUtc is { } used ? FormatUiDateTime(used, "yyyy/MM/dd HH:mm") : "-"));
        }

        HasNoDetailUserSshKeys = DetailUserSshKeys.Count == 0;
        DetailUserSshKeyCountText = $"{DetailUserSshKeys.Count} / {MaxSshKeysPerUser} 件";
    }

    /// <summary>
    /// [ClearDetailUserSshKeyState] 詳細モーダル終了時に SSH 公開鍵管理の一時入力・エラー・確認状態を初期化します。
    /// </summary>
    private void ClearDetailUserSshKeyState()
    {
        PendingDeleteSshKey = null;
        DetailNewSshKeyLabel = string.Empty;
        DetailNewSshKeyPublicKey = string.Empty;
        DetailSshKeyErrorMessage = string.Empty;
        DetailSshKeyFeedbackMessage = string.Empty;
        DetailUserSshKeys.Clear();
        HasNoDetailUserSshKeys = true;
        DetailUserSshKeyCountText = $"0 / {MaxSshKeysPerUser} 件";
    }

    /// <summary>
    /// [AddDetailUserSshKeyAsync] 詳細編集中の FTP ユーザーへ新しい SSH 公開鍵を追加登録します。
    /// </summary>
    [RelayCommand]
    public Task AddDetailUserSshKeyAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (DetailSelectedUser is null) return;
        if (!CanOperate)
        {
            DetailSshKeyErrorMessage = "SSH 公開鍵の追加は運用管理者または最高管理者のみ実行できます。";
            return;
        }

        PendingDeleteSshKey = null;
        DetailSshKeyErrorMessage = string.Empty;
        DetailSshKeyFeedbackMessage = string.Empty;

        string label = (DetailNewSshKeyLabel ?? string.Empty).Trim();
        string pubKey = (DetailNewSshKeyPublicKey ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(pubKey))
        {
            DetailSshKeyErrorMessage = "OpenSSH 公開鍵を入力してください。";
            return;
        }

        if (label.Length > 128)
        {
            DetailSshKeyErrorMessage = "ラベルは 128 文字以内で入力してください。";
            return;
        }

        DesktopFtpUserSshKey? created = await _apiClient.AddFtpUserSshKeyAsync(
            DetailSelectedUser.Id,
            label,
            pubKey,
            ct);
        if (created is null)
        {
            DetailSshKeyErrorMessage = _apiClient.LastErrorMessage ?? "SSH 公開鍵の登録に失敗しました。";
            return;
        }

        DetailNewSshKeyLabel = string.Empty;
        DetailNewSshKeyPublicKey = string.Empty;
        await LoadDetailUserSshKeysInternalAsync(DetailSelectedUser.Id, ct, preserveFeedback: true);
        DetailSshKeyFeedbackMessage = "SSH 公開鍵を追加しました。";
    });

    /// <summary>
    /// [RequestDeleteDetailUserSshKey] 指定 SSH 公開鍵の削除確認 UI を表示します。
    /// </summary>
    [RelayCommand]
    public void RequestDeleteDetailUserSshKey(DesktopFtpUserSshKeyRow? key)
    {
        if (key is null) return;
        if (!CanOperate)
        {
            DetailSshKeyErrorMessage = "SSH 公開鍵の削除は運用管理者または最高管理者のみ実行できます。";
            return;
        }

        DetailSshKeyErrorMessage = string.Empty;
        DetailSshKeyFeedbackMessage = string.Empty;
        PendingDeleteSshKey = key;
    }

    /// <summary>
    /// [CancelDeleteDetailUserSshKey] SSH 公開鍵の削除確認 UI を閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteDetailUserSshKey() => PendingDeleteSshKey = null;

    /// <summary>
    /// [ConfirmDeleteDetailUserSshKeyAsync] 確認済みの SSH 公開鍵を削除し、一覧を再取得します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmDeleteDetailUserSshKeyAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopFtpUserSshKeyRow? target = PendingDeleteSshKey;
        PendingDeleteSshKey = null;
        if (DetailSelectedUser is null || target is null) return;

        bool ok = await _apiClient.DeleteFtpUserSshKeyAsync(DetailSelectedUser.Id, target.Id, ct);
        if (!ok)
        {
            DetailSshKeyErrorMessage = _apiClient.LastErrorMessage ?? "SSH 公開鍵の削除に失敗しました。";
            return;
        }

        await LoadDetailUserSshKeysInternalAsync(DetailSelectedUser.Id, ct, preserveFeedback: true);
        DetailSshKeyFeedbackMessage = "SSH 公開鍵を削除しました。";
    });
}

