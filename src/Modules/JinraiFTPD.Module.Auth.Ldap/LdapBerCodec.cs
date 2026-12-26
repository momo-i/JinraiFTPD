// ============================================================================
// ファイル名 : LdapBerCodec.cs
// 機能概要   : RFC 4511 LDAP v3 メッセージの BER フレーミング・エンコード・デコード処理
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Formats.Asn1;
using System.Text;

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapEntry] LDAP SearchResultEntry から取得した DN および属性値群を表すレコードです。
/// </summary>
/// <param name="Dn">エントリの識別名（DN）。</param>
/// <param name="RawAttributes">属性名（大文字・小文字非区別）をキーとする生バイト列リスト辞書。</param>
public sealed record LdapEntry(
    string Dn,
    IReadOnlyDictionary<string, IReadOnlyList<byte[]>> RawAttributes)
{
    /// <summary>
    /// [GetFirstString] 指定属性の先頭値を UTF-8 文字列として取得します。
    /// </summary>
    /// <param name="attributeName">取得対象の属性名。</param>
    /// <returns>存在する場合は文字列、未存在または空の場合は <see langword="null"/>。</returns>
    public string? GetFirstString(string attributeName)
    {
        if (string.IsNullOrWhiteSpace(attributeName)
            || !RawAttributes.TryGetValue(attributeName, out IReadOnlyList<byte[]>? vals)
            || vals.Count == 0)
        {
            return null;
        }

        string s = Encoding.UTF8.GetString(vals[0]);
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    /// <summary>
    /// [GetStrings] 指定属性の全値を UTF-8 文字列リストとして取得します。
    /// </summary>
    /// <param name="attributeName">取得対象の属性名。</param>
    /// <returns>値の読み取り専用リスト（未存在時は空配列）。</returns>
    public IReadOnlyList<string> GetStrings(string attributeName)
    {
        if (string.IsNullOrWhiteSpace(attributeName)
            || !RawAttributes.TryGetValue(attributeName, out IReadOnlyList<byte[]>? vals)
            || vals.Count == 0)
        {
            return [];
        }

        var list = new List<string>(vals.Count);
        foreach (byte[] raw in vals)
        {
            string s = Encoding.UTF8.GetString(raw);
            if (!string.IsNullOrWhiteSpace(s))
            {
                list.Add(s);
            }
        }

        return list;
    }

    /// <summary>
    /// [GetSubjectIdString] 外部不変識別子属性（<c>objectGUID</c> の 16 バイトバイナリや <c>entryUUID</c> 等）を安定文字列へ変換します。
    /// </summary>
    /// <param name="attributeName">属性名。</param>
    /// <returns>変換済み文字列（未存在時は <see langword="null"/>）。</returns>
    public string? GetSubjectIdString(string attributeName)
    {
        if (string.IsNullOrWhiteSpace(attributeName)
            || !RawAttributes.TryGetValue(attributeName, out IReadOnlyList<byte[]>? vals)
            || vals.Count == 0)
        {
            return null;
        }

        byte[] raw = vals[0];
        if (raw.Length == 0)
        {
            return null;
        }

        if (raw.Length == 16 && string.Equals(attributeName.Trim(), "objectGUID", StringComparison.OrdinalIgnoreCase))
        {
            return new Guid(raw).ToString("D");
        }

        bool isPrintableUtf8 = true;
        foreach (byte b in raw)
        {
            if (b < 0x20 || b == 0x7F)
            {
                isPrintableUtf8 = false;
                break;
            }
        }

        if (isPrintableUtf8)
        {
            string text = Encoding.UTF8.GetString(raw).Trim();
            if (text.Length > 0)
            {
                return text;
            }
        }

        return Convert.ToHexStringLower(raw);
    }
}

/// <summary>
/// [LdapDecodedMessage] BER デコード済み単一 LDAP v3 応答メッセージを表します。
/// </summary>
public sealed record LdapDecodedMessage(
    int MessageId,
    Asn1Tag OperationTag,
    int ResultCode = 0,
    string MatchedDn = "",
    string DiagnosticMessage = "",
    LdapEntry? Entry = null);

/// <summary>
/// [LdapBerCodec] RFC 4511 LDAP v3 メッセージの BER フレーミングおよびエンコード・デコードを提供する静的ヘルパーです。
/// </summary>
public static class LdapBerCodec
{
    /// <summary>単一 LDAP メッセージの最大許容バイト数（4 MiB）。</summary>
    public const int MaxMessageBytes = 4 * 1024 * 1024;

    /// <summary>1 回の検索で収集する最大エントリ数。</summary>
    public const int MaxSearchEntries = 1000;

    /// <summary>StartTLS 拡張操作 OID（RFC 4511 §4.14）。</summary>
    public const string StartTlsOid = "1.3.6.1.4.1.1466.20037";

    /// <summary>BindRequest タグ（APPLICATION 0, constructed）。</summary>
    public static readonly Asn1Tag BindRequestTag = new(TagClass.Application, 0, isConstructed: true);

    /// <summary>BindResponse タグ（APPLICATION 1, constructed）。</summary>
    public static readonly Asn1Tag BindResponseTag = new(TagClass.Application, 1, isConstructed: true);

    /// <summary>UnbindRequest タグ（APPLICATION 2, primitive）。</summary>
    public static readonly Asn1Tag UnbindRequestTag = new(TagClass.Application, 2, isConstructed: false);

    /// <summary>SearchRequest タグ（APPLICATION 3, constructed）。</summary>
    public static readonly Asn1Tag SearchRequestTag = new(TagClass.Application, 3, isConstructed: true);

    /// <summary>SearchResultEntry タグ（APPLICATION 4, constructed）。</summary>
    public static readonly Asn1Tag SearchResultEntryTag = new(TagClass.Application, 4, isConstructed: true);

    /// <summary>SearchResultDone タグ（APPLICATION 5, constructed）。</summary>
    public static readonly Asn1Tag SearchResultDoneTag = new(TagClass.Application, 5, isConstructed: true);

    /// <summary>SearchResultReference タグ（APPLICATION 19, constructed）。</summary>
    public static readonly Asn1Tag SearchResultReferenceTag = new(TagClass.Application, 19, isConstructed: true);

    /// <summary>ExtendedRequest タグ（APPLICATION 23, constructed）。</summary>
    public static readonly Asn1Tag ExtendedRequestTag = new(TagClass.Application, 23, isConstructed: true);

    /// <summary>ExtendedResponse タグ（APPLICATION 24, constructed）。</summary>
    public static readonly Asn1Tag ExtendedResponseTag = new(TagClass.Application, 24, isConstructed: true);

    /// <summary>
    /// [EncodeBindRequest] Simple Bind（LDAP v3）要求メッセージを BER エンコードします。
    /// </summary>
    /// <param name="messageId">メッセージ ID。</param>
    /// <param name="dn">バインド DN（または UPN）。</param>
    /// <param name="password">平文パスワード。</param>
    /// <returns>送信可能な BER バイト配列。</returns>
    public static byte[] EncodeBindRequest(int messageId, string dn, string password)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(messageId);
            using (writer.PushSequence(BindRequestTag))
            {
                writer.WriteInteger(3); // LDAP v3
                writer.WriteOctetString(Encoding.UTF8.GetBytes(dn ?? string.Empty));
                writer.WriteOctetString(
                    Encoding.UTF8.GetBytes(password ?? string.Empty),
                    new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: false));
            }
        }

        return writer.Encode();
    }

    /// <summary>
    /// [EncodeUnbindRequest] UnbindRequest（APPLICATION 2）要求メッセージを BER エンコードします。
    /// </summary>
    /// <param name="messageId">メッセージ ID。</param>
    /// <returns>送信可能な BER バイト配列。</returns>
    public static byte[] EncodeUnbindRequest(int messageId)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(messageId);
            writer.WriteNull(UnbindRequestTag);
        }

        return writer.Encode();
    }

    /// <summary>
    /// [EncodeStartTlsRequest] StartTLS 拡張要求（OID <c>1.3.6.1.4.1.1466.20037</c>）を BER エンコードします。
    /// </summary>
    /// <param name="messageId">メッセージ ID。</param>
    /// <returns>送信可能な BER バイト配列。</returns>
    public static byte[] EncodeStartTlsRequest(int messageId)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(messageId);
            using (writer.PushSequence(ExtendedRequestTag))
            {
                writer.WriteOctetString(
                    Encoding.ASCII.GetBytes(StartTlsOid),
                    new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: false));
            }
        }

        return writer.Encode();
    }

    /// <summary>
    /// [EncodeSearchRequest] SearchRequest（APPLICATION 3）メッセージを BER エンコードします。
    /// </summary>
    /// <param name="messageId">メッセージ ID。</param>
    /// <param name="baseDn">検索基準 DN。</param>
    /// <param name="scope">検索スコープ。</param>
    /// <param name="filter">解析済み BER フィルタノード。</param>
    /// <param name="attributes">取得属性名リスト。</param>
    /// <param name="sizeLimit">最大返却件数上限。</param>
    /// <param name="timeLimitSeconds">サーバー側時間制限秒数。</param>
    /// <returns>送信可能な BER バイト配列。</returns>
    public static byte[] EncodeSearchRequest(
        int messageId,
        string baseDn,
        LdapSearchScope scope,
        LdapFilterNode filter,
        IReadOnlyList<string> attributes,
        int sizeLimit,
        int timeLimitSeconds)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(messageId);
            using (writer.PushSequence(SearchRequestTag))
            {
                writer.WriteOctetString(Encoding.UTF8.GetBytes(baseDn ?? string.Empty));
                writer.WriteEnumeratedValue(scope);
                writer.WriteEnumeratedValue(DerefAliases.Never);
                writer.WriteInteger(Math.Max(0, sizeLimit));
                writer.WriteInteger(Math.Max(0, timeLimitSeconds));
                writer.WriteBoolean(false); // typesOnly
                filter.WriteBer(writer);
                using (writer.PushSequence())
                {
                    foreach (string attr in attributes)
                    {
                        if (!string.IsNullOrWhiteSpace(attr))
                        {
                            writer.WriteOctetString(Encoding.UTF8.GetBytes(attr.Trim()));
                        }
                    }
                }
            }
        }

        return writer.Encode();
    }

    /// <summary>
    /// [ReadMessageAsync] ストリームから BER タグ <c>0x30</c> と長さを解析して 1 LDAP メッセージを安全に読み取ります。
    /// </summary>
    /// <param name="stream">読み取り元ストリーム。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="maxMessageBytes">単一メッセージの最大許容バイト数。</param>
    /// <returns>ヘッダを含む完全な 1 BER メッセージバイト配列。</returns>
    /// <exception cref="InvalidDataException">タグ不正・不定長・サイズ上限超過時に送出されます。</exception>
    /// <exception cref="EndOfStreamException">ストリーム途中で EOF に達した場合に送出されます。</exception>
    public static async Task<byte[]> ReadMessageAsync(
        Stream stream,
        CancellationToken ct,
        int maxMessageBytes = MaxMessageBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] header = new byte[2];
        await ReadExactAsync(stream, header, ct).ConfigureAwait(false);
        if (header[0] != 0x30)
        {
            throw new InvalidDataException($"LDAP BER シーケンスタグ(0x30)が期待されましたが 0x{header[0]:X2} を受信しました。");
        }

        int lenField = header[1];
        int contentLength;
        byte[] lengthOctets;

        if ((lenField & 0x80) == 0)
        {
            contentLength = lenField;
            lengthOctets = [];
        }
        else
        {
            int numLenBytes = lenField & 0x7F;
            if (numLenBytes == 0)
            {
                throw new InvalidDataException("不定長 BER LDAP メッセージはサポートされていません。");
            }

            if (numLenBytes > 4)
            {
                throw new InvalidDataException($"LDAP BER 長さフィールドが長すぎます: {numLenBytes} bytes");
            }

            lengthOctets = new byte[numLenBytes];
            await ReadExactAsync(stream, lengthOctets, ct).ConfigureAwait(false);

            long parsed = 0;
            foreach (byte b in lengthOctets)
            {
                parsed = (parsed << 8) | b;
            }

            if (parsed < 0 || parsed > maxMessageBytes)
            {
                throw new InvalidDataException($"LDAP メッセージサイズ ({parsed} bytes) が上限 {maxMessageBytes} bytes を超えています。");
            }

            contentLength = (int)parsed;
        }

        int headerTotal = 2 + lengthOctets.Length;
        long totalLength = (long)headerTotal + contentLength;
        if (totalLength > maxMessageBytes)
        {
            throw new InvalidDataException($"LDAP メッセージ全体サイズ ({totalLength} bytes) が上限 {maxMessageBytes} bytes を超えています。");
        }

        byte[] message = new byte[(int)totalLength];
        message[0] = header[0];
        message[1] = header[1];
        if (lengthOctets.Length > 0)
        {
            lengthOctets.CopyTo(message, 2);
        }

        if (contentLength > 0)
        {
            await ReadExactAsync(stream, message.AsMemory(headerTotal, contentLength), ct).ConfigureAwait(false);
        }

        return message;
    }

    /// <summary>
    /// [DecodeMessage] 単一の BER エンコード済み LDAP 応答メッセージをデコードします。
    /// </summary>
    /// <param name="messageBytes">受信メッセージバイト列。</param>
    /// <returns>デコード済み <see cref="LdapDecodedMessage"/>。</returns>
    public static LdapDecodedMessage DecodeMessage(ReadOnlyMemory<byte> messageBytes)
    {
        var outer = new AsnReader(messageBytes, AsnEncodingRules.BER);
        AsnReader seq = outer.ReadSequence();
        int messageId = (int)seq.ReadInteger();
        Asn1Tag opTag = seq.PeekTag();

        if (opTag == BindResponseTag || opTag == SearchResultDoneTag || opTag == ExtendedResponseTag)
        {
            AsnReader res = seq.ReadSequence(opTag);
            int resultCode = ReadEnumeratedAsInt32(res);
            string matchedDn = Encoding.UTF8.GetString(res.ReadOctetString());
            string diag = Encoding.UTF8.GetString(res.ReadOctetString());
            return new LdapDecodedMessage(messageId, opTag, resultCode, matchedDn, diag);
        }

        if (opTag == SearchResultEntryTag)
        {
            AsnReader entryReader = seq.ReadSequence(SearchResultEntryTag);
            string dn = Encoding.UTF8.GetString(entryReader.ReadOctetString());
            AsnReader attrsSeq = entryReader.ReadSequence();
            var attrs = new Dictionary<string, IReadOnlyList<byte[]>>(StringComparer.OrdinalIgnoreCase);

            while (attrsSeq.HasData)
            {
                AsnReader attrSeq = attrsSeq.ReadSequence();
                string attrName = Encoding.UTF8.GetString(attrSeq.ReadOctetString());
                // BER セットは DER ソート順を保証しないため skipSortOrderValidation: true を指定する
                AsnReader valsSet = attrSeq.ReadSetOf(skipSortOrderValidation: true);
                var vals = new List<byte[]>();
                while (valsSet.HasData)
                {
                    vals.Add(valsSet.ReadOctetString());
                }

                attrs[attrName] = vals;
            }

            return new LdapDecodedMessage(messageId, opTag, Entry: new LdapEntry(dn, attrs));
        }

        // Skip unrecognized operations (e.g., SearchResultReference)
        _ = seq.ReadEncodedValue();
        return new LdapDecodedMessage(messageId, opTag);
    }

    /// <summary>
    /// [ReadEnumeratedAsInt32] ASN.1 ENUMERATED 値を符号付き 32 ビット整数として読み取ります。
    /// </summary>
    /// <param name="reader">読み取り位置を指す ASN.1 リーダー。</param>
    /// <returns>デコードされた整数値。</returns>
    public static int ReadEnumeratedAsInt32(AsnReader reader)
    {
        ReadOnlyMemory<byte> raw = reader.ReadEnumeratedBytes();
        ReadOnlySpan<byte> span = raw.Span;
        if (span.Length == 0)
        {
            return 0;
        }

        int value = (sbyte)span[0] < 0 ? -1 : 0;
        foreach (byte b in span)
        {
            value = (value << 8) | b;
        }

        return value;
    }

    /// <summary>
    /// [ReadExactAsync] 指定バッファ長が完全に埋まるまでストリームから非同期読み取りを行います。
    /// </summary>
    private static async Task ReadExactAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer[totalRead..], ct).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("LDAP サーバーとの接続が予期せず切断されました。");
            }

            totalRead += read;
        }
    }

    private enum DerefAliases
    {
        Never = 0,
    }
}

