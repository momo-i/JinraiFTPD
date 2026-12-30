// ============================================================================
// ファイル名 : SshPublicKeyHelper.cs
// 機能概要   : OpenSSH 公開鍵（authorized_keys 形式および SSH wire blob）の厳格パース・検証・SHA256 フィンガープリント算出ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-30
// ============================================================================

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [ParsedSshPublicKey] 検証済みの OpenSSH 公開鍵情報および正規化表現を保持するレコードです。
/// </summary>
/// <param name="Algorithm">OpenSSH アルゴリズム識別子（<c>ssh-ed25519</c> / <c>ecdsa-sha2-nistp256</c> 等）。</param>
/// <param name="KeyBlob">SSH wire format 公開鍵バイト列の正規化コピー。</param>
/// <param name="KeyBlobBase64"><paramref name="KeyBlob"/> の標準 Base64 表現。</param>
/// <param name="FingerprintSha256">OpenSSH 標準の <c>SHA256:&lt;base64-no-padding&gt;</c> フィンガープリント。</param>
/// <param name="KeyBits">鍵長ビット数（Ed25519=256、NIST P-256/384/521、RSA=モジュラスの厳密ビット長）。</param>
/// <param name="Comment">任意のコメント文字列（未指定時は <see langword="null"/>）。</param>
/// <param name="NormalizedOpenSsh">正規化された OpenSSH 1 行形式文字列。</param>
public sealed record ParsedSshPublicKey(
    string Algorithm,
    byte[] KeyBlob,
    string KeyBlobBase64,
    string FingerprintSha256,
    int KeyBits,
    string? Comment,
    string NormalizedOpenSsh);

/// <summary>
/// [SshPublicKeyHelper] 外部依存ゼロの純粋 C# による OpenSSH 公開鍵パーサーおよびフィンガープリント算出ユーティリティです。
/// </summary>
public static class SshPublicKeyHelper
{
    /// <summary>OpenSSH 1 行形式の最大許容文字数。</summary>
    public const int MaxOpenSshLineLength = 8_192;

    /// <summary>RSA 公開鍵の最小許容ビット長（セキュリティ不変条件）。</summary>
    public const int MinRsaKeyBits = 2_048;

    /// <summary>RSA 公開鍵の最大許容ビット長。</summary>
    public const int MaxRsaKeyBits = 8_192;

    /// <summary>許可された OpenSSH 公開鍵アルゴリズム一覧。</summary>
    public static readonly IReadOnlySet<string> SupportedAlgorithms = new HashSet<string>(StringComparer.Ordinal)
    {
        "ssh-ed25519",
        "ecdsa-sha2-nistp256",
        "ecdsa-sha2-nistp384",
        "ecdsa-sha2-nistp521",
        "ssh-rsa",
    };

