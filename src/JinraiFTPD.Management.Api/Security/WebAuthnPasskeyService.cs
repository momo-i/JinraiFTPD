// ============================================================================
// ファイル名 : WebAuthnPasskeyService.cs
// 機能概要   : Fido2 (WebAuthn / FIDO2) を用いたパスキー登録・認証オプション生成、検証、および RP/Origin・チャレンジ管理サービス
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Formats.Cbor;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Fido2NetLib.Serialization;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [WebAuthnPasskeyService] 管理者向け WebAuthn / FIDO2 パスキーの登録・認証チャレンジ生成および暗号検証を行うサービスです。
/// </summary>
/// <param name="timeProvider">チャレンジ有効期限の判定に使用する TimeProvider（null 時はシステム時刻）。</param>
/// <remarks>
/// 注意点：チャレンジはサーバーのインメモリ辞書に 5 分間保持され、単一使用として検証時に消費されます。
/// </remarks>
public sealed class WebAuthnPasskeyService(TimeProvider? timeProvider = null)
{
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DiscoverableChallengeLifetime = TimeSpan.FromSeconds(60);

    private sealed record PendingRegistrationChallenge(
        Guid AdminUserId,
        string RpId,
        string Origin,
        CredentialCreateOptions Options,
        DateTimeOffset ExpiresAtUtc);

    private sealed record PendingAssertionChallenge(
        Guid AdminUserId,
        string RpId,
        string Origin,
        AssertionOptions Options,
        DateTimeOffset ExpiresAtUtc,
        bool IsDiscoverable);

    private readonly ConcurrentDictionary<string, PendingRegistrationChallenge> _registrationChallenges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingAssertionChallenge> _assertionChallenges = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [ResolveRpAndOrigin] HTTP リクエストの Host および Origin ヘッダーから WebAuthn 検証用の RP ID と Origin を厳密解決・検証します。
    /// </summary>
    /// <param name="request">現在の HTTP リクエスト。</param>
    /// <param name="rpId">検証済みの Relying Party ID（ホスト名または localhost）。</param>
    /// <param name="origin">検証済みの完全修飾 Origin 文字列。</param>
    /// <param name="errorMessage">拒否された場合の日本語エラーメッセージ。</param>
    /// <returns>RP ID および Origin が WebAuthn 要件を満たす場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：IP アドレスによるアクセス、Origin と Host の不一致、および localhost 以外の平文 HTTP は仕様上拒否されます。
    /// </remarks>
    public static bool TryResolveRpAndOrigin(
        HttpRequest request,
        out string rpId,
        out string origin,
        out string errorMessage)
    {
        rpId = string.Empty;
        origin = string.Empty;
        errorMessage = string.Empty;

        string host = request.Host.Host?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(host) || IPAddress.TryParse(host, out _))
        {
            errorMessage = "パスキーは IP アドレスでは利用できません。https://localhost:8443/ またはドメイン名でアクセスしてください。";
            return false;
        }

