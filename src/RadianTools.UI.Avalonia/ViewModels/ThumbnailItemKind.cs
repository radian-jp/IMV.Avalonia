namespace RadianTools.UI.ViewModels;

/// <summary>
/// サムネイル一覧のアイテムの種類。左上に表示するアイコンの区別に使う
/// </summary>
public enum ThumbnailItemKind
{
    /// <summary>画像や動画、PDF のページなど。アイコンは表示しない</summary>
    File,

    Folder,
    Zip,
    Pdf,

    /// <summary>複数ページの画像（TIFF）</summary>
    MultiPageImage
}
