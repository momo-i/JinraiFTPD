// ============================================================================
// ファイル名 : ApiValidators.cs
// 機能概要   : 管理 API リクエストモデルに対する FluentValidation バリデーションルール定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using FluentValidation;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Storage;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;

namespace JinraiFTPD.Management.Api.Validation;

/// <summary>
/// [BootstrapRequestValidator] 初期ブートストラップリクエスト（BootstrapRequest）の入力検証を行うバリデーターです。
/// </summary>
public sealed class BootstrapRequestValidator : AbstractValidator<BootstrapRequest>
{
    /// <summary>
    /// [BootstrapRequestValidator] ブートストラップトークン、管理者ユーザー名、パスワード強度の検証ルールを構成します。
    /// </summary>
    /// <remarks>
    /// 注意点：パスワードは 12 文字以上かつ 3 種類以上の文字種が必須です。
    /// </remarks>
    public BootstrapRequestValidator()
    {
        RuleFor(x => x.BootstrapToken)
            .NotEmpty()
            .Must(v => !InputSanitizer.ContainsControlCharacters(v));

        RuleFor(x => x.Username)
            .Must(v => !string.IsNullOrWhiteSpace(v))
            .Must(v => !InputSanitizer.ContainsControlCharacters(v))
            .Must(v => InputSanitizer.TrimText(v).Length is >= 3 and <= 128)
            .Matches(@"^[a-zA-Z0-9._@-]+$");

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(12)
            .MaximumLength(128)
            .Must(HasThreeCharacterClasses)
            .WithMessage("Initial admin password must be at least 12 characters with 3 character classes.");
    }

    /// <summary>
    /// [HasThreeCharacterClasses] パスワードに英大文字・英小文字・数字・記号のうち 3 種類以上が含まれているかを判定します。
    /// </summary>
    /// <param name="password">検証対象のパスワード文字列（null 可）。</param>
    /// <returns>3 種類以上の文字種を含む場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：password が null または空文字列の場合は false を返します。
    /// </remarks>
    public static bool HasThreeCharacterClasses(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        int classes = 0;
        if (password.Any(char.IsUpper)) classes++;
        if (password.Any(char.IsLower)) classes++;
        if (password.Any(char.IsDigit)) classes++;
        if (password.Any(c => !char.IsLetterOrDigit(c))) classes++;
        return classes >= 3;
    }
}

/// <summary>
/// [FtpUserUpsertValidator] FTP ユーザー作成・更新リクエスト（FtpUserUpsertRequest）の入力検証を行うバリデーターです。
/// </summary>
public sealed class FtpUserUpsertValidator : AbstractValidator<FtpUserUpsertRequest>
{
    /// <summary>
    /// [FtpUserUpsertValidator] ユーザー名、パスワード、ホーム仮想パス、同時接続数・帯域上限・ユーザーレベルの検証ルールを構成します。
    /// </summary>
    /// <remarks>
    /// 注意点：パスワードは空でない場合のみ文字数チェック（8〜128 文字）を適用します。
    /// </remarks>
    public FtpUserUpsertValidator()
    {
        RuleFor(x => x.Username)
            .Must(v => !string.IsNullOrWhiteSpace(v))
            .WithMessage("ユーザー名は必須です。")
            .Must(v => !InputSanitizer.ContainsControlCharacters(v))
            .WithMessage("ユーザー名に制御文字は使用できません。")
            .Must(v => InputSanitizer.TrimText(v).Length is >= 1 and <= 128)
            .WithMessage("ユーザー名は 1〜128 文字で入力してください。")
            .Matches(@"^[a-zA-Z0-9._-]+$")
            .WithMessage("ユーザー名は半角英数字および記号 (._-) のみ使用できます。");

        RuleFor(x => x.Password)
            .MinimumLength(8)
            .WithMessage("パスワードは 8 文字以上で入力してください。")
            .MaximumLength(128)
            .WithMessage("パスワードは 128 文字以下で入力してください。")
            .When(x => !string.IsNullOrEmpty(x.Password));

        RuleFor(x => x.HomeVirtualPath)
            .Must(InputSanitizer.IsValidVirtualPath)
            .WithMessage("ホーム仮想パスは '/' で始まる有効な POSIX 仮想パスを指定してください。");

        RuleFor(x => x.MaxConcurrentSessions).InclusiveBetween(0, 100_000);
        RuleFor(x => x.MaxConcurrentTransfers).InclusiveBetween(0, 100_000);
        RuleFor(x => x.BandwidthLimitBps).GreaterThanOrEqualTo(0);
        RuleFor(x => x.UploadSpeedLimitKbps).GreaterThanOrEqualTo(0);
        RuleFor(x => x.DownloadSpeedLimitKbps).GreaterThanOrEqualTo(0);
        RuleFor(x => x.UserLevel)
            .Must(v => string.IsNullOrWhiteSpace(v) || v.Trim() is "Root" or "Super" or "Normal" or "Guest")
            .WithMessage("ユーザーレベルは Root / Super / Normal / Guest のいずれかを指定してください。");

        RuleFor(x => x.MaxConcurrentConnections)
            .Must(v => !v.HasValue || v.Value is >= 0 and <= 10_000)
            .WithMessage("同時接続上限は 0(無制限)〜10000 の範囲で指定してください。");

        RuleFor(x => x.IpAccessRules).Custom((rules, context) =>
        {
            IpCidrRuleValidationResult res = IpCidrRuleEvaluator.ValidateRules(rules, "ユーザー");
            if (!res.IsValid)
            {
                foreach (string error in res.Errors)
                {
                    context.AddFailure(nameof(FtpUserUpsertRequest.IpAccessRules), error);
                }
            }
        });

        RuleFor(x => x.AccessSchedule).Custom((schedule, context) =>
        {
            AccessScheduleValidationResult res = AccessScheduleEvaluator.ValidateSchedule(schedule);
            if (!res.IsValid)
            {
                foreach (string error in res.Errors)
                {
                    context.AddFailure(nameof(FtpUserUpsertRequest.AccessSchedule), error);
                }
            }
        });
    }
}

