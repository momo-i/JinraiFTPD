// ============================================================================
// ファイル名 : HandleTable.cs
// 機能概要   : 読み取り・書き込みファイルハンドルの生存期間管理および冪等性キャッシュを提供するテーブル。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-16
// ============================================================================

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using JinraiFTPD.Application.Storage;
using JinraiFTPD.Core;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Engine.Ipc;

/// <summary>
/// アクティブなストレージハンドルの種別を表します。
/// </summary>
public enum HandleKind
{
    Read = 1,
    Write = 2,
}

/// <summary>
/// エンジンと共有中のファイル読み書きハンドルの実行コンテキストを保持するクラスです。
/// </summary>
/// <remarks>
/// 注意点：最終アクセス時刻の読み書きは Interlocked によりスレッドセーフに制御されます。
/// </remarks>
public sealed class ActiveHandleContext
{
    private long _lastAccessedTicks;

    /// <summary>
    /// [ActiveHandleContext] アクティブハンドルコンテキストの新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="handleId">発行された一意のハンドル ID。</param>
    /// <param name="kind">ハンドルの種別（Read または Write）。</param>
    /// <param name="engineId">ハンドルを所有するエンジンの識別子。</param>
    /// <param name="sessionToken">紐づくクライアントセッショントークン。</param>
    /// <param name="transferId">紐づく転送識別子。</param>
    /// <param name="userId">操作ユーザーの識別子。</param>
    /// <param name="mountId">対象マウントの識別子。</param>
    /// <param name="targetRelativePath">マウントルートからの対象相対パス。</param>
    /// <param name="tempRelativePath">書き込み時の一時ファイル相対パス。読み取り時は null。</param>
    /// <param name="storageProvider">操作対象のストレージプロバイダー。</param>
    /// <param name="readHandle">読み取りハンドル。書き込み時は null。</param>
    /// <param name="writeHandle">書き込みハンドル。読み取り時は null。</param>
    /// <param name="createdAtUtc">ハンドル作成日時（UTC）。</param>
    /// <param name="initialReadOffset">読み取り開始オフセット（バイト単位）。</param>
    /// <remarks>
    /// 注意点：作成時に専用の CancellationTokenSource を生成し、最終アクセス時刻を作成日時で初期化します。
    /// </remarks>
    public ActiveHandleContext(
        string handleId,
        HandleKind kind,
        string engineId,
        string sessionToken,
        string transferId,
        Guid userId,
        Guid mountId,
        string targetRelativePath,
        string? tempRelativePath,
        IStorageProvider storageProvider,
        IStorageReadHandle? readHandle,
        IStorageWriteHandle? writeHandle,
        DateTimeOffset createdAtUtc,
        long initialReadOffset = 0,
        string? normalizedVirtualPath = null,
        string? username = null,
        string? clientIp = null)
    {
        HandleId = handleId;
        Kind = kind;
        EngineId = engineId;
        SessionToken = sessionToken;
        TransferId = transferId;
        UserId = userId;
        MountId = mountId;
        TargetRelativePath = targetRelativePath;
        TempRelativePath = tempRelativePath;
        StorageProvider = storageProvider;
        ReadHandle = readHandle;
        WriteHandle = writeHandle;
        CreatedAtUtc = createdAtUtc;
        InitialReadOffset = initialReadOffset;
        NormalizedVirtualPath = normalizedVirtualPath;
        Username = username;
        ClientIp = clientIp;
        _lastAccessedTicks = createdAtUtc.UtcTicks;
        CancellationSource = new CancellationTokenSource();
    }

