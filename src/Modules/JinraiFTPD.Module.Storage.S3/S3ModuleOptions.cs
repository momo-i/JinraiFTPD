// ============================================================================
// ファイル名 : S3ModuleOptions.cs
// 機能概要   : S3 互換ストレージモジュール（Modules:jinrai.storage.s3:Settings）の既定設定オプションおよび妥当性検証ロジックを定義します。
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

namespace JinraiFTPD.Module.Storage.S3;

/// <summary>
/// [S3ModuleOptions] <c>Modules:jinrai.storage.s3:Settings</c> からバインドされる S3 モジュール全体の既定動作オプションを表します。
/// </summary>
public sealed class S3ModuleOptions
{
    /// <summary>既定の AWS リージョン名。</summary>
    public const string DefaultRegionValue = "us-east-1";

    /// <summary>HTTP リクエストタイムアウトの最小値（秒）。</summary>
    public const int MinTimeoutSeconds = 5;

    /// <summary>HTTP リクエストタイムアウトの最大値（秒）。</summary>
    public const int MaxTimeoutSeconds = 600;

    /// <summary>HTTP リクエストタイムアウトの既定値（秒）。</summary>
    public const int DefaultTimeoutSeconds = 60;

    /// <summary>マルチパートアップロード切り替え閾値の既定値（16 MiB）。</summary>
    public const long DefaultMultipartThresholdBytes = 16L * 1024 * 1024;

    /// <summary>S3 マルチパートアップロードの最小パートサイズ（5 MiB）。</summary>
    public const long MinMultipartPartSizeBytes = 5L * 1024 * 1024;

    /// <summary>マルチパートパートサイズの既定値（8 MiB）。</summary>
    public const long DefaultMultipartPartSizeBytes = 8L * 1024 * 1024;

    /// <summary>ディレクトリリネーム時の最大オブジェクト数の既定値。</summary>
    public const int DefaultMaxRenameObjects = 1_000;

    /// <summary>ディレクトリリネーム時の最大オブジェクト数の許容上限。</summary>
    public const int MaxAllowedRenameObjects = 100_000;

    /// <summary>既定の S3 互換エンドポイント URL（任意）。</summary>
    public string? DefaultEndpoint { get; set; }

    /// <summary>既定のリージョン識別子（既定値：<c>us-east-1</c>）。</summary>
    public string DefaultRegion { get; set; } = DefaultRegionValue;

    /// <summary>既定のアクセスキー ID（任意）。</summary>
    public string? DefaultAccessKeyId { get; set; }

    /// <summary>既定のシークレットアクセスキー（任意・管理 API では自動マスク対象）。</summary>
    public string? DefaultSecretAccessKey { get; set; }

    /// <summary>既定で Path-Style URL を使用するかどうか（MinIO 等の S3 互換環境向けに既定 <see langword="true"/>）。</summary>
    public bool DefaultForcePathStyle { get; set; } = true;

    /// <summary>HTTP 通信タイムアウト時間（秒、5〜600）。</summary>
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>マルチパートアップロードへ切り替える最小ファイルサイズ（バイト）。</summary>
    public long MultipartThresholdBytes { get; set; } = DefaultMultipartThresholdBytes;

    /// <summary>マルチパートアップロードの 1 パートあたりサイズ（バイト、5 MiB 以上）。</summary>
    public long MultipartPartSizeBytes { get; set; } = DefaultMultipartPartSizeBytes;

    /// <summary>ディレクトリリネーム時に処理可能な最大オブジェクト数。</summary>
    public int MaxRenameObjects { get; set; } = DefaultMaxRenameObjects;

    /// <summary>単体テスト向けに 5 MiB 未満のパートサイズを許可する内部フラグ（本番では常に <see langword="false"/>）。</summary>
    internal bool AllowSmallPartSizeForTesting { get; set; }

    /// <summary>
    /// [GetEffectiveTimeoutSeconds] 妥当範囲（5〜600 秒）へクランプされた HTTP タイムアウト秒数を返します。
    /// </summary>
    public int GetEffectiveTimeoutSeconds() =>
        Math.Clamp(TimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds);

    /// <summary>
    /// [GetEffectiveMultipartThresholdBytes] 実効のマルチパートアップロード開始閾値（バイト）を返します。
    /// </summary>
    public long GetEffectiveMultipartThresholdBytes() =>
        MultipartThresholdBytes > 0 ? MultipartThresholdBytes : DefaultMultipartThresholdBytes;

