using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using IMV.Common;
using IMV.IO;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Logging;
using System.Diagnostics;

namespace IMV.Views;

/// <summary>
/// 画像とフォルダ（ZIP と PDF を含む）の右クリックメニュー
/// </summary>
public class ImageContextMenu : ContextMenu
{
    private static readonly IImageFactory _imageFactory = IMVImageFactory.Shared;

    private readonly Control _owner;
    private ThumbnailItemViewModel? _vm;

    // ContextMenu のテーマをそのまま使う
    protected override Type StyleKeyOverride => typeof(ContextMenu);

    /// <summary>検索の結果から、ファイルのあるフォルダを開く処理。設定しない場合は、項目を表示しない</summary>
    public Func<ThumbnailItemViewModel, Task>? OpenLocation { get; init; }

    /// <summary>コピーする画像の角度（時計回り、度）を、メニューの表示時に取得する関数。設定しない場合は、回さずにコピーする</summary>
    public Func<double>? GetRotation { get; init; }

    private double _rotation;

    /// <param name="owner">メニューを表示するコントロール</param>
    /// <param name="getItem">表示時に対象アイテムを取得する関数。null を返すとメニューを表示しない</param>
    public ImageContextMenu(Control owner, Func<ThumbnailItemViewModel?> getItem)
    {
        _owner = owner;

        var itemOpen = new MenuItem { Header = "関連付けで開く" };
        itemOpen.Click += async (_, _) => await OpenWithAssociatedAppAsync();

        var itemImageCopy = new MenuItem { Header = "イメージをクリップボードにコピー" };
        itemImageCopy.Click += async (_, _) => await CopyImageToClipboard();

        var itemExplorer = new MenuItem { Header = "エクスプローラーで開く" };
        itemExplorer.Click += async (_, _) => await OpenWithExplorerAsync();

        var itemLocation = new MenuItem { Header = "ファイルの場所を開く" };
        itemLocation.Click += async (_, _) =>
        {
            if (_vm != null && OpenLocation != null)
                await OpenLocation(_vm);
        };

        Items.Add(itemLocation);
        Items.Add(itemOpen);
        Items.Add(itemExplorer);
        Items.Add(itemImageCopy);

        Opening += (_, e) =>
        {
            _vm = getItem();
            _rotation = GetRotation?.Invoke() ?? 0;
            // スマートフォンの中のフォルダは、使える項目がない
            e.Cancel = _vm == null || PortableDevices.IsPortablePath(_vm.FolderPath);

            itemExplorer.IsVisible = _vm?.Kind == ThumbnailItemKind.Folder;
            itemOpen.IsVisible = !itemExplorer.IsVisible;
            itemImageCopy.IsVisible = _vm?.IsFolder == false;
            itemLocation.IsVisible = _vm?.Location != null && OpenLocation != null;
        };
    }

    /// <summary>
    /// フォルダをエクスプローラーで開く。エクスプローラーは、ZIP の中のフォルダも開ける。
    /// </summary>
    private async Task OpenWithExplorerAsync()
    {
        if (_vm?.FolderPath is not { } folder)
            return;

        try
        {
            // 見つからないフォルダを渡すと、エクスプローラーは別のフォルダを開いてしまう
            var exists = await Task.Run(() => FileSourceFactory.Create(folder) is { Kind: FileSourceKind.ZipArchiveDirectory } zip
                ? File.Exists(zip.RootPath)
                : Directory.Exists(folder));
            if (!exists)
                return;

            // カンマは区切りとして扱われるため、空白がなくても引用符で囲む
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(explorer, $"\"{folder}\"");
        }
        catch (Exception ex)
        {
            Logger.Shared.Error(ex.ToString());
        }
    }

    /// <returns>フォルダとして扱っている PDF（ZIP の中のものを含む）や ZIP のファイル。見つからない場合は null</returns>
    private static IFileEntry? GetFolderFile(string folder)
    {
        if (FileEnumeratorFactory.Create(folder) is DocumentFileEnumerator document)
            return document.Source;

        return File.Exists(folder) ? new DirectoryFileEntry(folder) : null;
    }

    private async Task OpenWithAssociatedAppAsync()
    {
        if (_vm is not { } item)
            return;

        try
        {
            var entry = item.FolderPath is { } folder
                ? await Task.Run(() => GetFolderFile(folder))
                : item.FileEntry;
            if (entry == null)
                return;

            // PDF などのページは元のファイルを、実ファイルはそのまま、ZIP内部などはテンポラリに展開して開く
            var source = entry is IRenderableFileEntry page ? page.Source : entry;
            var path = File.Exists(source.LogicalPath)
                ? source.LogicalPath
                : await TempFileManager.Shared.CreateFromEntryAsync(source);

            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Shared.Error(ex.ToString());
        }
    }

    private async Task CopyImageToClipboard()
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(_owner)?.Clipboard;
            if (clipboard == null)
                return;

            var rotation = _rotation;
            if (await LoadImageAsync(_vm) is { } bitmap)
            {
                // ちょうど1周した場合も、元の画像のままコピーする
                if (Math.Abs(Math.IEEERemainder(rotation, 360)) > 0.001)
                {
                    using var source = bitmap;
                    bitmap = await Task.Run(() => BitmapRotator.Rotate(source, rotation));
                }

                await clipboard.SetBitmapAsync(bitmap);

                // アプリ終了後も貼り付けられるようにする
                await clipboard.FlushAsync();
            }
        }
        catch (Exception ex)
        {
            Logger.Shared.Error(ex.ToString());
        }
    }

    /// <summary>
    /// 画像ロード
    /// </summary>
    private static async Task<Bitmap?> LoadImageAsync(ThumbnailItemViewModel? item)
    {
        if (item?.FileEntry == null)
            return null;

        return await _imageFactory.CreateImageFromEntryAsync(item.FileEntry, CancellationToken.None);
    }
}
