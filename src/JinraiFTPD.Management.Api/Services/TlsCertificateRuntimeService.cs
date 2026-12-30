// ============================================================================
// ファイル名 : TlsCertificateRuntimeService.cs
// 機能概要   : 管理画面 HTTPS 証明書および FTPS 証明書のファイル反映・Kestrel 動的切替・初回フォールバック参照を担うサービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-30
// ============================================================================

using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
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
/// <param name="ChainCount">ランタイム出力に含まれる一意な証明書枚数（チェーン長）。</param>
/// <param name="HasChainFile">FTPS ランタイムにおいて有効な <c>ftps-cert-chain.pem</c> が存在する場合は <see langword="true"/>。</param>
public sealed record RuntimeCertificateInspection(
    bool Exists,
    bool IsCorrupted,
    string? Thumbprint,
    bool IsDefaultSystemSelfSigned,
    string? ThumbprintSha1 = null,
    int ChainCount = 1,
    bool HasChainFile = true)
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
/// [ManagementTlsPolicyHolder] Kestrel 管理 HTTPS リスナーが許可する TLS プロトコルバージョンをスレッドセーフに保持し動的更新するホルダーです。
/// </summary>
public sealed class ManagementTlsPolicyHolder
{
    private int _allowedProtocols = (int)(SslProtocols.Tls12 | SslProtocols.Tls13);

    /// <summary>
    /// [ManagementTlsPolicyHolder] 初期 TLS ポリシー文字列を指定してホルダーを初期化します。
    /// </summary>
    /// <param name="initialPolicy">サーバー設定の <c>TlsVersionPolicy</c>（既定値は <c>"Tls12And13"</c>）。</param>
    public ManagementTlsPolicyHolder(string? initialPolicy = null)
    {
        UpdatePolicy(initialPolicy);
    }

    /// <summary>
    /// [ResolveAllowedProtocols] 設定文字列を安全な <see cref="SslProtocols"/> 値へ変換します。TLS 1.0/1.1 や <c>None</c> は決して許可しません。
    /// </summary>
    /// <param name="tlsVersionPolicy">サーバー設定の <c>TlsVersionPolicy</c> 文字列。</param>
    /// <returns><c>Tls13Only</c> の場合は <see cref="SslProtocols.Tls13"/>、それ以外は <c>SslProtocols.Tls12 | SslProtocols.Tls13</c>。</returns>
    public static SslProtocols ResolveAllowedProtocols(string? tlsVersionPolicy)
    {
        if (string.Equals(tlsVersionPolicy?.Trim(), "Tls13Only", StringComparison.OrdinalIgnoreCase))
        {
            return SslProtocols.Tls13;
        }

        return SslProtocols.Tls12 | SslProtocols.Tls13;
    }

    /// <summary>
    /// [GetAllowedProtocols] 現在有効な許可 <see cref="SslProtocols"/> を取得します。
    /// </summary>
    /// <returns>許可されている TLS プロトコルフラグ。</returns>
    public SslProtocols GetAllowedProtocols() => (SslProtocols)Volatile.Read(ref _allowedProtocols);

    /// <summary>
    /// [UpdatePolicy] サーバー設定の <c>TlsVersionPolicy</c> 変更を次回 TLS ハンドシェイクから即時反映します。
    /// </summary>
    /// <param name="tlsVersionPolicy">更新後の <c>TlsVersionPolicy</c> 文字列。</param>
    public void UpdatePolicy(string? tlsVersionPolicy)
    {
        SslProtocols resolved = ResolveAllowedProtocols(tlsVersionPolicy);
        Volatile.Write(ref _allowedProtocols, (int)resolved);
    }
}

/// <summary>
/// [ManagementCertificateHolder] Kestrel 管理 HTTPS リスナーが現在使用する証明書と中間チェーンコンテキストをスレッドセーフに保持し動的更新可能にするホルダーです。
/// </summary>
public sealed class ManagementCertificateHolder
{
    private readonly Lock _sync = new();
    private X509Certificate2? _currentCertificate;
    private X509Certificate2Collection? _intermediates;
    private SslStreamCertificateContext? _certificateContext;

