// ============================================================================
// ファイル名 : TrafficMetricsCollector.cs
// 機能概要   : エンジンの累計送受信バイト数から 1 秒ごとの転送速度を算出し、最大 600 件のリングバッファへ時系列蓄積するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Application.Telemetry;

/// <summary>
/// [TrafficSamplePoint] 1 秒サンプリング間隔ごとの送受信バイトレート（bytes/sec）を表す時系列ポイントレコードです。
/// </summary>
/// <param name="TimestampUtc">サンプリング時刻（UTC）。</param>
/// <param name="OutBytesPerSec">送信（Out）バイトレート（bytes/sec）。</param>
/// <param name="InBytesPerSec">受信（In）バイトレート（bytes/sec）。</param>
public sealed record TrafficSamplePoint(
    DateTimeOffset TimestampUtc,
    double OutBytesPerSec,
    double InBytesPerSec);

/// <summary>
/// [TrafficHistorySnapshot] 現在の転送速度・累計送受信バイト数・時系列ポイント配列を含む履歴スナップショットレコードです。
/// </summary>
/// <param name="CurrentOutBytesPerSec">最新の送信バイトレート（bytes/sec）。</param>
/// <param name="CurrentInBytesPerSec">最新の受信バイトレート（bytes/sec）。</param>
/// <param name="TotalOutBytes">累積送信バイト数。</param>
/// <param name="TotalInBytes">累積受信バイト数。</param>
/// <param name="Points">古い順（昇順）に並んだ時系列サンプルポイント配列。</param>
public sealed record TrafficHistorySnapshot(
    double CurrentOutBytesPerSec,
    double CurrentInBytesPerSec,
    long TotalOutBytes,
    long TotalInBytes,
    IReadOnlyList<TrafficSamplePoint> Points);

/// <summary>
/// [ITrafficMetricsCollector] トラフィック時系列サンプリングと履歴参照を提供するサービスインターフェースです。
/// </summary>
public interface ITrafficMetricsCollector
{
    /// <summary>
    /// [SampleOnce] 現在の累計送受信バイト数を読み取り、前回サンプルとの増分から 1 ポイント分のレートを算出・蓄積します。
    /// </summary>
    void SampleOnce();

    /// <summary>
    /// [GetHistory] 指定された秒数（60〜600 秒）の直近トラフィック履歴スナップショットを取得します。
    /// </summary>
    /// <param name="seconds">取得対象の直近秒数（既定値 300、60〜600 にクランプされます）。</param>
    /// <returns>現在値・累計値・時系列ポイントを含む <see cref="TrafficHistorySnapshot"/>。</returns>
    TrafficHistorySnapshot GetHistory(int seconds = TrafficMetricsCollector.DefaultQuerySeconds);
}

/// <summary>
/// [TrafficMetricsCollector] 固定長（600 件＝直近 10 分）のスレッドセーフなリングバッファで 1 秒間隔の送受信速度を蓄積します。
/// </summary>
public sealed class TrafficMetricsCollector(
    IDashboardTelemetryService telemetry,
    TimeProvider? timeProvider = null) : ITrafficMetricsCollector
{
    /// <summary>リングバッファに保持する最大サンプル数（1 秒間隔で 10 分＝600 件）。</summary>
    public const int MaxSamples = 600;

    /// <summary>履歴 API の最小取得秒数（1 分＝60 秒）。</summary>
    public const int MinQuerySeconds = 60;

    /// <summary>履歴 API の既定取得秒数（5 分＝300 秒）。</summary>
    public const int DefaultQuerySeconds = 300;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly object _lock = new();
    private readonly TrafficSamplePoint[] _ring = new TrafficSamplePoint[MaxSamples];
    private int _head;
    private int _count;
    private bool _hasBaseline;
    private long _lastTotalOutBytes;
    private long _lastTotalInBytes;
    private DateTimeOffset _lastSampleAtUtc;
    private double _currentOutBytesPerSec;
    private double _currentInBytesPerSec;

    /// <inheritdoc />
    public void SampleOnce()
    {
        EngineTelemetrySnapshot snapshot = telemetry.GetEngineSnapshot();
        DateTimeOffset now = _time.GetUtcNow();
        long totalOut = Math.Max(0, snapshot.BytesSentTotal);
        long totalIn = Math.Max(0, snapshot.BytesReceivedTotal);

        lock (_lock)
        {
            double outBps = 0;
            double inBps = 0;

            if (_hasBaseline)
            {
                double elapsedSeconds = (now - _lastSampleAtUtc).TotalSeconds;
                if (elapsedSeconds < 0.001)
                {
                    elapsedSeconds = 1.0;
                }

                // エンジン再接続などでカウンタがリセットされた場合も負値にせず安全に増分を算出します
                long deltaOut = totalOut >= _lastTotalOutBytes ? totalOut - _lastTotalOutBytes : totalOut;
                long deltaIn = totalIn >= _lastTotalInBytes ? totalIn - _lastTotalInBytes : totalIn;
                outBps = Math.Round(deltaOut / elapsedSeconds, 2);
                inBps = Math.Round(deltaIn / elapsedSeconds, 2);
            }
            else
            {
                _hasBaseline = true;
            }

            _lastTotalOutBytes = totalOut;
            _lastTotalInBytes = totalIn;
            _lastSampleAtUtc = now;
            _currentOutBytesPerSec = outBps;
            _currentInBytesPerSec = inBps;

            var point = new TrafficSamplePoint(now, outBps, inBps);
            if (_count < MaxSamples)
            {
                int writeIdx = (_head + _count) % MaxSamples;
                _ring[writeIdx] = point;
                _count++;
            }
            else
            {
                _ring[_head] = point;
                _head = (_head + 1) % MaxSamples;
            }
        }
    }

    /// <inheritdoc />
    public TrafficHistorySnapshot GetHistory(int seconds = DefaultQuerySeconds)
    {
        int clampedSeconds = Math.Clamp(seconds, MinQuerySeconds, MaxSamples);
        EngineTelemetrySnapshot engineSnap = telemetry.GetEngineSnapshot();
        long totalOut = Math.Max(0, engineSnap.BytesSentTotal);
        long totalIn = Math.Max(0, engineSnap.BytesReceivedTotal);

        lock (_lock)
        {
            int takeCount = Math.Min(_count, clampedSeconds);
            var points = new TrafficSamplePoint[takeCount];
            if (takeCount > 0)
            {
                int skip = _count - takeCount;
                for (int i = 0; i < takeCount; i++)
                {
                    int idx = (_head + skip + i) % MaxSamples;
                    points[i] = _ring[idx];
                }
            }

            return new TrafficHistorySnapshot(
                _currentOutBytesPerSec,
                _currentInBytesPerSec,
                Math.Max(totalOut, _lastTotalOutBytes),
                Math.Max(totalIn, _lastTotalInBytes),
                points);
        }
    }
}

