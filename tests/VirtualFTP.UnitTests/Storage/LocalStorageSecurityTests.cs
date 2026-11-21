using System.Diagnostics;
using System.Text;
using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;

namespace VirtualFTP.UnitTests.Storage;

public sealed class LocalStorageSecurityTests : IDisposable
{
    private readonly string _testRoot = Path.Combine(Path.GetTempPath(), $"vftp_local_test_{Guid.NewGuid():N}");
    private readonly string _mountRoot;
    private readonly string _outsideRoot;

    public LocalStorageSecurityTests()
    {
        _mountRoot = Path.Combine(_testRoot, "mount");
        _outsideRoot = Path.Combine(_testRoot, "outside");
        Directory.CreateDirectory(_mountRoot);
        Directory.CreateDirectory(_outsideRoot);
        File.WriteAllText(Path.Combine(_outsideRoot, "secret.txt"), "top-secret");
    }

    [Fact]
    public async Task ST001_LocalStorageProvider_BlocksSymlinkAndJunctionEscape()
    {
        string escapeLinkPath = Path.Combine(_mountRoot, "escape");
        bool linkCreated = TryCreateDirectoryLink(escapeLinkPath, _outsideRoot);
        if (!linkCreated)
        {
            return;
        }

        VfsResult<LocalStorageProvider> providerResult = LocalStorageProvider.Create(_mountRoot);
        providerResult.IsSuccess.Should().BeTrue();
        using LocalStorageProvider provider = providerResult.Value!;

        VfsResult<StorageEntryInfo> entryResult = await provider.GetEntryAsync("escape/secret.txt");
        entryResult.IsSuccess.Should().BeFalse();
        entryResult.ErrorCode.Should().Be(ErrorCode.AccessDenied);

        VfsResult<IStorageReadHandle> readResult = await provider.OpenReadAsync("escape/secret.txt", 0);
        readResult.IsSuccess.Should().BeFalse();
        readResult.ErrorCode.Should().Be(ErrorCode.AccessDenied);
    }

    [Fact]
    public async Task LocalStorageProvider_SupportsThreePhaseWriteAndAtomicCommit()
    {
        VfsResult<LocalStorageProvider> providerResult = LocalStorageProvider.Create(_mountRoot);
        providerResult.IsSuccess.Should().BeTrue();
        using LocalStorageProvider provider = providerResult.Value!;

        VfsResult<IStorageWriteHandle> writeOpen = await provider.OpenWriteAsync(
            "docs/hello.txt",
            "tx-100",
            WriteMode.CreateNew,
            0);
        writeOpen.IsSuccess.Should().BeTrue();

        await using IStorageWriteHandle writeHandle = writeOpen.Value!;
        byte[] payload = Encoding.UTF8.GetBytes("Hello VirtualFTP!");
        VfsResult<int> writeRes = await writeHandle.WriteAsync(payload, 0);
        writeRes.IsSuccess.Should().BeTrue();

        VfsResult<StorageEntryInfo> commitRes = await provider.CommitWriteAsync(writeHandle);
        commitRes.IsSuccess.Should().BeTrue();
        commitRes.Value!.SizeBytes.Should().Be(payload.Length);

        VfsResult<IStorageReadHandle> readOpen = await provider.OpenReadAsync("docs/hello.txt", 0);
        readOpen.IsSuccess.Should().BeTrue();
        await using IStorageReadHandle readHandle = readOpen.Value!;
        byte[] buffer = new byte[64];
        VfsResult<int> readRes = await readHandle.ReadAsync(buffer, 0);
        readRes.IsSuccess.Should().BeTrue();
        Encoding.UTF8.GetString(buffer, 0, readRes.Value).Should().Be("Hello VirtualFTP!");
    }

    private static bool TryCreateDirectoryLink(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            proc?.WaitForExit(5000);
            return proc?.ExitCode == 0;
        }

        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot))
            {
                Directory.Delete(_testRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}

