// ============================================================================
// ファイル名 : LdapClient.cs
// 機能概要   : 純粋 .NET 10 (TCP / SslStream / BER) による LDAP v3 接続・Bind・Search・StartTLS・疎通確認クライアント
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapBindResult] LDAP Bind 操作の応答結果を表します。
/// </summary>
/// <param name="ResultCode">RFC 4511 resultCode（0=成功、49=資格情報不正等）。</param>
/// <param name="DiagnosticMessage">診断メッセージ（パスワード非含有）。</param>
public sealed record LdapBindResult(int ResultCode, string DiagnosticMessage)
{
    /// <summary>Bind が成功したかどうかを返します。</summary>
    public bool IsSuccess => ResultCode == 0;
}

/// <summary>
/// [LdapSearchResult] LDAP Search 操作の結果エントリ群および終了コードを表します。
/// </summary>
/// <param name="ResultCode">SearchResultDone の resultCode。</param>
/// <param name="Entries">取得されたエントリ一覧。</param>
/// <param name="DiagnosticMessage">診断メッセージ。</param>
public sealed record LdapSearchResult(
    int ResultCode,
    IReadOnlyList<LdapEntry> Entries,
    string DiagnosticMessage);

/// <summary>
/// [LdapHealthResult] LDAP サーバー疎通確認 API 向けの診断結果です。
/// </summary>
/// <param name="Reachable">TCP/TLS および必要に応じた Bind/検索が成功した場合は <see langword="true"/>。</param>
/// <param name="SecurityMode">使用されたセキュリティモード。</param>
/// <param name="Endpoint">接続先エンドポイント表記（<c>host:port</c>）。</param>
/// <param name="BindSucceeded">サービスアカウント Bind（未設定時は接続成功）が成功したか。</param>
/// <param name="BaseDnChecked">Base DN（またはルート DSE）検索に成功したか。</param>
/// <param name="LatencyMs">所要時間（ミリ秒）。</param>
/// <param name="Message">管理 UI 表示用の日本語メッセージ（機密値なし）。</param>
public sealed record LdapHealthResult(
    bool Reachable,
    string SecurityMode,
    string Endpoint,
    bool BindSucceeded,
    bool BaseDnChecked,
    long LatencyMs,
    string Message);

/// <summary>
/// [ILdapConnection] 単一の確立済み LDAP v3 接続に対する操作契約です。
/// </summary>
public interface ILdapConnection : IAsyncDisposable
{
    /// <summary>
    /// [BindAsync] Simple Bind を実行します。
    /// </summary>
    /// <param name="dn">バインド DN または UPN。</param>
    /// <param name="password">パスワード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>Bind 応答結果。</returns>
    Task<LdapBindResult> BindAsync(string dn, string password, CancellationToken ct);

    /// <summary>
    /// [SearchAsync] RFC 4515 フィルタを用いてディレクトリ検索を実行します。
    /// </summary>
    /// <param name="baseDn">検索基準 DN。</param>
    /// <param name="scope">検索スコープ。</param>
    /// <param name="filter">RFC 4515 フィルタ文字列。</param>
    /// <param name="attributes">取得属性名一覧。</param>
    /// <param name="sizeLimit">返却上限件数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>検索結果エントリ一覧および resultCode。</returns>
    Task<LdapSearchResult> SearchAsync(
        string baseDn,
        LdapSearchScope scope,
        string filter,
        IReadOnlyList<string> attributes,
        int sizeLimit,
        CancellationToken ct);

    /// <summary>
    /// [UnbindAsync] ベストエフォートで UnbindRequest を送信して接続を終了します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    Task UnbindAsync(CancellationToken ct = default);
}

/// <summary>
/// [ILdapClient] LDAP 接続確立および疎通確認を提供するクライアント契約です。
/// </summary>
public interface ILdapClient
{
    /// <summary>
    /// [ConnectAsync] 設定されたセキュリティモードで LDAP サーバーへ接続します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>確立済み <see cref="ILdapConnection"/>。</returns>
    Task<ILdapConnection> ConnectAsync(CancellationToken ct);

    /// <summary>
    /// [CheckHealthAsync] 接続・TLS 確立・サービスアカウント Bind（設定時）・Base DN 軽量検索を実行して疎通結果を返します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>機密値を含まない <see cref="LdapHealthResult"/>。</returns>
    Task<LdapHealthResult> CheckHealthAsync(CancellationToken ct);
}

