using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;

namespace VirtualFTP.UnitTests.Engine;

public sealed class HandleTableTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"vftp_ht_test_{Guid.NewGuid():N}");

    public HandleTableTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task ST006_ValidateAndTouch_RejectsDifferentEngineOrSessionToken()
    {
        var sut = new HandleTable();
        using LocalStorageProvider provider = LocalStorageProvider.Create(_tempDir).Value!;
        IStorageWriteHandle writeHandle = (await provider.OpenWriteAsync("a.txt", "tx-1", WriteMode.CreateNew, 0)).Value!;

        string handleId = sut.RegisterWriteHandle(
            engineId: "engine-1",
            sessionToken: "sess-alice",
            transferId: "tx-1",
            userId: Guid.NewGuid(),
            mountId: Guid.NewGuid(),
            targetRelativePath: "a.txt",
            tempRelativePath: writeHandle.TempRelativePath,
            storageProvider: provider,
            writeHandle: writeHandle);

        handleId.Length.Should().Be(43);

        VfsResult<ActiveHandleContext> wrongEngine = await sut.ValidateAndTouchAsync(
            handleId, HandleKind.Write, "engine-2", "sess-alice");
        wrongEngine.IsSuccess.Should().BeFalse();
        wrongEngine.ErrorCode.Should().Be(ErrorCode.AccessDenied);

        VfsResult<ActiveHandleContext> wrongSession = await sut.ValidateAndTouchAsync(
            handleId, HandleKind.Write, "engine-1", "sess-bob");
        wrongSession.IsSuccess.Should().BeFalse();
        wrongSession.ErrorCode.Should().Be(ErrorCode.AccessDenied);

        await sut.RemoveAndDisposeHandleAsync(handleId, abortWrite: true);
    }

    [Fact]
    public async Task ValidateAndTouch_ExpiresAfterIdleTimeout()
    {
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero));
        var sut = new HandleTable(new HandleTableOptions(TimeSpan.FromSeconds(300), TimeSpan.FromHours(24)), time);
        using LocalStorageProvider provider = LocalStorageProvider.Create(_tempDir).Value!;
        IStorageWriteHandle writeHandle = (await provider.OpenWriteAsync("b.txt", "tx-2", WriteMode.CreateNew, 0)).Value!;

        string handleId = sut.RegisterWriteHandle(
            "engine-1", "sess-1", "tx-2", Guid.NewGuid(), Guid.NewGuid(),
            "b.txt", writeHandle.TempRelativePath, provider, writeHandle);

        time.Advance(TimeSpan.FromSeconds(301));

        VfsResult<ActiveHandleContext> expired = await sut.ValidateAndTouchAsync(
            handleId, HandleKind.Write, "engine-1", "sess-1");
        expired.IsSuccess.Should().BeFalse();
        expired.ErrorCode.Should().Be(ErrorCode.HandleExpired);
    }

    [Fact]
    public async Task InvalidateByEngine_AbortsAndDeletesInFlightTempFiles()
    {
        var sut = new HandleTable();
        using LocalStorageProvider provider = LocalStorageProvider.Create(_tempDir).Value!;
        IStorageWriteHandle writeHandle = (await provider.OpenWriteAsync("c.txt", "tx-3", WriteMode.CreateNew, 0)).Value!;
        string tempFullPath = Path.Combine(_tempDir, writeHandle.TempRelativePath);
        File.Exists(tempFullPath).Should().BeTrue();

        sut.RegisterWriteHandle(
            "engine-1", "sess-1", "tx-3", Guid.NewGuid(), Guid.NewGuid(),
            "c.txt", writeHandle.TempRelativePath, provider, writeHandle);

        int invalidated = await sut.InvalidateByEngineAsync("engine-1");
        invalidated.Should().Be(1);
        File.Exists(tempFullPath).Should().BeFalse();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}

