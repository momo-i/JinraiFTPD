// ============================================================================
// ファイル名 : StorageTelemetryService.cs
// 機能概要   : 物理ドライブ(重複排除)および VFS マウント(Local / SMB・UNC)の容量・到達可否を 60 秒キャッシュ＋SMB 3 秒タイムアウトで取得するサービス
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-03
// ============================================================================

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [RawPhysicalDriveSample] OS ドライブ列挙から取得した生の物理ドライブ情報。
/// </summary>
public sealed record RawPhysicalDriveSample(
    string DriveKey,
    string Label,
    string FileSystem,
    string DriveType,
    long TotalBytes,
    long FreeBytes,
    bool Reachable,
    string? ErrorCode = null);

/// <summary>
/// [RawPathCapacitySample] 指定パスに対する容量計測の生結果。
/// </summary>
public sealed record RawPathCapacitySample(
    bool Reachable,
    long TotalBytes,
    long FreeBytes,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>
/// [IStorageVolumeProbe] テスト差替え可能な物理ドライブ列挙およびパス容量計測インターフェース。
/// </summary>
public interface IStorageVolumeProbe
{
    /// <summary>
    /// [EnumeratePhysicalDrives] ローカルの物理ドライブ候補を列挙します。
    /// </summary>
    IReadOnlyList<RawPhysicalDriveSample> EnumeratePhysicalDrives();

    /// <summary>
    /// [QueryPathCapacityAsync] 指定された物理パス (ローカルまたは UNC) の容量・到達可否を計測します。
    /// </summary>
    Task<RawPathCapacitySample> QueryPathCapacityAsync(string physicalPath, bool isNetworkTarget, CancellationToken ct);
}

/// <summary>
/// [IStorageTelemetryService] ダッシュボード向けストレージ容量 API サービス契約。
/// </summary>
public interface IStorageTelemetryService
{
    /// <summary>
    /// [GetStorageTelemetryAsync] 物理ドライブおよび VFS マウントの容量スナップショットを返します。
    /// </summary>
    Task<StorageTelemetryResponse> GetStorageTelemetryAsync(
        JinraiFtpdDbContext db,
        bool forceRefresh = false,
        CancellationToken ct = default);
}

/// <summary>
/// [LinuxMountInfoEntry] Linux の <c>/proc/self/mountinfo</c> 1 行分の解析結果。
/// </summary>
internal sealed record LinuxMountInfoEntry(
    int MountId,
    int ParentId,
    string MajorMinor,
    string Root,
    string MountPoint,
    string FileSystemType,
    string MountSource);

/// <summary>
/// [OsStorageVolumeProbe] .NET DriveInfo・Linux /proc/self/mountinfo・Windows GetDiskFreeSpaceExW による容量計測実装。
/// </summary>
public sealed class OsStorageVolumeProbe : IStorageVolumeProbe
{
    private const string LinuxMountInfoPath = "/proc/self/mountinfo";

    private static readonly HashSet<string> LinuxPseudoFileSystems = new(StringComparer.OrdinalIgnoreCase)
    {
        "tmpfs", "devtmpfs", "proc", "sysfs", "cgroup", "cgroup2", "squashfs",
        "overlay", "autofs", "tracefs", "debugfs", "fusectl", "mqueue", "hugetlbfs",
        "pstore", "nsfs", "configfs", "securityfs", "efivarfs", "binfmt_misc",
        "rpc_pipefs", "fuse.lxcfs", "ramfs", "devpts", "bpf", "selinuxfs", "sunrpc",
        "cifs", "smb3", "nfs", "nfs4", "iso9660", "udf",
    };

    private static readonly string[] LinuxExcludedMountPrefixes =
    [
        "/proc", "/sys", "/dev", "/run", "/var/named/chroot",
    ];

    /// <summary>
    /// [EnumeratePhysicalDrives] ネットワーク・光学・仮想擬似・単一ファイル bind mount を除き、Btrfs サブボリュームを重複排除した物理ドライブ一覧を返します。
    /// </summary>
    public IReadOnlyList<RawPhysicalDriveSample> EnumeratePhysicalDrives()
    {
        if (OperatingSystem.IsLinux())
        {
            IReadOnlyList<RawPhysicalDriveSample>? fromMountInfo = TryEnumerateLinuxFromMountInfo();
            if (fromMountInfo is not null)
            {
                return fromMountInfo;
            }
        }

        var list = new List<RawPhysicalDriveSample>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            return list;
        }

        foreach (DriveInfo drive in drives)
        {
            try
            {
                if (drive.DriveType is DriveType.Network or DriveType.CDRom)
                {
                    continue;
                }

                if (OperatingSystem.IsLinux())
                {
                    if (IsExcludedLinuxMountPath(drive.Name))
                    {
                        continue;
                    }

                    if (drive.IsReady && IsExcludedLinuxFileSystem(drive.DriveFormat))
                    {
                        continue;
                    }

                    if (drive.DriveType == DriveType.Unknown
                        && (!drive.IsReady || drive.TotalSize <= 0 || string.IsNullOrWhiteSpace(drive.DriveFormat)))
                    {
                        continue;
                    }
                }
                else if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                {
                    continue;
                }

                string key = NormalizeDriveKey(drive.Name);
                if (!drive.IsReady)
                {
                    list.Add(new RawPhysicalDriveSample(key, drive.Name, string.Empty, drive.DriveType.ToString(), 0, 0, false, "NOT_READY"));
                    continue;
                }

                long total = Math.Max(0, drive.TotalSize);
                long free = Math.Clamp(drive.AvailableFreeSpace, 0, total);
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? key : $"{key} ({drive.VolumeLabel})";
                list.Add(new RawPhysicalDriveSample(
                    key,
                    label,
                    drive.DriveFormat,
                    drive.DriveType.ToString(),
                    total,
                    free,
                    Reachable: total > 0,
                    ErrorCode: total > 0 ? null : "UNAVAILABLE"));
            }
            catch
            {
                // Skip drives that throw permission or readiness errors
            }
        }

        return list;
    }

    /// <summary>
    /// [TryEnumerateLinuxFromMountInfo] Linux 環境で <c>/proc/self/mountinfo</c> を解析し物理ドライブ一覧を生成します。読取不可時は null を返します。
    /// </summary>
    private static IReadOnlyList<RawPhysicalDriveSample>? TryEnumerateLinuxFromMountInfo()
    {
        try
        {
            if (!File.Exists(LinuxMountInfoPath))
            {
                return null;
            }

            string content = File.ReadAllText(LinuxMountInfoPath);
            IReadOnlyList<LinuxMountInfoEntry> entries = ParseLinuxMountInfo(content);
            if (entries.Count == 0)
            {
                return null;
            }

            return FilterAndDeduplicateLinuxMounts(
                entries,
                isDirectoryPredicate: static mp => Directory.Exists(mp) && !File.Exists(mp),
                capacityReader: static mp =>
                {
                    try
                    {
                        var drive = new DriveInfo(mp);
                        if (!drive.IsReady || drive.TotalSize <= 0)
                        {
                            return null;
                        }

                        long total = Math.Max(0, drive.TotalSize);
                        long free = Math.Clamp(drive.AvailableFreeSpace, 0, total);
                        return new RawPathCapacitySample(true, total, free);
                    }
                    catch
                    {
                        return null;
                    }
                });
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [IsExcludedLinuxFileSystem] 疑似・仮想・ネットワーク・光学ファイルシステム種別を判定します。
    /// </summary>
    internal static bool IsExcludedLinuxFileSystem(string? fsType)
    {
        if (string.IsNullOrWhiteSpace(fsType))
        {
            return true;
        }

        string trimmed = fsType.Trim();
        return LinuxPseudoFileSystems.Contains(trimmed)
            || trimmed.StartsWith("fuse.", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("cgroup", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// [IsExcludedLinuxMountPath] 仮想・chroot 系マウントパスかどうかを判定します。
    /// </summary>
    internal static bool IsExcludedLinuxMountPath(string? mountPoint)
    {
        if (string.IsNullOrWhiteSpace(mountPoint))
        {
            return true;
        }

        string normalized = mountPoint.Trim();
        if (normalized.Length > 1)
        {
            normalized = normalized.TrimEnd('/');
        }

        if (normalized.Contains("/chroot/", StringComparison.Ordinal)
            || normalized.EndsWith("/chroot", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (string prefix in LinuxExcludedMountPrefixes)
        {
            if (string.Equals(normalized, prefix, StringComparison.Ordinal)
                || normalized.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [ParseLinuxMountInfo] Linux <c>/proc/self/mountinfo</c> テキストを構造化エントリ配列へ解析します。
    /// </summary>
    internal static IReadOnlyList<LinuxMountInfoEntry> ParseLinuxMountInfo(string? content)
    {
        var entries = new List<LinuxMountInfoEntry>();
        if (string.IsNullOrWhiteSpace(content))
        {
            return entries;
        }

        foreach (string rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            int sepIdx = line.IndexOf(" - ", StringComparison.Ordinal);
            if (sepIdx <= 0)
            {
                continue;
            }

            string[] left = line[..sepIdx].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] right = line[(sepIdx + 3)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (left.Length < 5 || right.Length < 1)
            {
                continue;
            }

            if (!int.TryParse(left[0], out int mountId) || !int.TryParse(left[1], out int parentId))
            {
                continue;
            }

            string majorMinor = left[2].Trim();
            string root = UnescapeMountInfoField(left[3]);
            string mountPoint = UnescapeMountInfoField(left[4]);
            if (mountPoint.Length > 1)
            {
                mountPoint = mountPoint.TrimEnd('/');
            }

            string fsType = right[0].Trim();
            string source = right.Length >= 2 ? UnescapeMountInfoField(right[1]) : string.Empty;

            entries.Add(new LinuxMountInfoEntry(mountId, parentId, majorMinor, root, mountPoint, fsType, source));
        }

        return entries;
    }

    /// <summary>
    /// [FilterAndDeduplicateLinuxMounts] 解析済み mountinfo エントリから単一ファイル bind mount・疑似/仮想 FS・重複 Btrfs サブボリュームを整理します。
    /// </summary>
    internal static IReadOnlyList<RawPhysicalDriveSample> FilterAndDeduplicateLinuxMounts(
        IReadOnlyList<LinuxMountInfoEntry> entries,
        Func<string, bool> isDirectoryPredicate,
        Func<string, RawPathCapacitySample?> capacityReader)
    {
        var candidates = new List<LinuxMountInfoEntry>();
        var rootMountMajMin = new HashSet<string>(StringComparer.Ordinal);

        foreach (LinuxMountInfoEntry entry in entries)
        {
            if (IsExcludedLinuxFileSystem(entry.FileSystemType))
            {
                continue;
            }

            if (IsExcludedLinuxMountPath(entry.MountPoint))
            {
                continue;
            }

            if (!isDirectoryPredicate(entry.MountPoint))
            {
                continue;
            }

            candidates.Add(entry);
            if (string.Equals(entry.Root, "/", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(entry.MajorMinor))
            {
                rootMountMajMin.Add(entry.MajorMinor);
            }
        }

        var filtered = new List<LinuxMountInfoEntry>();
        foreach (LinuxMountInfoEntry entry in candidates)
        {
            bool isBtrfs = string.Equals(entry.FileSystemType, "btrfs", StringComparison.OrdinalIgnoreCase);
            if (!isBtrfs
                && !string.Equals(entry.Root, "/", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(entry.MajorMinor)
                && rootMountMajMin.Contains(entry.MajorMinor))
            {
                // Sub-path bind mount whose parent root mount already exists on the same major:minor
                continue;
            }

            filtered.Add(entry);
        }

        var results = new List<RawPhysicalDriveSample>();
        IEnumerable<IGrouping<string, LinuxMountInfoEntry>> groups = filtered.GroupBy(
            static e => !string.IsNullOrWhiteSpace(e.MajorMinor) ? $"dev:{e.MajorMinor}" : $"mp:{e.MountPoint}",
            StringComparer.Ordinal);

        foreach (IGrouping<string, LinuxMountInfoEntry> group in groups)
        {
            List<LinuxMountInfoEntry> ordered = group
                .OrderBy(static e => string.Equals(e.MountPoint, "/", StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(static e => e.MountPoint.Length)
                .ThenBy(static e => e.MountPoint, StringComparer.Ordinal)
                .ToList();

            LinuxMountInfoEntry rep = ordered[0];
            RawPathCapacitySample? cap = capacityReader(rep.MountPoint);
            if (cap is null || !cap.Reachable || cap.TotalBytes <= 0)
            {
                continue;
            }

            string[] distinctMounts = ordered
                .Select(static e => e.MountPoint)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            string label = distinctMounts.Length > 1
                ? $"{rep.MountPoint} ({string.Join(", ", distinctMounts)})"
                : rep.MountPoint;

            long total = Math.Max(0, cap.TotalBytes);
            long free = Math.Clamp(cap.FreeBytes, 0, total);
            results.Add(new RawPhysicalDriveSample(
                DriveKey: rep.MountPoint,
                Label: label,
                FileSystem: rep.FileSystemType,
                DriveType: "Fixed",
                TotalBytes: total,
                FreeBytes: free,
                Reachable: true,
                ErrorCode: null));
        }

        return results
            .OrderBy(static r => string.Equals(r.DriveKey, "/", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(static r => r.DriveKey, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// [UnescapeMountInfoField] mountinfo フィールド内の 8 進エスケープを通常文字へ復元します。
    /// </summary>
    private static string UnescapeMountInfoField(string value)
    {
        if (!value.Contains('\\', StringComparison.Ordinal))
        {
            return value;
        }

        return value
            .Replace(@"\040", " ", StringComparison.Ordinal)
            .Replace(@"\011", "\t", StringComparison.Ordinal)
            .Replace(@"\012", "\n", StringComparison.Ordinal)
            .Replace(@"\134", @"\", StringComparison.Ordinal);
    }

    /// <summary>
    /// [QueryPathCapacityAsync] 指定パスのディスク総容量・利用可能空き容量を取得します。Windows では UNC を含むパスで GetDiskFreeSpaceExW を使用します。
    /// </summary>
    public Task<RawPathCapacitySample> QueryPathCapacityAsync(string physicalPath, bool isNetworkTarget, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (GetDiskFreeSpaceExW(physicalPath, out ulong freeAvail, out ulong totalBytes, out _))
                {
                    long total = totalBytes > long.MaxValue ? long.MaxValue : (long)totalBytes;
                    long free = freeAvail > long.MaxValue ? long.MaxValue : (long)freeAvail;
                    return Task.FromResult(new RawPathCapacitySample(true, total, Math.Clamp(free, 0, total)));
                }

                int err = Marshal.GetLastWin32Error();
                string code = err is 5 or 1326 or 86 ? "ACCESS_DENIED" : "UNREACHABLE";
                string msg = code == "ACCESS_DENIED"
                    ? "共有へのアクセスが拒否されました。"
                    : "共有またはディレクトリへ到達できません。";
                return Task.FromResult(new RawPathCapacitySample(false, 0, 0, code, msg));
            }

            if (!Directory.Exists(physicalPath))
            {
                return Task.FromResult(new RawPathCapacitySample(false, 0, 0, "UNREACHABLE", "ディレクトリが存在しないか到達できません。"));
            }

            var drive = new DriveInfo(physicalPath);
            if (!drive.IsReady || drive.TotalSize <= 0)
            {
                return Task.FromResult(new RawPathCapacitySample(false, 0, 0, "UNREACHABLE", "ボリューム情報を取得できません。"));
            }

            long totalLinux = drive.TotalSize;
            long freeLinux = Math.Clamp(drive.AvailableFreeSpace, 0, totalLinux);
            return Task.FromResult(new RawPathCapacitySample(true, totalLinux, freeLinux));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(new RawPathCapacitySample(false, 0, 0, "ACCESS_DENIED", "アクセス権限が不足しています。"));
        }
        catch (IOException)
        {
            return Task.FromResult(new RawPathCapacitySample(false, 0, 0, "UNREACHABLE", "I/O エラーにより容量を取得できませんでした。"));
        }
        catch
        {
            return Task.FromResult(new RawPathCapacitySample(false, 0, 0, "UNREACHABLE", "容量情報を取得できませんでした。"));
        }
    }

    /// <summary>
    /// [NormalizeDriveKey] 重複排除用の正規化ドライブキーを生成します。
    /// </summary>
    internal static string NormalizeDriveKey(string rawName)
    {
        string trimmed = rawName.Trim();
        if (OperatingSystem.IsWindows())
        {
            return trimmed.ToUpperInvariant();
        }

        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : trimmed;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceExW(
        string lpDirectoryName,
        out ulong lpFreeBytesAvailableToCaller,
        out ulong lpTotalNumberOfBytes,
        out ulong lpTotalNumberOfFreeBytes);
}

/// <summary>
/// [StorageTelemetryService] 物理ドライブ重複排除・60 秒キャッシュ・SMB/UNC 毎マウント 3 秒タイムアウト隔離を実装するストレージ容量サービス。
/// </summary>
public sealed partial class StorageTelemetryService(
    IStorageVolumeProbe probe,
    TimeProvider? timeProvider = null,
    ILocalVfsPathResolver? localPathResolver = null,
    ISmbVirtualDrivePathResolver? smbPathResolver = null) : IStorageTelemetryService
{
    /// <summary>ストレージ容量キャッシュ保持時間 (秒) の DB 設定キー。</summary>
    public const string CacheSecondsSettingKey = "telemetry.storage.cache_seconds";

    /// <summary>SMB/UNC 毎マウントタイムアウト (秒) の DB 設定キー。</summary>
    public const string SmbTimeoutSecondsSettingKey = "telemetry.storage.smb_timeout_sec";

    /// <summary>既定キャッシュ秒数。</summary>
    public const int DefaultCacheSeconds = 60;

    /// <summary>既定 SMB/UNC タイムアウト秒数。</summary>
    public const int DefaultSmbTimeoutSeconds = 3;

    private const int MaxConcurrentMountProbes = 4;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private StorageTelemetryResponse? _cachedResponse;
    private DateTimeOffset _cachedAtUtc;

    /// <summary>
    /// [GetStorageTelemetryAsync] 物理ドライブおよび VFS マウント容量をキャッシュまたは実計測で返します。
    /// </summary>
    /// <param name="db">設定・マウント読込用 DbContext。</param>
    /// <param name="forceRefresh">キャッシュを無視して再計測する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ストレージ容量テレメトリ応答。</returns>
    /// <remarks>
    /// 注意点：資格情報・接続文字列・例外スタックトレースは一切含めず、応答しない SMB/UNC マウントは個別 3 秒タイムアウトで隔離します。
    /// </remarks>
    public async Task<StorageTelemetryResponse> GetStorageTelemetryAsync(
        JinraiFtpdDbContext db,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        int cacheSeconds = await SystemTelemetryService.ReadClampedIntSettingAsync(
            db, CacheSecondsSettingKey, DefaultCacheSeconds, 10, 3600, ct);
        int smbTimeoutSeconds = await SystemTelemetryService.ReadClampedIntSettingAsync(
            db, SmbTimeoutSecondsSettingKey, DefaultSmbTimeoutSeconds, 1, 15, ct);

        await _cacheLock.WaitAsync(ct);
        try
        {
            DateTimeOffset now = _time.GetUtcNow();
            if (!forceRefresh
                && _cachedResponse is not null
                && (now - _cachedAtUtc) < TimeSpan.FromSeconds(cacheSeconds))
            {
                return _cachedResponse with { FromCache = true };
            }

            IReadOnlyList<PhysicalDriveTelemetryDto> physicalDrives = BuildDeduplicatedPhysicalDrives();
            List<MountEntity> mounts = await db.Mounts
                .AsNoTracking()
                .Where(m => m.IsEnabled)
                .OrderBy(m => m.VirtualPath)
                .ToListAsync(ct);

            IReadOnlyList<VfsMountStorageTelemetryDto> mountResults = await ProbeMountsWithIsolationAsync(
                mounts, smbTimeoutSeconds, ct);

            var snapshot = new StorageTelemetryResponse(
                SampledAtUtc: _time.GetUtcNow(),
                FromCache: false,
                CacheSeconds: cacheSeconds,
                SmbTimeoutSeconds: smbTimeoutSeconds,
                PhysicalDrives: physicalDrives,
                VfsMounts: mountResults);

            _cachedResponse = snapshot;
            _cachedAtUtc = snapshot.SampledAtUtc;
            return snapshot;
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    /// <summary>
    /// [BuildDeduplicatedPhysicalDrives] 物理ドライブ候補を正規化ドライブキーで重複排除し DTO 配列へ変換します。
    /// </summary>
    private IReadOnlyList<PhysicalDriveTelemetryDto> BuildDeduplicatedPhysicalDrives()
    {
        StringComparer comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var results = new List<PhysicalDriveTelemetryDto>();

        foreach (RawPhysicalDriveSample sample in probe.EnumeratePhysicalDrives())
        {
            string normalizedKey = OsStorageVolumeProbe.NormalizeDriveKey(sample.DriveKey);
            if (string.IsNullOrWhiteSpace(normalizedKey) || !seen.Add(normalizedKey))
            {
                continue;
            }

            long total = Math.Max(0, sample.TotalBytes);
            long free = Math.Clamp(sample.FreeBytes, 0, total);
            long used = total - free;
            double usagePct = total > 0 ? Math.Round((double)used / total * 100.0, 1) : 0;
            string status = !sample.Reachable ? "UNREACHABLE" : (usagePct >= 90.0 ? "HIGH" : "OK");

            results.Add(new PhysicalDriveTelemetryDto(
                DriveKey: normalizedKey,
                Label: string.IsNullOrWhiteSpace(sample.Label) ? normalizedKey : sample.Label,
                FileSystem: sample.FileSystem ?? string.Empty,
                DriveType: sample.DriveType ?? string.Empty,
                TotalBytes: total,
                UsedBytes: used,
                FreeBytes: free,
                UsagePercent: usagePct,
                Reachable: sample.Reachable,
                Status: status,
                ErrorCode: sample.ErrorCode));
        }

        return results;
    }

    /// <summary>
    /// [ProbeMountsWithIsolationAsync] VFS マウントを並列度制限付きで計測し、応答遅延した SMB/UNC マウントを個別タイムアウトで切り離します。
    /// </summary>
    private async Task<IReadOnlyList<VfsMountStorageTelemetryDto>> ProbeMountsWithIsolationAsync(
        IReadOnlyList<MountEntity> mounts,
        int smbTimeoutSeconds,
        CancellationToken ct)
    {
        if (mounts.Count == 0)
        {
            return [];
        }

        using var throttle = new SemaphoreSlim(MaxConcurrentMountProbes, MaxConcurrentMountProbes);
        Task<VfsMountStorageTelemetryDto>[] tasks = mounts
            .Select(m => ProbeSingleMountAsync(m, smbTimeoutSeconds, throttle, ct))
            .ToArray();
        return await Task.WhenAll(tasks);
    }

    /// <summary>
    /// [ProbeSingleMountAsync] 単一マウントのターゲットパスを解決・サニタイズし、タイムアウト付きで容量を取得します。
    /// </summary>
    private async Task<VfsMountStorageTelemetryDto> ProbeSingleMountAsync(
        MountEntity mount,
        int smbTimeoutSeconds,
        SemaphoreSlim throttle,
        CancellationToken ct)
    {
        await throttle.WaitAsync(ct);
        try
        {
            (string rawTarget, bool isSmbProvider) = ExtractPrimaryMountTarget(mount);
            if (string.IsNullOrWhiteSpace(rawTarget))
            {
                return new VfsMountStorageTelemetryDto(
                    MountId: mount.Id,
                    VirtualPath: mount.VirtualPath,
                    ProviderType: mount.ProviderType,
                    StorageKind: isSmbProvider ? "SMB/UNC" : mount.ProviderType,
                    TargetDisplay: "(未設定)",
                    TotalBytes: null,
                    UsedBytes: null,
                    FreeBytes: null,
                    UsagePercent: null,
                    Reachable: false,
                    Status: "UNREACHABLE",
                    ErrorCode: "INVALID_TARGET",
                    ErrorMessage: "マウント先のパスが設定されていません。");
            }

            string resolvedPath = rawTarget;
            bool isVirtualSmbDrive = false;
            if (smbPathResolver is not null)
            {
                SmbVirtualDriveResolutionResult smbRes = smbPathResolver.ResolvePath(rawTarget);
                if (!smbRes.Succeeded)
                {
                    return new VfsMountStorageTelemetryDto(
                        MountId: mount.Id,
                        VirtualPath: mount.VirtualPath,
                        ProviderType: mount.ProviderType,
                        StorageKind: "SMB/UNC",
                        TargetDisplay: SanitizeTargetForDisplay(rawTarget),
                        TotalBytes: null,
                        UsedBytes: null,
                        FreeBytes: null,
                        UsagePercent: null,
                        Reachable: false,
                        Status: "UNREACHABLE",
                        ErrorCode: "UNREACHABLE",
                        ErrorMessage: "仮想ドライブに割り当てられた共有を利用できません。");
                }

                isVirtualSmbDrive = smbRes.IsVirtualDrivePath;
                if (!string.IsNullOrWhiteSpace(smbRes.ResolvedPath))
                {
                    resolvedPath = smbRes.ResolvedPath;
                }
            }

            if (localPathResolver is not null && !isVirtualSmbDrive)
            {
                if (localPathResolver.TryResolvePhysicalPath(resolvedPath, out string mapped, out _))
                {
                    resolvedPath = mapped;
                }
            }

            bool isNetwork = isSmbProvider || isVirtualSmbDrive || IsUncLikePath(resolvedPath) || IsUncLikePath(rawTarget);
            string storageKind = isNetwork ? "SMB/UNC" : "Local";
            string targetDisplay = SanitizeTargetForDisplay(rawTarget);
            TimeSpan timeout = TimeSpan.FromSeconds(isNetwork ? smbTimeoutSeconds : Math.Max(smbTimeoutSeconds, 5));

            RawPathCapacitySample result = await ExecuteWithHardTimeoutAsync(resolvedPath, isNetwork, timeout, ct);
            if (!result.Reachable)
            {
                string status = string.Equals(result.ErrorCode, "TIMEOUT", StringComparison.Ordinal) ? "TIMEOUT" : "UNREACHABLE";
                return new VfsMountStorageTelemetryDto(
                    MountId: mount.Id,
                    VirtualPath: mount.VirtualPath,
                    ProviderType: mount.ProviderType,
                    StorageKind: storageKind,
                    TargetDisplay: targetDisplay,
                    TotalBytes: null,
                    UsedBytes: null,
                    FreeBytes: null,
                    UsagePercent: null,
                    Reachable: false,
                    Status: status,
                    ErrorCode: result.ErrorCode ?? "UNREACHABLE",
                    ErrorMessage: SanitizeErrorMessage(result.ErrorMessage));
            }

            long total = Math.Max(0, result.TotalBytes);
            long free = Math.Clamp(result.FreeBytes, 0, total);
            long used = total - free;
            double usagePct = total > 0 ? Math.Round((double)used / total * 100.0, 1) : 0;
            return new VfsMountStorageTelemetryDto(
                MountId: mount.Id,
                VirtualPath: mount.VirtualPath,
                ProviderType: mount.ProviderType,
                StorageKind: storageKind,
                TargetDisplay: targetDisplay,
                TotalBytes: total,
                UsedBytes: used,
                FreeBytes: free,
                UsagePercent: usagePct,
                Reachable: true,
                Status: usagePct >= 90.0 ? "HIGH" : "OK");
        }
        finally
        {
            throttle.Release();
        }
    }

    /// <summary>
    /// [ExecuteWithHardTimeoutAsync] CancellationToken を無視するネイティブ I/O ブロックにも備え、Task.WhenAny で必ず指定秒数で切り離します。
    /// </summary>
    private async Task<RawPathCapacitySample> ExecuteWithHardTimeoutAsync(
        string resolvedPath,
        bool isNetwork,
        TimeSpan timeout,
        CancellationToken outerCt)
    {
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        probeCts.CancelAfter(timeout);

        Task<RawPathCapacitySample> probeTask = Task.Run(
            () => probe.QueryPathCapacityAsync(resolvedPath, isNetwork, probeCts.Token),
            CancellationToken.None);

        // タイムアウト後に遅延完了したタスクの未観測例外を確実に吸収する
        _ = probeTask.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        Task delayTask = Task.Delay(timeout, outerCt);
        Task completed = await Task.WhenAny(probeTask, delayTask);
        if (completed == probeTask)
        {
            try
            {
                return await probeTask;
            }
            catch (OperationCanceledException) when (!outerCt.IsCancellationRequested)
            {
                return new RawPathCapacitySample(false, 0, 0, "TIMEOUT", $"接続タイムアウト ({(int)Math.Ceiling(timeout.TotalSeconds)} 秒)");
            }
            catch
            {
                return new RawPathCapacitySample(false, 0, 0, "UNREACHABLE", "容量情報を取得できませんでした。");
            }
        }

        outerCt.ThrowIfCancellationRequested();
        return new RawPathCapacitySample(
            Reachable: false,
            TotalBytes: 0,
            FreeBytes: 0,
            ErrorCode: "TIMEOUT",
            ErrorMessage: $"接続タイムアウト ({(int)Math.Ceiling(timeout.TotalSeconds)} 秒)");
    }

    /// <summary>
    /// [ExtractPrimaryMountTarget] マウント設定文字列から代表パスと SMB/ネットワーク種別フラグを取り出します。
    /// </summary>
    private static (string Target, bool IsSmbProvider) ExtractPrimaryMountTarget(MountEntity mount)
    {
        bool isSmbProvider = mount.ProviderType.Contains("smb", StringComparison.OrdinalIgnoreCase)
            || mount.ProviderType.Contains("cifs", StringComparison.OrdinalIgnoreCase)
            || mount.ProviderType.Contains("network", StringComparison.OrdinalIgnoreCase);

        string raw = mount.ProviderConfigEnc?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw))
        {
            return (string.Empty, isSmbProvider);
        }

        string firstPart = raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? string.Empty;
        return (firstPart, isSmbProvider);
    }

    /// <summary>
    /// [IsUncLikePath] パス文字列が UNC / SMB 形式かを判定します。
    /// </summary>
    private static bool IsUncLikePath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal)
        || path.StartsWith("//", StringComparison.Ordinal)
        || path.StartsWith("smb://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [SanitizeTargetForDisplay] 表示用ターゲットパスから URL 埋め込み資格情報やクエリ文字列を除去します。
    /// </summary>
    internal static string SanitizeTargetForDisplay(string rawTarget)
    {
        string trimmed = rawTarget.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && !string.IsNullOrEmpty(uri.UserInfo))
        {
            string path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
            return $"{uri.Scheme}://{uri.Host}{path}";
        }

        return UserInfoPattern().Replace(trimmed, "$1");
    }

    /// <summary>
    /// [SanitizeErrorMessage] 内部スタックトレースや過長文字列を除去した短い表示エラー文を返します。
    /// </summary>
    private static string SanitizeErrorMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "到達できません。";
        }

        string singleLine = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (singleLine.Contains("Exception", StringComparison.OrdinalIgnoreCase) || singleLine.Contains(" at ", StringComparison.Ordinal))
        {
            return "容量情報の取得に失敗しました。";
        }

        return singleLine.Length > 120 ? singleLine[..120] + "..." : singleLine;
    }

    [GeneratedRegex(@"(://)[^/\s@]+@", RegexOptions.Compiled)]
    private static partial Regex UserInfoPattern();
}
