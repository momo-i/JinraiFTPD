// ============================================================================
// ファイル名 : NotificationTransports.cs
// 機能概要   : Webhook HTTP 送信および SMTP(STARTTLS / SSL/TLS / 平文)メール送信トランスポート実装
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using JinraiFTPD.Core.Notifications;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [INotificationWebhookTransport] 整形済み Webhook JSON ペイロードを指定 URL へ HTTP POST する抽象トランスポートです。
/// </summary>
public interface INotificationWebhookTransport
{
    /// <summary>
    /// [PostJsonAsync] JSON ペイロードを指定 URL へ非同期送信し、成否と日本語結果を返します。
    /// </summary>
    /// <param name="url">送信先 Webhook URL。</param>
    /// <param name="jsonBody">送信する UTF-8 JSON 文字列。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果を表す <see cref="NotificationDispatchResult"/>。</returns>
    Task<NotificationDispatchResult> PostJsonAsync(string url, string jsonBody, CancellationToken ct = default);
}

/// <summary>
/// [SmtpEmailMessage] SMTP トランスポートへ渡す送信メッセージおよび接続パラメータを表します。
/// </summary>
/// <param name="Host">SMTP サーバーホスト名または IP アドレス。</param>
/// <param name="Port">SMTP ポート番号。</param>
/// <param name="SecurityMode">暗号化方式(<c>StartTls</c> / <c>SslTls</c> / <c>None</c>)。</param>
/// <param name="Username">SMTP 認証ユーザー名(任意)。</param>
/// <param name="Password">SMTP 認証パスワード(任意・ログ非出力)。</param>
/// <param name="FromAddress">送信元メールアドレス。</param>
/// <param name="ToAddresses">送信先メールアドレス一覧。</param>
/// <param name="Subject">メール件名。</param>
/// <param name="BodyText">メール本文(UTF-8 プレーンテキスト)。</param>
public sealed record SmtpEmailMessage(
    string Host,
    int Port,
    string SecurityMode,
    string? Username,
    string? Password,
    string FromAddress,
    IReadOnlyList<string> ToAddresses,
    string Subject,
    string BodyText);

/// <summary>
/// [INotificationEmailTransport] SMTP 経由でメールを送信する抽象トランスポートです。
/// </summary>
public interface INotificationEmailTransport
{
    /// <summary>
    /// [SendAsync] 指定されたメールメッセージを SMTP サーバーへ送信し、成否と日本語結果を返します。
    /// </summary>
    /// <param name="message">メールおよび接続設定。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果を表す <see cref="NotificationDispatchResult"/>。</returns>
    Task<NotificationDispatchResult> SendAsync(SmtpEmailMessage message, CancellationToken ct = default);
}

/// <summary>
/// [HttpNotificationWebhookTransport] <see cref="HttpClient"/> を用いて Discord / Slack / 汎用 JSON Webhook を送信します。
/// </summary>
/// <remarks>
/// 注意点：Webhook URL には機密トークンが含まれ得るため、エラー詳細やログにはホスト部のみを含めフルパスやクエリを出力しません。
/// </remarks>
public sealed class HttpNotificationWebhookTransport : INotificationWebhookTransport
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(10),
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    private readonly HttpClient _httpClient;

    /// <summary>
    /// [HttpNotificationWebhookTransport] 共有 <see cref="HttpClient"/> を用いてインスタンスを初期化します。
    /// </summary>
    public HttpNotificationWebhookTransport()
    {
        _httpClient = SharedHttpClient;
    }

    /// <summary>
    /// [HttpNotificationWebhookTransport] テストまたはカスタム構成向けに任意の <see cref="HttpClient"/> を注入して初期化します。
    /// </summary>
    /// <param name="httpClient">使用する <see cref="HttpClient"/>。</param>
    public HttpNotificationWebhookTransport(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>
    /// [PostJsonAsync] Webhook URL へ JSON を POST 送信し、HTTP ステータスおよび例外に応じた日本語結果を返します。
    /// </summary>
    /// <param name="url">送信先 Webhook URL。</param>
    /// <param name="jsonBody">送信 JSON ペイロード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信成否と日本語メッセージ。</returns>
    public async Task<NotificationDispatchResult> PostJsonAsync(string url, string jsonBody, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new NotificationDispatchResult(false, "Webhook URL は http:// または https:// で始まる有効な URL を指定してください。");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(DefaultTimeout);

        try
        {
            using var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await _httpClient.PostAsync(uri, content, timeoutCts.Token);
            if (response.IsSuccessStatusCode)
            {
                return new NotificationDispatchResult(true, $"Webhook 通知を送信しました(HTTP {(int)response.StatusCode})");
            }

            string errSnippet = string.Empty;
            try
            {
                string body = await response.Content.ReadAsStringAsync(timeoutCts.Token);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    string trimmed = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
                    errSnippet = trimmed.Length > 120 ? trimmed[..120] + "..." : trimmed;
                }
            }
            catch
            {
                // Ignore response read failure
            }

            string detail = string.IsNullOrEmpty(errSnippet)
                ? $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
                : $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {errSnippet}";
            return new NotificationDispatchResult(false, $"Webhook 送信に失敗しました({detail})");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new NotificationDispatchResult(false, $"Webhook 接続がタイムアウトしました({uri.Host})");
        }
        catch (HttpRequestException ex)
        {
            return new NotificationDispatchResult(false, $"Webhook サーバー({uri.Host})への接続に失敗しました: {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new NotificationDispatchResult(false, $"Webhook 送信中にエラーが発生しました({uri.Host}): {ex.Message}");
        }
    }
}

