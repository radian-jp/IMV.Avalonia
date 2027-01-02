using Avalonia.Media.Imaging;
using RadianTools.UI.IO;

namespace RadianTools.UI.ViewModels;

/// <summary>
/// サムネイル一覧の各アイテムのビューモデル。
/// </summary>
public class ThumbnailItemViewModel : ViewModelBase
{
    private Bitmap? _thumbnail;

    public IFileEntry? FileEntry { get; set; }

    /// <summary>フォルダ（ZIPとPDFを含む）の場合のフルパス。ファイルの場合は null。</summary>
    public string? FolderPath { get; set; }

    public bool IsFolder => FolderPath != null;

    /// <summary>種類。TIFF が複数ページかどうかは、サムネイルを読み込むときに分かる。</summary>
    public ThumbnailItemKind Kind
    {
        get => _kind;
        set => SetProperty(ref _kind, value);
    }
    private ThumbnailItemKind _kind;

    /// <summary>画像のないフォルダなど、サムネイルを作れないことが分かっているかどうか。</summary>
    public bool HasNoThumbnail { get; set; }

    /// <summary>サムネイルが古い可能性があるかどうか。作り直すまでは、今のサムネイルを表示しておく。画面のスレッドから使うこと</summary>
    internal bool IsOutdated { get; set; }

    public string DisplayName => FolderPath != null
        ? Path.GetFileName(FolderPath)
        : FileEntry?.DisplayName ?? string.Empty;

    /// <summary>表示する前に、キャッシュがあることを確かめたか、作成を試したかどうか</summary>
    internal bool IsCacheChecked { get; set; }

    /// <summary>フォルダかファイルのパス</summary>
    public string? FullPath => FolderPath ?? FileEntry?.LogicalPath;

    /// <summary>検索の結果の場合に、このファイルやフォルダのある場所。通常の一覧では null</summary>
    public string? Location { get; init; }

    public string ToolTipText => Location == null ? DisplayName : $"{DisplayName}\n{Location}";

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }
}
