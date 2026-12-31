using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace RadianTools.UI.Controls;

/// <summary>
/// サムネイルを中央に表示する。大きさがちょうど合う画像は、ぼやけないよう、画像の1ピクセルを画面の1ピクセルに合わせて描く。
/// 色は、<see cref="DisplayColor"/> でモニターに合わせる。
/// </summary>
public class ThumbnailImage : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<ThumbnailImage, Bitmap?>(nameof(Source));

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    static ThumbnailImage() => AffectsRender<ThumbnailImage>(SourceProperty, DisplayColor.FilterProperty);

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source)
            return;

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var rect = GetPixelRect(source.PixelSize, PixelSize.FromSize(Bounds.Size, scaling)).ToRect(scaling);
        DisplayColor.Draw(context, DisplayColor.GetFilter(this), rect,
            () => context.DrawImage(source, new Rect(source.Size), rect));
    }

    /// <summary>
    /// 画像を描く範囲を、画面のピクセル単位で求める。
    /// </summary>
    internal static PixelRect GetPixelRect(PixelSize image, PixelSize area)
    {
        if (image.Width <= 0 || image.Height <= 0)
            return default;

        var scale = Math.Min((double)area.Width / image.Width, (double)area.Height / image.Height);
        var size = new PixelSize((int)Math.Round(image.Width * scale), (int)Math.Round(image.Height * scale));

        // 端数の処理による 1 ピクセルの違いで、拡大や縮小をしない
        if (Math.Abs(size.Width - image.Width) <= 1 && Math.Abs(size.Height - image.Height) <= 1)
            size = image;

        return new PixelRect(new PixelPoint((area.Width - size.Width) / 2, (area.Height - size.Height) / 2), size);
    }
}
