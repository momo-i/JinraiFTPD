// ============================================================================
// ファイル名 : TlsCertificateRuntimeService.cs
// 機能概要   : 管理画面 HTTPS 証明書および FTPS 証明書のファイル反映・Kestrel 動的切替・初回フォールバック参照を担うサービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [RuntimeCertificateInspection] ランタイムに配置された FTPS / 管理画面 HTTPS TLS 証明書の存在・整合性・サムプリント検証結果を表します。
/// </summary>
/// <param name="Exists">証明書または秘密鍵ファイル（またはメモリ保持証明書）が存在する場合は <see langword="true"/>。</param>
/// <param name="IsCorrupted">ファイル欠損・形式破損・秘密鍵不一致がある場合は <see langword="true"/>。</param>
/// <param name="Thumbprint">正常読み込み時の証明書 SHA-256 サムプリント（破損・未存在時は <see langword="null"/>）。</param>
/// <param name="IsDefaultSystemSelfSigned">システム既定自己署名証明書（CN=JinraiFTPD 系）である場合は <see langword="true"/>。</param>
/// <param name="ThumbprintSha1">互換比較用の SHA-1 サムプリント（破損・未存在時は <see langword="null"/>）。</param>
public sealed record RuntimeCertificateInspection(
    bool Exists,
    bool IsCorrupted,
    string? Thumbprint,
    bool IsDefaultSystemSelfSigned,
    string? ThumbprintSha1 = null)
{
    /// <summary>
    /// [MatchesThumbprint] 指定されたサムプリント（SHA-256 64 桁または旧形式 SHA-1 40 桁）がランタイム証明書と一致するか判定します。
    /// </summary>
    /// <param name="expectedThumbprint">比較対象のサムプリント文字列。</param>
    /// <returns>一致する場合は <see langword="true"/>。</returns>
    public bool MatchesThumbprint(string? expectedThumbprint)
    {
        if (string.IsNullOrWhiteSpace(expectedThumbprint))
        {
            return false;
        }

        string normalized = expectedThumbprint.Trim();
        return (!string.IsNullOrWhiteSpace(Thumbprint) &&
                string.Equals(Thumbprint, normalized, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(ThumbprintSha1) &&
                string.Equals(ThumbprintSha1, normalized, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// [ManagementCertificateHolder] Kestrel 管理 HTTPS リスナーが現在使用する証明書をスレッドセーフに保持し動的更新可能にするホルダーです。
/// </summary>
public sealed class ManagementCertificateHolder
{
    private readonly Lock _sync = new();
    private X509Certificate2? _currentCertificate;

    /// <summary>
    /// [ManagementCertificateHolder] 初期証明書を指定してホルダーを初期化します。
    /// </summary>
    /// <param name="initialCertificate">起動時に読み込まれた初期管理用 HTTPS 証明書（任意）。</param>
    public ManagementCertificateHolder(X509Certificate2? initialCertificate = null)
    {
        _currentCertificate = initialCertificate;
    }

    /// <summary>
    /// [GetCertificate] 現在有効な管理 HTTPS 用 <see cref="X509Certificate2"/> を取得します。
    /// </summary>
    /// <returns>保持されている証明書インスタンス（未設定時は <see langword="null"/>）。</returns>
    public X509Certificate2? GetCertificate()
    {
        lock (_sync)
        {
            return _currentCertificate;
        }
    }

    /// <summary>
    /// [UpdateCertificate] Kestrel が新規 TLS ハンドシェイクで返す管理 HTTPS 証明書を即時差し替えます。
    /// </summary>
    /// <param name="newCertificate">新しく適用する <see cref="X509Certificate2"/>。</param>
    public void UpdateCertificate(X509Certificate2 newCertificate)
    {
        ArgumentNullException.ThrowIfNull(newCertificate);
        lock (_sync)
        {
            _currentCertificate = newCertificate;
        }
    }
}

/// <summary>
/// [TlsCertificateRuntimeService] DB 上で有効化された証明書を FTPS/管理画面ファイルおよび稼働中リスナーへ反映するサービスです。
/// </summary>
public sealed class TlsCertificateRuntimeService
{
    /// <summary>システム既定の自動フォールバック自己署名証明書に付与する表示名です。</summary>
    public const string DefaultSelfSignedDisplayName = "システム既定自己署名証明書";

    private readonly string _dataDirectory;
    private readonly ManagementCertificateHolder? _mgmtHolder;
    private readonly IServerSettingsRuntimeNotifier? _settingsNotifier;
    private readonly IDashboardTelemetryService? _telemetry;

    /// <summary>
    /// [TlsCertificateRuntimeService] 依存サービスを受け取ってインスタンスを初期化します。
    /// </summary>
    /// <param name="runtimeInfo">Host データディレクトリ情報。</param>
    /// <param name="mgmtHolder">管理 HTTPS 動的証明書ホルダー。</param>
    /// <param name="settingsNotifier">エンジン設定世代通知サービス。</param>
    /// <param name="telemetry">ダッシュボードテレメトリサービス。</param>
    public TlsCertificateRuntimeService(
        ManagementHostRuntimeInfo? runtimeInfo = null,
        ManagementCertificateHolder? mgmtHolder = null,
        IServerSettingsRuntimeNotifier? settingsNotifier = null,
        IDashboardTelemetryService? telemetry = null)
    {
        _dataDirectory = !string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory)
            ? runtimeInfo.DataDirectory
            : Path.Combine(AppContext.BaseDirectory, "data");
        _mgmtHolder = mgmtHolder;
        _settingsNotifier = settingsNotifier;
        _telemetry = telemetry;
    }

    /// <summary>
    /// [ApplyToRuntimeAsync] 適用対象に指定された証明書と秘密鍵を FTPS 用 DER / 管理 HTTPS 用 PFX へ反映します。
    /// </summary>
    /// <param name="entity">適用対象の証明書エンティティ。</param>
    /// <param name="targetUsage">適用用途（"Ftps" / "ManagementHttps" / "Both"）。</param>
    /// <param name="decryptedPrivateKeyPem">復号済みの PEM 秘密鍵文字列。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：秘密鍵内容はログ出力しません。管理 HTTPS は次回の新規 TLS 接続から即時新証明書が利用されます。
    /// </remarks>
    public async Task ApplyToRuntimeAsync(
        CertificateEntity entity,
        string targetUsage,
        string decryptedPrivateKeyPem,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        bool applyFtps = targetUsage is "Ftps" or "Both";
        bool applyMgmt = targetUsage is "ManagementHttps" or "Both";

        if (!applyFtps && !applyMgmt)
        {
            return;
        }

        if (!Directory.Exists(_dataDirectory))
        {
            Directory.CreateDirectory(_dataDirectory);
        }

        using X509Certificate2 certWithKey = X509Certificate2.CreateFromPem(entity.CertPem.Trim(), decryptedPrivateKeyPem.Trim());
        using AsymmetricAlgorithm? asymKey = (AsymmetricAlgorithm?)certWithKey.GetRSAPrivateKey()
            ?? certWithKey.GetECDsaPrivateKey();
        if (asymKey is null)
        {
            throw new InvalidOperationException("証明書に対応する秘密鍵を抽出できませんでした。");
        }

        if (applyFtps)
        {
            string certDerPath = Path.Combine(_dataDirectory, "ftps-cert.der");
            string keyDerPath = Path.Combine(_dataDirectory, "ftps-key.der");
            File.WriteAllBytes(certDerPath, certWithKey.Export(X509ContentType.Cert));
            File.WriteAllBytes(keyDerPath, asymKey.ExportPkcs8PrivateKey());
            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                $"FTPS 用 TLS 証明書をファイルへ反映しました（証明書='{entity.Name}'）。");
        }

        if (applyMgmt)
        {
            byte[] pfxBytes = certWithKey.Export(X509ContentType.Pfx);
            string pfxPath = Path.Combine(_dataDirectory, "management-https.pfx");
            File.WriteAllBytes(pfxPath, pfxBytes);
            X509Certificate2 reloaded = X509CertificateLoader.LoadPkcs12(pfxBytes, password: null);
            _mgmtHolder?.UpdateCertificate(reloaded);
            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                $"管理画面 HTTPS 用 TLS 証明書を更新しました（証明書='{entity.Name}'）。");
        }

        if (_settingsNotifier is not null && _settingsNotifier.GetCurrentSnapshot() is { } current)
        {
            await _settingsNotifier.NotifySettingsUpdatedAsync(current with { Generation = current.Generation + 1 }, ct);
        }
    }

    /// <summary>
    /// [ApplyDefaultSelfSignedFallbackAsync] 有効な代替証明書が存在しない場合にシステム既定の自己署名証明書を再生成し、FTPS／管理画面 HTTPS ランタイムへ動的反映します。
    /// </summary>
    /// <param name="targetUsage">フォールバック対象用途（"Ftps" / "ManagementHttps" / "Both"）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task ApplyDefaultSelfSignedFallbackAsync(string targetUsage, CancellationToken ct = default)
    {
        bool applyFtps = string.Equals(targetUsage, "Ftps", StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetUsage, "Both", StringComparison.OrdinalIgnoreCase);
        bool applyMgmt = string.Equals(targetUsage, "ManagementHttps", StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetUsage, "Both", StringComparison.OrdinalIgnoreCase);

        if (!applyFtps && !applyMgmt)
        {
            return;
        }

        if (!Directory.Exists(_dataDirectory))
        {
            Directory.CreateDirectory(_dataDirectory);
        }

        if (applyFtps)
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=JinraiFTPD", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            san.AddIpAddress(IPAddress.IPv6Loopback);
            san.AddDnsName("localhost");
            req.CertificateExtensions.Add(san.Build());

            using X509Certificate2 cert = req.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(2));

            string certDerPath = Path.Combine(_dataDirectory, "ftps-cert.der");
            string keyDerPath = Path.Combine(_dataDirectory, "ftps-key.der");
            File.WriteAllBytes(certDerPath, cert.Export(X509ContentType.Cert));
            File.WriteAllBytes(keyDerPath, rsa.ExportPkcs8PrivateKey());
            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                "FTPS 用 TLS 証明書をシステム既定自己署名証明書へ自動フォールバックしました。");
        }

        if (applyMgmt)
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=JinraiFTPD Management", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            san.AddIpAddress(IPAddress.IPv6Loopback);
            san.AddDnsName("localhost");
            req.CertificateExtensions.Add(san.Build());

            using X509Certificate2 cert = req.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(2));

            byte[] pfxBytes = cert.Export(X509ContentType.Pfx);
            string pfxPath = Path.Combine(_dataDirectory, "management-https.pfx");
            File.WriteAllBytes(pfxPath, pfxBytes);
            X509Certificate2 reloaded = X509CertificateLoader.LoadPkcs12(pfxBytes, password: null);
            _mgmtHolder?.UpdateCertificate(reloaded);
            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                "管理画面 HTTPS 用 TLS 証明書をシステム既定自己署名証明書へ自動フォールバックしました。");
        }

        if (_settingsNotifier is not null && _settingsNotifier.GetCurrentSnapshot() is { } current)
        {
            await _settingsNotifier.NotifySettingsUpdatedAsync(current with { Generation = current.Generation + 1 }, ct);
        }
    }

    /// <summary>
    /// [InspectRuntimeCertificate] データディレクトリまたは管理画面動的ホルダーに保持中の TLS 証明書および秘密鍵ファイルの存在・破損有無を検証します。
    /// </summary>
    /// <param name="usage">検査対象用途（"Ftps" または "ManagementHttps"）。</param>
    /// <returns><see cref="RuntimeCertificateInspection"/>。</returns>
    public RuntimeCertificateInspection InspectRuntimeCertificate(string usage)
    {
        if (string.Equals(usage, "Ftps", StringComparison.OrdinalIgnoreCase))
        {
            string certDerPath = Path.Combine(_dataDirectory, "ftps-cert.der");
            string keyDerPath = Path.Combine(_dataDirectory, "ftps-key.der");
            bool hasCert = File.Exists(certDerPath);
            bool hasKey = File.Exists(keyDerPath);
            if (!hasCert && !hasKey)
            {
                return new RuntimeCertificateInspection(false, false, null, false);
            }

            if (!hasCert || !hasKey)
            {
                return new RuntimeCertificateInspection(true, true, null, false);
            }

            try
            {
                using X509Certificate2 cert = X509CertificateLoader.LoadCertificateFromFile(certDerPath);
                byte[] keyDer = File.ReadAllBytes(keyDerPath);
                bool keyMatched = false;
                try
                {
                    using var rsa = RSA.Create();
                    rsa.ImportPkcs8PrivateKey(keyDer, out _);
                    using X509Certificate2 paired = cert.CopyWithPrivateKey(rsa);
                    keyMatched = paired.HasPrivateKey;
                }
                catch
                {
                    try
                    {
                        using var ecdsa = ECDsa.Create();
                        ecdsa.ImportPkcs8PrivateKey(keyDer, out _);
                        using X509Certificate2 paired = cert.CopyWithPrivateKey(ecdsa);
                        keyMatched = paired.HasPrivateKey;
                    }
                    catch
                    {
                        keyMatched = false;
                    }
                }

                return keyMatched
                    ? new RuntimeCertificateInspection(
                        true,
                        false,
                        cert.GetCertHashString(HashAlgorithmName.SHA256),
                        IsDefaultSystemSelfSigned(cert),
                        cert.Thumbprint)
                    : new RuntimeCertificateInspection(true, true, null, false);
            }
            catch
            {
                return new RuntimeCertificateInspection(true, true, null, false);
            }
        }

        if (string.Equals(usage, "ManagementHttps", StringComparison.OrdinalIgnoreCase))
        {
            string pfxPath = Path.Combine(_dataDirectory, "management-https.pfx");
            bool hasPfx = File.Exists(pfxPath);
            X509Certificate2? holderCert = _mgmtHolder?.GetCertificate();

            if (hasPfx)
            {
                try
                {
                    using X509Certificate2 diskCert = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password: null);
                    if (!diskCert.HasPrivateKey)
                    {
                        return new RuntimeCertificateInspection(true, true, null, false);
                    }

                    X509Certificate2 activeCert = holderCert ?? diskCert;
                    if (!activeCert.HasPrivateKey)
                    {
                        return new RuntimeCertificateInspection(true, true, null, false);
                    }

                    return new RuntimeCertificateInspection(
                        true,
                        false,
                        activeCert.GetCertHashString(HashAlgorithmName.SHA256),
                        IsDefaultSystemSelfSigned(activeCert),
                        activeCert.Thumbprint);
                }
                catch
                {
                    return new RuntimeCertificateInspection(true, true, null, false);
                }
            }

            if (holderCert is not null)
            {
                return holderCert.HasPrivateKey
                    ? new RuntimeCertificateInspection(
                        true,
                        false,
                        holderCert.GetCertHashString(HashAlgorithmName.SHA256),
                        IsDefaultSystemSelfSigned(holderCert),
                        holderCert.Thumbprint)
                    : new RuntimeCertificateInspection(true, true, null, false);
            }

            return new RuntimeCertificateInspection(false, false, null, false);
        }

        return new RuntimeCertificateInspection(false, false, null, false);
    }

    /// <summary>
    /// [IsDefaultSystemSelfSigned] 指定証明書がシステム既定の自動生成自己署名証明書（CN=JinraiFTPD 系）であるか判定します。
    /// </summary>
    private static bool IsDefaultSystemSelfSigned(X509Certificate2 cert)
        => !string.IsNullOrWhiteSpace(cert.Subject) &&
           string.Equals(cert.Subject.Trim(), cert.Issuer.Trim(), StringComparison.OrdinalIgnoreCase) &&
           cert.Subject.Contains("CN=JinraiFTPD", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [GetFallbackRuntimeCertificateInfo] DB 上に明示的アクティブ証明書が存在しない場合、起動時の自己署名証明書ファイル等からステータスカード情報を構築します。
    /// </summary>
    /// <param name="usage">取得対象用途（"Ftps" または "ManagementHttps"）。</param>
    /// <param name="nowUtc">現在時刻（UTC）。</param>
    /// <returns>構築された <see cref="ActiveCertificateCardDto"/>。該当ファイルが存在しない場合は <see langword="null"/>。</returns>
    public ActiveCertificateCardDto? GetFallbackRuntimeCertificateInfo(string usage, DateTimeOffset nowUtc)
    {
        try
        {
            if (string.Equals(usage, "ManagementHttps", StringComparison.OrdinalIgnoreCase))
            {
                X509Certificate2? loaded = _mgmtHolder?.GetCertificate();
                if (loaded is not null)
                {
                    return ToFallbackCard(loaded, usage, nowUtc);
                }

                string pfxPath = Path.Combine(_dataDirectory, "management-https.pfx");
                if (File.Exists(pfxPath))
                {
                    using X509Certificate2 fromDisk = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password: null);
                    return ToFallbackCard(fromDisk, usage, nowUtc);
                }

                return null;
            }

            if (string.Equals(usage, "Ftps", StringComparison.OrdinalIgnoreCase))
            {
                string derPath = Path.Combine(_dataDirectory, "ftps-cert.der");
                if (File.Exists(derPath))
                {
                    using X509Certificate2 fromDisk = X509CertificateLoader.LoadCertificateFromFile(derPath);
                    return ToFallbackCard(fromDisk, usage, nowUtc);
                }
            }
        }
        catch
        {
            // フォールバック読み取り失敗時は null とし UI 表示を継続
        }

        return null;
    }

    /// <summary>
    /// [ToFallbackCard] <see cref="X509Certificate2"/> から初回自己署名カード用 DTO を生成します。
    /// </summary>
    /// <param name="cert">読み込まれた X.509 証明書。</param>
    /// <param name="usage">用途文字列。</param>
    /// <param name="nowUtc">現在時刻（UTC）。</param>
    /// <returns><see cref="ActiveCertificateCardDto"/>。</returns>
    private static ActiveCertificateCardDto ToFallbackCard(X509Certificate2 cert, string usage, DateTimeOffset nowUtc)
    {
        CertificateMetadataPreview meta = TlsCertificateHelper.ExtractMetadata(cert);
        int remaining = TlsCertificateHelper.CalculateRemainingDays(meta.NotAfterUtc, nowUtc);
        string status = meta.NotAfterUtc <= nowUtc ? "Expired" : "Active";
        return new ActiveCertificateCardDto(
            CertificateId: null,
            Name: DefaultSelfSignedDisplayName,
            Usage: usage,
            SourceType: "SelfSignedDefault",
            Subject: meta.Subject,
            Issuer: meta.Issuer,
            Domains: meta.Domains,
            NotBeforeUtc: meta.NotBeforeUtc,
            NotAfterUtc: meta.NotAfterUtc,
            RemainingDays: remaining,
            Status: status,
            Thumbprint: meta.Thumbprint,
            IsFallbackSelfSigned: true);
    }
}

