// ============================================================================
// ファイル名 : WindowsWebAuthnService.cs
// 機能概要   : Windows ネイティブ webauthn.dll P/Invoke を用いた Windows Hello / FIDO2 パスキー呼び出しサービス
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Text;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// [WindowsWebAuthnResult] Windows ネイティブ WebAuthn 操作の実行結果と W3C JSON ペイロードを表します。
/// </summary>
public sealed record WindowsWebAuthnResult(
    bool Success,
    JsonElement? Payload,
    string? ErrorMessage);

/// <summary>
/// [WindowsWebAuthnService] Windows 10/11 の webauthn.dll を直接呼び出し、パスキー登録・認証を実行するサービスです。
/// </summary>
public static class WindowsWebAuthnService
{
    private const uint WebAuthNClientDataCurrentVersion = 1;
    private const uint WebAuthNRpEntityCurrentVersion = 1;
    private const uint WebAuthNUserEntityCurrentVersion = 1;
    private const uint WebAuthNCoseCredParamCurrentVersion = 1;
    private const uint WebAuthNCredentialCurrentVersion = 1;
    private const uint WebAuthNMakeCredentialOptionsVersion1 = 1;
    private const uint WebAuthNGetAssertionOptionsVersion1 = 1;

    private const uint AttachmentAny = 0;
    private const uint UserVerificationRequired = 1;
    private const uint UserVerificationPreferred = 2;
    private const uint UserVerificationDiscouraged = 3;
    private const uint AttestationPreferenceNone = 1;
    private const uint AttestationPreferenceIndirect = 2;
    private const uint AttestationPreferenceDirect = 3;

    private const string HashAlgorithmSha256 = "SHA-256";
    private const string CredentialTypePublicKey = "public-key";