        string reqScheme = request.Scheme;
        int reqPort = request.Host.Port ?? (string.Equals(reqScheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);

        if (request.Headers.TryGetValue("Origin", out var originHeader)
            && !string.IsNullOrWhiteSpace(originHeader.ToString()))
        {
            string rawOrigin = originHeader.ToString().Trim();
            if (!Uri.TryCreate(rawOrigin, UriKind.Absolute, out Uri? originUri))
            {
                errorMessage = "Origin ヘッダーの形式が不正です。";
                return false;
            }

            if (!string.Equals(originUri.Scheme, reqScheme, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(originUri.Host, host, StringComparison.OrdinalIgnoreCase)
                || originUri.Port != reqPort)
            {
                errorMessage = "リクエスト Origin とサーバー Host が一致しないため、パスキー操作を拒否しました。";
                return false;
            }

            if (!string.Equals(originUri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "パスキーは HTTPS 環境または localhost でのみ利用できます。";
                return false;
            }

            rpId = host;
            origin = $"{originUri.Scheme.ToLowerInvariant()}://{originUri.Authority.ToLowerInvariant()}";
            return true;
        }

        if (!string.Equals(reqScheme, "https", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "パスキーは HTTPS 環境または localhost でのみ利用できます。";
            return false;
        }

        rpId = host;
        origin = $"{reqScheme.ToLowerInvariant()}://{request.Host.Value?.ToLowerInvariant()}";
        return true;
    }

    /// <summary>
    /// [CreateRegistrationOptions] パスキー新規登録用のチャレンジおよび PublicKeyCredentialCreationOptions を生成し、5 分間インメモリに保持します。
    /// </summary>
    /// <param name="adminUserId">登録対象の管理者ユーザー ID。</param>
    /// <param name="username">登録対象の管理者ユーザー名。</param>
    /// <param name="rpId">検証済み RP ID。</param>
    /// <param name="origin">検証済み Origin。</param>
    /// <param name="existingCredentialIds">重複登録を除外する既存クレデンシャル ID 一覧。</param>
    /// <returns>チャレンジ ID と W3C WebAuthn JSON 形式にシリアライズされた作成オプション。</returns>
    /// <remarks>
    /// 注意点：呼び出し時に期限切れチャレンジの掃除を行います。
    /// </remarks>
    public (string ChallengeId, JsonElement OptionsJson) CreateRegistrationOptions(
        Guid adminUserId,
        string username,
        string rpId,
        string origin,
        IReadOnlyList<byte[]> existingCredentialIds)
    {
        PruneExpiredChallenges();

        var fido2 = CreateFido2(rpId, origin);
        var exclude = existingCredentialIds
            .Select(id => new PublicKeyCredentialDescriptor(id))
            .ToList();

        CredentialCreateOptions options = fido2.RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User
            {
                Id = adminUserId.ToByteArray(),
                Name = username,
                DisplayName = username,
            },
            ExcludeCredentials = exclude,
            AuthenticatorSelection = new AuthenticatorSelection
            {
                ResidentKey = ResidentKeyRequirement.Required,
                UserVerification = UserVerificationRequirement.Preferred,
            },
            AttestationPreference = AttestationConveyancePreference.None,
        });

        string challengeId = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        DateTimeOffset expiresAt = _timeProvider.GetUtcNow().Add(ChallengeLifetime);
        _registrationChallenges[challengeId] = new PendingRegistrationChallenge(
            adminUserId,
            rpId,
            origin,
            options,
            expiresAt);

        JsonElement optionsJson = JsonSerializer.SerializeToElement(
            options,
            FidoModelSerializerContext.Default.CredentialCreateOptions);
        return (challengeId, optionsJson);
    }

    /// <summary>
    /// [VerifyRegistrationAsync] 登録チャレンジを消費し、アテステーション応答の暗号署名・Origin・RP ID・重複性を検証します。
    /// </summary>
    /// <param name="challengeId">登録開始時に発行されたチャレンジ ID。</param>
    /// <param name="adminUserId">要求元の管理者ユーザー ID。</param>
    /// <param name="rpId">現在のリクエストの検証済み RP ID。</param>
    /// <param name="origin">現在のリクエストの検証済み Origin。</param>
    /// <param name="attestationJson">クライアントから送信された Attestation 応答 JSON。</param>
    /// <param name="isCredentialIdUniqueAsync">Credential ID が未登録であることを検証する非同期コールバック。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>検証結果（成否、公開鍵資格情報、AAGUID、エラーメッセージ）。</returns>
    /// <remarks>
    /// 注意点：リプレイ防止のため、検証開始時にチャレンジは即座に削除されます。
    /// </remarks>
    public async Task<(bool Success, RegisteredPublicKeyCredential? Credential, string Aaguid, string? ErrorMessage)> VerifyRegistrationAsync(
        string challengeId,
        Guid adminUserId,
        string rpId,
        string origin,
        JsonElement attestationJson,
        Func<byte[], CancellationToken, Task<bool>> isCredentialIdUniqueAsync,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(challengeId)
            || !_registrationChallenges.TryRemove(challengeId, out PendingRegistrationChallenge? pending))
        {
            return (false, null, Guid.Empty.ToString("D"), "パスキー登録チャレンジが見つからないか、既に使用されています。");
        }

        if (_timeProvider.GetUtcNow() > pending.ExpiresAtUtc)
        {
            return (false, null, Guid.Empty.ToString("D"), "パスキー登録チャレンジの有効期限（5分）が切れました。再度実行してください。");
        }

        if (pending.AdminUserId != adminUserId
            || !string.Equals(pending.RpId, rpId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(pending.Origin, origin, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, Guid.Empty.ToString("D"), "パスキー登録要求のユーザーまたは Origin が一致しません。");
        }

        AuthenticatorAttestationRawResponse? rawResponse;
        try
        {
            rawResponse = JsonSerializer.Deserialize<AuthenticatorAttestationRawResponse>(
                attestationJson.GetRawText());
        }
        catch (Exception ex)
        {
            return (false, null, Guid.Empty.ToString("D"), $"パスキー登録応答の形式が不正です: {ex.Message}");
        }

        if (rawResponse is null)
        {
            return (false, null, Guid.Empty.ToString("D"), "パスキー登録応答が空です。");
        }

        try
        {
            var fido2 = CreateFido2(pending.RpId, pending.Origin);
            RegisteredPublicKeyCredential result = await fido2.MakeNewCredentialAsync(
                new MakeNewCredentialParams
                {
                    AttestationResponse = rawResponse,
                    OriginalOptions = pending.Options,
                    IsCredentialIdUniqueToUserCallback = (args, token) =>
                        isCredentialIdUniqueAsync(args.CredentialId, token),
                },
                ct);

            string aaguid = ExtractAaguidFromAttestationObject(result.AttestationObject);
            return (true, result, aaguid, null);
        }
        catch (Exception ex)
        {
            return (false, null, Guid.Empty.ToString("D"), $"パスキー登録の暗号検証に失敗しました: {ex.Message}");
        }
    }

    /// <summary>
    /// [CreateAssertionOptions] MFA パスキーログイン用の認証チャレンジおよび AssertionOptions（allowCredentials）を生成し、5 分間保持します。
    /// </summary>
    /// <param name="adminUserId">認証対象の管理者ユーザー ID。</param>
    /// <param name="rpId">検証済み RP ID。</param>
    /// <param name="origin">検証済み Origin。</param>
    /// <param name="credentials">管理者に紐づく登録済みパスキー資格情報一覧（CredentialId と Transports）。</param>
    /// <returns>チャレンジ ID と W3C WebAuthn JSON 形式にシリアライズされた認証要求オプション。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public (string ChallengeId, JsonElement OptionsJson) CreateAssertionOptions(
        Guid adminUserId,
        string rpId,
        string origin,
        IReadOnlyList<(byte[] CredentialId, string Transports)> credentials)
    {
        PruneExpiredChallenges();

        var fido2 = CreateFido2(rpId, origin);
        var allowed = credentials
            .Select(c => new PublicKeyCredentialDescriptor(
                PublicKeyCredentialType.PublicKey,
                c.CredentialId,
                ParseTransports(c.Transports)))
            .ToList();

        AssertionOptions options = fido2.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = allowed,
            UserVerification = UserVerificationRequirement.Preferred,
        });

        string challengeId = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        DateTimeOffset expiresAt = _timeProvider.GetUtcNow().Add(ChallengeLifetime);
        _assertionChallenges[challengeId] = new PendingAssertionChallenge(
            adminUserId,
            rpId,
            origin,
            options,
            expiresAt,
            IsDiscoverable: false);

        JsonElement optionsJson = JsonSerializer.SerializeToElement(
            options,
            FidoModelSerializerContext.Default.AssertionOptions);
        return (challengeId, optionsJson);
    }

    /// <summary>
    /// [CreateDiscoverableAssertionOptions] ユーザー名未指定のパスワードレスログイン用 Discoverable Credential チャレンジおよび AssertionOptions を生成し、60 秒間保持します。
    /// </summary>
    /// <param name="rpId">検証済み RP ID。</param>
    /// <param name="origin">検証済み Origin。</param>
    /// <param name="allowedCredentials">任意指定の許可資格情報一覧（null または空の場合は allowCredentials を空配列として発行）。</param>
    /// <returns>チャレンジ ID と W3C WebAuthn JSON 形式にシリアライズされた認証要求オプション。</returns>
    /// <remarks>
    /// 注意点：ユーザー名省略時は allowCredentials を空配列（[]）で発行し、有効期限 60 秒・単回使用の 32 バイト乱数チャレンジを保持します。
    /// </remarks>
    public (string ChallengeId, JsonElement OptionsJson) CreateDiscoverableAssertionOptions(
        string rpId,
        string origin,
        IReadOnlyList<(byte[] CredentialId, string Transports)>? allowedCredentials = null)
    {
        PruneExpiredChallenges();

        var fido2 = CreateFido2(rpId, origin);
        List<PublicKeyCredentialDescriptor> allowed = allowedCredentials is { Count: > 0 }
            ? allowedCredentials
                .Select(c => new PublicKeyCredentialDescriptor(
                    PublicKeyCredentialType.PublicKey,
                    c.CredentialId,
                    ParseTransports(c.Transports)))
                .ToList()
            : [];

        AssertionOptions options = fido2.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = allowed,
            UserVerification = UserVerificationRequirement.Preferred,
        });

        string challengeId = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        DateTimeOffset expiresAt = _timeProvider.GetUtcNow().Add(DiscoverableChallengeLifetime);
        _assertionChallenges[challengeId] = new PendingAssertionChallenge(
            Guid.Empty,
            rpId,
            origin,
            options,
            expiresAt,
            IsDiscoverable: true);

        JsonElement optionsJson = JsonSerializer.SerializeToElement(
            options,
            FidoModelSerializerContext.Default.AssertionOptions);
        return (challengeId, optionsJson);
    }

    /// <summary>
    /// [VerifyDiscoverableAssertionAsync] パスワードレスログイン用チャレンジを単回消費し、CredentialId・userHandle・暗号署名・署名カウンタ（クローン検知）を検証します。
    /// </summary>
    /// <param name="challengeId">認証開始時に発行されたチャレンジ ID。</param>
    /// <param name="rpId">現在のリクエストの検証済み RP ID。</param>
    /// <param name="origin">現在のリクエストの検証済み Origin。</param>
    /// <param name="assertionJson">クライアントから送信された Assertion 応答 JSON。</param>
    /// <param name="findStoredCredentialAsync">CredentialId および任意 userHandle から登録済み資格情報と管理者 ID を検索する非同期デリゲート。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>検証結果（成否、特定された管理者 ID、CredentialId、新しい SignCount、エラーメッセージ）。</returns>
    /// <remarks>
    /// 注意点：リプレイ防止のためチャレンジは検証開始時に即座に消費されます。SignCount が増加していない場合はクローン検知として拒否します。
    /// </remarks>
    public async Task<(bool Success, Guid AdminUserId, byte[]? CredentialId, uint NewSignCount, string? ErrorMessage)> VerifyDiscoverableAssertionAsync(
        string challengeId,
        string rpId,
        string origin,
        JsonElement assertionJson,
        Func<byte[], byte[]?, CancellationToken, Task<(bool Found, Guid AdminUserId, byte[] PublicKey, uint SignCount)>> findStoredCredentialAsync,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(challengeId)
            || !_assertionChallenges.TryRemove(challengeId, out PendingAssertionChallenge? pending)
            || !pending.IsDiscoverable)
        {
            return (false, Guid.Empty, null, 0, "パスキー認証チャレンジが見つからないか、既に使用されています。");
        }

        if (_timeProvider.GetUtcNow() > pending.ExpiresAtUtc)
        {
            return (false, Guid.Empty, null, 0, "パスキー認証チャレンジの有効期限(60秒)が切れました。再度お試しください。");
        }

        if (!string.Equals(pending.RpId, rpId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(pending.Origin, origin, StringComparison.OrdinalIgnoreCase))
        {
            return (false, Guid.Empty, null, 0, "パスキー認証要求の Origin が一致しません。");
        }

        AuthenticatorAssertionRawResponse? rawResponse;
        try
        {
            rawResponse = JsonSerializer.Deserialize(
                assertionJson.GetRawText(),
                FidoModelSerializerContext.Default.AuthenticatorAssertionRawResponse);
        }
        catch
        {
            return (false, Guid.Empty, null, 0, "パスキー認証応答の形式が不正です。");
        }

        if (rawResponse is null || rawResponse.RawId is null || rawResponse.RawId.Length == 0)
        {
            return (false, Guid.Empty, null, 0, "パスキー認証応答に資格情報 ID が含まれていません。");
        }

        (bool found, Guid resolvedAdminUserId, byte[] storedPublicKey, uint storedSignCount) =
            await findStoredCredentialAsync(rawResponse.RawId, rawResponse.Response?.UserHandle, ct);
        if (!found || resolvedAdminUserId == Guid.Empty || storedPublicKey.Length == 0)
        {
            return (false, Guid.Empty, rawResponse.RawId, 0, "一致する有効なパスキーが見つかりません。ID・パスワードでログインするか、パスキーを再登録してください。");
        }

        byte[] expectedUserHandle = resolvedAdminUserId.ToByteArray();
        if (rawResponse.Response?.UserHandle is { Length: > 0 } submittedHandle
            && !submittedHandle.AsSpan().SequenceEqual(expectedUserHandle))
        {
            return (false, resolvedAdminUserId, rawResponse.RawId, storedSignCount, "パスキーのユーザー識別子が一致しないため認証を拒否しました。");
        }

        try
        {
            var fido2 = CreateFido2(pending.RpId, pending.Origin);
            VerifyAssertionResult result = await fido2.MakeAssertionAsync(
                new MakeAssertionParams
                {
                    AssertionResponse = rawResponse,
                    OriginalOptions = pending.Options,
                    StoredPublicKey = storedPublicKey,
                    StoredSignatureCounter = storedSignCount,
                    IsUserHandleOwnerOfCredentialIdCallback = (args, _) =>
                    {
                        bool ownsCred = args.CredentialId.AsSpan().SequenceEqual(rawResponse.RawId);
                        if (!ownsCred)
                        {
                            return Task.FromResult(false);
                        }

                        if (args.UserHandle is { Length: > 0 } handle)
                        {
                            return Task.FromResult(handle.AsSpan().SequenceEqual(expectedUserHandle));
                        }

                        return Task.FromResult(true);
                    },
                },
                ct);

            if (storedSignCount > 0 && result.SignCount <= storedSignCount)
            {
                return (false, resolvedAdminUserId, rawResponse.RawId, storedSignCount, "パスキーの署名カウンタ不整合（クローンまたはリプレイの疑い）を検出したため認証を拒否しました。");
            }

            return (true, resolvedAdminUserId, rawResponse.RawId, result.SignCount, null);
        }
        catch
        {
            return (false, resolvedAdminUserId, rawResponse.RawId, storedSignCount, "パスキー認証の署名検証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。");
        }
    }

    /// <summary>
    /// [VerifyAssertionAsync] パスキーログイン用の認証チャレンジを消費し、アサーション署名・Origin・RP ID・署名カウンタ（クローン検知）を検証します。
    /// </summary>
    /// <param name="challengeId">認証開始時に発行されたチャレンジ ID。</param>
    /// <param name="adminUserId">ログイン中の管理者ユーザー ID。</param>
    /// <param name="rpId">現在のリクエストの検証済み RP ID。</param>
    /// <param name="origin">現在のリクエストの検証済み Origin。</param>
    /// <param name="assertionJson">クライアントから送信された Assertion 応答 JSON。</param>
    /// <param name="findStoredCredential">CredentialId に一致する保存済み公開鍵・SignCount を検索するデリゲート。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>検証結果（成否、一致した CredentialId、新しい SignCount、エラーメッセージ）。</returns>
    /// <remarks>
    /// 注意点：SignCount が保存値より増加していない場合（storedSignCount &gt; 0 かつ newSignCount &lt;= storedSignCount）はクローン検知として拒否します。
    /// </remarks>
    public async Task<(bool Success, byte[]? CredentialId, uint NewSignCount, string? ErrorMessage)> VerifyAssertionAsync(
        string challengeId,
        Guid adminUserId,
        string rpId,
        string origin,
        JsonElement assertionJson,
        Func<byte[], (bool Found, byte[] PublicKey, uint SignCount)> findStoredCredential,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(challengeId)
            || !_assertionChallenges.TryRemove(challengeId, out PendingAssertionChallenge? pending))
        {
            return (false, null, 0, "パスキー認証チャレンジが見つからないか、既に使用されています。");
        }

        if (_timeProvider.GetUtcNow() > pending.ExpiresAtUtc)
        {
            return (false, null, 0, "パスキー認証チャレンジの有効期限（5分）が切れました。再度認証してください。");
        }

        if (pending.IsDiscoverable
            || pending.AdminUserId != adminUserId
            || !string.Equals(pending.RpId, rpId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(pending.Origin, origin, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, 0, "パスキー認証要求のユーザーまたは Origin が一致しません。");
        }

        AuthenticatorAssertionRawResponse? rawResponse;
        try
        {
            rawResponse = JsonSerializer.Deserialize(
                assertionJson.GetRawText(),
                FidoModelSerializerContext.Default.AuthenticatorAssertionRawResponse);
        }
        catch (Exception ex)
        {
            return (false, null, 0, $"パスキー認証応答の形式が不正です: {ex.Message}");
        }

        if (rawResponse is null || rawResponse.RawId is null || rawResponse.RawId.Length == 0)
        {
            return (false, null, 0, "パスキー認証応答に CredentialId が含まれていません。");
        }

        (bool found, byte[] storedPublicKey, uint storedSignCount) = findStoredCredential(rawResponse.RawId);
        if (!found || storedPublicKey.Length == 0)
        {
            return (false, null, 0, "指定されたパスキー資格情報はこの管理者アカウントに登録されていません。");
        }

        byte[] expectedUserHandle = adminUserId.ToByteArray();

        try
        {
            var fido2 = CreateFido2(pending.RpId, pending.Origin);
            VerifyAssertionResult result = await fido2.MakeAssertionAsync(
                new MakeAssertionParams
                {
                    AssertionResponse = rawResponse,
                    OriginalOptions = pending.Options,
                    StoredPublicKey = storedPublicKey,
                    StoredSignatureCounter = storedSignCount,
                    IsUserHandleOwnerOfCredentialIdCallback = (args, _) =>
                    {
                        bool ownsCred = args.CredentialId.AsSpan().SequenceEqual(rawResponse.RawId);
                        if (!ownsCred)
                        {
                            return Task.FromResult(false);
                        }

                        if (args.UserHandle is { Length: > 0 } handle)
                        {
                            return Task.FromResult(handle.AsSpan().SequenceEqual(expectedUserHandle));
                        }

                        return Task.FromResult(true);
                    },
                },
                ct);

            if (storedSignCount > 0 && result.SignCount <= storedSignCount)
            {
                return (false, rawResponse.RawId, storedSignCount, "パスキーの署名カウンタ不整合（クローンまたはリプレイの疑い）を検出したため認証を拒否しました。");
            }

            return (true, rawResponse.RawId, result.SignCount, null);
        }
        catch (Exception ex)
        {
            return (false, rawResponse.RawId, storedSignCount, $"パスキー認証の署名検証に失敗しました: {ex.Message}");
        }
    }

    /// <summary>
    /// [FormatTransports] AuthenticatorTransport 配列をカンマ区切りの正規化文字列へ変換します。
    /// </summary>
    /// <param name="transports">トランスポート一覧（null 可）。</param>
    /// <returns>正規化されたカンマ区切り文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static string FormatTransports(AuthenticatorTransport[]? transports)
    {
        if (transports is null || transports.Length == 0)
        {
            return string.Empty;
        }

        return string.Join(',', transports.Select(t => t switch
        {
            AuthenticatorTransport.Usb => "usb",
            AuthenticatorTransport.Nfc => "nfc",
            AuthenticatorTransport.Ble => "ble",
            AuthenticatorTransport.SmartCard => "smart-card",
            AuthenticatorTransport.Hybrid => "hybrid",
            AuthenticatorTransport.Internal => "internal",
            _ => t.ToString().ToLowerInvariant(),
        }).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// [ParseTransports] カンマ区切りのトランスポート文字列を AuthenticatorTransport 配列へ復元します。
    /// </summary>
    /// <param name="raw">保存済みのトランスポート文字列。</param>
    /// <returns>AuthenticatorTransport の配列。未設定時は空配列。</returns>
    /// <remarks>
    /// 注意点：不明なトランスポート名は安全に無視されます。
    /// </remarks>
    public static AuthenticatorTransport[] ParseTransports(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var list = new List<AuthenticatorTransport>();
        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            AuthenticatorTransport? mapped = part.ToLowerInvariant() switch
            {
                "usb" => AuthenticatorTransport.Usb,
                "nfc" => AuthenticatorTransport.Nfc,
                "ble" => AuthenticatorTransport.Ble,
                "smart-card" => AuthenticatorTransport.SmartCard,
                "hybrid" => AuthenticatorTransport.Hybrid,
                "internal" => AuthenticatorTransport.Internal,
                _ => null,
            };
            if (mapped.HasValue)
            {
                list.Add(mapped.Value);
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// [CreateFido2] 指定された RP ID および Origin を用いて Fido2 検証インスタンスを生成します。
    /// </summary>
    /// <param name="rpId">検証用 Relying Party ID。</param>
    /// <param name="origin">許可される完全修飾 Origin。</param>
    /// <returns>構成済み <see cref="Fido2NetLib.Fido2"/> インスタンス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static Fido2NetLib.Fido2 CreateFido2(string rpId, string origin)
    {
        var config = new Fido2Configuration
        {
            RPID = rpId,
            RPName = "JinraiFTPD",
            Origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { origin },
            ChallengeSize = 32,
            TimestampDriftTolerance = 300_000,
        };
        return new Fido2NetLib.Fido2(config);
    }

    /// <summary>
    /// [ExtractAaguidFromAttestationObject] CBOR エンコードされた AttestationObject から認証器の AAGUID（16 バイト UUID）を抽出します。
    /// </summary>
    /// <param name="attestationObject">WebAuthn 登録応答の AttestationObject バイト列。</param>
    /// <returns>ハイフン区切り GUID 文字列。抽出できない場合はすべて 0 の GUID。</returns>
    /// <remarks>
    /// 注意点：WebAuthn 仕様に基づき authData のオフセット 37 から 16 バイトをビッグエンディアン UUID として解釈します。
    /// </remarks>
    private static string ExtractAaguidFromAttestationObject(byte[]? attestationObject)
    {
        if (attestationObject is null || attestationObject.Length == 0)
        {
            return Guid.Empty.ToString("D");
        }

        try
        {
            var reader = new CborReader(attestationObject, CborConformanceMode.Lax);
            int? count = reader.ReadStartMap();
            while (count is null || count-- > 0)
            {
                if (reader.PeekState() == CborReaderState.EndMap)
                {
                    break;
                }

                string key = reader.ReadTextString();
                if (string.Equals(key, "authData", StringComparison.Ordinal))
                {
                    byte[] authData = reader.ReadByteString();
                    // authData layout: rpIdHash(32) + flags(1) + signCount(4) + [AT flag(0x40) -> aaguid(16)]
                    if (authData.Length >= 53 && (authData[32] & 0x40) != 0)
                    {
                        var aaguid = new Guid(authData.AsSpan(37, 16), bigEndian: true);
                        return aaguid.ToString("D");
                    }

                    break;
                }

                reader.SkipValue();
            }
        }
        catch
        {
            // Fallback to empty AAGUID if attestation object cannot be parsed
        }

        return Guid.Empty.ToString("D");
    }

    /// <summary>
    /// [PruneExpiredChallenges] 有効期限切れの登録・認証チャレンジをメモリ辞書から掃除します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private void PruneExpiredChallenges()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        foreach (var kv in _registrationChallenges)
        {
            if (now > kv.Value.ExpiresAtUtc)
            {
                _registrationChallenges.TryRemove(kv.Key, out _);
            }
        }

        foreach (var kv in _assertionChallenges)
        {
            if (now > kv.Value.ExpiresAtUtc)
            {
                _assertionChallenges.TryRemove(kv.Key, out _);
            }
        }
    }
}
