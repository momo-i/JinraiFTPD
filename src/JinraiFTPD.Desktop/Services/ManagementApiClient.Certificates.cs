// ============================================================================
// ファイル名 : ManagementApiClient.Certificates.cs
// 機能概要   : TLS 証明書・ACME v2 オーダー・ZeroSSL EAB・ウィザードドラフト・失効/再発行 API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Net;
using System.Net.Http.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（TLS 証明書・ACME 領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetCertificatesAsync] サーバーに登録されている TLS 証明書の一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopCertificate>> GetCertificatesAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopCertificate>>(HttpMethod.Get, "/api/v1/certificates", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [UploadCertificateAsync] PEM または PFX 形式の TLS 証明書をアップロードして有効化します。
    /// </summary>
    public Task<bool> UploadCertificateAsync(
        string name,
        string usage,
        string certPem,
        string privateKeyPem,
        CancellationToken ct = default,
        string? pfxBase64 = null,
        string? pfxPassword = null,
        bool isActive = true,
        bool autoReloadEnabled = false,
        string? sourceCertFilePath = null,
        string? sourceKeyFilePath = null) =>
        SendNoContentAsync(
            HttpMethod.Post,
            "/api/v1/certificates",
            new
            {
                name,
                usage,
                certPem,
                privateKeyPem,
                isActive,
                pfxBase64,
                pfxPassword,
                autoReloadEnabled,
                sourceCertFilePath,
                sourceKeyFilePath,
            },
            ct: ct);

    /// <summary>
    /// [UploadCertificateWithResultAsync] PEM または PFX 形式の TLS 証明書をアップロードし、HTTP 409 重複検知や上書き更新結果を構造化返却します。
    /// </summary>
    public async Task<DesktopCertificateUploadResult> UploadCertificateWithResultAsync(
        string name,
        string usage,
        string certPem,
        string privateKeyPem,
        CancellationToken ct = default,
        string? pfxBase64 = null,
        string? pfxPassword = null,
        bool isActive = true,
        bool autoReloadEnabled = false,
        string? sourceCertFilePath = null,
        string? sourceKeyFilePath = null,
        bool overwriteExisting = false,
        Guid? overwriteCertificateId = null)
    {
        ResetLastErrors();
        using JsonContent content = JsonContent.Create(new
        {
            name,
            usage,
            certPem,
            privateKeyPem,
            isActive,
            pfxBase64,
            pfxPassword,
            autoReloadEnabled,
            sourceCertFilePath,
            sourceKeyFilePath,
            overwriteExisting,
            overwriteCertificateId,
        });
        using HttpResponseMessage resp = await SendCoreAsync(HttpMethod.Post, "/api/v1/certificates", content, notifyUnauthorized: true, ct);
        if (resp.StatusCode == HttpStatusCode.Conflict)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            try
            {
                DesktopCertificateDuplicateConflict? conflict =
                    System.Text.Json.JsonSerializer.Deserialize<DesktopCertificateDuplicateConflict>(body, s_jsonOpts);
                if (conflict is not null && string.Equals(conflict.Code, "DUPLICATE_CERTIFICATE", StringComparison.OrdinalIgnoreCase))
                {
                    LastErrorMessage = conflict.Message;
                    LastErrorMessages = [conflict.Message];
                    return new DesktopCertificateUploadResult(
                        Succeeded: false,
                        IsDuplicateConflict: true,
                        DuplicateConflict: conflict,
                        Message: conflict.Message);
                }
            }
            catch
            {
                // 非構造化 409 の場合は通常エラー捕捉へフォールバック
            }

            string errMsg = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessage = errMsg;
            LastErrorMessages = [errMsg];
            return new DesktopCertificateUploadResult(false, false, Message: errMsg);
        }

        if (!resp.IsSuccessStatusCode)
        {
            string err = await CaptureErrorAsync(resp, "証明書のインポートに失敗しました。", ct);
            return new DesktopCertificateUploadResult(false, false, Message: err);
        }

        string okBody = await resp.Content.ReadAsStringAsync(ct);
        if (!string.IsNullOrWhiteSpace(okBody))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(okBody);
                if (doc.RootElement.TryGetProperty("overwritten", out System.Text.Json.JsonElement owEl) && owEl.GetBoolean())
                {
                    bool reFtps = doc.RootElement.TryGetProperty("reappliedFtps", out var fEl) && fEl.GetBoolean();
                    bool reMgmt = doc.RootElement.TryGetProperty("reappliedManagement", out var mEl) && mEl.GetBoolean();
                    bool mgmtSwitched = doc.RootElement.TryGetProperty("managementCertSwitched", out var msEl) && msEl.GetBoolean();
                    string? msg = doc.RootElement.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : null;
                    return new DesktopCertificateUploadResult(
                        Succeeded: true,
                        IsDuplicateConflict: false,
                        Overwritten: true,
                        ReappliedFtps: reFtps,
                        ReappliedManagement: reMgmt,
                        ManagementCertSwitched: mgmtSwitched,
                        Message: msg);
                }
            }
            catch
            {
                // 通常の 201 応答はそのまま成功扱い
            }
        }

        return new DesktopCertificateUploadResult(Succeeded: true, IsDuplicateConflict: false);
    }

    /// <summary>
    /// [FallbackCertificateToSelfSignedAsync] 指定用途（Ftps / ManagementHttps / Both）の証明書をシステム既定自己署名証明書へ戻します。
    /// </summary>
    public Task<DesktopCertificateFallbackResult?> FallbackCertificateToSelfSignedAsync(
        string target,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopCertificateFallbackResult>(
            HttpMethod.Post,
            "/api/v1/certificates/fallback-self-signed",
            new { target },
            fallbackError: "既定の自己署名証明書への切替に失敗しました。",
            ct: ct);

    /// <summary>
    /// [UpdateCertificateAutoReloadAsync] 登録済み手動インポート証明書のファイル監視自動更新設定を更新します。
    /// </summary>
    public Task<DesktopCertificateDetail?> UpdateCertificateAutoReloadAsync(
        Guid certificateId,
        bool autoReloadEnabled,
        string? sourceCertFilePath,
        string? sourceKeyFilePath,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopCertificateDetail>(
            HttpMethod.Put,
            $"/api/v1/certificates/{certificateId}/auto-reload",
            new
            {
                autoReloadEnabled,
                sourceCertFilePath,
                sourceKeyFilePath,
            },
            ct: ct);

    /// <summary>
    /// [CheckCertificateAutoReloadNowAsync] 指定した手動インポート証明書の監視ファイルを即時確認・検証して更新を試行します。
    /// </summary>
    public Task<DesktopCertificateAutoReloadCheckResult?> CheckCertificateAutoReloadNowAsync(
        Guid certificateId,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopCertificateAutoReloadCheckResult>(
            HttpMethod.Post,
            $"/api/v1/certificates/{certificateId}/auto-reload/check",
            new { },
            ct: ct);

    /// <summary>
    /// [BrowseCertificateFilesAsync] 証明書監視パス選択用の拡張子フィルター付きサーバーファイルブラウザー API を呼び出します。
    /// </summary>
    /// <param name="path">参照対象のサーバー側パス（null または空文字でルート一覧）。</param>
    /// <param name="kind">拡張子フィルター種別（"cert" または "key"）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>ファイルブラウザー応答 DTO（失敗時は null）。</returns>
    public Task<DesktopCertificateFileBrowseResponse?> BrowseCertificateFilesAsync(
        string? path,
        string kind = "cert",
        CancellationToken ct = default)
    {
        string normKind = string.Equals(kind, "key", StringComparison.OrdinalIgnoreCase) ? "key" : "cert";
        string url = string.IsNullOrWhiteSpace(path)
            ? $"/api/v1/certificates/browse-files?kind={Uri.EscapeDataString(normKind)}"
            : $"/api/v1/certificates/browse-files?kind={Uri.EscapeDataString(normKind)}&path={Uri.EscapeDataString(path)}";
        return SendJsonAsync<DesktopCertificateFileBrowseResponse>(
            HttpMethod.Get,
            url,
            fallbackError: "サーバー上のファイル一覧の取得に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);
    }

    /// <summary>
    /// [GetCertificatesOverviewAsync] SCR-041 向けの現在適用中ステータスカードおよび登録済み証明書一覧を取得します。
    /// </summary>
    public Task<DesktopCertificatesOverview?> GetCertificatesOverviewAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopCertificatesOverview>(
            HttpMethod.Get,
            "/api/v1/certificates/overview",
            ct: ct);

    /// <summary>
    /// [ReconcileCertificatesAsync] POST /api/v1/certificates/reconcile を呼び出しアクティブ証明書の整合性チェックと必要時の自動フォールバックを実行します。
    /// </summary>
    public Task<DesktopCertificatesOverview?> ReconcileCertificatesAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopCertificatesOverview>(
            HttpMethod.Post,
            "/api/v1/certificates/reconcile",
            ct: ct);

    /// <summary>
    /// [PreviewCertificatePemAsync] PEM 形式の証明書および秘密鍵をサーバーで解析しプレビュー情報を取得します。
    /// </summary>
    public Task<DesktopCertificatePreview?> PreviewCertificatePemAsync(string certPem, string? privateKeyPem, CancellationToken ct = default) =>
        SendJsonAsync<DesktopCertificatePreview>(
            HttpMethod.Post,
            "/api/v1/certificates/preview",
            new { certPem, privateKeyPem },
            ct: ct);

    /// <summary>
    /// [ApplyCertificateAsync] 指定証明書を指定用途（Ftps / ManagementHttps / Both）のアクティブ証明書へ切り替えます。
    /// </summary>
    public Task<bool> ApplyCertificateAsync(Guid certificateId, string usage, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            $"/api/v1/certificates/{certificateId}/apply",
            new { usage },
            ct: ct);

    /// <summary>
    /// [OrderAcmeCertificateAsync] ACME v2 無料証明書取得オーダーを送信します。
    /// </summary>
    public Task<DesktopAcmeOrderResult?> OrderAcmeCertificateAsync(object payload, CancellationToken ct = default) =>
        SendAcmeOrderLikeAsync("/api/v1/certificates/acme/order", payload, ct);

    /// <summary>
    /// [FetchZeroSslEabAsync] ZeroSSL EAB 自動取得 API（POST /api/v1/certificates/zerossl/eab）を呼び出します。
    /// </summary>
    public Task<DesktopZeroSslEabResult?> FetchZeroSslEabAsync(
        string mode,
        string? email,
        string? apiKey,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopZeroSslEabResult>(
            HttpMethod.Post,
            "/api/v1/certificates/zerossl/eab",
            new { mode, email, apiKey },
            ct: ct);

    /// <summary>
    /// [GetAcmeWizardDraftAsync] 保存済み ACME ウィザードドラフトおよび再利用可能 ZeroSSL EAB を取得します。
    /// </summary>
    public Task<DesktopAcmeWizardDraftResponse?> GetAcmeWizardDraftAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopAcmeWizardDraftResponse>(
            HttpMethod.Get,
            "/api/v1/certificates/acme/wizard-draft",
            ct: ct);

    /// <summary>
    /// [SaveAcmeWizardDraftAsync] 現在の ACME ウィザードドラフトをサーバーへ保存（Upsert）します。
    /// </summary>
    public Task<DesktopAcmeWizardDraftSaveResponse?> SaveAcmeWizardDraftAsync(
        int currentStep,
        DesktopAcmeWizardPayload payload,
        string? eabKid,
        string? eabHmacKey,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopAcmeWizardDraftSaveResponse>(
            HttpMethod.Put,
            "/api/v1/certificates/acme/wizard-draft",
            new { currentStep, payload, eabKid, eabHmacKey },
            ct: ct);

    /// <summary>
    /// [DeleteAcmeWizardDraftAsync] 保存済み ACME ウィザードドラフトおよび待機中の DNS-01 チャレンジを中止・削除します。
    /// </summary>
    public Task<bool> DeleteAcmeWizardDraftAsync(CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            "/api/v1/certificates/acme/wizard-draft",
            ct: ct);

    /// <summary>
    /// [GetAcmeVerificationProgressAsync] 指定された証明書 ID（省略時は直近ジョブ）の ACME 検証進捗情報を取得します。
    /// </summary>
    public Task<DesktopAcmeVerificationProgress?> GetAcmeVerificationProgressAsync(
        Guid? certificateId = null,
        CancellationToken ct = default)
    {
        string url = certificateId is { } cid
            ? $"/api/v1/certificates/acme/verification-progress?certificateId={cid:D}"
            : "/api/v1/certificates/acme/verification-progress";
        return SendJsonAsync<DesktopAcmeVerificationProgress>(HttpMethod.Get, url, ct: ct);
    }

    /// <summary>
    /// [ClearAcmeVerificationProgressAsync] 保持中の ACME 検証進捗情報をクリアし、実行中の場合は安全にキャンセルします。
    /// </summary>
    public Task<bool> ClearAcmeVerificationProgressAsync(
        Guid? certificateId = null,
        CancellationToken ct = default)
    {
        string url = certificateId is { } cid
            ? $"/api/v1/certificates/acme/verification-progress?certificateId={cid:D}"
            : "/api/v1/certificates/acme/verification-progress";
        return SendNoContentAsync(HttpMethod.Delete, url, ct: ct);
    }

    /// <summary>
    /// [RecheckAcmeCertificateAsync] 待機中（PendingChallenge）証明書について CA 側の認証状況を再確認し、valid なら即発行・pending ならポーリング完了を行います。
    /// </summary>
    public Task<DesktopAcmeOrderResult?> RecheckAcmeCertificateAsync(
        Guid certificateId,
        bool applyImmediately,
        CancellationToken ct = default) =>
        SendAcmeOrderLikeAsync(
            $"/api/v1/certificates/{certificateId}/acme/recheck",
            new { applyImmediately },
            ct);

    /// <summary>
    /// [CompleteAcmeDns01Async] PendingChallenge 状態の DNS-01 手動証明書について検証および発行完了を実行します。
    /// </summary>
    public Task<DesktopAcmeOrderResult?> CompleteAcmeDns01Async(Guid certificateId, bool applyImmediately, CancellationToken ct = default) =>
        SendAcmeOrderLikeAsync(
            $"/api/v1/certificates/{certificateId}/acme/complete",
            new { applyImmediately },
            ct);

    /// <summary>
    /// [RevokeCertificateAsync] ACME 証明書の失効（Revoke）および任意での再取得を実行します。
    /// </summary>
    public async Task<DesktopCertificateRevokeResult?> RevokeCertificateAsync(
        Guid certificateId,
        string reason,
        bool reissueAfterRevoke,
        bool applyAfterReissue,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        string url = $"/api/v1/certificates/{certificateId}/revoke";
        try
        {
            using JsonContent content = JsonContent.Create(new
            {
                reason,
                reissueAfterRevoke,
                applyAfterReissue,
            });
            using HttpResponseMessage resp = await SendCoreAsync(
                HttpMethod.Post,
                url,
                content,
                notifyUnauthorized: true,
                ct: ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopCertificateRevokeResult>(s_jsonOpts, ct);
        }
        catch (TimeoutException ex)
        {
            RecordAcmeTimeoutError(url, ex);
            return null;
        }
    }

    /// <summary>
    /// [ReissueCertificateAsync] 既存 ACME 証明書を新しい秘密鍵で再取得（更新）します。
    /// </summary>
    public Task<DesktopAcmeOrderResult?> ReissueCertificateAsync(Guid certificateId, bool applyAfterReissue, CancellationToken ct = default) =>
        SendAcmeOrderLikeAsync(
            $"/api/v1/certificates/{certificateId}/reissue",
            new { applyAfterReissue },
            ct);

    /// <summary>
    /// [DeleteCertificateAsync] 指定された登録済み証明書を削除します。
    /// </summary>
    public Task<bool> DeleteCertificateAsync(Guid certificateId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/certificates/{certificateId}",
            ct: ct);

    /// <summary>
    /// [SendAcmeOrderLikeAsync] 120 秒タイムアウト・切断抑止・202 Accepted 進捗捕捉・構造化エラー解析を伴う ACME 操作の共通送信処理です。
    /// </summary>
    private async Task<DesktopAcmeOrderResult?> SendAcmeOrderLikeAsync(
        string relativeUrl,
        object payload,
        CancellationToken ct)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        LastStartedAcmeProgress = null;
        try
        {
            using JsonContent content = JsonContent.Create(payload);
            using HttpResponseMessage resp = await SendCoreAsync(
                HttpMethod.Post,
                relativeUrl,
                content,
                notifyUnauthorized: true,
                ct: ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            if (resp.StatusCode == HttpStatusCode.Accepted)
            {
                LastStartedAcmeProgress = await resp.Content.ReadFromJsonAsync<DesktopAcmeVerificationProgress>(s_jsonOpts, ct);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopAcmeOrderResult>(s_jsonOpts, ct);
        }
        catch (TimeoutException ex)
        {
            RecordAcmeTimeoutError(relativeUrl, ex);
            return null;
        }
    }

    /// <summary>
    /// [RecordAcmeTimeoutError] ACME クライアント側タイムアウト時の構造化エラー情報を設定します。
    /// </summary>
    private void RecordAcmeTimeoutError(string relativeUrl, TimeoutException ex)
    {
        LastAcmeError = new DesktopAcmeOperationError(
            ex.Message,
            ex.Message,
            AcmeErrorType: "local:client-timeout",
            AcmeErrorDetail: ex.Message,
            DiagnosticLogs: [$"[Desktop] POST {relativeUrl} が 120 秒でタイムアウトしました。サーバーは稼働中です。"]);
        LastErrorMessage = ex.Message;
    }
}

