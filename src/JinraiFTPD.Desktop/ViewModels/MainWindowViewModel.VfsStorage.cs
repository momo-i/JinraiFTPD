// ============================================================================
// ファイル名 : MainWindowViewModel.VfsStorage.cs
// 機能概要   : Desktop VFS & マウント管理画面（SCR-030）のストレージプロバイダ切替・S3 マウント設定構築・シークレットマスク制御
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Collections.ObjectModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [S3ForcePathStyleChoice] S3 マウント設定 UI における <c>ForcePathStyle</c> 選択肢を表すレコードです。
/// </summary>
/// <param name="Value">API 送信用の内部値（空文字列・<c>true</c>・<c>false</c>）。</param>
/// <param name="Label">コンボボックス表示用の日本語ラベル。</param>
public sealed record S3ForcePathStyleChoice(string Value, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

public sealed partial class MainWindowViewModel
{
    private const string MaskedMountSecretPlaceholder = "********";

    private static readonly JsonSerializerOptions S3MountJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>サーバーから取得した利用可能ストレージプロバイダ概要一覧を取得します。</summary>
    public ObservableCollection<DesktopStorageProvider> AvailableStorageProviders { get; } =
    [
        new("Local", "ローカルディスク", "サーバー上のローカルまたはマウント済みディレクトリ", true),
    ];

    /// <summary>詳細フォームで選択可能なストレージプロバイダ種別一覧を取得します。</summary>
    public ObservableCollection<string> VfsProviderTypeOptions { get; } = ["Local"];

    /// <summary>新規追加ウィザードで選択可能なストレージプロバイダ種別一覧を取得します。</summary>
    public ObservableCollection<string> MountWizardProviderTypeOptions { get; } = ["Local"];

    /// <summary>S3 マウント用 ForcePathStyle 選択肢一覧を取得します。</summary>
    public IReadOnlyList<S3ForcePathStyleChoice> S3ForcePathStyleOptions { get; } =
    [
        new("", "モジュール既定値を使用"),
        new("true", "Path-Style を強制 (MinIO / 互換向け)"),
        new("false", "Virtual-Hosted-Style"),
    ];

    // 詳細ペイン プロバイダ種別 & S3 入力フィールド
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVfsProviderLocal))]
    [NotifyPropertyChangedFor(nameof(IsVfsProviderS3))]
    [NotifyPropertyChangedFor(nameof(ShowVfsS3DisabledWarning))]
    private string _vfsProviderType = "Local";

    [ObservableProperty] private string _vfsS3Bucket = string.Empty;
    [ObservableProperty] private string _vfsS3Prefix = string.Empty;
    [ObservableProperty] private string _vfsS3Endpoint = string.Empty;
    [ObservableProperty] private string _vfsS3Region = string.Empty;
    [ObservableProperty] private string _vfsS3AccessKeyId = string.Empty;
    [ObservableProperty] private string _vfsS3SecretAccessKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTypeVfsS3Secret))]
    private bool _hasVfsS3ExistingSecret;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTypeVfsS3Secret))]
    private bool _clearVfsS3SecretAccessKey;

    [ObservableProperty] private S3ForcePathStyleChoice? _vfsS3ForcePathStyleChoice;

    // マウント追加ウィザード プロバイダ種別 & S3 入力フィールド
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMountWizardProviderLocal))]
    [NotifyPropertyChangedFor(nameof(IsMountWizardProviderS3))]
    [NotifyPropertyChangedFor(nameof(ShowMountWizardS3Hint))]
    private string _mountWizardProviderType = "Local";

    [ObservableProperty] private string _mountWizardS3Bucket = string.Empty;
    [ObservableProperty] private string _mountWizardS3Prefix = string.Empty;
    [ObservableProperty] private string _mountWizardS3Endpoint = string.Empty;
    [ObservableProperty] private string _mountWizardS3Region = string.Empty;
    [ObservableProperty] private string _mountWizardS3AccessKeyId = string.Empty;
    [ObservableProperty] private string _mountWizardS3SecretAccessKey = string.Empty;
    [ObservableProperty] private S3ForcePathStyleChoice? _mountWizardS3ForcePathStyleChoice;

    /// <summary>詳細フォームで Local プロバイダが選択されているかどうか。</summary>
    public bool IsVfsProviderLocal => !IsVfsProviderS3;

    /// <summary>詳細フォームで S3 プロバイダが選択されているかどうか。</summary>
    public bool IsVfsProviderS3 => string.Equals(VfsProviderType?.Trim(), "S3", StringComparison.OrdinalIgnoreCase);

    /// <summary>S3 マウント選択中だがサーバー側で S3 モジュールが無効化されている場合に警告を表示するかどうか。</summary>
    public bool ShowVfsS3DisabledWarning => IsVfsProviderS3 && !IsStorageProviderAvailable("S3");

    /// <summary>詳細フォームの S3 シークレット欄へ入力可能かどうか。</summary>
    public bool CanTypeVfsS3Secret => !ClearVfsS3SecretAccessKey;

    /// <summary>新規ウィザードで Local プロバイダが選択されているかどうか。</summary>
    public bool IsMountWizardProviderLocal => !IsMountWizardProviderS3;

    /// <summary>新規ウィザードで S3 プロバイダが選択されているかどうか。</summary>
    public bool IsMountWizardProviderS3 => string.Equals(MountWizardProviderType?.Trim(), "S3", StringComparison.OrdinalIgnoreCase);

    /// <summary>新規ウィザードで S3 未登録時の補足案内を表示するかどうか。</summary>
    public bool ShowMountWizardS3Hint => !IsStorageProviderAvailable("S3");

    partial void OnClearVfsS3SecretAccessKeyChanged(bool value)
    {
        if (value)
        {
            VfsS3SecretAccessKey = string.Empty;
        }
    }

    private bool IsStorageProviderAvailable(string providerType) =>
        AvailableStorageProviders.Any(p => string.Equals(p.ProviderType, providerType, StringComparison.OrdinalIgnoreCase));

    private void ApplyStorageProviders(IReadOnlyList<DesktopStorageProvider>? providers)
    {
        IReadOnlyList<DesktopStorageProvider> effective = providers is { Count: > 0 }
            ? providers
            : [new("Local", "ローカルディスク", "サーバー上のローカルまたはマウント済みディレクトリ", true)];

        AvailableStorageProviders.Clear();
        MountWizardProviderTypeOptions.Clear();
        foreach (DesktopStorageProvider p in effective)
        {
            AvailableStorageProviders.Add(p);
            MountWizardProviderTypeOptions.Add(p.ProviderType);
        }

        SyncVfsDetailProviderOptions(VfsProviderType);
        if (!MountWizardProviderTypeOptions.Contains(MountWizardProviderType, StringComparer.OrdinalIgnoreCase))
        {
            MountWizardProviderType = MountWizardProviderTypeOptions.FirstOrDefault() ?? "Local";
        }

        OnPropertyChanged(nameof(ShowVfsS3DisabledWarning));
        OnPropertyChanged(nameof(ShowMountWizardS3Hint));
    }

    private void SyncVfsDetailProviderOptions(string? activeProviderType)
    {
        VfsProviderTypeOptions.Clear();
        foreach (DesktopStorageProvider p in AvailableStorageProviders)
        {
            VfsProviderTypeOptions.Add(p.ProviderType);
        }

        string active = string.IsNullOrWhiteSpace(activeProviderType) ? "Local" : activeProviderType.Trim();
        if (!VfsProviderTypeOptions.Contains(active, StringComparer.OrdinalIgnoreCase))
        {
            VfsProviderTypeOptions.Add(active);
        }
    }

    private void LoadVfsMountProviderState(DesktopMount value)
    {
        string pType = string.IsNullOrWhiteSpace(value.ProviderType) ? "Local" : value.ProviderType.Trim();
        SyncVfsDetailProviderOptions(pType);
        VfsProviderType = pType;

        if (string.Equals(pType, "S3", StringComparison.OrdinalIgnoreCase))
        {
            VfsPhysicalPathsText = string.Empty;
            ParsedS3Fields s3 = ParseS3ConfigJson(value.RootPathOrConfig);
            VfsS3Bucket = s3.Bucket;
            VfsS3Prefix = s3.Prefix;
            VfsS3Endpoint = s3.Endpoint;
            VfsS3Region = s3.Region;
            VfsS3AccessKeyId = s3.AccessKeyId;
            HasVfsS3ExistingSecret = string.Equals(s3.SecretAccessKey, MaskedMountSecretPlaceholder, StringComparison.Ordinal);
            VfsS3SecretAccessKey = string.Empty;
            ClearVfsS3SecretAccessKey = false;
            VfsS3ForcePathStyleChoice = ResolveForcePathChoice(s3.ForcePathStyle);
        }
        else
        {
            VfsPhysicalPathsText = !string.IsNullOrEmpty(value.RootPathOrConfig)
                ? value.RootPathOrConfig
                : string.Join(';', value.PhysicalPaths ?? []);
            ResetVfsDetailS3Fields();
        }
    }

    private void ResetVfsDetailS3Fields()
    {
        VfsS3Bucket = string.Empty;
        VfsS3Prefix = string.Empty;
        VfsS3Endpoint = string.Empty;
        VfsS3Region = string.Empty;
        VfsS3AccessKeyId = string.Empty;
        VfsS3SecretAccessKey = string.Empty;
        HasVfsS3ExistingSecret = false;
        ClearVfsS3SecretAccessKey = false;
        VfsS3ForcePathStyleChoice = S3ForcePathStyleOptions[0];
    }

    private void ResetMountWizardS3Fields()
    {
        MountWizardProviderType = "Local";
        MountWizardS3Bucket = string.Empty;
        MountWizardS3Prefix = string.Empty;
        MountWizardS3Endpoint = string.Empty;
        MountWizardS3Region = string.Empty;
        MountWizardS3AccessKeyId = string.Empty;
        MountWizardS3SecretAccessKey = string.Empty;
        MountWizardS3ForcePathStyleChoice = S3ForcePathStyleOptions[0];
    }

    private (string ProviderType, string RootPathOrConfig) BuildVfsDetailProviderPayload()
    {
        if (!IsVfsProviderS3)
        {
            string pType = string.IsNullOrWhiteSpace(VfsProviderType) ? "Local" : VfsProviderType.Trim();
            return (pType, VfsPhysicalPathsText.Trim());
        }

        string json = BuildS3MountConfigJson(
            bucket: VfsS3Bucket,
            prefix: VfsS3Prefix,
            endpoint: VfsS3Endpoint,
            region: VfsS3Region,
            accessKeyId: VfsS3AccessKeyId,
            secretInput: VfsS3SecretAccessKey,
            hasExistingSecret: HasVfsS3ExistingSecret,
            clearSecret: ClearVfsS3SecretAccessKey,
            forcePathStyleChoice: VfsS3ForcePathStyleChoice);
        return ("S3", json);
    }

    private (string ProviderType, string RootPathOrConfig) BuildMountWizardProviderPayload()
    {
        if (!IsMountWizardProviderS3)
        {
            string pType = string.IsNullOrWhiteSpace(MountWizardProviderType) ? "Local" : MountWizardProviderType.Trim();
            return (pType, MountWizardPhysicalPaths.Trim());
        }

        string json = BuildS3MountConfigJson(
            bucket: MountWizardS3Bucket,
            prefix: MountWizardS3Prefix,
            endpoint: MountWizardS3Endpoint,
            region: MountWizardS3Region,
            accessKeyId: MountWizardS3AccessKeyId,
            secretInput: MountWizardS3SecretAccessKey,
            hasExistingSecret: false,
            clearSecret: false,
            forcePathStyleChoice: MountWizardS3ForcePathStyleChoice);
        return ("S3", json);
    }

    private S3ForcePathStyleChoice ResolveForcePathChoice(string rawValue) =>
        S3ForcePathStyleOptions.FirstOrDefault(c => string.Equals(c.Value, rawValue, StringComparison.OrdinalIgnoreCase))
        ?? S3ForcePathStyleOptions[0];

    private static string BuildS3MountConfigJson(
        string? bucket,
        string? prefix,
        string? endpoint,
        string? region,
        string? accessKeyId,
        string? secretInput,
        bool hasExistingSecret,
        bool clearSecret,
        S3ForcePathStyleChoice? forcePathStyleChoice)
    {
        string resolvedSecret;
        if (clearSecret)
        {
            resolvedSecret = string.Empty;
        }
        else if (!string.IsNullOrEmpty(secretInput))
        {
            resolvedSecret = secretInput;
        }
        else if (hasExistingSecret)
        {
            resolvedSecret = MaskedMountSecretPlaceholder;
        }
        else
        {
            resolvedSecret = string.Empty;
        }

        bool? forcePathStyle = forcePathStyleChoice?.Value switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };

        var payload = new
        {
            Bucket = (bucket ?? string.Empty).Trim(),
            Prefix = (prefix ?? string.Empty).Trim(),
            Endpoint = (endpoint ?? string.Empty).Trim(),
            Region = (region ?? string.Empty).Trim(),
            AccessKeyId = (accessKeyId ?? string.Empty).Trim(),
            SecretAccessKey = resolvedSecret,
            ForcePathStyle = forcePathStyle,
        };

        return JsonSerializer.Serialize(payload, S3MountJsonOptions);
    }

    private static ParsedS3Fields ParseS3ConfigJson(string? rawJson)
    {
        var result = new ParsedS3Fields();
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return result;
        }

        try
        {
            JsonNode? node = JsonNode.Parse(rawJson);
            if (node is not JsonObject obj)
            {
                return result;
            }

            string ReadStr(string key)
            {
                foreach (KeyValuePair<string, JsonNode?> kv in obj)
                {
                    if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value is not null)
                    {
                        return kv.Value.ToString();
                    }
                }

                return string.Empty;
            }

            result.Bucket = ReadStr("Bucket");
            result.Prefix = ReadStr("Prefix");
            result.Endpoint = ReadStr("Endpoint");
            result.Region = ReadStr("Region");
            result.AccessKeyId = ReadStr("AccessKeyId");
            result.SecretAccessKey = ReadStr("SecretAccessKey");

            string fpsRaw = ReadStr("ForcePathStyle");
            if (string.Equals(fpsRaw, "true", StringComparison.OrdinalIgnoreCase))
            {
                result.ForcePathStyle = "true";
            }
            else if (string.Equals(fpsRaw, "false", StringComparison.OrdinalIgnoreCase))
            {
                result.ForcePathStyle = "false";
            }
        }
        catch (JsonException)
        {
            // Keep defaults if config JSON cannot be parsed
        }

        return result;
    }

    private sealed class ParsedS3Fields
    {
        public string Bucket { get; set; } = string.Empty;
        public string Prefix { get; set; } = string.Empty;
        public string Endpoint { get; set; } = string.Empty;
        public string Region { get; set; } = string.Empty;
        public string AccessKeyId { get; set; } = string.Empty;
        public string SecretAccessKey { get; set; } = string.Empty;
        public string ForcePathStyle { get; set; } = string.Empty;
    }
}