/// <summary>
/// [SmtpNotificationEmailTransport] .NET 標準の <see cref="TcpClient"/> と <see cref="SslStream"/> を用いて STARTTLS / SSL/TLS / 平文 SMTP 送信を実行します。
/// </summary>
/// <remarks>
/// 注意点：認証パスワードを例外メッセージや診断文字列へ絶対に含めません。
/// </remarks>
public sealed class SmtpNotificationEmailTransport : INotificationEmailTransport
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// [SendAsync] SMTP サーバーへ接続し、暗号化・認証・RCPT TO・DATA 送信を実行します。
    /// </summary>
    /// <param name="message">メール本文および接続情報。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果を表す <see cref="NotificationDispatchResult"/>。</returns>
    public async Task<NotificationDispatchResult> SendAsync(SmtpEmailMessage message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message.Host))
        {
            return new NotificationDispatchResult(false, "SMTP サーバーのホスト名または IP アドレスを入力してください。");
        }

        if (message.Port is < 1 or > 65_535)
        {
            return new NotificationDispatchResult(false, "SMTP ポート番号は 1〜65535 の範囲で指定してください。");
        }

        if (!NotificationPayloadFormatter.IsValidEmailAddress(message.FromAddress))
        {
            return new NotificationDispatchResult(false, "送信元メールアドレス(From)の形式が正しくありません。");
        }

        if (message.ToAddresses.Count == 0 || message.ToAddresses.Any(a => !NotificationPayloadFormatter.IsValidEmailAddress(a)))
        {
            return new NotificationDispatchResult(false, "有効な送信先メールアドレス(To)を 1 件以上指定してください。");
        }

        string host = message.Host.Trim();
        string security = NotificationSmtpSecurityModes.Normalize(message.SecurityMode);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(OperationTimeout);
        CancellationToken opCt = timeoutCts.Token;

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, message.Port, opCt);

            Stream stream = tcp.GetStream();
            SslStream? sslStream = null;

            try
            {
                if (security == NotificationSmtpSecurityModes.SslTls)
                {
                    sslStream = new SslStream(stream, leaveInnerStreamOpen: false);
                    await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = host,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    }, opCt);
                    stream = sslStream;
                }

                var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
                var writer = new StreamWriter(stream, Encoding.ASCII, bufferSize: 4096, leaveOpen: true)
                {
                    NewLine = "\r\n",
                    AutoFlush = true,
                };

                // 220 Server greeting
                (int greetCode, string greetText) = await ReadSmtpResponseAsync(reader, opCt);
                if (greetCode != 220)
                {
                    return new NotificationDispatchResult(false, $"SMTP サーバー({host}:{message.Port})からの初期応答が不正です({greetCode} {greetText})");
                }

                // EHLO
                string ehloHost = ResolveLocalEhloHost();
                (int ehloCode, string ehloText) = await SendCommandAsync(writer, reader, $"EHLO {ehloHost}", opCt);
                if (ehloCode != 250)
                {
                    return new NotificationDispatchResult(false, $"SMTP EHLO コマンドが拒否されました({ehloCode} {ehloText})");
                }

                if (security == NotificationSmtpSecurityModes.StartTls)
                {
                    (int startTlsCode, string startTlsText) = await SendCommandAsync(writer, reader, "STARTTLS", opCt);
                    if (startTlsCode != 220)
                    {
                        return new NotificationDispatchResult(false, $"SMTP サーバーが STARTTLS に対応していないか拒否しました({startTlsCode} {startTlsText})");
                    }

                    sslStream = new SslStream(stream, leaveInnerStreamOpen: false);
                    await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = host,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    }, opCt);
                    stream = sslStream;
                    reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
                    writer = new StreamWriter(stream, Encoding.ASCII, bufferSize: 4096, leaveOpen: true)
                    {
                        NewLine = "\r\n",
                        AutoFlush = true,
                    };

                    (ehloCode, ehloText) = await SendCommandAsync(writer, reader, $"EHLO {ehloHost}", opCt);
                    if (ehloCode != 250)
                    {
                        return new NotificationDispatchResult(false, $"STARTTLS 昇格後の EHLO に失敗しました({ehloCode} {ehloText})");
                    }
                }

                if (!string.IsNullOrWhiteSpace(message.Username))
                {
                    NotificationDispatchResult? authErr = await AuthenticateAsync(
                        writer,
                        reader,
                        ehloText,
                        message.Username.Trim(),
                        message.Password ?? string.Empty,
                        opCt);
                    if (authErr is not null)
                    {
                        return authErr;
                    }
                }

                (int mailCode, string mailText) = await SendCommandAsync(writer, reader, $"MAIL FROM:<{message.FromAddress.Trim()}>", opCt);
                if (mailCode != 250)
                {
                    return new NotificationDispatchResult(false, $"送信元アドレス(MAIL FROM)が SMTP サーバーに拒否されました({mailCode} {mailText})");
                }

                foreach (string recipient in message.ToAddresses)
                {
                    (int rcptCode, string rcptText) = await SendCommandAsync(writer, reader, $"RCPT TO:<{recipient.Trim()}>", opCt);
                    if (rcptCode is not (250 or 251))
                    {
                        return new NotificationDispatchResult(false, $"送信先アドレス({recipient})が SMTP サーバーに拒否されました({rcptCode} {rcptText})");
                    }
                }

                (int dataCode, string dataText) = await SendCommandAsync(writer, reader, "DATA", opCt);
                if (dataCode != 354)
                {
                    return new NotificationDispatchResult(false, $"メール本文送信(DATA)を開始できませんでした({dataCode} {dataText})");
                }

                string rawMime = BuildRfc5322MimePayload(message);
                await writer.WriteAsync(rawMime.AsMemory(), opCt);
                await writer.FlushAsync(opCt);

                (int sentCode, string sentText) = await ReadSmtpResponseAsync(reader, opCt);
                if (sentCode != 250)
                {
                    return new NotificationDispatchResult(false, $"メールの受け付けに失敗しました({sentCode} {sentText})");
                }

                try
                {
                    await SendCommandAsync(writer, reader, "QUIT", opCt);
                }
                catch
                {
                    // Ignore best-effort QUIT errors after 250 OK
                }

                return new NotificationDispatchResult(true, $"テストメールを送信しました({string.Join(", ", message.ToAddresses)})");
            }
            finally
            {
                if (sslStream is not null)
                {
                    await sslStream.DisposeAsync();
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new NotificationDispatchResult(false, $"SMTP サーバー({host}:{message.Port})への接続または送信がタイムアウトしました。");
        }
        catch (AuthenticationException ex)
        {
            return new NotificationDispatchResult(false, $"SMTP サーバーとの TLS 証明書検証またはハンドシェイクに失敗しました: {ex.Message}");
        }
        catch (SocketException ex)
        {
            return new NotificationDispatchResult(false, $"SMTP サーバー({host}:{message.Port})へ接続できませんでした({ex.SocketErrorCode}): {ex.Message}");
        }
        catch (IOException ex)
        {
            return new NotificationDispatchResult(false, $"SMTP 通信エラーが発生しました({host}:{message.Port}): {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new NotificationDispatchResult(false, $"メール送信中に予期しないエラーが発生しました: {ex.Message}");
        }
    }

    private static async Task<NotificationDispatchResult?> AuthenticateAsync(
        StreamWriter writer,
        StreamReader reader,
        string ehloCapabilities,
        string username,
        string password,
        CancellationToken ct)
    {
        bool supportsPlain = ehloCapabilities.Contains("PLAIN", StringComparison.OrdinalIgnoreCase);
        bool supportsLogin = ehloCapabilities.Contains("LOGIN", StringComparison.OrdinalIgnoreCase);

        if (supportsPlain || !supportsLogin)
        {
            byte[] plainBytes = Encoding.UTF8.GetBytes($"\0{username}\0{password}");
            string encoded = Convert.ToBase64String(plainBytes);
            (int code, string text) = await SendCommandAsync(writer, reader, $"AUTH PLAIN {encoded}", ct);
            if (code == 235)
            {
                return null;
            }

            if (!supportsLogin)
            {
                return new NotificationDispatchResult(false, FormatAuthError(code, text));
            }
        }

        (int step1Code, string step1Text) = await SendCommandAsync(writer, reader, "AUTH LOGIN", ct);
        if (step1Code != 334)
        {
            return new NotificationDispatchResult(false, FormatAuthError(step1Code, step1Text));
        }

        string userB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(username));
        (int step2Code, string step2Text) = await SendCommandAsync(writer, reader, userB64, ct);
        if (step2Code != 334)
        {
            return new NotificationDispatchResult(false, FormatAuthError(step2Code, step2Text));
        }

        string passB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(password));
        (int finalCode, string finalText) = await SendCommandAsync(writer, reader, passB64, ct);
        return finalCode == 235
            ? null
            : new NotificationDispatchResult(false, FormatAuthError(finalCode, finalText));
    }

    private static string FormatAuthError(int code, string text) =>
        code == 535
            ? $"SMTP 認証に失敗しました(ユーザー名またはパスワードを確認してください: {code} {text})"
            : $"SMTP 認証に失敗しました({code} {text})";

    private static async Task<(int Code, string Text)> SendCommandAsync(
        StreamWriter writer,
        StreamReader reader,
        string command,
        CancellationToken ct)
    {
        await writer.WriteLineAsync(command.AsMemory(), ct);
        await writer.FlushAsync(ct);
        return await ReadSmtpResponseAsync(reader, ct);
    }

    private static async Task<(int Code, string Text)> ReadSmtpResponseAsync(StreamReader reader, CancellationToken ct)
    {
        var sb = new StringBuilder();
        int finalCode = 0;

        while (true)
        {
            string? line = await reader.ReadLineAsync(ct);
            if (line is null)
            {
                throw new IOException("SMTP サーバーが応答の途中で接続を閉じました。");
            }

            if (line.Length >= 3 && int.TryParse(line[..3], out int parsedCode))
            {
                finalCode = parsedCode;
                string rest = line.Length > 4 ? line[4..] : string.Empty;
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(rest);

                if (line.Length == 3 || line[3] == ' ')
                {
                    return (finalCode, sb.ToString());
                }
            }
            else
            {
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(line);
                if (finalCode > 0)
                {
                    return (finalCode, sb.ToString());
                }
            }
        }
    }

    private static string BuildRfc5322MimePayload(SmtpEmailMessage message)
    {
        string encodedSubject = $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(message.Subject))}?=";
        string encodedBody = Convert.ToBase64String(Encoding.UTF8.GetBytes(message.BodyText), Base64FormattingOptions.InsertLineBreaks);
        string toHeader = string.Join(", ", message.ToAddresses.Select(a => a.Trim()));
        string dateHeader = DateTimeOffset.UtcNow.ToString("r");
        string messageId = $"<{Guid.NewGuid():N}@jinraiftpd.local>";

        var sb = new StringBuilder();
        sb.Append("From: ").Append(message.FromAddress.Trim()).Append("\r\n");
        sb.Append("To: ").Append(toHeader).Append("\r\n");
        sb.Append("Subject: ").Append(encodedSubject).Append("\r\n");
        sb.Append("Date: ").Append(dateHeader).Append("\r\n");
        sb.Append("Message-ID: ").Append(messageId).Append("\r\n");
        sb.Append("MIME-Version: 1.0\r\n");
        sb.Append("Content-Type: text/plain; charset=utf-8\r\n");
        sb.Append("Content-Transfer-Encoding: base64\r\n");
        sb.Append("\r\n");
        sb.Append(encodedBody).Append("\r\n");
        sb.Append(".\r\n");
        return sb.ToString();
    }

    private static string ResolveLocalEhloHost()
    {
        try
        {
            string host = Dns.GetHostName();
            if (!string.IsNullOrWhiteSpace(host) && host.All(c => c is >= '!' and <= '~'))
            {
                return host;
            }
        }
        catch
        {
            // Fall back to localhost literal
        }

        return "localhost";
    }
}

