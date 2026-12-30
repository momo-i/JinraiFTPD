// ============================================================================
// ファイル名 : TlsCertificateHelper.cs
// 機能概要   : TLS 証明書の PEM 解析・有効期限/状態算出・ACME 設定検証・失効理由コード変換・自動更新判定ユーティリティ
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-30
// ============================================================================

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace JinraiFTPD.Core;

/// <summary>
/// [CertificateMetadataPreview] PEM 証明書から抽出された X.509 メタデータのプレビュー情報を表します。
/// </summary>
/// <param name="Subject">証明書の Subject 識別名。</param>
/// <param name="Issuer">証明書の発行者識別名。</param>
/// <param name="CommonName">Subject から抽出した Common Name（CN）。</param>
/// <param name="Domains">SAN および CN から抽出した対象ドメイン・IP 一覧。</param>
/// <param name="NotBeforeUtc">有効期間開始日時（UTC）。</param>
/// <param name="NotAfterUtc">有効期間終了日時（UTC）。</param>
/// <param name="Thumbprint">SHA-256 フィンガープリント。</param>
/// <param name="IsSelfSigned">自己署名証明書かどうか。</param>
public sealed record CertificateMetadataPreview(
    string Subject,
    string Issuer,
    string CommonName,
    IReadOnlyList<string> Domains,
    DateTimeOffset NotBeforeUtc,
    DateTimeOffset NotAfterUtc,
    string Thumbprint,
    bool IsSelfSigned);

/// <summary>
/// [AcmeChallengeConfigModel] ACME v2 の 4 つのチャレンジ方式ごとの詳細設定を保持するモデルです。
/// </summary>
/// <param name="HttpPort">HTTP-01 内蔵待受方式で使用する HTTP 待ち受けポート（既定: 80）。</param>
/// <param name="WebrootPath">HTTP-01 Webroot 方式で使用するローカルパスまたは UNC 共有フォルダパス。</param>
/// <param name="UseReverseProxyOnly">リバースプロキシ経由の内蔵応答のみを使用する場合は <see langword="true"/>。</param>
/// <param name="CreateScriptPath">外部フックスクリプト方式の認証開始（create）スクリプト／実行ファイルパス。</param>
/// <param name="CleanupScriptPath">外部フックスクリプト方式のクリーンアップ（cleanup）スクリプト／実行ファイルパス。</param>
/// <param name="HookArguments">外部フックスクリプトへ渡す追加コマンドライン引数テンプレート。</param>
/// <param name="HookChallengeType">外部フックスクリプトが処理するチャレンジ種別（"dns-01" または "http-01"）。</param>
public sealed record AcmeChallengeConfigModel(
    int HttpPort = 80,
    string? WebrootPath = null,
    bool UseReverseProxyOnly = false,
    string? CreateScriptPath = null,
    string? CleanupScriptPath = null,
    string? HookArguments = null,
    string HookChallengeType = "dns-01");

/// <summary>
/// [AcmeValidationResult] ACME オーダー設定および PEM 検証の結果を表すレコードです。
/// </summary>
/// <param name="IsValid">検証成功時は <see langword="true"/>。</param>
/// <param name="Errors">検証エラーメッセージ一覧。</param>
public sealed record AcmeValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors);

/// <summary>
/// [TlsCertificateHelper] TLS 証明書メタデータの解析、ステータス算出、ACME v2 入力検証および自動更新判定を行う静的ヘルパークラスです。
/// </summary>
public static partial class TlsCertificateHelper
{
    /// <summary>Let's Encrypt 本番環境の ACME Directory URL。</summary>
    public const string LetsEncryptProductionDirectoryUrl = "https://acme-v02.api.letsencrypt.org/directory";

    /// <summary>Let's Encrypt ステージング環境の ACME Directory URL。</summary>
    public const string LetsEncryptStagingDirectoryUrl = "https://acme-staging-v02.api.letsencrypt.org/directory";

    /// <summary>ZeroSSL 本番環境の ACME Directory URL。</summary>
    public const string ZeroSslDirectoryUrl = "https://acme.zerossl.com/v2/DV90";

