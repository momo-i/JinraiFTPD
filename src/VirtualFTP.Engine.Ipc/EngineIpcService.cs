using System.Buffers;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Settings;
using VirtualFTP.Application.Telemetry;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Contracts.Ipc.V1;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Vfs;
using CoreErrorCode = VirtualFTP.Core.ErrorCode;
using CoreWriteMode = VirtualFTP.Core.WriteMode;
using ProtoErrorCode = VirtualFTP.Contracts.Ipc.V1.ErrorCode;
using ProtoOperationStatus = VirtualFTP.Contracts.Ipc.V1.OperationStatus;
using ProtoWriteMode = VirtualFTP.Contracts.Ipc.V1.WriteMode;

namespace VirtualFTP.Engine.Ipc;

public sealed record EngineIpcOptions(
    uint SupportedProtocolMajorVersion = 1,
    uint DefaultChunkSizeBytes = 131_072,
    uint MaxConnections = 2_000,
    uint MaxConnectionsPerIp = 50,
    uint UnaryRpcTimeoutMs = 5_000,
    uint HandleIdleTimeoutSeconds = 300,
    ulong MaxHandleLifetimeSeconds = 86_400,
    ulong GlobalBandwidthLimitBps = 0);

public sealed class EngineIpcService(
    ISessionManager sessionManager,
    IVfsContextProvider vfsContextProvider,
    VfsPathNormalizer pathNormalizer,
    AclEvaluator aclEvaluator,
    VfsService vfsService,
    QuotaCalculator quotaCalculator,
    HandleTable handleTable,
    EngineEventHub eventHub,
    ILogger<EngineIpcService> logger,
    EngineIpcOptions? options = null,
    IUserTransferStatsRecorder? statsRecorder = null,
    IHostApplicationLifetime? appLifetime = null,
    EngineRuntimeSettingsStore? settingsStore = null,
    IDashboardTelemetryService? telemetry = null) : EngineControlService.EngineControlServiceBase
{
    private readonly EngineIpcOptions _options = options ?? new EngineIpcOptions();
    private ulong _activeConfigGeneration = 1;

    public override async Task<RegisterEngineResponse> RegisterEngine(
        RegisterEngineRequest request,
        ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.EngineId))
        {
            return new RegisterEngineResponse
            {
                Status = FailureStatus(CoreErrorCode.AccessDenied, "Engine ID is required."),
                ProtocolMajorVersion = _options.SupportedProtocolMajorVersion,
            };
        }

        if (request.ProtocolMajorVersion != _options.SupportedProtocolMajorVersion)
        {
            logger.LogWarning(
                "Rejected engine registration due to protocol mismatch. EngineId={EngineId}, ClientMajor={ClientMajor}, SupportedMajor={SupportedMajor}",
                request.EngineId,
                request.ProtocolMajorVersion,
                _options.SupportedProtocolMajorVersion);

            return new RegisterEngineResponse
            {
                Status = FailureStatus(
                    CoreErrorCode.EngineVersionUnsupported,
                    $"Unsupported protocol major version {request.ProtocolMajorVersion}."),
                ProtocolMajorVersion = _options.SupportedProtocolMajorVersion,
            };
        }

        int invalidatedHandles = await handleTable.InvalidateByEngineAsync(request.EngineId, context.CancellationToken);
        int revokedSessions = sessionManager.RevokeEngineSessions(request.EngineId);

        logger.LogInformation(
            "Registered engine {EngineId} (PID={Pid}, Version={Version}). Invalidated {Handles} handles and {Sessions} sessions.",
            request.EngineId,
            request.Pid,
            request.EngineVersion,
            invalidatedHandles,
            revokedSessions);

        telemetry?.RecordEngineConnected(request.EngineId);

        return new RegisterEngineResponse
        {
            Status = OkStatus(),
            ProtocolMajorVersion = _options.SupportedProtocolMajorVersion,
            ActiveConfigGeneration = settingsStore?.ActiveGeneration ?? Volatile.Read(ref _activeConfigGeneration),
            Limits = settingsStore is not null ? settingsStore.BuildRuntimeLimits(_options) : BuildRuntimeLimits(),
        };
    }

    public override Task<ReportEngineStatusResponse> ReportEngineStatus(
        ReportEngineStatusRequest request,
        ServerCallContext context)
    {
        telemetry?.RecordEngineStatus(
            (int)request.ActiveConnections,
            (int)request.ActiveTransfers,
            (long)request.BytesSentTotal,
            (long)request.BytesReceivedTotal,
            (long)request.MemoryRssBytes);

        return Task.FromResult(new ReportEngineStatusResponse
        {
            Status = OkStatus(),
        });
    }

    public override async Task WatchEngineEvents(
        IAsyncStreamReader<EngineEvent> requestStream,
        IServerStreamWriter<HostCommandEvent> responseStream,
        ServerCallContext context)
    {
        using CancellationTokenSource linkedCts = appLifetime is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, appLifetime.ApplicationStopping)
            : CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        CancellationToken ct = linkedCts.Token;

        if (ct.IsCancellationRequested)
        {
            return;
        }

        string? engineId = context.RequestHeaders.GetValue("x-engine-id");

        try
        {
            if (string.IsNullOrWhiteSpace(engineId))
            {
                if (!await requestStream.MoveNext(ct))
                {
                    return;
                }

                engineId = requestStream.Current.EngineId;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ConnectionAbortedException)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(engineId))
        {
            return;
        }

        var reader = eventHub.Subscribe(engineId);
        try
        {
            Task readLoop = Task.Run(async () =>
            {
                try
                {
                    while (await requestStream.MoveNext(ct))
                    {
                        EngineEvent evt = requestStream.Current;
                        if (evt.PayloadCase == EngineEvent.PayloadOneofCase.EngineLog && evt.EngineLog is { } logEvt)
                        {
                            telemetry?.AppendLog(
                                VirtualFtpLogLevelParser.ParseOrDefault(logEvt.Level, VirtualFtpLogLevel.Info),
                                logEvt.Category,
                                logEvt.Message);
                        }
                        if (evt.PayloadCase == EngineEvent.PayloadOneofCase.SessionCommand && evt.SessionCommand is { } cmd)
                        {
                            telemetry?.RecordSessionCommand(
                                cmd.SessionToken,
                                cmd.ClientIp,
                                cmd.Username,
                                cmd.Verb,
                                cmd.ArgRedacted,
                                cmd.ClientType,
                                cmd.CurrentVirtualCwd);
                        }
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or ConnectionAbortedException)
                {
                    // Stream closed cleanly on shutdown
                }
            }, ct);

            await foreach (HostCommandEvent cmd in reader.ReadAllAsync(ct))
            {
                await responseStream.WriteAsync(cmd, ct);
            }

            await readLoop;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ConnectionAbortedException)
        {
            // Stream closed by client or server shutdown
        }
        finally
        {
            eventHub.Unsubscribe(engineId);
        }
    }

    public override async Task<AuthenticateResponse> Authenticate(
        AuthenticateRequest request,
        ServerCallContext context)
    {
        VfsResult<ActiveSession> result = await sessionManager.AuthenticateAsync(
            request.EngineId,
            request.Username,
            request.Password,
            request.ClientIp,
            request.ClientPort,
            request.IsTls,
            request.Protocol,
            context.CancellationToken);

        if (!result.IsSuccess || result.Value is null)
        {
            telemetry?.AppendLog("WARN", $"Login failed for '{request.Username}' ({request.ClientIp}): {result.DebugMessage}");
            return new AuthenticateResponse
            {
                Status = FailureStatus(result.ErrorCode, result.DebugMessage),
            };
        }

        ActiveSession session = result.Value;
        telemetry?.RecordSessionAuthenticated(session);
        return new AuthenticateResponse
        {
            Status = OkStatus(),
            SessionToken = session.SessionToken,
            UserId = session.UserId.ToString("D"),
            HomeVirtualPath = session.HomeVirtualPath.Value,
            UserBandwidthLimitBps = (ulong)Math.Max(0, session.BandwidthLimitBps),
            ExpiresAt = Timestamp.FromDateTimeOffset(session.ExpiresAtUtc),
        };
    }

    public override Task<ValidateSessionResponse> ValidateSession(
        ValidateSessionRequest request,
        ServerCallContext context)
    {
        VfsResult<ActiveSession> result = sessionManager.ValidateSession(request.EngineId, request.SessionToken);
        if (!result.IsSuccess || result.Value is null)
        {
            return Task.FromResult(new ValidateSessionResponse
            {
                Status = FailureStatus(result.ErrorCode, result.DebugMessage),
                IsValid = false,
            });
        }

        return Task.FromResult(new ValidateSessionResponse
        {
            Status = OkStatus(),
            IsValid = true,
            ExpiresAt = Timestamp.FromDateTimeOffset(result.Value.ExpiresAtUtc),
        });
    }

    public override async Task<CloseSessionResponse> CloseSession(
        CloseSessionRequest request,
        ServerCallContext context)
    {
        await handleTable.InvalidateBySessionAsync(request.EngineId, request.SessionToken, context.CancellationToken);
        sessionManager.CloseSession(request.EngineId, request.SessionToken);
        telemetry?.RecordSessionClosed(request.SessionToken, string.IsNullOrWhiteSpace(request.Reason) ? "QUIT" : request.Reason);

        return new CloseSessionResponse
        {
            Status = OkStatus(),
        };
    }

    public override async Task<AuthorizePathResponse> AuthorizePath(
        AuthorizePathRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            MapPermission(request.Operation),
            requireWritableMount: RequiresWrite(request.Operation),
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return new AuthorizePathResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
                IsAllowed = false,
            };
        }

        return new AuthorizePathResponse
        {
            Status = OkStatus(),
            NormalizedVirtualPath = resolved.Value.ResolvedMount.NormalizedVirtualPath.Value,
            IsAllowed = true,
        };
    }

    public override async Task<GetEntryResponse> GetEntry(
        GetEntryRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            VfsPermission.List,
            requireWritableMount: false,
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return new GetEntryResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
            };
        }

        if (resolved.Value.IsSynthesizedVirtualDirectory)
        {
            string synthPath = resolved.Value.ResolvedMount.NormalizedVirtualPath.Value;
            string synthName = synthPath == "/" ? "/" : synthPath.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];
            var synthEntry = new StorageEntryInfo(
                synthName,
                string.Empty,
                IsDirectory: true,
                SizeBytes: 0,
                ModifiedAtUtc: DateTimeOffset.UtcNow,
                DisplayPermissions: 0x1ED);

            return new GetEntryResponse
            {
                Status = OkStatus(),
                Entry = ToProtoEntry(synthEntry, synthPath),
            };
        }

        VfsResult<StorageEntryInfo> entryResult = await vfsService.GetEntryUnionAsync(
            resolved.Value.Mount.AllProviders,
            resolved.Value.ResolvedMount.ProviderRelativePath,
            context.CancellationToken);

        if (!entryResult.IsSuccess || entryResult.Value is null)
        {
            return new GetEntryResponse
            {
                Status = FailureStatus(entryResult.ErrorCode, entryResult.DebugMessage),
            };
        }

        return new GetEntryResponse
        {
            Status = OkStatus(),
            Entry = ToProtoEntry(entryResult.Value, resolved.Value.ResolvedMount.NormalizedVirtualPath.Value),
        };
    }

    public override async Task ListDirectory(
        ListDirectoryRequest request,
        IServerStreamWriter<ListDirectoryResponse> responseStream,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            VfsPermission.List,
            requireWritableMount: false,
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            await responseStream.WriteAsync(new ListDirectoryResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
                IsLast = true,
            }, context.CancellationToken);
            return;
        }

        int batchSize = request.BatchSize > 0 ? (int)Math.Min(request.BatchSize, 1000) : 128;
        string normalizedDir = resolved.Value.ResolvedMount.NormalizedVirtualPath.Value;
        string baseVirtualDir = normalizedDir.TrimEnd('/');
        var batch = new List<VfsEntry>(batchSize);
        var seenNames = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        if (!resolved.Value.IsSynthesizedVirtualDirectory)
        {
            await foreach (StorageEntryInfo item in vfsService.ListDirectoryUnionAsync(
                resolved.Value.Mount.AllProviders,
                resolved.Value.ResolvedMount.ProviderRelativePath,
                context.CancellationToken))
            {
                seenNames.Add(item.Name);
                string entryVirtualPath = string.Concat(baseVirtualDir, "/", item.Name);
                batch.Add(ToProtoEntry(item, entryVirtualPath));

                if (batch.Count >= batchSize)
                {
                    var chunk = new ListDirectoryResponse
                    {
                        Status = OkStatus(),
                        IsLast = false,
                    };
                    chunk.Entries.AddRange(batch);
                    await responseStream.WriteAsync(chunk, context.CancellationToken);
                    batch.Clear();
                }
            }
        }

        string prefix = normalizedDir == "/" ? "/" : normalizedDir + "/";
        foreach (MountContext m in resolved.Value.AllMounts)
        {
            if (!m.IsEnabled || !m.VirtualPath.Value.StartsWith(prefix, StringComparison.Ordinal) || m.VirtualPath.Value == normalizedDir)
            {
                continue;
            }

            string remainder = m.VirtualPath.Value[prefix.Length..];
            int slashIdx = remainder.IndexOf('/');
            string childName = slashIdx >= 0 ? remainder[..slashIdx] : remainder;
            if (string.IsNullOrEmpty(childName) || !seenNames.Add(childName))
            {
                continue;
            }

            string entryVirtualPath = string.Concat(baseVirtualDir, "/", childName);
            var synthDir = new StorageEntryInfo(
                childName,
                childName,
                IsDirectory: true,
                SizeBytes: 0,
                ModifiedAtUtc: DateTimeOffset.UtcNow,
                DisplayPermissions: 0x1ED);
            batch.Add(ToProtoEntry(synthDir, entryVirtualPath));

            if (batch.Count >= batchSize)
            {
                var chunk = new ListDirectoryResponse
                {
                    Status = OkStatus(),
                    IsLast = false,
                };
                chunk.Entries.AddRange(batch);
                await responseStream.WriteAsync(chunk, context.CancellationToken);
                batch.Clear();
            }
        }

        var finalChunk = new ListDirectoryResponse
        {
            Status = OkStatus(),
            IsLast = true,
        };
        finalChunk.Entries.AddRange(batch);
        await responseStream.WriteAsync(finalChunk, context.CancellationToken);
    }

    public override async Task<CreateDirectoryResponse> CreateDirectory(
        CreateDirectoryRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            VfsPermission.CreateDir,
            requireWritableMount: true,
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return new CreateDirectoryResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
            };
        }

        VfsResult<StorageEntryInfo> created = await resolved.Value.Mount.StorageProvider.CreateDirectoryAsync(
            resolved.Value.ResolvedMount.ProviderRelativePath,
            context.CancellationToken);

        if (!created.IsSuccess || created.Value is null)
        {
            return new CreateDirectoryResponse
            {
                Status = FailureStatus(created.ErrorCode, created.DebugMessage),
            };
        }

        telemetry?.RecordVfsOperation(
            request.SessionToken,
            "MKDIR",
            resolved.Value.ResolvedMount.NormalizedVirtualPath.Value);

        return new CreateDirectoryResponse
        {
            Status = OkStatus(),
            Entry = ToProtoEntry(created.Value, resolved.Value.ResolvedMount.NormalizedVirtualPath.Value),
        };
    }

    public override async Task<DeleteEntryResponse> DeleteEntry(
        DeleteEntryRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            VfsPermission.Delete,
            requireWritableMount: true,
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return new DeleteEntryResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
            };
        }

        VfsResult deleted = VfsResult.Failure(CoreErrorCode.PathNotFound, "Entry not found.");
        foreach (IStorageProvider provider in resolved.Value.Mount.AllProviders)
        {
            VfsResult<StorageEntryInfo> probe = await vfsService.GetEntryAsync(
                provider,
                resolved.Value.ResolvedMount.ProviderRelativePath,
                context.CancellationToken);

            if (probe.IsSuccess)
            {
                deleted = await provider.DeleteEntryAsync(
                    resolved.Value.ResolvedMount.ProviderRelativePath,
                    request.DirectoryOnly,
                    context.CancellationToken);
                break;
            }
        }

        if (deleted.IsSuccess)
        {
            telemetry?.RecordVfsOperation(
                request.SessionToken,
                "DEL",
                resolved.Value.ResolvedMount.NormalizedVirtualPath.Value);
        }

        return new DeleteEntryResponse
        {
            Status = deleted.IsSuccess ? OkStatus() : FailureStatus(deleted.ErrorCode, deleted.DebugMessage),
        };
    }

    public override async Task<MoveEntryResponse> MoveEntry(
        MoveEntryRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> sourceResolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.SourcePath,
            VfsPermission.Rename,
            requireWritableMount: true,
            context.CancellationToken);

        if (!sourceResolved.IsSuccess || sourceResolved.Value is null)
        {
            return new MoveEntryResponse
            {
                Status = FailureStatus(sourceResolved.ErrorCode, sourceResolved.DebugMessage),
            };
        }

        VfsResult<ResolvedAccessContext> destResolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.DestinationPath,
            VfsPermission.Write,
            requireWritableMount: true,
            context.CancellationToken);

        if (!destResolved.IsSuccess || destResolved.Value is null)
        {
            return new MoveEntryResponse
            {
                Status = FailureStatus(destResolved.ErrorCode, destResolved.DebugMessage),
            };
        }

        if (sourceResolved.Value.Mount.MountId != destResolved.Value.Mount.MountId)
        {
            return new MoveEntryResponse
            {
                Status = FailureStatus(CoreErrorCode.AccessDenied, "Cross-mount move is not supported."),
            };
        }

        IStorageProvider moveProvider = sourceResolved.Value.Mount.StorageProvider;
        foreach (IStorageProvider provider in sourceResolved.Value.Mount.AllProviders)
        {
            VfsResult<StorageEntryInfo> probe = await vfsService.GetEntryAsync(
                provider,
                sourceResolved.Value.ResolvedMount.ProviderRelativePath,
                context.CancellationToken);
            if (probe.IsSuccess)
            {
                moveProvider = provider;
                break;
            }
        }

        VfsResult<StorageEntryInfo> moved = await moveProvider.MoveEntryAsync(
            sourceResolved.Value.ResolvedMount.ProviderRelativePath,
            destResolved.Value.ResolvedMount.ProviderRelativePath,
            context.CancellationToken);

        if (moved.IsSuccess && moved.Value is not null)
        {
            telemetry?.RecordVfsRename(
                request.SessionToken,
                sourceResolved.Value.ResolvedMount.NormalizedVirtualPath.Value,
                destResolved.Value.ResolvedMount.NormalizedVirtualPath.Value);
        }

        if (!moved.IsSuccess || moved.Value is null)
        {
            return new MoveEntryResponse
            {
                Status = FailureStatus(moved.ErrorCode, moved.DebugMessage),
            };
        }

        return new MoveEntryResponse
        {
            Status = OkStatus(),
            Entry = ToProtoEntry(moved.Value, destResolved.Value.ResolvedMount.NormalizedVirtualPath.Value),
        };
    }

    public override async Task<OpenReadResponse> OpenRead(
        OpenReadRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            VfsPermission.Read,
            requireWritableMount: false,
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return new OpenReadResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
            };
        }

        IStorageProvider chosenProvider = resolved.Value.Mount.StorageProvider;
        VfsResult<IStorageReadHandle> openResult = VfsResult<IStorageReadHandle>.Failure(CoreErrorCode.PathNotFound, "Entry not found.");
        foreach (IStorageProvider provider in resolved.Value.Mount.AllProviders)
        {
            VfsResult<IStorageReadHandle> candidate = await provider.OpenReadAsync(
                resolved.Value.ResolvedMount.ProviderRelativePath,
                request.Offset,
                context.CancellationToken);
            if (candidate.IsSuccess && candidate.Value is not null)
            {
                chosenProvider = provider;
                openResult = candidate;
                break;
            }

            openResult = candidate;
        }

        if (!openResult.IsSuccess || openResult.Value is null)
        {
            return new OpenReadResponse
            {
                Status = FailureStatus(openResult.ErrorCode, openResult.DebugMessage),
            };
        }

        string handleId = handleTable.RegisterReadHandle(
            request.EngineId,
            request.SessionToken,
            request.TransferId,
            resolved.Value.Session.UserId,
            resolved.Value.Mount.MountId,
            resolved.Value.ResolvedMount.ProviderRelativePath,
            chosenProvider,
            openResult.Value,
            request.Offset);

        telemetry?.RecordTransferStarted(
            request.SessionToken,
            isDownload: true,
            resolved.Value.ResolvedMount.NormalizedVirtualPath.Value,
            openResult.Value.TotalSizeBytes);

        return new OpenReadResponse
        {
            Status = OkStatus(),
            ReadHandle = handleId,
            TotalSizeBytes = openResult.Value.TotalSizeBytes,
            NormalizedVirtualPath = resolved.Value.ResolvedMount.NormalizedVirtualPath.Value,
        };
    }

    public override async Task ReadFile(
        ReadFileRequest request,
        IServerStreamWriter<ReadFileResponse> responseStream,
        ServerCallContext context)
    {
        VfsResult<ActiveHandleContext> handleResult = await handleTable.ValidateAndTouchAsync(
            request.ReadHandle,
            HandleKind.Read,
            request.EngineId,
            request.SessionToken,
            context.CancellationToken);

        if (!handleResult.IsSuccess || handleResult.Value is null || handleResult.Value.ReadHandle is null)
        {
            await responseStream.WriteAsync(new ReadFileResponse
            {
                Status = FailureStatus(handleResult.ErrorCode, handleResult.DebugMessage),
                IsEof = true,
            }, context.CancellationToken);
            return;
        }

        ActiveHandleContext ctx = handleResult.Value;
        int chunkSize = ClampChunkSize(request.ChunkSizeBytes);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(chunkSize);

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                context.CancellationToken,
                ctx.CancellationSource.Token);

            long offset = ctx.InitialReadOffset;
            while (true)
            {
                VfsResult<ActiveHandleContext> touchResult = await handleTable.ValidateAndTouchAsync(
                    request.ReadHandle,
                    HandleKind.Read,
                    request.EngineId,
                    request.SessionToken,
                    linkedCts.Token);

                if (!touchResult.IsSuccess)
                {
                    await responseStream.WriteAsync(new ReadFileResponse
                    {
                        Status = FailureStatus(touchResult.ErrorCode, touchResult.DebugMessage),
                        IsEof = true,
                    }, context.CancellationToken);
                    return;
                }

                VfsResult<int> readResult = await ctx.ReadHandle.ReadAsync(
                    buffer.AsMemory(0, chunkSize),
                    offset,
                    linkedCts.Token);

                if (!readResult.IsSuccess)
                {
                    await responseStream.WriteAsync(new ReadFileResponse
                    {
                        Status = FailureStatus(readResult.ErrorCode, readResult.DebugMessage),
                        IsEof = true,
                    }, context.CancellationToken);
                    return;
                }

                int bytesRead = readResult.Value;
                if (bytesRead == 0)
                {
                    await responseStream.WriteAsync(new ReadFileResponse
                    {
                        Status = OkStatus(),
                        Data = ByteString.Empty,
                        Offset = offset,
                        IsEof = true,
                    }, linkedCts.Token);
                    return;
                }

                await responseStream.WriteAsync(new ReadFileResponse
                {
                    Status = OkStatus(),
                    Data = ByteString.CopyFrom(buffer, 0, bytesRead),
                    Offset = offset,
                    IsEof = false,
                }, linkedCts.Token);

                offset += bytesRead;
                telemetry?.RecordTransferProgress(request.SessionToken, isDownload: true, offset - ctx.InitialReadOffset);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public override async Task<CloseReadResponse> CloseRead(
        CloseReadRequest request,
        ServerCallContext context)
    {
        VfsResult<ActiveHandleContext> validation = await handleTable.ValidateAndTouchAsync(
            request.ReadHandle,
            HandleKind.Read,
            request.EngineId,
            request.SessionToken,
            context.CancellationToken);

        if (!validation.IsSuccess)
        {
            return new CloseReadResponse
            {
                Status = FailureStatus(validation.ErrorCode, validation.DebugMessage),
            };
        }

        await handleTable.RemoveAndDisposeHandleAsync(request.ReadHandle, abortWrite: false, context.CancellationToken);
        if (request.Completed && validation.Value is not null)
        {
            telemetry?.RecordTransferCompleted(request.SessionToken, isDownload: true, (long)request.BytesSent);
            if (request.BytesSent > 0 && statsRecorder is not null)
            {
                await statsRecorder.RecordDownloadAsync(validation.Value.UserId, (long)request.BytesSent, context.CancellationToken);
            }
        }
        return new CloseReadResponse
        {
            Status = OkStatus(),
        };
    }

    public override async Task<OpenWriteResponse> OpenWrite(
        OpenWriteRequest request,
        ServerCallContext context)
    {
        VfsResult<ResolvedAccessContext> resolved = await ResolveAndAuthorizeAsync(
            request.EngineId,
            request.SessionToken,
            request.CurrentVirtualCwd,
            request.TargetPath,
            VfsPermission.Write,
            requireWritableMount: true,
            context.CancellationToken);

        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return new OpenWriteResponse
            {
                Status = FailureStatus(resolved.ErrorCode, resolved.DebugMessage),
            };
        }

        ResolvedAccessContext access = resolved.Value;
        QuotaDefinition? quota = await vfsContextProvider.GetEffectiveQuotaAsync(
            access.Session.UserId,
            access.Session.GroupIds,
            access.Mount.MountId,
            context.CancellationToken);

        if (quota is not null)
        {
            VfsResult<QuotaEvaluationResult> quotaCheck = await quotaCalculator.EvaluateAsync(
                quota,
                requestedBytes: 0,
                access.Mount.StorageProvider,
                context.CancellationToken);

            if (!quotaCheck.IsSuccess)
            {
                return new OpenWriteResponse
                {
                    Status = FailureStatus(quotaCheck.ErrorCode, quotaCheck.DebugMessage),
                };
            }
        }

        VfsResult<IStorageWriteHandle> openResult = await access.Mount.StorageProvider.OpenWriteAsync(
            access.ResolvedMount.ProviderRelativePath,
            request.TransferId,
            FromProto(request.Mode),
            request.ResumeOffset,
            context.CancellationToken);

        if (!openResult.IsSuccess || openResult.Value is null)
        {
            return new OpenWriteResponse
            {
                Status = FailureStatus(openResult.ErrorCode, openResult.DebugMessage),
            };
        }

        string handleId = handleTable.RegisterWriteHandle(
            request.EngineId,
            request.SessionToken,
            request.TransferId,
            access.Session.UserId,
            access.Mount.MountId,
            access.ResolvedMount.ProviderRelativePath,
            openResult.Value.TempRelativePath,
            access.Mount.StorageProvider,
            openResult.Value);

        telemetry?.RecordTransferStarted(
            request.SessionToken,
            isDownload: false,
            access.ResolvedMount.NormalizedVirtualPath.Value,
            0);

        return new OpenWriteResponse
        {
            Status = OkStatus(),
            WriteHandle = handleId,
            NormalizedVirtualPath = access.ResolvedMount.NormalizedVirtualPath.Value,
            InitialOffset = openResult.Value.InitialOffset,
        };
    }

    public override async Task<WriteFileResponse> WriteFile(
        IAsyncStreamReader<WriteFileRequest> requestStream,
        ServerCallContext context)
    {
        long totalWritten = 0;

        while (await requestStream.MoveNext(context.CancellationToken))
        {
            WriteFileRequest chunk = requestStream.Current;
            VfsResult<ActiveHandleContext> validation = await handleTable.ValidateAndTouchAsync(
                chunk.WriteHandle,
                HandleKind.Write,
                chunk.EngineId,
                chunk.SessionToken,
                context.CancellationToken);

            if (!validation.IsSuccess || validation.Value is null || validation.Value.WriteHandle is null)
            {
                return new WriteFileResponse
                {
                    Status = FailureStatus(validation.ErrorCode, validation.DebugMessage),
                    BytesWritten = totalWritten,
                };
            }

            VfsResult<int> writeRes = await validation.Value.WriteHandle.WriteAsync(
                chunk.Data.Memory,
                chunk.Offset,
                context.CancellationToken);

            if (!writeRes.IsSuccess)
            {
                return new WriteFileResponse
                {
                    Status = FailureStatus(writeRes.ErrorCode, writeRes.DebugMessage),
                    BytesWritten = totalWritten,
                };
            }

            totalWritten += writeRes.Value;
            telemetry?.RecordTransferProgress(chunk.SessionToken, isDownload: false, totalWritten);
        }

        return new WriteFileResponse
        {
            Status = OkStatus(),
            BytesWritten = totalWritten,
        };
    }

    public override async Task<CommitWriteResponse> CommitWrite(
        CommitWriteRequest request,
        ServerCallContext context)
    {
        if (handleTable.TryGetCommittedEntry(
            request.EngineId,
            request.SessionToken,
            request.IdempotencyKey,
            out StorageEntryInfo? cachedEntry) && cachedEntry is not null)
        {
            return new CommitWriteResponse
            {
                Status = OkStatus(),
                Entry = ToProtoEntry(cachedEntry, "/" + cachedEntry.RelativePath),
            };
        }

        VfsResult<ActiveHandleContext> validation = await handleTable.ValidateAndTouchAsync(
            request.WriteHandle,
            HandleKind.Write,
            request.EngineId,
            request.SessionToken,
            context.CancellationToken);

        if (!validation.IsSuccess || validation.Value is null || validation.Value.WriteHandle is null)
        {
            return new CommitWriteResponse
            {
                Status = FailureStatus(validation.ErrorCode, validation.DebugMessage),
            };
        }

        ActiveHandleContext ctx = validation.Value;
        VfsResult<StorageEntryInfo> commitRes = await ctx.StorageProvider.CommitWriteAsync(
            ctx.WriteHandle,
            context.CancellationToken);

        await handleTable.RemoveAndDisposeHandleAsync(request.WriteHandle, abortWrite: !commitRes.IsSuccess, context.CancellationToken);

        if (commitRes.IsSuccess && commitRes.Value is not null)
        {
            telemetry?.RecordTransferCompleted(request.SessionToken, isDownload: false, commitRes.Value.SizeBytes);
            if (statsRecorder is not null)
            {
                await statsRecorder.RecordUploadAsync(ctx.UserId, commitRes.Value.SizeBytes, context.CancellationToken);
            }
        }

        if (!commitRes.IsSuccess || commitRes.Value is null)
        {
            return new CommitWriteResponse
            {
                Status = FailureStatus(commitRes.ErrorCode, commitRes.DebugMessage),
            };
        }

        handleTable.RecordCommittedEntry(
            request.EngineId,
            request.SessionToken,
            request.IdempotencyKey,
            commitRes.Value);

        return new CommitWriteResponse
        {
            Status = OkStatus(),
            Entry = ToProtoEntry(commitRes.Value, "/" + commitRes.Value.RelativePath),
        };
    }

    public override async Task<AbortWriteResponse> AbortWrite(
        AbortWriteRequest request,
        ServerCallContext context)
    {
        VfsResult<ActiveHandleContext> validation = await handleTable.ValidateAndTouchAsync(
            request.WriteHandle,
            HandleKind.Write,
            request.EngineId,
            request.SessionToken,
            context.CancellationToken);

        if (!validation.IsSuccess)
        {
            return new AbortWriteResponse
            {
                Status = FailureStatus(validation.ErrorCode, validation.DebugMessage),
            };
        }

        await handleTable.RemoveAndDisposeHandleAsync(request.WriteHandle, abortWrite: true, context.CancellationToken);
        telemetry?.RecordTransferCompleted(request.SessionToken, isDownload: false, 0, succeeded: false);
        return new AbortWriteResponse
        {
            Status = OkStatus(),
        };
    }

    public override async Task<CancelTransferResponse> CancelTransfer(
        CancelTransferRequest request,
        ServerCallContext context)
    {
        await handleTable.CancelTransferAsync(
            request.EngineId,
            request.SessionToken,
            request.TransferId,
            context.CancellationToken);

        return new CancelTransferResponse
        {
            Status = OkStatus(),
        };
    }

    private async Task<VfsResult<ResolvedAccessContext>> ResolveAndAuthorizeAsync(
        string engineId,
        string sessionToken,
        string currentVirtualCwd,
        string targetPath,
        VfsPermission requiredPermission,
        bool requireWritableMount,
        CancellationToken ct)
    {
        VfsResult<ActiveSession> sessionRes = sessionManager.ValidateSession(engineId, sessionToken);
        if (!sessionRes.IsSuccess || sessionRes.Value is null)
        {
            return VfsResult<ResolvedAccessContext>.Failure(sessionRes.ErrorCode, sessionRes.DebugMessage);
        }

        IReadOnlyList<MountContext> mounts = await vfsContextProvider.GetMountsAsync(ct);
        var mountDefs = mounts
            .Select(m => new VfsMountDefinition(m.MountId, m.VirtualPath, m.IsReadOnly, m.IsEnabled))
            .ToList();

        VfsResult<ResolvedMountPath> resolveRes = pathNormalizer.NormalizeAndResolveMount(
            targetPath,
            new VirtualPath(currentVirtualCwd),
            mountDefs);

        IReadOnlyList<AclEntryRule> aclRules = await vfsContextProvider.GetAclEntriesAsync(ct);

        if (!resolveRes.IsSuccess || resolveRes.Value is null)
        {
            if (resolveRes.ErrorCode == CoreErrorCode.PathNotFound)
            {
                VfsResult<VirtualPath> normRes = pathNormalizer.Normalize(targetPath, new VirtualPath(currentVirtualCwd));
                if (normRes.IsSuccess)
                {
                    VirtualPath norm = normRes.Value;
                    string prefix = norm.Value == "/" ? "/" : norm.Value + "/";
                    List<MountContext> childMounts = mounts
                        .Where(m => m.IsEnabled && m.VirtualPath.Value.StartsWith(prefix, StringComparison.Ordinal) && m.VirtualPath.Value != norm.Value)
                        .ToList();

                    if (childMounts.Count > 0)
                    {
                        if (requireWritableMount)
                        {
                            return VfsResult<ResolvedAccessContext>.Failure(CoreErrorCode.AccessDenied, "Synthesized virtual parent directory is read-only.");
                        }

                        bool anyChildAllowed = aclEvaluator.EvaluatePermission(
                            sessionRes.Value.UserId,
                            sessionRes.Value.GroupIds,
                            norm,
                            requiredPermission,
                            aclRules)
                            || childMounts.Any(cm => aclEvaluator.EvaluateWithOwnerFallback(
                                sessionRes.Value.UserId,
                                sessionRes.Value.GroupIds,
                                cm.VirtualPath,
                                VfsPermission.List,
                                aclRules,
                                cm.OwnerUserId,
                                cm.OwnerGroupId,
                                cm.OwnerPermissionsMask,
                                cm.GroupPermissionsMask,
                                cm.OtherPermissionsMask));

                        if (!anyChildAllowed)
                        {
                            return VfsResult<ResolvedAccessContext>.Failure(CoreErrorCode.AccessDenied, "ACL denied operation.");
                        }

                        var synthResolved = new ResolvedMountPath(norm, childMounts[0].MountId, string.Empty, IsMountReadOnly: true);
                        return VfsResult<ResolvedAccessContext>.Success(
                            new ResolvedAccessContext(sessionRes.Value, childMounts[0], synthResolved, true, mounts));
                    }
                }
            }

            return VfsResult<ResolvedAccessContext>.Failure(resolveRes.ErrorCode, resolveRes.DebugMessage);
        }

        MountContext? targetMount = mounts.FirstOrDefault(m => m.MountId == resolveRes.Value.MountId);
        if (targetMount is null)
        {
            return VfsResult<ResolvedAccessContext>.Failure(CoreErrorCode.PathNotFound, "Mount not found.");
        }

        if (requireWritableMount && targetMount.IsReadOnly)
        {
            return VfsResult<ResolvedAccessContext>.Failure(CoreErrorCode.AccessDenied, "Mount is read-only.");
        }

        VfsPermission effectivePermission = requiredPermission;
        if (targetMount.EnforceReadOnCwdAndList && effectivePermission.HasFlag(VfsPermission.List))
        {
            effectivePermission |= VfsPermission.Read;
        }

        bool allowed = aclEvaluator.EvaluateWithOwnerFallback(
            sessionRes.Value.UserId,
            sessionRes.Value.GroupIds,
            resolveRes.Value.NormalizedVirtualPath,
            effectivePermission,
            aclRules,
            targetMount.OwnerUserId,
            targetMount.OwnerGroupId,
            targetMount.OwnerPermissionsMask,
            targetMount.GroupPermissionsMask,
            targetMount.OtherPermissionsMask);

        if (!allowed)
        {
            telemetry?.RecordAclDenied(
                sessionToken,
                sessionRes.Value.Username,
                resolveRes.Value.NormalizedVirtualPath.Value,
                "ACL denied operation");
            return VfsResult<ResolvedAccessContext>.Failure(CoreErrorCode.AccessDenied, "ACL denied operation.");
        }

        return VfsResult<ResolvedAccessContext>.Success(
            new ResolvedAccessContext(sessionRes.Value, targetMount, resolveRes.Value, false, mounts));
    }

    private int ClampChunkSize(uint requested)
    {
        if (requested == 0)
        {
            return (int)_options.DefaultChunkSizeBytes;
        }

        return (int)Math.Clamp(requested, 65_536u, 262_144u);
    }

    private RuntimeLimits BuildRuntimeLimits() => new()
    {
        ChunkSizeBytes = _options.DefaultChunkSizeBytes,
        MaxConnections = _options.MaxConnections,
        MaxConnectionsPerIp = _options.MaxConnectionsPerIp,
        UnaryRpcTimeoutMs = _options.UnaryRpcTimeoutMs,
        HandleIdleTimeoutSeconds = _options.HandleIdleTimeoutSeconds,
        MaxHandleLifetimeSeconds = _options.MaxHandleLifetimeSeconds,
        GlobalBandwidthLimitBps = _options.GlobalBandwidthLimitBps,
    };

    private static ProtoOperationStatus OkStatus() => new()
    {
        Code = ProtoErrorCode.Ok,
        DebugMessage = string.Empty,
    };

    private static ProtoOperationStatus FailureStatus(CoreErrorCode code, string? debugMessage) => new()
    {
        Code = (ProtoErrorCode)(int)code,
        DebugMessage = debugMessage ?? string.Empty,
    };

    private static VfsEntry ToProtoEntry(StorageEntryInfo entry, string virtualPath) => new()
    {
        Name = entry.Name,
        VirtualPath = virtualPath,
        IsDirectory = entry.IsDirectory,
        SizeBytes = entry.SizeBytes,
        ModifiedAt = Timestamp.FromDateTimeOffset(entry.ModifiedAtUtc),
        DisplayPermissions = entry.DisplayPermissions,
        OwnerName = entry.OwnerName,
        GroupName = entry.GroupName,
    };

    private static CoreWriteMode FromProto(ProtoWriteMode mode) => mode switch
    {
        ProtoWriteMode.CreateNew => CoreWriteMode.CreateNew,
        ProtoWriteMode.Overwrite => CoreWriteMode.Overwrite,
        ProtoWriteMode.Append => CoreWriteMode.Append,
        ProtoWriteMode.Resume => CoreWriteMode.Resume,
        _ => CoreWriteMode.Overwrite,
    };

    private static VfsPermission MapPermission(PathOperation op) => op switch
    {
        PathOperation.List => VfsPermission.List,
        PathOperation.Stat => VfsPermission.List,
        PathOperation.Read => VfsPermission.Read,
        PathOperation.Write => VfsPermission.Write,
        PathOperation.Delete => VfsPermission.Delete,
        PathOperation.Mkdir => VfsPermission.CreateDir,
        PathOperation.Rmdir => VfsPermission.Delete,
        PathOperation.Rename => VfsPermission.Rename,
        _ => VfsPermission.None,
    };

    private static bool RequiresWrite(PathOperation op) => op is
        PathOperation.Write or
        PathOperation.Delete or
        PathOperation.Mkdir or
        PathOperation.Rmdir or
        PathOperation.Rename;

    private sealed record ResolvedAccessContext(
        ActiveSession Session,
        MountContext Mount,
        ResolvedMountPath ResolvedMount,
        bool IsSynthesizedVirtualDirectory,
        IReadOnlyList<MountContext> AllMounts);
}
