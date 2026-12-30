using RadianTools.UI.Logging;
using RadianTools.UI.Windows.Interop;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Windows;

/// <summary>
/// USB メモリやカードリーダーなど、USB でつながっている、取り出せる記憶装置。ディスクは読まずに、ドライバーに問い合わせて調べる
/// </summary>
/// <remarks>
/// 外付けの SSD や HDD は、作業中のものを誤って取り出さないよう、エクスプローラーと同じく対象にしない。
/// USB でつながっていても、Windows からは内蔵のものと同じ「固定ディスク」に見える
/// </remarks>
public sealed unsafe class UsbStorage
{
    /// <summary>機器の識別子を表すキー（DEVPKEY_Device_InstanceId）。Cpp2CS では出力できない</summary>
    private static readonly DEVPROPKEY InstanceIdKey = new() { fmtid = new("78C34FC8-104A-4ACA-9EA4-524D52996E57"), pid = 256 };

    /// <summary>取り出しを要求する回数。中止した読み込みが、ファイルを閉じるまでに少しかかることがある</summary>
    private const int MaxTries = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>取り出しの対象になる機器。ディスクそのものではなく、USB の機器</summary>
    private readonly uint _device;

    private UsbStorage(uint device, IReadOnlyList<string> drives)
    {
        _device = device;
        Drives = drives;
    }

    /// <summary>この機器にあるすべてのドライブ（「F:\」の形）。取り出すと、すべて使えなくなる</summary>
    public IReadOnlyList<string> Drives { get; }

    /// <summary>
    /// ドライブのある USB の機器を探す。応答を待つことがあるため、UI スレッドでは呼び出さないこと
    /// </summary>
    /// <param name="drive">「F:\」の形のドライブ</param>
    /// <returns>取り出しの対象ではない場合と、調べられない場合は null</returns>
    public static UsbStorage? Find(string drive)
    {
        if (!IsRemovable(drive) || GetDiskNumber(drive) is not { } number)
            return null;

        var disks = GetDisks();
        if (!disks.TryGetValue(number, out var device))
            return null;

        // カードリーダーのように、1つの機器に複数のディスクがあることもある
        var drives = DriveInfo.GetDrives()
            .Select(x => x.Name)
            .Where(x => GetDiskNumber(x) is { } other && disks.TryGetValue(other, out var otherDevice) && otherDevice == device)
            .ToArray();

        // 固定ディスクも一緒に使えなくなる場合は、対象にしない
        return drives.All(IsRemovable) ? new UsbStorage(device, drives) : null;
    }

    /// <summary>
    /// 安全に取り出せる状態にする。使用中の場合は少し待って繰り返すため、UI スレッドでは呼び出さないこと
    /// </summary>
    /// <returns>使用中などで取り出せなかった場合は false</returns>
    public bool Eject()
    {
        var name = stackalloc char[Constants.MAX_PATH];
        for (var i = 1; ; i++)
        {
            int veto = 0;
            name[0] = '\0';
            // 理由の受け取り先を渡すと、Windows のメッセージは表示されない
            var result = Cfgmgr32.CM_Request_Device_EjectW(_device, &veto, name, Constants.MAX_PATH, 0);
            if (result == Constants.CR_SUCCESS && veto == 0)
                return true;

            if (result is not (Constants.CR_SUCCESS or Constants.CR_REMOVE_VETOED) || i >= MaxTries)
            {
                Logger.Shared.Info($"取り出せませんでした: {string.Join(" ", Drives)}（{result}, {(PNP_VETO_TYPE)veto}, {new string(name)}）");
                return false;
            }
            Thread.Sleep(RetryDelay);
        }
    }

    /// <returns>USB でつながっているディスクの番号と、取り出しの対象になる機器</returns>
    private static Dictionary<uint, uint> GetDisks()
    {
        var disks = new Dictionary<uint, uint>();
        foreach (var path in GetDiskPaths())
        {
            if (QueryDiskNumber(path) is { } number && GetRemovableDevice(path) is { } device)
                disks[number] = device;
        }
        return disks;
    }

