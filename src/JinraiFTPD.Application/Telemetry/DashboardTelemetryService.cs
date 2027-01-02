// ============================================================================
// ファイル名 : DashboardTelemetryService.cs
// 機能概要   : ダッシュボード向けのリアルタイムログ・エンジン統計・セッション監視情報を集計します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using JinraiFTPD.Application.Auth;

namespace JinraiFTPD.Application.Telemetry;

/// <summary>
/// ダッシュボードに表示するライブログの 1 エントリを表すレコード。
/// </summary>
public sealed record LiveLogEntry(
    long Id,
    DateTimeOffset TimestampUtc,
    string Level,
    string Category,
    string Message);

/// <summary>
/// FTP/FTPS エンジンの接続状態および累計トラフィック統計を表すスナップショットレコード。
/// </summary>
public sealed record EngineTelemetrySnapshot(
    bool IsEngineConnected,
    string EngineStatus,
    DateTimeOffset StartedAtUtc,
    int ActiveConnections,
    int ActiveTransfers,
    long BytesSentTotal,
    long BytesReceivedTotal,
    double OutSpeedKbps,
    double InSpeedKbps,
    long MemoryRssBytes,
    string? EngineVersion = null,
    double ProcessCpuPercent = 0,
    long ProcessCpuTimeMs = 0,
    int ProcessPid = 0,
    DateTimeOffset? LastStatusAtUtc = null);

/// <summary>
/// アクティブセッションごとの接続情報・転送速度・進捗を表すスナップショットレコード。
/// </summary>
public sealed record SessionLiveTelemetrySnapshot(
    string SessionToken,
    string ClientIp,
    string DomainName,
    string Username,
    string ClientType,
    string CurrentVirtualDirectory,
    string LastCommand,
    DateTimeOffset ConnectedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    double LastDownloadSpeedKbps,
    double LastUploadSpeedKbps,
    long SessionDownloadBytes,
    long SessionUploadBytes,
    string TransferFileName,
    long TransferBytesDone,
    long TransferBytesTotal,
    double RealtimeSpeedKbps,
    int? EstimatedRemainingSeconds,
    string Protocol = "FTPS",
    string KeyExchangeAlgorithm = "",
    bool IsPostQuantumKeyExchange = false);

/// <summary>
/// 管理画面および CLI 向けにエンジン状態・セッション状態・ログストリームを提供するテレメトリサービスインターフェース。
/// </summary>
public interface IDashboardTelemetryService
{
    /// <summary>
    /// [ConfigureFileLogging] ファイルログ出力の有効化・出力先・ログレベル・ローテーション設定を構成します。
    /// </summary>
    /// <param name="enabled">ファイルログ出力を有効にする場合は true。</param>
    /// <param name="logDirectory">ログファイルの出力先ディレクトリパス(null 可)。</param>
    /// <param name="fileLogLevel">記録対象とする最小ログレベル文字列(null 可)。</param>
    /// <param name="maxLogFileSizeMb">1 ファイルあたりの最大サイズ(MB)。</param>
    /// <param name="logRetentionDays">ログファイルの保持日数(0 の場合は自動削除なし)。</param>
    /// <param name="compressOldLogs">当日以外の過去ログを GZip 圧縮する場合は true。</param>
    /// <remarks>
    /// 注意点：<paramref name="logDirectory"/> および <paramref name="fileLogLevel"/> は null を許容します。
    /// </remarks>
    void ConfigureFileLogging(bool enabled, string? logDirectory, string? fileLogLevel, int maxLogFileSizeMb, int logRetentionDays = 0, bool compressOldLogs = false);

    /// <summary>
    /// [RunLogMaintenance] ログディレクトリの過去ログ GZip 圧縮および保持期限超過ファイル削除を実行します。
    /// </summary>
    /// <returns>処理結果を表す <see cref="LogMaintenanceResult"/>。</returns>
    /// <remarks>
    /// 注意点：実装はスレッドセーフであり、当日分・オープン中ファイルは対象外とします。
    /// </remarks>
    LogMaintenanceResult RunLogMaintenance();

    /// <summary>
    /// [GetConfiguredLogDirectory] 現在設定されているログ出力先ディレクトリパスを取得します。
    /// </summary>
    /// <returns>出力先ディレクトリパス文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    string GetConfiguredLogDirectory();

    /// <summary>
    /// [AppendLog] カテゴリからログレベルを推定してログエントリを追加します。
    /// </summary>
    /// <param name="category">ログカテゴリ名。</param>
    /// <param name="message">ログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void AppendLog(string category, string message);

    /// <summary>
    /// [AppendLog] 指定されたログレベルとカテゴリでログエントリを追加します。
    /// </summary>
    /// <param name="level">ログレベル。</param>
    /// <param name="category">ログカテゴリ名。</param>
    /// <param name="message">ログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void AppendLog(JinraiFtpdLogLevel level, string category, string message);

    /// <summary>
    /// [GetLogs] 指定された ID より新しく、かつ最小ログレベル以上のライブログ一覧を取得します。
    /// </summary>
    /// <param name="sinceId">取得開始基準となる直前のログ ID（既定値は 0）。</param>
    /// <param name="minLevel">取得対象とする最小ログレベル（既定値は <see cref="JinraiFtpdLogLevel.Info"/>）。</param>
    /// <returns>条件に一致するライブログエントリの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    IReadOnlyList<LiveLogEntry> GetLogs(long sinceId = 0, JinraiFtpdLogLevel minLevel = JinraiFtpdLogLevel.Info);

    /// <summary>
    /// [GetEngineSnapshot] 現在の FTP/FTPS エンジン統計スナップショットを取得します。
    /// </summary>
    /// <returns>最新の <see cref="EngineTelemetrySnapshot"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    EngineTelemetrySnapshot GetEngineSnapshot();

    /// <summary>
    /// [GetSessionSnapshots] アクティブセッション一覧に対応するライブテレメトリスナップショットを生成して取得します。
    /// </summary>
    /// <param name="activeSessions">現在アクティブなセッションの一覧。</param>
    /// <returns>各セッションの <see cref="SessionLiveTelemetrySnapshot"/> リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    IReadOnlyList<SessionLiveTelemetrySnapshot> GetSessionSnapshots(IReadOnlyList<ActiveSession> activeSessions);

    /// <summary>
    /// [RecordEngineConnected] FTP/FTPS エンジンが接続されたことを記録します。
    /// </summary>
    /// <param name="engineId">接続されたエンジンの識別子。</param>
    /// <param name="engineVersion">登録時に通知されたエンジンバージョン（省略可）。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordEngineConnected(string engineId, string? engineVersion = null);

