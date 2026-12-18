// ============================================================================
// ファイル名 : ClamAvOptions.cs
// 機能概要   : ClamAV (clamd) 連携モジュールの設定モデル・クランプおよび検証ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using JinraiFTPD.Contracts.Hooks;

namespace JinraiFTPD.Module.Security.ClamAv;

/// <summary>
/// [ClamAvOptions] ClamAV ウイルススキャンモジュール（<c>Modules:jinrai.security.clamav:Settings</c>）の設定オプションを表します。
/// </summary>
public sealed class ClamAvOptions
{
    /// <summary>TCP 接続時の既定ホスト名。</summary>
    public const string DefaultHost = "127.0.0.1";

    /// <summary>TCP 接続時の既定ポート番号。</summary>
    public const int DefaultPort = 3310;

    /// <summary>TCP ポート番号の最小許容値。</summary>
    public const int MinPort = 1;

    /// <summary>TCP ポート番号の最大許容値。</summary>
    public const int MaxPort = 65_535;

    /// <summary>スキャン・疎通確認の既定タイムアウト時間（秒）。</summary>
    public const int DefaultTimeoutSeconds = 30;

    /// <summary>タイムアウト秒数の最小許容値。</summary>
    public const int MinTimeoutSeconds = 1;

    /// <summary>タイムアウト秒数の最大許容値。</summary>
    public const int MaxTimeoutSeconds = 300;

    /// <summary>既定の最大スキャン対象ファイルサイズ（25 MiB）。</summary>
    public const long DefaultMaxScanSizeBytes = 26_214_400L;

    /// <summary>zINSTREAM チャンク送信の既定バッファサイズ（64 KiB）。</summary>
    public const int DefaultChunkSizeBytes = 65_536;

    /// <summary>zINSTREAM チャンクサイズの最小許容値（4 KiB）。</summary>
    public const int MinChunkSizeBytes = 4_096;

    /// <summary>zINSTREAM チャンクサイズの最大許容値（1 MiB）。</summary>
    public const int MaxChunkSizeBytes = 1_048_576;

    /// <summary>
    /// [Host] TCP 接続先 <c>clamd</c> ホスト名または IP アドレスを取得または設定します（既定値: <c>127.0.0.1</c>）。
    /// </summary>
    public string Host { get; set; } = DefaultHost;

    /// <summary>
    /// [Port] TCP 接続先 <c>clamd</c> ポート番号を取得または設定します（既定値: <c>3310</c>）。
    /// </summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>
    /// [UnixSocketPath] Unix Domain Socket 接続先パスを取得または設定します（指定時は TCP より優先）。
    /// </summary>
    public string? UnixSocketPath { get; set; }

    /// <summary>
    /// [TimeoutSeconds] <c>clamd</c> 通信タイムアウト（秒）を取得または設定します（既定値: <c>30</c>）。
    /// </summary>
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>
    /// [FailurePolicy] <c>clamd</c> 障害・エラー・タイムアウト発生時のフォールバック方針を取得または設定します（既定値: <see cref="HookFailurePolicy.FailClose"/>）。
    /// </summary>
    public HookFailurePolicy FailurePolicy { get; set; } = HookFailurePolicy.FailClose;

    /// <summary>
    /// [MaxScanSizeBytes] スキャン対象とする最大ファイルサイズ（バイト単位）を取得または設定します（既定値: 25 MiB）。
    /// </summary>
    public long MaxScanSizeBytes { get; set; } = DefaultMaxScanSizeBytes;

    /// <summary>
    /// [MaxScanSizePolicy] <see cref="MaxScanSizeBytes"/> 超過時の挙動を取得または設定します（既定値: <see cref="HookFailurePolicy.FailClose"/>）。
    /// </summary>
    public HookFailurePolicy MaxScanSizePolicy { get; set; } = HookFailurePolicy.FailClose;

    /// <summary>
    /// [ChunkSizeBytes] <c>zINSTREAM</c> 送信時のチャンクサイズ（バイト単位）を取得または設定します（既定値: 64 KiB）。
    /// </summary>
    public int ChunkSizeBytes { get; set; } = DefaultChunkSizeBytes;

    /// <summary>
    /// [UseUnixSocket] Unix Domain Socket による接続を使用するかどうかを取得します。
    /// </summary>
    public bool UseUnixSocket => !string.IsNullOrWhiteSpace(UnixSocketPath);

