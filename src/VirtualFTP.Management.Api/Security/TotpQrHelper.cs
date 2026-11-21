using QRCoder;

namespace VirtualFTP.Management.Api.Security;

public static class TotpQrHelper
{
    public static (string OtpauthUri, string QrCodeDataUrl) CreateOtpauthAndQr(string username, string totpSecretBase32)
    {
        string encodedIssuer = Uri.EscapeDataString("VirtualFTP");
        string encodedAccount = Uri.EscapeDataString(username);
        string otpauthUri = $"otpauth://totp/{encodedIssuer}:{encodedAccount}?secret={totpSecretBase32}&issuer={encodedIssuer}&algorithm=SHA1&digits=6&period=30";

        using var generator = new QRCodeGenerator();
        using QRCodeData qrData = generator.CreateQrCode(otpauthUri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(qrData);
        byte[] pngBytes = png.GetGraphic(8, drawQuietZones: true);
        string qrCodeDataUrl = $"data:image/png;base64,{Convert.ToBase64String(pngBytes)}";

        return (otpauthUri, qrCodeDataUrl);
    }
}