    public string HandleId { get; }
    public HandleKind Kind { get; }
    public string EngineId { get; }
    public string SessionToken { get; }
    public string TransferId { get; }
    public Guid UserId { get; }
    public Guid MountId { get; }
    public string TargetRelativePath { get; }
    public string? TempRelativePath { get; }
    public IStorageProvider StorageProvider { get; }
    public IStorageReadHandle? ReadHandle { get; }
    public IStorageWriteHandle? WriteHandle { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public long InitialReadOffset { get; }
    public string? NormalizedVirtualPath { get; }
    public string? Username { get; }
    public string? ClientIp { get; }
    public CancellationTokenSource CancellationSource { get; }

    public DateTimeOffset LastAccessedAtUtc => new(Interlocked.Read(ref _lastAccessedTicks), TimeSpan.Zero);

    /// <summary>
    /// [Touch] ハンドルの最終アクセス時刻を現在時刻（UTC）で更新します。
    /// </summary>
    /// <param name="nowUtc">更新後の最終アクセス時刻（UTC）。</param>
    /// <remarks>
    /// 注意点：Interlocked.Exchange によるスレッドセーフな更新を行います。
    /// </remarks>
    public void Touch(DateTimeOffset nowUtc)
    {
        Interlocked.Exchange(ref _lastAccessedTicks, nowUtc.UtcTicks);
    }
}

/// <summary>
/// HandleTable のタイムアウト設定を保持するオプションレコードです。
/// </summary>
/// <param name="IdleTimeout">無通信によるハンドル失効までのアイドルタイムアウト。</param>
/// <param name="MaxLifetime">ハンドルの最大生存期間。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record HandleTableOptions(
    TimeSpan IdleTimeout,
    TimeSpan MaxLifetime)
{
    public static HandleTableOptions Default { get; } = new(
        IdleTimeout: TimeSpan.FromSeconds(300),
        MaxLifetime: TimeSpan.FromHours(24));
}