    /// <summary>
    /// [GetEndpointType] 現在の設定で有効な接続種別識別文字列（<c>UnixSocket</c> または <c>Tcp</c>）を返します。
    /// </summary>
    /// <returns>接続種別識別文字列。</returns>
    public string GetEndpointType() => UseUnixSocket ? "UnixSocket" : "Tcp";

    /// <summary>
    /// [GetEffectiveTimeoutSeconds] 有効範囲（1〜300 秒）へクランプされたタイムアウト秒数を返します。
    /// </summary>
    /// <returns>正規化後のタイムアウト秒数。</returns>
    /// <remarks>
    /// 注意点：0 以下の値が指定された場合は既定値（30 秒）へフォールバックします。
    /// </remarks>
    public int GetEffectiveTimeoutSeconds()
    {
        return TimeoutSeconds <= 0
            ? DefaultTimeoutSeconds
            : Math.Clamp(TimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    /// <summary>
    /// [GetEffectiveTimeout] 正規化されたタイムアウト時間を <see cref="TimeSpan"/> として返します。
    /// </summary>
    /// <returns>正規化済みの <see cref="TimeSpan"/>。</returns>
    public TimeSpan GetEffectiveTimeout() => TimeSpan.FromSeconds(GetEffectiveTimeoutSeconds());

    /// <summary>
    /// [GetEffectiveChunkSizeBytes] 安全範囲（4 KiB〜1 MiB）へクランプされたチャンクサイズを返します。
    /// </summary>
    /// <returns>正規化後のチャンクサイズ（バイト単位）。</returns>
    /// <remarks>
    /// 注意点：0 以下の値が指定された場合は既定値（64 KiB）へフォールバックします。
    /// </remarks>
    public int GetEffectiveChunkSizeBytes()
    {
        return ChunkSizeBytes <= 0
            ? DefaultChunkSizeBytes
            : Math.Clamp(ChunkSizeBytes, MinChunkSizeBytes, MaxChunkSizeBytes);
    }

    /// <summary>
    /// [GetEffectiveMaxScanSizeBytes] 有効な最大スキャンサイズ（バイト単位）を返します。
    /// </summary>
    /// <returns>正の最大スキャンサイズ。</returns>
    public long GetEffectiveMaxScanSizeBytes()
    {
        return MaxScanSizeBytes <= 0 ? DefaultMaxScanSizeBytes : MaxScanSizeBytes;
    }

    /// <summary>
    /// [TryValidate] 現在のオプション設定が有効であるかを検証します。
    /// </summary>
    /// <param name="errorMessage">検証失敗時のエラーメッセージ（成功時は <see langword="null"/>）。</param>
    /// <returns>設定が有効な場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：不正な接続先・ポート・サイズ上限・列挙値を明確に検知します。
    /// </remarks>
    public bool TryValidate(out string? errorMessage)
    {
        if (UseUnixSocket)
        {
            string socketPath = UnixSocketPath!.Trim();
            if (socketPath.Contains('\0', StringComparison.Ordinal) || socketPath.Length > 256)
            {
                errorMessage = "ClamAV UnixSocketPath is invalid.";
                return false;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Host))
            {
                errorMessage = "ClamAV Host must not be empty when UnixSocketPath is not configured.";
                return false;
            }

            string trimmedHost = Host.Trim();
            if (trimmedHost.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                errorMessage = "ClamAV Host must not contain whitespace or control characters.";
                return false;
            }

            if (Port is < MinPort or > MaxPort)
            {
                errorMessage = $"ClamAV Port must be between {MinPort} and {MaxPort}.";
                return false;
            }
        }

        if (MaxScanSizeBytes <= 0)
        {
            errorMessage = "ClamAV MaxScanSizeBytes must be greater than zero.";
            return false;
        }

        if (!Enum.IsDefined(FailurePolicy))
        {
            errorMessage = "ClamAV FailurePolicy is invalid.";
            return false;
        }

        if (!Enum.IsDefined(MaxScanSizePolicy))
        {
            errorMessage = "ClamAV MaxScanSizePolicy is invalid.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    /// <summary>
    /// [Validate] 現在のオプション設定を検証し、不正な場合は <see cref="InvalidOperationException"/> を送出します。
    /// </summary>
    /// <exception cref="InvalidOperationException">設定検証に失敗した場合に送出されます。</exception>
    /// <remarks>
    /// 注意点：モジュール読み込み時の構成検証およびクライアント初期化時に使用します。
    /// </remarks>
    public void Validate()
    {
        if (!TryValidate(out string? errorMessage))
        {
            throw new InvalidOperationException(errorMessage ?? "Invalid ClamAV configuration.");
        }
    }
}