/// <summary>
/// [FtpGroupUpsertValidator] FTP グループ作成・更新リクエスト（FtpGroupUpsertRequest）の入力検証を行うバリデーターです。
/// </summary>
public sealed class FtpGroupUpsertValidator : AbstractValidator<FtpGroupUpsertRequest>
{
    /// <summary>
    /// [FtpGroupUpsertValidator] グループ名・説明・同時接続上限・IP CIDR ルール・接続許可時間帯の検証ルールを構成します。
    /// </summary>
    public FtpGroupUpsertValidator()
    {
        RuleFor(x => x.Name)
            .Must(v => !string.IsNullOrWhiteSpace(v))
            .WithMessage("グループ名を入力してください。")
            .Must(v => !InputSanitizer.ContainsControlCharacters(v))
            .WithMessage("グループ名に使用できない制御文字が含まれています。")
            .Must(v => InputSanitizer.TrimText(v).Length <= 128)
            .WithMessage("グループ名は 128 文字以内で入力してください。");

        RuleFor(x => x.Description)
            .Must(v => string.IsNullOrWhiteSpace(v) || !InputSanitizer.ContainsControlCharacters(v))
            .WithMessage("説明に使用できない制御文字が含まれています。")
            .Must(v => string.IsNullOrWhiteSpace(v) || v.Trim().Length <= 512)
            .WithMessage("説明は 512 文字以内で入力してください。");

        RuleFor(x => x.MaxConcurrentConnections)
            .Must(v => !v.HasValue || v.Value is >= 0 and <= 10_000)
            .WithMessage("グループの同時接続上限は 0(無制限)〜10000 の範囲で指定してください。");

        RuleFor(x => x.IpAccessRules).Custom((rules, context) =>
        {
            IpCidrRuleValidationResult res = IpCidrRuleEvaluator.ValidateRules(rules, "グループ");
            if (!res.IsValid)
            {
                foreach (string error in res.Errors)
                {
                    context.AddFailure(nameof(FtpGroupUpsertRequest.IpAccessRules), error);
                }
            }
        });

        RuleFor(x => x.AccessSchedule).Custom((schedule, context) =>
        {
            AccessScheduleValidationResult res = AccessScheduleEvaluator.ValidateSchedule(schedule);
            if (!res.IsValid)
            {
                foreach (string error in res.Errors)
                {
                    context.AddFailure(nameof(FtpGroupUpsertRequest.AccessSchedule), error);
                }
            }
        });
    }
}

