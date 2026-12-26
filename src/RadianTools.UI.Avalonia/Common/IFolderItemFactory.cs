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
    /// ダミーアイテム取得
    /// </summary>
    IFolderItem GetDummyItem();
}
