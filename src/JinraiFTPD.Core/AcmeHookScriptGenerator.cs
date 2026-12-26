// ============================================================================
// ファイル名 : AcmeHookScriptGenerator.cs
// 機能概要   : SCR-041 無料証明書取得ウィザードの段階検証および外部フックスクリプト（Tera Term マクロ含む）生成ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-26
// ============================================================================

using System.Text;

namespace JinraiFTPD.Core;

/// <summary>
/// [AcmeHookTemplateKind] 外部フックスクリプト生成ビルダーがサポートする 6 種類のテンプレート識別子を定義します。
/// </summary>
public static class AcmeHookTemplateKind
{
    /// <summary>DNS-01: Windows DNS サーバー（PowerShell テンプレート）。</summary>
    public const string WindowsDns = "WindowsDns";

    /// <summary>DNS-01: BIND / Linux DNS（nsupdate 呼び出し PowerShell テンプレート）。</summary>
    public const string BindNsupdate = "BindNsupdate";

    /// <summary>HTTP-01: 別 Web サーバへファイル転送（SMB 共有フォルダ / scp 経由 PowerShell テンプレート）。</summary>
    public const string HttpRemoteTransfer = "HttpRemoteTransfer";

    /// <summary>HTTP-01: Tera Term マクロ（別 Linux Web サーバ向け SSH 自動配置 4 ファイル構成）。</summary>
    public const string TeraTermHttp01 = "TeraTermHttp01";

    /// <summary>DNS-01: Tera Term マクロ（別 Linux DNS サーバ向け SSH nsupdate 実行 4 ファイル構成）。</summary>
    public const string TeraTermDns01 = "TeraTermDns01";

    /// <summary>汎用カスタムテンプレート（PowerShell 雛形）。</summary>
    public const string GenericCustom = "GenericCustom";
}

/// <summary>
/// [AcmeHookGeneratedFile] スクリプト生成ビルダーが生成した単一ファイルの内容を表します。
/// </summary>
/// <param name="FileName">保存・ダウンロード時の推奨ファイル名。</param>
/// <param name="Description">ファイルの役割説明。</param>
/// <param name="Content">生成されたスクリプト本文。</param>
public sealed record AcmeHookGeneratedFile(
    string FileName,
    string Description,
    string Content);

/// <summary>
/// [AcmeHookScriptOptions] 外部フックスクリプト生成ビルダーのテンプレート別パラメーターを保持します。
/// </summary>
public sealed record AcmeHookScriptOptions
{
    /// <summary>DNS サーバーのホスト名または IP アドレス（Windows DNS / BIND 用）。</summary>
    public string DnsServer { get; init; } = "192.168.1.10";

    /// <summary>対象の DNS ゾーン名。</summary>
    public string DnsZone { get; init; } = "example.com";

    /// <summary>ローカル側 TSIG 秘密鍵ファイルパス（BIND nsupdate 用）。</summary>
    public string TsigKeyPath { get; init; } = @"C:\JinraiFTPD\keys\acme-tsig.key";

    /// <summary>nsupdate 実行ファイルのパス。</summary>
    public string NsupdatePath { get; init; } = @"C:\Program Files\ISC BIND 9\bin\nsupdate.exe";

    /// <summary>HTTP-01 転送方式（"Smb" または "Scp"）。</summary>
    public string HttpTransferMethod { get; init; } = "Smb";

    /// <summary>別 Web サーバの Webroot パスまたは scp 転送先（例: \\web-pc\webroot または user@host:/var/www/html）。</summary>
    public string RemoteWebrootPath { get; init; } = @"\\web-pc\webroot";

    /// <summary>scp / ssh 接続に使用する SSH 秘密鍵パス。</summary>
    public string ScpSshKeyPath { get; init; } = @"C:\JinraiFTPD\keys\id_ed25519";

    /// <summary>Tera Term 接続先 SSH ホスト名または IP アドレス。</summary>
    public string TeraTermHost { get; init; } = "192.168.1.20";

    /// <summary>Tera Term 接続先 SSH ポート番号。</summary>
    public int TeraTermPort { get; init; } = 22;

    /// <summary>Tera Term 接続先 SSH ユーザー名。</summary>
    public string TeraTermUsername { get; init; } = "acme";

    /// <summary>Tera Term SSH 認証方式（"KeyFile" 推奨 または "Password"）。</summary>
    public string TeraTermAuthMode { get; init; } = "KeyFile";

    /// <summary>Tera Term 公開鍵認証で使用する秘密鍵ファイルパス。</summary>
    public string TeraTermKeyFilePath { get; init; } = @"C:\JinraiFTPD\keys\id_ed25519";

    /// <summary>Tera Term の getpassword で使用するパスフレーズ／パスワード保存ファイルパス（任意・空欄時は未使用）。</summary>
    public string TeraTermPasswordFilePath { get; init; } = string.Empty;

    /// <summary>ttpmacro.exe の実行ファイルパス（Tera Term 5 既定）。</summary>
    public string TeraTermMacroExePath { get; init; } = AcmeHookScriptGenerator.DefaultTeraTermMacroExePath;

    /// <summary>Tera Term HTTP-01 用：接続先 Linux サーバ上の Webroot パス。</summary>
    public string TeraTermRemoteWebrootPath { get; init; } = "/var/www/html";

    /// <summary>Tera Term DNS-01 用：接続先 Linux サーバ上の TSIG 秘密鍵ファイルパス（任意）。</summary>
    public string TeraTermRemoteTsigKeyPath { get; init; } = "/etc/bind/acme-tsig.key";

    /// <summary>汎用カスタムテンプレートで対象とするチャレンジ種別（"dns-01" または "http-01"）。</summary>
    public string GenericChallengeType { get; init; } = "dns-01";
}

/// <summary>
/// [AcmeHookScriptResult] スクリプト生成ビルダーの出力結果を表します。
/// </summary>
/// <param name="TemplateKind">使用されたテンプレート識別子。</param>
/// <param name="ChallengeType">対応する ACME 外部フックチャレンジ種別（"dns-01" または "http-01"）。</param>
/// <param name="Files">生成されたスクリプト・マクロファイル一覧。</param>
/// <param name="SecurityNotice">認証情報・権限保護に関する管理者向け注意メッセージ。</param>
public sealed record AcmeHookScriptResult(
    string TemplateKind,
    string ChallengeType,
    IReadOnlyList<AcmeHookGeneratedFile> Files,
    string SecurityNotice);

