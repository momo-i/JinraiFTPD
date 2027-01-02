// ============================================================================
// ファイル名 : SystemTelemetryService.cs
// 機能概要   : ホスト全体および JinraiFTPD (C# Host / Rust Engine) の CPU・メモリ使用率を軽量計測するサービス
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [HostResourceRawSample] OS 標準 API から採取した生 CPU ティック・メモリ・Host プロセス情報。
/// </summary>
public sealed record HostResourceRawSample(
    long SystemActiveTicks,
    long SystemTotalTicks,
    long MemoryTotalBytes,
    long MemoryAvailableBytes,
    int HostPid,
    double HostProcessCpuTimeMs,
    long HostProcessMemoryBytes);

/// <summary>
/// [IHostResourceProbe] テスト差替え可能なホストおよび Host プロセスのリソース採取インターフェース。
/// </summary>
public interface IHostResourceProbe
{
    /// <summary>
    /// [CaptureSample] 現在のホスト全体および C# Host プロセスのリソース生値を採取します。
    /// </summary>
    /// <returns>採取された <see cref="HostResourceRawSample"/>。</returns>
    HostResourceRawSample CaptureSample();
}

/// <summary>
/// [ISystemTelemetryService] ダッシュボード向け軽量 CPU・メモリテレメトリを提供する契約。
/// </summary>
public interface ISystemTelemetryService
{
    /// <summary>
    /// [GetTelemetryAsync] 現在のホスト全体と JinraiFTPD (Host / Engine / 合算) の CPU・メモリ指標を返します。
    /// </summary>
    /// <param name="db">設定読込用 DbContext。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>テレメトリ応答 DTO。</returns>
    Task<SystemTelemetryResponse> GetTelemetryAsync(JinraiFtpdDbContext db, CancellationToken ct = default);
}

/// <summary>
/// [OsHostResourceProbe] Windows Win32 API および Linux /proc を用いたクロスプラットフォーム採取実装。
/// </summary>
public sealed class OsHostResourceProbe : IHostResourceProbe
{
    /// <summary>
    /// [CaptureSample] 実行 OS に応じた標準 API で CPU ティック・物理メモリ・Host プロセス統計を取得します。
    /// </summary>
    /// <returns>採取したリソース生値。</returns>
    /// <remarks>
    /// 注意点：外部 NuGet パッケージを使用せず、取得失敗時は 0 へ安全にフォールバックします。
    /// </remarks>
    public HostResourceRawSample CaptureSample()
    {
        long activeTicks = 0;
        long totalTicks = 0;
        long memTotal = 0;
        long memAvail = 0;

        if (OperatingSystem.IsWindows())
        {
            TryReadWindowsSystemTimes(out activeTicks, out totalTicks);
            TryReadWindowsMemory(out memTotal, out memAvail);
        }
        else if (OperatingSystem.IsLinux())
        {
            TryReadLinuxSystemCpu(out activeTicks, out totalTicks);
            TryReadLinuxMemory(out memTotal, out memAvail);
        }

        int hostPid = Environment.ProcessId;
        double hostCpuMs = 0;
        long hostWorkingSet = 0;
        try
        {
            using Process proc = Process.GetCurrentProcess();
            hostPid = proc.Id;
            hostCpuMs = proc.TotalProcessorTime.TotalMilliseconds;
            hostWorkingSet = proc.WorkingSet64;
        }
        catch
        {
            // Fallback to zeros if OS denies process stats
        }

        if (memTotal <= 0)
        {
            GCMemoryInfo gcInfo = GC.GetGCMemoryInfo();
            memTotal = Math.Max(0, gcInfo.TotalAvailableMemoryBytes);
            memAvail = Math.Clamp(memTotal - Math.Max(0, hostWorkingSet), 0, memTotal);
        }

        return new HostResourceRawSample(
            SystemActiveTicks: Math.Max(0, activeTicks),
            SystemTotalTicks: Math.Max(0, totalTicks),
            MemoryTotalBytes: Math.Max(0, memTotal),
            MemoryAvailableBytes: Math.Clamp(memAvail, 0, Math.Max(0, memTotal)),
            HostPid: hostPid,
            HostProcessCpuTimeMs: Math.Max(0, hostCpuMs),
            HostProcessMemoryBytes: Math.Max(0, hostWorkingSet));
    }

