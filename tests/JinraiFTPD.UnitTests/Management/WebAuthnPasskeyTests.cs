// ============================================================================
// ファイル名 : WebAuthnPasskeyTests.cs
// 機能概要   : WebAuthn / FIDO2 パスキー検証サービスおよび署名カウンタ異常検知の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [WebAuthnPasskeyTests] <see cref="WebAuthnPasskeyService"/> の RP ID / Origin 検証、登録・認証署名検証、およびクローン検知を検証する単体テストクラスです。
/// </summary>
public sealed class WebAuthnPasskeyTests
{
    /// <summary>
    /// [TryResolveRpAndOrigin_AcceptsLocalhostAndDomain_RejectsIpAndOriginMismatch] localhost やドメイン接続を許可し、IP アドレス直接指定・Origin 不一致・非セキュア HTTP を拒否することを検証します。
    /// </summary>
    [Fact]
    public void TryResolveRpAndOrigin_AcceptsLocalhostAndDomain_RejectsIpAndOriginMismatch()
    {
        var localhostCtx = new DefaultHttpContext();
        localhostCtx.Request.Scheme = "https";
        localhostCtx.Request.Host = new HostString("localhost", 8443);
        localhostCtx.Request.Headers["Origin"] = "https://localhost:8443";

        WebAuthnPasskeyService.TryResolveRpAndOrigin(localhostCtx.Request, out string rpId1, out string origin1, out string err1)
            .Should().BeTrue(err1);
        rpId1.Should().Be("localhost");
        origin1.Should().Be("https://localhost:8443");

        var domainCtx = new DefaultHttpContext();
        domainCtx.Request.Scheme = "https";
        domainCtx.Request.Host = new HostString("ftp.example.com");
        domainCtx.Request.Headers["Origin"] = "https://ftp.example.com";

        WebAuthnPasskeyService.TryResolveRpAndOrigin(domainCtx.Request, out string rpId2, out string origin2, out string err2)
            .Should().BeTrue(err2);
        rpId2.Should().Be("ftp.example.com");
        origin2.Should().Be("https://ftp.example.com");

        var ipv4Ctx = new DefaultHttpContext();
        ipv4Ctx.Request.Scheme = "https";
        ipv4Ctx.Request.Host = new HostString("127.0.0.1", 8443);
        WebAuthnPasskeyService.TryResolveRpAndOrigin(ipv4Ctx.Request, out _, out _, out string ipv4Err)
            .Should().BeFalse();
        ipv4Err.Should().Contain("localhost");

        var ipv6Ctx = new DefaultHttpContext();
        ipv6Ctx.Request.Scheme = "https";
        ipv6Ctx.Request.Host = new HostString("[::1]", 8443);
        WebAuthnPasskeyService.TryResolveRpAndOrigin(ipv6Ctx.Request, out _, out _, out _)
            .Should().BeFalse();

        var mismatchOriginCtx = new DefaultHttpContext();
        mismatchOriginCtx.Request.Scheme = "https";
        mismatchOriginCtx.Request.Host = new HostString("localhost", 8443);
        mismatchOriginCtx.Request.Headers["Origin"] = "https://evil.example.com:8443";
        WebAuthnPasskeyService.TryResolveRpAndOrigin(mismatchOriginCtx.Request, out _, out _, out _)
            .Should().BeFalse();

        var plainHttpDomainCtx = new DefaultHttpContext();
        plainHttpDomainCtx.Request.Scheme = "http";
        plainHttpDomainCtx.Request.Host = new HostString("ftp.example.com", 8080);
        WebAuthnPasskeyService.TryResolveRpAndOrigin(plainHttpDomainCtx.Request, out _, out _, out _)
            .Should().BeFalse();
    }

