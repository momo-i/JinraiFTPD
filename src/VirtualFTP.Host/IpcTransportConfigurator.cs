// ============================================================================
// ファイル名 : IpcTransportConfigurator.cs
// 機能概要   : Kestrel の IPC（Named Pipe / Unix Socket）および管理 API 用 HTTPS 待受設定を行う構成ヘルパー。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-25
// ============================================================================

using System.IO.Pipes;
using System.Net;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Transport.NamedPipes;
using Microsoft.Extensions.DependencyInjection;

namespace VirtualFTP.Host;

/// <summary>
/// エンジン間 IPC トランスポート（インスタンス ID および Linux Unix ドメインソケットパス）の構成オプションです。
/// </summary>
/// <param name="InstanceId">Windows 名前付きパイプ名に使用するインスタンス識別子。</param>
/// <param name="UnixSocketPath">Linux 環境で使用する Unix ドメインソケットのファイルパス。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record IpcTransportOptions(
    string InstanceId = "default",
    string UnixSocketPath = "/run/virtualftp/ipc.sock");

/// <summary>
/// 管理 Web UI および管理 API 用 HTTPS エンドポイントの構成オプションです。
/// </summary>
/// <param name="HttpsPort">HTTPS 待受ポート番号。</param>
/// <param name="CertificatePath">PFX 形式サーバー証明書のファイルパス。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record ManagementHttpsOptions(
    int HttpsPort = 8443,
    string CertificatePath = "data/management-https.pfx");

/// <summary>
/// Kestrel サーバーに対して OS ごとの IPC エンドポイント（Named Pipe / Unix Socket）と管理用 HTTPS 待受を設定する静的クラスです。
/// </summary>
/// <remarks>
/// 注意点：IPC エンドポイントには HTTP/2 プロトコルのみを許可します。
/// </remarks>
public static class IpcTransportConfigurator
{
    public const int Http2InitialStreamWindowSizeBytes = 1024 * 1024; // 1 MiB
    public const int Http2InitialConnectionWindowSizeBytes = 4 * 1024 * 1024; // 4 MiB