/// <summary>
/// [MountUpsertValidator] マウント定義作成・更新リクエスト（MountUpsertRequest）の入力検証を行うバリデーターです。
/// </summary>
public sealed class MountUpsertValidator : AbstractValidator<MountUpsertRequest>
{
    /// <summary>
    /// [MountUpsertValidator] 仮想パス、登録済みストレージプロバイダ種別、およびプロバイダ固有設定の検証ルールを構成します。
    /// </summary>
    /// <param name="providerRegistry">登録済みストレージプロバイダ解決用レジストリ（未指定時は Local のみ構成）。</param>
    /// <remarks>
    /// 注意点：未登録の <see cref="MountUpsertRequest.ProviderType"/> やプロバイダ側 <see cref="IStorageProviderFactory.ValidateConfig"/> 失敗時はエラーを返します。
    /// </remarks>
    public MountUpsertValidator(IStorageProviderRegistry? providerRegistry = null)
    {
        IStorageProviderRegistry registry = providerRegistry ?? new StorageProviderRegistry([new LocalStorageProviderFactory()]);

        RuleFor(x => x.VirtualPath)
            .Must(InputSanitizer.IsValidVirtualPath)
            .WithMessage("仮想パスは \"/\" から始まる有効な POSIX パスを指定してください。");

        RuleFor(x => x.RootPathOrConfig)
            .NotEmpty()
            .WithMessage("ストレージパスまたは構成設定を入力してください。")
            .Must(v => !InputSanitizer.ContainsControlCharacters(v))
            .WithMessage("ストレージパスまたは構成設定に制御文字を含めることはできません。");

        RuleFor(x => x).Custom((req, context) =>
        {
            string requestedType = string.IsNullOrWhiteSpace(req.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : req.ProviderType.Trim();

            if (!registry.TryGetFactory(requestedType, out IStorageProviderFactory? factory) || factory is null)
            {
                context.AddFailure(
                    nameof(MountUpsertRequest.ProviderType),
                    $"ストレージプロバイダ '{requestedType}' は登録されていないか、対応モジュールが無効化されています。");
                return;
            }

            if (string.IsNullOrWhiteSpace(req.RootPathOrConfig))
            {
                return;
            }

            StorageConfigValidationResult cfgResult = factory.ValidateConfig(req.RootPathOrConfig);
            if (!cfgResult.IsValid)
            {
                if (cfgResult.Errors.Count == 0)
                {
                    context.AddFailure(
                        nameof(MountUpsertRequest.RootPathOrConfig),
                        $"ストレージプロバイダ '{factory.ProviderType}' の構成設定が不正です。");
                    return;
                }

                foreach (string error in cfgResult.Errors)
                {
                    context.AddFailure(nameof(MountUpsertRequest.RootPathOrConfig), error);
                }
            }
        });
    }
}

/// <summary>
/// [ServerSettingsValidator] サーバー全体設定更新リクエスト（ServerSettingsUpdateRequest）の入力検証を行うバリデーターです。
/// </summary>
public sealed class ServerSettingsValidator : AbstractValidator<ServerSettingsUpdateRequest>
{
    /// <summary>
    /// [ServerSettingsValidator] 待受ポートの重複チェック、PASV ポート範囲、IP アドレス形式・自ホスト保有 IP 検証、ログ設定、セッションタイムアウト等の検証ルールを構成します。
    /// </summary>
    /// <param name="addressProvider">自ホストが保有する NIC IP アドレス一覧を提供するプロバイダ（テスト時差し替え可能）。</param>
    /// <remarks>
    /// 注意点：Explicit FTPS / Implicit FTPS / Plain FTP / Management HTTPS の各ポート番号は互いに重複不可として検証します。
    /// </remarks>
    public ServerSettingsValidator(INetworkInterfaceAddressProvider? addressProvider = null)
    {
        INetworkInterfaceAddressProvider localProvider = addressProvider ?? new SystemNetworkInterfaceAddressProvider();
        RuleFor(x => x.FtpPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.ExplicitFtpsPort).Must(p => !p.HasValue || p.Value is >= 1 and <= 65_535);
        RuleFor(x => x.ImplicitFtpsPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.PlainFtpPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.ManagementHttpsPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.ManagementPort).Must(p => !p.HasValue || p.Value is >= 1 and <= 65_535);

        RuleFor(x => x)
            .Must(x =>
            {
                int explicitPort = x.ExplicitFtpsPort ?? x.FtpPort;
                int effectiveMgmtPort = x.ManagementPort ?? x.ManagementHttpsPort;
                int[] ports = [explicitPort, x.ImplicitFtpsPort, x.PlainFtpPort, effectiveMgmtPort];
                return ports.Distinct().Count() == ports.Length;
            })
            .WithMessage("Listener ports (Explicit FTPS / Implicit FTPS / Plain FTP / Management HTTPS) must not overlap.");

        RuleFor(x => x.ManagementBindAddresses)
            .Must(list => list is null || (list.Count > 0 && list.All(ip => !string.IsNullOrWhiteSpace(ip) && !InputSanitizer.ContainsControlCharacters(ip) && IPAddress.TryParse(ip.Trim(), out _))))
            .WithMessage("管理画面待受アドレス (managementBindAddresses) には 1 件以上の有効な IPv4 または IPv6 アドレス(0.0.0.0 / :: 含む)を指定してください。");

        RuleFor(x => x.PasvPortMin).InclusiveBetween(1024, 65_535);
        RuleFor(x => x.PasvPortMax).InclusiveBetween(1024, 65_535);
        RuleFor(x => x)
            .Must(x => x.PasvPortMin <= x.PasvPortMax)
            .WithMessage("PASV port range minimum must be <= maximum.");

        RuleFor(x => x.MaxConnections).InclusiveBetween(1, 100_000);
        RuleFor(x => x.MaxNormalUsers).Must(n => !n.HasValue || n.Value is >= 1 and <= 100_000);
        RuleFor(x => x.MaxConnectionsPerIp).InclusiveBetween(0, 10_000);
        RuleFor(x => x.IdleTimeoutSeconds).InclusiveBetween(10, 86_400);

        RuleFor(x => x.BindAddress)
            .Must(v => !string.IsNullOrWhiteSpace(v) && !InputSanitizer.ContainsControlCharacters(v) && IPAddress.TryParse(v.Trim(), out _))
            .WithMessage("待受 IP (bindAddress) は有効な IPv4 または IPv6 アドレスを指定してください。");

        RuleFor(x => x.BindIpFamily)
            .Must(v => v is null || v.Trim() is "Both" or "IPv4" or "IPv6")
            .WithMessage("待受プロトコル (bindIpFamily) は 'Both' / 'IPv4' / 'IPv6' のいずれかを指定してください。");

        RuleFor(x => x.Ipv4BindMode)
            .Must(v => v is null || v.Trim() is "All" or "Loopback" or "Custom")
            .WithMessage("IPv4 待受モード (ipv4BindMode) は 'All' / 'Loopback' / 'Custom' のいずれかを指定してください。");

        RuleFor(x => x.Ipv6BindMode)
            .Must(v => v is null || v.Trim() is "All" or "Loopback" or "Custom")
            .WithMessage("IPv6 待受モード (ipv6BindMode) は 'All' / 'Loopback' / 'Custom' のいずれかを指定してください。");

        RuleFor(x => x.Ipv4CustomAddress)
            .Must((req, v) =>
            {
                string family = BindIpFamilies.Normalize(req.BindIpFamily);
                if (family == BindIpFamilies.IPv6 || !string.Equals(req.Ipv4BindMode, IpBindModes.Custom, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return ServerBindSettingsHelper.TryParseStrictIpv4(v, out _);
            })
            .WithMessage("IPv4 カスタム待受 IP (ipv4CustomAddress) には有効な IPv4 アドレスを指定してください。IPv6 アドレスは指定できません。")
            .Must((req, v) =>
            {
                string family = BindIpFamilies.Normalize(req.BindIpFamily);
                if (family == BindIpFamilies.IPv6 || !string.Equals(req.Ipv4BindMode, IpBindModes.Custom, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!ServerBindSettingsHelper.TryParseStrictIpv4(v, out IPAddress? target) || target is null)
                {
                    return true;
                }

                LocalNetworkAddressesDto owned = localProvider.GetLocalAddresses();
                return owned.Ipv4Addresses.Any(item =>
                    ServerBindSettingsHelper.TryParseStrictIpv4(item, out IPAddress? ownedIp) &&
                    ownedIp is not null &&
                    ownedIp.Equals(target));
            })
            .WithMessage(req => $"指定された IP アドレス ({req.Ipv4CustomAddress?.Trim()}) はこのサーバーのネットワークインターフェースに存在しません。");

        RuleFor(x => x.Ipv6CustomAddress)
            .Must((req, v) =>
            {
                string family = BindIpFamilies.Normalize(req.BindIpFamily);
                if (family == BindIpFamilies.IPv4 || !string.Equals(req.Ipv6BindMode, IpBindModes.Custom, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return ServerBindSettingsHelper.TryParseStrictIpv6(v, out _, out _);
            })
            .WithMessage("IPv6 カスタム待受 IP (ipv6CustomAddress) には有効な IPv6 アドレスを指定してください。IPv4 アドレスは指定できません。")
            .Must((req, v) =>
            {
                string family = BindIpFamilies.Normalize(req.BindIpFamily);
                if (family == BindIpFamilies.IPv4 || !string.Equals(req.Ipv6BindMode, IpBindModes.Custom, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!ServerBindSettingsHelper.TryParseStrictIpv6(v, out IPAddress? target, out _) || target is null)
                {
                    return true;
                }

                string targetNorm = ServerBindSettingsHelper.StripIpv6ScopeId(target);
                LocalNetworkAddressesDto owned = localProvider.GetLocalAddresses();
                return owned.Ipv6Addresses.Any(item =>
                    ServerBindSettingsHelper.TryParseStrictIpv6(item, out IPAddress? ownedIp, out string ownedNorm) &&
                    ownedIp is not null &&
                    string.Equals(ownedNorm, targetNorm, StringComparison.OrdinalIgnoreCase));
            })
            .WithMessage(req => $"指定された IP アドレス ({req.Ipv6CustomAddress?.Trim()}) はこのサーバーのネットワークインターフェースに存在しません。");

        RuleFor(x => x.ServerName)
            .NotEmpty()
            .Must(v => !InputSanitizer.ContainsControlCharacters(v))
            .MaximumLength(128);

        RuleFor(x => x.TlsVersionPolicy)
            .Must(v => v is "Tls12And13" or "Tls13Only")
            .WithMessage("TLS バージョンポリシーは 'Tls12And13' または 'Tls13Only' を指定してください。");

        RuleFor(x => x.IpCheckMode)
            .Must(v => v is "Strict" or "AfterLogin" or "None")
            .WithMessage("IP チェックモードは 'Strict', 'AfterLogin', 'None' のいずれかを指定してください。");

        RuleFor(x => x.PasvExternalIp)
            .Must(v => string.IsNullOrWhiteSpace(v) || (!InputSanitizer.ContainsControlCharacters(v) && IPAddress.TryParse(v.Trim(), out _)))
            .WithMessage("PASV 外部公開 IP は有効な IPv4 または IPv6 アドレスを指定してください。");

        RuleFor(x => x.GlobalDownloadSpeedLimitKbps).GreaterThanOrEqualTo(0);
        RuleFor(x => x.GlobalUploadSpeedLimitKbps).GreaterThanOrEqualTo(0);
        RuleFor(x => x.InputPacketQuotaMb).GreaterThanOrEqualTo(0);
        RuleFor(x => x.OutputPacketQuotaMb).GreaterThanOrEqualTo(0);
        RuleFor(x => x.InputPacketWindowMinutes).InclusiveBetween(1, 10_080);
        RuleFor(x => x.OutputPacketWindowMinutes).InclusiveBetween(1, 10_080);

        RuleFor(x => x.AdditionalServerIps)
            .Must(list => list is null || list.All(ip => !string.IsNullOrWhiteSpace(ip) && !InputSanitizer.ContainsControlCharacters(ip) && IPAddress.TryParse(ip.Trim(), out _)))
            .WithMessage("追加サーバー IP リストに無効な IP アドレスが含まれています。");

        RuleFor(x => x.ExcludedIps)
            .Must(list => list is null || list.All(ip => !string.IsNullOrWhiteSpace(ip) && !InputSanitizer.ContainsControlCharacters(ip) && ip.Trim().Length <= 64))
            .WithMessage("除外 IP リストに無効なエントリが含まれています。");

        RuleFor(x => x.LogDirectory)
            .Must(v => !string.IsNullOrWhiteSpace(v) && !InputSanitizer.ContainsControlCharacters(v) && v.Trim().Length <= 260)
            .WithMessage("ログ出力先ディレクトリ (logDirectory) が不正です。");

        RuleFor(x => x.FileLogLevel)
            .Must(v => v?.Trim().ToUpperInvariant() is "TRACE" or "DEBUG" or "INFO" or "NOTICE" or "WARN" or "ERROR" or "FATAL")
            .WithMessage("ファイル出力ログレベル (fileLogLevel) は TRACE / DEBUG / INFO / NOTICE / WARN / ERROR / FATAL のいずれかを指定してください。");

        RuleFor(x => x.MaxLogFileSizeMb)
            .InclusiveBetween(1, 10_240)
            .WithMessage("1 ファイルあたりの最大サイズ(MB)は 1〜10240 MB の範囲で指定してください。");

        RuleFor(x => x.LogRetentionDays)
            .InclusiveBetween(0, 3650)
            .WithMessage("アクセスログ・システムログの保持日数(日)は 0(無期限)〜3650 日の範囲で指定してください。");

        RuleFor(x => x.AdminSessionTimeoutSeconds)
            .Must(v => v == 0 || v is >= 30 and <= 31_536_000)
            .WithMessage("管理画面セッションタイムアウト (adminSessionTimeoutSeconds) は 0(無限)または 30〜31536000 秒で指定してください。");

        RuleFor(x => x.ManagementAllowedClients)
            .Must(list => list is null || list.All(ManagementAccessControlService.IsValidAllowedClientEntry))
            .WithMessage("管理画面アクセス許可リスト (managementAllowedClients) に無効な IP / CIDR / ホスト名が含まれています。");

        RuleFor(x => x)
            .Must(x =>
            {
                bool alwaysLocal = x.ManagementAlwaysAllowLocalhost ?? true;
                return alwaysLocal || x.ManagementAllowedClients is null || x.ManagementAllowedClients.Any(e => !string.IsNullOrWhiteSpace(e));
            })
            .WithMessage("ローカルホスト許可が無効な場合、管理画面アクセス許可リストに 1 件以上のエントリが必要です。");

        RuleFor(x => x.AdminMaxFailedAttempts)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 1000)
            .WithMessage("管理画面アカウントロック閾値 (adminMaxFailedAttempts) は 1〜1000 回で指定してください。");

        RuleFor(x => x.AdminLockoutDurationHours)
            .Must(v => !v.HasValue || v.Value is >= 0 and <= 87_600)
            .WithMessage("管理画面アカウントロック時間 (adminLockoutDurationHours) は 0(無期限)〜87600 時間で指定してください。");

        RuleFor(x => x.FtpMaxFailedAttempts)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 1000)
            .WithMessage("FTPS アカウントロック閾値 (ftpMaxFailedAttempts) は 1〜1000 回で指定してください。");

        RuleFor(x => x.FtpLockoutDurationHours)
            .Must(v => !v.HasValue || v.Value is >= 0 and <= 87_600)
            .WithMessage("FTPS アカウントロック時間 (ftpLockoutDurationHours) は 0(無期限)〜87600 時間で指定してください。");

        RuleFor(x => x.AdminConcurrentSessionPolicy)
            .Must(v => string.IsNullOrWhiteSpace(v) || AdminConcurrentSessionPolicies.IsValid(v))
            .WithMessage("管理画面の多重ログイン制御 (adminConcurrentSessionPolicy) は Allow / SingleLatestWins / SingleFirstWins のいずれかを指定してください。");

        RuleFor(x => x.DisplayTimeZone)
            .Must(v => string.IsNullOrWhiteSpace(v) || DisplayTimeZoneHelper.IsValid(v))
            .WithMessage("表示タイムゾーン (displayTimeZone) は auto、UTC、または有効な IANA タイムゾーン識別子を指定してください。");

        RuleFor(x => x.NotificationCooldownSeconds)
            .Must(v => !v.HasValue || v.Value is >= 0 and <= 86_400)
            .WithMessage("通知クールダウン秒数 (notificationCooldownSeconds) は 0〜86400 秒で指定してください。");

        RuleFor(x => x.NotificationWebhookType)
            .Must(NotificationWebhookTypes.IsValid)
            .WithMessage("Webhook 種別 (notificationWebhookType) は Discord / Slack / 汎用 JSON のいずれかを指定してください。");

        RuleFor(x => x.NotificationWebhookUrl)
            .Must((req, v) =>
            {
                bool enabled = req.NotificationWebhookEnabled ?? false;
                if (string.IsNullOrWhiteSpace(v))
                {
                    return !enabled;
                }

                string trimmed = v.Trim();
                return !InputSanitizer.ContainsControlCharacters(trimmed)
                    && Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            })
            .WithMessage("Webhook 通知を有効にする場合は、http:// または https:// で始まる有効な Webhook URL を指定してください。");

        RuleFor(x => x.NotificationSmtpPort)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 65_535)
            .WithMessage("SMTP ポート番号 (notificationSmtpPort) は 1〜65535 の範囲で指定してください。");

        RuleFor(x => x.NotificationSmtpSecurity)
            .Must(NotificationSmtpSecurityModes.IsValid)
            .WithMessage("SMTP 暗号化方式 (notificationSmtpSecurity) は StartTls / SslTls / None のいずれかを指定してください。");

        RuleFor(x => x.NotificationSmtpHost)
            .Must((req, v) =>
            {
                bool enabled = req.NotificationEmailEnabled ?? false;
                if (string.IsNullOrWhiteSpace(v))
                {
                    return !enabled;
                }

                return !InputSanitizer.ContainsControlCharacters(v.Trim()) && v.Trim().Length <= 255;
            })
            .WithMessage("メール通知を有効にする場合は、有効な SMTP サーバーホスト名または IP アドレスを指定してください。");

        RuleFor(x => x.NotificationEmailFrom)
            .Must((req, v) =>
            {
                bool enabled = req.NotificationEmailEnabled ?? false;
                if (string.IsNullOrWhiteSpace(v))
                {
                    return !enabled;
                }

                return NotificationPayloadFormatter.IsValidEmailAddress(v);
            })
            .WithMessage("送信元メールアドレス (From) の形式が正しくありません。");

        RuleFor(x => x.NotificationEmailTo)
            .Must((req, v) =>
            {
                bool enabled = req.NotificationEmailEnabled ?? false;
                if (string.IsNullOrWhiteSpace(v))
                {
                    return !enabled;
                }

                IReadOnlyList<string> list = NotificationPayloadFormatter.ParseEmailRecipients(v);
                return list.Count > 0 && list.All(NotificationPayloadFormatter.IsValidEmailAddress);
            })
            .WithMessage("送信先メールアドレス (To) はカンマ区切りで 1 件以上の有効なメールアドレスを指定してください。");

        RuleFor(x => x.AutoIpBlockMaxFailures)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 100)
            .WithMessage("自動 IP ブロックの失敗回数しきい値は 1〜100 回の範囲で指定してください。");

        RuleFor(x => x.AutoIpBlockWindowMinutes)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 1440)
            .WithMessage("自動 IP ブロックの監視対象時間は 1〜1440 分の範囲で指定してください。");

        RuleFor(x => x.AutoIpBlockDurationMinutes)
            .Must(v => !v.HasValue || v.Value is >= 0 and <= 525_600)
            .WithMessage("自動 IP ブロック期間は 0(無期限)〜525600 分の範囲で指定してください。");

        RuleFor(x => x.AutoIpBlockWhitelist)
            .Must(list => list is null || list.All(IpAddressCidrHelper.IsValidIpOrCidrEntry))
            .WithMessage("自動 IP ブロックのホワイトリストに無効な IP アドレスまたは CIDR 表記が含まれています。");

        RuleFor(x => x.PasswordSprayUniqueUsersThreshold)
            .Must(v => !v.HasValue || v.Value is >= 2 and <= 100)
            .WithMessage("同一 IP 異ユーザー失敗しきい値は 2〜100 ユーザーの範囲で指定してください。");

        RuleFor(x => x.PasswordSprayWindowMinutes)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 1440)
            .WithMessage("パスワードスプレー監視ウィンドウは 1〜1440 分の範囲で指定してください。");

        RuleFor(x => x.PasswordSprayDistributedThreshold)
            .Must(v => !v.HasValue || v.Value is >= 5 and <= 1000)
            .WithMessage("分散攻撃アラートしきい値は 5〜1000 ユーザーの範囲で指定してください。");

        RuleFor(x => x.SftpPort)
            .Must(p => !p.HasValue || p.Value is >= 1 and <= 65_535)
            .WithMessage("SFTP ポートは 1〜65535 の範囲で指定してください。");

        RuleFor(x => x.SftpBanner)
            .Must(v => v is null || (!InputSanitizer.ContainsControlCharacters(v) && v.Trim().Length <= 256))
            .WithMessage("SFTP バナーは制御文字を含めず 256 文字以内で指定してください。");

        RuleFor(x => x)
            .Must(x =>
            {
                if (x.SftpEnabled != true)
                {
                    return true;
                }

                int sftpPort = x.SftpPort ?? 2222;
                int explicitPort = x.ExplicitFtpsPort ?? x.FtpPort;
                int effectiveMgmtPort = x.ManagementPort ?? x.ManagementHttpsPort;
                bool plainEnabled = x.PlainFtpEnabled ?? x.AllowPlaintextFtp;

                if (sftpPort == effectiveMgmtPort) return false;
                if (x.ExplicitFtpsEnabled && sftpPort == explicitPort) return false;
                if (x.ImplicitFtpsEnabled && sftpPort == x.ImplicitFtpsPort) return false;
                if (plainEnabled && sftpPort == x.PlainFtpPort) return false;
                return true;
            })
            .WithMessage("SFTP ポートが有効な他の待受ポート(Explicit FTPS / Implicit FTPS / 平文 FTP / 管理画面 HTTPS)と重複しています。");

        RuleFor(x => x)
            .Must(x =>
            {
                if (x.SftpEnabled != true)
                {
                    return true;
                }

                bool allowPw = x.SftpAllowPasswordAuth ?? true;
                bool allowKey = x.SftpAllowPublicKeyAuth ?? true;
                return allowPw || allowKey;
            })
            .WithMessage("SFTP を有効にする場合は、パスワード認証または公開鍵認証の少なくとも一方を有効にしてください。");

        RuleFor(x => x)
            .Must(x => !(x.SftpRequirePublicKey == true && x.SftpAllowPublicKeyAuth == false))
            .WithMessage("公開鍵認証を必須にする場合は、公開鍵認証を有効にしてください。");

        RuleFor(x => x.ServerIpAccessRules).Custom((rules, context) =>
        {
            IpCidrRuleValidationResult res = IpCidrRuleEvaluator.ValidateRules(rules, "サーバー全体");
            if (!res.IsValid)
            {
                foreach (string error in res.Errors)
                {
                    context.AddFailure(nameof(ServerSettingsUpdateRequest.ServerIpAccessRules), error);
                }
            }
        });

        RuleFor(x => x.AccountExpiryWarningDays).Custom((days, context) =>
        {
            if (!AccountExpirySettingsHelper.ValidateWarningDays(days, out string? error) && !string.IsNullOrEmpty(error))
            {
                context.AddFailure(nameof(ServerSettingsUpdateRequest.AccountExpiryWarningDays), error);
            }
        });

        RuleFor(x => x.AccountExpiryCheckIntervalMinutes)
            .Must(v => !v.HasValue || v.Value is >= AccountExpirySettingsHelper.MinCheckIntervalMinutes and <= AccountExpirySettingsHelper.MaxCheckIntervalMinutes)
            .WithMessage($"有効期限チェック間隔は {AccountExpirySettingsHelper.MinCheckIntervalMinutes}〜{AccountExpirySettingsHelper.MaxCheckIntervalMinutes} 分の範囲で指定してください。");

        RuleFor(x => x.ShareLinkPublicBaseUrl).Custom((raw, context) =>
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string trimmed = raw.Trim();
            if (trimmed.Length > 512)
            {
                context.AddFailure(nameof(ServerSettingsUpdateRequest.ShareLinkPublicBaseUrl), "共有リンクの外部公開ベース URL は 512 文字以下で指定してください。");
                return;
            }

            if (InputSanitizer.ContainsControlCharacters(trimmed))
            {
                context.AddFailure(nameof(ServerSettingsUpdateRequest.ShareLinkPublicBaseUrl), "共有リンクの外部公開ベース URL に制御文字を含めることはできません。");
                return;
            }

            if (trimmed.Contains('?', StringComparison.Ordinal) || trimmed.Contains('#', StringComparison.Ordinal))
            {
                context.AddFailure(nameof(ServerSettingsUpdateRequest.ShareLinkPublicBaseUrl), "共有リンクの外部公開ベース URL にクエリ文字列やフラグメントを含めることはできません。");
                return;
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(uri.Host))
            {
                context.AddFailure(nameof(ServerSettingsUpdateRequest.ShareLinkPublicBaseUrl), "共有リンクの外部公開ベース URL は https:// で始まる有効な URL を指定してください。");
            }
        });