    private static string[] GetDiskPaths()
    {
        var id = Guids.GUID_DEVINTERFACE_DISK;
        uint length;
        if (Cfgmgr32.CM_Get_Device_Interface_List_SizeW(
                &length, &id, null, Constants.CM_GET_DEVICE_INTERFACE_LIST_PRESENT) != Constants.CR_SUCCESS || length == 0)
            return [];

        // 文字列が、終端の文字で区切られて並んでいる
        var buffer = new char[length];
        fixed (char* pBuffer = buffer)
        {
            return Cfgmgr32.CM_Get_Device_Interface_ListW(
                    &id, null, pBuffer, length, Constants.CM_GET_DEVICE_INTERFACE_LIST_PRESENT) == Constants.CR_SUCCESS
                ? new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                : [];
        }
    }

    /// <summary>ディスクから上の階層をたどり、取り出せる機器を探す。USB ハブも取り出せるため、最初に見つかったものを使う</summary>
    private static uint? GetRemovableDevice(string diskPath)
    {
        var key = InstanceIdKey;
        uint type;
        var instanceId = stackalloc char[Constants.MAX_PATH];
        uint size = Constants.MAX_PATH * sizeof(char);
        uint device;
        fixed (char* pPath = diskPath)
        {
            if (Cfgmgr32.CM_Get_Device_Interface_PropertyW(pPath, &key, &type, (byte*)instanceId, &size, 0) != Constants.CR_SUCCESS
                || Cfgmgr32.CM_Locate_DevNodeW(&device, instanceId, 0) != Constants.CR_SUCCESS)
                return null;
        }

        while (Cfgmgr32.CM_Get_Parent(&device, device, 0) == Constants.CR_SUCCESS)
        {
            uint capabilities;
            size = sizeof(uint);
            if (Cfgmgr32.CM_Get_DevNode_Registry_PropertyW(
                    device, Constants.CM_DRP_CAPABILITIES, null, &capabilities, &size, 0) == Constants.CR_SUCCESS
                && (capabilities & Constants.CM_DEVCAP_REMOVABLE) != 0)
                return device;
        }
        return null;
    }

    private static bool IsRemovable(string drive)
        => IsDrive(drive) && new DriveInfo(drive).DriveType == DriveType.Removable;

    /// <summary>「C:\」の形かどうか</summary>
    private static bool IsDrive(string drive) => drive is [var letter, ':', '\\'] && char.IsAsciiLetter(letter);

    /// <returns>ドライブのあるディスクの番号。「C:\」の形でない場合や、ネットワークドライブの場合は null</returns>
    private static uint? GetDiskNumber(string drive)
        => IsDrive(drive) && new DriveInfo(drive).DriveType is DriveType.Fixed or DriveType.Removable
                ? QueryDiskNumber($@"\\.\{drive[..2]}")
                : null;

    /// <returns>USB でつながっているディスクの番号。それ以外の場合は null</returns>
    private static uint? QueryDiskNumber(string path)
    {
        void* handle;
        fixed (char* pPath = path)
            // アクセス権を求めなければ、管理者でなくても開ける
            handle = Kernel32.CreateFileW(pPath, 0, Constants.FILE_SHARE_READ | Constants.FILE_SHARE_WRITE, null, Constants.OPEN_EXISTING, 0, null);
        if ((nint)handle == -1)
            return null;

        try
        {
            var query = new STORAGE_PROPERTY_QUERY
            {
                PropertyId = STORAGE_PROPERTY_ID.StorageDeviceProperty,
                QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery
            };
            var descriptor = new STORAGE_DEVICE_DESCRIPTOR();
            var number = new STORAGE_DEVICE_NUMBER();
            uint size;
            return Kernel32.DeviceIoControl(
                    handle, Constants.IOCTL_STORAGE_QUERY_PROPERTY,
                    &query, (uint)Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(),
                    &descriptor, (uint)Marshal.SizeOf<STORAGE_DEVICE_DESCRIPTOR>(), &size, null)
                && descriptor.BusType == STORAGE_BUS_TYPE.BusTypeUsb
                && Kernel32.DeviceIoControl(
                    handle, Constants.IOCTL_STORAGE_GET_DEVICE_NUMBER,
                    null, 0, &number, (uint)Marshal.SizeOf<STORAGE_DEVICE_NUMBER>(), &size, null)
                    ? number.DeviceNumber
                    : null;
        }
        finally
        {
            Kernel32.CloseHandle(handle);
        }
    }
}
