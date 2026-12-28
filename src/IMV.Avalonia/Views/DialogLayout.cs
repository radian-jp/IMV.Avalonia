using Avalonia.Controls;

namespace IMV.Views;

/// <summary>
/// 設定などの画面の大きさの調整
/// </summary>
internal static class DialogLayout
{
    /// <summary>
    /// 全体のフォントの大きさ（既定は 14）に対する倍率
    /// </summary>
    public static double GetFontScale(Window window)
        => window.TryFindResource("ControlContentThemeFontSize", out var size) && size is double value ? value / 14.0 : 1.0;

    /// <summary>
    /// 文字を大きくした場合は画面も広げ、表示する前に、デスクトップの作業領域に収まる大きさにする。
    /// </summary>
    public static void FitToScreen(this Window window)
    {
        var scale = Math.Max(1.0, GetFontScale(window));
        window.Width *= scale;
        window.Height *= scale;

        if (window.Screens.Primary is not { } screen)
            return;

        // タイトルバーと枠の分を残す
        var workArea = screen.WorkingArea.ToRect(screen.Scaling);
        window.Width = Math.Min(window.Width, workArea.Width - 20);
        window.Height = Math.Min(window.Height, workArea.Height - 48);
    }
}
