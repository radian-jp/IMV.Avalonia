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
    public string DisplayName => FileEntry?.DisplayName ?? string.Empty;

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }
}