    /// <summary>
    /// [ManagementCertificateHolder] 初期証明書および任意の中間証明書群を指定してホルダーを初期化します。
    /// </summary>
    /// <param name="initialCertificate">起動時に読み込まれた初期管理用 HTTPS 証明書（任意）。</param>
    /// <param name="intermediates">中間証明書コレクション（任意）。</param>
    public ManagementCertificateHolder(
        X509Certificate2? initialCertificate = null,
        X509Certificate2Collection? intermediates = null)
    {
        if (initialCertificate is not null)
        {
            _currentCertificate = initialCertificate;
            _intermediates = intermediates;
            _certificateContext = TryCreateCertificateContext(initialCertificate, intermediates);
        }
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
    /// [GetServerCertificateContext] 中間証明書チェーンを含む Kestrel 用 <see cref="SslStreamCertificateContext"/> を取得します。
    /// </summary>
    /// <returns>保持されている証明書コンテキスト（未構築時は <see langword="null"/>）。</returns>
    public SslStreamCertificateContext? GetServerCertificateContext()
    {
        lock (_sync)
        {
            return _certificateContext;
        }
    }

    /// <summary>
    /// [GetIntermediateCount] 現在メモリ上で保持している中間証明書枚数を返します。
    /// </summary>
    /// <returns>中間証明書件数（未保持時は 0）。</returns>
    public int GetIntermediateCount()
    {
        lock (_sync)
        {
            return _intermediates?.Count ?? 0;
        }
    }

    /// <summary>
    /// [UpdateCertificate] Kestrel が新規 TLS ハンドシェイクで返す管理 HTTPS 証明書を即時差し替えます。
    /// </summary>
    /// <param name="newCertificate">新しく適用する <see cref="X509Certificate2"/>。</param>
    /// <param name="intermediates">同時に配信する中間証明書コレクション（任意）。</param>
    public void UpdateCertificate(X509Certificate2 newCertificate, X509Certificate2Collection? intermediates = null)
    {
        ArgumentNullException.ThrowIfNull(newCertificate);
        SslStreamCertificateContext? ctx = TryCreateCertificateContext(newCertificate, intermediates);
        lock (_sync)
        {
            _currentCertificate = newCertificate;
            _intermediates = intermediates;
            _certificateContext = ctx;
        }
    }

    /// <summary>
    /// [LoadPfxCollectionForKestrel] Windows Schannel の TLS 1.3 要件（<c>EphemeralKeySet</c> 回避）に配慮して PFX ファイルからリーフ証明書と中間証明書を読み込みます。
    /// </summary>
    /// <param name="pfxPath">PFX ファイルパス。</param>
    /// <returns>秘密鍵付きリーフ証明書と中間証明書コレクションのタプル。</returns>
    public static (X509Certificate2 Leaf, X509Certificate2Collection Intermediates) LoadPfxCollectionForKestrel(string pfxPath)
    {
        string fullPath = Path.GetFullPath(pfxPath);
        X509Certificate2Collection loaded = LoadPkcs12CollectionWithFallback(
            flags => X509CertificateLoader.LoadPkcs12CollectionFromFile(fullPath, password: null, flags));
        return SplitLeafAndIntermediates(loaded);
    }

    /// <summary>
    /// [LoadPfxBytesForKestrel] Windows Schannel の TLS 1.3 要件（<c>EphemeralKeySet</c> 回避）に配慮して PFX バイト列からリーフ証明書と中間証明書を読み込みます。
    /// </summary>
    /// <param name="pfxBytes">PFX バイト配列。</param>
    /// <returns>秘密鍵付きリーフ証明書と中間証明書コレクションのタプル。</returns>
    public static (X509Certificate2 Leaf, X509Certificate2Collection Intermediates) LoadPfxBytesForKestrel(byte[] pfxBytes)
    {
        ArgumentNullException.ThrowIfNull(pfxBytes);
        X509Certificate2Collection loaded = LoadPkcs12CollectionWithFallback(
            flags => X509CertificateLoader.LoadPkcs12Collection(pfxBytes, password: null, flags));
        return SplitLeafAndIntermediates(loaded);
    }

    /// <summary>
    /// [LoadPkcs12CollectionWithFallback] OS ごとの適切な <see cref="X509KeyStorageFlags"/> で PKCS#12 コレクションを読み込みます。
    /// </summary>
    /// <param name="loader">ストレージフラグを受け取る読み込みデリゲート。</param>
    /// <returns>読み込まれた証明書コレクション。</returns>
    private static X509Certificate2Collection LoadPkcs12CollectionWithFallback(
        Func<X509KeyStorageFlags, X509Certificate2Collection> loader)
    {
        if (!OperatingSystem.IsWindows())
        {
            return loader(X509KeyStorageFlags.DefaultKeySet);
        }

        // Windows Schannel は EphemeralKeySet だと TLS 1.3 を無効化するため、永続キーセットを使用する
        try
        {
            return loader(X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
        }
        catch (CryptographicException)
        {
            return loader(X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);
        }
    }

    /// <summary>
    /// [SplitLeafAndIntermediates] PFX コレクションから秘密鍵付きリーフ証明書とそれ以外の中間証明書群を分離します。
    /// </summary>
    /// <param name="collection">PKCS#12 から読み込まれた全証明書コレクション。</param>
    /// <returns>リーフ証明書と中間証明書コレクション。</returns>
    private static (X509Certificate2 Leaf, X509Certificate2Collection Intermediates) SplitLeafAndIntermediates(
        X509Certificate2Collection collection)
    {
        X509Certificate2? leaf = null;
        foreach (X509Certificate2 c in collection)
        {
            if (c.HasPrivateKey)
            {
                leaf = c;
                break;
            }
        }

        leaf ??= collection.Count > 0
            ? collection[0]
            : throw new InvalidOperationException("PFX ファイルに証明書が含まれていません。");

        var intermediates = new X509Certificate2Collection();
        string leafHash = leaf.GetCertHashString(HashAlgorithmName.SHA256);
        foreach (X509Certificate2 c in collection)
        {
            if (!ReferenceEquals(c, leaf)
                && !string.Equals(c.GetCertHashString(HashAlgorithmName.SHA256), leafHash, StringComparison.OrdinalIgnoreCase))
            {
                intermediates.Add(c);
            }
        }

        return (leaf, intermediates);
    }

    /// <summary>
    /// [TryCreateCertificateContext] リーフ証明書と中間証明書群から <see cref="SslStreamCertificateContext"/> の構築を試みます。
    /// </summary>
    /// <param name="leaf">秘密鍵付きリーフ証明書。</param>
    /// <param name="intermediates">中間証明書コレクション（任意）。</param>
    /// <returns>構築成功時はコンテキスト、失敗時は <see langword="null"/>。</returns>
    private static SslStreamCertificateContext? TryCreateCertificateContext(
        X509Certificate2 leaf,
        X509Certificate2Collection? intermediates)
    {
        if (!leaf.HasPrivateKey)
        {
            return null;
        }

        try
        {
            return SslStreamCertificateContext.Create(
                leaf,
                additionalCertificates: intermediates is { Count: > 0 } ? intermediates : null,
                offline: true);
        }
        catch
        {
            return null;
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

        X509Certificate2Collection parsedChain = ExtractCertificateChain(entity.CertPem);
        try
        {
            if (applyFtps)
            {
                string certDerPath = Path.Combine(_dataDirectory, "ftps-cert.der");
                string certChainPemPath = Path.Combine(_dataDirectory, "ftps-cert-chain.pem");
                string keyDerPath = Path.Combine(_dataDirectory, "ftps-key.der");
                File.WriteAllBytes(certDerPath, certWithKey.Export(X509ContentType.Cert));
                File.WriteAllText(certChainPemPath, BuildFullChainPem(certWithKey, parsedChain), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.WriteAllBytes(keyDerPath, asymKey.ExportPkcs8PrivateKey());
                _telemetry?.AppendLog(
                    JinraiFtpdLogLevel.Notice,
                    "TLS",
                    $"FTPS 用 TLS 証明書をファイルへ反映しました。証明書: '{entity.Name}' (チェーン件数: {CountUniqueChainCertificates(certWithKey, parsedChain)})");
            }

            if (applyMgmt)
            {
                byte[] pfxBytes = ExportPfxWithChain(certWithKey, parsedChain);
                string pfxPath = Path.Combine(_dataDirectory, "management-https.pfx");
                File.WriteAllBytes(pfxPath, pfxBytes);
                (X509Certificate2 reloaded, X509Certificate2Collection intermediates) =
                    ManagementCertificateHolder.LoadPfxBytesForKestrel(pfxBytes);
                _mgmtHolder?.UpdateCertificate(reloaded, intermediates);
                _telemetry?.AppendLog(
                    JinraiFtpdLogLevel.Notice,
                    "TLS",
                    $"管理画面 HTTPS 用 TLS 証明書を更新しました。証明書: '{entity.Name}'");
            }
        }
        finally
        {
            foreach (X509Certificate2 c in parsedChain)
            {
                c.Dispose();
            }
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
            string certChainPemPath = Path.Combine(_dataDirectory, "ftps-cert-chain.pem");
            string keyDerPath = Path.Combine(_dataDirectory, "ftps-key.der");
            File.WriteAllBytes(certDerPath, cert.Export(X509ContentType.Cert));
            File.WriteAllText(certChainPemPath, cert.ExportCertificatePem() + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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
            (X509Certificate2 reloaded, X509Certificate2Collection intermediates) =
                ManagementCertificateHolder.LoadPfxBytesForKestrel(pfxBytes);
            _mgmtHolder?.UpdateCertificate(reloaded, intermediates);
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

                if (!keyMatched)
                {
                    return new RuntimeCertificateInspection(true, true, null, false, ChainCount: 0, HasChainFile: false);
                }

                string leafSha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);
                string chainPemPath = Path.Combine(_dataDirectory, "ftps-cert-chain.pem");
                bool hasValidChainFile = false;
                int chainCount = 1;
                if (File.Exists(chainPemPath))
                {
                    try
                    {
                        string chainText = File.ReadAllText(chainPemPath, Encoding.UTF8);
                        IReadOnlyList<string> chainHashes = TlsCertificateHelper.NormalizeChainPemThumbprints(chainText);
                        if (chainHashes.Count > 0 && string.Equals(chainHashes[0], leafSha256, StringComparison.OrdinalIgnoreCase))
                        {
                            hasValidChainFile = true;
                            chainCount = chainHashes.Count;
                        }
                    }
                    catch
                    {
                        hasValidChainFile = false;
                        chainCount = 1;
                    }
                }

                return new RuntimeCertificateInspection(
                    true,
                    false,
                    leafSha256,
                    IsDefaultSystemSelfSigned(cert),
                    cert.Thumbprint,
                    ChainCount: chainCount,
                    HasChainFile: hasValidChainFile);
            }
            catch
            {
                return new RuntimeCertificateInspection(true, true, null, false, ChainCount: 0, HasChainFile: false);
            }
        }

        if (string.Equals(usage, "ManagementHttps", StringComparison.OrdinalIgnoreCase))
        {
            string pfxPath = Path.Combine(_dataDirectory, "management-https.pfx");
            bool hasPfx = File.Exists(pfxPath);
            X509Certificate2? holderCert = _mgmtHolder?.GetCertificate();

            if (hasPfx)
            {
                X509Certificate2Collection? diskCollection = null;
                try
                {
                    diskCollection = X509CertificateLoader.LoadPkcs12CollectionFromFile(pfxPath, password: null);
                    X509Certificate2? diskCert = null;
                    var seenDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (X509Certificate2 c in diskCollection)
                    {
                        seenDisk.Add(c.GetCertHashString(HashAlgorithmName.SHA256));
                        if (diskCert is null && c.HasPrivateKey)
                        {
                            diskCert = c;
                        }
                    }

                    if (diskCert is null || !diskCert.HasPrivateKey)
                    {
                        return new RuntimeCertificateInspection(true, true, null, false, ChainCount: 0, HasChainFile: false);
                    }

                    X509Certificate2 activeCert = holderCert ?? diskCert;
                    if (!activeCert.HasPrivateKey)
                    {
                        return new RuntimeCertificateInspection(true, true, null, false, ChainCount: 0, HasChainFile: false);
                    }

                    int diskChainCount = Math.Max(1, seenDisk.Count);
                    int effectiveChainCount = holderCert is not null
                        ? Math.Min(diskChainCount, 1 + _mgmtHolder!.GetIntermediateCount())
                        : diskChainCount;

                    return new RuntimeCertificateInspection(
                        true,
                        false,
                        activeCert.GetCertHashString(HashAlgorithmName.SHA256),
                        IsDefaultSystemSelfSigned(activeCert),
                        activeCert.Thumbprint,
                        ChainCount: effectiveChainCount,
                        HasChainFile: true);
                }
                catch
                {
                    return new RuntimeCertificateInspection(true, true, null, false, ChainCount: 0, HasChainFile: false);
                }
                finally
                {
                    if (diskCollection is not null)
                    {
                        foreach (X509Certificate2 c in diskCollection)
                        {
                            c.Dispose();
                        }
                    }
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
                        holderCert.Thumbprint,
                        ChainCount: 1 + _mgmtHolder!.GetIntermediateCount(),
                        HasChainFile: true)
                    : new RuntimeCertificateInspection(true, true, null, false, ChainCount: 0, HasChainFile: false);
            }

            return new RuntimeCertificateInspection(false, false, null, false, ChainCount: 0, HasChainFile: false);
        }

        return new RuntimeCertificateInspection(false, false, null, false);
    }

    /// <summary>
    /// [ExtractCertificateChain] PEM 文字列からすべての X.509 証明書（リーフおよび中間／ルート）を抽出します。
    /// </summary>
    /// <param name="certPem">PEM 形式の証明書またはフルチェーン文字列。</param>
    /// <returns>抽出された証明書コレクション。呼び出し元で各要素を破棄してください。</returns>
    internal static X509Certificate2Collection ExtractCertificateChain(string certPem)
    {
        var collection = new X509Certificate2Collection();
        if (!string.IsNullOrWhiteSpace(certPem))
        {
            collection.ImportFromPem(certPem.Trim());
        }

        return collection;
    }

    /// <summary>
    /// [BuildFullChainPem] リーフ証明書を先頭にし、重複を除いた中間・ルート証明書を後続へ連結した PEM 文字列を構築します。
    /// </summary>
    /// <param name="leaf">秘密鍵に紐づくリーフ証明書。</param>
    /// <param name="fullChain">元 PEM から抽出された全証明書コレクション。</param>
    /// <returns>リーフ先頭のフルチェーン PEM 文字列（末尾改行付き）。</returns>
    internal static string BuildFullChainPem(X509Certificate2 leaf, X509Certificate2Collection fullChain)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();

        string leafHash = leaf.GetCertHashString(HashAlgorithmName.SHA256);
        seen.Add(leafHash);
        sb.Append(leaf.ExportCertificatePem().TrimEnd()).Append('\n');

        foreach (X509Certificate2 candidate in fullChain)
        {
            string hash = candidate.GetCertHashString(HashAlgorithmName.SHA256);
            if (seen.Add(hash))
            {
                sb.Append(candidate.ExportCertificatePem().TrimEnd()).Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// [CountUniqueChainCertificates] リーフ証明書および重複を除いたチェーン証明書の総件数を返します。
    /// </summary>
    /// <param name="leaf">リーフ証明書。</param>
    /// <param name="fullChain">抽出済み証明書コレクション。</param>
    /// <returns>一意な証明書の総件数。</returns>
    private static int CountUniqueChainCertificates(X509Certificate2 leaf, X509Certificate2Collection fullChain)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            leaf.GetCertHashString(HashAlgorithmName.SHA256),
        };
        foreach (X509Certificate2 candidate in fullChain)
        {
            seen.Add(candidate.GetCertHashString(HashAlgorithmName.SHA256));
        }

        return seen.Count;
    }

    /// <summary>
    /// [ExportPfxWithChain] 秘密鍵付きリーフ証明書および中間証明書を含めた PKCS#12 (PFX) バイト列を生成します。
    /// </summary>
    /// <param name="leafWithKey">秘密鍵を保持したリーフ証明書。</param>
    /// <param name="fullChain">抽出済み証明書コレクション。</param>
    /// <returns>PFX バイト配列。</returns>
    private static byte[] ExportPfxWithChain(X509Certificate2 leafWithKey, X509Certificate2Collection fullChain)
    {
        var pfxCollection = new X509Certificate2Collection();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        pfxCollection.Add(leafWithKey);
        seen.Add(leafWithKey.GetCertHashString(HashAlgorithmName.SHA256));

        foreach (X509Certificate2 candidate in fullChain)
        {
            string hash = candidate.GetCertHashString(HashAlgorithmName.SHA256);
            if (seen.Add(hash))
            {
                pfxCollection.Add(candidate);
            }
        }

        return pfxCollection.Export(X509ContentType.Pfx) ?? leafWithKey.Export(X509ContentType.Pfx);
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