        RuleFor(x => x.ShareLinkDefaultExpiryHours)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 8760)
            .WithMessage("共有リンクの既定有効期限は 1〜8760 時間の範囲で指定してください。");

        RuleFor(x => x.ShareLinkMaxExpiryDays)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 365)
            .WithMessage("共有リンクの最大有効期限は 1〜365 日の範囲で指定してください。");

        RuleFor(x => x.ShareLinkDefaultMaxUploadSizeMb)
            .Must(v => !v.HasValue || v.Value is >= 1 and <= 10_240)
            .WithMessage("共有リンクの既定アップロードサイズ上限は 1〜10240 MB の範囲で指定してください。");
    }
}

/// <summary>
/// [CertificateUploadValidator] TLS 証明書アップロードリクエスト（CertificateUploadRequest）の入力検証を行うバリデーターです。
/// </summary>
public sealed class CertificateUploadValidator : AbstractValidator<CertificateUploadRequest>
{
    /// <summary>
    /// [CertificateUploadValidator] 証明書名、用途（Ftps / ManagementHttps）、および PFX 未使用時の PEM 形式検証ルールを構成します。
    /// </summary>
    /// <remarks>
    /// 注意点：PfxBase64 が未指定の場合のみ CertPem と PrivateKeyPem のヘッダー文字列を検証します。
    /// </remarks>
    public CertificateUploadValidator()
    {
        RuleFor(x => x.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("証明書表示名を入力してください。")
            .Must(v => !InputSanitizer.ContainsControlCharacters(v)).WithMessage("証明書表示名に使用できない制御文字が含まれています。")
            .MaximumLength(256).WithMessage("証明書表示名は 256 文字以内で入力してください。");

        RuleFor(x => x.Usage)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("用途を選択してください。")
            .Must(v => v.Trim() is "Ftps" or "ManagementHttps" or "Both")
            .WithMessage("用途の指定が正しくありません。FTPS サーバー用、管理画面 HTTPS 用、または両方を選択してください。");

        RuleFor(x => x.CertPem)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("PEM 証明書を入力してください。")
            .Must(v => v.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
            .WithMessage("PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。")
            .When(x => string.IsNullOrWhiteSpace(x.PfxBase64));

        RuleFor(x => x.PrivateKeyPem)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("PEM 秘密鍵を入力してください。")
            .Must(v => v.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
            .WithMessage("PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。")
            .When(x => string.IsNullOrWhiteSpace(x.PfxBase64));

        RuleFor(x => x)
            .Custom((req, context) =>
            {
                (bool isValid, IReadOnlyList<string> errors, _, _) =
                    Services.CertificateFileAutoReloadService.ValidateAutoReloadPaths(
                        req.AutoReloadEnabled,
                        req.SourceCertFilePath,
                        req.SourceKeyFilePath);
                if (!isValid)
                {
                    foreach (string err in errors)
                    {
                        context.AddFailure("AutoReload", err);
                    }
                }
            });
    }
}

