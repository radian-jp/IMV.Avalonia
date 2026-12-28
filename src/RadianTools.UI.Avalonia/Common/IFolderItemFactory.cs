namespace RadianTools.UI.Common;

/// <summary>
/// フォルダルートモード
/// </summary>
public enum FolderRootMode
{
    /// <summary>
    /// 論理ドライブと、その下に仮想デスクトップフォルダ（ピクチャなど）
    /// </summary>
    DesktopVirtualFolders,

    /// <summary>
    /// 論理ドライブ
    /// </summary>
    LogicalDrives
}

/// <summary>
/// フォルダアイテムファクトリインターフェース
/// </summary>
public interface IFolderItemFactory
{
    /// <summary>
    /// ルートモード
    /// </summary>
    FolderRootMode RootMode { get; set; }

    /// <summary>
    /// ルート直下アイテム取得
    /// </summary>
    IEnumerable<IFolderItem> GetRootItems();

    /// <summary>
    /// ドライブのアイテム取得。<see cref="GetRootItems"/> では、この順番で先頭に並ぶ
    /// </summary>
    IEnumerable<IFolderItem> GetDriveItems();

    /// <summary>
    /// スマートフォンなど、ドライブとして見えない機器のアイテム取得。時間がかかるため <see cref="GetRootItems"/> には含まれない
    /// </summary>
    IEnumerable<IFolderItem> GetDeviceItems();

    /// <summary>
    /// ダミーアイテム取得
    /// </summary>
    IFolderItem GetDummyItem();
}
