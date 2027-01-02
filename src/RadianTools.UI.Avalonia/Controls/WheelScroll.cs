using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RadianTools.UI.Windows.Interop;

namespace RadianTools.UI.Controls;

/// <summary>
/// 高さの揃った項目の一覧を、Windows の設定の行数と同じ段数だけ、ホイールで動かす。
/// </summary>
/// <remarks>
/// Avalonia は、Windows の設定を使わず、1 目盛りで常に 50 だけ動かす。項目が大きい一覧では少ししか進まない。
/// </remarks>
internal static class WheelScroll
{
    /// <summary>1 目盛りで動かす行数を調べる処理。テストで変える</summary>
    internal static Func<uint> GetLines { get; set; } = ReadLines;

    public static void Attach(ListBox list)
        => list.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) => OnWheel(list, e), RoutingStrategies.Tunnel);

    /// <summary>
    /// 1 目盛りで動かす段数。続きだと分かるよう、見えている段のうち 1 段は残す
    /// </summary>
    /// <param name="lines">Windows の設定の行数。「1 画面ずつ」の場合は WHEEL_PAGESCROLL</param>
    internal static int GetRows(uint lines, double viewportHeight, double rowHeight)
    {
        var visible = (int)Math.Clamp(viewportHeight / rowHeight + 0.001, 1, int.MaxValue);
        return lines == Constants.WHEEL_PAGESCROLL ? visible : (int)Math.Min(lines, Math.Max(1, visible - 1));
    }

    private static void OnWheel(ListBox list, PointerWheelEventArgs e)
    {
        // 横のスクロールと、タッチパッドなどの目盛りより細かい動きは、Avalonia に任せる
        if (e.Delta.X != 0 || e.Delta.Y == 0 || e.Delta.Y != Math.Truncate(e.Delta.Y) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            return;

        var rowHeight = list.GetRealizedContainers().FirstOrDefault(x => x.Bounds.Height > 0)?.Bounds.Height ?? 0;
        if (rowHeight <= 0 || list.FindDescendantOfType<ScrollViewer>() is not { } viewer)
            return;

        var max = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        var offset = viewer.Offset.Y - e.Delta.Y * GetRows(GetLines(), viewer.Viewport.Height, rowHeight) * rowHeight;
        viewer.Offset = viewer.Offset.WithY(Math.Clamp(offset, 0, max));
        e.Handled = true;
    }

    private static unsafe uint ReadLines()
    {
        uint lines;
        return User32.SystemParametersInfoW(Constants.SPI_GETWHEELSCROLLLINES, 0, &lines, 0) ? lines : 3;
    }
}