    /// <summary>
    /// [RecordEngineDisconnected] FTP/FTPS エンジンが切断されたことを記録します。
    /// </summary>
    /// <param name="engineId">切断されたエンジンの識別子。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordEngineDisconnected(string engineId);

    /// <summary>
    /// [RecordEngineDisconnected] 切断理由を含めて FTP/FTPS エンジンが切断されたことを記録します。
    /// </summary>
    /// <param name="engineId">切断されたエンジンの識別子。</param>
    /// <param name="reason">終了コードやエラー要約などの切断理由（省略可）。</param>
    /// <remarks>
    /// 注意点：既定実装は既存の <see cref="RecordEngineDisconnected(string)"/> へ委譲します。
    /// </remarks>
    void RecordEngineDisconnected(string engineId, string? reason) => RecordEngineDisconnected(engineId);

    /// <summary>
    /// [RecordEngineStatus] エンジンから報告された接続数・転送数・累計通信量・メモリ使用量を記録します。
    /// </summary>
    /// <param name="activeConnections">現在のアクティブ接続数。</param>
    /// <param name="activeTransfers">現在のアクティブ転送数。</param>
    /// <param name="bytesSentTotal">エンジン起動からの累計送信バイト数。</param>
    /// <param name="bytesReceivedTotal">エンジン起動からの累計受信バイト数。</param>
    /// <param name="memoryRssBytes">エンジンの現在の常駐セットメモリサイズ（バイト）。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordEngineStatus(int activeConnections, int activeTransfers, long bytesSentTotal, long bytesReceivedTotal, long memoryRssBytes);

    /// <summary>
    /// [RecordEngineStatus] プロセス CPU 時間および PID を含めてエンジンの稼働統計を記録します。
    /// </summary>
    /// <param name="activeConnections">現在のアクティブ接続数。</param>
    /// <param name="activeTransfers">現在のアクティブ転送数。</param>
    /// <param name="bytesSentTotal">エンジン起動からの累計送信バイト数。</param>
    /// <param name="bytesReceivedTotal">エンジン起動からの累計受信バイト数。</param>
    /// <param name="memoryRssBytes">エンジンの現在の常駐セットメモリサイズ（バイト）。</param>
    /// <param name="processCpuTimeMs">エンジンプロセスの累計 CPU 時間（ミリ秒）。</param>
    /// <param name="processPid">エンジンプロセスの PID。</param>
    /// <remarks>
    /// 注意点：既定実装は既存の 5 引数オーバーロードへ委譲し、後方互換を維持します。
    /// </remarks>
    void RecordEngineStatus(
        int activeConnections,
        int activeTransfers,
        long bytesSentTotal,
        long bytesReceivedTotal,
        long memoryRssBytes,
        long processCpuTimeMs,
        int processPid) =>
        RecordEngineStatus(activeConnections, activeTransfers, bytesSentTotal, bytesReceivedTotal, memoryRssBytes);

    /// <summary>
    /// [RecordSessionAuthenticated] セッションの認証成功イベントを記録し、セッション追跡を開始します。
    /// </summary>
    /// <param name="session">認証に成功したセッション情報。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordSessionAuthenticated(ActiveSession session);

    /// <summary>
    /// [RecordSessionClosed] セッションの終了イベントと終了理由を記録します。
    /// </summary>
    /// <param name="sessionToken">終了したセッショントークン。</param>
    /// <param name="reason">終了理由文字列。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordSessionClosed(string sessionToken, string reason);

    /// <summary>
    /// [RecordSessionCommand] セッション上で実行された FTP コマンドを記録します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="clientIp">クライアント IP アドレス。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="verb">FTP コマンド動詞。</param>
    /// <param name="argRedacted">機密情報をマスク済みのコマンド引数。</param>
    /// <param name="clientType">クライアントソフトウェア種別（null 可）。</param>
    /// <param name="cwd">現在の仮想作業ディレクトリ（null 可）。</param>
    /// <remarks>
    /// 注意点：<paramref name="clientType"/> および <paramref name="cwd"/> は null を許容します。
    /// </remarks>
    void RecordSessionCommand(string sessionToken, string clientIp, string username, string verb, string argRedacted, string? clientType, string? cwd);

    /// <summary>
    /// [RecordSessionCommand] 鍵交換アルゴリズム情報を含めてセッションのコマンド履歴を更新します。
    /// </summary>
    void RecordSessionCommand(
        string sessionToken,
        string clientIp,
        string username,
        string verb,
        string argRedacted,
        string? clientType,
        string? cwd,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange) =>
        RecordSessionCommand(sessionToken, clientIp, username, verb, argRedacted, clientType, cwd);

    /// <summary>
    /// [RecordTransferStarted] ファイル転送の開始を記録します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="isDownload">ダウンロード転送の場合は true、アップロードの場合は false。</param>
    /// <param name="virtualPath">転送対象の仮想パス。</param>
    /// <param name="totalBytes">転送予定の合計バイト数。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordTransferStarted(string sessionToken, bool isDownload, string virtualPath, long totalBytes);

    /// <summary>
    /// [RecordTransferProgress] 実行中のファイル転送における進捗バイト数を更新します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="isDownload">ダウンロード転送の場合は true、アップロードの場合は false。</param>
    /// <param name="bytesDone">現在までに転送完了したバイト数。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordTransferProgress(string sessionToken, bool isDownload, long bytesDone);

    /// <summary>
    /// [RecordTransferCompleted] ファイル転送の完了または中断を記録します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="isDownload">ダウンロード転送の場合は true、アップロードの場合は false。</param>
    /// <param name="totalBytes">実際に転送された合計バイト数。</param>
    /// <param name="succeeded">転送が正常完了した場合は true、中断・失敗した場合は false。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordTransferCompleted(string sessionToken, bool isDownload, long totalBytes, bool succeeded = true);

    /// <summary>
    /// [RecordVfsOperation] ディレクトリ作成や削除などの VFS 操作イベントを記録します。
    /// </summary>
    /// <param name="sessionToken">操作を行ったセッショントークン。</param>
    /// <param name="category">操作カテゴリ名（MKD / RMD / DELE など）。</param>
    /// <param name="virtualPath">操作対象の仮想パス。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordVfsOperation(string sessionToken, string category, string virtualPath);

