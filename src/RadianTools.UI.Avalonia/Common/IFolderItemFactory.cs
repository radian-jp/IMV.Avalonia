namespace RadianTools.UI.Common;

/// <summary>
/// フォルダルートモード
/// </summary>
public enum FolderRootMode
{
    /// <summary>
    /// 論理ドライブと、その下に仮想デスクトップフォルダ（PC など）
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
    /// ダミーアイテム取得
    /// </summary>
    IFolderItem GetDummyItem();
}