    /// <summary>
    /// [TryParse] OpenSSH <c>authorized_keys</c> 1 行形式（<c>&lt;key-type&gt; &lt;base64-blob&gt; [comment]</c>）を厳格に解析・検証します。
    /// </summary>
    /// <param name="openSshLine">入力された 1 行形式の公開鍵文字列。</param>
    /// <param name="result">成功時の検証済み公開鍵情報。</param>
    /// <param name="error">失敗時の日本語エラーメッセージ。</param>
    /// <returns>パースと検証がすべて成功した場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：制御文字・複数行・<c>command="..."</c> 等の前置オプション・<c>ssh-dss</c> 等の非推奨アルゴリズム・2048 bit 未満の RSA 鍵を拒否します。
    /// </remarks>
    public static bool TryParse(string? openSshLine, out ParsedSshPublicKey? result, out string? error)
    {
        result = null;
        error = null;

        if (string.IsNullOrEmpty(openSshLine))
        {
            error = "SSH 公開鍵を入力してください。";
            return false;
        }

        if (openSshLine.Length > MaxOpenSshLineLength)
        {
            error = $"SSH 公開鍵は {MaxOpenSshLineLength} 文字以内で入力してください。";
            return false;
        }

        foreach (char c in openSshLine)
        {
            if (char.IsControl(c))
            {
                error = "SSH 公開鍵に改行やタブなどの制御文字は含められません。";
                return false;
            }
        }

        string trimmed = openSshLine.Trim(' ');
        if (trimmed.Length == 0)
        {
            error = "SSH 公開鍵を入力してください。";
            return false;
        }

        int firstSpace = trimmed.IndexOf(' ');
        if (firstSpace <= 0)
        {
            error = "SSH 公開鍵は「<アルゴリズム> <Base64データ> [コメント]」の形式で入力してください。";
            return false;
        }

        string keyType = trimmed[..firstSpace];
        if (!SupportedAlgorithms.Contains(keyType))
        {
            error = string.Equals(keyType, "ssh-dss", StringComparison.Ordinal)
                ? "非推奨アルゴリズム 'ssh-dss' はセキュリティ上の理由で使用できません。"
                : $"未対応の SSH 公開鍵アルゴリズムまたは不正な前置オプションです: {keyType}";
            return false;
        }

        string rest = trimmed[(firstSpace + 1)..].TrimStart(' ');
        if (rest.Length == 0)
        {
            error = "SSH 公開鍵の Base64 データが不足しています。";
            return false;
        }

        int secondSpace = rest.IndexOf(' ');
        string base64Blob;
        string? comment = null;
        if (secondSpace < 0)
        {
            base64Blob = rest;
        }
        else
        {
            base64Blob = rest[..secondSpace];
            string rawComment = rest[(secondSpace + 1)..].Trim(' ');
            if (rawComment.Length > 0)
            {
                comment = rawComment;
            }
        }

        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(base64Blob);
        }
        catch (FormatException)
        {
            error = "SSH 公開鍵の Base64 データが不正です。";
            return false;
        }

        if (blob.Length == 0)
        {
            error = "SSH 公開鍵の Base64 データが空です。";
            return false;
        }

