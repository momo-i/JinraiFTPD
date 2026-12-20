// ============================================================================
// ファイル名 : IClamAvClient.cs
// 機能概要   : ClamAV (clamd) クライアント契約およびスキャン結果モデルの定義
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

namespace JinraiFTPD.Module.Security.ClamAv;

/// <summary>
/// [ClamAvScanStatus] ClamAV ストリームスキャンの判定ステータスを表します。
/// </summary>
public enum ClamAvScanStatus
{
    /// <summary>マルウェアは検出されませんでした（<c>OK</c>）。</summary>
    Clean = 0,

    /// <summary>マルウェアシグネチャが検出されました（<c>FOUND</c>）。</summary>
    Infected = 1,

    /// <summary><c>clamd</c> 側エラーまたは予期しない応答を受信しました（<c>ERROR</c>）。</summary>
    Error = 2,
}

/// <summary>
/// [ClamAvScanResult] ClamAV <c>zINSTREAM</c> スキャンの構造化結果を表します。
/// </summary>
/// <param name="Status">判定ステータス。</param>
/// <param name="ThreatName">検出時の脅威シグネチャ名（未検出またはエラー時は <see langword="null"/>）。</param>
/// <param name="RawResponse"><c>clamd</c> から受信した生応答文字列。</param>
public sealed record ClamAvScanResult(
    ClamAvScanStatus Status,
    string? ThreatName,
    string RawResponse)
{
    /// <summary>
    /// [Clean] クリーン判定（マルウェア未検出）の結果インスタンスを生成します。
    /// </summary>
    /// <param name="rawResponse"><c>clamd</c> からの生応答文字列。</param>
    /// <returns><see cref="ClamAvScanStatus.Clean"/> を持つ結果。</returns>
    public static ClamAvScanResult Clean(string rawResponse) =>
        new(ClamAvScanStatus.Clean, null, rawResponse);

    /// <summary>
    /// [Infected] 感染判定（マルウェア検出）の結果インスタンスを生成します。
    /// </summary>
    /// <param name="threatName">抽出された脅威シグネチャ名。</param>
    /// <param name="rawResponse"><c>clamd</c> からの生応答文字列。</param>
    /// <returns><see cref="ClamAvScanStatus.Infected"/> を持つ結果。</returns>
    public static ClamAvScanResult Infected(string threatName, string rawResponse) =>
        new(ClamAvScanStatus.Infected, threatName, rawResponse);

    /// <summary>
    /// [Error] スキャンエラーまたは未知応答の結果インスタンスを生成します。
    /// </summary>
    /// <param name="rawResponse"><c>clamd</c> からの生応答文字列。</param>
    /// <returns><see cref="ClamAvScanStatus.Error"/> を持つ結果。</returns>
    public static ClamAvScanResult Error(string rawResponse) =>
        new(ClamAvScanStatus.Error, null, rawResponse);
}

/// <summary>
/// [IClamAvClient] ClamAV デーモン（<c>clamd</c>）と通信する非同期クライアント契約を定義します。
/// </summary>
public interface IClamAvClient
{
    /// <summary>
    /// [PingAsync] <c>zPING\0</c> コマンドを送信し、<c>clamd</c> が <c>PONG</c> で応答するか確認します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns><c>PONG</c> 応答を受信した場合は <see langword="true"/>。</returns>
    Task<bool> PingAsync(CancellationToken ct = default);

    /// <summary>
    /// [GetVersionAsync] <c>zVERSION\0</c> コマンドを送信して <c>clamd</c> のバージョン文字列を取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns><c>clamd</c> が返却したバージョン情報文字列。</returns>
    Task<string> GetVersionAsync(CancellationToken ct = default);

    /// <summary>
    /// [ScanStreamAsync] <c>zINSTREAM\0</c> コマンドを用いて任意ストリームをチャンク送信しウイルススキャンを実行します。
    /// </summary>
    /// <param name="content">スキャン対象の読み取り可能ストリーム。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>解析された <see cref="ClamAvScanResult"/>。</returns>
    Task<ClamAvScanResult> ScanStreamAsync(Stream content, CancellationToken ct = default);
}