/// <summary>
/// [AcmeHookDeployPaths] サーバー配置先フォルダから正規化・自動生成されたフックパス一式を表します。
/// </summary>
/// <param name="CreateScriptPath">認証開始（create）スクリプトのフルパス。</param>
/// <param name="CleanupScriptPath">クリーンアップ（cleanup）スクリプトのフルパス。</param>
/// <param name="ChallengeType">テンプレートに対応するチャレンジ種別（"dns-01" または "http-01"）。</param>
public sealed record AcmeHookDeployPaths(
    string CreateScriptPath,
    string CleanupScriptPath,
    string ChallengeType);

/// <summary>
/// [AcmeHookScriptGenerator] SCR-041 無料証明書取得ウィザードのステップ別検証および外部フックサンプルスクリプト生成を提供します。
/// </summary>
public static class AcmeHookScriptGenerator
{
    /// <summary>パスワード認証選択時にスクリプトへ埋め込まれるプレースホルダ文字列。</summary>
    public const string PasswordPlaceholder = "<REPLACE_WITH_PASSWORD>";

    /// <summary>既定のサーバー側フックスクリプト配置先ディレクトリ。</summary>
    public const string DefaultDeployDirectory = @"C:\JinraiFTPD\scripts";

    /// <summary>Tera Term 5 における ttpmacro.exe の既定実行ファイルパス。</summary>
    public const string DefaultTeraTermMacroExePath = @"C:\Program Files\teraterm5\ttpmacro.exe";

    /// <summary>Tera Term 秘密鍵認証時に getpassword で参照する既定の識別キー名。</summary>
    public const string DefaultTeraTermKeyPassEntryName = "jinraiftpd_ssh_key";

    /// <summary>Tera Term パスワード認証時に getpassword で参照する既定の識別キー名。</summary>
    public const string DefaultTeraTermPasswordEntryName = "jinraiftpd_ssh_pass";

    private static readonly Encoding Utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// [ResolveScriptFileEncoding] ファイル拡張子に応じた保存用 UTF-8 エンコーディング（.ps1 は BOM 付き、その他は BOM なし）を返します。
    /// </summary>
    /// <param name="fileName">保存対象のファイル名またはパス。</param>
    /// <returns>PowerShell スクリプト (.ps1) の場合は UTF-8 with BOM、それ以外は UTF-8 without BOM。</returns>
    public static Encoding ResolveScriptFileEncoding(string? fileName)
        => !string.IsNullOrWhiteSpace(fileName) &&
           fileName.Trim().EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
            ? Utf8WithBom
            : Utf8WithoutBom;