    /// <summary>
    /// [RegisterAndVerifyAssertion_SucceedsAndDetectsCloneSignCount] パスキーの新規登録・AAGUID 抽出・正常ログイン認証・同一署名カウンタ再送（クローン疑い）拒否を検証します。
    /// </summary>
    [Fact]
    public async Task RegisterAndVerifyAssertion_SucceedsAndDetectsCloneSignCount()
    {
        var service = new WebAuthnPasskeyService(TimeProvider.System);
        Guid adminUserId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        Guid expectedAaguid = Guid.Parse("9a65f678-4a8e-4c11-8899-aabbccddeeff");
        const string rpId = "localhost";
        const string origin = "https://localhost:8443";

        using var auth = new SoftwareWebAuthnAuthenticator(expectedAaguid);

        // 1) Registration
        (string regChallengeId, JsonElement regOptions) = service.CreateRegistrationOptions(
            adminUserId,
            "superadmin",
            rpId,
            origin,
            Array.Empty<byte[]>());

        JsonElement attestationResponse = auth.CreateAttestationResponse(regOptions, origin, initialSignCount: 0);
        var regResult = await service.VerifyRegistrationAsync(
            regChallengeId,
            adminUserId,
            rpId,
            origin,
            attestationResponse,
            (_, _) => Task.FromResult(true),
            CancellationToken.None);

        regResult.Success.Should().BeTrue(regResult.ErrorMessage);
        regResult.Credential.Should().NotBeNull();
        regResult.Aaguid.Should().Be(expectedAaguid.ToString("D"));

        byte[] storedCredId = regResult.Credential!.Id;
        byte[] storedPublicKey = regResult.Credential.PublicKey;
        uint storedSignCount = regResult.Credential.SignCount;

        // 2) Valid Assertion with incremented signCount = 1
        (string loginChallenge1, JsonElement loginOptions1) = service.CreateAssertionOptions(
            adminUserId,
            rpId,
            origin,
            new[] { (storedCredId, "internal") });

        JsonElement assertion1 = auth.CreateAssertionResponse(loginOptions1, origin, signCount: 1, adminUserId.ToByteArray());
        var verify1 = await service.VerifyAssertionAsync(
            loginChallenge1,
            adminUserId,
            rpId,
            origin,
            assertion1,
            cid => cid.AsSpan().SequenceEqual(storedCredId)
                ? (true, storedPublicKey, storedSignCount)
                : (false, Array.Empty<byte>(), 0),
            CancellationToken.None);

        verify1.Success.Should().BeTrue(verify1.ErrorMessage);
        verify1.NewSignCount.Should().Be(1u);
        storedSignCount = verify1.NewSignCount;

        // 3) Replayed/Cloned Assertion with signCount = 1 (not > storedSignCount = 1) -> must reject
        (string loginChallenge2, JsonElement loginOptions2) = service.CreateAssertionOptions(
            adminUserId,
            rpId,
            origin,
            new[] { (storedCredId, "internal") });

        JsonElement assertionClone = auth.CreateAssertionResponse(loginOptions2, origin, signCount: 1, adminUserId.ToByteArray());
        var verifyClone = await service.VerifyAssertionAsync(
            loginChallenge2,
            adminUserId,
            rpId,
            origin,
            assertionClone,
            cid => cid.AsSpan().SequenceEqual(storedCredId)
                ? (true, storedPublicKey, storedSignCount)
                : (false, Array.Empty<byte>(), 0),
            CancellationToken.None);

        verifyClone.Success.Should().BeFalse();
        verifyClone.ErrorMessage.Should().ContainAny("SignCount", "署名カウンタ");
    }

