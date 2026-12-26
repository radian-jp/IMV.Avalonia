using Avalonia.Media.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;

namespace RadianTools.UI.ViewModels;

/// <summary>
/// サムネイル一覧の各アイテムのビューモデル。
/// </summary>
public class ThumbnailItemViewModel : ViewModelBase
{
    private Bitmap? _thumbnail;

    public IFileEntry? FileEntry { get; set; }

    /// <summary>フォルダ（ZIPファイルを含む）の場合のフルパス。ファイルの場合は null。</summary>
    public string? FolderPath { get; set; }

    public bool IsFolder => FolderPath != null;

    /// <summary>画像のないフォルダなど、サムネイルを作れないことが分かっているかどうか。</summary>
    public bool HasNoThumbnail { get; set; }

    public string DisplayName => FolderPath != null
        ? Path.GetFileName(FolderPath)
        : FileEntry?.DisplayName ?? string.Empty;

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }
}
