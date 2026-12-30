using Avalonia.Controls;
using Avalonia.Threading;
using RadianTools.UI.Windows.Interop;
using System.Runtime.InteropServices;
using static RadianTools.UI.Windows.Interop.Constants;

namespace RadianTools.UI.Windows;

/// <summary>
/// ドライブと、スマートフォンなどの機器の追加や取り外しを、ウィンドウへの通知（WM_DEVICECHANGE）で検出するクラス。
/// </summary>
/// <remarks>
/// USB メモリを「取り出し」で切り離した場合は、実際に抜くまで WM_DEVICECHANGE が届かないため、シェルの変更通知も受け取る。
/// </remarks>
internal sealed unsafe class DriveChangeWatcher : IDisposable
{
    /// <summary>シェルの変更通知を受け取るためのメッセージ</summary>
    private static readonly uint WM_SHELLCHANGE = RegisterMessage("RadianTools.UI.DriveChangeWatcher");

    /// <summary>1回の抜き差しで通知が続けて届くことがあるため、最後の通知から少し待つ</summary>
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    private readonly TopLevel _topLevel;
    private readonly DispatcherTimer _timer;
    private readonly uint _shellNotifyId;
    private readonly void* _deviceNotify;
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
            var entry = new SHChangeNotifyEntry { fRecursive = new BOOL(true) };
            _shellNotifyId = Shell32.SHChangeNotifyRegister(
                handle.Handle,
                (int)SHCNRF_ShellLevel,
                (int)(SHCNE_MEDIAINSERTED | SHCNE_MEDIAREMOVED | SHCNE_DRIVEREMOVED | SHCNE_DRIVEADD),
                WM_SHELLCHANGE,
                1,
                &entry);

            // スマートフォンなどは、ドライブと違い、登録しないと通知が届かない
            var filter = new DEV_BROADCAST_DEVICEINTERFACE_W
            {
                dbcc_size = (uint)sizeof(DEV_BROADCAST_DEVICEINTERFACE_W),
                dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE,
                dbcc_classguid = Guids.GUID_DEVINTERFACE_WPD
            };
            _deviceNotify = User32.RegisterDeviceNotificationW((void*)handle.Handle, &filter, 0);
        }
    }

    /// <summary>ドライブの追加や取り外しがあったときに発生する。名前だけが変わった場合や、結果として変化がない場合もある</summary>
    public event EventHandler? Changed;

    /// <inheritdoc/>
    public void Dispose()
    {
        _timer.Stop();
        if (_shellNotifyId != 0)
            Shell32.SHChangeNotifyDeregister(_shellNotifyId);
        if (_deviceNotify != null)
            User32.UnregisterDeviceNotification(_deviceNotify);
        Win32Properties.RemoveWndProcHookCallback(_topLevel, WndProc);
        if (_topLevel is WindowBase window)
            window.Activated -= OnActivated;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // lParam の先頭は DEV_BROADCAST_HDR（サイズ、種類の順）
        if (msg == WM_DEVICECHANGE
            && (uint)wParam is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE
            && lParam != IntPtr.Zero
            && (uint)Marshal.ReadInt32(lParam, sizeof(int)) is DBT_DEVTYP_VOLUME or DBT_DEVTYP_DEVICEINTERFACE)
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

    private static uint RegisterMessage(string name)
    {
        fixed (char* pName = name)
            return User32.RegisterWindowMessageW(pName);
    }
}
