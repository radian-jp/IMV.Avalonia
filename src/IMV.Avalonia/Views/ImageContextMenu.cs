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
/// 画像の右クリックメニュー
/// </summary>
public class ImageContextMenu : ContextMenu
{
    private static readonly IImageFactory _imageFactory = IMVImageFactory.Shared;

    private readonly Control _owner;
    private ThumbnailItemViewModel? _vm;

    // ContextMenu のテーマをそのまま使う
    protected override Type StyleKeyOverride => typeof(ContextMenu);

    /// <param name="owner">メニューを表示するコントロール</param>
    /// <param name="getItem">表示時に対象アイテムを取得する関数。null を返すとメニューを表示しない</param>
    public ImageContextMenu(Control owner, Func<ThumbnailItemViewModel?> getItem)
    {
        _owner = owner;

        var itemOpen = new MenuItem { Header = "関連付けで開く" };
        itemOpen.Click += async (_, _) => await OpenWithAssociatedAppAsync();

        var itemImageCopy = new MenuItem { Header = "イメージをクリップボードにコピー" };
        itemImageCopy.Click += async (_, _) => await CopyImageToClipboard();

        Items.Add(itemOpen);
        Items.Add(itemImageCopy);

        Opening += (_, e) =>
        {
            _vm = getItem();
            e.Cancel = _vm == null;
        };
    }

    private async Task OpenWithAssociatedAppAsync()
    {
        var entry = _vm?.FileEntry;
        if (entry == null)
            return;

        try
        {
            // PDF などのページは元のファイルを、実ファイルはそのまま、ZIP内部などはテンポラリに展開して開く
            var path = entry switch
            {
                IRenderableFileEntry page => page.SourcePath,
                _ when File.Exists(entry.LogicalPath) => entry.LogicalPath,
                _ => await TempFileManager.Shared.CreateFromEntryAsync(entry),
            };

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

            if (await LoadImageAsync(_vm) is { } bitmap)
            {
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

        return await _imageFactory.CreateImageFromEntryAsync(item, CancellationToken.None);
    }
}
