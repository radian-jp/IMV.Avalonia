using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using IMV.State;
using RadianTools.UI.Controls;
using RadianTools.UI.ViewModels;

namespace IMV.Views;

/// <summary>
/// 画像の拡大と移動。見開きは、2枚を並べた全体を1枚の画像のように扱う
/// </summary>
public partial class ImageWindow
{
    /// <summary>ホイールの1目盛りで変わる倍率</summary>
    private const double ZoomStep = 1.25;

    private static readonly Cursor _panCursor = new(StandardCursorType.SizeAll);

    private readonly ViewTransform _view = new();

    /// <summary>ドラッグで移動しているときの、前のマウスの位置。移動していない場合は null</summary>
    private Point? _panPosition;

    /// <summary>右クリックなどでメニューを求められた位置。キーの場合は null</summary>
    private Point? _menuPosition;

    /// <summary>左右のページの枠線</summary>
    private IBrush? _pageBorderBrush;

    private void InitializeZoom()
    {
        _pageBorderBrush = ImageGrid.Children.OfType<Border>().First().BorderBrush;
        ImageGrid.SizeChanged += (_, _) => ApplyView();
        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            viewer.SizeChanged += (_, _) => ApplyView();
            // 移動を始めたときではなく、画像が替わるときに戻し、前の画像が縮んで見えないようにする
            viewer.ContentChanging += (_, _) => ResetView();
        }

        ImageGrid.PointerPressed += OnPanStarted;
        ImageGrid.PointerMoved += OnPanMoved;
        ImageGrid.PointerReleased += (_, _) => EndPan();
        ImageGrid.PointerCaptureLost += (_, _) => EndPan();

        // それぞれのメニューが開く前に受け取る
        ImageGrid.AddHandler(
            ContextRequestedEvent,
            (_, e) => _menuPosition = e.TryGetPosition(ImageGrid, out var position) ? position : null,
            RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// 倍率と位置を画面に反映する。
    /// </summary>
    private void ApplyView()
    {
        _view.Resize(ImageGrid.Bounds.Size);
        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            if (viewer.TranslatePoint(default, ImageGrid) is { } origin)
                viewer.ViewMatrix = _view.GetMatrix(origin);
        }

        // 大きさを変えた画像に、元の大きさの枠線を重ねない
        foreach (var border in ImageGrid.Children.OfType<Border>())
            border.BorderBrush = _view.IsDefault ? _pageBorderBrush : null;

        // 右の画像が左のページの場所まで広がったときは、左のページを前にし、動画などの操作バーが隠れないようにする。
        // 逆の場合は、元から右のページが前にある
        var boundary = ImageGrid.ColumnDefinitions[0].ActualWidth;
        LeftPage.ZIndex = _view.ToContent(new Point(boundary, 0)).X > boundary ? 1 : 0;
    }

    private void ResetView()
    {
        if (_view.IsDefault)
            return;

        EndPan();
        _view.Reset();
        ApplyView();
    }

    /// <summary>
    /// メニューの対象の項目を求める。拡大すると、画像が隣のページの場所まで広がるため、見えている画像で判定する。
    /// </summary>
    /// <param name="item">メニューを求められたコントロールの項目</param>
    private ThumbnailItemViewModel? GetMenuItem(ThumbnailItemViewModel? item)
    {
        if (_view.IsDefault || _menuPosition is not { } position || PageMode == ImageWindowPageMode.Single)
            return item;

        return _view.ToContent(position).X < ImageGrid.ColumnDefinitions[0].ActualWidth ? _currentLeft : _currentRight;
    }

    private void OnPanStarted(object? sender, PointerPressedEventArgs e)
    {
        // 動画などの操作バーの上では、つまみなどの操作を優先する
        if (!_view.CanPan
            || !e.GetCurrentPoint(ImageGrid).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<MediaControlBar>(includeSelf: true) != null)
            return;

        _panPosition = e.GetPosition(ImageGrid);
        e.Pointer.Capture(ImageGrid);
        ImageGrid.Cursor = _panCursor;
    }

    private void OnPanMoved(object? sender, PointerEventArgs e)
    {
        if (_panPosition is not { } from)
            return;

        var position = e.GetPosition(ImageGrid);
        _view.Pan(position - from);
        _panPosition = position;
        ApplyView();
    }

    private void EndPan()
    {
        _panPosition = null;
        ImageGrid.Cursor = null;
    }
}
