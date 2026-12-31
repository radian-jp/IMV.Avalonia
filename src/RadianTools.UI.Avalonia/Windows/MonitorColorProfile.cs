using RadianTools.UI.Windows.Interop;

namespace RadianTools.UI.Windows;

/// <summary>
/// Windows でモニターに割り当てられた、色のプロファイル（ICC）を調べる。
/// </summary>
public static class MonitorColorProfile
{
    /// <summary>
    /// ウィンドウがあるモニターを取得する。またがっている場合は、重なる面積が一番広いモニターにする。
    /// </summary>
    public static HMONITOR GetMonitor(HWND window) => User32.MonitorFromWindow(window, Constants.MONITOR_DEFAULTTONEAREST);

    /// <returns>プロファイルのパス。割り当てられていない場合と、Windows の Advanced Color（HDR など）が有効な場合は null</returns>
    public static unsafe string? GetPath(HMONITOR monitor)
    {
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (!User32.GetMonitorInfoW(monitor, (MONITORINFO*)&info))
            return null;

        var dc = Gdi32.CreateDCW(null, (char*)&info.szDevice, null, null);
        if (dc.IsNull)
            return null;

        try
        {
            var length = 1024u;
            var path = stackalloc char[(int)length];
            return Gdi32.GetICMProfileW(dc, &length, path) ? new string(path) : null;
        }
        finally
        {
            Gdi32.DeleteDC(dc);
        }
    }
}
