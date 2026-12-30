// ============================================================================
// ファイル名 : ManagementApiSmbDtos.cs
// 機能概要   : SMB/UNC ネットワーク共有管理 API 通信で使用するデスクトップ用 DTO 定義
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// 登録済み SMB/UNC ネットワーク共有定義と現在の接続状態を表すデスクトップ用 DTO レコードです。
/// </summary>
public sealed record DesktopSmbShare(
    Guid Id,
    string DisplayName,
    string UncPath,
    string? Username,
    bool HasPassword,
    bool Enabled,
    bool AutoConnectOnStartup,
    bool IsConnected,
    DateTimeOffset? LastConnectedAt,
    string? LastError,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    bool IsPlatformSupported = true,
    Guid? CredentialProfileId = null,
    string? CredentialProfileName = null,
    string? VirtualDriveLetter = null);

/// <summary>
/// SMB/UNC ネットワーク共有の新規登録・更新リクエスト用 DTO レコードです。
/// </summary>
public sealed record DesktopSmbShareUpsertRequest(
    string DisplayName,
    string UncPath,
    string? Username = null,
    string? Password = null,
    bool ClearPassword = false,
    bool Enabled = true,
    bool AutoConnectOnStartup = true,
    bool ConnectNow = false,
    Guid? CredentialProfileId = null,
    string? VirtualDriveLetter = null);

/// <summary>
/// SMB/UNC ネットワーク共有の保存前接続テストリクエスト用 DTO レコードです。
/// </summary>
public sealed record DesktopSmbShareTestRequest(
    string UncPath,
    string? Username = null,
    string? Password = null,
    Guid? ExistingShareId = null,
    Guid? CredentialProfileId = null);

/// <summary>
/// SMB/UNC ネットワーク共有の接続・切断・テスト結果応答用 DTO レコードです。
/// </summary>
public sealed record DesktopSmbShareActionResponse(
    bool Succeeded,
    string Message,
    int? Win32ErrorCode = null,
    DesktopSmbShare? Share = null);

/// <summary>
/// SMB/CIFS 共通資格情報プロファイルを表すデスクトップ用 DTO レコードです。
/// </summary>
public sealed record DesktopSmbCredentialProfile(
    Guid Id,
    string Name,
    string Username,
    bool HasPassword,
    string? Memo,
    int ReferencedShareCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// SMB/CIFS 共通資格情報プロファイルの新規登録・更新リクエスト用 DTO レコードです。
/// </summary>
public sealed record DesktopSmbCredentialProfileUpsertRequest(
    string Name,
    string Username,
    string? Password = null,
    bool ClearPassword = false,
    string? Memo = null);

