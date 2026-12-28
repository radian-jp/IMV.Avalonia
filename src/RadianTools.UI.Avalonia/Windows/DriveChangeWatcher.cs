using Avalonia.Controls;
using Avalonia.Threading;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Windows;

/// <summary>
/// ドライブと、スマートフォンなどの機器の追加や取り外しを、ウィンドウへの通知（WM_DEVICECHANGE）で検出するクラス。
/// </summary>
/// <remarks>
/// USB メモリを「取り出し」で切り離した場合は、実際に抜くまで WM_DEVICECHANGE が届かないため、シェルの変更通知も受け取る。
/// </remarks>
internal sealed class DriveChangeWatcher : IDisposable
{
    private const uint WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int DBT_DEVTYP_VOLUME = 2;
    private const int DBT_DEVTYP_DEVICEINTERFACE = 5;

    /// <summary>スマートフォンなど、ドライブとして見えない機器（GUID_DEVINTERFACE_WPD）</summary>
    private static readonly Guid PortableDeviceInterface = new("6AC27878-A6FA-4155-BA85-F98F491D4F33");

    private const int SHCNRF_ShellLevel = 0x0002;
    private const int SHCNE_MEDIAINSERTED = 0x0020;
    private const int SHCNE_MEDIAREMOVED = 0x0040;
    private const int SHCNE_DRIVEREMOVED = 0x0080;
    private const int SHCNE_DRIVEADD = 0x0100;

    /// <summary>シェルの変更通知を受け取るためのメッセージ</summary>
    private static readonly uint WM_SHELLCHANGE = RegisterWindowMessageW("RadianTools.UI.DriveChangeWatcher");

    /// <summary>1回の抜き差しで通知が続けて届くことがあるため、最後の通知から少し待つ</summary>
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    private readonly TopLevel _topLevel;
    private readonly DispatcherTimer _timer;
    private readonly uint _shellNotifyId;
    private readonly IntPtr _deviceNotify;
    private string _drives = GetDrives();

    /// <param name="topLevel">通知を受け取るウィンドウ</param>
    public DriveChangeWatcher(TopLevel topLevel)
    {
        _topLevel = topLevel;
        _timer = new DispatcherTimer(Delay, DispatcherPriority.Background, OnTick);
        _timer.Stop();

        Win32Properties.AddWndProcHookCallback(topLevel, WndProc);
        if (topLevel is WindowBase window)
            window.Activated += OnActivated;

        if (topLevel.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle)
        {
            // PIDL が null の場合は、デスクトップ以下のすべてが対象になる
            var entry = new SHChangeNotifyEntry { Recursive = 1 };
            _shellNotifyId = SHChangeNotifyRegister(
                handle.Handle,
                SHCNRF_ShellLevel,
                SHCNE_MEDIAINSERTED | SHCNE_MEDIAREMOVED | SHCNE_DRIVEREMOVED | SHCNE_DRIVEADD,
                WM_SHELLCHANGE,
                1,
                in entry);

            // ドライブと違い、登録しないと通知が届かない
            var filter = new DevBroadcastDeviceInterface
            {
                Size = Marshal.SizeOf<DevBroadcastDeviceInterface>(),
                DeviceType = DBT_DEVTYP_DEVICEINTERFACE,
                ClassGuid = PortableDeviceInterface
            };
            _deviceNotify = RegisterDeviceNotificationW(handle.Handle, in filter, 0);
        }
    }

    /// <summary>ドライブの追加や取り外しがあったときに発生する。名前だけが変わった場合や、結果として変化がない場合もある</summary>
    public event EventHandler? Changed;

    /// <inheritdoc/>
    public void Dispose()
    {
        _timer.Stop();
        if (_shellNotifyId != 0)
            SHChangeNotifyDeregister(_shellNotifyId);
        if (_deviceNotify != IntPtr.Zero)
            UnregisterDeviceNotification(_deviceNotify);
        Win32Properties.RemoveWndProcHookCallback(_topLevel, WndProc);
        if (_topLevel is WindowBase window)
            window.Activated -= OnActivated;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // lParam の先頭は DEV_BROADCAST_HDR（サイズ、種類の順）
        if (msg == WM_DEVICECHANGE
            && (int)wParam is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE
            && lParam != IntPtr.Zero
            && Marshal.ReadInt32(lParam, sizeof(int)) is DBT_DEVTYP_VOLUME or DBT_DEVTYP_DEVICEINTERFACE)
        {
            Restart();
        }
        else if (msg == WM_SHELLCHANGE && msg != 0)
        {
            Restart();
        }
        return IntPtr.Zero;
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        // 通知が届かない変化を補う。ドライブへのアクセスを避けるため、基本的には文字だけを比べる。
        // リムーバブルドライブは、文字が同じでも中身が取り出されていることがある
        if (GetDrives() != _drives || DriveInfo.GetDrives().Any(x => x.DriveType == DriveType.Removable))
            Restart();
    }

    private void Restart()
    {
        _timer.Stop();
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        _drives = GetDrives();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string GetDrives() => string.Concat(Environment.GetLogicalDrives());

    [StructLayout(LayoutKind.Sequential)]
    private struct SHChangeNotifyEntry
    {
        public IntPtr Pidl;
        public int Recursive;
    }

    /// <summary>DEV_BROADCAST_DEVICEINTERFACE_W</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DevBroadcastDeviceInterface
    {
        public int Size;
        public int DeviceType;
        public int Reserved;
        public Guid ClassGuid;
        public int Name;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr RegisterDeviceNotificationW(IntPtr recipient, in DevBroadcastDeviceInterface filter, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    [DllImport("shell32.dll")]
    private static extern uint SHChangeNotifyRegister(
        IntPtr hWnd, int sources, int events, uint message, int count, in SHChangeNotifyEntry entries);

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHChangeNotifyDeregister(uint id);
}
