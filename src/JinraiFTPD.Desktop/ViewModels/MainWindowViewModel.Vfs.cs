// ============================================================================
// ファイル名 : MainWindowViewModel.Vfs.cs
// 機能概要   : VFS 仮想マウント管理・マウントウィザード・ACL 管理ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// VFS 仮想マウント管理・マウントウィザード・ACL 管理ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    // SCR-030..032 Mounts / ACL / Quota
    [ObservableProperty]
    private string _newMountVirtualPath = "/Public";

    [ObservableProperty]
    private string _newMountRootPath = string.Empty;

    [ObservableProperty]
    private bool _newMountReadOnly;

    [ObservableProperty]
    private DesktopMount? _selectedMount;

    [ObservableProperty]
    private string _vfsPhysicalPathsText = string.Empty;

    [ObservableProperty]
    private string _vfsAppendPhysicalPath = string.Empty;

    [ObservableProperty]
    private string _vfsVirtualPath = "/";

    [ObservableProperty]
    private bool _vfsIsReadOnly;

    [ObservableProperty]
    private bool _vfsIsEnabled = true;

    [ObservableProperty]
    private DesktopFtpUser? _vfsOwnerUser;

    [ObservableProperty]
    private DesktopFtpGroup? _vfsOwnerGroup;

    [ObservableProperty] private bool _permOwnerRead = true;
    [ObservableProperty] private bool _permOwnerWrite = true;
    [ObservableProperty] private bool _permOwnerDelete = true;
    [ObservableProperty] private bool _permOwnerList = true;

    [ObservableProperty] private bool _permGroupRead = true;
    [ObservableProperty] private bool _permGroupWrite;
    [ObservableProperty] private bool _permGroupDelete;
    [ObservableProperty] private bool _permGroupList = true;

    [ObservableProperty] private bool _permOtherRead;
    [ObservableProperty] private bool _permOtherWrite;
    [ObservableProperty] private bool _permOtherDelete;
    [ObservableProperty] private bool _permOtherList;

    [ObservableProperty] private long _vfsQuotaKb;
    [ObservableProperty] private int _vfsDownloadKbps;
    [ObservableProperty] private int _vfsUploadKbps;
    [ObservableProperty] private bool _vfsEnforceReadOnCwdAndList;

    [ObservableProperty]
    private bool _isMountWizardOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMountWizardStep1))]
    [NotifyPropertyChangedFor(nameof(IsMountWizardStep2))]
    private int _mountWizardStep = 1;

    public bool IsMountWizardStep1 => MountWizardStep == 1;
    public bool IsMountWizardStep2 => MountWizardStep == 2;

    [ObservableProperty] private string _mountWizardPhysicalPaths = string.Empty;
    [ObservableProperty] private string _mountWizardVirtualPath = "/document";
    [ObservableProperty] private DesktopFtpUser? _mountWizardOwnerUser;
    [ObservableProperty] private DesktopFtpGroup? _mountWizardOwnerGroup;

    [ObservableProperty] private bool _mwizOwnerRead = true;
    [ObservableProperty] private bool _mwizOwnerWrite = true;
    [ObservableProperty] private bool _mwizOwnerDelete = true;
    [ObservableProperty] private bool _mwizOwnerList = true;
    [ObservableProperty] private bool _mwizGroupRead = true;
    [ObservableProperty] private bool _mwizGroupWrite;
    [ObservableProperty] private bool _mwizGroupDelete;
    [ObservableProperty] private bool _mwizGroupList = true;
    [ObservableProperty] private bool _mwizOtherRead;
    [ObservableProperty] private bool _mwizOtherWrite;
    [ObservableProperty] private bool _mwizOtherDelete;
    [ObservableProperty] private bool _mwizOtherList;


    [ObservableProperty]
    private string _aclPrincipalType = "User";

    [ObservableProperty]
    private string _aclPrincipalIdText = string.Empty;

    [ObservableProperty]
    private AclPrincipalOption? _selectedAclPrincipal;

    [ObservableProperty]
    private string? _selectedMountPath;

    [ObservableProperty]
    private string _aclEffect = "Allow";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVfsDetailError))]
    private string _vfsDetailErrorMessage = string.Empty;

    /// <summary>SCR-030「選択中の仮想パス詳細設定」カード上部の赤枠エラー表示有無を取得します。</summary>
    public bool HasVfsDetailError => !string.IsNullOrWhiteSpace(VfsDetailErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVfsDetailFeedback))]
    private string _vfsDetailFeedbackMessage = string.Empty;

    /// <summary>SCR-030「選択中の仮想パス詳細設定」カード上部の緑枠通知表示有無を取得します。</summary>
    public bool HasVfsDetailFeedback => !string.IsNullOrWhiteSpace(VfsDetailFeedbackMessage);

    private bool _suppressVfsDetailMessageClear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingAcl), nameof(AclFormTitle), nameof(AclSubmitButtonText))]
    private Guid? _editingAclId;

    /// <summary>ACL フォームが既存ルールの編集モードであるかどうかを取得します。</summary>
    public bool IsEditingAcl => EditingAclId.HasValue;

    /// <summary>ACL フォーム見出し文字列（ACL 追加 / ACL 編集）を取得します。</summary>
    public string AclFormTitle => IsEditingAcl ? "ACL 編集" : "ACL 追加";

    /// <summary>ACL フォーム送信ボタン文字列（ACL 追加 / ACL 更新）を取得します。</summary>
    public string AclSubmitButtonText => IsEditingAcl ? "ACL 更新" : "ACL 追加";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAclError))]
    private string _aclErrorMessage = string.Empty;

    /// <summary>SCR-030 ACL フォームの赤枠エラー表示有無を取得します。</summary>
    public bool HasAclError => !string.IsNullOrWhiteSpace(AclErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAclFeedback))]
    private string _aclFeedbackMessage = string.Empty;

    /// <summary>SCR-030 ACL フォームの成功通知表示有無を取得します。</summary>
    public bool HasAclFeedback => !string.IsNullOrWhiteSpace(AclFeedbackMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDeleteAcl), nameof(PendingDeleteAclPrompt))]
    private AclDisplayEntry? _pendingDeleteAcl;

    /// <summary>ACL 削除確認パネルを表示するかどうかを取得します。</summary>
    public bool HasPendingDeleteAcl => PendingDeleteAcl is not null;

    /// <summary>ACL 削除確認パネルへ表示する確認文言を取得します。</summary>
    public string PendingDeleteAclPrompt => PendingDeleteAcl is null
        ? string.Empty
        : $"仮想パス '{PendingDeleteAcl.VirtualPathPrefix}' の対象 '{PendingDeleteAcl.PrincipalLabel}' の ACL を削除しますか？";


    public AclMatrixViewModel AclMatrix { get; } = new();


    public ObservableCollection<string> AclEffectOptions { get; } = ["Allow", "Deny"];
    public ObservableCollection<DesktopMount> Mounts { get; } = [];
    public ObservableCollection<DesktopAclEntry> Acls { get; } = [];
    public ObservableCollection<AclDisplayEntry> AclDisplayEntries { get; } = [];
    public ObservableCollection<AclPrincipalOption> AclPrincipals { get; } = [];
    public ObservableCollection<string> MountVirtualPaths { get; } = ["/"];

    /// <summary>
    /// [OnSelectedAclPrincipalChanged] 選択されたACLプリンシパルに応じて種別とIDテキストを更新します。
    /// </summary>
    /// <param name="value">選択されたプリンシパル候補（未選択時は null）。</param>
    /// <remarks>
    /// 注意点：value が null の場合は何もしません。
    /// </remarks>
    partial void OnSelectedAclPrincipalChanged(AclPrincipalOption? value)
    {
        if (value is not null)
        {
            AclPrincipalType = value.PrincipalType;
            AclPrincipalIdText = value.PrincipalId.ToString("D");
        }
    }

    /// <summary>
    /// [OnSelectedMountPathChanged] 選択されたマウントパスをACLマトリクスへ反映します。
    /// </summary>
    /// <param name="value">選択された仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：空白または null の場合は反映しません。
    /// </remarks>
    partial void OnSelectedMountPathChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            AclMatrix.SelectedVirtualPath = value;
        }
    }


    /// <summary>
    /// [BuildMask4] 読み取り・書き込み・削除・一覧の各フラグから権限ビットマスクを組み立てます。
    /// </summary>
    /// <param name="r">読み取り権限フラグ（bit 0）。</param>
    /// <param name="w">書き込み・変更・作成系権限フラグ（bit 2, 4, 5）。</param>
    /// <param name="d">削除権限フラグ（bit 3）。</param>
    /// <param name="l">一覧表示権限フラグ（bit 1）。</param>
    /// <returns>合成された整数ビットマスク。</returns>
    /// <remarks>
    /// 注意点：w が true の場合はビット 4・16・32 を同時に設定します。
    /// </remarks>
    private static int BuildMask4(bool r, bool w, bool d, bool l)
    {
        int m = 0;
        if (r) m |= 1;
        if (l) m |= 2;
        if (w) m |= 4 | 16 | 32;
        if (d) m |= 8;
        return m;
    }

    /// <summary>
    /// [OnSelectedMountChanged] マウント選択変更時に詳細エディタおよび権限チェックボックスへ値を反映します。
    /// </summary>
    /// <param name="value">選択されたマウントエントリ（未選択時は null）。</param>
    /// <remarks>
    /// 注意点：value が null の場合は何もしません。ACLマトリクスの選択パスも同時に更新します。
    /// </remarks>
    partial void OnSelectedMountChanged(DesktopMount? value)
    {
        if (!_suppressVfsDetailMessageClear)
        {
            ClearVfsDetailMessages();
        }
        if (value is null) return;
        LoadVfsMountProviderState(value);
        VfsVirtualPath = value.VirtualPath;
        VfsIsReadOnly = value.IsReadOnly;
        VfsIsEnabled = value.IsEnabled;
        VfsOwnerUser = value.OwnerUserId is { } uid ? Users.FirstOrDefault(u => u.Id == uid) : null;
        VfsOwnerGroup = value.OwnerGroupId is { } gid ? Groups.FirstOrDefault(g => g.Id == gid) : null;
        PermOwnerRead = (value.OwnerPermissionsMask & 1) != 0;
        PermOwnerList = (value.OwnerPermissionsMask & 2) != 0;
        PermOwnerWrite = (value.OwnerPermissionsMask & 4) != 0;
        PermOwnerDelete = (value.OwnerPermissionsMask & 8) != 0;
        PermGroupRead = (value.GroupPermissionsMask & 1) != 0;
        PermGroupList = (value.GroupPermissionsMask & 2) != 0;
        PermGroupWrite = (value.GroupPermissionsMask & 4) != 0;
        PermGroupDelete = (value.GroupPermissionsMask & 8) != 0;
        PermOtherRead = (value.OtherPermissionsMask & 1) != 0;
        PermOtherList = (value.OtherPermissionsMask & 2) != 0;
        PermOtherWrite = (value.OtherPermissionsMask & 4) != 0;
        PermOtherDelete = (value.OtherPermissionsMask & 8) != 0;
        VfsQuotaKb = value.DiskQuotaKb;
        VfsDownloadKbps = value.DownloadSpeedLimitKbps;
        VfsUploadKbps = value.UploadSpeedLimitKbps;
        VfsEnforceReadOnCwdAndList = value.EnforceReadOnCwdAndList;
        AclMatrix.SelectedVirtualPath = value.VirtualPath;
    }

    /// <summary>
    /// [AppendVfsPhysicalPath] 追加入力された物理パスをセミコロン区切りで VfsPhysicalPathsText へ連結します。
    /// </summary>
    /// <remarks>
    /// 注意点：VfsAppendPhysicalPath が空白のみの場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public void AppendVfsPhysicalPath()
    {
        if (string.IsNullOrWhiteSpace(VfsAppendPhysicalPath)) return;
        PhysicalPathAppendResult res = PhysicalPathHelper.AppendPath(VfsPhysicalPathsText, VfsAppendPhysicalPath);
        VfsPhysicalPathsText = res.CombinedPaths;
        VfsAppendPhysicalPath = string.Empty;
        if (res.IsDuplicate)
        {
            OperationFeedback = "すでに追加済みのパスです。";
        }
    }

    /// <summary>
    /// [LoadMountsAsync] ユーザー・グループ・VFSマウント一覧を読み込み、選択マウントとACL一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：前回の選択マウントIDを可能な限り復元し、未該当時は先頭項目を選択します。
    /// </remarks>
    [RelayCommand]
    public Task LoadMountsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
        IReadOnlyList<DesktopMount> list = await _apiClient.GetMountsAsync(ct);
        IReadOnlyList<DesktopStorageProvider>? providers = null;
        try
        {
            providers = await _apiClient.GetStorageProvidersAsync(ct);
        }
        catch
        {
            providers = null;
        }
        ApplyStorageProviders(providers);

        Users.Clear();
        foreach (DesktopFtpUser u in users) Users.Add(u);
        Groups.Clear();
        foreach (DesktopFtpGroup g in groups) Groups.Add(g);

        Guid? prevId = SelectedMount?.Id;
        Mounts.Clear();
        foreach (DesktopMount item in list) Mounts.Add(item);
        _suppressVfsDetailMessageClear = true;
        try
        {
            SelectedMount = (prevId is not null ? Mounts.FirstOrDefault(m => m.Id == prevId) : null) ?? Mounts.FirstOrDefault();
        }
        finally
        {
            _suppressVfsDetailMessageClear = false;
        }
        await LoadAclsAsync(ct);
        OperationFeedback = $"Loaded {Mounts.Count} mount(s).";
    });

    /// <summary>
    /// [TestVfsMountAsync] 入力された物理パス文字列の接続・存在検証を管理APIへ問い合わせ、カード上部に結果を表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：結果は VfsDetailFeedbackMessage / VfsDetailErrorMessage と OperationFeedback へ反映されます。
    /// </remarks>
    [RelayCommand]
    public Task TestVfsMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearVfsDetailMessages();
        (string providerType, string config) = BuildVfsDetailProviderPayload();
        DesktopMountTestResult result = await _apiClient.TestMountConnectionDetailedAsync(
            config,
            ct,
            providerType,
            SelectedMount?.Id);
        if (result.Success)
        {
            string msg = string.IsNullOrWhiteSpace(result.Message) ? "接続テストに成功しました。" : result.Message;
            VfsDetailFeedbackMessage = msg;
            OperationFeedback = msg;
        }
        else
        {
            string errMsg = string.IsNullOrWhiteSpace(result.Message) ? "接続テストに失敗しました。" : result.Message;
            VfsDetailErrorMessage = FormatBulletLines([errMsg]);
            OperationFeedback = errMsg;
        }
    });

    /// <summary>
    /// [SaveSelectedMountAsync] 編集中のVFSマウント設定と権限マスクを管理APIへ保存し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedMount が null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task SaveSelectedMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedMount is null) return;
        ClearVfsDetailMessages();
        (string providerType, string config) = BuildVfsDetailProviderPayload();
        bool ok = await _apiClient.UpdateMountDetailedAsync(SelectedMount.Id, new DesktopMountUpsert(
            VfsVirtualPath.Trim(),
            config,
            VfsIsReadOnly,
            VfsIsEnabled,
            VfsOwnerUser?.Id,
            VfsOwnerGroup?.Id,
            BuildMask4(PermOwnerRead, PermOwnerWrite, PermOwnerDelete, PermOwnerList),
            BuildMask4(PermGroupRead, PermGroupWrite, PermGroupDelete, PermGroupList),
            BuildMask4(PermOtherRead, PermOtherWrite, PermOtherDelete, PermOtherList),
            VfsQuotaKb,
            VfsDownloadKbps,
            VfsUploadKbps,
            VfsEnforceReadOnCwdAndList,
            ProviderType: providerType), ct);

        if (ok)
        {
            await LoadMountsAsync(ct);
            VfsDetailFeedbackMessage = "仮想パス設定を保存しました。";
            OperationFeedback = "仮想パス設定を保存しました。";
        }
        else
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "仮想パス設定の保存に失敗しました。"];
            VfsDetailErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
        }
    });

    /// <summary>
    /// [DeleteSelectedMountAsync] 選択中のVFSマウント設定を削除し、成功時はマウント一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedMount が null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task DeleteSelectedMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedMount is null) return;
        ClearVfsDetailMessages();
        bool ok = await _apiClient.DeleteMountAsync(SelectedMount.Id, ct);
        if (ok)
        {
            SelectedMount = null;
            await LoadMountsAsync(ct);
            VfsDetailFeedbackMessage = "仮想パスを削除しました。";
            OperationFeedback = "仮想パスを削除しました。";
        }
        else
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "仮想パスの削除に失敗しました。"];
            VfsDetailErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
        }
    });

    /// <summary>
    /// [OpenMountWizard] 新規マウント作成ウィザードの入力値を初期化してモーダルを開きます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void OpenMountWizard()
    {
        MountWizardStep = 1;
        ResetMountWizardS3Fields();
        MountWizardPhysicalPaths = string.Empty;
        MountWizardVirtualPath = "/document";
        MountWizardOwnerUser = null;
        MountWizardOwnerGroup = null;
        IsMountWizardOpen = true;
    }

    /// <summary>
    /// [CloseMountWizard] 新規マウント作成ウィザードモーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void CloseMountWizard() => IsMountWizardOpen = false;

    /// <summary>
    /// [MountWizardPrev] マウント作成ウィザードのステップを1つ戻します。
    /// </summary>
    /// <remarks>
    /// 注意点：MountWizardStep が 1 以下の場合は変更しません。
    /// </remarks>
    [RelayCommand]
    public void MountWizardPrev()
    {
        if (MountWizardStep > 1) MountWizardStep--;
    }

    /// <summary>
    /// [MountWizardNext] 物理パス・仮想パスの入力を検証し、マウント作成ウィザードの Step 2 へ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：物理パスまたは仮想パスが未入力の場合は遷移しません。
    /// </remarks>
    [RelayCommand]
    public void MountWizardNext()
    {
        if (string.IsNullOrWhiteSpace(MountWizardVirtualPath))
        {
            OperationFeedback = "仮想パスを入力してください。";
            return;
        }
        if (IsMountWizardProviderS3)
        {
            if (string.IsNullOrWhiteSpace(MountWizardS3Bucket))
            {
                OperationFeedback = "S3 バケット名 (Bucket) を入力してください。";
                return;
            }
        }
        else if (string.IsNullOrWhiteSpace(MountWizardPhysicalPaths))
        {
            OperationFeedback = "物理パスと仮想パスを入力してください。";
            return;
        }
        MountWizardStep = 2;
    }

    /// <summary>
    /// [MountWizardFinishAsync] マウント作成ウィザードの入力内容で新規VFSマウントを登録し、一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：作成成功時はモーダルを閉じて作成したマウントを選択状態にします。
    /// </remarks>
    [RelayCommand]
    public Task MountWizardFinishAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        (string providerType, string config) = BuildMountWizardProviderPayload();
        DesktopMount? created = await _apiClient.CreateMountDetailedAsync(new DesktopMountUpsert(
            MountWizardVirtualPath.Trim(),
            config,
            false,
            true,
            MountWizardOwnerUser?.Id,
            MountWizardOwnerGroup?.Id,
            BuildMask4(MwizOwnerRead, MwizOwnerWrite, MwizOwnerDelete, MwizOwnerList),
            BuildMask4(MwizGroupRead, MwizGroupWrite, MwizGroupDelete, MwizGroupList),
            BuildMask4(MwizOtherRead, MwizOtherWrite, MwizOtherDelete, MwizOtherList),
            0,
            0,
            0,
            false,
            ProviderType: providerType), ct);

        if (created is null)
        {
            OperationFeedback = "仮想パスの作成に失敗しました。";
            return;
        }

        IsMountWizardOpen = false;
        await LoadMountsAsync(ct);
        SelectedMount = Mounts.FirstOrDefault(m => m.Id == created.Id);
        OperationFeedback = $"仮想パス {created.VirtualPath} を作成しました。";
    });

    /// <summary>
    /// [CreateMountAsync] 簡易フォームの入力値を使用してVFSマウントを作成し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task CreateMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.CreateMountAsync(NewMountVirtualPath, NewMountRootPath, NewMountReadOnly, ct);
        OperationFeedback = ok ? "Mount created." : "Failed to create mount.";
        if (ok) await LoadMountsAsync(ct);
    });

    /// <summary>
    /// [LoadAclsAsync] ACL一覧と関連するユーザー・グループ・マウント情報を読み込み、表示用コレクションを構築します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：プリンシパル名解決できないエントリはGUID表記で表示されます。
    /// </remarks>
    [RelayCommand]
    public Task LoadAclsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IReadOnlyList<DesktopAclEntry> list = await _apiClient.GetAclsAsync(ct);
        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
        IReadOnlyList<DesktopMount> mounts = await _apiClient.GetMountsAsync(ct);

        Guid? prevSelectedId = SelectedAclPrincipal?.PrincipalId;
        var nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AclPrincipals.Clear();
        foreach (DesktopFtpUser u in users)
        {
            nameMap[$"User:{u.Id:D}"] = $"[ユーザー] {u.Username}";
            AclPrincipals.Add(new AclPrincipalOption("User", u.Id, $"[ユーザー] {u.Username}"));
        }

        foreach (DesktopFtpGroup g in groups)
        {
            nameMap[$"Group:{g.Id:D}"] = $"[グループ] {g.Name}";
            AclPrincipals.Add(new AclPrincipalOption("Group", g.Id, $"[グループ] {g.Name}"));
        }

        if (prevSelectedId is { } prevId)
        {
            SelectedAclPrincipal = AclPrincipals.FirstOrDefault(p => p.PrincipalId == prevId);
        }

        MountVirtualPaths.Clear();
        MountVirtualPaths.Add("/");
        foreach (DesktopMount m in mounts)
        {
            if (!MountVirtualPaths.Contains(m.VirtualPath))
            {
                MountVirtualPaths.Add(m.VirtualPath);
            }
        }

        Acls.Clear();
        AclDisplayEntries.Clear();
        foreach (DesktopAclEntry item in list)
        {
            Acls.Add(item);
            string normType = string.Equals(item.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase)
                ? "Group"
                : "User";
            string key = $"{normType}:{item.PrincipalId:D}";
            string typeLabel = normType == "Group" ? "グループ" : "ユーザー";
            string label = nameMap.TryGetValue(key, out string? resolved)
                ? resolved
                : $"[{typeLabel}] {item.PrincipalId:D}";
            AclDisplayEntries.Add(new AclDisplayEntry(
                item.Id,
                item.VirtualPathPrefix,
                normType,
                item.PrincipalId,
                label,
                item.Effect,
                item.PermissionsMask));
        }

        OperationFeedback = $"ACL 設定を {Acls.Count} 件読み込みました。";
    });

    /// <summary>
    /// [StartEditAcl] 登録済み ACL 一覧の「編集」操作から対象ルールを ACL フォームへ読み込みます。
    /// </summary>
    /// <param name="entry">編集対象の ACL 表示エントリ。</param>
    [RelayCommand]
    public void StartEditAcl(AclDisplayEntry? entry)
    {
        if (entry is null) return;
        ClearAclMessages();
        PendingDeleteAcl = null;
        EditingAclId = entry.Id;
        AclMatrix.SelectedVirtualPath = entry.VirtualPathPrefix;

        AclPrincipalOption? matched = AclPrincipals.FirstOrDefault(p =>
            string.Equals(p.PrincipalType, entry.PrincipalType, StringComparison.OrdinalIgnoreCase)
            && p.PrincipalId == entry.PrincipalId);
        if (matched is null)
        {
            matched = new AclPrincipalOption(entry.PrincipalType, entry.PrincipalId, entry.PrincipalLabel);
            AclPrincipals.Add(matched);
        }

        SelectedAclPrincipal = matched;
        AclPrincipalType = entry.PrincipalType;
        AclPrincipalIdText = entry.PrincipalId.ToString("D");
        AclEffect = string.Equals(entry.Effect, "Deny", StringComparison.OrdinalIgnoreCase) ? "Deny" : "Allow";
        AclMatrix.LoadFromMask(entry.PermissionsMask);
    }

    /// <summary>
    /// [CancelEditAcl] ACL 編集モードを終了して「ACL 追加」モードへ戻します。
    /// </summary>
    [RelayCommand]
    public void CancelEditAcl()
    {
        EditingAclId = null;
        AclEffect = "Allow";
        AclMatrix.SelectedVirtualPath = SelectedMount?.VirtualPath ?? "/";
        AclMatrix.LoadFromMask(3);
        AclErrorMessage = string.Empty;
    }

    /// <summary>
    /// [SaveAclAsync] 指定された対象ユーザー・グループとACLマトリクスの権限設定を新規追加または更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveAclAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearAclMessages();
        PendingDeleteAcl = null;

        if (SelectedAclPrincipal is not null)
        {
            AclPrincipalType = SelectedAclPrincipal.PrincipalType;
            AclPrincipalIdText = SelectedAclPrincipal.PrincipalId.ToString("D");
        }

        var errors = new List<string>();
        string vpath = (AclMatrix.SelectedVirtualPath ?? string.Empty).Trim();
        if (!IsValidClientVirtualPath(vpath))
        {
            errors.Add("対象仮想パスは \"/\" から始まる有効なパスを指定してください。");
        }

        if (!Guid.TryParse(AclPrincipalIdText, out Guid pid) || pid == Guid.Empty)
        {
            errors.Add("対象ユーザー・グループを選択してください。");
        }

        if (errors.Count > 0)
        {
            AclErrorMessage = FormatBulletLines(errors);
            OperationFeedback = errors[0];
            return;
        }

        bool isEdit = EditingAclId.HasValue;
        bool ok = isEdit
            ? await _apiClient.UpdateAclAsync(
                EditingAclId!.Value,
                vpath,
                AclPrincipalType,
                pid,
                AclEffect,
                AclMatrix.BuildPermissionsMask(),
                ct)
            : await _apiClient.CreateAclAsync(
                vpath,
                AclPrincipalType,
                pid,
                AclEffect,
                AclMatrix.BuildPermissionsMask(),
                ct);

        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ACL 設定の保存に失敗しました。"];
            AclErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        if (isEdit)
        {
            CancelEditAcl();
        }

        await LoadAclsAsync(ct);
        string feedback = isEdit ? "ACL ルールを更新しました。" : "ACL ルールを追加しました。";
        AclFeedbackMessage = feedback;
        OperationFeedback = feedback;
    });

    /// <summary>
    /// [RequestDeleteAcl] 指定された ACL エントリの削除確認パネルを表示します。
    /// </summary>
    /// <param name="entry">削除対象の ACL 表示エントリ。</param>
    [RelayCommand]
    public void RequestDeleteAcl(AclDisplayEntry? entry)
    {
        if (entry is null) return;
        ClearAclMessages();
        PendingDeleteAcl = entry;
    }

    /// <summary>
    /// [CancelDeleteAcl] ACL 削除確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteAcl() => PendingDeleteAcl = null;

    /// <summary>
    /// [ConfirmDeleteAclAsync] 確認済みの ACL エントリを削除し、一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteAclAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (PendingDeleteAcl is null) return;
        Guid targetId = PendingDeleteAcl.Id;
        ClearAclMessages();

        bool ok = await _apiClient.DeleteAclAsync(targetId, ct);
        PendingDeleteAcl = null;
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ACL ルールの削除に失敗しました。"];
            AclErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        if (EditingAclId == targetId)
        {
            CancelEditAcl();
        }

        await LoadAclsAsync(ct);
        const string feedback = "ACL ルールを削除しました。";
        AclFeedbackMessage = feedback;
        OperationFeedback = feedback;
    });

    private void ClearVfsDetailMessages()
    {
        VfsDetailErrorMessage = string.Empty;
        VfsDetailFeedbackMessage = string.Empty;
    }

    private void ClearAclMessages()
    {
        AclErrorMessage = string.Empty;
        AclFeedbackMessage = string.Empty;
    }


    private static bool IsValidClientVirtualPath(string pathText)
    {
        if (string.IsNullOrWhiteSpace(pathText)) return false;
        string trimmed = pathText.Trim();
        if (!trimmed.StartsWith('/') || trimmed.Contains('\\', StringComparison.Ordinal)) return false;
        foreach (char c in trimmed)
        {
            if (c <= 0x1F || c == 0x7F) return false;
        }
        return !trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(s => s is "." or "..");
    }

}