        return TryParseBlob(blob, out result, out error, expectedAlgorithm: keyType, comment: comment);
    }

    /// <summary>
    /// [TryParseBlob] SSH wire format 公開鍵バイト列を厳格に解析・検証し、フィンガープリントと正規化表現を生成します。
    /// </summary>
    /// <param name="blob">SSH wire format 公開鍵バイト列。</param>
    /// <param name="result">成功時の検証済み公開鍵情報。</param>
    /// <param name="error">失敗時の日本語エラーメッセージ。</param>
    /// <param name="expectedAlgorithm">外側のアルゴリズム文字列と一致させる場合の期待値（任意）。</param>
    /// <param name="comment">正規化行に付与する任意のコメント文字列。</param>
    /// <returns>検証に成功した場合は <see langword="true"/>。</returns>
    public static bool TryParseBlob(
        ReadOnlySpan<byte> blob,
        out ParsedSshPublicKey? result,
        out string? error,
        string? expectedAlgorithm = null,
        string? comment = null)
    {
        result = null;
        error = null;

        if (blob.IsEmpty || blob.Length > MaxOpenSshLineLength)
        {
            error = "SSH 公開鍵データの長さが不正です。";
            return false;
        }

        int offset = 0;
        if (!TryReadWireString(blob, ref offset, out ReadOnlySpan<byte> algBytes))
        {
            error = "SSH 公開鍵ヘッダ (アルゴリズム名) の構造が不正です。";
            return false;
        }

        if (!IsPrintableAscii(algBytes))
        {
            error = "SSH 公開鍵アルゴリズム名に不正なバイトが含まれています。";
            return false;
        }

        string wireAlgorithm = Encoding.ASCII.GetString(algBytes);
        if (!SupportedAlgorithms.Contains(wireAlgorithm))
        {
            error = string.Equals(wireAlgorithm, "ssh-dss", StringComparison.Ordinal)
                ? "非推奨アルゴリズム 'ssh-dss' はセキュリティ上の理由で使用できません。"
                : $"未対応の SSH 公開鍵アルゴリズムです: {wireAlgorithm}";
            return false;
        }

        if (!string.IsNullOrEmpty(expectedAlgorithm)
            && !string.Equals(expectedAlgorithm, wireAlgorithm, StringComparison.Ordinal))
        {
            error = $"公開鍵のアルゴリズム表記 '{expectedAlgorithm}' と内部データ '{wireAlgorithm}' が一致しません。";
            return false;
        }

        int keyBits;
        switch (wireAlgorithm)
        {
            case "ssh-ed25519":
                if (!TryValidateEd25519(blob, ref offset, out keyBits, out error))
                {
                    return false;
                }
                break;

            case "ecdsa-sha2-nistp256":
            case "ecdsa-sha2-nistp384":
            case "ecdsa-sha2-nistp521":
                if (!TryValidateEcdsa(wireAlgorithm, blob, ref offset, out keyBits, out error))
                {
                    return false;
                }
                break;

            case "ssh-rsa":
                if (!TryValidateRsa(blob, ref offset, out keyBits, out error))
                {
                    return false;
                }
                break;

            default:
                error = $"未対応の SSH 公開鍵アルゴリズムです: {wireAlgorithm}";
                return false;
        }

        if (offset != blob.Length)
        {
            error = "SSH 公開鍵データの末尾に余分なバイトが含まれています。";
            return false;
        }

        byte[] normalizedBlob = blob.ToArray();
        string base64 = Convert.ToBase64String(normalizedBlob);
        string fingerprint = ComputeFingerprintSha256(normalizedBlob);
        string? cleanComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(' ');
        string normalizedLine = cleanComment is null
            ? $"{wireAlgorithm} {base64}"
            : $"{wireAlgorithm} {base64} {cleanComment}";

        result = new ParsedSshPublicKey(
            Algorithm: wireAlgorithm,
            KeyBlob: normalizedBlob,
            KeyBlobBase64: base64,
            FingerprintSha256: fingerprint,
            KeyBits: keyBits,
            Comment: cleanComment,
            NormalizedOpenSsh: normalizedLine);
        return true;
    }

    /// <summary>
    /// [FormatEd25519PublicKey] 生の Ed25519 公開鍵 32 バイト列を RFC 8709 OpenSSH wire format および 1 行形式へ変換します。
    /// </summary>
    /// <param name="publicKey32Bytes">32 バイトの Ed25519 公開鍵バイト列。</param>
    /// <param name="comment">公開鍵末尾へ付与する任意のコメント文字列。</param>
    /// <returns>生成・検証済みの <see cref="ParsedSshPublicKey"/>。</returns>
    /// <exception cref="ArgumentException">公開鍵長が 32 バイトでない場合。</exception>
    public static ParsedSshPublicKey FormatEd25519PublicKey(ReadOnlySpan<byte> publicKey32Bytes, string? comment = null)
    {
        if (publicKey32Bytes.Length != 32)
        {
            throw new ArgumentException($"Ed25519 公開鍵は 32 バイトである必要があります。実際は {publicKey32Bytes.Length} バイトです。", nameof(publicKey32Bytes));
        }

        const string algorithm = "ssh-ed25519";
        byte[] algBytes = Encoding.ASCII.GetBytes(algorithm);
        byte[] blob = new byte[(4 + algBytes.Length) + (4 + publicKey32Bytes.Length)];

        int offset = 0;
        WriteWireString(blob, ref offset, algBytes);
        WriteWireString(blob, ref offset, publicKey32Bytes);

        string line = string.IsNullOrWhiteSpace(comment)
            ? $"{algorithm} {Convert.ToBase64String(blob)}"
            : $"{algorithm} {Convert.ToBase64String(blob)} {comment.Trim()}";

        if (!TryParse(line, out ParsedSshPublicKey? parsed, out string? error) || parsed is null)
        {
            throw new InvalidOperationException(error ?? "生成した Ed25519 SSH 公開鍵の検証に失敗しました。");
        }

        return parsed;
    }

    /// <summary>
    /// [FormatEcdsaPublicKey] <see cref="ECDsa"/> 鍵ペアの公開鍵を OpenSSH wire format および 1 行形式へ変換します。
    /// </summary>
    /// <param name="ecdsa">NIST P-256 / P-384 / P-521 の <see cref="ECDsa"/> インスタンス。</param>
    /// <param name="comment">公開鍵末尾へ付与する任意のコメント文字列。</param>
    /// <returns>生成・検証済みの <see cref="ParsedSshPublicKey"/>。</returns>
    /// <exception cref="NotSupportedException">NIST P-256 / P-384 / P-521 以外の曲線が渡された場合。</exception>
    public static ParsedSshPublicKey FormatEcdsaPublicKey(ECDsa ecdsa, string? comment = null)
    {
        ArgumentNullException.ThrowIfNull(ecdsa);

        ECParameters parameters = ecdsa.ExportParameters(includePrivateParameters: false);
        (string algorithm, string curveName, int coordLength) = parameters.Curve.Oid.Value switch
        {
            "1.2.840.10045.3.1.7" => ("ecdsa-sha2-nistp256", "nistp256", 32),
            "1.3.132.0.34" => ("ecdsa-sha2-nistp384", "nistp384", 48),
            "1.3.132.0.35" => ("ecdsa-sha2-nistp521", "nistp521", 66),
            _ => throw new NotSupportedException($"未対応の ECDSA 曲線です: {parameters.Curve.Oid.FriendlyName ?? parameters.Curve.Oid.Value}"),
        };

        byte[] point = new byte[1 + (coordLength * 2)];
        point[0] = 0x04;
        CopyLeftPadded(parameters.Q.X, point.AsSpan(1, coordLength));
        CopyLeftPadded(parameters.Q.Y, point.AsSpan(1 + coordLength, coordLength));

        byte[] algBytes = Encoding.ASCII.GetBytes(algorithm);
        byte[] curveBytes = Encoding.ASCII.GetBytes(curveName);
        byte[] blob = new byte[(4 + algBytes.Length) + (4 + curveBytes.Length) + (4 + point.Length)];

        int offset = 0;
        WriteWireString(blob, ref offset, algBytes);
        WriteWireString(blob, ref offset, curveBytes);
        WriteWireString(blob, ref offset, point);

        if (!TryParseBlob(blob, out ParsedSshPublicKey? parsed, out string? error, expectedAlgorithm: algorithm, comment: comment) || parsed is null)
        {
            throw new CryptographicException($"ECDSA 公開鍵のエンコードに失敗しました: {error}");
        }

        return parsed;
    }

    /// <summary>
    /// [ComputeFingerprintSha256] SSH 公開鍵 blob から OpenSSH 標準の <c>SHA256:&lt;base64-no-padding&gt;</c> フィンガープリントを算出します。
    /// </summary>
    /// <param name="keyBlob">SSH wire format の公開鍵バイト列。</param>
    /// <returns><c>SHA256:</c> プレフィックス付き・パディング除去済み Base64 文字列。</returns>
    public static string ComputeFingerprintSha256(ReadOnlySpan<byte> keyBlob)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(keyBlob, hash);
        return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
    }

    /// <summary>
    /// [TryValidateEd25519] <c>ssh-ed25519</c> 公開鍵本体が厳密に 32 バイトであることを検証します。
    /// </summary>
    private static bool TryValidateEd25519(ReadOnlySpan<byte> blob, ref int offset, out int keyBits, out string? error)
    {
        keyBits = 0;
        error = null;

        if (!TryReadWireString(blob, ref offset, out ReadOnlySpan<byte> keyBytes))
        {
            error = "Ed25519 公開鍵データの構造が不正です。";
            return false;
        }

        if (keyBytes.Length != 32)
        {
            error = $"Ed25519 公開鍵長は 32 バイトである必要があります。実際は {keyBytes.Length} バイトです。";
            return false;
        }

        keyBits = 256;
        return true;
    }

    /// <summary>
    /// [TryValidateEcdsa] ECDSA 公開鍵の曲線名一致・非圧縮点長・曲線上の有効な点であることを検証します。
    /// </summary>
    private static bool TryValidateEcdsa(string algorithm, ReadOnlySpan<byte> blob, ref int offset, out int keyBits, out string? error)
    {
        keyBits = 0;
        error = null;

        (string expectedCurve, int coordLen, ECCurve curve, int bits) = algorithm switch
        {
            "ecdsa-sha2-nistp256" => ("nistp256", 32, ECCurve.NamedCurves.nistP256, 256),
            "ecdsa-sha2-nistp384" => ("nistp384", 48, ECCurve.NamedCurves.nistP384, 384),
            "ecdsa-sha2-nistp521" => ("nistp521", 66, ECCurve.NamedCurves.nistP521, 521),
            _ => (string.Empty, 0, default, 0),
        };

        if (!TryReadWireString(blob, ref offset, out ReadOnlySpan<byte> curveBytes)
            || !IsPrintableAscii(curveBytes))
        {
            error = "ECDSA 曲線名の構造が不正です。";
            return false;
        }

        string wireCurve = Encoding.ASCII.GetString(curveBytes);
        if (!string.Equals(wireCurve, expectedCurve, StringComparison.Ordinal))
        {
            error = $"ECDSA 曲線名がアルゴリズム '{algorithm}' と一致しません: {wireCurve}";
            return false;
        }

        if (!TryReadWireString(blob, ref offset, out ReadOnlySpan<byte> pointBytes))
        {
            error = "ECDSA 公開鍵点の構造が不正です。";
            return false;
        }

        int expectedPointLen = 1 + (coordLen * 2);
        if (pointBytes.Length != expectedPointLen || pointBytes[0] != 0x04)
        {
            error = $"ECDSA 公開鍵点 ({expectedCurve}) は非圧縮形式 ({expectedPointLen} バイト) である必要があります。";
            return false;
        }

        var ecParams = new ECParameters
        {
            Curve = curve,
            Q = new ECPoint
            {
                X = pointBytes.Slice(1, coordLen).ToArray(),
                Y = pointBytes.Slice(1 + coordLen, coordLen).ToArray(),
            },
        };

        try
        {
            using var _ = ECDsa.Create(ecParams);
        }
        catch (CryptographicException)
        {
            error = $"ECDSA 公開鍵点が曲線 {expectedCurve} 上の有効な点ではありません。";
            return false;
        }

        keyBits = bits;
        return true;
    }

    /// <summary>
    /// [TryValidateRsa] RSA 公開鍵の指数・法（mpint）およびビット長（2048〜8192 bit）を検証します。
    /// </summary>
    private static bool TryValidateRsa(ReadOnlySpan<byte> blob, ref int offset, out int keyBits, out string? error)
    {
        keyBits = 0;
        error = null;

        if (!TryReadPositiveMpint(blob, ref offset, out ReadOnlySpan<byte> exponent))
        {
            error = "RSA 公開指数 (e) の構造が不正です。";
            return false;
        }

        if (!TryReadPositiveMpint(blob, ref offset, out ReadOnlySpan<byte> modulus))
        {
            error = "RSA モジュラス (n) の構造が不正です。";
            return false;
        }

        if (exponent.IsEmpty || (exponent[^1] & 1) == 0 || (exponent.Length == 1 && exponent[0] < 3))
        {
            error = "RSA 公開指数 (e) は 3 以上の奇数である必要があります。";
            return false;
        }

        int modBits = ComputePositiveBigEndianBitLength(modulus);
        if (modBits < MinRsaKeyBits)
        {
            error = $"RSA 鍵長は {MinRsaKeyBits} bit 以上である必要があります。実際は {modBits} bit です。";
            return false;
        }

        if (modBits > MaxRsaKeyBits)
        {
            error = $"RSA 鍵長は {MaxRsaKeyBits} bit 以下である必要があります。実際は {modBits} bit です。";
            return false;
        }

        keyBits = modBits;
        return true;
    }

    /// <summary>
    /// [TryReadWireString] ビッグエンディアン 4 バイト長プレフィックス付きバイト列を読み出します。
    /// </summary>
    private static bool TryReadWireString(ReadOnlySpan<byte> buffer, ref int offset, out ReadOnlySpan<byte> value)
    {
        value = default;
        if (offset > buffer.Length - 4)
        {
            return false;
        }

        uint len = BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(offset, 4));
        offset += 4;
        if (len > (uint)(buffer.Length - offset))
        {
            return false;
        }

        value = buffer.Slice(offset, (int)len);
        offset += (int)len;
        return true;
    }

    /// <summary>
    /// [TryReadPositiveMpint] RFC 4251 形式の正の最小表現 mpint を読み出し、先頭ゼロパディングを除いた大きさバイト列を返します。
    /// </summary>
    private static bool TryReadPositiveMpint(ReadOnlySpan<byte> buffer, ref int offset, out ReadOnlySpan<byte> magnitude)
    {
        magnitude = default;
        if (!TryReadWireString(buffer, ref offset, out ReadOnlySpan<byte> raw) || raw.IsEmpty)
        {
            return false;
        }

        // 負数（最上位ビットが 1）は拒否
        if ((raw[0] & 0x80) != 0)
        {
            return false;
        }

        // 不要な先頭ゼロバイトは RFC 4251 違反として拒否
        if (raw.Length >= 2 && raw[0] == 0x00 && (raw[1] & 0x80) == 0)
        {
            return false;
        }

        magnitude = raw[0] == 0x00 ? raw[1..] : raw;
        return !magnitude.IsEmpty;
    }

    /// <summary>
    /// [ComputePositiveBigEndianBitLength] 正のビッグエンディアン符号なしバイト列の厳密なビット長を算出します。
    /// </summary>
    private static int ComputePositiveBigEndianBitLength(ReadOnlySpan<byte> magnitude)
    {
        int i = 0;
        while (i < magnitude.Length && magnitude[i] == 0)
        {
            i++;
        }

        if (i >= magnitude.Length)
        {
            return 0;
        }

        int leadingBits = 8 - System.Numerics.BitOperations.LeadingZeroCount(magnitude[i]) + 24;
        return ((magnitude.Length - i - 1) * 8) + leadingBits;
    }

    /// <summary>
    /// [WriteWireString] バッファへビッグエンディアン 4 バイト長プレフィックス付きバイト列を書き込みます。
    /// </summary>
    private static void WriteWireString(Span<byte> destination, ref int offset, ReadOnlySpan<byte> value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(offset, 4), (uint)value.Length);
        offset += 4;
        value.CopyTo(destination.Slice(offset, value.Length));
        offset += value.Length;
    }

    /// <summary>
    /// [CopyLeftPadded] 座標バイト列を固定長領域へ右詰め・先頭ゼロ埋めでコピーします。
    /// </summary>
    private static void CopyLeftPadded(byte[]? source, Span<byte> destination)
    {
        destination.Clear();
        if (source is null || source.Length == 0)
        {
            return;
        }

        if (source.Length > destination.Length)
        {
            throw new CryptographicException("ECDSA 座標長が曲線仕様を超過しています。");
        }

        source.AsSpan().CopyTo(destination.Slice(destination.Length - source.Length, source.Length));
    }

    /// <summary>
    /// [IsPrintableAscii] バイト列が空でなく印字可能 ASCII 文字のみで構成されるかを判定します。
    /// </summary>
    private static bool IsPrintableAscii(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return false;
        }

        foreach (byte b in bytes)
        {
            if (b is < 0x21 or > 0x7E)
            {
                return false;
            }
        }

        return true;
    }
}