    /// <summary>
    /// [ConfigureIpcKestrel] WebApplicationBuilder の Kestrel 設定に IPC 待受および管理用 HTTPS 待受を組み込みます。
    /// </summary>
    /// <param name="builder">構成対象の WebApplicationBuilder。</param>
    /// <param name="options">IPC トランスポート設定オプション。</param>
    /// <param name="managementOptions">管理用 HTTPS 設定オプション。null の場合は HTTPS 待受を構成しません。</param>
    /// <remarks>
    /// 注意点：Windows では Named Pipe と PipeSecurity を構成し、Linux では Unix ドメインソケットディレクトリを準備して待受を設定します。
    /// </remarks>
    public static void ConfigureIpcKestrel(
        WebApplicationBuilder builder,
        IpcTransportOptions options,
        ManagementHttpsOptions? managementOptions = null)
    {
        if (OperatingSystem.IsWindows())
        {
            PipeSecurity pipeSecurity = CreateWindowsPipeSecurity();
            builder.Services.Configure<NamedPipeTransportOptions>(pipeOptions =>
            {
                pipeOptions.CurrentUserOnly = false;
                pipeOptions.PipeSecurity = pipeSecurity;
            });
        }

        X509Certificate2? mgmtCert = managementOptions is not null
            ? LoadOrCreateManagementCertificate(managementOptions.CertificatePath)
            : null;

        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.Limits.Http2.InitialStreamWindowSize = Http2InitialStreamWindowSizeBytes;
            serverOptions.Limits.Http2.InitialConnectionWindowSize = Http2InitialConnectionWindowSizeBytes;
            serverOptions.Limits.Http2.KeepAlivePingDelay = TimeSpan.FromSeconds(30);
            serverOptions.Limits.Http2.KeepAlivePingTimeout = TimeSpan.FromSeconds(10);

            if (OperatingSystem.IsWindows())
            {
                string pipeName = $"VirtualFTP.Engine.{options.InstanceId}";
                serverOptions.ListenNamedPipe(pipeName, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http2;
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                PrepareLinuxSocketDirectory(options.UnixSocketPath);
                serverOptions.ListenUnixSocket(options.UnixSocketPath, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http2;
                });
            }

            if (managementOptions is not null && mgmtCert is not null)
            {
                serverOptions.ListenAnyIP(managementOptions.HttpsPort, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
                    listenOptions.UseHttps(mgmtCert);
                });
            }
        });
    }

    /// <summary>
    /// [LoadOrCreateManagementCertificate] 指定パスから管理用 PFX 証明書を読み込み、存在しない場合は自己署名証明書を新規生成して保存します。
    /// </summary>
    /// <param name="pfxPath">PFX 証明書ファイルのパス。</param>
    /// <returns>読み込まれた、または新規生成された X509Certificate2 インスタンス。</returns>
    /// <remarks>
    /// 注意点：親ディレクトリが存在しない場合は自動的に作成し、ループバック IP と localhost を SAN に含めます。
    /// </remarks>
    public static X509Certificate2 LoadOrCreateManagementCertificate(string pfxPath)
    {
        string fullPath = Path.GetFullPath(pfxPath);
        if (File.Exists(fullPath))
        {
            return X509CertificateLoader.LoadPkcs12FromFile(fullPath, password: null);
        }

        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=JinraiFTPD Management",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());

        using X509Certificate2 ephemeral = req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(2));

        byte[] pfxBytes = ephemeral.Export(X509ContentType.Pfx);
        File.WriteAllBytes(fullPath, pfxBytes);
        return X509CertificateLoader.LoadPkcs12(pfxBytes, password: null);
    }

    /// <summary>
    /// [ApplyLinuxSocketPermissions] Linux 環境において起動後に作成された Unix ドメインソケットファイルのパーミッションを設定します。
    /// </summary>
    /// <param name="options">ソケットパスを含む IPC トランスポート設定オプション。</param>
    /// <remarks>
    /// 注意点：Linux 以外またはソケットファイルが存在しない場合は何も行いません。
    /// </remarks>
    public static void ApplyLinuxSocketPermissions(IpcTransportOptions options)
    {
        if (OperatingSystem.IsLinux() && File.Exists(options.UnixSocketPath))
        {
            File.SetUnixFileMode(
                options.UnixSocketPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        }
    }

    /// <summary>
    /// [CreateWindowsPipeSecurity] LocalSystem、BuiltinAdministrators、および現在の実行ユーザーへフルコントロールを付与した PipeSecurity を生成します。
    /// </summary>
    /// <returns>アクセス制御リストが設定された PipeSecurity インスタンス。</returns>
    /// <remarks>
    /// 注意点：Windows プラットフォーム専用です。
    /// </remarks>
    [SupportedOSPlatform("windows")]
    public static PipeSecurity CreateWindowsPipeSecurity()
    {
        var security = new PipeSecurity();

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        using WindowsIdentity current = WindowsIdentity.GetCurrent();
        if (current.User is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                current.User,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }

        return security;
    }

    /// <summary>
    /// [PrepareLinuxSocketDirectory] Linux 用 Unix ドメインソケットの親ディレクトリ作成・権限設定および既存ソケットファイルの削除を行います。
    /// </summary>
    /// <param name="socketPath">作成・検証する Unix ドメインソケットのパス。</param>
    /// <remarks>
    /// 注意点：Linux プラットフォーム専用です。古いソケットファイルが残存している場合は削除します。
    /// </remarks>
    [SupportedOSPlatform("linux")]
    private static void PrepareLinuxSocketDirectory(string socketPath)
    {
        string? dir = Path.GetDirectoryName(socketPath);
        if (!string.IsNullOrEmpty(dir))
        {
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.SetUnixFileMode(
                dir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        }

        if (File.Exists(socketPath))
        {
            File.Delete(socketPath);
        }
    }
}
