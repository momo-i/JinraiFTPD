// ============================================================================
// ファイル名 : SystemInfoService.cs
// 機能概要   : 管理画面 SCR-050 向けのサーバー製品・Host・Rust Engine・ランタイム環境情報を構築するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using System.Reflection;
using System.Runtime.InteropServices;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [SystemInfoService] ホスト実行情報およびエンジンテレメトリーから <see cref="SystemInfoResponse"/> を生成します。
/// </summary>
public static class SystemInfoService
{
    private static readonly DateTimeOffset ProcessFallbackStartedAtUtc = DateTimeOffset.UtcNow;

    /// <summary>
    /// [ResolveAssemblyVersion] 指定アセンブリからビルドハッシュを除いた表示用バージョン文字列を取得します。
    /// </summary>
    /// <param name="assembly">対象アセンブリ（null 可）。</param>
    /// <param name="fallback">取得できない場合の既定バージョン文字列。</param>
    /// <returns>クリーンなバージョン文字列。</returns>
    public static string ResolveAssemblyVersion(Assembly? assembly, string fallback = "0.1.0")
    {
        if (assembly is null)
        {
            return fallback;
        }

        string? infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        return assembly.GetName().Version?.ToString(3) ?? fallback;
    }

    /// <summary>
    /// [BuildSystemInfo] 起動時ホスト情報とライブテレメトリーから認証済み管理者向けの環境情報 DTO を構築します。
    /// </summary>
    /// <param name="runtimeInfo">Host 起動時に DI 登録されたランタイムメタデータ（テスト時など未登録時は null）。</param>
    /// <param name="telemetry">エンジンの接続状態およびバージョンを保持するテレメトリーサービス（null 可）。</param>
    /// <returns>構築された <see cref="SystemInfoResponse"/>。</returns>
    public static SystemInfoResponse BuildSystemInfo(
        ManagementHostRuntimeInfo? runtimeInfo,
        IDashboardTelemetryService? telemetry)
    {
        string productName = string.IsNullOrWhiteSpace(runtimeInfo?.ProductName)
            ? "JinraiFTPD"
            : runtimeInfo.ProductName;

        string hostVersion = !string.IsNullOrWhiteSpace(runtimeInfo?.HostVersion)
            ? runtimeInfo.HostVersion
            : ResolveAssemblyVersion(Assembly.GetEntryAssembly() ?? typeof(SystemInfoService).Assembly);

        EngineTelemetrySnapshot? eng = telemetry?.GetEngineSnapshot();
        string engineVersion;
        if (eng is not null)
        {
            if (eng.IsEngineConnected)
            {
                engineVersion = !string.IsNullOrWhiteSpace(eng.EngineVersion)
                    ? eng.EngineVersion
                    : (!string.IsNullOrWhiteSpace(runtimeInfo?.FallbackEngineVersion)
                        ? runtimeInfo.FallbackEngineVersion
                        : "Unknown");
            }
            else
            {
                engineVersion = !string.IsNullOrWhiteSpace(runtimeInfo?.FallbackEngineVersion)
                    ? $"{runtimeInfo.FallbackEngineVersion} (Disconnected)"
                    : "Disconnected";
            }
        }
        else
        {
            engineVersion = !string.IsNullOrWhiteSpace(runtimeInfo?.FallbackEngineVersion)
                ? runtimeInfo.FallbackEngineVersion
                : "Unknown";
        }

        string dataDirectory = Path.GetFullPath(
            !string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory)
                ? runtimeInfo.DataDirectory
                : Path.Combine(Directory.GetCurrentDirectory(), "data"));

        DateTimeOffset startedAtUtc = runtimeInfo?.ServerStartedAtUtc
            ?? eng?.StartedAtUtc
            ?? ProcessFallbackStartedAtUtc;

        return new SystemInfoResponse(
            ProductName: productName,
            HostVersion: hostVersion,
            EngineVersion: engineVersion,
            DotnetRuntime: RuntimeInformation.FrameworkDescription,
            OsDescription: $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})",
            DataDirectory: dataDirectory,
            ServerStartedAtUtc: startedAtUtc);
    }
}

