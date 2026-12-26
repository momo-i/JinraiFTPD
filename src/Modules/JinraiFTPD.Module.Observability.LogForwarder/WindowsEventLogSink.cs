// ============================================================================
// ファイル名 : WindowsEventLogSink.cs
// 機能概要   : advapi32.dll P/Invoke（SafeHandle）を用いたゼロ依存 Windows イベントログ出力シンク
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [IWindowsEventLogSink] Windows イベントログ出力シンク契約です。
/// </summary>
public interface IWindowsEventLogSink
{
    /// <summary>
    /// [Write] 統一イベントを Windows Application イベントログへ記録します。
    /// </summary>
    SinkSendResult Write(LogForwarderEvent ev);
}

/// <summary>
/// [WindowsEventLogSink] 外部 NuGet 非依存で <c>advapi32.dll</c> の <c>RegisterEventSourceW</c> / <c>ReportEventW</c> を呼び出す実装です。
/// </summary>
/// <remarks>
/// 注意点：非 Windows 環境では例外を送出せず安全にスキップします。権限不足等で書き込みに失敗してもホストは停止しません。
/// </remarks>
public sealed class WindowsEventLogSink : IWindowsEventLogSink
{
    private const ushort EventLogErrorType = 0x0001;
    private const ushort EventLogWarningType = 0x0002;
    private const ushort EventLogInformationType = 0x0004;

    private readonly LogForwarderOptions _options;
    private readonly ILogger<WindowsEventLogSink>? _logger;
    private readonly Func<bool> _isWindowsCheck;

    /// <summary>
    /// [WindowsEventLogSink] オプションと任意ロガーを指定してシンクを初期化します。
    /// </summary>
    public WindowsEventLogSink(LogForwarderOptions options, ILogger<WindowsEventLogSink>? logger = null)
        : this(options, logger, OperatingSystem.IsWindows)
    {
    }

    /// <summary>
    /// [WindowsEventLogSink] テスト向けに OS 判定を差し替えて初期化します。
    /// </summary>
    internal WindowsEventLogSink(
        LogForwarderOptions options,
        ILogger<WindowsEventLogSink>? logger,
        Func<bool> isWindowsCheck)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(isWindowsCheck);
        _options = options;
        _logger = logger;
        _isWindowsCheck = isWindowsCheck;
    }

    /// <inheritdoc />
    public SinkSendResult Write(LogForwarderEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);

        if (!_options.WindowsEventLogEnabled)
        {
            return new SinkSendResult(false, "Windows イベントログ出力は無効です。");
        }

        if (!_isWindowsCheck())
        {
            return new SinkSendResult(false, "Windows イベントログは Windows 環境のみ利用可能です。");
        }

        string sourceName = (_options.WindowsEventSourceName ?? string.Empty).Trim();
        if (!LogForwarderOptions.IsValidWindowsEventSourceName(sourceName))
        {
            return new SinkSendResult(false, "Windows イベントソース名が不正です。");
        }

        ushort eventType = ev.Severity switch
        {
            LogForwarderSeverity.Error => EventLogErrorType,
            LogForwarderSeverity.Warning => EventLogWarningType,
            _ => EventLogInformationType,
        };
        uint eventId = ev.EventId > 0 ? (uint)ev.EventId : (uint)LogForwarderEventIds.General;
        string payload = BuildEventLogMessage(ev, _options.GetEffectiveServerName());

        try
        {
            using SafeEventSourceHandle handle = NativeMethods.RegisterEventSourceW(null, sourceName);
            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                string msg = $"RegisterEventSourceW に失敗しました。Win32 エラー: {err} / {new Win32Exception(err).Message}";
                _logger?.LogWarning("{Message}", msg);
                return new SinkSendResult(false, msg);
            }

            string[] strings = [payload];
            bool ok = NativeMethods.ReportEventW(
                handle,
                eventType,
                wCategory: 0,
                dwEventID: eventId,
                lpUserSid: IntPtr.Zero,
                wNumStrings: (ushort)strings.Length,
                dwDataSize: 0,
                lpStrings: strings,
                lpRawData: IntPtr.Zero);

            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                string msg = $"ReportEventW に失敗しました。Win32 エラー: {err} / {new Win32Exception(err).Message}";
                _logger?.LogWarning("{Message}", msg);
                return new SinkSendResult(false, msg);
            }

            return new SinkSendResult(true, $"Windows イベントログへ記録しました。Source={sourceName}, EventID={eventId}");
        }
        catch (Exception ex)
        {
            string msg = $"Windows イベントログ出力に失敗しました: {ex.Message}";
            _logger?.LogWarning(ex, "Windows Event Log write failed (Source={SourceName}, EventID={EventId}).", sourceName, eventId);
            return new SinkSendResult(false, msg);
        }
    }

    private static string BuildEventLogMessage(LogForwarderEvent ev, string host)
    {
        string user = string.IsNullOrWhiteSpace(ev.Username) ? "-" : LogEventFormatter.SanitizeSingleLine(ev.Username);
        string ip = string.IsNullOrWhiteSpace(ev.RemoteIp) ? "-" : LogEventFormatter.SanitizeSingleLine(ev.RemoteIp);
        string path = string.IsNullOrWhiteSpace(ev.VirtualPath) ? "-" : LogEventFormatter.SanitizeSingleLine(ev.VirtualPath);
        string msg = LogEventFormatter.SanitizeSingleLine(ev.Message);
        return $"[{ev.Category}/{ev.EventType}] Host={host} User={user} IP={ip} Path={path} Message={msg}";
    }

    /// <summary>
    /// [SafeEventSourceHandle] <c>RegisterEventSourceW</c> ハンドルを確実に解放する SafeHandle です。
    /// </summary>
    private sealed class SafeEventSourceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeEventSourceHandle()
            : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle()
            => NativeMethods.DeregisterEventSource(handle);
    }

    private static class NativeMethods
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeEventSourceHandle RegisterEventSourceW(string? lpUNCServerName, string lpSourceName);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReportEventW(
            SafeEventSourceHandle hEventLog,
            ushort wType,
            ushort wCategory,
            uint dwEventID,
            IntPtr lpUserSid,
            ushort wNumStrings,
            uint dwDataSize,
            [In] string[] lpStrings,
            IntPtr lpRawData);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeregisterEventSource(IntPtr hEventLog);
    }
}