/// <summary>
/// エンジンから開かれたファイル読み取り・書き込みハンドルの一元管理、検証、タイムアウト失効、およびコミット冪等性キャッシュを提供するテーブルです。
/// </summary>
/// <param name="options">タイムアウト設定オプション。null の場合はデフォルト設定を使用します。</param>
/// <param name="timeProvider">現在時刻の取得に使用するプロバイダー。null の場合はシステム時刻を使用します。</param>
/// <remarks>
/// 注意点：ConcurrentDictionary を使用し、複数スレッドからの同時登録・検証・破棄に対してスレッドセーフです。
/// </remarks>
public sealed class HandleTable(
    HandleTableOptions? options = null,
    TimeProvider? timeProvider = null) : IActiveHandleRegistry
{
    private readonly ConcurrentDictionary<string, ActiveHandleContext> _handles = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StorageEntryInfo> _commitIdempotencyCache = new(StringComparer.Ordinal);
    private readonly HandleTableOptions _options = options ?? HandleTableOptions.Default;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>現在開かれているアクティブなファイルハンドル数を取得します。</summary>
    public int ActiveHandleCount => _handles.Count;

    /// <summary>
    /// [RegisterReadHandle] 読み取り用ストレージハンドルを登録し、生成されたハンドル ID を返します。
    /// </summary>
    /// <param name="engineId">要求元のエンジン識別子。</param>
    /// <param name="sessionToken">紐づくセッショントークン。</param>
    /// <param name="transferId">転送識別子。</param>
    /// <param name="userId">ユーザー識別子。</param>
    /// <param name="mountId">マウント識別子。</param>
    /// <param name="targetRelativePath">対象ファイルの相対パス。</param>
    /// <param name="storageProvider">使用するストレージプロバイダー。</param>
    /// <param name="readHandle">オープン済みの読み取りハンドル。</param>
    /// <param name="initialReadOffset">読み取り開始オフセット（バイト単位）。</param>
    /// <returns>暗号学的に安全な乱数から生成されたハンドル ID。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public string RegisterReadHandle(
        string engineId,
        string sessionToken,
        string transferId,
        Guid userId,
        Guid mountId,
        string targetRelativePath,
        IStorageProvider storageProvider,
        IStorageReadHandle readHandle,
        long initialReadOffset = 0)
    {
        string handleId = GenerateHandleId();
        var ctx = new ActiveHandleContext(
            handleId,
            HandleKind.Read,
            engineId,
            sessionToken,
            transferId,
            userId,
            mountId,
            targetRelativePath,
            tempRelativePath: null,
            storageProvider,
            readHandle,
            writeHandle: null,
            _timeProvider.GetUtcNow(),
            initialReadOffset);

        _handles[handleId] = ctx;
        return handleId;
    }

    /// <summary>
    /// [RegisterWriteHandle] 書き込み用ストレージハンドルを登録し、生成されたハンドル ID を返します。
    /// </summary>
    /// <param name="engineId">要求元のエンジン識別子。</param>
    /// <param name="sessionToken">紐づくセッショントークン。</param>
    /// <param name="transferId">転送識別子。</param>
    /// <param name="userId">ユーザー識別子。</param>
    /// <param name="mountId">マウント識別子。</param>
    /// <param name="targetRelativePath">コミット先の相対パス。</param>
    /// <param name="tempRelativePath">書き込み中の一時ファイル相対パス。</param>
    /// <param name="storageProvider">使用するストレージプロバイダー。</param>
    /// <param name="writeHandle">オープン済みの書き込みハンドル。</param>
    /// <returns>暗号学的に安全な乱数から生成されたハンドル ID。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public string RegisterWriteHandle(
        string engineId,
        string sessionToken,
        string transferId,
        Guid userId,
        Guid mountId,
        string targetRelativePath,
        string tempRelativePath,
        IStorageProvider storageProvider,
        IStorageWriteHandle writeHandle,
        string? normalizedVirtualPath = null,
        string? username = null,
        string? clientIp = null)
    {
        string handleId = GenerateHandleId();
        var ctx = new ActiveHandleContext(
            handleId,
            HandleKind.Write,
            engineId,
            sessionToken,
            transferId,
            userId,
            mountId,
            targetRelativePath,
            tempRelativePath,
            storageProvider,
            readHandle: null,
            writeHandle,
            _timeProvider.GetUtcNow(),
            normalizedVirtualPath: normalizedVirtualPath,
            username: username,
            clientIp: clientIp);

        _handles[handleId] = ctx;
        return handleId;
    }

    /// <summary>
    /// [ValidateAndTouchAsync] ハンドル ID の存在・種別・所有者バインディング・有効期限を検証し、有効であれば最終アクセス時刻を更新します。
    /// </summary>
    /// <param name="handleId">検証対象のハンドル ID。</param>
    /// <param name="expectedKind">期待されるハンドル種別。</param>
    /// <param name="engineId">要求元のエンジン識別子。</param>
    /// <param name="sessionToken">要求元のセッショントークン。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>検証結果および成功時の ActiveHandleContext。</returns>
    /// <remarks>
    /// 注意点：最大生存期間またはアイドルタイムアウトを超過していた場合はハンドルを削除・破棄した上で HandleExpired を返します。
    /// </remarks>
    public async Task<VfsResult<ActiveHandleContext>> ValidateAndTouchAsync(
        string handleId,
        HandleKind expectedKind,
        string engineId,
        string sessionToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(handleId) || !_handles.TryGetValue(handleId, out ActiveHandleContext? ctx))
        {
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.HandleExpired, "Handle not found or expired.");
        }

        if (ctx.Kind != expectedKind)
        {
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.AccessDenied, "Handle kind mismatch.");
        }

        if (!string.Equals(ctx.EngineId, engineId, StringComparison.Ordinal)
            || !string.Equals(ctx.SessionToken, sessionToken, StringComparison.Ordinal))
        {
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.AccessDenied, "Handle context binding mismatch.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now - ctx.CreatedAtUtc > _options.MaxLifetime || now - ctx.LastAccessedAtUtc > _options.IdleTimeout)
        {
            await RemoveAndDisposeHandleAsync(handleId, abortWrite: true, ct);
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.HandleExpired, "Handle expired.");
        }

        ctx.Touch(now);
        return VfsResult<ActiveHandleContext>.Success(ctx);
    }

    /// <summary>
    /// [RemoveAndDisposeHandleAsync] 指定されたハンドルをテーブルから削除し、関連するリソースを破棄します。
    /// </summary>
    /// <param name="handleId">削除対象のハンドル ID。</param>
    /// <param name="abortWrite">書き込みハンドルが存在する場合に一時書き込みを中断するかどうか。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>処理結果を表す VfsResult。</returns>
    /// <remarks>
    /// 注意点：対象のハンドルが既に存在しない場合でも成功を返します。
    /// </remarks>
    public async Task<VfsResult> RemoveAndDisposeHandleAsync(
        string handleId,
        bool abortWrite,
        CancellationToken ct = default)
    {
        if (!_handles.TryRemove(handleId, out ActiveHandleContext? ctx))
        {
            return VfsResult.Success();
        }

        await DisposeContextAsync(ctx, abortWrite, ct);
        return VfsResult.Success();
    }

    /// <summary>
    /// [InvalidateByEngineAsync] 指定したエンジン ID に紐づくすべてのアクティブハンドルを無効化して破棄します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>無効化・破棄されたハンドルの件数。</returns>
    /// <remarks>
    /// 注意点：書き込みハンドルが含まれる場合は中断処理（abortWrite = true）を実行します。
    /// </remarks>
    public async Task<int> InvalidateByEngineAsync(string engineId, CancellationToken ct = default)
    {
        int count = 0;
        foreach (KeyValuePair<string, ActiveHandleContext> kvp in _handles)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && _handles.TryRemove(kvp.Key, out ActiveHandleContext? removed))
            {
                await DisposeContextAsync(removed, abortWrite: true, ct);
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// [InvalidateBySessionAsync] 指定したエンジン ID およびセッショントークンに紐づくすべてのアクティブハンドルを無効化して破棄します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>無効化・破棄されたハンドルの件数。</returns>
    /// <remarks>
    /// 注意点：書き込みハンドルが含まれる場合は中断処理（abortWrite = true）を実行します。
    /// </remarks>
    public async Task<int> InvalidateBySessionAsync(string engineId, string sessionToken, CancellationToken ct = default)
    {
        int count = 0;
        foreach (KeyValuePair<string, ActiveHandleContext> kvp in _handles)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && string.Equals(kvp.Value.SessionToken, sessionToken, StringComparison.Ordinal)
                && _handles.TryRemove(kvp.Key, out ActiveHandleContext? removed))
            {
                await DisposeContextAsync(removed, abortWrite: true, ct);
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// [CancelTransferAsync] 指定した転送 ID に紐づくアクティブハンドルをキャンセルして破棄します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="transferId">キャンセル対象の転送識別子。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>該当ハンドルが 1 件以上見つかりキャンセルされた場合は true、見つからなかった場合は false。</returns>
    /// <remarks>
    /// 注意点：ハンドルの CancellationSource をキャンセルした上でストレージ書き込みを中断・破棄します。
    /// </remarks>
    public async Task<bool> CancelTransferAsync(string engineId, string sessionToken, string transferId, CancellationToken ct = default)
    {
        bool found = false;
        foreach (KeyValuePair<string, ActiveHandleContext> kvp in _handles)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && string.Equals(kvp.Value.SessionToken, sessionToken, StringComparison.Ordinal)
                && string.Equals(kvp.Value.TransferId, transferId, StringComparison.Ordinal)
                && _handles.TryRemove(kvp.Key, out ActiveHandleContext? removed))
            {
                await removed.CancellationSource.CancelAsync();
                await DisposeContextAsync(removed, abortWrite: true, ct);
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// [TryGetCommittedEntry] 冪等性キーに一致する過去のコミット済みエントリ情報をキャッシュから取得します。
    /// </summary>
    /// <param name="engineId">エンジンの識別子。</param>
    /// <param name="sessionToken">セッショントークン。</param>
    /// <param name="idempotencyKey">リクエストの冪等性キー。</param>
    /// <param name="entry">キャッシュされていたエントリ情報。未登録時は null。</param>
    /// <returns>キャッシュに存在する場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：idempotencyKey が空白文字のみまたは空の場合は常に false を返します。
    /// </remarks>
    public bool TryGetCommittedEntry(string engineId, string sessionToken, string idempotencyKey, out StorageEntryInfo? entry)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            entry = null;
            return false;
        }

        string cacheKey = BuildIdempotencyKey(engineId, sessionToken, idempotencyKey);
        return _commitIdempotencyCache.TryGetValue(cacheKey, out entry);
    }

    /// <summary>
    /// [RecordCommittedEntry] コミット成功後のエントリ情報を冪等性キャッシュに記録します。
    /// </summary>
    /// <param name="engineId">エンジンの識別子。</param>
    /// <param name="sessionToken">セッショントークン。</param>
    /// <param name="idempotencyKey">リクエストの冪等性キー。</param>
    /// <param name="entry">記録するコミット済みエントリ情報。</param>
    /// <remarks>
    /// 注意点：idempotencyKey が空白文字のみまたは空の場合は記録を行いません。
    /// </remarks>
    public void RecordCommittedEntry(string engineId, string sessionToken, string idempotencyKey, StorageEntryInfo entry)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return;
        }

        string cacheKey = BuildIdempotencyKey(engineId, sessionToken, idempotencyKey);
        _commitIdempotencyCache[cacheKey] = entry;
    }

    /// <summary>
    /// [IsTempFileActive] 指定したマウント上の一時ファイルパスが現在書き込みハンドルによって使用中かどうかを判定します。
    /// </summary>
    /// <param name="mountId">マウント識別子。</param>
    /// <param name="relativeTempPath">判定対象の一時ファイル相対パス。</param>
    /// <returns>アクティブな書き込みハンドルが使用中であれば true、そうでなければ false。</returns>
    /// <remarks>
    /// 注意点：一時ファイルガベージコレクタからの保護判定に使用されます。
    /// </remarks>
    public bool IsTempFileActive(Guid mountId, string relativeTempPath)
    {
        foreach (ActiveHandleContext ctx in _handles.Values)
        {
            if (ctx.Kind == HandleKind.Write
                && ctx.MountId == mountId
                && string.Equals(ctx.TempRelativePath, relativeTempPath, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [BuildIdempotencyKey] エンジン ID、セッショントークン、および冪等性キーを結合したキャッシュキーを生成します。
    /// </summary>
    /// <param name="engineId">エンジンの識別子。</param>
    /// <param name="sessionToken">セッショントークン。</param>
    /// <param name="idempotencyKey">冪等性キー。</param>
    /// <returns>結合された一意なキャッシュキー文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static string BuildIdempotencyKey(string engineId, string sessionToken, string idempotencyKey) =>
        string.Concat(engineId, "|", sessionToken, "|", idempotencyKey);

    /// <summary>
    /// [GenerateHandleId] 暗号学的に安全な乱数バイト列から Base64Url エンコードされたハンドル ID を生成します。
    /// </summary>
    /// <returns>新しく生成されたハンドル ID 文字列。</returns>
    /// <remarks>
    /// 注意点：32 バイトの乱数を使用します。
    /// </remarks>
    private static string GenerateHandleId() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// [DisposeContextAsync] ハンドルコンテキストのキャンセル通知、読み書きハンドルの解放、および必要に応じた書き込み中断を実行します。
    /// </summary>
    /// <param name="ctx">破棄対象のアクティブハンドルコンテキスト。</param>
    /// <param name="abortWrite">書き込みハンドルに対して中断処理を行う場合は true。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>破棄処理の完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：キャンセル呼び出し時の例外は破棄処理の継続のため無視されます。
    /// </remarks>
    private static async Task DisposeContextAsync(ActiveHandleContext ctx, bool abortWrite, CancellationToken ct)
    {
        try
        {
            await ctx.CancellationSource.CancelAsync();
        }
        catch
        {
            // Ignore cancellation errors during teardown
        }

        if (ctx.ReadHandle is not null)
        {
            await ctx.ReadHandle.DisposeAsync();
        }

        if (ctx.WriteHandle is not null)
        {
            if (abortWrite)
            {
                await ctx.StorageProvider.AbortWriteAsync(ctx.WriteHandle, ct);
            }

            await ctx.WriteHandle.DisposeAsync();
        }

        ctx.CancellationSource.Dispose();
    }
}

