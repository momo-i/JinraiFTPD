// ============================================================================
// ファイル名 : EngineIpcService.cs
// 機能概要   : Rust エンジンからの gRPC IPC リクエスト（登録・認証・VFS・転送）を処理するサービス。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Buffers;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Vfs;
using CoreErrorCode = JinraiFTPD.Core.ErrorCode;
using CoreWriteMode = JinraiFTPD.Core.WriteMode;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoOperationStatus = JinraiFTPD.Contracts.Ipc.V1.OperationStatus;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;

namespace JinraiFTPD.Engine.Ipc;

/// <summary>
/// EngineIpcService の動作制限およびプロトコル設定を定義するオプションレコードです。
/// </summary>
/// <param name="SupportedProtocolMajorVersion">サポートする IPC プロトコルのメジャーバージョン。</param>
/// <param name="DefaultChunkSizeBytes">ファイル転送時のデフォルトチャンクサイズ（バイト単位）。</param>
/// <param name="MaxConnections">許可される最大同時接続数。</param>
/// <param name="MaxConnectionsPerIp">同一 IP アドレスあたりの最大同時接続数。</param>
/// <param name="UnaryRpcTimeoutMs">単項 RPC のタイムアウト時間（ミリ秒）。</param>
/// <param name="HandleIdleTimeoutSeconds">ファイルハンドルのアイドルタイムアウト時間（秒）。</param>
/// <param name="MaxHandleLifetimeSeconds">ファイルハンドルの最大生存期間（秒）。</param>
/// <param name="GlobalBandwidthLimitBps">グローバル帯域幅上限（bps）。0 の場合は無制限です。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record EngineIpcOptions(
    uint SupportedProtocolMajorVersion = 1,
    uint DefaultChunkSizeBytes = 131_072,
    uint MaxConnections = 2_000,
    uint MaxConnectionsPerIp = 50,
    uint UnaryRpcTimeoutMs = 5_000,
    uint HandleIdleTimeoutSeconds = 300,
    ulong MaxHandleLifetimeSeconds = 86_400,
    ulong GlobalBandwidthLimitBps = 0);