    /// <summary>
    /// [EncodeScriptFileBytes] スクリプトファイル内容を指定ファイル名に応じた UTF-8（.ps1 は BOM 付与）バイト列へエンコードします。
    /// </summary>
    /// <param name="fileName">保存対象のファイル名またはパス。</param>
    /// <param name="content">書き出すテキスト内容。</param>
    /// <returns>必要に応じた UTF-8 BOM 先頭バイトを含む UTF-8 バイト配列。</returns>
    public static byte[] EncodeScriptFileBytes(string? fileName, string content)
    {
        Encoding encoding = ResolveScriptFileEncoding(fileName);
        byte[] preamble = encoding.GetPreamble();
        byte[] body = encoding.GetBytes(content ?? string.Empty);
        if (preamble.Length == 0)
        {
            return body;
        }

        byte[] result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    /// <summary>
    /// [WriteScriptFileAsync] スクリプトファイル内容をストリームへ書き込みます（.ps1 は UTF-8 BOM 付き、.ttl 等は BOM なし）。
    /// </summary>
    /// <param name="stream">書き込み先のストリーム。</param>
    /// <param name="fileName">保存対象のファイル名またはパス。</param>
    /// <param name="content">書き出すテキスト内容。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期書き込みを表すタスク。</returns>
    public static async Task WriteScriptFileAsync(Stream stream, string? fileName, string content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = EncodeScriptFileBytes(fileName, content);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// [ResolveChallengeType] 指定テンプレートに対応する外部フックチャレンジ種別（dns-01 / http-01）を返します。
    /// </summary>
    /// <param name="templateKind">テンプレート識別子。</param>
    /// <param name="genericChallengeType">汎用テンプレート時に使用するチャレンジ種別。</param>
    /// <returns>"dns-01" または "http-01"。</returns>
    /// <remarks>
    /// 注意点：未知のテンプレート識別子が渡された場合は安全側の既定値として "dns-01" を返します。
    /// </remarks>
    public static string ResolveChallengeType(string? templateKind, string? genericChallengeType = "dns-01")
        => (templateKind ?? string.Empty).Trim() switch
        {
            AcmeHookTemplateKind.HttpRemoteTransfer => "http-01",
            AcmeHookTemplateKind.TeraTermHttp01 => "http-01",
            AcmeHookTemplateKind.GenericCustom when string.Equals(genericChallengeType?.Trim(), "http-01", StringComparison.OrdinalIgnoreCase) => "http-01",
            _ => "dns-01",
        };

    /// <summary>
    /// [BuildDeployPaths] サーバー配置先フォルダパスを正規化し、create / cleanup スクリプトパスとチャレンジ種別を自動生成します。
    /// </summary>
    /// <param name="deployDirectory">配置先フォルダパス（空白時は既定ディレクトリを使用）。</param>
    /// <param name="templateKind">選択中のテンプレート識別子。</param>
    /// <param name="genericChallengeType">汎用テンプレート時のチャレンジ種別。</param>
    /// <returns>正規化済みの <see cref="AcmeHookDeployPaths"/>。</returns>
    /// <remarks>
    /// 注意点：POSIX 絶対パス（/ 始まり）は / 区切りを維持し、Windows/UNC パスは \ 区切りで末尾区切り重複を除去します。
    /// </remarks>
    public static AcmeHookDeployPaths BuildDeployPaths(
        string? deployDirectory,
        string? templateKind,
        string? genericChallengeType = "dns-01")
    {
        string raw = string.IsNullOrWhiteSpace(deployDirectory)
            ? DefaultDeployDirectory
            : deployDirectory.Trim();

        bool isPosixRoot = raw.StartsWith('/');
        char sep = isPosixRoot ? '/' : '\\';
        string trimmed = isPosixRoot
            ? (raw == "/" ? "/" : raw.TrimEnd('/', '\\'))
            : raw.TrimEnd('\\', '/');

        string createPath = trimmed == "/"
            ? "/acme-create.ps1"
            : $"{trimmed}{sep}acme-create.ps1";
        string cleanupPath = trimmed == "/"
            ? "/acme-cleanup.ps1"
            : $"{trimmed}{sep}acme-cleanup.ps1";

        return new AcmeHookDeployPaths(
            CreateScriptPath: createPath,
            CleanupScriptPath: cleanupPath,
            ChallengeType: ResolveChallengeType(templateKind, genericChallengeType));
    }

    /// <summary>
    /// [Generate] 指定テンプレートと設定オプションに基づき、外部フック用 PowerShell / Tera Term マクロファイルを生成します。
    /// </summary>
    /// <param name="templateKind">生成対象のテンプレート識別子。</param>
    /// <param name="options">テンプレート用設定パラメーター（null 時は既定値を使用）。</param>
    /// <returns>生成ファイル一覧およびセキュリティ注意点を含む <see cref="AcmeHookScriptResult"/>。</returns>
    /// <remarks>
    /// 注意点：生パスワードは一切生成結果へ埋め込まず、<see cref="PasswordPlaceholder"/> のみを出力します。
    /// </remarks>
    public static AcmeHookScriptResult Generate(string? templateKind, AcmeHookScriptOptions? options = null)
    {
        AcmeHookScriptOptions opt = options ?? new AcmeHookScriptOptions();
        string normalizedTemplate = string.IsNullOrWhiteSpace(templateKind)
            ? AcmeHookTemplateKind.WindowsDns
            : templateKind.Trim();

        string challengeType = ResolveChallengeType(normalizedTemplate, opt.GenericChallengeType);
        IReadOnlyList<AcmeHookGeneratedFile> files = normalizedTemplate switch
        {
            AcmeHookTemplateKind.WindowsDns => GenerateWindowsDnsFiles(opt),
            AcmeHookTemplateKind.BindNsupdate => GenerateBindNsupdateFiles(opt),
            AcmeHookTemplateKind.HttpRemoteTransfer => GenerateHttpRemoteTransferFiles(opt),
            AcmeHookTemplateKind.TeraTermHttp01 => GenerateTeraTermHttp01Files(opt),
            AcmeHookTemplateKind.TeraTermDns01 => GenerateTeraTermDns01Files(opt),
            _ => GenerateGenericCustomFiles(opt, challengeType),
        };

        string notice = BuildSecurityNotice(normalizedTemplate, opt);
        return new AcmeHookScriptResult(normalizedTemplate, challengeType, files, notice);
    }

    /// <summary>
    /// [ValidateWizardStep1] ウィザード Step 1（CA ＆ 基本情報）の入力内容を検証します。
    /// </summary>
    /// <param name="provider">選択された ACME CA プロバイダ。</param>
    /// <param name="customDirectoryUrl">カスタム CA 選択時の Directory URL。</param>
    /// <param name="email">連絡先メールアドレス。</param>
    /// <param name="eabKid">ZeroSSL 用 EAB KID。</param>
    /// <param name="eabHmacKey">ZeroSSL 用 EAB HMAC Key。</param>
    /// <param name="domains">対象ドメイン一覧。</param>
    /// <param name="usage">証明書用途（Ftps / ManagementHttps / Both）。</param>
    /// <returns>検証結果を表す <see cref="AcmeValidationResult"/>。</returns>
    public static AcmeValidationResult ValidateWizardStep1(
        string? provider,
        string? customDirectoryUrl,
        string? email,
        string? eabKid,
        string? eabHmacKey,
        IReadOnlyList<string>? domains,
        string? usage)
    {
        var errors = new List<string>();
        string normalizedProvider = (provider ?? string.Empty).Trim();
        string resolvedUrl = TlsCertificateHelper.ResolveAcmeDirectoryUrl(normalizedProvider, customDirectoryUrl);
        if (string.IsNullOrWhiteSpace(resolvedUrl))
        {
            errors.Add("ACME CA プロバイダまたはカスタム Directory URL を正しく指定してください。");
        }
        else if (!Uri.TryCreate(resolvedUrl, UriKind.Absolute, out Uri? dirUri) ||
                 !string.Equals(dirUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("ACME Directory URL は https:// から始まる有効な URL を指定してください。");
        }

        if (string.Equals(normalizedProvider, "ZeroSSL", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(eabKid) || string.IsNullOrWhiteSpace(eabHmacKey))
            {
                errors.Add("ZeroSSL を利用する場合は EAB KID および EAB HMAC Key の両方が必須です。");
            }
        }

        if (usage?.Trim() is not ("Ftps" or "ManagementHttps" or "Both"))
        {
            errors.Add("証明書用途は Ftps / ManagementHttps / Both のいずれかを指定してください。");
        }

        string trimmedEmail = (email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedEmail) || !trimmedEmail.Contains('@') || !trimmedEmail.Contains('.'))
        {
            errors.Add("有効な連絡先メールアドレスを指定してください。");
        }

        List<string> cleanedDomains = (domains ?? [])
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (cleanedDomains.Count == 0)
        {
            errors.Add("証明書を取得するドメイン名を 1 つ以上指定してください。");
        }
        else
        {
            foreach (string domain in cleanedDomains)
            {
                if (!TlsCertificateHelper.IsValidDomainPattern(domain, out _))
                {
                    errors.Add($"不正なドメイン形式が含まれています: {domain}");
                }
            }
        }

        return new AcmeValidationResult(errors.Count == 0, errors);
    }

    /// <summary>
    /// [ValidateWizardStep2] ウィザード Step 2（認証方式の選択）の妥当性およびワイルドカードとの整合性を検証します。
    /// </summary>
    /// <param name="challengeType">選択されたチャレンジ方式。</param>
    /// <param name="domains">Step 1 で指定された対象ドメイン一覧。</param>
    /// <returns>検証結果を表す <see cref="AcmeValidationResult"/>。</returns>
    public static AcmeValidationResult ValidateWizardStep2(
        string? challengeType,
        IReadOnlyList<string>? domains)
    {
        var errors = new List<string>();
        string normalized = (challengeType ?? string.Empty).Trim();
        if (normalized is not ("Http01BuiltIn" or "Http01Webroot" or "Dns01Manual" or "ExternalHook"))
        {
            errors.Add("ドメイン認証(チャレンジ)方式を選択してください。");
            return new AcmeValidationResult(false, errors);
        }

        if (normalized is "Http01BuiltIn" or "Http01Webroot")
        {
            foreach (string domain in domains ?? [])
            {
                if (TlsCertificateHelper.IsValidDomainPattern(domain, out bool isWildcard) && isWildcard)
                {
                    errors.Add($"ワイルドカードドメイン ({domain}) は HTTP-01 では取得できません。DNS-01 手動または外部フックスクリプト(dns-01)を選択してください。");
                }
            }
        }

        return new AcmeValidationResult(errors.Count == 0, errors);
    }

    /// <summary>
    /// [ValidateWizardStep3] ウィザード Step 3（方式別の詳細設定）の入力内容を検証します。
    /// </summary>
    /// <param name="challengeType">選択されたチャレンジ方式。</param>
    /// <param name="config">方式別の詳細設定モデル。</param>
    /// <param name="domains">対象ドメイン一覧。</param>
    /// <returns>検証結果を表す <see cref="AcmeValidationResult"/>。</returns>
    public static AcmeValidationResult ValidateWizardStep3(
        string? challengeType,
        AcmeChallengeConfigModel? config,
        IReadOnlyList<string>? domains)
    {
        var errors = new List<string>();
        string normalized = (challengeType ?? string.Empty).Trim();
        AcmeChallengeConfigModel cfg = config ?? new AcmeChallengeConfigModel();

        switch (normalized)
        {
            case "Http01BuiltIn":
                if (cfg.HttpPort is < 1 or > 65_535)
                {
                    errors.Add("HTTP-01 内蔵待受ポートは 1 〜 65535 の範囲で指定してください。");
                }
                break;

            case "Http01Webroot":
                if (!cfg.UseReverseProxyOnly && string.IsNullOrWhiteSpace(cfg.WebrootPath))
                {
                    errors.Add("HTTP-01(Webroot / 共有フォルダ)では Webroot パスを指定するか、リバースプロキシ専用モードを有効にしてください。");
                }
                else if (!string.IsNullOrWhiteSpace(cfg.WebrootPath) && cfg.WebrootPath.Any(char.IsControl))
                {
                    errors.Add("Webroot パスに不正な制御文字が含まれています。");
                }
                break;

            case "Dns01Manual":
                break;

            case "ExternalHook":
                if (string.IsNullOrWhiteSpace(cfg.CreateScriptPath))
                {
                    errors.Add("外部フックスクリプト方式では認証開始フック (create) のパスを指定してください。サンプル生成ビルダーの「配置先パスをフック設定へ自動セット」も利用できます。");
                }
                else if (cfg.CreateScriptPath.Any(char.IsControl))
                {
                    errors.Add("認証開始フックパスに不正な制御文字が含まれています。");
                }

                if (!string.IsNullOrWhiteSpace(cfg.CleanupScriptPath) && cfg.CleanupScriptPath.Any(char.IsControl))
                {
                    errors.Add("クリーンアップフックパスに不正な制御文字が含まれています。");
                }

                if (cfg.HookChallengeType?.Trim() is not ("dns-01" or "http-01"))
                {
                    errors.Add("外部フックのチャレンジ種別は dns-01 または http-01 を指定してください。");
                }
                else if (string.Equals(cfg.HookChallengeType.Trim(), "http-01", StringComparison.Ordinal) &&
                         (domains ?? []).Any(d => TlsCertificateHelper.IsValidDomainPattern(d, out bool w) && w))
                {
                    errors.Add("ワイルドカードドメインを含む場合、外部フックのチャレンジ種別は dns-01 を指定してください。");
                }
                break;

            default:
                errors.Add("チャレンジ方式が選択されていません。");
                break;
        }

        return new AcmeValidationResult(errors.Count == 0, errors);
    }

    private static IReadOnlyList<AcmeHookGeneratedFile> GenerateWindowsDnsFiles(AcmeHookScriptOptions opt)
    {
        string dnsServer = Fallback(opt.DnsServer, "192.168.1.10");
        string dnsZone = Fallback(opt.DnsZone, "example.com").TrimEnd('.');

        string headerHelper =
            "$ErrorActionPreference = 'Stop'\n" +
            "$DnsServer = '" + EscapePsSingleQuote(dnsServer) + "'\n" +
            "$DnsZone   = '" + EscapePsSingleQuote(dnsZone) + "'\n" +
            "$Domain    = ($env:JINRAI_ACME_DOMAIN).Trim().TrimEnd('.')\n" +
            "$Value     = $env:JINRAI_ACME_VALUE\n" +
            "if ([string]::IsNullOrWhiteSpace($Domain) -or [string]::IsNullOrWhiteSpace($Value)) {\n" +
            "  throw 'JINRAI_ACME_DOMAIN / JINRAI_ACME_VALUE environment variables are not set.'\n" +
            "}\n" +
            "$RecordName = '_acme-challenge'\n" +
            "if ($Domain.Length -gt $DnsZone.Length -and $Domain.EndsWith(\".$DnsZone\", [System.StringComparison]::OrdinalIgnoreCase)) {\n" +
            "  $SubPart = $Domain.Substring(0, $Domain.Length - $DnsZone.Length - 1)\n" +
            "  $RecordName = \"_acme-challenge.$SubPart\"\n" +
            "}\n";

        string createPs1 =
            "# JinraiFTPD ACME External Hook (Create) - Windows DNS Server\n" +
            headerHelper +
            "Add-DnsServerResourceRecord -Txt -Name $RecordName -ZoneName $DnsZone -DescriptiveText $Value -ComputerName $DnsServer -TimeToLive ([TimeSpan]::FromSeconds(60))\n" +
            "Write-Output \"[JinraiFTPD] Added TXT $RecordName.$DnsZone on $DnsServer\"\n";

        string cleanupPs1 =
            "# JinraiFTPD ACME External Hook (Cleanup) - Windows DNS Server\n" +
            headerHelper +
            "Remove-DnsServerResourceRecord -ZoneName $DnsZone -RRType Txt -Name $RecordName -RecordData $Value -ComputerName $DnsServer -Force -ErrorAction SilentlyContinue\n" +
            "Write-Output \"[JinraiFTPD] Removed TXT $RecordName.$DnsZone on $DnsServer\"\n";

        return
        [
            new AcmeHookGeneratedFile("acme-create.ps1", "Windows DNS TXT レコード作成スクリプト (PowerShell)", createPs1),
            new AcmeHookGeneratedFile("acme-cleanup.ps1", "Windows DNS TXT レコード削除スクリプト (PowerShell)", cleanupPs1),
        ];
    }

    private static IReadOnlyList<AcmeHookGeneratedFile> GenerateBindNsupdateFiles(AcmeHookScriptOptions opt)
    {
        string dnsServer = Fallback(opt.DnsServer, "192.168.1.10");
        string dnsZone = Fallback(opt.DnsZone, "example.com").TrimEnd('.');
        string tsigKey = Fallback(opt.TsigKeyPath, @"C:\JinraiFTPD\keys\acme-tsig.key");
        string nsupdateExe = Fallback(opt.NsupdatePath, @"C:\Program Files\ISC BIND 9\bin\nsupdate.exe");

        string common =
            "$ErrorActionPreference = 'Stop'\n" +
            "$DnsServer   = '" + EscapePsSingleQuote(dnsServer) + "'\n" +
            "$DnsZone     = '" + EscapePsSingleQuote(dnsZone) + "'\n" +
            "$TsigKeyPath = '" + EscapePsSingleQuote(tsigKey) + "'\n" +
            "$NsupdateExe = '" + EscapePsSingleQuote(nsupdateExe) + "'\n" +
            "$Domain      = ($env:JINRAI_ACME_DOMAIN).Trim().TrimEnd('.')\n" +
            "$Value       = $env:JINRAI_ACME_VALUE\n" +
            "$RecordFqdn  = \"_acme-challenge.$Domain.\"\n";

        string createPs1 =
            "# JinraiFTPD ACME External Hook (Create) - BIND nsupdate\n" +
            common +
            "$commands = @\"\n" +
            "server $DnsServer\n" +
            "zone $DnsZone.\n" +
            "update add $RecordFqdn 60 TXT \"$Value\"\n" +
            "send\n" +
            "\"@\n" +
            "$commands | & $NsupdateExe -k $TsigKeyPath\n" +
            "if ($LASTEXITCODE -ne 0) { throw \"nsupdate failed with exit code $LASTEXITCODE\" }\n";

        string cleanupPs1 =
            "# JinraiFTPD ACME External Hook (Cleanup) - BIND nsupdate\n" +
            common +
            "$commands = @\"\n" +
            "server $DnsServer\n" +
            "zone $DnsZone.\n" +
            "update delete $RecordFqdn TXT \"$Value\"\n" +
            "send\n" +
            "\"@\n" +
            "$commands | & $NsupdateExe -k $TsigKeyPath\n" +
            "if ($LASTEXITCODE -ne 0) { throw \"nsupdate cleanup failed with exit code $LASTEXITCODE\" }\n";

        return
        [
            new AcmeHookGeneratedFile("acme-create.ps1", "BIND / nsupdate TXT レコード追加スクリプト (PowerShell)", createPs1),
            new AcmeHookGeneratedFile("acme-cleanup.ps1", "BIND / nsupdate TXT レコード削除スクリプト (PowerShell)", cleanupPs1),
        ];
    }

    private static IReadOnlyList<AcmeHookGeneratedFile> GenerateHttpRemoteTransferFiles(AcmeHookScriptOptions opt)
    {
        string method = string.Equals(opt.HttpTransferMethod?.Trim(), "Scp", StringComparison.OrdinalIgnoreCase)
            ? "Scp"
            : "Smb";
        string remoteTarget = Fallback(opt.RemoteWebrootPath, method == "Scp" ? "acme@192.168.1.20:/var/www/html" : @"\\web-pc\webroot");

        if (method == "Smb")
        {
            string createPs1 =
                "# JinraiFTPD ACME External Hook (Create) - HTTP-01 SMB Share\n" +
                "$ErrorActionPreference = 'Stop'\n" +
                "$Webroot = '" + EscapePsSingleQuote(remoteTarget) + "'\n" +
                "$Token   = $env:JINRAI_ACME_TOKEN\n" +
                "$Value   = $env:JINRAI_ACME_VALUE\n" +
                "$ChallengeDir = Join-Path $Webroot '.well-known\\acme-challenge'\n" +
                "New-Item -ItemType Directory -Path $ChallengeDir -Force | Out-Null\n" +
                "$TargetFile = Join-Path $ChallengeDir $Token\n" +
                "[System.IO.File]::WriteAllText($TargetFile, $Value, [System.Text.UTF8Encoding]::new($false))\n";

            string cleanupPs1 =
                "# JinraiFTPD ACME External Hook (Cleanup) - HTTP-01 SMB Share\n" +
                "$ErrorActionPreference = 'Stop'\n" +
                "$Webroot = '" + EscapePsSingleQuote(remoteTarget) + "'\n" +
                "$Token   = $env:JINRAI_ACME_TOKEN\n" +
                "$TargetFile = Join-Path (Join-Path $Webroot '.well-known\\acme-challenge') $Token\n" +
                "if (Test-Path -LiteralPath $TargetFile) { Remove-Item -LiteralPath $TargetFile -Force }\n";

            return
            [
                new AcmeHookGeneratedFile("acme-create.ps1", "HTTP-01 SMB 共有フォルダ検証ファイル配置スクリプト (PowerShell)", createPs1),
                new AcmeHookGeneratedFile("acme-cleanup.ps1", "HTTP-01 SMB 共有フォルダ検証ファイル削除スクリプト (PowerShell)", cleanupPs1),
            ];
        }

        string sshKey = Fallback(opt.ScpSshKeyPath, @"C:\JinraiFTPD\keys\id_ed25519");
        (string scpTargetHost, string scpTargetPath) = SplitScpTarget(remoteTarget);

        string scpCreatePs1 =
            "# JinraiFTPD ACME External Hook (Create) - HTTP-01 SCP Transfer\n" +
            "$ErrorActionPreference = 'Stop'\n" +
            "$RemoteHost    = '" + EscapePsSingleQuote(scpTargetHost) + "'\n" +
            "$RemoteWebroot = '" + EscapePsSingleQuote(scpTargetPath) + "'\n" +
            "$SshKeyPath    = '" + EscapePsSingleQuote(sshKey) + "'\n" +
            "$Token = $env:JINRAI_ACME_TOKEN\n" +
            "$Value = $env:JINRAI_ACME_VALUE\n" +
            "$TempFile = [System.IO.Path]::GetTempFileName()\n" +
            "try {\n" +
            "  [System.IO.File]::WriteAllText($TempFile, $Value, [System.Text.UTF8Encoding]::new($false))\n" +
            "  & ssh -i $SshKeyPath -o StrictHostKeyChecking=accept-new $RemoteHost \"mkdir -p '$RemoteWebroot/.well-known/acme-challenge'\"\n" +
            "  if ($LASTEXITCODE -ne 0) { throw \"ssh mkdir failed ($LASTEXITCODE)\" }\n" +
            "  & scp -i $SshKeyPath -o StrictHostKeyChecking=accept-new $TempFile \"${RemoteHost}:${RemoteWebroot}/.well-known/acme-challenge/${Token}\"\n" +
            "  if ($LASTEXITCODE -ne 0) { throw \"scp upload failed ($LASTEXITCODE)\" }\n" +
            "} finally {\n" +
            "  if (Test-Path -LiteralPath $TempFile) { Remove-Item -LiteralPath $TempFile -Force }\n" +
            "}\n";

        string scpCleanupPs1 =
            "# JinraiFTPD ACME External Hook (Cleanup) - HTTP-01 SCP Cleanup\n" +
            "$ErrorActionPreference = 'Stop'\n" +
            "$RemoteHost    = '" + EscapePsSingleQuote(scpTargetHost) + "'\n" +
            "$RemoteWebroot = '" + EscapePsSingleQuote(scpTargetPath) + "'\n" +
            "$SshKeyPath    = '" + EscapePsSingleQuote(sshKey) + "'\n" +
            "$Token = $env:JINRAI_ACME_TOKEN\n" +
            "& ssh -i $SshKeyPath -o StrictHostKeyChecking=accept-new $RemoteHost \"rm -f '$RemoteWebroot/.well-known/acme-challenge/$Token'\"\n" +
            "if ($LASTEXITCODE -ne 0) { throw \"ssh cleanup failed ($LASTEXITCODE)\" }\n";

        return
        [
            new AcmeHookGeneratedFile("acme-create.ps1", "HTTP-01 scp ファイル転送スクリプト (PowerShell)", scpCreatePs1),
            new AcmeHookGeneratedFile("acme-cleanup.ps1", "HTTP-01 SSH ファイル削除スクリプト (PowerShell)", scpCleanupPs1),
        ];
    }

    private static IReadOnlyList<AcmeHookGeneratedFile> GenerateTeraTermHttp01Files(AcmeHookScriptOptions opt)
    {
        string macroExe = Fallback(opt.TeraTermMacroExePath, DefaultTeraTermMacroExePath);
        string remoteWebroot = Fallback(opt.TeraTermRemoteWebrootPath, "/var/www/html").TrimEnd('/');
        if (string.IsNullOrEmpty(remoteWebroot)) remoteWebroot = "/";

        string createPs1 = BuildTeraTermWrapperPs1(macroExe, "acme-create.ttl", "Create (HTTP-01)");
        string cleanupPs1 = BuildTeraTermWrapperPs1(macroExe, "acme-cleanup.ttl", "Cleanup (HTTP-01)");
        string connectBlock = BuildTeraTermConnectBlock(opt);

        var createTtl = new StringBuilder();
        createTtl.AppendLine("; JinraiFTPD ACME HTTP-01 Create Macro (Tera Term)");
        createTtl.AppendLine("; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE");
        createTtl.AppendLine(connectBlock);
        createTtl.AppendLine("wait '$' '#'");
        createTtl.AppendLine($"challenge_dir = '{EscapeTtlSingleQuote(remoteWebroot)}/.well-known/acme-challenge'");
        createTtl.AppendLine("sprintf2 cmd \"mkdir -p '%s' && printf '%%s' '%s' > '%s/%s'\" challenge_dir param4 challenge_dir param3");
        createTtl.AppendLine("sendln cmd");
        createTtl.AppendLine("wait '$' '#'");
        createTtl.AppendLine("sendln 'exit'");
        createTtl.AppendLine("closett");
        createTtl.AppendLine("end");

        var cleanupTtl = new StringBuilder();
        cleanupTtl.AppendLine("; JinraiFTPD ACME HTTP-01 Cleanup Macro (Tera Term)");
        cleanupTtl.AppendLine("; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE");
        cleanupTtl.AppendLine(connectBlock);
        cleanupTtl.AppendLine("wait '$' '#'");
        cleanupTtl.AppendLine($"challenge_dir = '{EscapeTtlSingleQuote(remoteWebroot)}/.well-known/acme-challenge'");
        cleanupTtl.AppendLine("sprintf2 cmd \"rm -f '%s/%s'\" challenge_dir param3");
        cleanupTtl.AppendLine("sendln cmd");
        cleanupTtl.AppendLine("wait '$' '#'");
        cleanupTtl.AppendLine("sendln 'exit'");
        cleanupTtl.AppendLine("closett");
        cleanupTtl.AppendLine("end");

        return
        [
            new AcmeHookGeneratedFile("acme-create.ps1", "Tera Term マクロ呼び出しラッパー (Create / PowerShell)", createPs1),
            new AcmeHookGeneratedFile("acme-cleanup.ps1", "Tera Term マクロ呼び出しラッパー (Cleanup / PowerShell)", cleanupPs1),
            new AcmeHookGeneratedFile("acme-create.ttl", "別 Linux Web サーバー HTTP-01 配置用 Tera Term マクロ (.ttl)", createTtl.ToString()),
            new AcmeHookGeneratedFile("acme-cleanup.ttl", "別 Linux Web サーバー HTTP-01 削除用 Tera Term マクロ (.ttl)", cleanupTtl.ToString()),
        ];
    }

    private static IReadOnlyList<AcmeHookGeneratedFile> GenerateTeraTermDns01Files(AcmeHookScriptOptions opt)
    {
        string macroExe = Fallback(opt.TeraTermMacroExePath, DefaultTeraTermMacroExePath);
        string remoteTsig = opt.TeraTermRemoteTsigKeyPath?.Trim() ?? string.Empty;
        string nsupdateCmdPrefix = string.IsNullOrEmpty(remoteTsig)
            ? "nsupdate"
            : $"nsupdate -k '{EscapeTtlSingleQuote(remoteTsig)}'";

        string createPs1 = BuildTeraTermWrapperPs1(macroExe, "acme-create.ttl", "Create (DNS-01)");
        string cleanupPs1 = BuildTeraTermWrapperPs1(macroExe, "acme-cleanup.ttl", "Cleanup (DNS-01)");
        string connectBlock = BuildTeraTermConnectBlock(opt);

        var createTtl = new StringBuilder();
        createTtl.AppendLine("; JinraiFTPD ACME DNS-01 Create Macro (Tera Term + nsupdate)");
        createTtl.AppendLine("; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE");
        createTtl.AppendLine(connectBlock);
        createTtl.AppendLine("wait '$' '#'");
        createTtl.AppendLine("dq = '\"'");
        createTtl.AppendLine($"sprintf2 cmd \"printf 'update add _acme-challenge.%s. 60 TXT %s%s%s\\nsend\\n' | {nsupdateCmdPrefix}\" param2 dq param4 dq");
        createTtl.AppendLine("sendln cmd");
        createTtl.AppendLine("wait '$' '#'");
        createTtl.AppendLine("sendln 'exit'");
        createTtl.AppendLine("closett");
        createTtl.AppendLine("end");

        var cleanupTtl = new StringBuilder();
        cleanupTtl.AppendLine("; JinraiFTPD ACME DNS-01 Cleanup Macro (Tera Term + nsupdate)");
        cleanupTtl.AppendLine("; 引数: param2=JINRAI_ACME_DOMAIN, param3=JINRAI_ACME_TOKEN, param4=JINRAI_ACME_VALUE");
        cleanupTtl.AppendLine(connectBlock);
        cleanupTtl.AppendLine("wait '$' '#'");
        cleanupTtl.AppendLine("dq = '\"'");
        cleanupTtl.AppendLine($"sprintf2 cmd \"printf 'update delete _acme-challenge.%s. TXT %s%s%s\\nsend\\n' | {nsupdateCmdPrefix}\" param2 dq param4 dq");
        cleanupTtl.AppendLine("sendln cmd");
        cleanupTtl.AppendLine("wait '$' '#'");
        cleanupTtl.AppendLine("sendln 'exit'");
        cleanupTtl.AppendLine("closett");
        cleanupTtl.AppendLine("end");

        return
        [
            new AcmeHookGeneratedFile("acme-create.ps1", "Tera Term マクロ呼び出しラッパー (Create / PowerShell)", createPs1),
            new AcmeHookGeneratedFile("acme-cleanup.ps1", "Tera Term マクロ呼び出しラッパー (Cleanup / PowerShell)", cleanupPs1),
            new AcmeHookGeneratedFile("acme-create.ttl", "別 Linux DNS サーバー nsupdate 追加用 Tera Term マクロ (.ttl)", createTtl.ToString()),
            new AcmeHookGeneratedFile("acme-cleanup.ttl", "別 Linux DNS サーバー nsupdate 削除用 Tera Term マクロ (.ttl)", cleanupTtl.ToString()),
        ];
    }

    private static IReadOnlyList<AcmeHookGeneratedFile> GenerateGenericCustomFiles(
        AcmeHookScriptOptions opt,
        string challengeType)
    {
        string common =
            "$ErrorActionPreference = 'Stop'\n" +
            "$Domain        = $env:JINRAI_ACME_DOMAIN\n" +
            "$Token         = $env:JINRAI_ACME_TOKEN\n" +
            "$Value         = $env:JINRAI_ACME_VALUE\n" +
            "$ChallengeType = $env:JINRAI_ACME_CHALLENGE_TYPE\n" +
            $"# Expected challenge type: {challengeType}\n";

        string createPs1 =
            "# JinraiFTPD ACME External Hook (Create) - Generic Custom Template\n" +
            common +
            "Write-Output \"[JinraiFTPD] Create hook: type=$ChallengeType domain=$Domain token=$Token\"\n" +
            "# TODO: Implement external DNS API / Web server challenge provisioning logic here.\n";

        string cleanupPs1 =
            "# JinraiFTPD ACME External Hook (Cleanup) - Generic Custom Template\n" +
            common +
            "Write-Output \"[JinraiFTPD] Cleanup hook: type=$ChallengeType domain=$Domain token=$Token\"\n" +
            "# TODO: Implement challenge record / file cleanup logic here.\n";

        return
        [
            new AcmeHookGeneratedFile("acme-create.ps1", "汎用外部フック認証開始スクリプト (PowerShell)", createPs1),
            new AcmeHookGeneratedFile("acme-cleanup.ps1", "汎用外部フッククリーンアップスクリプト (PowerShell)", cleanupPs1),
        ];
    }

    private static string BuildTeraTermWrapperPs1(string macroExe, string ttlFileName, string phaseLabel)
    {
        return
            $"# JinraiFTPD ACME External Hook Wrapper - {phaseLabel} (Tera Term)\n" +
            "$ErrorActionPreference = 'Stop'\n" +
            "$TtpMacroCandidates = @(\n" +
            "  '" + EscapePsSingleQuote(macroExe) + "',\n" +
            "  'C:\\Program Files\\teraterm5\\ttpmacro.exe',\n" +
            "  'C:\\Program Files (x86)\\teraterm5\\ttpmacro.exe',\n" +
            "  'C:\\Program Files (x86)\\teraterm\\ttpmacro.exe'\n" +
            ") | Select-Object -Unique\n" +
            "$TtpMacro = $TtpMacroCandidates | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) } | Select-Object -First 1\n" +
            "if (-not $TtpMacro) {\n" +
            "  Write-Error \"ttpmacro.exe not found. Searched paths: $($TtpMacroCandidates -join ', ')\"\n" +
            "  exit 1\n" +
            "}\n" +
            "$TtlPath  = Join-Path $PSScriptRoot '" + EscapePsSingleQuote(ttlFileName) + "'\n" +
            "if (-not (Test-Path -LiteralPath $TtlPath)) { Write-Error \"Tera Term macro file not found: $TtlPath\"; exit 1 }\n" +
            "$Domain = [string]$env:JINRAI_ACME_DOMAIN\n" +
            "$Token  = [string]$env:JINRAI_ACME_TOKEN\n" +
            "$Value  = [string]$env:JINRAI_ACME_VALUE\n" +
            "$proc = Start-Process -FilePath $TtpMacro -ArgumentList @('/V', \"`\"$TtlPath`\"\", \"`\"$Domain`\"\", \"`\"$Token`\"\", \"`\"$Value`\"\") -Wait -PassThru -NoNewWindow\n" +
            "if ($proc.ExitCode -ne 0) {\n" +
            "  throw \"Tera Term macro ($TtlPath) failed with exit code $($proc.ExitCode).\"\n" +
            "}\n";
    }

    private static string BuildTeraTermConnectBlock(AcmeHookScriptOptions opt)
    {
        string host = Fallback(opt.TeraTermHost, "192.168.1.20");
        int port = Math.Clamp(opt.TeraTermPort, 1, 65_535);
        string user = Fallback(opt.TeraTermUsername, "acme");
        bool usePassword = string.Equals(opt.TeraTermAuthMode?.Trim(), "Password", StringComparison.OrdinalIgnoreCase);
        string passwdFile = (opt.TeraTermPasswordFilePath ?? string.Empty).Trim();

        if (usePassword)
        {
            if (!string.IsNullOrEmpty(passwdFile))
            {
                return string.Join(
                    Environment.NewLine,
                    $"passwdfile = '{EscapeTtlSingleQuote(passwdFile)}'",
                    $"getpassword passwdfile '{DefaultTeraTermPasswordEntryName}' keypass",
                    $"conn = '{EscapeTtlSingleQuote(host)}:{port} /ssh /2 /auth=password /user={EscapeTtlSingleQuote(user)} /passwd='",
                    "strconcat conn '\"'",
                    "strconcat conn keypass",
                    "strconcat conn '\"'",
                    "connect conn");
            }

            return $"connect '{EscapeTtlSingleQuote(host)}:{port} /ssh /2 /auth=password /user={EscapeTtlSingleQuote(user)} /passwd={PasswordPlaceholder}'";
        }

        string keyPath = Fallback(opt.TeraTermKeyFilePath, @"C:\JinraiFTPD\keys\id_ed25519");
        if (!string.IsNullOrEmpty(passwdFile))
        {
            return string.Join(
                Environment.NewLine,
                $"passwdfile = '{EscapeTtlSingleQuote(passwdFile)}'",
                $"getpassword passwdfile '{DefaultTeraTermKeyPassEntryName}' keypass",
                $"conn = '{EscapeTtlSingleQuote(host)}:{port} /ssh /2 /auth=publickey /user={EscapeTtlSingleQuote(user)} /keyfile=\"{EscapeTtlSingleQuote(keyPath)}\" /passwd='",
                "strconcat conn '\"'",
                "strconcat conn keypass",
                "strconcat conn '\"'",
                "connect conn");
        }

        return $"connect '{EscapeTtlSingleQuote(host)}:{port} /ssh /2 /auth=publickey /user={EscapeTtlSingleQuote(user)} /keyfile=\"{EscapeTtlSingleQuote(keyPath)}\"'";
    }

    private static string BuildSecurityNotice(string templateKind, AcmeHookScriptOptions opt)
    {
        bool isTeraTerm = templateKind is AcmeHookTemplateKind.TeraTermHttp01 or AcmeHookTemplateKind.TeraTermDns01;
        bool hasPasswdFile = !string.IsNullOrWhiteSpace(opt.TeraTermPasswordFilePath);
        bool usePassword = string.Equals(opt.TeraTermAuthMode?.Trim(), "Password", StringComparison.OrdinalIgnoreCase);

        if (isTeraTerm && usePassword)
        {
            return hasPasswdFile
                ? "セキュリティ注意: SSH パスワードは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスワードを登録し、スクリプトおよびパスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。"
                : $"セキュリティ警告: SSH パスワードは自動埋め込みせず {PasswordPlaceholder} として出力しています。スクリプトを配置先へ保存した後、管理者ご自身でプレースホルダーを実パスワードへ書き換え、配置フォルダ(.ttl/.ps1)の NTFS/ACL 権限をサービス実行アカウントのみに限定してください。公開鍵認証の利用を推奨します。";
        }

        if (isTeraTerm && hasPasswdFile)
        {
            return "セキュリティ注意: 秘密鍵のパスフレーズは Tera Term の getpassword により passwdfile へ暗号化保存して利用します。未作成の場合は初回のみ対話実行でパスフレーズを登録し、秘密鍵・スクリプト・パスワードファイルの NTFS/ACL 権限をサービス実行アカウントのみに限定してください。";
        }

        return "セキュリティ注意: スクリプトおよび秘密鍵・TSIG 鍵ファイルはサービス実行アカウントのみ読み取り可能なフォルダへ配置し、不要なアカウントからの参照を禁止してください。";
    }

    private static (string Host, string Path) SplitScpTarget(string rawTarget)
    {
        int idx = rawTarget.IndexOf(':');
        if (idx > 1 && idx + 1 < rawTarget.Length)
        {
            return (rawTarget[..idx], rawTarget[(idx + 1)..]);
        }

        return ("acme@192.168.1.20", rawTarget);
    }

    private static string Fallback(string? value, string defaultValue)
        => string.IsNullOrWhiteSpace(value) ? defaultValue : value.Trim();

    private static string EscapePsSingleQuote(string value)
        => value.Replace("'", "''", StringComparison.Ordinal);

    private static string EscapeTtlSingleQuote(string value)
        => value.Replace("'", "'#39'", StringComparison.Ordinal);
}