    /// <summary>
    /// [RecordVfsRename] VFS 上のリネーム／移動操作イベントを記録します。
    /// </summary>
    /// <param name="sessionToken">操作を行ったセッショントークン。</param>
    /// <param name="sourcePath">移動元の仮想パス。</param>
    /// <param name="destinationPath">移動先の仮想パス。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordVfsRename(string sessionToken, string sourcePath, string destinationPath);

    /// <summary>
    /// [RecordAclDenied] ACL によるアクセス拒否イベントを警告ログとして記録します。
    /// </summary>
    /// <param name="sessionToken">操作を行ったセッショントークン。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="virtualPath">アクセスが拒否された仮想パス。</param>
    /// <param name="reason">拒否理由の説明。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    void RecordAclDenied(string sessionToken, string username, string virtualPath, string reason);
}

/// <summary>
/// インメモリリングバッファとローリングファイルシンクを用いてテレメトリを集計・配信する <see cref="IDashboardTelemetryService"/> 実装クラス。
/// </summary>
public sealed class DashboardTelemetryService : IDashboardTelemetryService, IDisposable
{
    private const int MaxLogEntries = 200;
    private readonly TimeProvider _time;
    private readonly DateTimeOffset _startedAtUtc;
    private readonly RollingLogFileSink _fileSink;
    private IDailyRollupStatsRecorder? _rollupRecorder;
    private readonly object _logLock = new();
    private readonly Queue<LiveLogEntry> _logs = new(MaxLogEntries + 4);
    private long _nextLogId;

    /// <summary>
    /// [DashboardTelemetryService] <see cref="DashboardTelemetryService"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="timeProvider">現在時刻の取得に使用するタイムプロバイダー（省略時はシステム時刻）。</param>
    /// <param name="rollupRecorder">日次ロールアップ統計レコーダー（省略可）。</param>
    /// <param name="initialLogDirectory">起動時に確定済みの初期ログ出力先ディレクトリ（省略時は既定値）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。内部で <see cref="RollingLogFileSink"/> を生成し、ファイルログの初期化を行います。
    /// </remarks>
    public DashboardTelemetryService(
        TimeProvider? timeProvider = null,
        IDailyRollupStatsRecorder? rollupRecorder = null,
        string? initialLogDirectory = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _rollupRecorder = rollupRecorder;
        _startedAtUtc = _time.GetUtcNow();
        _fileSink = new RollingLogFileSink(_time, RecordInternalWarning, initialLogDirectory);
    }

    private readonly object _engineLock = new();
    private bool _engineConnected;
    private int _activeConnections;
    private int _activeTransfers;
    private long _bytesSentTotal;
    private long _bytesReceivedTotal;
    private double _outSpeedKbps;
    private double _inSpeedKbps;
    private long _memoryRssBytes;
    private long _engineProcessCpuTimeMs;
    private int _engineProcessPid;
    private double _engineProcessCpuPercent;
    private string? _engineVersion;
    private DateTimeOffset _lastStatusAtUtc = DateTimeOffset.MinValue;

    private readonly ConcurrentDictionary<string, MutableSessionTelemetry> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _rdnsCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _rdnsPending = new(StringComparer.Ordinal);

    private sealed class MutableSessionTelemetry
    {
        public readonly object Sync = new();
        public string SessionToken = string.Empty;
        public string ClientIp = string.Empty;
        public string Username = string.Empty;
        public string GroupsLabel = "-";
        public string ClientType = "Unknown";
        public string Protocol = "FTPS";
        public string KeyExchangeAlgorithm = string.Empty;
        public bool IsPostQuantumKeyExchange;
        public string CurrentVirtualDirectory = "/";
        public string LastCommand = "IDLE";
        public DateTimeOffset ConnectedAtUtc;
        public DateTimeOffset LastActivityAtUtc;
        public double LastDownloadSpeedKbps;
        public double LastUploadSpeedKbps;
        public long SessionDownloadBytes;
        public long SessionUploadBytes;
        public string TransferFileName = string.Empty;
        public string TransferVirtualPath = string.Empty;
        public long TransferBytesDone;
        public long TransferBytesTotal;
        public bool IsTransferring;
        public bool TransferIsDownload;
        public DateTimeOffset TransferStartedAtUtc;
        public double RealtimeSpeedKbps;
        public int? EstimatedRemainingSeconds;
    }

    /// <summary>
    /// [ConfigureFileLogging] ファイルログ出力の設定を内部の <see cref="RollingLogFileSink"/> へ反映します。
    /// </summary>
    /// <param name="enabled">ファイルログ出力を有効にする場合は true。</param>
    /// <param name="logDirectory">ログファイルの出力先ディレクトリパス(null 可)。</param>
    /// <param name="fileLogLevel">記録対象とする最小ログレベル文字列(null 可)。</param>
    /// <param name="maxLogFileSizeMb">1 ファイルあたりの最大サイズ(MB)。</param>
    /// <param name="logRetentionDays">ログファイルの保持日数(0 の場合は自動削除なし)。</param>
    /// <param name="compressOldLogs">当日以外の過去ログを GZip 圧縮する場合は true。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。過去ログ圧縮および保持期間を超過した過去ログの削除が即座に実行される場合があります。
    /// </remarks>
    public void ConfigureFileLogging(bool enabled, string? logDirectory, string? fileLogLevel, int maxLogFileSizeMb, int logRetentionDays = 0, bool compressOldLogs = false) =>
        _fileSink.Configure(enabled, logDirectory, fileLogLevel, maxLogFileSizeMb, logRetentionDays, compressOldLogs);

    /// <summary>
    /// [RunLogMaintenance] 内部の <see cref="RollingLogFileSink"/> を用いて過去ログ圧縮と保持期限超過ファイル削除を実行します。
    /// </summary>
    /// <returns>処理結果を表す <see cref="LogMaintenanceResult"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public LogMaintenanceResult RunLogMaintenance() => _fileSink.RunMaintenance();

    /// <summary>
    /// [GetConfiguredLogDirectory] 現在のログ出力先ディレクトリパスを取得します。
    /// </summary>
    /// <returns>出力先ディレクトリパス文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public string GetConfiguredLogDirectory() => _fileSink.LogDirectory;

    /// <summary>
    /// [SetRollupRecorder] 後付けで日次ロールアップ統計レコーダーを関連付けます。
    /// </summary>
    public void SetRollupRecorder(IDailyRollupStatsRecorder? recorder) => _rollupRecorder = recorder;