    /// <summary>
    /// [CreateRegistrationOptions_SetsRequiredResidentKeyAndUserIdBytes]
    /// パスキー登録オプションが Discoverable Credential 用に <c>residentKey = "required"</c> および管理者 UUID バイト列の <c>user.id</c> を設定することを検証します。
    /// </summary>
    [Fact]
    public void CreateRegistrationOptions_SetsRequiredResidentKeyAndUserIdBytes()
    {
        var service = new WebAuthnPasskeyService(TimeProvider.System);
        Guid adminUserId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        (_, JsonElement regOptions) = service.CreateRegistrationOptions(
            adminUserId,
            "superadmin",
            "localhost",
            "https://localhost:8443",
            Array.Empty<byte[]>());

        JsonElement authSel = regOptions.GetProperty("authenticatorSelection");
        authSel.GetProperty("residentKey").GetString().Should().Be("required");
        authSel.GetProperty("userVerification").GetString().Should().Be("preferred");

        string userIdB64 = regOptions.GetProperty("user").GetProperty("id").GetString()!;
        Base64Url.DecodeFromChars(userIdB64).Should().Equal(adminUserId.ToByteArray());
    }

    /// <summary>
    /// [DiscoverableAssertion_VerifiesSignature_RejectsReplayExpiredAndUserHandleMismatch]
    /// Discoverable Credential の認証オプション発行(allowCredentials 空配列・32バイト以上チャレンジ・60秒TTL)、署名検証成功、単回消費リプレイ拒否、userHandle 不一致拒否、および 60 秒超過期限切れ拒否を検証します。
    /// </summary>
    [Fact]
    public async Task DiscoverableAssertion_VerifiesSignature_RejectsReplayExpiredAndUserHandleMismatch()
    {
        var clock = new MutablePasskeyTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
        var service = new WebAuthnPasskeyService(clock);
        Guid adminUserId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        const string rpId = "localhost";
        const string origin = "https://localhost:8443";

        using var auth = new SoftwareWebAuthnAuthenticator(Guid.Parse("9a65f678-4a8e-4c11-8899-aabbccddeeff"));
        (string regChallengeId, JsonElement regOptions) = service.CreateRegistrationOptions(
            adminUserId,
            "superadmin",
            rpId,
            origin,
            Array.Empty<byte[]>());
        JsonElement attestation = auth.CreateAttestationResponse(regOptions, origin, initialSignCount: 0);
        var regResult = await service.VerifyRegistrationAsync(
            regChallengeId,
            adminUserId,
            rpId,
            origin,
            attestation,
            (_, _) => Task.FromResult(true),
            CancellationToken.None);
        regResult.Success.Should().BeTrue(regResult.ErrorMessage);
        byte[] storedCredId = regResult.Credential!.Id;
        byte[] storedPublicKey = regResult.Credential.PublicKey;

        // 1) オプション検証（allowCredentials 空配列、32 バイト以上チャレンジ）
        (string chal1, JsonElement opt1) = service.CreateDiscoverableAssertionOptions(rpId, origin);
        opt1.GetProperty("allowCredentials").GetArrayLength().Should().Be(0);
        byte[] challengeBytes = Base64Url.DecodeFromChars(opt1.GetProperty("challenge").GetString()!);
        challengeBytes.Length.Should().BeGreaterThanOrEqualTo(32);

        // 2) userHandle 不一致は拒否
        JsonElement badHandleAssertion = auth.CreateAssertionResponse(opt1, origin, signCount: 1, userHandle: Guid.NewGuid().ToByteArray());
        var badHandleRes = await service.VerifyDiscoverableAssertionAsync(
            chal1,
            rpId,
            origin,
            badHandleAssertion,
            (cid, _, _) => Task.FromResult(cid.AsSpan().SequenceEqual(storedCredId)
                ? (true, adminUserId, storedPublicKey, 0u)
                : (false, Guid.Empty, Array.Empty<byte>(), 0u)),
            CancellationToken.None);
        badHandleRes.Success.Should().BeFalse();

        // 3) 同一チャレンジ ID の再利用（リプレイ）は拒否
        JsonElement validAssertion = auth.CreateAssertionResponse(opt1, origin, signCount: 1, userHandle: adminUserId.ToByteArray());
        var replayRes = await service.VerifyDiscoverableAssertionAsync(
            chal1,
            rpId,
            origin,
            validAssertion,
            (cid, _, _) => Task.FromResult(cid.AsSpan().SequenceEqual(storedCredId)
                ? (true, adminUserId, storedPublicKey, 0u)
                : (false, Guid.Empty, Array.Empty<byte>(), 0u)),
            CancellationToken.None);
        replayRes.Success.Should().BeFalse();

        // 4) 正常署名で検証成功
        (string chal2, JsonElement opt2) = service.CreateDiscoverableAssertionOptions(rpId, origin);
        JsonElement validAssertion2 = auth.CreateAssertionResponse(opt2, origin, signCount: 2, userHandle: adminUserId.ToByteArray());
        var okRes = await service.VerifyDiscoverableAssertionAsync(
            chal2,
            rpId,
            origin,
            validAssertion2,
            (cid, _, _) => Task.FromResult(cid.AsSpan().SequenceEqual(storedCredId)
                ? (true, adminUserId, storedPublicKey, 0u)
                : (false, Guid.Empty, Array.Empty<byte>(), 0u)),
            CancellationToken.None);
        okRes.Success.Should().BeTrue(okRes.ErrorMessage);
        okRes.AdminUserId.Should().Be(adminUserId);
        okRes.NewSignCount.Should().Be(2u);

        // 5) 60 秒 TTL 超過後は期限切れ拒否
        (string chal3, JsonElement opt3) = service.CreateDiscoverableAssertionOptions(rpId, origin);
        JsonElement assertion3 = auth.CreateAssertionResponse(opt3, origin, signCount: 3, userHandle: adminUserId.ToByteArray());
        clock.Advance(TimeSpan.FromSeconds(61));
        var expiredRes = await service.VerifyDiscoverableAssertionAsync(
            chal3,
            rpId,
            origin,
            assertion3,
            (cid, _, _) => Task.FromResult(cid.AsSpan().SequenceEqual(storedCredId)
                ? (true, adminUserId, storedPublicKey, 2u)
                : (false, Guid.Empty, Array.Empty<byte>(), 0u)),
            CancellationToken.None);
        expiredRes.Success.Should().BeFalse();
        expiredRes.ErrorMessage.Should().Contain("60秒");
    }

