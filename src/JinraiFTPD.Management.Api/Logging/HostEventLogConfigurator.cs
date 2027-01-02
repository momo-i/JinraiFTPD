// ============================================================================
// ファイル名 : HostEventLogConfigurator.cs
// 機能概要   : Windows サービス稼働時の EventLog 制御および OS サービス/バックグラウンド起動時のコンソール出力分離ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2027-01-02
// ============================================================================

using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Logging.EventLog;

namespace JinraiFTPD.Management.Api.Logging;

/// <summary>
/// [HostEventLogConfigurator] Windows 環境の <see cref="EventLogLoggerProvider"/> 登録・フィルターをホスティング形態に応じて制御します。
/// </summary>
public static class HostEventLogConfigurator
{
    private const string EventLogProviderTypeFullName = "Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider";

    /// <summary>
    /// [ConfigureWindowsEventLog] Windows サービス稼働時のみ Windows イベントログ出力を維持し、
    /// コンソール起動・IDE デバッグ・テスト実行時は <see cref="EventLogLoggerProvider"/> の登録除外およびフィルター抑止を行います。
    /// </summary>
    /// <param name="logging">構成対象のロギングビルダー。</param>
    /// <param name="isWindowsService">Windows サービスとして稼働している場合は true。</param>
    /// <param name="isWindowsOverride">単体テスト用の OS 判定オーバーライド（null の場合は実行環境）。</param>
    /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
    public static ILoggingBuilder ConfigureWindowsEventLog(
        this ILoggingBuilder logging,
        bool isWindowsService,
        bool? isWindowsOverride = null)
    {
        ArgumentNullException.ThrowIfNull(logging);

        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        if (isWindows && isWindowsService)
        {
            return logging;
        }

        RemoveEventLogProviderDescriptors(logging.Services);
        if (OperatingSystem.IsWindows())
        {
            DisableEventLogFilterWindows(logging);
        }

        return logging;
    }

    /// <summary>
    /// [ConfigureHostConsoleLogging] OS サービス（systemd / Windows サービス）およびバックグラウンド起動時に、
    /// コンソール出力を <see cref="LogLevel.Warning"/> 以上に制限し、通常の INFO ログをファイルログへ分離します。
    /// </summary>
    /// <param name="logging">構成対象のロギングビルダー。</param>
    /// <param name="restrictToWarningsAndErrors">true の場合はコンソール出力を Warning 以上へ制限し標準エラーへ出力します。</param>
    /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
    public static ILoggingBuilder ConfigureHostConsoleLogging(
        this ILoggingBuilder logging,
        bool restrictToWarningsAndErrors)
    {
        ArgumentNullException.ThrowIfNull(logging);

        if (!restrictToWarningsAndErrors)
        {
            return logging;
        }

        logging.AddFilter<ConsoleLoggerProvider>(null, LogLevel.Warning);
        logging.AddFilter<ConsoleLoggerProvider>("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        logging.AddFilter<ConsoleLoggerProvider>("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        logging.AddFilter<ConsoleLoggerProvider>("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogLevel.Warning);
        logging.Services.Configure<ConsoleLoggerOptions>(options =>
        {
            options.LogToStandardErrorThreshold = LogLevel.Warning;
        });

        return logging;
    }

    /// <summary>
    /// [RemoveEventLogProviderDescriptors] サービスコレクションから <see cref="EventLogLoggerProvider"/> の登録をすべて除外します。
    /// </summary>
    /// <param name="services">対象のサービスコレクション。</param>
    /// <returns>除外された登録件数。</returns>
    public static int RemoveEventLogProviderDescriptors(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        int removed = 0;
        for (int i = services.Count - 1; i >= 0; i--)
        {
            ServiceDescriptor d = services[i];
            if (IsEventLogProviderDescriptor(d))
            {
                services.RemoveAt(i);
                removed++;
            }
        }

        return removed;
    }

    /// <summary>
    /// [HasEventLogProvider] サービスコレクション内に <see cref="EventLogLoggerProvider"/> が登録されているかを判定します。
    /// </summary>
    /// <param name="services">検査対象のサービスコレクション。</param>
    /// <returns>登録が含まれる場合は true。</returns>
    public static bool HasEventLogProvider(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        foreach (ServiceDescriptor d in services)
        {
            if (IsEventLogProviderDescriptor(d))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsEventLogProviderDescriptor] 指定された <see cref="ServiceDescriptor"/> が <see cref="EventLogLoggerProvider"/> かどうかを判定します。
    /// </summary>
    private static bool IsEventLogProviderDescriptor(ServiceDescriptor descriptor)
    {
        if (descriptor.ServiceType != typeof(ILoggerProvider))
        {
            return false;
        }

        if (string.Equals(descriptor.ImplementationType?.FullName, EventLogProviderTypeFullName, StringComparison.Ordinal))
        {
            return true;
        }

        if (descriptor.ImplementationInstance is { } instance
            && string.Equals(instance.GetType().FullName, EventLogProviderTypeFullName, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// [DisableEventLogFilterWindows] Windows 環境で後から再登録された場合にも備え、イベントログ出力レベルフィルターを完全に無効化します。
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void DisableEventLogFilterWindows(ILoggingBuilder logging)
    {
        logging.AddFilter<EventLogLoggerProvider>((_, _) => false);
    }
}