    /// <summary>
    /// [TryReadWindowsSystemTimes] Windows の GetSystemTimes API からアクティブ/総 CPU 時間を取得します。
    /// </summary>
    private static bool TryReadWindowsSystemTimes(out long activeTicks, out long totalTicks)
    {
        activeTicks = 0;
        totalTicks = 0;
        try
        {
            if (!GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user))
            {
                return false;
            }

            ulong idleVal = idle.ToUInt64();
            ulong kernelVal = kernel.ToUInt64();
            ulong userVal = user.ToUInt64();
            ulong total = kernelVal + userVal;
            ulong active = total >= idleVal ? total - idleVal : 0;
            activeTicks = active > long.MaxValue ? long.MaxValue : (long)active;
            totalTicks = total > long.MaxValue ? long.MaxValue : (long)total;
            return totalTicks > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [TryReadWindowsMemory] Windows の GlobalMemoryStatusEx API から物理メモリ総量と空き容量を取得します。
    /// </summary>
    private static bool TryReadWindowsMemory(out long totalBytes, out long availableBytes)
    {
        totalBytes = 0;
        availableBytes = 0;
        try
        {
            var status = new MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<MemoryStatusEx>(),
            };
            if (!GlobalMemoryStatusEx(ref status))
            {
                return false;
            }

            totalBytes = status.TotalPhys > long.MaxValue ? long.MaxValue : (long)status.TotalPhys;
            availableBytes = status.AvailPhys > long.MaxValue ? long.MaxValue : (long)status.AvailPhys;
            return totalBytes > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [TryReadLinuxSystemCpu] Linux の /proc/stat からシステム全体の CPU ティックを取得します。
    /// </summary>
    private static bool TryReadLinuxSystemCpu(out long activeTicks, out long totalTicks)
    {
        activeTicks = 0;
        totalTicks = 0;
        try
        {
            using var reader = new StreamReader("/proc/stat");
            string? line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                return false;
            }

            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5)
            {
                return false;
            }

            long total = 0;
            long idleAll = 0;
            for (int i = 1; i < parts.Length; i++)
            {
                if (!long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) || v < 0)
                {
                    continue;
                }

                total += v;
                // idle (4) + iowait (5)
                if (i == 4 || i == 5)
                {
                    idleAll += v;
                }
            }

            totalTicks = total;
            activeTicks = Math.Max(0, total - idleAll);
            return totalTicks > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [TryReadLinuxMemory] Linux の /proc/meminfo から物理メモリ総量と利用可能量を解析します。
    /// </summary>
    private static bool TryReadLinuxMemory(out long totalBytes, out long availableBytes)
    {
        totalBytes = 0;
        availableBytes = 0;
        try
        {
            long memTotalKb = 0;
            long memAvailKb = -1;
            long memFreeKb = 0;
            long buffersKb = 0;
            long cachedKb = 0;

            foreach (string line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                {
                    memTotalKb = ParseProcMeminfoKb(line);
                }
                else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                {
                    memAvailKb = ParseProcMeminfoKb(line);
                }
                else if (line.StartsWith("MemFree:", StringComparison.Ordinal))
                {
                    memFreeKb = ParseProcMeminfoKb(line);
                }
                else if (line.StartsWith("Buffers:", StringComparison.Ordinal))
                {
                    buffersKb = ParseProcMeminfoKb(line);
                }
                else if (line.StartsWith("Cached:", StringComparison.Ordinal))
                {
                    cachedKb = ParseProcMeminfoKb(line);
                }
            }

            if (memTotalKb <= 0)
            {
                return false;
            }

            long effectiveAvailKb = memAvailKb >= 0 ? memAvailKb : (memFreeKb + buffersKb + cachedKb);
            totalBytes = memTotalKb * 1024L;
            availableBytes = Math.Clamp(effectiveAvailKb * 1024L, 0, totalBytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [ParseProcMeminfoKb] /proc/meminfo の 1 行から KiB 数値を抽出します。
    /// </summary>
    private static long ParseProcMeminfoKb(string line)
    {
        string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long val) && val >= 0
            ? val
            : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;

        public readonly ulong ToUInt64() => ((ulong)HighDateTime << 32) | LowDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}

/// <summary>
/// [SystemTelemetryService] 2 サンプル差分でホスト/Host プロセス CPU 使用率を算出し、Rust Engine 報告値と合算・分離して返します。
/// </summary>
public sealed class SystemTelemetryService(
    IHostResourceProbe probe,
    IDashboardTelemetryService dashboardTelemetry,
    TimeProvider? timeProvider = null) : ISystemTelemetryService
{
    /// <summary>CPU・メモリ監視間隔の DB 設定キー。</summary>
    public const string PollIntervalSettingKey = "telemetry.cpu_mem.interval_sec";

    /// <summary>既定ポーリング間隔（秒）。</summary>
    public const int DefaultPollIntervalSeconds = 3;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly Lock _sampleLock = new();
    private HostResourceRawSample? _previousSample;
    private DateTimeOffset _previousAtUtc;
    private double _lastHostCpuPercent;
    private double _lastHostProcCpuPercent;

    /// <summary>
    /// [GetTelemetryAsync] 現在のホスト全体・C# Host・Rust Engine・合算の CPU およびメモリ使用状況を返します。
    /// </summary>
    /// <param name="db">設定読込用 DbContext。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>軽量テレメトリ応答 DTO。</returns>
    /// <remarks>
    /// 注意点：ストレージ容量計測は含めず、高頻度ポーリング時のブロッキングを防止します。
    /// </remarks>
    public async Task<SystemTelemetryResponse> GetTelemetryAsync(JinraiFtpdDbContext db, CancellationToken ct = default)
    {
        int intervalSec = await ReadClampedIntSettingAsync(db, PollIntervalSettingKey, DefaultPollIntervalSeconds, 2, 30, ct);
        DateTimeOffset now = _time.GetUtcNow();
        HostResourceRawSample current = probe.CaptureSample();
        int cpuCount = Math.Max(1, Environment.ProcessorCount);

        double hostCpuPct;
        double hostProcCpuPct;
        lock (_sampleLock)
        {
            if (_previousSample is { } prev)
            {
                long deltaTotal = current.SystemTotalTicks - prev.SystemTotalTicks;
                long deltaActive = current.SystemActiveTicks - prev.SystemActiveTicks;
                if (deltaTotal > 0 && deltaActive >= 0)
                {
                    _lastHostCpuPercent = Math.Clamp((double)deltaActive / deltaTotal * 100.0, 0.0, 100.0);
                }

                double elapsedMs = (now - _previousAtUtc).TotalMilliseconds;
                double deltaProcMs = current.HostProcessCpuTimeMs - prev.HostProcessCpuTimeMs;
                if (elapsedMs > 50.0 && deltaProcMs >= 0.0)
                {
                    _lastHostProcCpuPercent = Math.Clamp((deltaProcMs / (elapsedMs * cpuCount)) * 100.0, 0.0, 100.0);
                }
            }

            _previousSample = current;
            _previousAtUtc = now;
            hostCpuPct = Math.Round(_lastHostCpuPercent, 1);
            hostProcCpuPct = Math.Round(_lastHostProcCpuPercent, 1);
        }

        long hostMemTotal = Math.Max(0, current.MemoryTotalBytes);
        long hostMemUsed = Math.Clamp(hostMemTotal - current.MemoryAvailableBytes, 0, hostMemTotal);
        double hostMemPct = hostMemTotal > 0 ? Math.Round((double)hostMemUsed / hostMemTotal * 100.0, 1) : 0;

        long hostProcMem = Math.Max(0, current.HostProcessMemoryBytes);
        double hostProcMemPct = hostMemTotal > 0 ? Math.Round((double)hostProcMem / hostMemTotal * 100.0, 1) : 0;

        EngineTelemetrySnapshot engineSnap = dashboardTelemetry.GetEngineSnapshot();
        bool engConnected = engineSnap.IsEngineConnected;
        double engCpuPct = engConnected ? Math.Round(Math.Clamp(engineSnap.ProcessCpuPercent, 0.0, 100.0), 1) : 0;
        long engMemBytes = engConnected ? Math.Max(0, engineSnap.MemoryRssBytes) : 0;
        double engMemPct = hostMemTotal > 0 ? Math.Round((double)engMemBytes / hostMemTotal * 100.0, 1) : 0;

        double combinedCpuPct = Math.Round(Math.Clamp(hostProcCpuPct + engCpuPct, 0.0, 100.0), 1);
        long combinedMemBytes = hostProcMem + engMemBytes;
        double combinedMemPct = hostMemTotal > 0 ? Math.Round(Math.Clamp((double)combinedMemBytes / hostMemTotal * 100.0, 0.0, 100.0), 1) : 0;

        return new SystemTelemetryResponse(
            TimestampUtc: now,
            PollIntervalSeconds: intervalSec,
            ProcessorCount: cpuCount,
            Host: new HostResourceMetricsDto(
                CpuUsagePercent: hostCpuPct,
                MemoryUsedBytes: hostMemUsed,
                MemoryTotalBytes: hostMemTotal,
                MemoryUsagePercent: hostMemPct),
            Process: new ProcessResourceBreakdownDto(
                Combined: new ProcessResourceMetricsDto(
                    Pid: null,
                    CpuUsagePercent: combinedCpuPct,
                    MemoryBytes: combinedMemBytes,
                    MemoryUsagePercentOfHost: combinedMemPct),
                Host: new ProcessResourceMetricsDto(
                    Pid: current.HostPid,
                    CpuUsagePercent: hostProcCpuPct,
                    MemoryBytes: hostProcMem,
                    MemoryUsagePercentOfHost: hostProcMemPct),
                Engine: new EngineProcessResourceMetricsDto(
                    Connected: engConnected,
                    Pid: engineSnap.ProcessPid > 0 ? engineSnap.ProcessPid : null,
                    CpuUsagePercent: engCpuPct,
                    MemoryBytes: engMemBytes,
                    MemoryUsagePercentOfHost: engMemPct,
                    LastReportedAtUtc: engineSnap.LastStatusAtUtc)));
    }

    /// <summary>
    /// [ReadClampedIntSettingAsync] DB の settings テーブルから整数設定値を読み取り、指定範囲へ丸めます。
    /// </summary>
    internal static async Task<int> ReadClampedIntSettingAsync(
        JinraiFtpdDbContext db,
        string key,
        int defaultValue,
        int minValue,
        int maxValue,
        CancellationToken ct)
    {
        try
        {
            SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, ct);
            if (setting is not null && int.TryParse(setting.Value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return Math.Clamp(parsed, minValue, maxValue);
            }
        }
        catch
        {
            // Return default if setting row cannot be read
        }

        return defaultValue;
    }
}
