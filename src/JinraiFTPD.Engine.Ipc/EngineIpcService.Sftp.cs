// ============================================================================
// ファイル名 : EngineIpcService.Sftp.cs
// 機能概要   : SFTP 向け gRPC IPC RPC（公開鍵認証・Stat・RemoveDirectory・ReadAt・WriteAt）を実装する部分クラス
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

using System.Buffers;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using CoreErrorCode = JinraiFTPD.Core.ErrorCode;

namespace JinraiFTPD.Engine.Ipc;

/// <summary>
/// JinraiFTPD gRPC IPC サービス（SFTP 拡張 RPC 群）。
/// </summary>
public sealed partial class EngineIpcService
{
    /// <summary>
    /// [AuthenticatePublicKey] SSH 公開鍵を用いた SFTP 認証を実行し、フック・テレメトリ連携の上でセッションを発行します。
    /// </summary>
    /// <param name="request">公開鍵認証リクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>既存 <see cref="AuthenticateResponse"/> と同等の認証応答。</returns>
    public override async Task<AuthenticateResponse> AuthenticatePublicKey(
        AuthenticatePublicKeyRequest request,
        ServerCallContext context)
    {
        if (maintenanceCoordinator?.IsMaintenanceMode == true)
        {
            telemetry?.AppendLog(
                JinraiFtpdLogLevel.Warn,
                "SYSTEM",
                $"メンテナンスモード稼働中のため新規 SFTP ログインを拒否しました(ユーザー名={request.Username}, IP={request.ClientIp})");
            return new AuthenticateResponse
            {
                Status = FailureStatus(CoreErrorCode.MaintenanceMode, "Service not available, maintenance in progress."),
            };
        }

        string effectiveProtocol = string.IsNullOrWhiteSpace(request.Protocol) ? "SFTP" : request.Protocol;
        var loginHookCtx = new FtpLoginContext(
            SessionId: null,
            Username: request.Username,
            RemoteIp: request.ClientIp,
            IsTls: true,
            Succeeded: false,
            Protocol: effectiveProtocol,
            RemotePort: checked((int)request.ClientPort));

        if (hookDispatcher is not null)
        {
            HookResult preLogin = await hookDispatcher.DispatchPreLoginAsync(loginHookCtx, context.CancellationToken);
            if (!preLogin.Allow)
            {
                string denyMessage = string.IsNullOrWhiteSpace(preLogin.Message)
                    ? "Login rejected by policy."
                    : preLogin.Message;
                telemetry?.AppendLog("WARN", $"SFTP login rejected by hook for '{request.Username}' ({request.ClientIp}): {denyMessage}");
                return new AuthenticateResponse
                {
                    Status = FailureStatus(
                        MapHookDenialErrorCode(preLogin, CoreErrorCode.AuthInvalidCredentials),
                        denyMessage),
                };
            }
        }

        VfsResult<ActiveSession> result = await sessionManager.AuthenticatePublicKeyAsync(
            request.EngineId,
            request.Username,
            request.PublicKeyBlob.Memory,
            string.IsNullOrWhiteSpace(request.Algorithm) ? null : request.Algorithm,
            request.ClientIp,
            request.ClientPort,
            effectiveProtocol,
            request.KeyExchangeAlgorithm,
            request.IsPostQuantumKex,
            context.CancellationToken);

        if (!result.IsSuccess || result.Value is null)
        {
            telemetry?.AppendLog("WARN", $"SFTP public key login failed for '{request.Username}' ({request.ClientIp}): {result.DebugMessage}");
            if (hookDispatcher is not null)
            {
                await hookDispatcher.DispatchPostLoginAsync(
                    loginHookCtx with { Succeeded = false },
                    context.CancellationToken);
            }

            return new AuthenticateResponse
            {
                Status = FailureStatus(result.ErrorCode, result.DebugMessage),
            };
        }

        ActiveSession session = result.Value;
        telemetry?.RecordSessionAuthenticated(session);
        if (hookDispatcher is not null)
        {
            await hookDispatcher.DispatchPostLoginAsync(
                loginHookCtx with { SessionId = session.SessionToken, Succeeded = true },
                context.CancellationToken);
        }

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

    /// <summary>
    /// [Stat] 指定仮想パスの詳細属性（サイズ・更新日時・権限ビット・ディレクトリ判定等）を返却します。
    /// </summary>
    /// <param name="request">属性取得リクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>属性取得結果レスポンス。</returns>
    public override async Task<StatResponse> Stat(StatRequest request, ServerCallContext context)
    {
        GetEntryResponse entryResp = await GetEntry(
            new GetEntryRequest
            {
                EngineId = request.EngineId,
                SessionToken = request.SessionToken,
                CurrentVirtualCwd = request.CurrentVirtualCwd,
                TargetPath = request.TargetPath,
            },
            context);

        return new StatResponse
        {
            Status = entryResp.Status,
            Entry = entryResp.Entry,
        };
    }

    /// <summary>
    /// [RemoveDirectory] 空の仮想ディレクトリを削除します（既存の DeleteEntry / フック / テレメトリ経路を共用）。
    /// </summary>
    /// <param name="request">ディレクトリ削除リクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>削除結果レスポンス。</returns>
    public override async Task<RemoveDirectoryResponse> RemoveDirectory(
        RemoveDirectoryRequest request,
        ServerCallContext context)
    {
        DeleteEntryResponse delResp = await DeleteEntry(
            new DeleteEntryRequest
            {
                EngineId = request.EngineId,
                SessionToken = request.SessionToken,
                CurrentVirtualCwd = request.CurrentVirtualCwd,
                TargetPath = request.TargetPath,
                DirectoryOnly = true,
            },
            context);

        return new RemoveDirectoryResponse
        {
            Status = delResp.Status,
        };
    }

    /// <summary>
    /// [ReadAt] 発行済み読み取りハンドルの任意オフセットから指定バイト長を読み取ります（SFTP v3 ランダムリード対応）。
    /// </summary>
    /// <param name="request">読み取りハンドル・オフセット・要求バイト長。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>読み取ったバイト列および EOF フラグを含むレスポンス。</returns>
    public override async Task<ReadAtResponse> ReadAt(ReadAtRequest request, ServerCallContext context)
    {
        if (request.Offset < 0)
        {
            return new ReadAtResponse
            {
                Status = FailureStatus(CoreErrorCode.PathInvalid, "Negative read offset."),
                IsEof = false,
            };
        }

        VfsResult<ActiveHandleContext> handleResult = await handleTable.ValidateAndTouchAsync(
            request.ReadHandle,
            HandleKind.Read,
            request.EngineId,
            request.SessionToken,
            context.CancellationToken);

        if (!handleResult.IsSuccess || handleResult.Value is null || handleResult.Value.ReadHandle is null)
        {
            return new ReadAtResponse
            {
                Status = FailureStatus(handleResult.ErrorCode, handleResult.DebugMessage),
                IsEof = true,
            };
        }

        ActiveHandleContext ctx = handleResult.Value;
        int readLength = request.Length == 0
            ? (int)_options.DefaultChunkSizeBytes
            : (int)Math.Clamp(request.Length, 1u, 262_144u);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(readLength);

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                context.CancellationToken,
                ctx.CancellationSource.Token);

            VfsResult<int> readResult = await ctx.ReadHandle.ReadAsync(
                buffer.AsMemory(0, readLength),
                request.Offset,
                linkedCts.Token);

            if (!readResult.IsSuccess)
            {
                return new ReadAtResponse
                {
                    Status = FailureStatus(readResult.ErrorCode, readResult.DebugMessage),
                    IsEof = true,
                };
            }

            int bytesRead = readResult.Value;
            long totalSize = ctx.ReadHandle.TotalSizeBytes;
            bool isEof = bytesRead == 0 || (request.Offset + bytesRead >= totalSize);
            if (bytesRead > 0)
            {
                telemetry?.RecordTransferProgress(request.SessionToken, isDownload: true, bytesRead);
            }

            return new ReadAtResponse
            {
                Status = OkStatus(),
                Data = bytesRead > 0 ? ByteString.CopyFrom(buffer, 0, bytesRead) : ByteString.Empty,
                Offset = request.Offset,
                IsEof = isEof,
            };
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// [WriteAt] 発行済み書き込みハンドルの任意オフセットへデータを書き込みます（SFTP v3 ランダムライト対応）。
    /// </summary>
    /// <param name="request">書き込みハンドル・オフセット・データバイト列。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>書き込み済みバイト数および現在のステージングファイルサイズ。</returns>
    public override async Task<WriteAtResponse> WriteAt(WriteAtRequest request, ServerCallContext context)
    {
        if (request.Offset < 0)
        {
            return new WriteAtResponse
            {
                Status = FailureStatus(CoreErrorCode.PathInvalid, "Negative write offset."),
                BytesWritten = 0,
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
            return new WriteAtResponse
            {
                Status = FailureStatus(validation.ErrorCode, validation.DebugMessage),
                BytesWritten = 0,
            };
        }

        ActiveHandleContext ctx = validation.Value;
        long requestedEnd = checked(request.Offset + request.Data.Length);
        VfsResult<ActiveSession> sessRes = sessionManager.ValidateSession(request.EngineId, request.SessionToken);
        if (sessRes.IsSuccess && sessRes.Value is not null)
        {
            QuotaDefinition? quota = await vfsContextProvider.GetEffectiveQuotaAsync(
                ctx.UserId,
                sessRes.Value.GroupIds,
                ctx.MountId,
                context.CancellationToken);
            if (quota is not null)
            {
                VfsResult<QuotaEvaluationResult> quotaCheck = await quotaCalculator.EvaluateAsync(
                    quota,
                    requestedEnd,
                    ctx.StorageProvider,
                    context.CancellationToken);
                if (!quotaCheck.IsSuccess)
                {
                    return new WriteAtResponse
                    {
                        Status = FailureStatus(quotaCheck.ErrorCode, quotaCheck.DebugMessage),
                        BytesWritten = 0,
                        CurrentSizeBytes = ctx.WriteHandle.CurrentSizeBytes ?? 0,
                    };
                }
            }
        }

        VfsResult<int> writeRes = await ctx.WriteHandle.WriteAsync(
            request.Data.Memory,
            request.Offset,
            context.CancellationToken);

        if (!writeRes.IsSuccess)
        {
            return new WriteAtResponse
            {
                Status = FailureStatus(writeRes.ErrorCode, writeRes.DebugMessage),
                BytesWritten = 0,
                CurrentSizeBytes = ctx.WriteHandle.CurrentSizeBytes ?? 0,
            };
        }

        long currentSize = ctx.WriteHandle.CurrentSizeBytes ?? requestedEnd;
        telemetry?.RecordTransferProgress(request.SessionToken, isDownload: false, currentSize);
        return new WriteAtResponse
        {
            Status = OkStatus(),
            BytesWritten = writeRes.Value,
            CurrentSizeBytes = currentSize,
        };
    }
}

