using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Labs.Gif;
using IMV.Common;
using IMV.IO;
using IMV.Media;
using RadianTools.UI.Imaging;
using RadianTools.UI.ViewModels;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;

namespace IMV.Views;

public partial class MediaViewerControl : UserControl
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".avi", ".wmv", ".mov", ".mpeg", ".mpg"
    };

    private readonly IImageFactory _imageFactory = IMVImageFactory.Shared;
    private VideoPlayback? _video;

    public MediaViewerControl()
    {
        InitializeComponent();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        PART_VideoControls.NotifyPointerActivity();
    }

    public async Task ShowAsync(
        ThumbnailItemViewModel? item,
        CancellationToken token = default)
    {
        // 新しいページの表示が始まっている場合、古い結果で上書きしない
        if (token.IsCancellationRequested)
            return;

        if (item?.FileEntry == null)
        {
            Clear();
            return;
        }

        try
        {
            if (VideoExtensions.Contains(Path.GetExtension(item.DisplayName)))
            {
                // 初回は再生の準備に数秒かかることがあるため、その間は静止画を表示しておく
                if (!VideoPlayback.IsReady)
                {
                    try
                    {
                        await ShowImageAsync(item, token);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // 静止画を取り出せない形式でも、再生はできることがある
                        Logger.Shared.Debug(ex.ToString());
                    }
                }

                if (await TryShowVideoAsync(item.FileEntry, token))
                    return;
            }

            if (Path.GetExtension(item.DisplayName).Equals(".gif", StringComparison.OrdinalIgnoreCase))
            {
                await using var stream = await item.FileEntry.OpenReadAsync(token);

                // 再生中は描画スレッドから読まれ続けるため、プールではなく専用のメモリに読み込む
                var memory = new MemoryStream();
                await stream.CopyToAsync(memory, token);
                memory.Position = 0;

                if (token.IsCancellationRequested)
                    return;

                ShowGif(GifStreamSource.FromStream(memory));
                return;
            }

            await ShowImageAsync(item, token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Shared.Debug(ex.ToString());
            if (!token.IsCancellationRequested)
                Clear();
        }
    }

    private async Task ShowImageAsync(ThumbnailItemViewModel item, CancellationToken token)
    {
        await using var stream = await item.FileEntry!.OpenReadAsync(token);
        var image = await _imageFactory.CreateImageFromEntryStreamAsync(item, stream, token);
        if (token.IsCancellationRequested)
            return;

        Clear();
        PART_Image.Source = image;
    }

    public void Clear()
    {
        PART_VideoControls.SetVideo(null);
        _video?.Dispose();
        _video = null;

        PART_Gif.IsVisible = false;
        PART_Gif.Source = null!;
        PART_Image.IsVisible = true;
        PART_Image.Source = null;
    }

    /// <summary>
    /// 動画を再生する。再生できない場合は false を返す（呼び出し元で1フレームを静止画として表示する）。
    /// </summary>
    private async Task<bool> TryShowVideoAsync(IFileEntry entry, CancellationToken token)
    {
        VideoPlayback? video = null;
        try
        {
            // ZIP 内などの動画はテンポラリに展開して再生する。（削除はアプリ終了時）
            // 展開の失敗やキャンセルは TempFileManager に記憶され、次から開けなくなるため token は渡さない
            var path = File.Exists(entry.LogicalPath)
                ? entry.LogicalPath
                : await TempFileManager.Shared.CreateFromEntryAsync(entry);

            var screen = TopLevel.GetTopLevel(this)?.Screens?.ScreenFromVisual(this);
            video = await VideoPlayback.OpenAsync(path, screen?.Bounds.Size ?? new PixelSize(1920, 1080), token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Shared.Error(ex.ToString());
        }

        if (video == null)
            return false;

        if (token.IsCancellationRequested)
        {
            video.Dispose();
            return true;
        }

        Clear();
        _video = video;
        PART_VideoControls.SetVideo(video);

        // 最初のフレームが届くまでは何も表示しない
        video.FrameUpdated += () =>
        {
            if (_video != video)
                return;
            PART_Image.Source = video.Bitmap;
            PART_Image.InvalidateVisual();
        };
        video.Play();
        return true;
    }

    private void ShowGif(IGifSource source)
    {
        Clear();
        PART_Image.IsVisible = false;
        PART_Gif.Source = source;
        PART_Gif.IsVisible = true;
    }
}
