using RadianTools.UI.Interop;
using System.Runtime.InteropServices;

namespace RadianTools.UI.IO;

/// <summary>
/// ドライブの読み取りが速いかどうかを調べる
/// </summary>
internal static unsafe class DriveSpeed
{
    // 入れ子のマクロで、Cpp2CS が正しい値を出力できないため、直接書く
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;

    /// <summary>
    /// SSD のように、読み取り位置の移動に時間がかからないと確かめられたドライブかどうか。ディスクは読まずに、ドライバーに問い合わせる。
    /// </summary>
    /// <returns>HDD のほか、USB メモリやネットワークなど、確かめられない場合も false</returns>
    public static bool IsSsd(string path)
    {
        // 「C:\」の形だけを対象にする。「\\server\share」などは調べられない
        if (Path.GetPathRoot(path) is not { Length: 3 } root || root[1] != ':')
            return false;

        void* handle;
        fixed (char* name = $@"\\.\{root[..2]}")
            // アクセス権を求めなければ、管理者でなくても開ける
            handle = Kernel32.CreateFileW(name, 0, Constants.FILE_SHARE_READ | Constants.FILE_SHARE_WRITE, null, Constants.OPEN_EXISTING, 0, null);
        if ((nint)handle == -1)
            return false;

        try
        {
            var query = new STORAGE_PROPERTY_QUERY
            {
                PropertyId = STORAGE_PROPERTY_ID.StorageDeviceSeekPenaltyProperty,
                QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery
            };
            var descriptor = new DEVICE_SEEK_PENALTY_DESCRIPTOR();
            uint size;
            return Kernel32.DeviceIoControl(
                    handle, IOCTL_STORAGE_QUERY_PROPERTY,
                    &query, (uint)Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(),
                    &descriptor, (uint)Marshal.SizeOf<DEVICE_SEEK_PENALTY_DESCRIPTOR>(), &size, null)
                && size >= Marshal.SizeOf<DEVICE_SEEK_PENALTY_DESCRIPTOR>()
                && descriptor.IncursSeekPenalty == 0;
        }
        finally
        {
            Kernel32.CloseHandle(handle);
        }
    }
}