/// <summary>
/// [LdapClient] .NET 10 標準ソケット・<see cref="SslStream"/>・BER コーデックのみで実装した LDAP v3 クライアントです。
/// </summary>
public sealed class LdapClient(LdapOptions options) : ILdapClient
{
    private readonly LdapOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <inheritdoc />
    public async Task<ILdapConnection> ConnectAsync(CancellationToken ct)
    {
        LdapSecurityMode mode = _options.GetSecurityMode();
        int timeoutSec = _options.GetEffectiveTimeoutSeconds();

        var tcp = new TcpClient();
        Stream? activeStream = null;
        try
        {
            await tcp.ConnectAsync(_options.Host.Trim(), _options.Port, ct).ConfigureAwait(false);
            NetworkStream netStream = tcp.GetStream();
            activeStream = netStream;

            if (mode == LdapSecurityMode.Ldaps)
            {
                SslStream ssl = await UpgradeToTlsAsync(netStream, ct).ConfigureAwait(false);
                activeStream = ssl;
            }
            else if (mode == LdapSecurityMode.StartTls)
            {
                byte[] startTlsReq = LdapBerCodec.EncodeStartTlsRequest(1);
                await netStream.WriteAsync(startTlsReq, ct).ConfigureAwait(false);
                await netStream.FlushAsync(ct).ConfigureAwait(false);

                byte[] rawResp = await LdapBerCodec.ReadMessageAsync(netStream, ct).ConfigureAwait(false);
                LdapDecodedMessage decoded = LdapBerCodec.DecodeMessage(rawResp);
                if (decoded.OperationTag != LdapBerCodec.ExtendedResponseTag || decoded.ResultCode != 0)
                {
                    throw new IOException($"LDAP StartTLS 昇格に失敗しました。resultCode: {decoded.ResultCode}。平文フォールバックを拒否し切断します。");
                }

                SslStream ssl = await UpgradeToTlsAsync(netStream, ct).ConfigureAwait(false);
                activeStream = ssl;
            }

            return new LdapConnection(tcp, activeStream, timeoutSec, initialMessageId: mode == LdapSecurityMode.StartTls ? 1 : 0);
        }
        catch
        {
            if (activeStream is not null)
            {
                await activeStream.DisposeAsync().ConfigureAwait(false);
            }

            tcp.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<LdapHealthResult> CheckHealthAsync(CancellationToken ct)
    {
        LdapSecurityMode mode = _options.GetSecurityMode();
        string endpoint = $"{_options.Host.Trim()}:{_options.Port}";
        var sw = Stopwatch.StartNew();
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(TimeSpan.FromSeconds(_options.GetEffectiveTimeoutSeconds()));

        try
        {
            await using ILdapConnection conn = await ConnectAsync(linkedCts.Token).ConfigureAwait(false);

            bool bindSucceeded = true;
            if (!string.IsNullOrWhiteSpace(_options.BindDn))
            {
                LdapBindResult bindRes = await conn.BindAsync(_options.BindDn.Trim(), _options.BindPassword ?? string.Empty, linkedCts.Token)
                    .ConfigureAwait(false);
                bindSucceeded = bindRes.IsSuccess;
                if (!bindSucceeded)
                {
                    sw.Stop();
                    return new LdapHealthResult(
                        Reachable: false,
                        SecurityMode: mode.ToString(),
                        Endpoint: endpoint,
                        BindSucceeded: false,
                        BaseDnChecked: false,
                        LatencyMs: sw.ElapsedMilliseconds,
                        Message: $"LDAP サービスアカウント Bind に失敗しました。resultCode: {bindRes.ResultCode}");
                }
            }

            string targetDn = string.IsNullOrWhiteSpace(_options.BaseDn) ? string.Empty : _options.BaseDn.Trim();
            LdapSearchResult searchRes = await conn.SearchAsync(
                targetDn,
                LdapSearchScope.Base,
                "(objectClass=*)",
                ["objectClass"],
                sizeLimit: 1,
                linkedCts.Token).ConfigureAwait(false);
            bool baseDnChecked = searchRes.ResultCode == 0;
            sw.Stop();

            if (!baseDnChecked)
            {
                return new LdapHealthResult(
                    Reachable: false,
                    SecurityMode: mode.ToString(),
                    Endpoint: endpoint,
                    BindSucceeded: bindSucceeded,
                    BaseDnChecked: false,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: $"LDAP 接続は確立しましたが Base DN 検索に失敗しました。resultCode: {searchRes.ResultCode}");
            }

            return new LdapHealthResult(
                Reachable: true,
                SecurityMode: mode.ToString(),
                Endpoint: endpoint,
                BindSucceeded: bindSucceeded,
                BaseDnChecked: true,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"LDAP サーバーへの接続を確認しました。モード: {mode} / {sw.ElapsedMilliseconds} ms");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            return new LdapHealthResult(
                Reachable: false,
                SecurityMode: mode.ToString(),
                Endpoint: endpoint,
                BindSucceeded: false,
                BaseDnChecked: false,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: "LDAP サーバー接続確認がタイムアウトしました。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            return new LdapHealthResult(
                Reachable: false,
                SecurityMode: mode.ToString(),
                Endpoint: endpoint,
                BindSucceeded: false,
                BaseDnChecked: false,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"LDAP サーバーへ接続できませんでした: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// [UpgradeToTlsAsync] 既存 TCP ストリームを <see cref="SslStream"/> で TLS へ昇格します。
    /// </summary>
    private async Task<SslStream> UpgradeToTlsAsync(Stream innerStream, CancellationToken ct)
    {
        var ssl = new SslStream(innerStream, leaveInnerStreamOpen: false, ValidateServerCertificate);
        try
        {
            await ssl.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = _options.Host.Trim(),
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                },
                ct).ConfigureAwait(false);
            return ssl;
        }
        catch
        {
            await ssl.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// [ValidateServerCertificate] <see cref="LdapOptions.AllowUntrustedCertificate"/> に基づきサーバー証明書を検証します。
    /// </summary>
    private bool ValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        if (_options.AllowUntrustedCertificate)
        {
            return true;
        }

        return sslPolicyErrors == SslPolicyErrors.None;
    }

    /// <summary>
    /// [LdapConnection] 確立済み TCP/TLS ストリーム上で LDAP v3 BER 要求・応答を交換する接続クラスです。
    /// </summary>
    private sealed class LdapConnection(TcpClient tcpClient, Stream stream, int timeoutSeconds, int initialMessageId) : ILdapConnection
    {
        private int _messageId = initialMessageId;
        private int _unbound;
        private bool _disposed;

        /// <inheritdoc />
        public async Task<LdapBindResult> BindAsync(string dn, string password, CancellationToken ct)
        {
            int msgId = Interlocked.Increment(ref _messageId);
            byte[] reqBytes = LdapBerCodec.EncodeBindRequest(msgId, dn, password);
            await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);

            LdapDecodedMessage decoded = await ReadMatchingResponseAsync(msgId, ct).ConfigureAwait(false);
            if (decoded.OperationTag != LdapBerCodec.BindResponseTag)
            {
                throw new InvalidDataException($"BindResponse が期待されましたが予期しないタグ({decoded.OperationTag})を受信しました。");
            }

            return new LdapBindResult(decoded.ResultCode, decoded.DiagnosticMessage);
        }

        /// <inheritdoc />
        public async Task<LdapSearchResult> SearchAsync(
            string baseDn,
            LdapSearchScope scope,
            string filter,
            IReadOnlyList<string> attributes,
            int sizeLimit,
            CancellationToken ct)
        {
            LdapFilterNode filterNode = LdapFilterParser.Parse(filter);
            int effectiveLimit = sizeLimit <= 0
                ? LdapBerCodec.MaxSearchEntries
                : Math.Min(sizeLimit, LdapBerCodec.MaxSearchEntries);

            int msgId = Interlocked.Increment(ref _messageId);
            byte[] reqBytes = LdapBerCodec.EncodeSearchRequest(
                msgId,
                baseDn,
                scope,
                filterNode,
                attributes,
                effectiveLimit,
                timeoutSeconds);

            await stream.WriteAsync(reqBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);

            var entries = new List<LdapEntry>();
            while (true)
            {
                byte[] raw = await LdapBerCodec.ReadMessageAsync(stream, ct).ConfigureAwait(false);
                LdapDecodedMessage decoded = LdapBerCodec.DecodeMessage(raw);
                if (decoded.MessageId != msgId)
                {
                    continue;
                }

                if (decoded.OperationTag == LdapBerCodec.SearchResultEntryTag && decoded.Entry is not null)
                {
                    if (entries.Count < effectiveLimit)
                    {
                        entries.Add(decoded.Entry);
                    }

                    continue;
                }

                if (decoded.OperationTag == LdapBerCodec.SearchResultReferenceTag)
                {
                    continue;
                }

                if (decoded.OperationTag == LdapBerCodec.SearchResultDoneTag)
                {
                    return new LdapSearchResult(decoded.ResultCode, entries, decoded.DiagnosticMessage);
                }

                throw new InvalidDataException($"Search 応答で予期しないタグ({decoded.OperationTag})を受信しました。");
            }
        }

        /// <inheritdoc />
        public async Task UnbindAsync(CancellationToken ct = default)
        {
            if (_disposed || Interlocked.Exchange(ref _unbound, 1) == 1)
            {
                return;
            }

            try
            {
                int msgId = Interlocked.Increment(ref _messageId);
                byte[] unbindBytes = LdapBerCodec.EncodeUnbindRequest(msgId);
                await stream.WriteAsync(unbindBytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort unbind on disconnect
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                using var unbindCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                await UnbindAsync(unbindCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Ignore best-effort unbind failures
            }

            _disposed = true;
            await stream.DisposeAsync().ConfigureAwait(false);
            tcpClient.Dispose();
        }

        /// <summary>
        /// [ReadMatchingResponseAsync] 指定メッセージ ID に対応する応答メッセージを受信します。
        /// </summary>
        private async Task<LdapDecodedMessage> ReadMatchingResponseAsync(int expectedMessageId, CancellationToken ct)
        {
            while (true)
            {
                byte[] raw = await LdapBerCodec.ReadMessageAsync(stream, ct).ConfigureAwait(false);
                LdapDecodedMessage decoded = LdapBerCodec.DecodeMessage(raw);
                if (decoded.MessageId == expectedMessageId)
                {
                    return decoded;
                }
            }
        }
    }
}

