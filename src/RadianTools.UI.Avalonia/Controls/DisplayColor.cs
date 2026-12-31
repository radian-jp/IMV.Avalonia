using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using RadianTools.UI.Imaging;
using RadianTools.UI.Logging;
using RadianTools.UI.Windows;
using RadianTools.UI.Windows.Interop;
using SkiaSharp;

namespace RadianTools.UI.Controls;

/// <summary>
/// 画像の色を、ウィンドウがあるモニターのプロファイルに合わせて表示する。画像は sRGB とみなす。
/// </summary>
/// <remarks>
/// 変換は、<see cref="ColorManagedImage"/> と <see cref="ThumbnailImage"/> が描く瞬間だけに行う。元の画像は変わらない。
/// </remarks>
public static class DisplayColor
{
    /// <summary>
    /// 描くときに使う変換。<see cref="Track"/> でウィンドウに設定すると、中のコントロールに伝わる。null の場合は変換しない
    /// </summary>
    public static readonly AttachedProperty<SKColorFilter?> FilterProperty =
        AvaloniaProperty.RegisterAttached<Visual, SKColorFilter?>("Filter", typeof(DisplayColor), inherits: true);

    public static SKColorFilter? GetFilter(Visual visual) => visual.GetValue(FilterProperty);
    public static void SetFilter(Visual visual, SKColorFilter? value) => visual.SetValue(FilterProperty, value);

    /// <summary>プロファイルごとの変換。変換しない場合は null。UI スレッドだけで使う</summary>
    private static readonly Dictionary<(string Path, DateTime Time), SKColorFilter?> _filters = [];

    private static event Action? EnabledChanged;

    /// <summary>モニターに合わせるかどうか。変えると、表示中の画像にもすぐ反映される</summary>
    public static bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            EnabledChanged?.Invoke();
        }
    }
    private static bool _enabled;

    /// <summary>
    /// ウィンドウの中の画像を、モニターに合わせる。別のモニターに移すと、そのモニターに合わせ直す。
    /// </summary>
    public static void Track(Window window)
    {
        var current = HMONITOR.Null;

        void Update()
        {
            var hwnd = Enabled && window.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle ? handle.Handle : 0;
            current = hwnd == 0 ? HMONITOR.Null : MonitorColorProfile.GetMonitor(hwnd);
            SetFilter(window, current.IsNull ? null : LoadFilter(current));
        }

        void UpdateIfMoved()
        {
            if (current.IsNotNull && window.TryGetPlatformHandle() is { } handle && MonitorColorProfile.GetMonitor(handle.Handle) != current)
                Update();
        }

        EnabledChanged += Update;
        window.Closed += (_, _) => EnabledChanged -= Update;
        window.Opened += (_, _) => Update();
        window.PositionChanged += (_, _) => UpdateIfMoved();
        window.SizeChanged += (_, _) => UpdateIfMoved();
        // Windows の設定で、プロファイルを変えて戻ってきた場合のため
        window.Activated += (_, _) => Update();
    }

    private static SKColorFilter? LoadFilter(HMONITOR monitor)
    {
        if (MonitorColorProfile.GetPath(monitor) is not { } path)
            return null;

        var key = (path, File.GetLastWriteTimeUtc(path));
        if (_filters.TryGetValue(key, out var filter))
            return filter;

        try
        {
            filter = DisplayColorFilter.Create(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException)
        {
            Logger.Shared.Warn($"モニターの色のプロファイルを使えないため、色を合わせずに表示します: {path}\n{ex.Message}");
        }
        return _filters[key] = filter;
    }

    /// <summary>
    /// <paramref name="draw"/> で描いたものの色を変換する。
    /// </summary>
    /// <param name="bounds">描く範囲</param>
    internal static void Draw(DrawingContext context, SKColorFilter? filter, Rect bounds, Action draw)
    {
        if (filter == null)
        {
            draw();
            return;
        }

        var layer = new Layer();
        context.Custom(new BeginLayer(layer, bounds, filter));
        draw();
        context.Custom(new EndLayer(layer, bounds));
    }

    /// <summary>重ねた描画先の状態。描画のスレッドだけで使う</summary>
    private sealed class Layer
    {
        public bool IsOpen { get; set; }
    }

    private abstract class LayerOperation(Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            // Skia で描いていない場合は、変換せずに表示する
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
                return;
            using var lease = feature.Lease();
            Render(lease.SkCanvas);
        }

        protected abstract void Render(SKCanvas canvas);
    }

    private sealed class BeginLayer(Layer layer, Rect bounds, SKColorFilter filter) : LayerOperation(bounds)
    {
        protected override void Render(SKCanvas canvas)
        {
            using var paint = new SKPaint { ColorFilter = filter };
            canvas.SaveLayer(
                new SKRect((float)Bounds.X, (float)Bounds.Y, (float)Bounds.Right, (float)Bounds.Bottom), paint);
            layer.IsOpen = true;
        }
    }

    private sealed class EndLayer(Layer layer, Rect bounds) : LayerOperation(bounds)
    {
        protected override void Render(SKCanvas canvas)
        {
            if (!layer.IsOpen)
                return;
            layer.IsOpen = false;
            canvas.Restore();
        }
    }
}