    /// <summary>
    /// [RecordInternalWarning] ログシンク内部で発生した警告メッセージをインメモリログキューへ記録します。
    /// </summary>
    /// <param name="warningMessage">警告メッセージ本文。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。ファイルシンクへの再帰書き込みを防ぐためメモリキューのみに追記し、500 文字を超える場合は切り詰めます。
    /// </remarks>
    private void RecordInternalWarning(string warningMessage)
    {
        if (string.IsNullOrWhiteSpace(warningMessage)) return;
        string cleanMsg = warningMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleanMsg.Length > 500) cleanMsg = cleanMsg[..500] + "...";
        DateTimeOffset now = _time.GetUtcNow();
        lock (_logLock)
        {
            long id = ++_nextLogId;
            _logs.Enqueue(new LiveLogEntry(id, now, "WARN", "LOGGC", cleanMsg));
            while (_logs.Count > MaxLogEntries)
            {
                _logs.Dequeue();
            }
        }
    }

    /// <summary>
    /// [AppendLog] カテゴリ名からログレベルを推定してログを記録します。
    /// </summary>
    /// <param name="category">ログカテゴリ名。</param>
    /// <param name="message">ログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。改行文字は空白に置換され、500 文字を超えるメッセージは省略記号付きで切り詰められます。
    /// </remarks>
    public void AppendLog(string category, string message)
    {
        JinraiFtpdLogLevel inferred = category.Trim().ToUpperInvariant() switch
        {
            "FATAL" or "CRITICAL" => JinraiFtpdLogLevel.Fatal,
            "ERROR" or "ERR" => JinraiFtpdLogLevel.Error,
            "WARN" or "WARNING" => JinraiFtpdLogLevel.Warn,
            "SYSTEM" or "AUTH" or "NOTICE" => JinraiFtpdLogLevel.Notice,
            "FTP" or "TLS" or "DEBUG" => JinraiFtpdLogLevel.Debug,
            "TRACE" or "IPC" => JinraiFtpdLogLevel.Trace,
            _ => JinraiFtpdLogLevel.Info,
        };
        AppendLog(inferred, category, message);
    }

    /// <summary>
    /// [AppendLog] 指定されたログレベルでファイルシンクおよびインメモリログキューへログを記録します。
    /// </summary>
    /// <param name="level">ログレベル。</param>
    /// <param name="category">ログカテゴリ名。</param>
    /// <param name="message">ログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。UI フラッディング防止のため、インメモリログキューには <see cref="JinraiFtpdLogLevel.Info"/> 以上のみを格納します。
    /// </remarks>
    public void AppendLog(JinraiFtpdLogLevel level, string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string cleanMsg = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleanMsg.Length > 500) cleanMsg = cleanMsg[..500] + "...";
        string cat = string.IsNullOrWhiteSpace(category) ? "SYSTEM" : category.Trim().ToUpperInvariant();
        DateTimeOffset now = _time.GetUtcNow();

        _fileSink.Write(now, level, cat, cleanMsg);

        try
        {
            _rollupRecorder?.RecordSystemLog(level, cat, now);
        }
        catch
        {
            // FailOpen: 統計記録障害がログ出力を阻害しない
        }

        // Dashboard SYSTEM LOG only receives INFO and above so DEBUG/TRACE never flood the UI
        if (level < JinraiFtpdLogLevel.Info)
        {
            return;
        }

        string levelLabel = JinraiFtpdLogLevelParser.ToLabel(level);
        lock (_logLock)
        {
            long id = ++_nextLogId;
            _logs.Enqueue(new LiveLogEntry(id, now, levelLabel, cat, cleanMsg));
            while (_logs.Count > MaxLogEntries)
            {
                _logs.Dequeue();
            }
        }
    }

    /// <summary>
    /// [GetLogs] 指定されたログ ID より大きく、かつ最小ログレベル条件を満たすログエントリ一覧を取得します。
    /// </summary>
    /// <param name="sinceId">取得対象から除外する上限ログ ID（既定値は 0）。</param>
    /// <param name="minLevel">フィルタリングの最小ログレベル（既定値は <see cref="JinraiFtpdLogLevel.Info"/>）。</param>
    /// <returns>条件に一致する <see cref="LiveLogEntry"/> の配列。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。ロック下で配列へスナップショットコピーして返却します。
    /// </remarks>
    public IReadOnlyList<LiveLogEntry> GetLogs(long sinceId = 0, JinraiFtpdLogLevel minLevel = JinraiFtpdLogLevel.Info)
    {
        lock (_logLock)
        {
            return _logs
                .Where(l => l.Id > sinceId && JinraiFtpdLogLevelParser.ParseOrDefault(l.Level) >= minLevel)
                .ToArray();
        }
    }

    /// <summary>
    /// [RecordEngineConnected] FTP/FTPS エンジンの接続状態を接続済みに更新し、システムログへ記録します。
    /// </summary>
    /// <param name="engineId">接続されたエンジンの識別子。</param>
    /// <param name="engineVersion">登録時に通知されたエンジンバージョン（省略可）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void RecordEngineConnected(string engineId, string? engineVersion = null)
    {
        lock (_engineLock)
        {
            _engineConnected = true;
            if (!string.IsNullOrWhiteSpace(engineVersion))
            {
                _engineVersion = engineVersion.Trim();
            }
            _lastStatusAtUtc = _time.GetUtcNow();
        }
        AppendLog(JinraiFtpdLogLevel.Notice, "SYSTEM", $"FTP/FTPS エンジン '{engineId}' と接続し、準備が完了しました。");
    }

    /// <summary>
    /// [RecordEngineDisconnected] FTP/FTPS エンジンの接続状態を切断済みに更新し、送受信速度をリセットします。
    /// </summary>
    /// <param name="engineId">切断されたエンジンの識別子。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void RecordEngineDisconnected(string engineId) => RecordEngineDisconnected(engineId, reason: null);

    /// <summary>
    /// [RecordEngineDisconnected] 切断理由付きで FTP/FTPS エンジンの接続状態を切断済みに更新し、送受信速度をリセットします。
    /// </summary>
    /// <param name="engineId">切断されたエンジンの識別子。</param>
    /// <param name="reason">終了コードやサニタイズ済み stderr 要約などの切断理由（省略可）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。<paramref name="reason"/> が空の場合は従来形式のメッセージを記録します。
    /// </remarks>
    public void RecordEngineDisconnected(string engineId, string? reason)
    {
        lock (_engineLock)
        {
            _engineConnected = false;
            _outSpeedKbps = 0;
            _inSpeedKbps = 0;
            _memoryRssBytes = 0;
            _engineProcessCpuTimeMs = 0;
            _engineProcessCpuPercent = 0;
            _lastStatusAtUtc = DateTimeOffset.MinValue;
        }

        string message = !string.IsNullOrWhiteSpace(reason)
            ? $"FTP/FTPS エンジン '{engineId}' が切断されました ({reason.Trim()})"
            : $"FTP/FTPS エンジン '{engineId}' が切断されました。";
        AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", message);
    }

    /// <summary>
    /// [RecordEngineStatus] エンジンステータスを更新し、前回計測との差分から送受信スループット（KB/s）を算出します。
    /// </summary>
    /// <param name="activeConnections">アクティブ接続数。</param>
    /// <param name="activeTransfers">アクティブ転送数。</param>
    /// <param name="bytesSentTotal">累計送信バイト数。</param>
    /// <param name="bytesReceivedTotal">累計受信バイト数。</param>
    /// <param name="memoryRssBytes">メモリ RSS 使用量（バイト）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。経過時間が 0.1 秒以下の場合は速度の再計算をスキップします。
    /// </remarks>
    public void RecordEngineStatus(int activeConnections, int activeTransfers, long bytesSentTotal, long bytesReceivedTotal, long memoryRssBytes) =>
        RecordEngineStatus(activeConnections, activeTransfers, bytesSentTotal, bytesReceivedTotal, memoryRssBytes, processCpuTimeMs: 0, processPid: 0);

    /// <summary>
    /// [RecordEngineStatus] プロセス CPU 時間と PID を含めてエンジンステータスを更新し、スループットと CPU 使用率を算出します。
    /// </summary>
    /// <param name="activeConnections">アクティブ接続数。</param>
    /// <param name="activeTransfers">アクティブ転送数。</param>
    /// <param name="bytesSentTotal">累計送信バイト数。</param>
    /// <param name="bytesReceivedTotal">累計受信バイト数。</param>
    /// <param name="memoryRssBytes">メモリ RSS 使用量（バイト）。</param>
    /// <param name="processCpuTimeMs">エンジンプロセスの累計 CPU 時間（ミリ秒）。</param>
    /// <param name="processPid">エンジンプロセスの PID。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。経過時間が 0.1 秒以下の場合は速度・CPU 使用率の再計算をスキップします。
    /// </remarks>
    public void RecordEngineStatus(
        int activeConnections,
        int activeTransfers,
        long bytesSentTotal,
        long bytesReceivedTotal,
        long memoryRssBytes,
        long processCpuTimeMs,
        int processPid)
    {
        DateTimeOffset now = _time.GetUtcNow();
        long safeCpuMs = Math.Max(0, processCpuTimeMs);
        int safePid = Math.Max(0, processPid);
        lock (_engineLock)
        {
            bool pidChanged = safePid > 0 && _engineProcessPid > 0 && safePid != _engineProcessPid;
            _engineConnected = true;
            _activeConnections = Math.Max(0, activeConnections);
            _activeTransfers = Math.Max(0, activeTransfers);
            _memoryRssBytes = Math.Max(0, memoryRssBytes);

            if (!pidChanged && _lastStatusAtUtc != DateTimeOffset.MinValue)
            {
                double elapsedSec = (now - _lastStatusAtUtc).TotalSeconds;
                if (elapsedSec > 0.1)
                {
                    long deltaSent = Math.Max(0, bytesSentTotal - _bytesSentTotal);
                    long deltaRecv = Math.Max(0, bytesReceivedTotal - _bytesReceivedTotal);
                    _outSpeedKbps = (deltaSent / 1024.0) / elapsedSec;
                    _inSpeedKbps = (deltaRecv / 1024.0) / elapsedSec;

                    if (safeCpuMs >= _engineProcessCpuTimeMs && (_engineProcessCpuTimeMs > 0 || safeCpuMs > 0))
                    {
                        double elapsedMs = elapsedSec * 1000.0;
                        double deltaCpuMs = safeCpuMs - _engineProcessCpuTimeMs;
                        int cpuCount = Math.Max(1, Environment.ProcessorCount);
                        _engineProcessCpuPercent = Math.Clamp((deltaCpuMs / (elapsedMs * cpuCount)) * 100.0, 0.0, 100.0);
                    }
                }
            }
            else if (pidChanged)
            {
                _engineProcessCpuPercent = 0;
            }

            if (safePid > 0)
            {
                _engineProcessPid = safePid;
            }
            _engineProcessCpuTimeMs = safeCpuMs;
            _bytesSentTotal = Math.Max(_bytesSentTotal, bytesSentTotal);
            _bytesReceivedTotal = Math.Max(_bytesReceivedTotal, bytesReceivedTotal);
            _lastStatusAtUtc = now;
        }
    }

    /// <summary>
    /// [GetEngineSnapshot] 現在のエンジン状態およびスループット指標のスナップショットを取得します。
    /// </summary>
    /// <returns>現在の <see cref="EngineTelemetrySnapshot"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public EngineTelemetrySnapshot GetEngineSnapshot()
    {
        lock (_engineLock)
        {
            return new EngineTelemetrySnapshot(
                IsEngineConnected: _engineConnected,
                EngineStatus: _engineConnected ? "Connected" : "Stopped",
                StartedAtUtc: _startedAtUtc,
                ActiveConnections: _activeConnections,
                ActiveTransfers: _activeTransfers,
                BytesSentTotal: _bytesSentTotal,
                BytesReceivedTotal: _bytesReceivedTotal,
                OutSpeedKbps: Math.Round(_outSpeedKbps, 2),
                InSpeedKbps: Math.Round(_inSpeedKbps, 2),
                MemoryRssBytes: _memoryRssBytes,
                EngineVersion: _engineVersion,
                ProcessCpuPercent: Math.Round(_engineProcessCpuPercent, 1),
                ProcessCpuTimeMs: _engineProcessCpuTimeMs,
                ProcessPid: _engineProcessPid,
                LastStatusAtUtc: _lastStatusAtUtc == DateTimeOffset.MinValue ? null : _lastStatusAtUtc);
        }
    }

    /// <summary>
    /// [RecordSessionAuthenticated] 認証済みセッションのテレメトリエントリを登録または更新し、非同期逆引き DNS 解決を開始します。
    /// </summary>
    /// <param name="session">認証に成功したアクティブセッション情報。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。逆引き DNS 解決はバックグラウンドタスクでベストエフォート実行されます。
    /// </remarks>
    public void RecordSessionAuthenticated(ActiveSession session)
    {
        DateTimeOffset now = session.CreatedAtUtc ?? _time.GetUtcNow();
        string groupsLabel = session.GroupNames is { Count: > 0 } ? string.Join(",", session.GroupNames) : "-";
        MutableSessionTelemetry st = _sessions.GetOrAdd(session.SessionToken, _ => new MutableSessionTelemetry());
        lock (st.Sync)
        {
            st.SessionToken = session.SessionToken;
            st.ClientIp = string.IsNullOrWhiteSpace(session.ClientIp) ? "-" : session.ClientIp;
            st.Username = session.Username;
            st.GroupsLabel = groupsLabel;
            st.Protocol = string.IsNullOrWhiteSpace(session.Protocol) ? "FTPS" : session.Protocol;
            if (!string.IsNullOrWhiteSpace(session.KeyExchangeAlgorithm))
            {
                st.KeyExchangeAlgorithm = session.KeyExchangeAlgorithm.Trim();
                st.IsPostQuantumKeyExchange = session.IsPostQuantumKeyExchange;
            }
            st.CurrentVirtualDirectory = session.HomeVirtualPath.Value;
            st.LastCommand = string.Equals(st.Protocol, "SFTP", StringComparison.OrdinalIgnoreCase)
                ? "AUTH PUBLICKEY"
                : "PASS ********";
            st.ConnectedAtUtc = now;
            st.LastActivityAtUtc = now;
        }
        TriggerReverseDnsIfNeeded(session.ClientIp);
        AppendLog(JinraiFtpdLogLevel.Notice, "AUTH", $"{st.ClientIp} {session.Username}({groupsLabel}) がログインしました。");
    }

    /// <summary>
    /// [RecordSessionClosed] 追跡中のセッションを削除し、終了理由に応じたレベルで認証ログを記録します。
    /// </summary>
    /// <param name="sessionToken">終了したセッショントークン。</param>
    /// <param name="reason">終了理由文字列。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。TIMEOUT / ABORT / ERROR / KICK を含む場合は警告レベルで記録します。
    /// </remarks>
    public void RecordSessionClosed(string sessionToken, string reason)
    {
        if (_sessions.TryRemove(sessionToken, out MutableSessionTelemetry? st))
        {
            bool abnormal = reason.Contains("TIMEOUT", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("ABORT", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("KICK", StringComparison.OrdinalIgnoreCase);
            JinraiFtpdLogLevel lvl = abnormal ? JinraiFtpdLogLevel.Warn : JinraiFtpdLogLevel.Notice;
            AppendLog(lvl, "AUTH", $"{st.ClientIp} {st.Username}({st.GroupsLabel}) のセッションが終了しました ({reason})");
        }
    }

    /// <summary>
    /// [RecordSessionCommand] セッションで受信した FTP コマンドの履歴と作業ディレクトリを更新し、デバッグログへ記録します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="clientIp">クライアント IP アドレス。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="verb">FTP コマンド動詞。</param>
    /// <param name="argRedacted">機密情報をマスク済みの引数。</param>
    /// <param name="clientType">クライアント種別名（null 可）。</param>
    /// <param name="cwd">現在の仮想作業ディレクトリ（null 可）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。<paramref name="clientType"/> および <paramref name="cwd"/> は null を許容します。
    /// </remarks>
    public void RecordSessionCommand(string sessionToken, string clientIp, string username, string verb, string argRedacted, string? clientType, string? cwd) =>
        RecordSessionCommand(sessionToken, clientIp, username, verb, argRedacted, clientType, cwd, null, false);

    /// <summary>
    /// [RecordSessionCommand] 鍵交換アルゴリズム情報を含めてセッションのコマンド履歴と作業ディレクトリを更新します。
    /// </summary>
    public void RecordSessionCommand(
        string sessionToken,
        string clientIp,
        string username,
        string verb,
        string argRedacted,
        string? clientType,
        string? cwd,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange)
    {
        DateTimeOffset now = _time.GetUtcNow();
        string cmdText = string.IsNullOrWhiteSpace(argRedacted) ? verb : $"{verb} {argRedacted}";

        if (!string.IsNullOrEmpty(sessionToken) && _sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st))
        {
            lock (st.Sync)
            {
                st.LastCommand = cmdText;
                st.LastActivityAtUtc = now;
                if (!string.IsNullOrWhiteSpace(clientType)) st.ClientType = clientType.Trim();
                if (!string.IsNullOrWhiteSpace(cwd)) st.CurrentVirtualDirectory = cwd;
                if (!string.IsNullOrWhiteSpace(keyExchangeAlgorithm))
                {
                    st.KeyExchangeAlgorithm = keyExchangeAlgorithm.Trim();
                    st.IsPostQuantumKeyExchange = isPostQuantumKeyExchange;
                }
            }
        }

        string actor = !string.IsNullOrWhiteSpace(username) ? $"{username}@{clientIp}" : clientIp;
        AppendLog(JinraiFtpdLogLevel.Debug, "FTP", $"[{actor}] {cmdText}");
    }

    /// <summary>
    /// [RecordTransferStarted] セッション上のファイル転送開始状態を記録し、進捗カウンタを初期化します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="isDownload">ダウンロードの場合は true、アップロードの場合は false。</param>
    /// <param name="virtualPath">転送対象の仮想パス。</param>
    /// <param name="totalBytes">転送対象ファイルの合計サイズ（バイト）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void RecordTransferStarted(string sessionToken, bool isDownload, string virtualPath, long totalBytes)
    {
        DateTimeOffset now = _time.GetUtcNow();
        string fileName = Path.GetFileName(virtualPath.TrimEnd('/'));
        if (string.IsNullOrEmpty(fileName)) fileName = virtualPath;

        if (_sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st))
        {
            lock (st.Sync)
            {
                st.IsTransferring = true;
                st.TransferIsDownload = isDownload;
                st.TransferFileName = fileName;
                st.TransferVirtualPath = virtualPath;
                st.TransferBytesDone = 0;
                st.TransferBytesTotal = Math.Max(0, totalBytes);
                st.TransferStartedAtUtc = now;
                st.RealtimeSpeedKbps = 0;
                st.EstimatedRemainingSeconds = null;
                st.LastCommand = $"{(isDownload ? "RETR" : "STOR")} {fileName}";
                st.LastActivityAtUtc = now;
            }
        }
    }

    /// <summary>
    /// [RecordTransferProgress] 進行中転送の完了バイト数・リアルタイム速度（KB/s）・推定残り時間を更新します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="isDownload">ダウンロードの場合は true、アップロードの場合は false。</param>
    /// <param name="bytesDone">転送済みバイト数。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。対象セッションが未登録の場合は何もしません。
    /// </remarks>
    public void RecordTransferProgress(string sessionToken, bool isDownload, long bytesDone)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (!_sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st)) return;

        lock (st.Sync)
        {
            st.TransferIsDownload = isDownload;
            st.IsTransferring = true;
            st.TransferBytesDone = Math.Max(0, bytesDone);
            st.LastActivityAtUtc = now;
            double sec = Math.Max(0.1, (now - st.TransferStartedAtUtc).TotalSeconds);
            double kbps = (bytesDone / 1024.0) / sec;
            st.RealtimeSpeedKbps = Math.Round(kbps, 2);
            if (st.TransferBytesTotal > bytesDone && kbps > 0.1)
            {
                double remBytes = st.TransferBytesTotal - bytesDone;
                st.EstimatedRemainingSeconds = (int)Math.Ceiling(remBytes / (kbps * 1024.0));
            }
            else
            {
                st.EstimatedRemainingSeconds = null;
            }
        }
    }

    /// <summary>
    /// [RecordTransferCompleted] 転送の完了または中断を確定し、セッション累計転送量および転送ログを記録します。
    /// </summary>
    /// <param name="sessionToken">対象セッショントークン。</param>
    /// <param name="isDownload">ダウンロードの場合は true、アップロードの場合は false。</param>
    /// <param name="totalBytes">最終的な転送バイト数。</param>
    /// <param name="succeeded">正常完了した場合は true、中断・失敗時は false。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。完了後はセッションの転送中フラグと一時進捗状態をリセットします。
    /// </remarks>
    public void RecordTransferCompleted(string sessionToken, bool isDownload, long totalBytes, bool succeeded = true)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (!_sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st)) return;

        string? logCat = null;
        string? logMsg = null;
        JinraiFtpdLogLevel logLvl = JinraiFtpdLogLevel.Info;

        lock (st.Sync)
        {
            double sec = Math.Max(0.05, (now - st.TransferStartedAtUtc).TotalSeconds);
            long safeBytes = Math.Max(0, totalBytes);
            double kbps = Math.Round((safeBytes / 1024.0) / sec, 2);
            string vpath = string.IsNullOrEmpty(st.TransferVirtualPath) ? st.TransferFileName : st.TransferVirtualPath;

            if (succeeded)
            {
                if (isDownload)
                {
                    st.SessionDownloadBytes += safeBytes;
                    st.LastDownloadSpeedKbps = kbps;
                    logCat = "DL";
                }
                else
                {
                    st.SessionUploadBytes += safeBytes;
                    st.LastUploadSpeedKbps = kbps;
                    logCat = "UL";
                }
                logMsg = $"{st.ClientIp} {st.Username}({st.GroupsLabel}) \"{vpath}\" {safeBytes:N0} bytes ({kbps:N0} KB/s)";
            }
            else
            {
                logLvl = JinraiFtpdLogLevel.Warn;
                logCat = isDownload ? "DL" : "UL";
                logMsg = $"{st.ClientIp} {st.Username}({st.GroupsLabel}) \"{vpath}\" の転送が中断されました ({safeBytes:N0} bytes)";
            }

            st.IsTransferring = false;
            st.TransferFileName = string.Empty;
            st.TransferVirtualPath = string.Empty;
            st.TransferBytesDone = 0;
            st.TransferBytesTotal = 0;
            st.RealtimeSpeedKbps = 0;
            st.EstimatedRemainingSeconds = null;
            st.LastActivityAtUtc = now;
        }

        if (logCat is not null && logMsg is not null)
        {
            AppendLog(logLvl, logCat, logMsg);
        }
    }

    /// <summary>
    /// [RecordVfsOperation] セッションに紐づく VFS 操作ログを記録します。
    /// </summary>
    /// <param name="sessionToken">操作を行ったセッショントークン。</param>
    /// <param name="category">操作カテゴリ文字列。</param>
    /// <param name="virtualPath">操作対象の仮想パス。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void RecordVfsOperation(string sessionToken, string category, string virtualPath)
    {
        (string ip, string user, string grp) = ResolveSessionIdentity(sessionToken);
        AppendLog(JinraiFtpdLogLevel.Info, category, $"{ip} {user}({grp}) \"{virtualPath}\"");
    }

    /// <summary>
    /// [RecordVfsRename] セッションに紐づく VFS リネーム操作ログを記録します。
    /// </summary>
    /// <param name="sessionToken">操作を行ったセッショントークン。</param>
    /// <param name="sourcePath">変更元の仮想パス。</param>
    /// <param name="destinationPath">変更先の仮想パス。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void RecordVfsRename(string sessionToken, string sourcePath, string destinationPath)
    {
        (string ip, string user, string grp) = ResolveSessionIdentity(sessionToken);
        AppendLog(JinraiFtpdLogLevel.Info, "REN", $"{ip} {user}({grp}) \"{sourcePath}\" -> \"{destinationPath}\"");
    }

    /// <summary>
    /// [RecordAclDenied] ACL 評価によるアクセス拒否を警告ログとして記録します。
    /// </summary>
    /// <param name="sessionToken">操作を行ったセッショントークン。</param>
    /// <param name="username">ユーザー名（空の場合はセッション情報から補完）。</param>
    /// <param name="virtualPath">拒否された仮想パス。</param>
    /// <param name="reason">拒否理由の説明。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void RecordAclDenied(string sessionToken, string username, string virtualPath, string reason)
    {
        (string ip, string user, string grp) = ResolveSessionIdentity(sessionToken);
        string actor = string.IsNullOrWhiteSpace(username) ? user : username;
        AppendLog(JinraiFtpdLogLevel.Warn, "ACL", $"{ip} {actor}({grp}) \"{virtualPath}\" へのアクセスが拒否されました ({reason})");
    }

    /// <summary>
    /// [ResolveSessionIdentity] セッショントークンからクライアント IP・ユーザー名・グループ表記を解決します。
    /// </summary>
    /// <param name="sessionToken">照会対象のセッショントークン。</param>
    /// <returns>IP アドレス・ユーザー名・グループ表記のタプル。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。セッションが見つからない場合は各要素に "-" を返します。
    /// </remarks>
    private (string Ip, string User, string Group) ResolveSessionIdentity(string sessionToken)
    {
        if (!string.IsNullOrEmpty(sessionToken) && _sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st))
        {
            lock (st.Sync)
            {
                return (
                    string.IsNullOrWhiteSpace(st.ClientIp) ? "-" : st.ClientIp,
                    string.IsNullOrWhiteSpace(st.Username) ? "-" : st.Username,
                    string.IsNullOrWhiteSpace(st.GroupsLabel) ? "-" : st.GroupsLabel);
            }
        }
        return ("-", "-", "-");
    }

    /// <summary>
    /// [Dispose] 内部で保持するログファイルシンクを破棄し、ファイルハンドルを解放します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public void Dispose() => _fileSink.Dispose();

    /// <summary>
    /// [GetSessionSnapshots] 指定されたアクティブセッション一覧に対応する現在のテレメトリスナップショットを構築します。
    /// </summary>
    /// <param name="activeSessions">現在アクティブなセッションの一覧。</param>
    /// <returns>セッションごとの <see cref="SessionLiveTelemetrySnapshot"/> リスト。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。キャッシュ未登録の IP に対してはバックグラウンドで逆引き DNS 解決をトリガーします。
    /// </remarks>
    public IReadOnlyList<SessionLiveTelemetrySnapshot> GetSessionSnapshots(IReadOnlyList<ActiveSession> activeSessions)
    {
        var result = new List<SessionLiveTelemetrySnapshot>(activeSessions.Count);
        foreach (ActiveSession s in activeSessions)
        {
            TriggerReverseDnsIfNeeded(s.ClientIp);
            string domain = ResolveCachedDomain(s.ClientIp);

            if (_sessions.TryGetValue(s.SessionToken, out MutableSessionTelemetry? st))
            {
                lock (st.Sync)
                {
                    result.Add(new SessionLiveTelemetrySnapshot(
                        SessionToken: s.SessionToken,
                        ClientIp: string.IsNullOrWhiteSpace(s.ClientIp) ? st.ClientIp : s.ClientIp,
                        DomainName: domain,
                        Username: s.Username,
                        ClientType: st.ClientType,
                        CurrentVirtualDirectory: st.CurrentVirtualDirectory,
                        LastCommand: st.LastCommand,
                        ConnectedAtUtc: st.ConnectedAtUtc,
                        LastActivityAtUtc: st.LastActivityAtUtc,
                        LastDownloadSpeedKbps: st.LastDownloadSpeedKbps,
                        LastUploadSpeedKbps: st.LastUploadSpeedKbps,
                        SessionDownloadBytes: st.SessionDownloadBytes,
                        SessionUploadBytes: st.SessionUploadBytes,
                        TransferFileName: st.IsTransferring ? st.TransferFileName : string.Empty,
                        TransferBytesDone: st.IsTransferring ? st.TransferBytesDone : 0,
                        TransferBytesTotal: st.IsTransferring ? st.TransferBytesTotal : 0,
                        RealtimeSpeedKbps: st.IsTransferring ? st.RealtimeSpeedKbps : 0,
                        EstimatedRemainingSeconds: st.IsTransferring ? st.EstimatedRemainingSeconds : null,
                        Protocol: st.Protocol,
                        KeyExchangeAlgorithm: string.IsNullOrWhiteSpace(st.KeyExchangeAlgorithm) ? s.KeyExchangeAlgorithm : st.KeyExchangeAlgorithm,
                        IsPostQuantumKeyExchange: string.IsNullOrWhiteSpace(st.KeyExchangeAlgorithm) ? s.IsPostQuantumKeyExchange : st.IsPostQuantumKeyExchange));
                }
            }
            else
            {
                DateTimeOffset created = s.CreatedAtUtc ?? _time.GetUtcNow();
                result.Add(new SessionLiveTelemetrySnapshot(
                    SessionToken: s.SessionToken,
                    ClientIp: s.ClientIp,
                    DomainName: domain,
                    Username: s.Username,
                    ClientType: "Unknown",
                    CurrentVirtualDirectory: s.HomeVirtualPath.Value,
                    LastCommand: "IDLE",
                    ConnectedAtUtc: created,
                    LastActivityAtUtc: created,
                    LastDownloadSpeedKbps: 0,
                    LastUploadSpeedKbps: 0,
                    SessionDownloadBytes: 0,
                    SessionUploadBytes: 0,
                    TransferFileName: string.Empty,
                    TransferBytesDone: 0,
                    TransferBytesTotal: 0,
                    RealtimeSpeedKbps: 0,
                    EstimatedRemainingSeconds: null,
                    Protocol: string.IsNullOrWhiteSpace(s.Protocol) ? "FTPS" : s.Protocol,
                    KeyExchangeAlgorithm: s.KeyExchangeAlgorithm,
                    IsPostQuantumKeyExchange: s.IsPostQuantumKeyExchange));
            }
        }
        return result;
    }

    /// <summary>
    /// [ResolveCachedDomain] キャッシュ済みの逆引きドメイン名を取得します。
    /// </summary>
    /// <param name="ip">検索対象の IP アドレス文字列。</param>
    /// <returns>解決済みホスト名。未解決の場合は元の IP アドレス、<paramref name="ip"/> が空白の場合は "N/A"。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    private string ResolveCachedDomain(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return "N/A";
        return _rdnsCache.TryGetValue(ip, out string? cached) ? cached : ip;
    }

    /// <summary>
    /// [TriggerReverseDnsIfNeeded] キャッシュに存在しないクライアント IP に対して非同期の逆引き DNS 解決を開始します。
    /// </summary>
    /// <param name="ip">解決対象の IP アドレス文字列。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。ループバックアドレスは DNS 問い合わせを行わず即座にキャッシュへ登録し、外部問い合わせは 1500ms でタイムアウトします。
    /// </remarks>
    private void TriggerReverseDnsIfNeeded(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || _rdnsCache.ContainsKey(ip)) return;
        if (IPAddress.TryParse(ip, out IPAddress? parsed) && IPAddress.IsLoopback(parsed))
        {
            _rdnsCache[ip] = ip;
            return;
        }
        if (!_rdnsPending.TryAdd(ip, 0)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
                IPHostEntry entry = await Dns.GetHostEntryAsync(ip, cts.Token);
                _rdnsCache[ip] = string.IsNullOrWhiteSpace(entry.HostName) ? ip : entry.HostName;
            }
            catch
            {
                _rdnsCache[ip] = ip;
            }
            finally
            {
                _rdnsPending.TryRemove(ip, out _);
            }
        });
    }
}