    /// <summary>
    /// [ResolveAcmeDirectoryUrl] 指定された CA プロバイダ種別およびカスタム URL から ACME v2 Directory URL を解決します。
    /// </summary>
    /// <param name="provider">プロバイダ識別子（"LetsEncrypt" / "LetsEncryptStaging" / "ZeroSSL" / "Custom"）。</param>
    /// <param name="customUrl">プロバイダが "Custom" の場合に使用する URL。</param>
    /// <returns>解決された ACME Directory URL。解決不能な場合は空文字列。</returns>
    /// <remarks>
    /// 注意点：未知のプロバイダ名が渡された場合は空文字列を返却します。
    /// </remarks>
    public static string ResolveAcmeDirectoryUrl(string? provider, string? customUrl = null)
    {
        return (provider ?? string.Empty).Trim() switch
        {
            "LetsEncrypt" => LetsEncryptProductionDirectoryUrl,
            "LetsEncryptStaging" => LetsEncryptStagingDirectoryUrl,
            "ZeroSSL" => ZeroSslDirectoryUrl,
            "Custom" => (customUrl ?? string.Empty).Trim(),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// [ParseCertificatePem] PEM 形式の公開証明書文字列を解析し、Subject・Issuer・SAN ドメイン・有効期限・Thumbprint を抽出します。
    /// </summary>
    /// <param name="certPem">PEM 形式の証明書文字列（チェーンを含む場合は先頭のリーフ証明書を使用）。</param>
    /// <returns>抽出された <see cref="CertificateMetadataPreview"/>。解析失敗時は <see langword="null"/>。</returns>
    /// <remarks>
    /// 注意点：秘密鍵は含まず公開証明書部分のみを読み込みます。
    /// </remarks>
    public static CertificateMetadataPreview? ParseCertificatePem(string? certPem)
    {
        if (string.IsNullOrWhiteSpace(certPem))
        {
            return null;
        }

        try
        {
            using X509Certificate2 cert = X509Certificate2.CreateFromPem(certPem.Trim());
            return ExtractMetadata(cert);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [ExtractMetadata] 読み込み済みの <see cref="X509Certificate2"/> から UI・DB 保存用のメタデータを抽出します。
    /// </summary>
    /// <param name="cert">解析対象の X.509 証明書インスタンス。</param>
    /// <returns>抽出された <see cref="CertificateMetadataPreview"/>。</returns>
    /// <remarks>
    /// 注意点：SAN が存在しない証明書の場合は CN をドメイン一覧のフォールバックとして使用します。
    /// </remarks>
    public static CertificateMetadataPreview ExtractMetadata(X509Certificate2 cert)
    {
        ArgumentNullException.ThrowIfNull(cert);

        string commonName = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false) ?? string.Empty;
        var domains = new List<string>();

        foreach (X509Extension ext in cert.Extensions)
        {
            if (ext is X509SubjectAlternativeNameExtension sanExt)
            {
                foreach (string dns in sanExt.EnumerateDnsNames())
                {
                    AddDistinctDomain(domains, dns);
                }

                foreach (IPAddress ip in sanExt.EnumerateIPAddresses())
                {
                    AddDistinctDomain(domains, ip.ToString());
                }
            }
        }

        if (domains.Count == 0 && !string.IsNullOrWhiteSpace(commonName))
        {
            AddDistinctDomain(domains, commonName);
        }

        string sha256Thumbprint = cert.GetCertHashString(HashAlgorithmName.SHA256);
        bool isSelfSigned = string.Equals(cert.Subject, cert.Issuer, StringComparison.OrdinalIgnoreCase);

        return new CertificateMetadataPreview(
            Subject: cert.Subject,
            Issuer: cert.Issuer,
            CommonName: commonName,
            Domains: domains,
            NotBeforeUtc: cert.NotBefore.ToUniversalTime(),
            NotAfterUtc: cert.NotAfter.ToUniversalTime(),
            Thumbprint: sha256Thumbprint,
            IsSelfSigned: isSelfSigned);
    }

    /// <summary>
    /// [VerifyCertificateAndKeyMatch] PEM 証明書と PEM 秘密鍵のペアが有効かつ整合しているかを検証します。
    /// </summary>
    /// <param name="certPem">PEM 形式の証明書文字列。</param>
    /// <param name="privateKeyPem">PEM 形式の秘密鍵文字列。</param>
    /// <returns>検証成否、エラーメッセージ、および抽出メタデータのタプル。</returns>
    /// <remarks>
    /// 注意点：RSA / ECDSA の秘密鍵のみを受理し、秘密鍵の不一致時はエラーメッセージを返却します。
    /// </remarks>
    public static (bool IsValid, string? ErrorMessage, CertificateMetadataPreview? Metadata) VerifyCertificateAndKeyMatch(
        string? certPem,
        string? privateKeyPem)
    {
        if (string.IsNullOrWhiteSpace(certPem) || string.IsNullOrWhiteSpace(privateKeyPem))
        {
            return (false, "証明書 PEM および秘密鍵 PEM の両方を入力してください。", null);
        }

        try
        {
            using X509Certificate2 certWithKey = X509Certificate2.CreateFromPem(certPem.Trim(), privateKeyPem.Trim());
            if (!certWithKey.HasPrivateKey)
            {
                return (false, "秘密鍵を証明書へ関連付けられませんでした。", null);
            }

            using AsymmetricAlgorithm? asymKey = (AsymmetricAlgorithm?)certWithKey.GetRSAPrivateKey()
                ?? certWithKey.GetECDsaPrivateKey();
            if (asymKey is null)
            {
                return (false, "対応していない秘密鍵形式です。RSA または ECDSA PKCS#8 を指定してください。", null);
            }

            return (true, null, ExtractMetadata(certWithKey));
        }
        catch (CryptographicException ex)
        {
            return (false, $"証明書または秘密鍵の形式が不正か、ペアが一致しません: {ex.Message}", null);
        }
        catch (Exception ex)
        {
            return (false, $"証明書と秘密鍵の検証に失敗しました: {ex.Message}", null);
        }
    }

    /// <summary>
    /// [NormalizeThumbprint] 証明書サムプリント文字列を大文字・コロン/ハイフン/空白なしへ正規化します。
    /// </summary>
    /// <param name="thumbprint">正規化対象のサムプリント文字列。</param>
    /// <returns>正規化済みのサムプリント文字列（未入力時は空文字）。</returns>
    public static string NormalizeThumbprint(string? thumbprint)
    {
        if (string.IsNullOrWhiteSpace(thumbprint))
        {
            return string.Empty;
        }

        return thumbprint.Trim()
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
    }

    /// <summary>
    /// [NormalizeChainPemThumbprints] PEM 文字列内の各証明書から重複を除いた SHA-256 サムプリント順序配列を返します。
    /// </summary>
    /// <param name="certPem">PEM 形式の証明書またはフルチェーン文字列。</param>
    /// <returns>重複除去済みの SHA-256 サムプリント一覧（解析不可時は空配列）。</returns>
    public static IReadOnlyList<string> NormalizeChainPemThumbprints(string? certPem)
    {
        if (string.IsNullOrWhiteSpace(certPem))
        {
            return [];
        }

        var collection = new X509Certificate2Collection();
        try
        {
            collection.ImportFromPem(certPem.Trim());
            var result = new List<string>(collection.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (X509Certificate2 c in collection)
            {
                string hash = c.GetCertHashString(HashAlgorithmName.SHA256);
                if (seen.Add(hash))
                {
                    result.Add(hash);
                }
            }

            return result;
        }
        catch
        {
            return [];
        }
        finally
        {
            foreach (X509Certificate2 c in collection)
            {
                c.Dispose();
            }
        }
    }

    /// <summary>
    /// [CountUniquePemCertificates] PEM 文字列に含まれる一意な X.509 証明書枚数（チェーン長）を返します。
    /// </summary>
    /// <param name="certPem">PEM 形式の証明書またはフルチェーン文字列。</param>
    /// <returns>一意な証明書の総枚数（解析不可時は 0）。</returns>
    public static int CountUniquePemCertificates(string? certPem)
        => NormalizeChainPemThumbprints(certPem).Count;

    /// <summary>
    /// [CalculateRemainingDays] 現在時刻から証明書の有効期限までの残日数を算出します。
    /// </summary>
    /// <param name="notAfterUtc">証明書の有効期限（UTC）。</param>
    /// <param name="nowUtc">基準とする現在時刻（UTC）。</param>
    /// <returns>有効期限までの日数（期限切れの場合は 0 または負値）。</returns>
    /// <remarks>
    /// 注意点：UI の警告色判定（30 日未満で警告・0 日以下で期限切れ）に使用します。
    /// </remarks>
    public static int CalculateRemainingDays(DateTimeOffset notAfterUtc, DateTimeOffset nowUtc)
        => (int)Math.Floor((notAfterUtc.ToUniversalTime() - nowUtc.ToUniversalTime()).TotalDays);

    /// <summary>
    /// [ComputeEffectiveStatus] 保存状態・有効期限・用途別適用フラグから証明書の現在の状態文字列を算出します。
    /// </summary>
    /// <param name="storedStatus">DB 上に保持されている状態値。</param>
    /// <param name="notAfterUtc">有効期限（UTC）。</param>
    /// <param name="isActiveForFtps">FTPS 用として適用中かどうか。</param>
    /// <param name="isActiveForManagement">管理画面 HTTPS 用として適用中かどうか。</param>
    /// <param name="nowUtc">基準とする現在時刻（UTC）。</param>
    /// <returns>"Revoked" / "PendingChallenge" / "Expired" / "Active" / "Inactive" のいずれか。</returns>
    /// <remarks>
    /// 注意点：失効済みおよびチャレンジ待機中は期限切れよりも優先して明示状態を維持します。
    /// </remarks>
    public static string ComputeEffectiveStatus(
        string? storedStatus,
        DateTimeOffset notAfterUtc,
        bool isActiveForFtps,
        bool isActiveForManagement,
        DateTimeOffset nowUtc)
    {
        string normalized = (storedStatus ?? string.Empty).Trim();
        if (string.Equals(normalized, "Revoked", StringComparison.OrdinalIgnoreCase))
        {
            return "Revoked";
        }

        if (string.Equals(normalized, "PendingChallenge", StringComparison.OrdinalIgnoreCase))
        {
            return "PendingChallenge";
        }

        if (notAfterUtc.ToUniversalTime() <= nowUtc.ToUniversalTime())
        {
            return "Expired";
        }

        return isActiveForFtps || isActiveForManagement ? "Active" : "Inactive";
    }

    /// <summary>
    /// [TryParseRevokeReason] RFC 5280 失効理由文字列または数値文字列を ACME revokeCert 用数値コードと正規名へ変換します。
    /// </summary>
    /// <param name="reasonInput">理由コード文字（"0","1","4","5"）または名称（"Unspecified","KeyCompromise","Superseded","CessationOfOperation"）。</param>
    /// <param name="reasonCode">出力：RFC 5280 CRLReason 数値コード。</param>
    /// <param name="canonicalName">出力：正規化された理由名称。</param>
    /// <returns>対応している理由コードの場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：未入力時は 0 (Unspecified) を既定とします。
    /// </remarks>
    public static bool TryParseRevokeReason(string? reasonInput, out int reasonCode, out string canonicalName)
    {
        if (string.IsNullOrWhiteSpace(reasonInput))
        {
            reasonCode = 0;
            canonicalName = "Unspecified";
            return true;
        }

        string trimmed = reasonInput.Trim();
        switch (trimmed.ToLowerInvariant())
        {
            case "0":
            case "unspecified":
                reasonCode = 0;
                canonicalName = "Unspecified";
                return true;
            case "1":
            case "keycompromise":
            case "key_compromise":
                reasonCode = 1;
                canonicalName = "KeyCompromise";
                return true;
            case "4":
            case "superseded":
                reasonCode = 4;
                canonicalName = "Superseded";
                return true;
            case "5":
            case "cessationofoperation":
            case "cessation_of_operation":
                reasonCode = 5;
                canonicalName = "CessationOfOperation";
                return true;
            default:
                reasonCode = 0;
                canonicalName = string.Empty;
                return false;
        }
    }

    /// <summary>
    /// [ValidateAcmeOrderRequest] ACME 証明書取得オーダーの全入力項目およびチャレンジ方式別設定を検証します。
    /// </summary>
    /// <param name="provider">ACME プロバイダ種別。</param>
    /// <param name="customDirectoryUrl">カスタム Directory URL。</param>
    /// <param name="email">アカウント連絡先メールアドレス。</param>
    /// <param name="eabKid">ZeroSSL 向け EAB KID。</param>
    /// <param name="eabHmacKey">ZeroSSL 向け EAB HMAC Key。</param>
    /// <param name="domains">取得対象のドメイン一覧。</param>
    /// <param name="usage">証明書用途（Ftps / ManagementHttps / Both）。</param>
    /// <param name="challengeType">チャレンジ方式（Http01BuiltIn / Http01Webroot / Dns01Manual / ExternalHook）。</param>
    /// <param name="config">チャレンジ方式別の詳細設定。</param>
    /// <param name="renewBeforeDays">自動更新を行う残日数閾値。</param>
    /// <returns>検証結果を表す <see cref="AcmeValidationResult"/>。</returns>
    /// <remarks>
    /// 注意点：ワイルドカードドメイン（<c>*.example.com</c>）は DNS-01 手動または外部フックスクリプト（dns-01）時のみ許可されます。
    /// </remarks>
    public static AcmeValidationResult ValidateAcmeOrderRequest(
        string? provider,
        string? customDirectoryUrl,
        string? email,
        string? eabKid,
        string? eabHmacKey,
        IReadOnlyList<string>? domains,
        string? usage,
        string? challengeType,
        AcmeChallengeConfigModel? config,
        int renewBeforeDays)
    {
        var errors = new List<string>();
        string normalizedProvider = (provider ?? string.Empty).Trim();
        string resolvedUrl = ResolveAcmeDirectoryUrl(normalizedProvider, customDirectoryUrl);
        if (string.IsNullOrWhiteSpace(resolvedUrl))
        {
            errors.Add("ACME CA プロバイダまたはカスタム Directory URL を正しく指定してください。");
        }
        else if (!Uri.TryCreate(resolvedUrl, UriKind.Absolute, out Uri? dirUri) ||
                 !string.Equals(dirUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("ACME Directory URL は https:// から始まる有効な URL を指定してください。");
        }

        string trimmedEmail = (email ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedEmail) || !trimmedEmail.Contains('@') || !trimmedEmail.Contains('.'))
        {
            errors.Add("有効な連絡先メールアドレスを指定してください。");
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

        string normalizedChallenge = (challengeType ?? string.Empty).Trim();
        bool isValidChallenge = normalizedChallenge is "Http01BuiltIn" or "Http01Webroot" or "Dns01Manual" or "ExternalHook";
        if (!isValidChallenge)
        {
            errors.Add("チャレンジ方式は Http01BuiltIn / Http01Webroot / Dns01Manual / ExternalHook のいずれかを指定してください。");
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
                if (!IsValidDomainPattern(domain, out bool isWildcard))
                {
                    errors.Add($"不正なドメイン形式が含まれています: {domain}");
                    continue;
                }

                if (isWildcard && normalizedChallenge is "Http01BuiltIn" or "Http01Webroot")
                {
                    errors.Add($"ワイルドカードドメイン ({domain}) は HTTP-01 では取得できません。DNS-01 手動または外部フック(dns-01)を選択してください。");
                }
            }
        }

        AcmeChallengeConfigModel cfg = config ?? new AcmeChallengeConfigModel();
        switch (normalizedChallenge)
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
                else if (!string.IsNullOrWhiteSpace(cfg.WebrootPath) && HasControlCharacters(cfg.WebrootPath))
                {
                    errors.Add("Webroot パスに不正な制御文字が含まれています。");
                }
                break;

            case "ExternalHook":
                if (string.IsNullOrWhiteSpace(cfg.CreateScriptPath))
                {
                    errors.Add("外部フックスクリプト方式では認証開始フック(create)の実行ファイル／スクリプトパスが必須です。");
                }
                else if (HasControlCharacters(cfg.CreateScriptPath))
                {
                    errors.Add("認証開始フックパスに不正な制御文字が含まれています。");
                }

                if (!string.IsNullOrWhiteSpace(cfg.CleanupScriptPath) && HasControlCharacters(cfg.CleanupScriptPath))
                {
                    errors.Add("クリーンアップフックパスに不正な制御文字が含まれています。");
                }

                if (cfg.HookChallengeType?.Trim() is not ("dns-01" or "http-01"))
                {
                    errors.Add("外部フックのチャレンジ種別は dns-01 または http-01 を指定してください。");
                }
                break;
        }

        if (renewBeforeDays is < 1 or > 90)
        {
            errors.Add("自動更新を実行する残日数は 1 〜 90 日の範囲で指定してください。");
        }

        return new AcmeValidationResult(errors.Count == 0, errors);
    }

    /// <summary>
    /// [IsEligibleForAutoRenew] バックグラウンド自動更新サービスの更新対象となる証明書かどうかを判定します。
    /// </summary>
    /// <param name="sourceType">取得方式（"Acme" / "Manual"）。</param>
    /// <param name="autoRenewEnabled">自動更新が有効かどうか。</param>
    /// <param name="status">現在の保存状態。</param>
    /// <param name="challengeType">ACME チャレンジ方式。</param>
    /// <param name="notAfterUtc">有効期限（UTC）。</param>
    /// <param name="renewBeforeDays">更新を実行する残日数閾値。</param>
    /// <param name="nowUtc">現在時刻（UTC）。</param>
    /// <returns>自動更新対象であれば <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：手動インポート証明書、失効済み（Revoked）、チャレンジ待機中（PendingChallenge）、および手動 DNS-01 は自動更新対象外です。
    /// </remarks>
    public static bool IsEligibleForAutoRenew(
        string? sourceType,
        bool autoRenewEnabled,
        string? status,
        string? challengeType,
        DateTimeOffset notAfterUtc,
        int renewBeforeDays,
        DateTimeOffset nowUtc)
    {
        if (!string.Equals(sourceType, "Acme", StringComparison.OrdinalIgnoreCase) || !autoRenewEnabled)
        {
            return false;
        }

        if (string.Equals(status, "Revoked", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "PendingChallenge", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(challengeType, "Dns01Manual", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int daysWindow = Math.Clamp(renewBeforeDays, 1, 90);
        return notAfterUtc.ToUniversalTime() <= nowUtc.ToUniversalTime().AddDays(daysWindow);
    }

    /// <summary>
    /// [ParseCommaSeparatedDomains] カンマまたは空白・改行区切りのドメイン文字列を正規化済み配列へ分割します。
    /// </summary>
    /// <param name="rawDomains">入力されたドメイン一覧文字列。</param>
    /// <returns>重複除去および小文字化済みのドメインリスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static IReadOnlyList<string> ParseCommaSeparatedDomains(string? rawDomains)
    {
        if (string.IsNullOrWhiteSpace(rawDomains))
        {
            return [];
        }

        return rawDomains
            .Split([',', ';', '\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => !string.IsNullOrEmpty(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// [FormatBind9TxtRecordLine] 単一の DNS-01 TXT チャレンジ情報を BIND9 ゾーンファイル追記用の FQDN 形式 1 行へ整形します。
    /// </summary>
    /// <param name="recordName">TXT レコード名（末尾ドット有無を問わず正規化されます）。</param>
    /// <param name="txtValue">TXT レコード値。</param>
    /// <param name="ttlSeconds">TTL 秒数（既定: 60 秒）。</param>
    /// <returns><c>_acme-challenge.example.com. 60 IN TXT "..."</c> 形式の文字列。</returns>
    /// <remarks>
    /// 注意点：<c>$ORIGIN</c> に依存しないよう末尾ドットを必ず 1 つ付与（重複除去）します。
    /// </remarks>
    public static string FormatBind9TxtRecordLine(string? recordName, string? txtValue, int ttlSeconds = 60)
    {
        string normalizedName = (recordName ?? string.Empty).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            return string.Empty;
        }

        int ttl = Math.Max(1, ttlSeconds);
        string escapedValue = (txtValue ?? string.Empty)
            .Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

        return $"{normalizedName}. {ttl} IN TXT \"{escapedValue}\"";
    }

    /// <summary>
    /// [FormatBind9TxtZoneBlock] 複数の DNS-01 TXT チャレンジ情報を BIND9 ゾーンファイルコピペ用の複数行テキストへ整形します。
    /// </summary>
    /// <param name="records">レコード名と TXT 値のタプル列挙。</param>
    /// <param name="ttlSeconds">TTL 秒数（既定: 60 秒）。</param>
    /// <returns>改行区切りの BIND9 ゾーンレコード文字列。</returns>
    public static string FormatBind9TxtZoneBlock(
        IEnumerable<(string RecordName, string TxtValue)>? records,
        int ttlSeconds = 60)
    {
        if (records is null)
        {
            return string.Empty;
        }

        List<string> lines = [];
        foreach ((string recordName, string txtValue) in records)
        {
            string line = FormatBind9TxtRecordLine(recordName, txtValue, ttlSeconds);
            if (!string.IsNullOrEmpty(line))
            {
                lines.Add(line);
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// [FormatDigVerifyCommand] 待機中の TXT レコード名一覧から反映確認用の <c>dig +short TXT</c> コマンド文字列を生成します。
    /// </summary>
    /// <param name="recordNames">TXT レコード名一覧。</param>
    /// <returns>重複除去された <c>dig +short TXT &lt;recordName&gt;</c> コマンド群。</returns>
    public static string FormatDigVerifyCommand(IEnumerable<string>? recordNames)
    {
        if (recordNames is null)
        {
            return string.Empty;
        }

        List<string> commands = recordNames
            .Select(n => (n ?? string.Empty).Trim().TrimEnd('.'))
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => $"dig +short TXT {n}")
            .ToList();

        return string.Join("\n", commands);
    }

    /// <summary>
    /// [IsValidDomainPattern] ドメイン名またはワイルドカードドメイン（*.example.com）として妥当な書式かを検証します。
    /// </summary>
    /// <param name="domain">検証対象のドメイン文字列。</param>
    /// <param name="isWildcard">出力：ワイルドカード指定である場合は <see langword="true"/>。</param>
    /// <returns>有効なドメイン形式であれば <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：IDN（日本語ドメイン等）は Punycode（ASCII 互換表現）へ変換した上でラベル構文を検証します。
    /// </remarks>
    public static bool IsValidDomainPattern(string domain, out bool isWildcard)
    {
        isWildcard = false;
        if (string.IsNullOrWhiteSpace(domain) || domain.Length > 253 || HasControlCharacters(domain))
        {
            return false;
        }

        string target = domain.Trim().TrimEnd('.');
        if (target.StartsWith("*.", StringComparison.Ordinal))
        {
            isWildcard = true;
            target = target[2..];
        }
        else if (target.Contains('*'))
        {
            return false;
        }

        try
        {
            var idn = new IdnMapping();
            string ascii = idn.GetAscii(target);
            if (!ascii.Contains('.'))
            {
                return false;
            }

            return DomainLabelPattern().IsMatch(ascii);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [AddDistinctDomain] 既存のドメイン一覧に重複がない場合のみドメインを追加します。
    /// </summary>
    /// <param name="domains">追加先のドメインリスト。</param>
    /// <param name="value">追加候補のドメイン名。</param>
    private static void AddDistinctDomain(List<string> domains, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        string trimmed = value.Trim();
        if (!domains.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
        {
            domains.Add(trimmed);
        }
    }

    /// <summary>
    /// [HasControlCharacters] 文字列内に ASCII 制御文字が含まれているかを判定します。
    /// </summary>
    /// <param name="value">判定対象文字列。</param>
    /// <returns>制御文字を含む場合は <see langword="true"/>。</returns>
    private static bool HasControlCharacters(string value)
        => value.Any(c => char.IsControl(c));

    [GeneratedRegex(@"^(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}$")]
    private static partial Regex DomainLabelPattern();
}