/// <summary>
/// Rust FTP/FTPS エンジンとの双方向 gRPC 制御・認証・仮想ファイルシステム操作およびファイル転送を提供する IPC サービスです。
/// </summary>
/// <param name="sessionManager">クライアントセッションの認証・検証・クローズを管理するマネージャー。</param>
/// <param name="vfsContextProvider">マウント構成・ACL ルール・クォータ定義を取得するプロバイダー。</param>
/// <param name="pathNormalizer">仮想パスの正規化およびマウント解決を行うノーマライザー。</param>
/// <param name="aclEvaluator">ACL および所有者フォールバックに基づくアクセス権限評価器。</param>
/// <param name="vfsService">統合ストレージプロバイダーに対する VFS 操作サービス。</param>
/// <param name="quotaCalculator">ユーザーおよびマウントのクォータ評価を行う計算機。</param>
/// <param name="handleTable">アクティブな読み書きハンドルの管理テーブル。</param>
/// <param name="eventHub">ホストからエンジンへのコマンドイベント配信ハブ。</param>
/// <param name="logger">診断ログ出力用のロガー。</param>
/// <param name="options">IPC 動作オプション。null の場合はデフォルト値を使用します。</param>
/// <param name="statsRecorder">ユーザー別転送統計の記録サービス。null の場合は統計記録を省略します。</param>
/// <param name="appLifetime">ホストアプリケーションのライフサイクル通知。null の場合は要求キャンセルのみに連動します。</param>
/// <param name="settingsStore">ランタイム設定スナップショットを保持するストア。null の場合は固定の初期制限値を使用します。</param>
/// <param name="telemetry">ダッシュボード向けテレメトリーおよびログ記録サービス。null の場合は記録を省略します。</param>
/// <param name="maintenanceCoordinator">メンテナンスモードおよび転送ドレイン待機を管理するコーディネーター(任意)。</param>
/// <param name="hookDispatcher">FTP イベントフックのディスパッチャ(任意)。</param>
/// <remarks>
/// 注意点：gRPC サーバーによってリクエストごとにスレッドセーフに呼び出されます。
/// </remarks>
public sealed partial class EngineIpcService(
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
    IDashboardTelemetryService? telemetry = null,
    IMaintenanceCoordinator? maintenanceCoordinator = null,
    IFtpEventHookDispatcher? hookDispatcher = null,
    IDailyRollupStatsRecorder? rollupRecorder = null) : EngineControlService.EngineControlServiceBase
{
    private readonly EngineIpcOptions _options = options ?? new EngineIpcOptions();
    private ulong _activeConfigGeneration = 1;

    /// <summary>
    /// [RegisterEngine] Rust エンジンの登録を行い、プロトコル互換性確認と既存ハンドル・セッションのクリーンアップを実施します。
    /// </summary>
    /// <param name="request">エンジン ID、PID、バージョン情報を含む登録リクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>登録結果、設定世代、およびランタイム制限値を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：再接続時の整合性確保のため、同一エンジン ID の既存ハンドルとセッションをすべて失効させます。
    /// </remarks>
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

        telemetry?.RecordEngineConnected(request.EngineId, request.EngineVersion);

        return new RegisterEngineResponse
        {
            Status = OkStatus(),
            ProtocolMajorVersion = _options.SupportedProtocolMajorVersion,
            ActiveConfigGeneration = settingsStore?.ActiveGeneration ?? Volatile.Read(ref _activeConfigGeneration),
            Limits = settingsStore is not null ? settingsStore.BuildRuntimeLimits(_options) : BuildRuntimeLimits(),
        };
    }

    /// <summary>
    /// [ReportEngineStatus] エンジンから定期的に送信される接続数・転送数・メモリ使用量などの稼働状況をテレメトリーへ記録します。
    /// </summary>
    /// <param name="request">エンジンの稼働統計情報リクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>処理結果ステータスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override Task<ReportEngineStatusResponse> ReportEngineStatus(
        ReportEngineStatusRequest request,
        ServerCallContext context)
    {
        telemetry?.RecordEngineStatus(
            (int)request.ActiveConnections,
            (int)request.ActiveTransfers,
            (long)request.BytesSentTotal,
            (long)request.BytesReceivedTotal,
            (long)request.MemoryRssBytes,
            (long)request.ProcessCpuTimeMs,
            (int)request.ProcessPid);
        maintenanceCoordinator?.NotifyTransferCountChanged();

        return Task.FromResult(new ReportEngineStatusResponse
        {
            Status = OkStatus(),
        });
    }

    /// <summary>
    /// [WatchEngineEvents] エンジンとの双方向ストリームを確立し、エンジンイベントの受信とホストコマンドの配信を行います。
    /// </summary>
    /// <param name="requestStream">エンジンから送信されるログやセッションコマンドを受信するストリーム。</param>
    /// <param name="responseStream">エンジンへホスト制御コマンドを送信するストリーム。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>ストリーム終了までの非同期処理を表す Task。</returns>
    /// <remarks>
    /// 注意点：ヘッダ x-engine-id または最初のメッセージからエンジン ID を特定し、終了時に必ずイベント購読を解除します。
    /// </remarks>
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
                                JinraiFtpdLogLevelParser.ParseOrDefault(logEvt.Level, JinraiFtpdLogLevel.Info),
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
                                cmd.CurrentVirtualCwd,
                                cmd.KeyExchangeAlgorithm,
                                cmd.IsPostQuantumKex);
                        }
                    }
                }
                catch (RpcException ex) when (!ct.IsCancellationRequested && appLifetime?.ApplicationStopping.IsCancellationRequested != true)
                {
                    logger.LogWarning(
                        ex,
                        "WatchEngineEvents read stream failed with gRPC status {StatusCode} for EngineId={EngineId}.",
                        ex.StatusCode,
                        engineId);
                    telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Warn,
                        "IPC",
                        $"エンジン '{engineId}' のイベントストリーム受信で gRPC エラーが発生しました (Status={ex.StatusCode})");
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or ConnectionAbortedException)
                {
                    // Stream closed cleanly on shutdown
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && appLifetime?.ApplicationStopping.IsCancellationRequested != true)
                {
                    logger.LogWarning(
                        ex,
                        "WatchEngineEvents read stream terminated unexpectedly for EngineId={EngineId}.",
                        engineId);
                    telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Warn,
                        "IPC",
                        $"エンジン '{engineId}' のイベントストリーム受信が予期せず切断されました ({ex.GetType().Name})");
                }
            }, ct);

            await foreach (HostCommandEvent cmd in reader.ReadAllAsync(ct))
            {
                await responseStream.WriteAsync(cmd, ct);
            }

            await readLoop;
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested && appLifetime?.ApplicationStopping.IsCancellationRequested != true)
        {
            logger.LogWarning(
                ex,
                "WatchEngineEvents stream failed with gRPC status {StatusCode} for EngineId={EngineId}.",
                ex.StatusCode,
                engineId);
            telemetry?.AppendLog(
                JinraiFtpdLogLevel.Warn,
                "IPC",
                $"エンジン '{engineId}' のイベントストリームで gRPC エラーが発生しました (Status={ex.StatusCode})");
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ConnectionAbortedException)
        {
            // Stream closed by client or server shutdown
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && appLifetime?.ApplicationStopping.IsCancellationRequested != true)
        {
            logger.LogWarning(
                ex,
                "WatchEngineEvents stream terminated unexpectedly for EngineId={EngineId}.",
                engineId);
            telemetry?.AppendLog(
                JinraiFtpdLogLevel.Warn,
                "IPC",
                $"エンジン '{engineId}' のイベントストリームが予期せず切断されました ({ex.GetType().Name})");
        }
        finally
        {
            eventHub.Unsubscribe(engineId);
        }
    }

    /// <summary>
    /// [Authenticate] クライアントの認証情報・接続元 IP・TLS 使用有無を検証し、新規セッションを発行します。
    /// </summary>
    /// <param name="request">認証対象ユーザー名、パスワード、接続メタデータを含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>認証成否および成功時のセッショントークン・ホームディレクトリ情報を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：認証失敗時は警告ログをテレメトリーへ記録し、エラーコードを返却します。
    /// </remarks>
    public override async Task<AuthenticateResponse> Authenticate(
        AuthenticateRequest request,
        ServerCallContext context)
    {
        if (maintenanceCoordinator?.IsMaintenanceMode == true)
        {
            telemetry?.AppendLog(
                JinraiFtpdLogLevel.Warn,
                "SYSTEM",
                $"メンテナンスモード稼働中のため新規 FTP ログインを拒否しました(ユーザー名={request.Username}, IP={request.ClientIp})");
            return new AuthenticateResponse
            {
                Status = FailureStatus(CoreErrorCode.MaintenanceMode, "Service not available, maintenance in progress."),
            };
        }

        var loginHookCtx = new FtpLoginContext(
            SessionId: null,
            Username: request.Username,
            RemoteIp: request.ClientIp,
            IsTls: request.IsTls,
            Succeeded: false,
            Protocol: request.Protocol,
            RemotePort: checked((int)request.ClientPort));

        if (string.Equals(request.Protocol, "SFTP", StringComparison.OrdinalIgnoreCase)
            && settingsStore?.GetCurrentSnapshot() is { } sftpSnap
            && (!sftpSnap.SftpAllowPasswordAuth || sftpSnap.SftpRequirePublicKey))
        {
            string denyReason = sftpSnap.SftpRequirePublicKey
                ? "Public key authentication is required for SFTP."
                : "Password authentication is disabled for SFTP.";
            telemetry?.AppendLog("WARN", $"SFTP パスワードログインを拒否しました (ユーザー={request.Username}, IP={request.ClientIp}): {denyReason}");
            if (hookDispatcher is not null)
            {
                await hookDispatcher.DispatchPostLoginAsync(
                    loginHookCtx with { Succeeded = false },
                    context.CancellationToken);
            }

            return new AuthenticateResponse
            {
                Status = FailureStatus(CoreErrorCode.AuthInvalidCredentials, denyReason),
            };
        }

        if (hookDispatcher is not null)
        {
            HookResult preLogin = await hookDispatcher.DispatchPreLoginAsync(loginHookCtx, context.CancellationToken);
            if (!preLogin.Allow)
            {
                string denyMessage = string.IsNullOrWhiteSpace(preLogin.Message)
                    ? "Login rejected by policy."
                    : preLogin.Message;
                telemetry?.AppendLog("WARN", $"フックによりログインが拒否されました (ユーザー={request.Username}, IP={request.ClientIp}): {denyMessage}");
                return new AuthenticateResponse
                {
                    Status = FailureStatus(
                        MapHookDenialErrorCode(preLogin, CoreErrorCode.AuthInvalidCredentials),
                        denyMessage),
                };
            }
        }

        VfsResult<ActiveSession> result = await sessionManager.AuthenticateAsync(
            request.EngineId,
            request.Username,
            request.Password,
            request.ClientIp,
            request.ClientPort,
            request.IsTls,
            request.Protocol,
            request.KeyExchangeAlgorithm,
            request.IsPostQuantumKex,
            context.CancellationToken);

        if (!result.IsSuccess || result.Value is null)
        {
            telemetry?.AppendLog("WARN", $"ログインに失敗しました (ユーザー={request.Username}, IP={request.ClientIp}): {result.DebugMessage}");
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
    /// [ValidateSession] 指定されたエンジン ID とセッショントークンが現在有効であるかを検証します。
    /// </summary>
    /// <param name="request">検証対象のエンジン ID およびセッショントークンを含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>セッションの有効性および有効期限を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [CloseSession] 指定されたセッションに関連するアクティブハンドルを破棄し、セッションを終了します。
    /// </summary>
    /// <param name="request">クローズ対象のエンジン ID、セッショントークン、および終了理由を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>処理結果ステータスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：理由が空白の場合はテレメトリー上 "QUIT" として記録されます。
    /// </remarks>
    public override async Task<CloseSessionResponse> CloseSession(
        CloseSessionRequest request,
        ServerCallContext context)
    {
        await handleTable.InvalidateBySessionAsync(request.EngineId, request.SessionToken, context.CancellationToken);
        sessionManager.CloseSession(request.EngineId, request.SessionToken);
        telemetry?.RecordSessionClosed(request.SessionToken, string.IsNullOrWhiteSpace(request.Reason) ? "QUIT" : request.Reason);
        maintenanceCoordinator?.NotifyTransferCountChanged();

        return new CloseSessionResponse
        {
            Status = OkStatus(),
        };
    }

    /// <summary>
    /// [AuthorizePath] 指定された仮想パスに対する操作権限を検証し、正規化済み仮想パスを返します。
    /// </summary>
    /// <param name="request">対象パス、現在の作業ディレクトリ、および要求操作種別を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>認可可否および正規化済みパスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：書き込み系操作の場合はマウントが読み取り専用でないことも併せて検証します。
    /// </remarks>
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

    /// <summary>
    /// [GetEntry] 指定された仮想パスのファイルまたはディレクトリメタデータを取得します。
    /// </summary>
    /// <param name="request">取得対象の仮想パス情報を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>取得したエントリ情報またはエラーを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：合成された仮想親ディレクトリの場合は仮想的なディレクトリエントリを生成して返却します。
    /// </remarks>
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
                Entry = ToProtoEntry(
                    synthEntry,
                    synthPath,
                    resolved.Value.Session,
                    resolved.Value.EffectivePermissions),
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
            Entry = ToProtoEntry(
                entryResult.Value,
                resolved.Value.ResolvedMount.NormalizedVirtualPath.Value,
                resolved.Value.Session,
                resolved.Value.EffectivePermissions),
        };
    }

    /// <summary>
    /// [ListDirectory] 指定された仮想ディレクトリ内のエントリおよび配下の合成マウントポイントをバッチ単位でストリーミング返却します。
    /// </summary>
    /// <param name="request">対象ディレクトリパスおよびバッチサイズ指定を含むリクエスト。</param>
    /// <param name="responseStream">ディレクトリエントリを順次書き込むレスポンスストリーム。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>全バッチ送信完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：バッチサイズは最大 1000 件、指定がない場合は 128 件に制限され、同名エントリの重複は除外されます。
    /// </remarks>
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
                batch.Add(ToProtoEntry(
                    item,
                    entryVirtualPath,
                    resolved.Value.Session,
                    resolved.Value.EffectivePermissions));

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
                DisplayPermissions: 0x16D);
            batch.Add(ToProtoEntry(
                synthDir,
                entryVirtualPath,
                resolved.Value.Session,
                VfsPermission.Read | VfsPermission.List));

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

    /// <summary>
    /// [CreateDirectory] 指定された仮想パスに新しいディレクトリを作成します。
    /// </summary>
    /// <param name="request">作成対象の仮想パスを含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>作成されたディレクトリのエントリ情報を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：書き込み可能なマウントおよび CreateDir 権限が必要です。
    /// </remarks>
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

        string createdVirtualPath = resolved.Value.ResolvedMount.NormalizedVirtualPath.Value;
        if (hookDispatcher is not null)
        {
            await hookDispatcher.DispatchPostPathChangeAsync(
                new FtpPathChangeContext(
                    SessionId: request.SessionToken,
                    Username: resolved.Value.Session.Username,
                    RemoteIp: resolved.Value.Session.ClientIp,
                    Operation: "Mkdir",
                    VirtualPath: createdVirtualPath,
                    Succeeded: created.IsSuccess),
                context.CancellationToken);
        }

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
            createdVirtualPath);

        return new CreateDirectoryResponse
        {
            Status = OkStatus(),
            Entry = ToProtoEntry(created.Value, createdVirtualPath),
        };
    }

    /// <summary>
    /// [DeleteEntry] 指定された仮想パスのファイルまたはディレクトリを削除します。
    /// </summary>
    /// <param name="request">削除対象パスおよびディレクトリ限定フラグを含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>削除結果ステータスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：ユニオンマウント時は最初にエントリが見つかったストレージプロバイダー上で削除を実行します。
    /// </remarks>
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

        string normalizedVirtualPath = resolved.Value.ResolvedMount.NormalizedVirtualPath.Value;
        var deleteHookCtx = new FtpPathContext(
            SessionId: request.SessionToken,
            Username: resolved.Value.Session.Username,
            RemoteIp: resolved.Value.Session.ClientIp,
            VirtualPath: normalizedVirtualPath,
            Succeeded: false,
            DirectoryOnly: request.DirectoryOnly);

        if (hookDispatcher is not null)
        {
            HookResult preDelete = await hookDispatcher.DispatchPreDeleteAsync(deleteHookCtx, context.CancellationToken);
            if (!preDelete.Allow)
            {
                string denyMessage = string.IsNullOrWhiteSpace(preDelete.Message)
                    ? "Delete operation rejected by policy."
                    : preDelete.Message;
                return new DeleteEntryResponse
                {
                    Status = FailureStatus(
                        MapHookDenialErrorCode(preDelete, CoreErrorCode.AccessDenied),
                        denyMessage),
                };
            }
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
                normalizedVirtualPath);
        }

        if (hookDispatcher is not null)
        {
            await hookDispatcher.DispatchPostDeleteAsync(
                deleteHookCtx with { Succeeded = deleted.IsSuccess },
                context.CancellationToken);
        }

        return new DeleteEntryResponse
        {
            Status = deleted.IsSuccess ? OkStatus() : FailureStatus(deleted.ErrorCode, deleted.DebugMessage),
        };
    }

    /// <summary>
    /// [MoveEntry] 同一マウント内でファイルまたはディレクトリを移動・リネームします。
    /// </summary>
    /// <param name="request">移動元パスおよび移動先パスを含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>移動後のエントリ情報を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：異なるマウント間をまたぐ移動は AccessDenied として拒否されます。
    /// </remarks>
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

        string sourceVirtualPath = sourceResolved.Value.ResolvedMount.NormalizedVirtualPath.Value;
        string destVirtualPath = destResolved.Value.ResolvedMount.NormalizedVirtualPath.Value;
        if (hookDispatcher is not null)
        {
            await hookDispatcher.DispatchPostPathChangeAsync(
                new FtpPathChangeContext(
                    SessionId: request.SessionToken,
                    Username: sourceResolved.Value.Session.Username,
                    RemoteIp: sourceResolved.Value.Session.ClientIp,
                    Operation: "Rename",
                    VirtualPath: sourceVirtualPath,
                    DestinationVirtualPath: destVirtualPath,
                    Succeeded: moved.IsSuccess),
                context.CancellationToken);
        }

        if (moved.IsSuccess && moved.Value is not null)
        {
            telemetry?.RecordVfsRename(
                request.SessionToken,
                sourceVirtualPath,
                destVirtualPath);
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
            Entry = ToProtoEntry(moved.Value, destVirtualPath),
        };
    }

    /// <summary>
    /// [OpenRead] ダウンロード用にファイルを読み取りモードで開き、読み取りハンドル ID を発行します。
    /// </summary>
    /// <param name="request">対象ファイルパス、開始オフセット、および転送 ID を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>発行された読み取りハンドル ID および総バイトサイズを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：ユニオンマウント時は最初に読み取りオープンに成功したストレージプロバイダーを選択します。
    /// </remarks>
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

    /// <summary>
    /// [ReadFile] 発行済みの読み取りハンドルからファイルデータをチャンク単位で読み取り、ストリームで返却します。
    /// </summary>
    /// <param name="request">読み取りハンドル ID および希望チャンクサイズを含むリクエスト。</param>
    /// <param name="responseStream">読み取ったバイトチャンクを送信するストリーム。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>EOF 到達または中断までの読み取り処理を表す Task。</returns>
    /// <remarks>
    /// 注意点：ArrayPool からバッファを借用し、finally ブロックで必ず返却します。ハンドルキャンセル時は即座に中断します。
    /// </remarks>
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

    /// <summary>
    /// [CloseRead] 読み取りハンドルを検証して解放し、転送完了時にはテレメトリーとダウンロード統計を記録します。
    /// </summary>
    /// <param name="request">読み取りハンドル ID、完了フラグ、および送信バイト数を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>処理結果ステータスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：Completed が true かつ送信バイト数が正の場合にユーザー別ダウンロード統計を更新します。
    /// </remarks>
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
        maintenanceCoordinator?.NotifyTransferCountChanged();
        if (request.Completed && validation.Value is not null)
        {
            telemetry?.RecordTransferCompleted(request.SessionToken, isDownload: true, (long)request.BytesSent);
            if (request.BytesSent > 0 && statsRecorder is not null)
            {
                await statsRecorder.RecordDownloadAsync(validation.Value.UserId, (long)request.BytesSent, context.CancellationToken);
            }
        }

        if (rollupRecorder is not null && validation.Value is not null)
        {
            (string dlUser, string dlGroup, string dlProto) = ResolveRollupSessionDimensions(request.EngineId, request.SessionToken);
            rollupRecorder.RecordTransfer(dlUser, dlGroup, dlProto, isDownload: true, (long)request.BytesSent, request.Completed);
        }

        if (hookDispatcher is not null && validation.Value is not null)
        {
            VfsResult<ActiveSession> sessRes = sessionManager.ValidateSession(request.EngineId, request.SessionToken);
            string username = sessRes.IsSuccess && sessRes.Value is not null ? sessRes.Value.Username : string.Empty;
            string remoteIp = sessRes.IsSuccess && sessRes.Value is not null ? sessRes.Value.ClientIp : string.Empty;
            await hookDispatcher.DispatchPostDownloadAsync(
                new FtpTransferContext(
                    SessionId: request.SessionToken,
                    Username: username,
                    RemoteIp: remoteIp,
                    VirtualPath: validation.Value.TargetRelativePath,
                    FileSizeBytes: (long)request.BytesSent,
                    TransferId: validation.Value.TransferId,
                    Succeeded: request.Completed),
                context.CancellationToken);
        }

        return new CloseReadResponse
        {
            Status = OkStatus(),
        };
    }

    /// <summary>
    /// [OpenWrite] アップロード用にファイルを書き込みモードで開き、クォータ検証後に書き込みハンドル ID を発行します。
    /// </summary>
    /// <param name="request">対象パス、書き込みモード、レジュームオフセット、および転送 ID を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>発行された書き込みハンドル ID および初期書き込みオフセットを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：クォータが設定されている場合はオープン前に空き容量の検証を行います。
    /// </remarks>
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

        string normalizedUploadPath = access.ResolvedMount.NormalizedVirtualPath.Value;
        if (hookDispatcher is not null)
        {
            var preUploadCtx = new FtpTransferContext(
                SessionId: request.SessionToken,
                Username: access.Session.Username,
                RemoteIp: access.Session.ClientIp,
                VirtualPath: normalizedUploadPath,
                FileSizeBytes: checked((long)request.ResumeOffset),
                TransferId: request.TransferId,
                Succeeded: false,
                PhysicalPath: null);
            HookResult preUpload = await hookDispatcher.DispatchPreUploadAsync(preUploadCtx, context.CancellationToken);
            if (!preUpload.Allow)
            {
                string denyMessage = string.IsNullOrWhiteSpace(preUpload.Message)
                    ? "Upload rejected by policy."
                    : preUpload.Message;
                return new OpenWriteResponse
                {
                    Status = FailureStatus(
                        MapHookDenialErrorCode(preUpload, CoreErrorCode.AccessDenied),
                        denyMessage),
                };
            }
        }

        if (request.RequireExisting)
        {
            bool exists = false;
            foreach (IStorageProvider provider in access.Mount.AllProviders)
            {
                VfsResult<StorageEntryInfo> probe = await vfsService.GetEntryAsync(
                    provider,
                    access.ResolvedMount.ProviderRelativePath,
                    context.CancellationToken);
                if (probe.IsSuccess && probe.Value is not null)
                {
                    exists = true;
                    break;
                }
            }

            if (!exists)
            {
                return new OpenWriteResponse
                {
                    Status = FailureStatus(CoreErrorCode.PathNotFound, "Target file does not exist."),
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
            openResult.Value,
            normalizedVirtualPath: normalizedUploadPath,
            username: access.Session.Username,
            clientIp: access.Session.ClientIp);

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

    /// <summary>
    /// [WriteFile] クライアントストリームから受信したファイルチャンクを順次検証・書き込みし、累計書き込みバイト数を返します。
    /// </summary>
    /// <param name="requestStream">書き込みチャンクを受信するリクエストストリーム。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>書き込み結果および累計書き込みバイト数を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：チャンクごとにハンドルの有効性を検証し、エラー発生時はその時点までの書き込みバイト数を返します。
    /// </remarks>
    public override async Task<WriteFileResponse> WriteFile(
        IAsyncStreamReader<WriteFileRequest> requestStream,
        ServerCallContext context)
    {
        long totalWritten = 0;
        string? activeHandleId = null;
        string? activeSessionToken = null;

        try
        {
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

                activeHandleId = chunk.WriteHandle;
                activeSessionToken = chunk.SessionToken;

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
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ConnectionAbortedException or RpcException)
        {
            if (!string.IsNullOrWhiteSpace(activeHandleId))
            {
                try
                {
                    await handleTable.RemoveAndDisposeHandleAsync(activeHandleId, abortWrite: true, CancellationToken.None);
                    maintenanceCoordinator?.NotifyTransferCountChanged();
                    telemetry?.RecordTransferCompleted(activeSessionToken ?? string.Empty, isDownload: false, 0, succeeded: false);
                }
                catch (Exception cleanupEx)
                {
                    logger.LogWarning(cleanupEx, "Failed to clean up aborted write handle {HandleId}.", activeHandleId);
                }
            }

            throw;
        }
    }

    /// <summary>
    /// [CommitWrite] 一時ファイルへの書き込みを確定して本ファイルへ反映し、ハンドルを解放します。
    /// </summary>
    /// <param name="request">書き込みハンドル ID および冪等性キーを含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>確定されたファイルのエントリ情報を含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：冪等性キーが一致する過去のコミット記録がある場合は二重実行せずキャッシュ済みエントリを返却します。
    /// </remarks>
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
        string virtualPath = !string.IsNullOrWhiteSpace(ctx.NormalizedVirtualPath)
            ? ctx.NormalizedVirtualPath
            : "/" + ctx.TargetRelativePath.TrimStart('/');
        string username = ctx.Username ?? string.Empty;
        string remoteIp = ctx.ClientIp ?? string.Empty;
        if (hookDispatcher is not null && string.IsNullOrEmpty(username))
        {
            VfsResult<ActiveSession> sessLookup = sessionManager.ValidateSession(request.EngineId, request.SessionToken);
            if (sessLookup.IsSuccess && sessLookup.Value is not null)
            {
                username = sessLookup.Value.Username;
                remoteIp = sessLookup.Value.ClientIp;
            }
        }

        if (hookDispatcher is not null)
        {
            ctx.WriteHandle.PrepareForReadOnlyVerification();
            long stagingSizeBytes = await ResolveStagingSizeBytesAsync(ctx, context.CancellationToken);
            var verifyCtx = new FtpUploadVerifyContext(
                SessionId: request.SessionToken,
                Username: username,
                RemoteIp: remoteIp,
                VirtualPath: virtualPath,
                FileSizeBytes: stagingSizeBytes,
                TransferId: ctx.TransferId,
                StagingFilePath: ctx.WriteHandle.StagingPhysicalPath);

            HookResult verifyRes = await hookDispatcher.DispatchUploadVerifyAsync(verifyCtx, context.CancellationToken);
            if (!verifyRes.Allow)
            {
                string denyMessage = string.IsNullOrWhiteSpace(verifyRes.Message)
                    ? "Upload verification rejected file."
                    : verifyRes.Message;

                try
                {
                    await handleTable.RemoveAndDisposeHandleAsync(request.WriteHandle, abortWrite: true, context.CancellationToken);
                }
                catch (Exception cleanupEx)
                {
                    logger.LogWarning(
                        cleanupEx,
                        "Failed to clean up staging upload temp file after verification denial (HandleId={HandleId}, VirtualPath={VirtualPath}).",
                        request.WriteHandle,
                        virtualPath);
                }

                maintenanceCoordinator?.NotifyTransferCountChanged();
                telemetry?.AppendLog(
                    JinraiFtpdLogLevel.Warn,
                    "UPLOAD",
                    $"アップロード検証により '{virtualPath}' を拒否しました (ユーザー={username}, IP={remoteIp}, Status={verifyRes.FtpStatusCode ?? 550}): {denyMessage}");

                await hookDispatcher.DispatchPostUploadAsync(
                    new FtpTransferContext(
                        SessionId: request.SessionToken,
                        Username: username,
                        RemoteIp: remoteIp,
                        VirtualPath: virtualPath,
                        FileSizeBytes: stagingSizeBytes,
                        TransferId: ctx.TransferId,
                        Succeeded: false,
                        PhysicalPath: null),
                    context.CancellationToken);

                return new CommitWriteResponse
                {
                    Status = FailureStatus(
                        MapHookDenialErrorCode(verifyRes, CoreErrorCode.AccessDenied),
                        denyMessage),
                };
            }
        }

        VfsResult<StorageEntryInfo> commitRes;
        try
        {
            commitRes = await ctx.StorageProvider.CommitWriteAsync(
                ctx.WriteHandle,
                context.CancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Storage commit failed unexpectedly (HandleId={HandleId}, VirtualPath={VirtualPath}).",
                request.WriteHandle,
                virtualPath);
            commitRes = VfsResult<StorageEntryInfo>.Failure(
                CoreErrorCode.InternalError,
                $"Remote storage commit failed: {ex.Message}");
        }

        await handleTable.RemoveAndDisposeHandleAsync(request.WriteHandle, abortWrite: !commitRes.IsSuccess, context.CancellationToken);
        maintenanceCoordinator?.NotifyTransferCountChanged();

        if (commitRes.IsSuccess && commitRes.Value is not null)
        {
            telemetry?.RecordTransferCompleted(request.SessionToken, isDownload: false, commitRes.Value.SizeBytes);
            if (statsRecorder is not null)
            {
                await statsRecorder.RecordUploadAsync(ctx.UserId, commitRes.Value.SizeBytes, context.CancellationToken);
            }
        }

        if (rollupRecorder is not null)
        {
            (_, string ulGroup, string ulProto) = ResolveRollupSessionDimensions(request.EngineId, request.SessionToken);
            rollupRecorder.RecordTransfer(
                string.IsNullOrWhiteSpace(username) ? null : username,
                ulGroup,
                ulProto,
                isDownload: false,
                commitRes.IsSuccess && commitRes.Value is not null ? commitRes.Value.SizeBytes : 0,
                commitRes.IsSuccess && commitRes.Value is not null);
        }

        if (hookDispatcher is not null)
        {
            await hookDispatcher.DispatchPostUploadAsync(
                new FtpTransferContext(
                    SessionId: request.SessionToken,
                    Username: username,
                    RemoteIp: remoteIp,
                    VirtualPath: virtualPath,
                    FileSizeBytes: commitRes.IsSuccess && commitRes.Value is not null ? commitRes.Value.SizeBytes : 0,
                    TransferId: ctx.TransferId,
                    Succeeded: commitRes.IsSuccess && commitRes.Value is not null,
                    PhysicalPath: null),
                context.CancellationToken);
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
            Entry = ToProtoEntry(commitRes.Value, virtualPath),
        };
    }

    private static async Task<long> ResolveStagingSizeBytesAsync(ActiveHandleContext ctx, CancellationToken ct)
    {
        if (ctx.WriteHandle?.CurrentSizeBytes is { } knownSize)
        {
            return knownSize;
        }

        if (!string.IsNullOrWhiteSpace(ctx.TempRelativePath))
        {
            try
            {
                VfsResult<StorageEntryInfo> entryRes = await ctx.StorageProvider.GetEntryAsync(ctx.TempRelativePath, ct);
                if (entryRes.IsSuccess && entryRes.Value is not null)
                {
                    return entryRes.Value.SizeBytes;
                }
            }
            catch
            {
                // Ignore fallback size probe failure and return 0
            }
        }

        return 0;
    }

    /// <summary>
    /// [AbortWrite] 進行中の書き込みを中断して一時ファイルを破棄し、ハンドルを解放します。
    /// </summary>
    /// <param name="request">中断対象の書き込みハンドル ID を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>処理結果ステータスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：テレメトリーには失敗終了の転送完了イベントとして記録されます。
    /// </remarks>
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
        maintenanceCoordinator?.NotifyTransferCountChanged();
        telemetry?.RecordTransferCompleted(request.SessionToken, isDownload: false, 0, succeeded: false);
        if (rollupRecorder is not null)
        {
            (string abortUser, string abortGroup, string abortProto) = ResolveRollupSessionDimensions(request.EngineId, request.SessionToken);
            rollupRecorder.RecordTransfer(abortUser, abortGroup, abortProto, isDownload: false, 0, succeeded: false);
        }
        return new AbortWriteResponse
        {
            Status = OkStatus(),
        };
    }

    /// <summary>
    /// [CancelTransfer] 指定された転送 ID に紐づくアクティブなファイル転送ハンドルをキャンセルして破棄します。
    /// </summary>
    /// <param name="request">キャンセル対象のエンジン ID、セッショントークン、および転送 ID を含むリクエスト。</param>
    /// <param name="context">gRPC サーバー呼び出しコンテキスト。</param>
    /// <returns>処理結果ステータスを含むレスポンス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override async Task<CancelTransferResponse> CancelTransfer(
        CancelTransferRequest request,
        ServerCallContext context)
    {
        await handleTable.CancelTransferAsync(
            request.EngineId,
            request.SessionToken,
            request.TransferId,
            context.CancellationToken);

        if (rollupRecorder is not null)
        {
            (string cancelUser, string cancelGroup, string cancelProto) = ResolveRollupSessionDimensions(request.EngineId, request.SessionToken);
            rollupRecorder.RecordTransfer(cancelUser, cancelGroup, cancelProto, isDownload: false, 0, succeeded: false);
        }

        return new CancelTransferResponse
        {
            Status = OkStatus(),
        };
    }

    /// <summary>
    /// [ResolveAndAuthorizeAsync] セッション検証、パス正規化、マウント解決、および ACL・所有者フォールバックによる権限評価を一括実行します。
    /// </summary>
    /// <param name="engineId">要求元のエンジン識別子。</param>
    /// <param name="sessionToken">検証対象のセッショントークン。</param>
    /// <param name="currentVirtualCwd">セッションの現在の仮想カレントディレクトリ。</param>
    /// <param name="targetPath">解決・認可対象の仮想パス。</param>
    /// <param name="requiredPermission">操作に必要な VFS 権限。</param>
    /// <param name="requireWritableMount">書き込み可能なマウントを必須とする場合は true。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>認可成功時の解決済みアクセスコンテキスト、または失敗理由を含む VfsResult。</returns>
    /// <remarks>
    /// 注意点：実マウントに直接一致しない場合でも配下に有効なマウントが存在する場合は読み取り専用の合成仮想ディレクトリとして解決を試みます。
    /// </remarks>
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
                            new ResolvedAccessContext(
                                sessionRes.Value,
                                childMounts[0],
                                synthResolved,
                                true,
                                mounts,
                                VfsPermission.Read | VfsPermission.List));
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

        if (requireWritableMount && (targetMount.IsReadOnly || targetMount.StorageProvider.Capabilities.IsReadOnly))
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
            rollupRecorder?.RecordAccessEvent(
                "ACL_DENIED",
                resolveRes.Value.NormalizedVirtualPath.Value,
                string.IsNullOrWhiteSpace(sessionRes.Value.Protocol) ? "FTPS" : sessionRes.Value.Protocol,
                isError: true);
            return VfsResult<ResolvedAccessContext>.Failure(CoreErrorCode.AccessDenied, "ACL denied operation.");
        }

        VfsPermission effectivePerms = EvaluateEffectivePermissions(
            sessionRes.Value,
            resolveRes.Value.NormalizedVirtualPath,
            targetMount,
            aclRules);

        return VfsResult<ResolvedAccessContext>.Success(
            new ResolvedAccessContext(sessionRes.Value, targetMount, resolveRes.Value, false, mounts, effectivePerms));
    }

    /// <summary>
    /// [ResolveRollupSessionDimensions] セッショントークンから日次統計用のユーザー名・代表グループ・プロトコルを解決します。
    /// </summary>
    private (string Username, string GroupName, string Protocol) ResolveRollupSessionDimensions(string engineId, string sessionToken)
    {
        VfsResult<ActiveSession> sessRes = sessionManager.ValidateSession(engineId, sessionToken);
        if (!sessRes.IsSuccess || sessRes.Value is null)
        {
            return ("(unknown)", "-", "FTPS");
        }

        ActiveSession s = sessRes.Value;
        string group = s.GroupNames is { Count: > 0 } ? s.GroupNames[0] : "-";
        string proto = string.IsNullOrWhiteSpace(s.Protocol) ? "FTPS" : s.Protocol;
        return (s.Username, group, proto);
    }

    /// <summary>
    /// [EvaluateEffectivePermissions] 指定セッションおよび仮想パスに対して VFS 上で実際に許可されている全権限フラグを算出します。
    /// </summary>
    /// <param name="session">認証済みセッション情報。</param>
    /// <param name="normalizedVirtualPath">正規化済み仮想パス。</param>
    /// <param name="targetMount">対象マウントコンテキスト。</param>
    /// <param name="aclRules">評価対象の ACL ルール一覧。</param>
    /// <returns>許可された権限を組み合わせた <see cref="VfsPermission"/> ビットフラグ。</returns>
    /// <remarks>
    /// 注意点：マウントが <c>IsReadOnly = true</c> の場合は書き込み・削除・リネーム・ディレクトリ作成権限を除外します。
    /// </remarks>
    private VfsPermission EvaluateEffectivePermissions(
        ActiveSession session,
        VirtualPath normalizedVirtualPath,
        MountContext targetMount,
        IReadOnlyList<AclEntryRule> aclRules)
    {
        VfsPermission result = VfsPermission.None;
        VfsPermission[] candidates =
        [
            VfsPermission.Read,
            VfsPermission.List,
            VfsPermission.Write,
            VfsPermission.Delete,
            VfsPermission.Rename,
            VfsPermission.CreateDir,
        ];

        foreach (VfsPermission flag in candidates)
        {
            if ((targetMount.IsReadOnly || targetMount.StorageProvider.Capabilities.IsReadOnly) &&
                flag is VfsPermission.Write or VfsPermission.Delete or VfsPermission.Rename or VfsPermission.CreateDir)
            {
                continue;
            }

            VfsPermission evalFlag = flag;
            if (targetMount.EnforceReadOnCwdAndList && flag == VfsPermission.List)
            {
                evalFlag |= VfsPermission.Read;
            }

            if (aclEvaluator.EvaluateWithOwnerFallback(
                session.UserId,
                session.GroupIds,
                normalizedVirtualPath,
                evalFlag,
                aclRules,
                targetMount.OwnerUserId,
                targetMount.OwnerGroupId,
                targetMount.OwnerPermissionsMask,
                targetMount.GroupPermissionsMask,
                targetMount.OtherPermissionsMask))
            {
                result |= flag;
            }
        }

        return result;
    }

    /// <summary>
    /// [ClampChunkSize] 要求されたチャンクサイズを許容範囲内（64 KiB から 256 KiB）にクランプします。
    /// </summary>
    /// <param name="requested">クライアントから要求されたチャンクサイズ（バイト単位）。</param>
    /// <returns>実際に使用するチャンクサイズ（バイト単位）。0 指定時はデフォルト値を返します。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private int ClampChunkSize(uint requested)
    {
        if (requested == 0)
        {
            return (int)_options.DefaultChunkSizeBytes;
        }

        return (int)Math.Clamp(requested, 65_536u, 262_144u);
    }

    /// <summary>
    /// [BuildRuntimeLimits] EngineIpcOptions の既定値から RuntimeLimits メッセージを構築します。
    /// </summary>
    /// <returns>初期化された RuntimeLimits インスタンス。</returns>
    /// <remarks>
    /// 注意点：settingsStore が未指定の場合のフォールバックとして使用されます。
    /// </remarks>
    private RuntimeLimits BuildRuntimeLimits() => new()
    {
        ChunkSizeBytes = _options.DefaultChunkSizeBytes,
        MaxConnections = _options.MaxConnections,
        MaxConnectionsPerIp = _options.MaxConnectionsPerIp,
        UnaryRpcTimeoutMs = _options.UnaryRpcTimeoutMs,
        HandleIdleTimeoutSeconds = _options.HandleIdleTimeoutSeconds,
        MaxHandleLifetimeSeconds = _options.MaxHandleLifetimeSeconds,
        GlobalBandwidthLimitBps = _options.GlobalBandwidthLimitBps,
        CheckDataConnectionIp = true,
        PreferPostQuantumKeyExchange = true,
    };

    /// <summary>
    /// [OkStatus] 成功を表す Protobuf の OperationStatus を生成します。
    /// </summary>
    /// <returns>Code が Ok に設定された OperationStatus。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ProtoOperationStatus OkStatus() => new()
    {
        Code = ProtoErrorCode.Ok,
        DebugMessage = string.Empty,
    };

    /// <summary>
    /// [FailureStatus] 指定したエラーコードとデバッグメッセージから失敗を表す OperationStatus を生成します。
    /// </summary>
    /// <param name="code">コア層のエラーコード。</param>
    /// <param name="debugMessage">デバッグ用エラーメッセージ。null の場合は空文字列に置換されます。</param>
    /// <returns>変換されたエラーコードを設定した OperationStatus。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ProtoOperationStatus FailureStatus(CoreErrorCode code, string? debugMessage) => new()
    {
        Code = (ProtoErrorCode)(int)code,
        DebugMessage = debugMessage ?? string.Empty,
    };

    /// <summary>
    /// [MapHookDenialErrorCode] フック拒否結果の FTP ステータスコードを対応する既存の IPC エラーコードへ変換します。
    /// </summary>
    /// <param name="result">拒否を示す <see cref="HookResult"/>。</param>
    /// <param name="defaultCode">FTP ステータスコード未指定または未知コード時に使用する既定エラーコード。</param>
    /// <returns>マッピングされた <see cref="CoreErrorCode"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static CoreErrorCode MapHookDenialErrorCode(HookResult result, CoreErrorCode defaultCode)
        => result.FtpStatusCode switch
        {
            530 => CoreErrorCode.AuthInvalidCredentials,
            550 => CoreErrorCode.AccessDenied,
            552 => CoreErrorCode.QuotaExceeded,
            553 => CoreErrorCode.PathInvalid,
            421 => CoreErrorCode.MaintenanceMode,
            426 => CoreErrorCode.TransferCancelled,
            450 => CoreErrorCode.RateLimited,
            451 => CoreErrorCode.InternalError,
            _ => defaultCode,
        };

    /// <summary>
    /// [ToProtoEntry] ストレージエントリ情報・セッション所有者情報・VFS 実効権限を gRPC 契約用の VfsEntry メッセージへ変換します。
    /// </summary>
    /// <param name="entry">変換元のストレージエントリ情報。</param>
    /// <param name="virtualPath">エントリの正規化済み仮想パス。</param>
    /// <param name="session">ログイン中の FTP セッション情報（所有者/グループ補完に使用）。</param>
    /// <param name="effectivePermissions">算出された実効 VFS 権限フラグ。</param>
    /// <returns>変換後の VfsEntry メッセージ。</returns>
    /// <remarks>
    /// 注意点：DisplayPermissions の下位 12 ビットへ UNIX POSIX モード（0755/0555/0644/0444）、上位ビットへ実効 VFS 権限ビットマスク（フラグ付き）を格納します。
    /// </remarks>
    private static VfsEntry ToProtoEntry(
        StorageEntryInfo entry,
        string virtualPath,
        ActiveSession? session = null,
        VfsPermission? effectivePermissions = null)
    {
        uint displayPermissions = entry.DisplayPermissions;
        if (effectivePermissions is { } perms)
        {
            bool writable = entry.IsDirectory
                ? perms.HasFlag(VfsPermission.Write) || perms.HasFlag(VfsPermission.CreateDir) || perms.HasFlag(VfsPermission.Delete)
                : perms.HasFlag(VfsPermission.Write) || perms.HasFlag(VfsPermission.Delete);
            uint posixMode = entry.IsDirectory
                ? (writable ? 0x1EDu : 0x16Du)
                : (writable ? 0x1A4u : 0x124u);
            displayPermissions = 0x8000_0000u | (((uint)perms & 0x3Fu) << 16) | posixMode;
        }

        string owner = !string.IsNullOrWhiteSpace(entry.OwnerName) && !string.Equals(entry.OwnerName, "ftp", StringComparison.Ordinal)
            ? entry.OwnerName
            : (!string.IsNullOrWhiteSpace(session?.Username) ? session.Username : "jinrai");

        string? primaryGroup = session?.GroupNames?.FirstOrDefault(g => !string.IsNullOrWhiteSpace(g));
        string group = !string.IsNullOrWhiteSpace(entry.GroupName) && !string.Equals(entry.GroupName, "ftp", StringComparison.Ordinal)
            ? entry.GroupName
            : (!string.IsNullOrWhiteSpace(primaryGroup) ? primaryGroup : "ftp");

        return new VfsEntry
        {
            Name = entry.Name,
            VirtualPath = virtualPath,
            IsDirectory = entry.IsDirectory,
            SizeBytes = entry.SizeBytes,
            ModifiedAt = Timestamp.FromDateTimeOffset(entry.ModifiedAtUtc),
            DisplayPermissions = displayPermissions,
            OwnerName = SanitizeMetadataToken(owner, "jinrai"),
            GroupName = SanitizeMetadataToken(group, "ftp"),
        };
    }

    /// <summary>
    /// [SanitizeMetadataToken] MLSD/LIST 出力で形式崩れを防ぐため所有者名・グループ名中の区切り文字を安全な文字へ置換します。
    /// </summary>
    /// <param name="value">元のトークン文字列。</param>
    /// <param name="fallback">空文字時のフォールバック文字列。</param>
    /// <returns>サニタイズ済み文字列。</returns>
    /// <remarks>
    /// 注意点：空白・セミコロン・CR/LF はアンダースコアへ置換します。
    /// </remarks>
    private static string SanitizeMetadataToken(string? value, string fallback)
    {
        string trimmed = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return fallback;
        }

        return trimmed
            .Replace(' ', '_')
            .Replace(';', '_')
            .Replace('\r', '_')
            .Replace('\n', '_');
    }

    /// <summary>
    /// [FromProto] gRPC 契約の WriteMode 列挙値をコア層の WriteMode 列挙値へ変換します。
    /// </summary>
    /// <param name="mode">変換元の Protobuf WriteMode。</param>
    /// <returns>対応するコア層の WriteMode。未知の値は Overwrite にフォールバックします。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static CoreWriteMode FromProto(ProtoWriteMode mode) => mode switch
    {
        ProtoWriteMode.CreateNew => CoreWriteMode.CreateNew,
        ProtoWriteMode.Overwrite => CoreWriteMode.Overwrite,
        ProtoWriteMode.Append => CoreWriteMode.Append,
        ProtoWriteMode.Resume => CoreWriteMode.Resume,
        ProtoWriteMode.PartialWrite => CoreWriteMode.PartialWrite,
        _ => CoreWriteMode.Overwrite,
    };

    /// <summary>
    /// [MapPermission] gRPC 契約の PathOperation を対応する VfsPermission フラグへマッピングします。
    /// </summary>
    /// <param name="op">パス認可要求の操作種別。</param>
    /// <returns>対応する VfsPermission。該当しない場合は VfsPermission.None。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [RequiresWrite] 指定された PathOperation が書き込み可能なマウントを必要とする操作かどうかを判定します。
    /// </summary>
    /// <param name="op">判定対象のパス操作種別。</param>
    /// <returns>書き込み系操作であれば true、読み取り・一覧系操作であれば false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static bool RequiresWrite(PathOperation op) => op is
        PathOperation.Write or
        PathOperation.Delete or
        PathOperation.Mkdir or
        PathOperation.Rmdir or
        PathOperation.Rename;

    /// <summary>
    /// 認可・解決処理の結果として得られるセッション、対象マウント、解決済みパス、および全マウント一覧を保持する内部レコードです。
    /// </summary>
    /// <param name="Session">検証済みのアクティブセッション。</param>
    /// <param name="Mount">解決された対象マウントコンテキスト。</param>
    /// <param name="ResolvedMount">正規化済みパスおよびプロバイダー相対パスを含む解決結果。</param>
    /// <param name="IsSynthesizedVirtualDirectory">合成された仮想親ディレクトリである場合は true。</param>
    /// <param name="AllMounts">システムに登録されているすべてのマウントコンテキスト一覧。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private sealed record ResolvedAccessContext(
        ActiveSession Session,
        MountContext Mount,
        ResolvedMountPath ResolvedMount,
        bool IsSynthesizedVirtualDirectory,
        IReadOnlyList<MountContext> AllMounts,
        VfsPermission EffectivePermissions = VfsPermission.Read | VfsPermission.List);
}