    private sealed class MutablePasskeyTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    /// <summary>
    /// [SoftwareWebAuthnAuthenticator] FIDO2 単体テスト用に none アテステーションおよび ECDSA P-256 アサーションを生成する擬似認証器です。
    /// </summary>
    internal sealed class SoftwareWebAuthnAuthenticator : IDisposable
    {
        private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly byte[] _credentialId = RandomNumberGenerator.GetBytes(32);
        private readonly Guid _aaguid;

        public SoftwareWebAuthnAuthenticator(Guid aaguid) => _aaguid = aaguid;

        public byte[] CredentialId => _credentialId;

        /// <summary>
        /// [CreateAttestationResponse] 登録オプションから有効な <c>AuthenticatorAttestationRawResponse</c> JSON を生成します。
        /// </summary>
        public JsonElement CreateAttestationResponse(JsonElement options, string origin, uint initialSignCount)
        {
            string rpId = options.GetProperty("rp").GetProperty("id").GetString()!;
            string challenge = options.GetProperty("challenge").GetString()!;

            byte[] clientDataJson = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                type = "webauthn.create",
                challenge,
                origin,
                crossOrigin = false,
            }));

            ECParameters ec = _ecdsa.ExportParameters(includePrivateParameters: false);
            var coseWriter = new CborWriter();
            coseWriter.WriteStartMap(5);
            coseWriter.WriteInt32(1);
            coseWriter.WriteInt32(2); // kty: EC2
            coseWriter.WriteInt32(3);
            coseWriter.WriteInt32(-7); // alg: ES256
            coseWriter.WriteInt32(-1);
            coseWriter.WriteInt32(1); // crv: P-256
            coseWriter.WriteInt32(-2);
            coseWriter.WriteByteString(ec.Q.X!);
            coseWriter.WriteInt32(-3);
            coseWriter.WriteByteString(ec.Q.Y!);
            coseWriter.WriteEndMap();
            byte[] coseKey = coseWriter.Encode();

            byte[] authData = new byte[32 + 1 + 4 + 16 + 2 + _credentialId.Length + coseKey.Length];
            SHA256.HashData(Encoding.UTF8.GetBytes(rpId), authData.AsSpan(0, 32));
            authData[32] = 0x45; // UP (0x01) | UV (0x04) | AT (0x40)
            BinaryPrimitives.WriteUInt32BigEndian(authData.AsSpan(33, 4), initialSignCount);
            _aaguid.TryWriteBytes(authData.AsSpan(37, 16), bigEndian: true, out _);
            BinaryPrimitives.WriteUInt16BigEndian(authData.AsSpan(53, 2), (ushort)_credentialId.Length);
            _credentialId.CopyTo(authData.AsSpan(55));
            coseKey.CopyTo(authData.AsSpan(55 + _credentialId.Length));

            var attObjWriter = new CborWriter();
            attObjWriter.WriteStartMap(3);
            attObjWriter.WriteTextString("fmt");
            attObjWriter.WriteTextString("none");
            attObjWriter.WriteTextString("attStmt");
            attObjWriter.WriteStartMap(0);
            attObjWriter.WriteEndMap();
            attObjWriter.WriteTextString("authData");
            attObjWriter.WriteByteString(authData);
            attObjWriter.WriteEndMap();
            byte[] attObj = attObjWriter.Encode();

            string credIdB64 = Base64Url.EncodeToString(_credentialId);
            return JsonSerializer.SerializeToElement(new
            {
                id = credIdB64,
                rawId = credIdB64,
                type = "public-key",
                response = new
                {
                    attestationObject = Base64Url.EncodeToString(attObj),
                    clientDataJSON = Base64Url.EncodeToString(clientDataJson),
                    transports = new[] { "internal" },
                },
            });
        }

        /// <summary>
        /// [CreateAssertionResponse] 認証オプションから有効な <c>AuthenticatorAssertionRawResponse</c> JSON を生成します。
        /// </summary>
        public JsonElement CreateAssertionResponse(JsonElement options, string origin, uint signCount, byte[]? userHandle)
        {
            string rpId = options.GetProperty("rpId").GetString()!;
            string challenge = options.GetProperty("challenge").GetString()!;

            byte[] clientDataJson = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                type = "webauthn.get",
                challenge,
                origin,
                crossOrigin = false,
            }));

            byte[] authData = new byte[37];
            SHA256.HashData(Encoding.UTF8.GetBytes(rpId), authData.AsSpan(0, 32));
            authData[32] = 0x05; // UP (0x01) | UV (0x04)
            BinaryPrimitives.WriteUInt32BigEndian(authData.AsSpan(33, 4), signCount);

            byte[] clientDataHash = SHA256.HashData(clientDataJson);
            byte[] signedBytes = new byte[authData.Length + clientDataHash.Length];
            authData.CopyTo(signedBytes, 0);
            clientDataHash.CopyTo(signedBytes, authData.Length);

            byte[] signature = _ecdsa.SignData(
                signedBytes,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence);

            string credIdB64 = Base64Url.EncodeToString(_credentialId);
            return JsonSerializer.SerializeToElement(new
            {
                id = credIdB64,
                rawId = credIdB64,
                type = "public-key",
                response = new
                {
                    authenticatorData = Base64Url.EncodeToString(authData),
                    clientDataJSON = Base64Url.EncodeToString(clientDataJson),
                    signature = Base64Url.EncodeToString(signature),
                    userHandle = userHandle is { Length: > 0 } ? Base64Url.EncodeToString(userHandle) : null,
                },
            });
        }

        public void Dispose() => _ecdsa.Dispose();
    }
}