    /// <summary>
    /// [GetEffectiveMultipartPartSizeBytes] 実効のマルチパートパートサイズ（バイト、通常は 5 MiB 以上）を返します。
    /// </summary>
    public long GetEffectiveMultipartPartSizeBytes()
    {
        long minPart = AllowSmallPartSizeForTesting ? 1024L : MinMultipartPartSizeBytes;
        return Math.Max(minPart, MultipartPartSizeBytes);
    }

    /// <summary>
    /// [GetEffectiveMaxRenameObjects] 実効のディレクトリリネーム最大オブジェクト数を返します。
    /// </summary>
    public int GetEffectiveMaxRenameObjects() =>
        Math.Clamp(MaxRenameObjects, 1, MaxAllowedRenameObjects);

    /// <summary>
    /// [TryValidate] オプション設定値全体の妥当性を検証し、不正項目がある場合は日本語エラー一覧を返します。
    /// </summary>
    /// <param name="errors">検出されたエラーメッセージ一覧。</param>
    /// <returns>すべての設定値が妥当である場合は <see langword="true"/>。</returns>
    public bool TryValidate(out IReadOnlyList<string> errors)
    {
        var list = new List<string>();

        if (!string.IsNullOrWhiteSpace(DefaultEndpoint))
        {
            if (!TryValidateEndpointUri(DefaultEndpoint, out _, out string? epError))
            {
                list.Add($"DefaultEndpoint: {epError}");
            }
        }

        if (!IsValidRegion(DefaultRegion))
        {
            list.Add("DefaultRegion は空白や制御文字を含まない有効なリージョン名を指定してください。");
        }

        bool hasKeyId = !string.IsNullOrWhiteSpace(DefaultAccessKeyId);
        bool hasSecret = !string.IsNullOrWhiteSpace(DefaultSecretAccessKey);
        if (hasKeyId != hasSecret)
        {
            list.Add("DefaultAccessKeyId と DefaultSecretAccessKey は両方指定するか、両方空にしてください。");
        }

        if (TimeoutSeconds < MinTimeoutSeconds || TimeoutSeconds > MaxTimeoutSeconds)
        {
            list.Add($"TimeoutSeconds は {MinTimeoutSeconds}〜{MaxTimeoutSeconds} の整数で指定してください。");
        }

        if (MultipartThresholdBytes <= 0)
        {
            list.Add("MultipartThresholdBytes は 1 以上の整数で指定してください。");
        }

        long minPart = AllowSmallPartSizeForTesting ? 1024L : MinMultipartPartSizeBytes;
        if (MultipartPartSizeBytes < minPart)
        {
            list.Add($"MultipartPartSizeBytes は S3 仕様の最小パート長である {minPart} バイト(5 MiB)以上を指定してください。");
        }

        if (MaxRenameObjects < 1 || MaxRenameObjects > MaxAllowedRenameObjects)
        {
            list.Add($"MaxRenameObjects は 1〜{MaxAllowedRenameObjects} の整数で指定してください。");
        }

        errors = list;
        return list.Count == 0;
    }

    /// <summary>
    /// [Validate] オプション設定値を検証し、不正な場合は <see cref="InvalidOperationException"/> を送出します。
    /// </summary>
    /// <exception cref="InvalidOperationException">設定値に不備がある場合に送出されます。</exception>
    public void Validate()
    {
        if (!TryValidate(out IReadOnlyList<string> errors))
        {
            throw new InvalidOperationException(string.Join(" / ", errors));
        }
    }

    internal static bool TryValidateEndpointUri(string? rawEndpoint, out Uri? uri, out string? error)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawEndpoint))
        {
            error = "S3 エンドポイント URL を指定してください。";
            return false;
        }

        string trimmed = rawEndpoint.Trim();
        if (ContainsControlChars(trimmed))
        {
            error = "エンドポイント URL に制御文字を含めることはできません。";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            error = "エンドポイント URL は有効な絶対 URI（例：https://s3.ap-northeast-1.amazonaws.com）で指定してください。";
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "エンドポイント URL のスキームは http または https のみ許可されています。";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "エンドポイント URL にユーザー名やパスワード(userinfo)を含めることはできません。";
            return false;
        }

        uri = parsed;
        error = null;
        return true;
    }

    internal static bool IsValidRegion(string? region)
    {
        if (string.IsNullOrWhiteSpace(region))
        {
            return false;
        }

        string trimmed = region.Trim();
        foreach (char c in trimmed)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ContainsControlChars(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }
}