    /// <summary>
    /// [IsSupported] 現在の OS が Windows であり、webauthn.dll API が利用可能かどうかを返します。
    /// </summary>
    public static bool IsSupported
    {
        get
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                return NativeMethods.WebAuthNGetApiVersionNumber() >= 1;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// [TryResolveOrigin] 接続先ベース URL から WebAuthn Origin 文字列を取得し、IP アドレス直接指定かどうかを検証します。
    /// </summary>
    /// <param name="baseUrl">接続先サーバーのベース URL。</param>
    /// <param name="origin">解決された Origin（例: <c>https://localhost:8443</c>）。</param>
    /// <param name="isIpHost">ホスト名が IPv4/IPv6 アドレス直接指定である場合は true。</param>
    /// <returns>HTTPS URL として解釈できた場合は true。</returns>
    /// <remarks>
    /// 注意点：WebAuthn 仕様上 IP アドレスは RP ID として使用できないため、isIpHost が true の場合はパスキー操作を抑止してください。
    /// </remarks>
    public static bool TryResolveOrigin(string? baseUrl, out string origin, out bool isIpHost)
    {
        origin = string.Empty;
        isIpHost = false;

        if (string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string host = uri.IdnHost.Trim('[', ']');
        isIpHost = IPAddress.TryParse(host, out _);
        origin = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        return true;
    }

    /// <summary>
    /// [MakeCredentialAsync] サーバーが発行した CreationOptions を用いて Windows Security（Windows Hello / セキュリティキー）でパスキーを新規作成します。
    /// </summary>
    /// <param name="hwnd">認証ダイアログのオーナーウィンドウハンドル。</param>
    /// <param name="creationOptionsJson">API が返した W3C <c>PublicKeyCredentialCreationOptions</c> JSON。</param>
    /// <param name="origin">接続先の完全修飾 HTTPS Origin。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成結果と <c>/auth/passkeys/register/verify</c> へ送信可能な JSON。</returns>
    /// <remarks>
    /// 注意点：ブロッキング P/Invoke 呼び出しはバックグラウンドスレッドで実行します。
    /// </remarks>
    public static Task<WindowsWebAuthnResult> MakeCredentialAsync(
        IntPtr hwnd,
        JsonElement creationOptionsJson,
        string origin,
        CancellationToken ct = default)
    {
        if (!IsSupported)
        {
            return Task.FromResult(new WindowsWebAuthnResult(
                false,
                null,
                "現在の環境では Windows WebAuthn API を利用できません。"));
        }

        string rawJson = creationOptionsJson.GetRawText();
        return Task.Run(() => MakeCredentialCore(hwnd, rawJson, origin), ct);
    }

    /// <summary>
    /// [GetAssertionAsync] サーバーが発行した RequestOptions を用いて Windows Security でパスキー署名を検証実行します。
    /// </summary>
    /// <param name="hwnd">認証ダイアログのオーナーウィンドウハンドル。</param>
    /// <param name="assertionOptionsJson">API が返した W3C <c>PublicKeyCredentialRequestOptions</c> JSON。</param>
    /// <param name="origin">接続先の完全修飾 HTTPS Origin。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>認証結果と <c>/auth/passkeys/login/verify</c> へ送信可能な JSON。</returns>
    /// <remarks>
    /// 注意点：ブロッキング P/Invoke 呼び出しはバックグラウンドスレッドで実行します。
    /// </remarks>
    public static Task<WindowsWebAuthnResult> GetAssertionAsync(
        IntPtr hwnd,
        JsonElement assertionOptionsJson,
        string origin,
        CancellationToken ct = default)
    {
        if (!IsSupported)
        {
            return Task.FromResult(new WindowsWebAuthnResult(
                false,
                null,
                "現在の環境では Windows WebAuthn API を利用できません。"));
        }

        string rawJson = assertionOptionsJson.GetRawText();
        return Task.Run(() => GetAssertionCore(hwnd, rawJson, origin), ct);
    }

    /// <summary>
    /// [MakeCredentialCore] P/Invoke で <c>WebAuthNAuthenticatorMakeCredential</c> を呼び出して W3C Attestation 応答を構築します。
    /// </summary>
    private static WindowsWebAuthnResult MakeCredentialCore(IntPtr hwnd, string rawOptionsJson, string origin)
    {
        var allocatedPtrs = new List<IntPtr>();
        IntPtr attestationPtr = IntPtr.Zero;

        try
        {
            using var doc = JsonDocument.Parse(rawOptionsJson);
            JsonElement root = doc.RootElement;

            string challengeB64 = root.GetProperty("challenge").GetString() ?? string.Empty;
            byte[] clientDataBytes = BuildClientDataJsonBytes("webauthn.create", challengeB64, origin);

            JsonElement rpEl = root.GetProperty("rp");
            string rpId = rpEl.TryGetProperty("id", out JsonElement rpIdEl) && !string.IsNullOrWhiteSpace(rpIdEl.GetString())
                ? rpIdEl.GetString()!
                : new Uri(origin).IdnHost;
            string rpName = rpEl.TryGetProperty("name", out JsonElement rpNameEl) && !string.IsNullOrWhiteSpace(rpNameEl.GetString())
                ? rpNameEl.GetString()!
                : "JinraiFTPD";

            JsonElement userEl = root.GetProperty("user");
            byte[] userIdBytes = Base64Url.DecodeFromChars(userEl.GetProperty("id").GetString() ?? string.Empty);
            string userName = userEl.TryGetProperty("name", out JsonElement userNameEl)
                ? userNameEl.GetString() ?? "admin"
                : "admin";
            string userDisplayName = userEl.TryGetProperty("displayName", out JsonElement dispEl)
                ? dispEl.GetString() ?? userName
                : userName;

            var algs = new List<int>();
            if (root.TryGetProperty("pubKeyCredParams", out JsonElement paramsEl) && paramsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in paramsEl.EnumerateArray())
                {
                    if (item.TryGetProperty("alg", out JsonElement algEl) && algEl.TryGetInt32(out int alg))
                    {
                        algs.Add(alg);
                    }
                }
            }

            if (algs.Count == 0)
            {
                algs.Add(-7);   // ES256
                algs.Add(-257); // RS256
            }

            WEBAUTHN_CREDENTIALS excludeCredentials = BuildCredentialList(
                root.TryGetProperty("excludeCredentials", out JsonElement exclEl) ? exclEl : default,
                allocatedPtrs);

            uint timeoutMs = root.TryGetProperty("timeout", out JsonElement timeoutEl) && timeoutEl.TryGetUInt32(out uint t)
                ? t
                : 60_000;

            uint uv = UserVerificationPreferred;
            int requireResidentKey = 0;
            if (root.TryGetProperty("authenticatorSelection", out JsonElement selEl) && selEl.ValueKind == JsonValueKind.Object)
            {
                if (selEl.TryGetProperty("userVerification", out JsonElement uvEl))
                {
                    uv = MapUserVerification(uvEl.GetString());
                }

                if (selEl.TryGetProperty("residentKey", out JsonElement rkEl)
                    && string.Equals(rkEl.GetString(), "required", StringComparison.OrdinalIgnoreCase))
                {
                    requireResidentKey = 1;
                }
            }

            uint attestationPref = AttestationPreferenceNone;
            if (root.TryGetProperty("attestation", out JsonElement attEl))
            {
                attestationPref = attEl.GetString() switch
                {
                    "direct" => AttestationPreferenceDirect,
                    "indirect" => AttestationPreferenceIndirect,
                    _ => AttestationPreferenceNone,
                };
            }

            IntPtr clientDataPtr = AllocBytes(clientDataBytes, allocatedPtrs);
            IntPtr userIdPtr = AllocBytes(userIdBytes, allocatedPtrs);

            int paramStructSize = Marshal.SizeOf<WEBAUTHN_COSE_CREDENTIAL_PARAMETER>();
            IntPtr coseParamsPtr = Marshal.AllocHGlobal(paramStructSize * algs.Count);
            allocatedPtrs.Add(coseParamsPtr);
            for (int i = 0; i < algs.Count; i++)
            {
                var p = new WEBAUTHN_COSE_CREDENTIAL_PARAMETER
                {
                    dwVersion = WebAuthNCoseCredParamCurrentVersion,
                    pwszCredentialType = CredentialTypePublicKey,
                    lAlg = algs[i],
                };
                Marshal.StructureToPtr(p, IntPtr.Add(coseParamsPtr, i * paramStructSize), false);
            }

            var rpInfo = new WEBAUTHN_RP_ENTITY_INFORMATION
            {
                dwVersion = WebAuthNRpEntityCurrentVersion,
                pwszId = rpId,
                pwszName = rpName,
                pwszIcon = null,
            };

            var userInfo = new WEBAUTHN_USER_ENTITY_INFORMATION
            {
                dwVersion = WebAuthNUserEntityCurrentVersion,
                cbId = (uint)userIdBytes.Length,
                pbId = userIdPtr,
                pwszName = userName,
                pwszIcon = null,
                pwszDisplayName = userDisplayName,
            };

            var pubKeyCredParams = new WEBAUTHN_COSE_CREDENTIAL_PARAMETERS
            {
                cCredentialParameters = (uint)algs.Count,
                pCredentialParameters = coseParamsPtr,
            };

            var clientData = new WEBAUTHN_CLIENT_DATA
            {
                dwVersion = WebAuthNClientDataCurrentVersion,
                cbClientDataJSON = (uint)clientDataBytes.Length,
                pbClientDataJSON = clientDataPtr,
                pwszHashAlgId = HashAlgorithmSha256,
            };

            var options = new WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS
            {
                dwVersion = WebAuthNMakeCredentialOptionsVersion1,
                dwTimeoutMilliseconds = timeoutMs,
                CredentialList = excludeCredentials,
                Extensions = default,
                dwAuthenticatorAttachment = AttachmentAny,
                bRequireResidentKey = requireResidentKey,
                dwUserVerificationRequirement = uv,
                dwAttestationConveyancePreference = attestationPref,
                dwFlags = 0,
            };

            int hr = NativeMethods.WebAuthNAuthenticatorMakeCredential(
                hwnd,
                ref rpInfo,
                ref userInfo,
                ref pubKeyCredParams,
                ref clientData,
                ref options,
                out attestationPtr);

            if (hr != 0 || attestationPtr == IntPtr.Zero)
            {
                return new WindowsWebAuthnResult(false, null, FormatWin32Error("パスキー登録", hr));
            }

            WEBAUTHN_CREDENTIAL_ATTESTATION att = Marshal.PtrToStructure<WEBAUTHN_CREDENTIAL_ATTESTATION>(attestationPtr);
            byte[] credId = ReadBytes(att.pbCredentialId, checked((int)att.cbCredentialId));
            byte[] attestationObject = ReadBytes(att.pbAttestationObject, checked((int)att.cbAttestationObject));
            string credIdB64 = Base64Url.EncodeToString(credId);

            JsonElement payload = JsonSerializer.SerializeToElement(new
            {
                id = credIdB64,
                rawId = credIdB64,
                type = CredentialTypePublicKey,
                response = new
                {
                    attestationObject = Base64Url.EncodeToString(attestationObject),
                    clientDataJSON = Base64Url.EncodeToString(clientDataBytes),
                },
            });

            return new WindowsWebAuthnResult(true, payload, null);
        }
        catch (Exception ex)
        {
            return new WindowsWebAuthnResult(false, null, $"パスキー登録呼び出しに失敗しました: {ex.Message}");
        }
        finally
        {
            if (attestationPtr != IntPtr.Zero)
            {
                NativeMethods.WebAuthNFreeCredentialAttestation(attestationPtr);
            }

            foreach (IntPtr ptr in allocatedPtrs)
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }

    /// <summary>
    /// [GetAssertionCore] P/Invoke で <c>WebAuthNAuthenticatorGetAssertion</c> を呼び出して W3C Assertion 応答を構築します。
    /// </summary>
    private static WindowsWebAuthnResult GetAssertionCore(IntPtr hwnd, string rawOptionsJson, string origin)
    {
        var allocatedPtrs = new List<IntPtr>();
        IntPtr assertionPtr = IntPtr.Zero;

        try
        {
            using var doc = JsonDocument.Parse(rawOptionsJson);
            JsonElement root = doc.RootElement;

            string challengeB64 = root.GetProperty("challenge").GetString() ?? string.Empty;
            string rpId = root.TryGetProperty("rpId", out JsonElement rpIdEl) && !string.IsNullOrWhiteSpace(rpIdEl.GetString())
                ? rpIdEl.GetString()!
                : new Uri(origin).IdnHost;

            byte[] clientDataBytes = BuildClientDataJsonBytes("webauthn.get", challengeB64, origin);
            IntPtr clientDataPtr = AllocBytes(clientDataBytes, allocatedPtrs);

            WEBAUTHN_CREDENTIALS allowCredentials = BuildCredentialList(
                root.TryGetProperty("allowCredentials", out JsonElement allowEl) ? allowEl : default,
                allocatedPtrs);

            uint timeoutMs = root.TryGetProperty("timeout", out JsonElement timeoutEl) && timeoutEl.TryGetUInt32(out uint t)
                ? t
                : 60_000;

            uint uv = root.TryGetProperty("userVerification", out JsonElement uvEl)
                ? MapUserVerification(uvEl.GetString())
                : UserVerificationPreferred;

            var clientData = new WEBAUTHN_CLIENT_DATA
            {
                dwVersion = WebAuthNClientDataCurrentVersion,
                cbClientDataJSON = (uint)clientDataBytes.Length,
                pbClientDataJSON = clientDataPtr,
                pwszHashAlgId = HashAlgorithmSha256,
            };

            var options = new WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS
            {
                dwVersion = WebAuthNGetAssertionOptionsVersion1,
                dwTimeoutMilliseconds = timeoutMs,
                CredentialList = allowCredentials,
                Extensions = default,
                dwAuthenticatorAttachment = AttachmentAny,
                dwUserVerificationRequirement = uv,
                dwFlags = 0,
            };

            int hr = NativeMethods.WebAuthNAuthenticatorGetAssertion(
                hwnd,
                rpId,
                ref clientData,
                ref options,
                out assertionPtr);

            if (hr != 0 || assertionPtr == IntPtr.Zero)
            {
                return new WindowsWebAuthnResult(false, null, FormatWin32Error("パスキー認証", hr));
            }

            WEBAUTHN_ASSERTION assertion = Marshal.PtrToStructure<WEBAUTHN_ASSERTION>(assertionPtr);
            byte[] credId = ReadBytes(assertion.Credential.pbId, checked((int)assertion.Credential.cbId));
            byte[] authData = ReadBytes(assertion.pbAuthenticatorData, checked((int)assertion.cbAuthenticatorData));
            byte[] signature = ReadBytes(assertion.pbSignature, checked((int)assertion.cbSignature));
            byte[] userId = assertion.cbUserId > 0 && assertion.pbUserId != IntPtr.Zero
                ? ReadBytes(assertion.pbUserId, checked((int)assertion.cbUserId))
                : [];

            string credIdB64 = Base64Url.EncodeToString(credId);
            JsonElement payload = JsonSerializer.SerializeToElement(new
            {
                id = credIdB64,
                rawId = credIdB64,
                type = CredentialTypePublicKey,
                response = new
                {
                    authenticatorData = Base64Url.EncodeToString(authData),
                    clientDataJSON = Base64Url.EncodeToString(clientDataBytes),
                    signature = Base64Url.EncodeToString(signature),
                    userHandle = userId.Length > 0 ? Base64Url.EncodeToString(userId) : null,
                },
            });

            return new WindowsWebAuthnResult(true, payload, null);
        }
        catch (Exception ex)
        {
            return new WindowsWebAuthnResult(false, null, $"パスキー認証呼び出しに失敗しました: {ex.Message}");
        }
        finally
        {
            if (assertionPtr != IntPtr.Zero)
            {
                NativeMethods.WebAuthNFreeAssertion(assertionPtr);
            }

            foreach (IntPtr ptr in allocatedPtrs)
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }

    private static byte[] BuildClientDataJsonBytes(string type, string challengeBase64Url, string origin)
    {
        string json = JsonSerializer.Serialize(new
        {
            type,
            challenge = challengeBase64Url,
            origin,
            crossOrigin = false,
        });
        return Encoding.UTF8.GetBytes(json);
    }

    private static WEBAUTHN_CREDENTIALS BuildCredentialList(JsonElement arrayElement, List<IntPtr> allocatedPtrs)
    {
        if (arrayElement.ValueKind != JsonValueKind.Array)
        {
            return default;
        }

        var descriptors = new List<WEBAUTHN_CREDENTIAL>();
        foreach (JsonElement item in arrayElement.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out JsonElement idEl))
            {
                continue;
            }

            string? idB64 = idEl.GetString();
            if (string.IsNullOrWhiteSpace(idB64))
            {
                continue;
            }

            byte[] idBytes = Base64Url.DecodeFromChars(idB64);
            IntPtr idPtr = AllocBytes(idBytes, allocatedPtrs);
            descriptors.Add(new WEBAUTHN_CREDENTIAL
            {
                dwVersion = WebAuthNCredentialCurrentVersion,
                cbId = (uint)idBytes.Length,
                pbId = idPtr,
                pwszCredentialType = CredentialTypePublicKey,
            });
        }

        if (descriptors.Count == 0)
        {
            return default;
        }

        int structSize = Marshal.SizeOf<WEBAUTHN_CREDENTIAL>();
        IntPtr arrayPtr = Marshal.AllocHGlobal(structSize * descriptors.Count);
        allocatedPtrs.Add(arrayPtr);
        for (int i = 0; i < descriptors.Count; i++)
        {
            Marshal.StructureToPtr(descriptors[i], IntPtr.Add(arrayPtr, i * structSize), false);
        }

        return new WEBAUTHN_CREDENTIALS
        {
            cCredentials = (uint)descriptors.Count,
            pCredentials = arrayPtr,
        };
    }

    private static IntPtr AllocBytes(byte[] bytes, List<IntPtr> allocatedPtrs)
    {
        if (bytes.Length == 0)
        {
            return IntPtr.Zero;
        }

        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        allocatedPtrs.Add(ptr);
        return ptr;
    }

    private static byte[] ReadBytes(IntPtr ptr, int length)
    {
        if (ptr == IntPtr.Zero || length <= 0)
        {
            return [];
        }

        byte[] buffer = new byte[length];
        Marshal.Copy(ptr, buffer, 0, length);
        return buffer;
    }

    private static uint MapUserVerification(string? value) => value?.ToLowerInvariant() switch
    {
        "required" => UserVerificationRequired,
        "discouraged" => UserVerificationDiscouraged,
        _ => UserVerificationPreferred,
    };

    private static string FormatWin32Error(string actionName, int hresult)
    {
        if (unchecked((uint)hresult) is 0x800704C7 or 0x80090036)
        {
            return $"{actionName}がユーザーによりキャンセルされました。";
        }

        Exception? ex = Marshal.GetExceptionForHR(hresult);
        return ex is not null
            ? $"{actionName}に失敗しました (0x{hresult:X8}): {ex.Message}"
            : $"{actionName}に失敗しました。エラーコードは HRESULT: 0x{hresult:X8} です。";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WEBAUTHN_CLIENT_DATA
    {
        public uint dwVersion;
        public uint cbClientDataJSON;
        public IntPtr pbClientDataJSON;
        public string pwszHashAlgId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WEBAUTHN_CREDENTIAL
    {
        public uint dwVersion;
        public uint cbId;
        public IntPtr pbId;
        public string pwszCredentialType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_CREDENTIALS
    {
        public uint cCredentials;
        public IntPtr pCredentials;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_EXTENSIONS
    {
        public uint cExtensions;
        public IntPtr pExtensions;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WEBAUTHN_RP_ENTITY_INFORMATION
    {
        public uint dwVersion;
        public string pwszId;
        public string pwszName;
        public string? pwszIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WEBAUTHN_USER_ENTITY_INFORMATION
    {
        public uint dwVersion;
        public uint cbId;
        public IntPtr pbId;
        public string pwszName;
        public string? pwszIcon;
        public string pwszDisplayName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WEBAUTHN_COSE_CREDENTIAL_PARAMETER
    {
        public uint dwVersion;
        public string pwszCredentialType;
        public int lAlg;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_COSE_CREDENTIAL_PARAMETERS
    {
        public uint cCredentialParameters;
        public IntPtr pCredentialParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS
    {
        public uint dwVersion;
        public uint dwTimeoutMilliseconds;
        public WEBAUTHN_CREDENTIALS CredentialList;
        public WEBAUTHN_EXTENSIONS Extensions;
        public uint dwAuthenticatorAttachment;
        public int bRequireResidentKey;
        public uint dwUserVerificationRequirement;
        public uint dwAttestationConveyancePreference;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_CREDENTIAL_ATTESTATION
    {
        public uint dwVersion;
        public IntPtr pwszFormatType;
        public uint cbAuthenticatorData;
        public IntPtr pbAuthenticatorData;
        public uint cbAttestation;
        public IntPtr pbAttestation;
        public uint dwAttestationDecodeType;
        public IntPtr pvAttestationDecode;
        public uint cbAttestationObject;
        public IntPtr pbAttestationObject;
        public uint cbCredentialId;
        public IntPtr pbCredentialId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS
    {
        public uint dwVersion;
        public uint dwTimeoutMilliseconds;
        public WEBAUTHN_CREDENTIALS CredentialList;
        public WEBAUTHN_EXTENSIONS Extensions;
        public uint dwAuthenticatorAttachment;
        public uint dwUserVerificationRequirement;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_ASSERTION
    {
        public uint dwVersion;
        public uint cbAuthenticatorData;
        public IntPtr pbAuthenticatorData;
        public uint cbSignature;
        public IntPtr pbSignature;
        public WEBAUTHN_CREDENTIAL Credential;
        public uint cbUserId;
        public IntPtr pbUserId;
    }

    private static class NativeMethods
    {
        [DllImport("webauthn.dll", ExactSpelling = true)]
        public static extern uint WebAuthNGetApiVersionNumber();

        [DllImport("webauthn.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        public static extern int WebAuthNAuthenticatorMakeCredential(
            IntPtr hWnd,
            ref WEBAUTHN_RP_ENTITY_INFORMATION pRpInformation,
            ref WEBAUTHN_USER_ENTITY_INFORMATION pUserInformation,
            ref WEBAUTHN_COSE_CREDENTIAL_PARAMETERS pPubKeyCredParams,
            ref WEBAUTHN_CLIENT_DATA pWebAuthNClientData,
            ref WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS pWebAuthNMakeCredentialOptions,
            out IntPtr ppWebAuthNCredentialAttestation);

        [DllImport("webauthn.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        public static extern int WebAuthNAuthenticatorGetAssertion(
            IntPtr hWnd,
            [MarshalAs(UnmanagedType.LPWStr)] string pwszRpId,
            ref WEBAUTHN_CLIENT_DATA pWebAuthNClientData,
            ref WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS pWebAuthNGetAssertionOptions,
            out IntPtr ppWebAuthNAssertion);

        [DllImport("webauthn.dll", ExactSpelling = true)]
        public static extern void WebAuthNFreeCredentialAttestation(IntPtr pWebAuthNCredentialAttestation);

        [DllImport("webauthn.dll", ExactSpelling = true)]
        public static extern void WebAuthNFreeAssertion(IntPtr pWebAuthNAssertion);
    }
}

