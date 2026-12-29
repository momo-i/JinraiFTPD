// ============================================================================
// ファイル名 : DesktopWindowPlacementHelper.cs
// 機能概要   : Desktop ウィンドウサイズ・位置・最大化状態のモデル定義とマルチモニター安全クランプ処理
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// [DesktopWindowPlacement] ローカル設定ファイルへ永続化するメインウィンドウの位置・サイズ・表示状態レコードです。
/// </summary>
/// <param name="Width">通常状態（Normal）のウィンドウ幅（DIP）。</param>
/// <param name="Height">通常状態（Normal）のウィンドウ高さ（DIP）。</param>
/// <param name="X">通常状態（Normal）のウィンドウ左上 X 座標（物理ピクセル、未指定時は null）。</param>
/// <param name="Y">通常状態（Normal）のウィンドウ左上 Y 座標（物理ピクセル、未指定時は null）。</param>
/// <param name="WindowState">ウィンドウ状態（<c>Normal</c> または <c>Maximized</c>）。</param>
public sealed record DesktopWindowPlacement(
    double Width,
    double Height,
    int? X,
    int? Y,
    string WindowState = "Normal");

/// <summary>
/// [ScreenWorkingArea] 接続モニターの作業領域（タスクバー等を除く領域）と DPI スケーリングを表す構造体です。
/// </summary>
/// <param name="X">作業領域左上 X 座標（物理ピクセル）。</param>
/// <param name="Y">作業領域左上 Y 座標（物理ピクセル）。</param>
/// <param name="Width">作業領域幅（物理ピクセル）。</param>
/// <param name="Height">作業領域高さ（物理ピクセル）。</param>
/// <param name="Scaling">モニターの DPI スケーリング倍率（既定値 1.0）。</param>
/// <param name="IsPrimary">プライマリモニターの場合は true。</param>
public readonly record struct ScreenWorkingArea(
    int X,
    int Y,
    int Width,
    int Height,
    double Scaling = 1.0,
    bool IsPrimary = false);

/// <summary>
/// [ResolvedWindowPlacement] スクリーン境界クランプ・異常値フォールバック適用後の復元用ウィンドウ配置です。
/// </summary>
/// <param name="Width">復元するウィンドウ幅（DIP）。</param>
/// <param name="Height">復元するウィンドウ高さ（DIP）。</param>
/// <param name="X">復元する左上 X 座標（物理ピクセル、位置指定なしの場合は null）。</param>
/// <param name="Y">復元する左上 Y 座標（物理ピクセル、位置指定なしの場合は null）。</param>
/// <param name="IsMaximized">最大化状態で復元する場合は true。</param>
public sealed record ResolvedWindowPlacement(
    double Width,
    double Height,
    int? X,
    int? Y,
    bool IsMaximized);

/// <summary>
/// [DesktopWindowPlacementHelper] ウィンドウ配置の保存正規化およびマルチモニター環境変更時の安全クランプを提供します。
/// </summary>
public static class DesktopWindowPlacementHelper
{
    /// <summary>初回起動時および異常値フォールバック時の既定ウィンドウ幅（DIP）。</summary>
    public const double DefaultWidth = 1280.0;

    /// <summary>初回起動時および異常値フォールバック時の既定ウィンドウ高さ（DIP）。</summary>
    public const double DefaultHeight = 820.0;

    /// <summary>ウィンドウの最小幅（DIP）。</summary>
    public const double MinWidth = 960.0;

    /// <summary>ウィンドウの最小高さ（DIP）。</summary>
    public const double MinHeight = 640.0;

    /// <summary>異常な極大サイズとして除外する上限値（DIP）。</summary>
    public const double MaxReasonableDimension = 16384.0;

    /// <summary>
    /// [NormalizeWindowStateForSave] 保存対象のウィンドウ状態文字列を <c>Maximized</c> または <c>Normal</c> へ正規化します。
    /// </summary>
    /// <param name="windowState">現在のウィンドウ状態名。</param>
    /// <returns><c>Maximized</c>（大文字小文字無視）の場合は <c>Maximized</c>、それ以外（<c>Minimized</c> 含む）は <c>Normal</c>。</returns>
    /// <remarks>
    /// 注意点：最小化状態（Minimized）は次回起動時に復元しないため常に Normal へ変換します。
    /// </remarks>
    public static string NormalizeWindowStateForSave(string? windowState) =>
        string.Equals(windowState, "Maximized", StringComparison.OrdinalIgnoreCase)
            ? "Maximized"
            : "Normal";

    /// <summary>
    /// [IsValidDimension] 指定された幅・高さが有限かつ許容範囲内（最小値以上・上限値以下）かを判定します。
    /// </summary>
    /// <param name="value">検証対象の寸法（DIP）。</param>
    /// <param name="minValue">許容する最小値（DIP）。</param>
    /// <returns>有効な寸法であれば true、NaN/無限大/範囲外の場合は false。</returns>
    public static bool IsValidDimension(double value, double minValue) =>
        !double.IsNaN(value) &&
        !double.IsInfinity(value) &&
        value >= minValue &&
        value <= MaxReasonableDimension;

