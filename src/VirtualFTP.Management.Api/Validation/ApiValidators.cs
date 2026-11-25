using System.Net;
using FluentValidation;
using VirtualFTP.Management.Api.Models;

namespace VirtualFTP.Management.Api.Validation;

public sealed class BootstrapRequestValidator : AbstractValidator<BootstrapRequest>
{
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

public sealed class FtpUserUpsertValidator : AbstractValidator<FtpUserUpsertRequest>
{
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
    }
}

public sealed class MountUpsertValidator : AbstractValidator<MountUpsertRequest>
{
    public MountUpsertValidator()
    {
        RuleFor(x => x.VirtualPath)
            .Must(InputSanitizer.IsValidVirtualPath)
            .WithMessage("Mount VirtualPath must be a valid POSIX virtual path.");

        RuleFor(x => x.ProviderType)
            .NotEmpty()
            .Must(v => v.Trim() is "Local" or "Smb");

        RuleFor(x => x.RootPathOrConfig)
            .NotEmpty()
            .Must(v => !InputSanitizer.ContainsControlCharacters(v));
    }
}

public sealed class ServerSettingsValidator : AbstractValidator<ServerSettingsUpdateRequest>
{
    public ServerSettingsValidator()
    {
        RuleFor(x => x.FtpPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.ExplicitFtpsPort).Must(p => !p.HasValue || p.Value is >= 1 and <= 65_535);
        RuleFor(x => x.ImplicitFtpsPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.PlainFtpPort).InclusiveBetween(1, 65_535);
        RuleFor(x => x.ManagementHttpsPort).InclusiveBetween(1, 65_535);

        RuleFor(x => x)
            .Must(x =>
            {
                int explicitPort = x.ExplicitFtpsPort ?? x.FtpPort;
                int[] ports = [explicitPort, x.ImplicitFtpsPort, x.PlainFtpPort, x.ManagementHttpsPort];
                return ports.Distinct().Count() == ports.Length;
            })
            .WithMessage("Listener ports (Explicit FTPS / Implicit FTPS / Plain FTP / Management HTTPS) must not overlap.");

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
            .WithMessage("ログローテーションサイズ上限 (maxLogFileSizeMb) は 1〜10240 MB で指定してください。");

        RuleFor(x => x.LogRetentionDays)
            .Must(v => v is 0 or 7 or 30 or 365)
            .WithMessage("ログ保持期間 (logRetentionDays) は 0（無効）、7（1週間）、30（1か月）、365（1年）のいずれかを指定してください。");

        RuleFor(x => x.AdminSessionTimeoutSeconds)
            .Must(v => v == 0 || v is >= 30 and <= 31_536_000)
            .WithMessage("管理画面セッションタイムアウト (adminSessionTimeoutSeconds) は 0（無限）または 30〜31536000 秒で指定してください。");
    }
}

public sealed class CertificateUploadValidator : AbstractValidator<CertificateUploadRequest>
{
    public CertificateUploadValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .Must(v => !InputSanitizer.ContainsControlCharacters(v))
            .MaximumLength(256);

        RuleFor(x => x.Usage)
            .NotEmpty()
            .Must(v => v.Trim() is "Ftps" or "ManagementHttps");

        RuleFor(x => x.CertPem)
            .NotEmpty()
            .Must(v => v.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
            .When(x => string.IsNullOrWhiteSpace(x.PfxBase64));

        RuleFor(x => x.PrivateKeyPem)
            .NotEmpty()
            .Must(v => v.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
            .When(x => string.IsNullOrWhiteSpace(x.PfxBase64));
    }
}

