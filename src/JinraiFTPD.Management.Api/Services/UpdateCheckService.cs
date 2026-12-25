// ============================================================================
// ファイル名 : UpdateCheckService.cs
// 機能概要   : GitHub Releases 最新版 API を参照し、ETag キャッシュ・クールダウン・安全フォールバック付きで更新状態を提供するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-26
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [UpdateCheckOptions] <see cref="UpdateCheckService"/> および <see cref="UpdateCheckBackgroundService"/> の動作オプションです。
/// </summary>
/// <param name="ApiUrl">確認先 GitHub Releases API URL（テスト時はモック URL へ差し替え可能）。</param>
/// <param name="HttpTimeout">HTTP 通信タイムアウト（未指定時は 10 秒）。</param>
/// <param name="ManualCheckCooldown">手動チェック連打防止クールダウン（未指定時は 60 秒）。</param>
/// <param name="InitialStartupDelay">ホスト起動後の初回定期チェック待機時間（未指定時は 8 秒）。</param>
/// <param name="DevelopmentSimulatedCurrentVersion">
/// Development 環境限定で現在バージョンを一時上書きする検証用 SemVer（<c>IHostEnvironment.IsDevelopment()</c> が <see langword="true"/> の場合のみ有効。Production では完全無視）。
/// </param>
public sealed record UpdateCheckOptions(
    string ApiUrl = UpdateVersionComparer.DefaultReleasesApiUrl,
    TimeSpan HttpTimeout = default,
    TimeSpan ManualCheckCooldown = default,
    TimeSpan InitialStartupDelay = default,
    string? DevelopmentSimulatedCurrentVersion = null)
{
    /// <summary>Development 環境限定の検証用現在バージョン上書き設定キー。</summary>
    public const string DevelopmentSimulatedCurrentVersionConfigKey = "UpdateCheck:DevelopmentSimulatedCurrentVersion";

    /// <summary>有効な HTTP タイムアウトを取得します。</summary>
    public TimeSpan EffectiveHttpTimeout => HttpTimeout > TimeSpan.Zero ? HttpTimeout : TimeSpan.FromSeconds(10);

    /// <summary>有効な手動チェッククールダウンを取得します。</summary>
    public TimeSpan EffectiveManualCooldown => ManualCheckCooldown >= TimeSpan.Zero ? ManualCheckCooldown : TimeSpan.FromSeconds(60);

    /// <summary>有効な初回起動待機時間を取得します。</summary>
    public TimeSpan EffectiveInitialStartupDelay => InitialStartupDelay > TimeSpan.Zero ? InitialStartupDelay : TimeSpan.FromSeconds(8);
}