    /// <summary>
    /// [ResolveRestoredPlacement] 保存済みウィンドウ配置を現在のモニター作業領域内へ安全にクランプして復元値を算出します。
    /// </summary>
    /// <param name="saved">保存済みウィンドウ配置（未保存時は null）。</param>
    /// <param name="screens">現在利用可能な全モニターの作業領域一覧。</param>
    /// <param name="defaultWidth">フォールバック時の既定幅（DIP）。</param>
    /// <param name="defaultHeight">フォールバック時の既定高さ（DIP）。</param>
    /// <param name="minWidth">ウィンドウ最小幅（DIP）。</param>
    /// <param name="minHeight">ウィンドウ最小高さ（DIP）。</param>
    /// <returns>安全に補正済みの復元用配置情報。</returns>
    /// <remarks>
    /// 注意点：切断済みモニターの座標や異常値・Minimized 状態が保存されていても、画面内に収まる有効な配置へフォールバックします。
    /// </remarks>
    public static ResolvedWindowPlacement ResolveRestoredPlacement(
        DesktopWindowPlacement? saved,
        IReadOnlyList<ScreenWorkingArea> screens,
        double defaultWidth = DefaultWidth,
        double defaultHeight = DefaultHeight,
        double minWidth = MinWidth,
        double minHeight = MinHeight)
    {
        if (saved is null)
        {
            return new ResolvedWindowPlacement(defaultWidth, defaultHeight, null, null, false);
        }

        double width = IsValidDimension(saved.Width, minWidth) ? saved.Width : defaultWidth;
        double height = IsValidDimension(saved.Height, minHeight) ? saved.Height : defaultHeight;
        bool isMaximized = string.Equals(saved.WindowState, "Maximized", StringComparison.OrdinalIgnoreCase);

        List<ScreenWorkingArea> validScreens = screens
            .Where(s => s.Width > 0 && s.Height > 0)
            .ToList();

        if (validScreens.Count == 0)
        {
            return new ResolvedWindowPlacement(width, height, null, null, isMaximized);
        }

        ScreenWorkingArea primary = validScreens.FirstOrDefault(s => s.IsPrimary);
        if (primary.Width <= 0 || primary.Height <= 0)
        {
            primary = validScreens[0];
        }

        ScreenWorkingArea target = primary;
        bool hasSavedPos = saved.X.HasValue && saved.Y.HasValue;

        if (hasSavedPos)
        {
            long bestOverlapArea = 0;
            foreach (ScreenWorkingArea s in validScreens)
            {
                double sScale = s.Scaling > 0 ? s.Scaling : 1.0;
                int winW = Math.Max(1, (int)Math.Round(width * sScale));
                int winH = Math.Max(1, (int)Math.Round(height * sScale));

                long overlapArea = ComputeIntersectionArea(
                    saved.X!.Value, saved.Y!.Value, winW, winH,
                    s.X, s.Y, s.Width, s.Height);

                if (overlapArea > bestOverlapArea)
                {
                    bestOverlapArea = overlapArea;
                    target = s;
                }
            }
        }

        double scale = target.Scaling > 0 ? target.Scaling : 1.0;
        double maxWorkW = target.Width / scale;
        double maxWorkH = target.Height / scale;

        width = Math.Min(width, maxWorkW);
        width = maxWorkW >= minWidth ? Math.Max(width, minWidth) : Math.Max(320.0, maxWorkW);

        height = Math.Min(height, maxWorkH);
        height = maxWorkH >= minHeight ? Math.Max(height, minHeight) : Math.Max(240.0, maxWorkH);

        if (!hasSavedPos)
        {
            return new ResolvedWindowPlacement(width, height, null, null, isMaximized);
        }

        int winPxW = Math.Max(1, (int)Math.Round(width * scale));
        int winPxH = Math.Max(1, (int)Math.Round(height * scale));
        int maxX = Math.Max(target.X, target.X + target.Width - winPxW);
        int maxY = Math.Max(target.Y, target.Y + target.Height - winPxH);

        int clampedX = Math.Clamp(saved.X!.Value, target.X, maxX);
        int clampedY = Math.Clamp(saved.Y!.Value, target.Y, maxY);

        return new ResolvedWindowPlacement(width, height, clampedX, clampedY, isMaximized);
    }

    /// <summary>
    /// [ComputeIntersectionArea] 2 つの矩形の重なり面積（物理ピクセル^2）を算出します。
    /// </summary>
    /// <param name="ax">矩形 A 左上 X。</param>
    /// <param name="ay">矩形 A 左上 Y。</param>
    /// <param name="aw">矩形 A 幅。</param>
    /// <param name="ah">矩形 A 高さ。</param>
    /// <param name="bx">矩形 B 左上 X。</param>
    /// <param name="by">矩形 B 左上 Y。</param>
    /// <param name="bw">矩形 B 幅。</param>
    /// <param name="bh">矩形 B 高さ。</param>
    /// <returns>重なり面積。交差しない場合は 0。</returns>
    private static long ComputeIntersectionArea(
        int ax, int ay, int aw, int ah,
        int bx, int by, int bw, int bh)
    {
        long left = Math.Max((long)ax, bx);
        long top = Math.Max((long)ay, by);
        long right = Math.Min((long)ax + aw, (long)bx + bw);
        long bottom = Math.Min((long)ay + ah, (long)by + bh);

        long iw = right - left;
        long ih = bottom - top;
        return (iw > 0 && ih > 0) ? iw * ih : 0L;
    }
}

