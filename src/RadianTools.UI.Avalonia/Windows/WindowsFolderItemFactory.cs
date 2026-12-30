namespace RadianTools.UI.Windows;

using RadianTools.UI.Common;
using RadianTools.UI.Windows.Interop;
using System.IO;

/// <summary>
/// Windows用フォルダアイテムファクトリクラス。
/// </summary>
public class WindowsFolderItemFactory : IFolderItemFactory
{
    /// <summary>ルート階層の表示モード（デフォルトはドライブと仮想フォルダの表示）。</summary>
    public FolderRootMode RootMode { get; set; } = FolderRootMode.DesktopVirtualFolders;

    // ツリーに表示させない不要なシステムフォルダのIDリスト
    private static readonly Guid[] _IgnoreItems = {
        Guids.FOLDERID_UsersLibraries,
        Guids.FOLDERID_UsersFiles,
        Guids.FOLDERID_NetworkFolder,
        Guids.FOLDERID_ComputerFolder, // ドライブを直接並べるため、「PC」は表示しない
    };

    private static readonly Lazy<SafePIDL> _pidlDesktop = new(() => GetKnownFolderPIDL(ref Guids.FOLDERID_Desktop));

    /// <summary>
    /// 現在の <see cref="RootMode"/> に応じて、ルートとなるフォルダアイテムを取得します。
    /// </summary>
    public IEnumerable<IFolderItem> GetRootItems()
    {
        return RootMode switch
        {
            FolderRootMode.DesktopVirtualFolders => GetDriveItems().Concat(GetDesktopChildren()),
            FolderRootMode.LogicalDrives => GetDriveItems(),
            _ => new List<IFolderItem>()
        };
    }

    /// <summary>
    /// スマートフォンなど、ドライブとして見えない機器を取得します。
    /// </summary>
    public IEnumerable<IFolderItem> GetDeviceItems()
        => IO.PortableDevices.GetDevices().Select(x => new PortableFolderItem(null, x.Path, x.Item));

    /// <summary>
    /// 遅延読み込み用のダミーアイテムを生成します。
    /// </summary>
    public IFolderItem GetDummyItem()
        => new WindowsFolderItem();

    /// <summary>
    /// デスクトップ配下の仮想フォルダ（ピクチャなど）を取得します。
    /// </summary>
    private IEnumerable<IFolderItem> GetDesktopChildren()
    {
        // 除外リストに含まれない既知のフォルダのみを抽出
        var pidls = _pidlDesktop.Value.EnumFolders();
        foreach (var child in pidls.Where(x => x.IsKnownFolder && !_IgnoreItems.Contains(x.KnownFolderId)))
        {
            yield return new WindowsFolderItem(null, child);
        }
    }

    public static SafePIDL GetKnownFolderPIDL(ref Guid rfid)
    {
        unsafe
        {
            PIDL pidl = new();
            var hr = Shell32.SHGetKnownFolderIDList(rfid.Ptr(), 0, null, pidl.Address);
            return hr.IsOK ? SafePIDL.FromStatic(pidl) : SafePIDL.Null;
        }
    }

    /// <summary>
    /// ドライブのリストを取得します。取り出した後の USB メモリや空のカードリーダーなど、中身のないリムーバブルドライブは除きます。
    /// </summary>
    public IEnumerable<IFolderItem> GetDriveItems()
    {
        return DriveInfo.GetDrives()
            .Where(d => d.DriveType is not (DriveType.Unknown or DriveType.NoRootDirectory))
            .Where(d => d.DriveType != DriveType.Removable || d.IsReady)
            .Select(d => new WindowsDriveItem(d));
    }
}