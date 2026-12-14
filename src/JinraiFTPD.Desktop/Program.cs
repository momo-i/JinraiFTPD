// ============================================================================
// ファイル名 : Program.cs
// 機能概要   : デスクトップ管理コンソールのエントリポイントと Avalonia ビルダー構成
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using Avalonia;

namespace JinraiFTPD.Desktop;

/// <summary>
/// アプリケーションの起動エントリポイントおよび Avalonia ビルダーを提供する静的クラスです。
/// </summary>
internal static class Program
{
    /// <summary>
    /// [Main] 未処理例外ハンドラを登録し、Avalonia デスクトップアプリケーションを起動します。
    /// </summary>
    /// <param name="args">コマンドライン引数配列。</param>
    /// <remarks>
    /// 注意点：Windows COM/UI 連携のため STAThread 属性が必要です。
    /// </remarks>
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine($"Unhandled domain exception: {e.ExceptionObject}");
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Console.Error.WriteLine($"Unobserved task exception: {e.Exception}");
            e.SetObserved();
        };

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// [BuildAvaloniaApp] プラットフォーム検出とトレースログ設定を有効化した AppBuilder を構築します。
    /// </summary>
    /// <returns>構成済みの AppBuilder インスタンス。</returns>
    /// <remarks>
    /// 注意点：Avalonia デザイナープレビューからも参照される規約メソッドです。
    /// </remarks>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
