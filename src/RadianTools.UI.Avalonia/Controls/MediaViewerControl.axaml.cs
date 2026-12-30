using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using RadianTools.UI.Media;

namespace RadianTools.UI.Controls;

/// <summary>
/// 画像、アニメーション（GIF、WebP）、動画を1つ表示するコントロール。
/// 動画の再生には、<see cref="PlaybackFactory"/> の設定が必要。
/// </summary>
public partial class MediaViewerControl : UserControl
{
    private IMediaPlayback? _playback;

    /// <summary>表示中の静止画</summary>
    private LoadedImage? _image;

    /// <summary>画像を作成するファクトリ。作成した画像は、表示が終わるとこのコントロールが破棄する</summary>
    public IImageFactory ImageFactory { get; set; } = new RsImageFactory();

    /// <summary>動画などを開くファクトリ。null の場合は、画像とアニメーションだけを表示する。</summary>
    public IMediaPlaybackFactory? PlaybackFactory { get; set; }

    /// <summary>画像の先読み。設定すると、画像をここから取り出し、表示し終えたら返す。複数のコントロールで共有できる。</summary>
    public ImagePrefetcher? Prefetcher { get; set; }

    /// <summary>
    /// 画像の拡大と移動。このコントロールの左上を原点とし、操作バーには影響しない。別のファイルを表示しても、そのまま残る。
    /// 拡大した画像は、このコントロールの外にも広がるため、必要な場合は外側で切り取る。
    /// </summary>
    public Matrix ViewMatrix
    {
        get => PART_View.RenderTransform?.Value ?? Matrix.Identity;
        set
        {
            PART_View.RenderTransform = value.IsIdentity ? null : new MatrixTransform(value);
            // UserControl は、初期設定ではみ出した部分を切り取る
            ClipToBounds = value.IsIdentity;
        }
    }

    /// <summary>
    /// 表示中の画像や動画が、替わるか消える直前に発生するイベント。
    /// </summary>
    public event EventHandler? ContentChanging;

    public MediaViewerControl()
    {
        InitializeComponent();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        PART_ControlBar.NotifyPointerActivity();
    }

    /// <summary>
    /// ファイルを表示する。null の場合は、表示を消す。
    /// </summary>
    public async Task ShowAsync(
        IFileEntry? entry,
        CancellationToken token = default)
    {
        // 新しいページの表示が始まっている場合、古い結果で上書きしない
        if (token.IsCancellationRequested)
            return;

        if (entry == null)
        {
            Clear();
            return;
        }

        try
        {
            if (PlaybackFactory is { } factory && factory.CanOpen(entry.DisplayName))
            {
                if (await TryShowPlaybackAsync(factory, entry, token))
                    return;
            }

            if (await AnimationPlayback.MayBeAnimationAsync(entry.DisplayName, entry, token))
            {
                // アニメーションでない場合は、通常の画像として表示する
                if (await TryShowAnimationAsync(entry, token))
                    return;
            }

            await ShowImageAsync(entry, token);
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

    private async Task ShowImageAsync(IFileEntry entry, CancellationToken token)
    {
        var image = Prefetcher is { } prefetcher
            ? await prefetcher.GetAsync(entry, token)
            : await LoadedImage.LoadAsync(ImageFactory, entry, token);
        if (token.IsCancellationRequested)
        {
            Release(image);
            return;
        }

        Clear();
        _image = image;
        PART_Image.Source = image?.Bitmap;
    }

    private void Release(LoadedImage? image)
    {
        if (image == null)
            return;

        if (Prefetcher is { } prefetcher)
            prefetcher.Return(image);
        else
            image.Dispose();
    }

    /// <summary>
    /// 再生を終了し、表示を消す。
    /// </summary>
    public void Clear()
    {
        ContentChanging?.Invoke(this, EventArgs.Empty);
        PART_ControlBar.SetMedia(null);
        _playback?.Dispose();
        _playback = null;
        PART_Image.Source = null;

        // 大きい画像は1枚で 100MB 近くになり、GC に任せると、続けて切り替えたときに溜まっていく
        var image = _image;
        _image = null;
        Release(image);
    }

    /// <summary>
    /// 動画を再生する。再生できない場合は false を返す（呼び出し元で1フレームを静止画として表示する）。
    /// </summary>
    private async Task<bool> TryShowPlaybackAsync(IMediaPlaybackFactory factory, IFileEntry entry, CancellationToken token)
    {
        IMediaPlayback? playback = null;
        try
        {
            var screen = TopLevel.GetTopLevel(this)?.Screens?.ScreenFromVisual(this);
            playback = await factory.OpenAsync(entry, screen?.Bounds.Size ?? new PixelSize(1920, 1080), token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Shared.Error(ex.ToString());
        }

        return playback != null && StartPlayback(playback, token);
    }

    /// <summary>
    /// GIF または WebP のアニメーションを再生する。アニメーションでない場合は false を返す。
    /// </summary>
    private async Task<bool> TryShowAnimationAsync(IFileEntry entry, CancellationToken token)
    {
        var data = await entry.ReadAllBytesAsync(token);
        token.ThrowIfCancellationRequested();
        if (data == null)
            return false;

        var animation = await AnimationPlayback.OpenAsync(data, token);
        return animation != null && StartPlayback(animation, token);
    }

    /// <summary>
    /// 再生を始める。開いている間にキャンセルされた場合は、表示を変えずに破棄する。
    /// </summary>
    private bool StartPlayback(IMediaPlayback playback, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            playback.Dispose();
            return true;
        }

        Clear();
        _playback = playback;
        PART_ControlBar.SetMedia(playback);

        // 最初のフレームが届くまでは何も表示しない
        playback.FrameUpdated += () =>
        {
            if (_playback != playback)
                return;
            PART_Image.Source = playback.Bitmap;
            PART_Image.InvalidateVisual();
        };
        playback.Play();
        return true;
    }
}
