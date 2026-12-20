// ============================================================================
// ファイル名 : FtpUploadVerifyContext.cs
// 機能概要   : アップロード一時ファイルの確定（コミット）直前に内容検証フックへ渡されるコンテキスト
// 作成者     : momo-i
// 作成日     : 2026-12-17
// 更新日     : 2026-12-17
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [FtpUploadVerifyContext] <see cref="IFtpEventHook.OnUploadVerifyAsync"/> へ渡されるアップロード確定前検証コンテキストです。
/// </summary>
/// <param name="SessionId">操作元 FTP セッション識別子。</param>
/// <param name="Username">操作実行ユーザー名。</param>
/// <param name="RemoteIp">接続元クライアント IP アドレス。</param>
/// <param name="VirtualPath">正規化済みの配置予定仮想ファイルパス。</param>
/// <param name="FileSizeBytes">一時ファイルへ書き込み済みのサイズ（バイト単位）。</param>
/// <param name="TransferId">転送セッションを一意に識別する ID。</param>
/// <param name="StagingFilePath">ローカル一時ファイルの物理パス（リモートストレージ等では <see langword="null"/>）。</param>
/// <param name="ReadStreamFactory">一時ファイル内容を非同期読み取り専用ストリームとして開く任意のファクトリ（カスタムストレージ用）。</param>
/// <remarks>
/// 注意点：フック実装は一時ファイルの内容を変更せず、<see cref="OpenReadStream"/> を用いて読み取り専用で検査してください。
/// </remarks>
public sealed record FtpUploadVerifyContext(
    string SessionId,
    string Username,
    string RemoteIp,
    string VirtualPath,
    long FileSizeBytes,
    string TransferId,
    string? StagingFilePath = null,
    Func<Stream>? ReadStreamFactory = null)
{
    /// <summary>
    /// [CanOpenReadStream] 一時ファイルの内容を読み取り専用ストリームとして開けるかどうかを取得します。
    /// </summary>
    public bool CanOpenReadStream => ReadStreamFactory is not null || !string.IsNullOrWhiteSpace(StagingFilePath);

    /// <summary>
    /// [OpenReadStream] 検証対象の一時ファイルを読み取り専用ストリーム（<see cref="FileShare.Read"/>）として開きます。
    /// </summary>
    /// <returns>読み取り可能な <see cref="Stream"/>（呼び出し側で破棄する責務があります）。</returns>
    /// <exception cref="InvalidOperationException">読み取り手段が提供されていない場合、または書き込み専用ストリームが返された場合に送出されます。</exception>
    /// <remarks>
    /// 注意点：<see cref="ReadStreamFactory"/> が指定されている場合はそれを優先し、それ以外は <see cref="StagingFilePath"/> を <see cref="FileAccess.Read"/> / <see cref="FileShare.Read"/> で開きます。
    /// </remarks>
    public Stream OpenReadStream()
    {
        if (ReadStreamFactory is not null)
        {
            Stream stream = ReadStreamFactory();
            if (!stream.CanRead)
            {
                stream.Dispose();
                throw new InvalidOperationException("ReadStreamFactory returned a non-readable stream.");
            }

            return stream;
        }

        if (!string.IsNullOrWhiteSpace(StagingFilePath))
        {
            return new FileStream(
                StagingFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 65_536,
                useAsync: true);
        }

        throw new InvalidOperationException("No staging file path or read stream factory is available for upload verification.");
    }
}