/// <summary>
/// [UpdateCheckService] GitHub Releases と連携して最新バージョン確認・設定永続化・状態スナップショット管理を行います。
/// </summary>
public sealed class UpdateCheckService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UpdateCheckService> _logger;
    private readonly UpdateCheckOptions _options;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private readonly object _stateLock = new();
    private readonly string _currentVersion;

    private bool _settingsLoaded;
    private UpdateCheckSettings _settings = new();
    private string? _lastEtag;
    private string? _latestVersion;
    private bool _updateAvailable;
    private string? _releaseName;
    private string _releaseUrl = UpdateVersionComparer.DefaultReleasesPageUrl;
    private string? _releaseNotesSummary;
    private DateTimeOffset? _publishedAtUtc;
    private DateTimeOffset? _lastCheckedAtUtc;
    private string _status = UpdateCheckStatuses.Idle;
    private string? _lastError;

    /// <summary>
    /// [UpdateCheckService] 新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="scopeFactory">設定永続化（DB）アクセス用のスコープファクトリ。</param>
    /// <param name="timeProvider">時刻取得用プロバイダー。</param>
    /// <param name="logger">ログ出力用ロガー。</param>
    /// <param name="runtimeInfo">ホスト起動時メタデータ（現在バージョン取得に使用・任意）。</param>
    /// <param name="options">エンドポイントや待機時間のオプション（任意）。</param>
    /// <param name="httpMessageHandler">テスト用の差し替え HTTP ハンドラ（任意）。</param>
    /// <param name="hostEnvironment">実行環境情報（Development 限定の現在バージョン上書き判定に使用・任意）。</param>
    /// <param name="configuration">アプリケーション構成（Development 限定の検証用バージョン読取に使用・任意）。</param>
    public UpdateCheckService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<UpdateCheckService> logger,
        ManagementHostRuntimeInfo? runtimeInfo = null,
        UpdateCheckOptions? options = null,
        HttpMessageHandler? httpMessageHandler = null,
        IHostEnvironment? hostEnvironment = null,
        IConfiguration? configuration = null)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
        _options = options ?? new UpdateCheckOptions();

        string resolvedVersion = !string.IsNullOrWhiteSpace(runtimeInfo?.HostVersion)
            ? runtimeInfo.HostVersion
            : AppVersionInfo.Resolve(Assembly.GetEntryAssembly() ?? typeof(UpdateCheckService).Assembly);
        string normalized = UpdateVersionComparer.NormalizeVersionTag(resolvedVersion);
        string actualCurrentVersion = string.IsNullOrEmpty(normalized) ? AppVersionInfo.UnknownVersionFallback : normalized;
        _currentVersion = actualCurrentVersion;

        if (hostEnvironment?.IsDevelopment() == true)
        {
            string? simulatedRaw = !string.IsNullOrWhiteSpace(_options.DevelopmentSimulatedCurrentVersion)
                ? _options.DevelopmentSimulatedCurrentVersion
                : configuration?[UpdateCheckOptions.DevelopmentSimulatedCurrentVersionConfigKey];
            if (!string.IsNullOrWhiteSpace(simulatedRaw))
            {
                string normalizedSimulated = UpdateVersionComparer.NormalizeVersionTag(simulatedRaw);
                if (UpdateVersionComparer.TryParseSemVer(normalizedSimulated, out _))
                {
                    _currentVersion = normalizedSimulated;
                    _logger.LogInformation(
                        "Development mode: UpdateCheckService CurrentVersion is overridden to simulated version '{SimulatedVersion}' (actual: '{ActualVersion}').",
                        _currentVersion,
                        actualCurrentVersion);
                }
                else
                {
                    _logger.LogWarning(
                        "Development mode: Ignored invalid UpdateCheck:DevelopmentSimulatedCurrentVersion value '{SimulatedRaw}'. Using actual version '{ActualVersion}'.",
                        simulatedRaw,
                        actualCurrentVersion);
                }
            }
        }

        bool ownsHandler = httpMessageHandler is null;
        HttpMessageHandler handler = httpMessageHandler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
        };
        _httpClient = new HttpClient(handler, disposeHandler: ownsHandler)
        {
            Timeout = _options.EffectiveHttpTimeout,
        };
    }

    /// <summary>構成済みの初回起動待機時間を取得します。</summary>
    public TimeSpan InitialStartupDelay => _options.EffectiveInitialStartupDelay;

    /// <summary>
    /// [GetStatusAsync] 永続設定を読み込んだ上で現在のアップデート確認状態スナップショットを返します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>不変の <see cref="UpdateStatusResponse"/>。</returns>
    public async Task<UpdateStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        await EnsureSettingsLoadedAsync(ct);
        return BuildSnapshot();
    }

    /// <summary>
    /// [GetCurrentSettingsAsync] 永続設定を読み込んだ上で現在の確認設定（有効有無・間隔）を返します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>正規化済みの <see cref="UpdateCheckSettings"/>。</returns>
    public async Task<UpdateCheckSettings> GetCurrentSettingsAsync(CancellationToken ct = default)
    {
        await EnsureSettingsLoadedAsync(ct);
        lock (_stateLock)
        {
            return _settings;
        }
    }

    /// <summary>
    /// [UpdateSettingsAsync] アップデート確認設定を検証・永続化し、反映後の状態スナップショットを返します。
    /// </summary>
    /// <param name="enabled">有効化フラグ。</param>
    /// <param name="checkIntervalHours">確認間隔（1〜168 時間）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後の <see cref="UpdateStatusResponse"/>。</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="checkIntervalHours"/> が 1〜168 の範囲外の場合。</exception>
    public async Task<UpdateStatusResponse> UpdateSettingsAsync(
        bool enabled,
        int checkIntervalHours,
        CancellationToken ct = default)
    {
        if (checkIntervalHours is < UpdateCheckSettings.MinIntervalHours or > UpdateCheckSettings.MaxIntervalHours)
        {
            throw new ArgumentOutOfRangeException(
                nameof(checkIntervalHours),
                checkIntervalHours,
                $"確認間隔は {UpdateCheckSettings.MinIntervalHours}〜{UpdateCheckSettings.MaxIntervalHours} 時間の範囲で指定してください。");
        }

        await EnsureSettingsLoadedAsync(ct);
        UpdateCheckSettings next;
        lock (_stateLock)
        {
            next = (_settings with
            {
                Enabled = enabled,
                CheckIntervalHours = checkIntervalHours,
            }).Normalize();
        }

        await PersistSettingsAsync(next, ct);

        lock (_stateLock)
        {
            _settings = next;
            _settingsLoaded = true;
            if (!next.Enabled)
            {
                _status = UpdateCheckStatuses.Disabled;
                _updateAvailable = false;
                _lastError = null;
            }
            else if (_status == UpdateCheckStatuses.Disabled)
            {
                _lastError = null;
                if (!string.IsNullOrWhiteSpace(_latestVersion))
                {
                    _updateAvailable = UpdateVersionComparer.IsNewerVersion(_currentVersion, _latestVersion);
                    _status = _updateAvailable ? UpdateCheckStatuses.UpdateAvailable : UpdateCheckStatuses.UpToDate;
                }
                else
                {
                    _updateAvailable = false;
                    _status = UpdateCheckStatuses.Idle;
                }
            }
        }

        return BuildSnapshot();
    }

    /// <summary>
    /// [UpdateNotificationPreferenceAsync] アップデート通知のスキップ／スヌーズ／解除設定を更新・永続化し、最新スナップショットを返します。
    /// </summary>
    /// <param name="action">操作種別（<c>skip</c> / <c>snooze</c> / <c>clear</c>）。</param>
    /// <param name="version">対象バージョン（省略時は検出済みの最新バージョン）。</param>
    /// <param name="snoozeDays">スヌーズ日数（<c>snooze</c> 時は 1〜90 日）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後の <see cref="UpdateStatusResponse"/>。</returns>
    public async Task<UpdateStatusResponse> UpdateNotificationPreferenceAsync(
        string? action,
        string? version,
        int? snoozeDays,
        CancellationToken ct = default)
    {
        string normalizedAction = action?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedAction is not UpdateNotificationPreferenceActions.Skip
            and not UpdateNotificationPreferenceActions.Snooze
            and not UpdateNotificationPreferenceActions.Clear)
        {
            throw new ArgumentException("action は skip / snooze / clear のいずれかを指定してください。", nameof(action));
        }

        await EnsureSettingsLoadedAsync(ct);

        UpdateCheckSettings current;
        string? detectedLatest;
        lock (_stateLock)
        {
            current = _settings;
            detectedLatest = _latestVersion;
        }

        UpdateCheckSettings next;
        switch (normalizedAction)
        {
            case UpdateNotificationPreferenceActions.Skip:
            {
                string targetVer = UpdateVersionComparer.NormalizeVersionTag(
                    string.IsNullOrWhiteSpace(version) ? detectedLatest : version);
                if (!UpdateVersionComparer.TryParseSemVer(targetVer, out _))
                {
                    throw new ArgumentException("スキップ対象の有効なバージョンを指定できませんでした。", nameof(version));
                }

                next = (current with
                {
                    SkippedVersion = targetVer,
                    SnoozedUntilUtc = null,
                    SnoozedVersion = null,
                }).Normalize();
                break;
            }
            case UpdateNotificationPreferenceActions.Snooze:
            {
                if (!snoozeDays.HasValue
                    || snoozeDays.Value < UpdateCheckSettings.MinSnoozeDays
                    || snoozeDays.Value > UpdateCheckSettings.MaxSnoozeDays)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(snoozeDays),
                        snoozeDays,
                        $"snoozeDays は {UpdateCheckSettings.MinSnoozeDays}〜{UpdateCheckSettings.MaxSnoozeDays} 日の範囲で指定してください。");
                }

                string? rawSnoozeVer = string.IsNullOrWhiteSpace(version) ? detectedLatest : version;
                string normalizedSnoozeVer = UpdateVersionComparer.NormalizeVersionTag(rawSnoozeVer);
                string? validSnoozeVer = UpdateVersionComparer.TryParseSemVer(normalizedSnoozeVer, out _)
                    ? normalizedSnoozeVer
                    : null;

                DateTimeOffset snoozedUntil = _timeProvider.GetUtcNow().AddDays(snoozeDays.Value);
                next = (current with
                {
                    SkippedVersion = null,
                    SnoozedUntilUtc = snoozedUntil,
                    SnoozedVersion = validSnoozeVer,
                }).Normalize();
                break;
            }
            default:
                next = (current with
                {
                    SkippedVersion = null,
                    SnoozedUntilUtc = null,
                    SnoozedVersion = null,
                }).Normalize();
                break;
        }

        await PersistSettingsAsync(next, ct);

        lock (_stateLock)
        {
            _settings = next;
            _settingsLoaded = true;
        }

        return BuildSnapshot();
    }

    private async Task PersistSettingsAsync(UpdateCheckSettings next, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(next, JsonOptions);
        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        SettingEntity? entity = await db.Settings.FirstOrDefaultAsync(s => s.Key == UpdateCheckSettings.SettingsKey, ct);
        if (entity is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = UpdateCheckSettings.SettingsKey,
                Value = json,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            entity.Value = json;
            entity.Generation++;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// [CheckForUpdatesAsync] GitHub Releases 最新版 API を問い合わせ、更新状態スナップショットを更新して返します。
    /// </summary>
    /// <param name="isManual">管理者操作による手動チェックの場合は <see langword="true"/>（60 秒クールダウンを適用）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>確認後（または抑止・キャッシュ時）の <see cref="UpdateStatusResponse"/>。</returns>
    public async Task<UpdateStatusResponse> CheckForUpdatesAsync(bool isManual, CancellationToken ct = default)
    {
        await EnsureSettingsLoadedAsync(ct);

        UpdateCheckSettings currentSettings;
        DateTimeOffset? lastChecked;
        lock (_stateLock)
        {
            currentSettings = _settings;
            lastChecked = _lastCheckedAtUtc;
        }

        if (!currentSettings.Enabled)
        {
            lock (_stateLock)
            {
                _status = UpdateCheckStatuses.Disabled;
                _updateAvailable = false;
                _lastError = null;
            }

            return BuildSnapshot();
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        TimeSpan cooldown = _options.ManualCheckCooldown > TimeSpan.Zero
            ? _options.ManualCheckCooldown
            : (_options.ManualCheckCooldown == TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromSeconds(60));
        if (isManual && cooldown > TimeSpan.Zero && lastChecked.HasValue && (now - lastChecked.Value) < cooldown)
        {
            return BuildSnapshot();
        }

        if (!await _checkGate.WaitAsync(0, ct))
        {
            return BuildSnapshot();
        }

        try
        {
            // 排他獲得後に再チェックし、直前完了した別実行結果を再利用
            now = _timeProvider.GetUtcNow();
            string? etagToSend;
            lock (_stateLock)
            {
                if (!_settings.Enabled)
                {
                    _status = UpdateCheckStatuses.Disabled;
                    _updateAvailable = false;
                    _lastError = null;
                    return BuildSnapshot();
                }

                if (isManual && cooldown > TimeSpan.Zero && _lastCheckedAtUtc.HasValue && (now - _lastCheckedAtUtc.Value) < cooldown)
                {
                    return BuildSnapshot();
                }

                etagToSend = _lastEtag;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, _options.ApiUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.TryAddWithoutValidation("User-Agent", $"JinraiFTPD/{_currentVersion}");
            if (!string.IsNullOrWhiteSpace(etagToSend))
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", etagToSend);
            }

            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
            DateTimeOffset checkedAt = _timeProvider.GetUtcNow();

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                lock (_stateLock)
                {
                    _lastCheckedAtUtc = checkedAt;
                    _lastError = null;
                    if (!string.IsNullOrWhiteSpace(_latestVersion))
                    {
                        _updateAvailable = UpdateVersionComparer.IsNewerVersion(_currentVersion, _latestVersion);
                        _status = _updateAvailable ? UpdateCheckStatuses.UpdateAvailable : UpdateCheckStatuses.UpToDate;
                    }
                    else
                    {
                        _status = UpdateCheckStatuses.UpToDate;
                    }
                }

                return BuildSnapshot();
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                RecordError(
                    checkedAt,
                    $"GitHub API のレート制限により確認を一時スキップしました(HTTP {(int)response.StatusCode})。");
                return BuildSnapshot();
            }

            if (!response.IsSuccessStatusCode)
            {
                RecordError(
                    checkedAt,
                    $"GitHub Releases API がエラー応答を返しました(HTTP {(int)response.StatusCode})。");
                return BuildSnapshot();
            }

            string payload = await response.Content.ReadAsStringAsync(ct);
            using JsonDocument doc = JsonDocument.Parse(payload);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                RecordError(checkedAt, "GitHub Releases 応答の JSON 形式が不正です。");
                return BuildSnapshot();
            }

            string? rawTag = TryGetJsonString(root, "tag_name");
            string normalizedLatest = UpdateVersionComparer.NormalizeVersionTag(rawTag);
            if (!UpdateVersionComparer.TryParseSemVer(normalizedLatest, out _))
            {
                RecordError(checkedAt, "GitHub Releases 応答に有効なバージョンタグが含まれていません。");
                return BuildSnapshot();
            }

            string? releaseName = TryGetJsonString(root, "name");
            string safeUrl = UpdateVersionComparer.SanitizeReleaseUrl(TryGetJsonString(root, "html_url"));
            string? notes = UpdateVersionComparer.TruncateReleaseNotes(TryGetJsonString(root, "body"));
            DateTimeOffset? publishedAt = TryGetJsonDateTimeOffset(root, "published_at");
            string? responseEtag = response.Headers.ETag?.ToString();
            bool hasUpdate = UpdateVersionComparer.IsNewerVersion(_currentVersion, normalizedLatest);

            lock (_stateLock)
            {
                _latestVersion = normalizedLatest;
                _updateAvailable = hasUpdate;
                _releaseName = string.IsNullOrWhiteSpace(releaseName) ? $"v{normalizedLatest}" : releaseName.Trim();
                _releaseUrl = safeUrl;
                _releaseNotesSummary = notes;
                _publishedAtUtc = publishedAt;
                _lastCheckedAtUtc = checkedAt;
                _lastEtag = string.IsNullOrWhiteSpace(responseEtag) ? _lastEtag : responseEtag;
                _status = hasUpdate ? UpdateCheckStatuses.UpdateAvailable : UpdateCheckStatuses.UpToDate;
                _lastError = null;
            }

            return BuildSnapshot();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            RecordError(_timeProvider.GetUtcNow(), "GitHub Releases への接続がタイムアウトしました。");
            return BuildSnapshot();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Update check HTTP request failed: {Message}", ex.Message);
            RecordError(_timeProvider.GetUtcNow(), "ネットワークエラーまたは DNS 解決失敗により更新確認できませんでした。");
            return BuildSnapshot();
        }
        catch (JsonException ex)
        {
            _logger.LogWarning("Update check JSON parse failed: {Message}", ex.Message);
            RecordError(_timeProvider.GetUtcNow(), "GitHub Releases 応答の JSON 解析に失敗しました。");
            return BuildSnapshot();
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Update check failed unexpectedly: {Message}", ex.Message);
            RecordError(_timeProvider.GetUtcNow(), "アップデート確認処理中に予期しないエラーが発生しました。");
            return BuildSnapshot();
        }
        finally
        {
            _checkGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _httpClient.Dispose();
        _checkGate.Dispose();
    }

    private async Task EnsureSettingsLoadedAsync(CancellationToken ct)
    {
        lock (_stateLock)
        {
            if (_settingsLoaded)
            {
                return;
            }
        }

        UpdateCheckSettings loaded = new();
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SettingEntity? entity = await db.Settings
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == UpdateCheckSettings.SettingsKey, ct);
            if (entity is not null && !string.IsNullOrWhiteSpace(entity.Value))
            {
                UpdateCheckSettings? parsed = JsonSerializer.Deserialize<UpdateCheckSettings>(entity.Value, JsonOptions);
                if (parsed is not null)
                {
                    loaded = parsed.Normalize();
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to load update check settings from DB; using defaults. {Message}", ex.Message);
        }

        lock (_stateLock)
        {
            if (!_settingsLoaded)
            {
                _settings = loaded;
                _settingsLoaded = true;
                if (!loaded.Enabled)
                {
                    _status = UpdateCheckStatuses.Disabled;
                    _updateAvailable = false;
                }
            }
        }
    }

    private void RecordError(DateTimeOffset checkedAt, string message)
    {
        lock (_stateLock)
        {
            _lastCheckedAtUtc = checkedAt;
            _status = UpdateCheckStatuses.Error;
            _lastError = message;
        }
    }

    private UpdateStatusResponse BuildSnapshot()
    {
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        lock (_stateLock)
        {
            bool isSkipped = _updateAvailable
                && !string.IsNullOrWhiteSpace(_latestVersion)
                && !string.IsNullOrWhiteSpace(_settings.SkippedVersion)
                && UpdateVersionComparer.IsSameVersion(_latestVersion, _settings.SkippedVersion);

            bool isSnoozed = _updateAvailable
                && _settings.SnoozedUntilUtc.HasValue
                && _settings.SnoozedUntilUtc.Value > nowUtc
                && (string.IsNullOrWhiteSpace(_settings.SnoozedVersion)
                    || (!string.IsNullOrWhiteSpace(_latestVersion)
                        && !UpdateVersionComparer.IsNewerVersion(_settings.SnoozedVersion, _latestVersion)));

            bool shouldShowBanner = _updateAvailable && !isSkipped && !isSnoozed;

            return new UpdateStatusResponse(
                CurrentVersion: _currentVersion,
                LatestVersion: _latestVersion,
                UpdateAvailable: _updateAvailable,
                ReleaseName: _releaseName,
                ReleaseUrl: _releaseUrl,
                ReleaseNotesSummary: _releaseNotesSummary,
                PublishedAtUtc: _publishedAtUtc,
                LastCheckedAtUtc: _lastCheckedAtUtc,
                Enabled: _settings.Enabled,
                CheckIntervalHours: _settings.CheckIntervalHours,
                Status: _status,
                LastError: _lastError,
                SkippedVersion: _settings.SkippedVersion,
                SnoozedUntilUtc: _settings.SnoozedUntilUtc,
                IsSkipped: isSkipped,
                IsSnoozed: isSnoozed,
                ShouldShowBanner: shouldShowBanner);
        }
    }

    private static string? TryGetJsonString(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement el) && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }

    private static DateTimeOffset? TryGetJsonDateTimeOffset(JsonElement obj, string propertyName)
    {
        string? raw = TryGetJsonString(obj, propertyName);
        if (!string.IsNullOrWhiteSpace(raw)
            && DateTimeOffset.TryParse(raw, out DateTimeOffset parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }
}

