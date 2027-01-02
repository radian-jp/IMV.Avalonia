using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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

    /// <summary>画像も動画も表示していないかどうか</summary>
    public bool IsEmpty => _image == null && _playback == null;

    /// <summary>画像の代わりに表示する、表示できない理由。次のファイルを表示するか、表示を消すと、なくなる。</summary>
    public string? Message
    {
        get => PART_Message.Text;
        set => PART_Message.Text = value;
    }

    /// <summary>画像を作成するファクトリ。作成した画像は、表示が終わるとこのコントロールが破棄する</summary>
    public IImageFactory ImageFactory { get; set; } = new RsImageFactory();

    /// <summary>動画などを開くファクトリ。null の場合は、画像とアニメーションだけを表示する。</summary>
    public IMediaPlaybackFactory? PlaybackFactory { get; set; }

    /// <summary>画像の先読み。設定すると、画像をここから取り出し、表示し終えたら返す。複数のコントロールで共有できる。</summary>
    public ImagePrefetcher? Prefetcher { get; set; }

    /// <summary>
    /// 画像の拡大と移動。このコントロールの左上を原点とし、操作バーには影響しない。別のファイルを表示しても、そのまま残る。
    /// 拡大した画像と回した画像は、このコントロールの外にも広がるため、必要な場合は、<see cref="ImageClip"/> か外側のコントロールで切り取る。
    /// </summary>
    public Matrix ViewMatrix
    {
        get => _viewMatrix;
        set
        {
            _viewMatrix = value;
            UpdateView();
        }
    }
    private Matrix _viewMatrix = Matrix.Identity;

    /// <summary>
    /// 画像の角度（時計回り、度）。このコントロールの中心を軸に、大きさを変えずに回す。<see cref="ViewMatrix"/> より先に適用する。
    /// </summary>
    public double Rotation
    {
        get => _rotation;
        set
        {
            _rotation = value;
            UpdateView();
        }
    }
    private double _rotation;

    /// <summary>
    /// 回した画像を囲む範囲。<see cref="ViewMatrix"/> は含めない。
    /// </summary>
    public Rect RotatedImageBounds => PART_Image.Bounds.TransformToAABB(GetRotationMatrix());

    /// <summary>
    /// 画像を表示する範囲。このコントロールの左上を原点とし、外側にも広げられる。null の場合は切り取らない。
    /// </summary>
    public Rect? ImageClip
    {
        get => (PART_Clip.Clip as RectangleGeometry)?.Rect;
        set => PART_Clip.Clip = value is { } rect ? new RectangleGeometry(rect) : null;
    }

    private Matrix GetRotationMatrix()
    {
        var center = new Rect(Bounds.Size).Center;
        return Matrix.CreateTranslation(-center.X, -center.Y)
            * Matrix.CreateRotation(Matrix.ToRadians(_rotation))
            * Matrix.CreateTranslation(center.X, center.Y);
    }

    /// <summary>
    /// 画像の1ピクセルに対する、画面のピクセル数。<see cref="ViewMatrix"/> は含めない。画像を表示していない場合は null
    /// </summary>
    public double? ImageScale
        => PART_Image.Source is Bitmap bitmap && GetDrawnImageRect() is { Width: > 0 } rect
            ? rect.Width * RenderScaling / bitmap.PixelSize.Width
            : null;

    /// <summary><see cref="ImageScale"/> が変わったときに発生するイベント。</summary>
    public event EventHandler? ImageScaleChanged;

    private double RenderScaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    /// <summary>
    /// 画像を実際に描く範囲。Image の大きさは整数に丸められ、縦横比が画像とわずかに違うため、その中央に収める。
    /// </summary>
    private Rect GetDrawnImageRect()
    {
        var area = PART_Image.Bounds;
        if (PART_Image.Source is not { Size: { Width: > 0, Height: > 0 } size })
            return default;

        var drawn = size * Math.Min(area.Width / size.Width, area.Height / size.Height);
        return area.CenterRect(new Rect(drawn));
    }

    /// <summary>
    /// 原寸で表示する場合に、画像の画素を画面の画素に揃え、ぼやけないようにする。
    /// </summary>
    private Matrix AlignToPixels(Matrix matrix)
    {
        var scaling = RenderScaling;
        if (_rotation != 0 || ImageScale is not { } scale || Math.Abs(matrix.M11 * scale - 1) > 0.0001
            || TopLevel.GetTopLevel(this) is not { } window || this.TranslatePoint(default, window) is not { } origin)
            return matrix;

        var position = origin + GetDrawnImageRect().Position.Transform(matrix);
        return matrix * Matrix.CreateTranslation(
            Math.Round(position.X * scaling) / scaling - position.X,
            Math.Round(position.Y * scaling) / scaling - position.Y);
    }

    private void UpdateView()
    {
        var matrix = _rotation == 0 ? AlignToPixels(_viewMatrix) : GetRotationMatrix() * _viewMatrix;
        PART_View.RenderTransform = matrix.IsIdentity ? null : new MatrixTransform(matrix);
        // UserControl は、初期設定ではみ出した部分を切り取る
        ClipToBounds = matrix.IsIdentity;
    }

    /// <summary>
    /// 動画やアニメーションの、表示中のフレームを複製する。
    /// </summary>
    /// <returns>静止画の場合と、まだ何も表示していない場合は null</returns>
    public Bitmap? CaptureFrame()
    {
        if (_playback?.Bitmap is not { } source || PART_Image.Source != source)
            return null;

        var frame = new WriteableBitmap(source.PixelSize, source.Dpi, PixelFormat.Bgra8888, source.AlphaFormat);
        using var buffer = frame.Lock();
        source.CopyPixels(buffer);

        // 透明度のない動画では、その部分の値が決まっていないため、貼り付け先で透明にならないようにする
        if (source.AlphaFormat == AlphaFormat.Opaque)
            FillAlpha(buffer);
        return frame;
    }

    private static unsafe void FillAlpha(ILockedFramebuffer buffer)
    {
        for (var y = 0; y < buffer.Size.Height; y++)
        {
            var row = new Span<uint>((byte*)buffer.Address + (long)y * buffer.RowBytes, buffer.Size.Width);
            foreach (ref var pixel in row)
                pixel |= 0xFF000000;
        }
    }

    /// <summary>
    /// 表示中の画像や動画が、替わるか消える直前に発生するイベント。
    /// </summary>
    public event EventHandler? ContentChanging;

    public MediaViewerControl()
    {
        InitializeComponent();

        // 回転の中心が変わる
        SizeChanged += (_, _) => UpdateView();

        PART_Image.PropertyChanged += (_, e) =>
        {
            if (e.Property != ColorManagedImage.SourceProperty && e.Property != BoundsProperty)
                return;
            UpdateView();
            ImageScaleChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        // このコントロールの外に広がった画像の上では、操作バーを表示しない
        if (new Rect(Bounds.Size).Contains(e.GetPosition(this)))
            ShowControlBar();
    }

    /// <summary>
    /// 動画とアニメーションの場合に、しばらくの間、操作バーを表示する。
    /// </summary>
    public void ShowControlBar() => PART_ControlBar.NotifyPointerActivity();

    /// <summary>
    /// 操作バーを取り外す。並べて使うときに、隣から広がった画像で隠れない場所に置くために使う。操作バーの働きは変わらない。
    /// </summary>
    public MediaControlBar DetachControlBar()
    {
        (PART_ControlBar.Parent as Panel)?.Children.Remove(PART_ControlBar);
        return PART_ControlBar;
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
        Message = null;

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
