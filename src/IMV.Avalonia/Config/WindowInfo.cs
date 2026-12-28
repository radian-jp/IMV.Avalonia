namespace IMV.Config;

using Avalonia;
using Avalonia.Controls;
using System.Runtime.InteropServices;

/// <summary>
/// ウィンドウの位置・サイズ・状態。
/// 「枠を含むサイズ」「プライマリ画面基準の論理座標」で保持する。
/// </summary>
public class WindowInfo
{
    public double? Left { get; set; } = null;
    public double? Top { get; set; } = null;
    public double Width { get; set; } = 1000;
    public double Height { get; set; } = 600;
    public WindowState State { get; set; } = WindowState.Normal;

    public static WindowInfo FromWindow(Window window)
    {
        var info = new WindowInfo
        {
            // 最小化・全画面は次回起動時の状態として扱わない
            State = window.WindowState is WindowState.Maximized or WindowState.FullScreen
                ? WindowState.Maximized
                : WindowState.Normal
        };

        var scaling = window.Screens.Primary?.Scaling ?? 1.0;

        // 最大化中でも、復元時の位置とサイズを保存する
        var bounds = GetNormalBounds(window)
            ?? new PixelRect(window.Position, PixelSize.FromSize(window.FrameSize ?? window.ClientSize, scaling));

        info.Left = Math.Max(0, bounds.X / scaling);
        info.Top = Math.Max(0, bounds.Y / scaling);
        info.Width = bounds.Width / scaling;
        info.Height = bounds.Height / scaling;
        return info;
    }

    /// <summary>
    /// ウィンドウを表示する前に呼び出し、位置・サイズ・状態を復元する。
    /// </summary>
    public void Restore(Window window)
    {
        var state = State == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        var screen = window.Screens.Primary;
        if (screen == null)
        {
            window.Width = Width;
            window.Height = Height;
            window.WindowState = state;
            return;
        }

        // デスクトップの作業領域を取得（タスクバー分を引いた領域）
        var scaling = screen.Scaling;
        var workArea = screen.WorkingArea.ToRect(scaling);

        // --- ウィンドウサイズの決定 ---
        var width = Math.Min(Width, workArea.Width);
        var height = Math.Min(Height, workArea.Height);
        window.Width = width;
        window.Height = height;

        // --- ウィンドウ位置の決定 ---
        PixelPoint? position = null;
        if (Left.HasValue && Top.HasValue)
        {
            // はみ出し補正（ウィンドウが画面から完全に消えないように 100px 残す）
            var left = Math.Clamp(Left.Value, workArea.Left, workArea.Right - 100);
            var top = Math.Clamp(Top.Value, workArea.Top, workArea.Bottom - 100);

            position = PixelPoint.FromPoint(new Point(left, top), scaling);
            window.Position = position.Value;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
        }
        else
        {
            // 初回起動時は中央へ
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        // ウィンドウ状態を復元
        window.WindowState = state;

        // Avalonia の Width / Height は枠を含まないため、枠の大きさが確定する表示後に、枠を含むサイズへ合わせる
        var frameSize = PixelSize.FromSize(new Size(width, height), scaling);
        window.Opened += OnOpened;

        void OnOpened(object? sender, EventArgs e)
        {
            window.Opened -= OnOpened;
            SetNormalBounds(window, position, frameSize);
        }
    }

    /// <summary>
    /// 全画面表示のウィンドウを、画面と同じ位置とサイズに合わせる。
    /// </summary>
    public static void FitToScreen(Window window)
    {
        const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        if (window.Screens.ScreenFromWindow(window) is { Bounds: var bounds } &&
            window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var hwnd })
        {
            SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    #region 通常表示時の位置とサイズ（枠を含む、物理ピクセル）

    private static PixelRect? GetNormalBounds(Window window)
    {
        if (!TryGetPlacement(window, out _, out var placement))
            return null;

        var offset = GetWorkspaceOffset(window);
        var rect = placement.NormalPosition;
        return new PixelRect(rect.Left + offset.X, rect.Top + offset.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private static void SetNormalBounds(Window window, PixelPoint? position, PixelSize size)
    {
        if (!TryGetPlacement(window, out var hwnd, out var placement))
            return;

        ref var rect = ref placement.NormalPosition;
        if (position is { } p)
        {
            var offset = GetWorkspaceOffset(window);
            rect.Left = p.X - offset.X;
            rect.Top = p.Y - offset.Y;
        }
        rect.Right = rect.Left + size.Width;
        rect.Bottom = rect.Top + size.Height;
        SetWindowPlacement(hwnd, in placement);
    }

    /// <summary>
    /// WINDOWPLACEMENT は作業領域を原点とするため、画面座標との差を求める。（タスクバーが上か左にある場合に生じる）
    /// </summary>
    private static PixelPoint GetWorkspaceOffset(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        return screen == null
            ? default
            : new PixelPoint(screen.WorkingArea.X - screen.Bounds.X, screen.WorkingArea.Y - screen.Bounds.Y);
    }

    private static bool TryGetPlacement(Window window, out IntPtr hwnd, out WindowPlacement placement)
    {
        placement = new WindowPlacement { Length = (uint)Marshal.SizeOf<WindowPlacement>() };
        var handle = window.TryGetPlatformHandle();
        hwnd = handle?.HandleDescriptor == "HWND" ? handle.Handle : IntPtr.Zero;
        return hwnd != IntPtr.Zero && GetWindowPlacement(hwnd, ref placement);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public uint Length, Flags, ShowCmd;
        public int MinX, MinY, MaxX, MaxY;
        public NativeRect NormalPosition;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WindowPlacement placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, in WindowPlacement placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    #endregion
}
