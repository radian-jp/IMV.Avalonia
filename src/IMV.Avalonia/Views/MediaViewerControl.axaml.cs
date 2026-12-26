using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
    private IMediaPlayback? _playback;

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
                // アニメーションでない GIF は、通常の画像として表示する
                if (await TryShowGifAsync(item.FileEntry, token))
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
        _playback?.Dispose();
        _playback = null;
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

        StartPlayback(video);
        return true;
    }

    /// <summary>
    /// GIF アニメーションを再生する。アニメーションでない場合は false を返す。
    /// </summary>
    private async Task<bool> TryShowGifAsync(IFileEntry entry, CancellationToken token)
    {
        var data = await entry.ReadAllBytesAsync(token);
        token.ThrowIfCancellationRequested();
        if (data == null)
            return false;

        var gif = await GifPlayback.OpenAsync(data, token);
        if (gif == null)
            return false;

        if (token.IsCancellationRequested)
        {
            gif.Dispose();
            return true;
        }

        StartPlayback(gif);
        return true;
    }

    private void StartPlayback(IMediaPlayback playback)
    {
        Clear();
        _playback = playback;
        PART_VideoControls.SetVideo(playback);

        // 最初のフレームが届くまでは何も表示しない
        playback.FrameUpdated += () =>
        {
            if (_playback != playback)
                return;
            PART_Image.Source = playback.Bitmap;
            PART_Image.InvalidateVisual();
        };
        playback.Play();
    }
}
