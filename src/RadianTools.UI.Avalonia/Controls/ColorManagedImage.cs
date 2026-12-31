using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RadianTools.UI.Controls;

/// <summary>
/// 画像を、縦横の比率を保って収まる大きさで表示する。<see cref="Image"/> と違い、色を <see cref="DisplayColor"/> でモニターに合わせる。
/// </summary>
public class ColorManagedImage : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<ColorManagedImage, IImage?>(nameof(Source));

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    static ColorManagedImage()
    {
        AffectsRender<ColorManagedImage>(SourceProperty, DisplayColor.FilterProperty);
        AffectsMeasure<ColorManagedImage>(SourceProperty);
    }

    protected override Size MeasureOverride(Size availableSize) => GetSize(availableSize);

    protected override Size ArrangeOverride(Size finalSize) => GetSize(finalSize);

    private Size GetSize(Size area) => Source is { } source ? Stretch.Uniform.CalculateSize(area, source.Size) : default;

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var bounds = new Rect(Bounds.Size);
        DisplayColor.Draw(context, DisplayColor.GetFilter(this), bounds,
            () => context.DrawImage(source, new Rect(source.Size), bounds));
    }
}
