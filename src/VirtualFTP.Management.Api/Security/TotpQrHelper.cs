// ============================================================================
// ファイル名 : TotpQrHelper.cs
// 機能概要   : TOTP 認証用の otpauth URI 生成および PNG QR コードデータ URL 生成ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-03
// ============================================================================

using QRCoder;

namespace VirtualFTP.Management.Api.Security;

/// <summary>
/// [TotpQrHelper] 認証アプリ登録用の otpauth URI および QR コード画像データ URL を生成する静的ヘルパークラスです。
/// </summary>
public static class TotpQrHelper
{
    /// <summary>
    /// [CreateOtpauthUri] ユーザー名と Base32 形式の TOTP シークレットから otpauth URI を生成します。
    /// </summary>
    /// <param name="username">認証アカウントとして埋め込むユーザー名。</param>
    /// <param name="totpSecretBase32">Base32 エンコードされた TOTP シークレット。</param>
    /// <returns>TOTP 認証アプリ登録用の <c>otpauth://totp/...</c> URI。</returns>
    /// <remarks>
    /// 注意点：発行者名には "JinraiFTPD"、アルゴリズム SHA1、桁数 6 桁、周期 30 秒の設定を使用します。
    /// </remarks>
    public static string CreateOtpauthUri(string username, string totpSecretBase32)
    {
        string encodedIssuer = Uri.EscapeDataString("JinraiFTPD");
        string encodedAccount = Uri.EscapeDataString(username);
        return $"otpauth://totp/{encodedIssuer}:{encodedAccount}?secret={totpSecretBase32}&issuer={encodedIssuer}&algorithm=SHA1&digits=6&period=30";
    }

    /// <summary>
    /// [CreateOtpauthAndQr] ユーザー名と Base32 形式の TOTP シークレットから otpauth URI と PNG 形式の Data URL（QR コード）を生成します。
    /// </summary>
    /// <param name="username">認証アカウントとして埋め込むユーザー名。</param>
    /// <param name="totpSecretBase32">Base32 エンコードされた TOTP シークレット。</param>
    /// <returns>otpauth URI と data:image/png;base64,... 形式の QR コード文字列のタプル。</returns>
    /// <remarks>
    /// 注意点：発行者名には "JinraiFTPD"、アルゴリズム SHA1、桁数 6 桁、周期 30 秒の設定を使用します。
    /// </remarks>
    public static (string OtpauthUri, string QrCodeDataUrl) CreateOtpauthAndQr(string username, string totpSecretBase32)
    {
        string otpauthUri = CreateOtpauthUri(username, totpSecretBase32);

        using var generator = new QRCodeGenerator();
        using QRCodeData qrData = generator.CreateQrCode(otpauthUri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(qrData);
        byte[] pngBytes = png.GetGraphic(8, drawQuietZones: true);
        string qrCodeDataUrl = $"data:image/png;base64,{Convert.ToBase64String(pngBytes)}";

        return (otpauthUri, qrCodeDataUrl);
    }
}

