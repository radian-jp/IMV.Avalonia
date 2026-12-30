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
/// 画像の拡大、移動、回転。回転はページごとに行い、拡大と移動は、2枚を並べた全体を1枚の画像のように扱う
/// </summary>
public partial class ImageWindow
{
    /// <summary>ホイールの1目盛りで変わる倍率</summary>
    private const double ZoomStep = 1.25;

    private static readonly Cursor _panCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor _rotateCursor = new(StandardCursorType.Hand);

    private readonly ViewTransform _view = new();

    /// <summary>ドラッグで移動しているときの、前のマウスの位置。移動していない場合は null</summary>
    private Point? _panPosition;

    /// <summary>掴んで回している画像。回していない場合は null</summary>
    private (MediaViewerControl Viewer, RotationDrag Drag)? _rotating;

    /// <summary>右クリックなどでメニューを求められた画像。キーの場合は null</summary>
    private MediaViewerControl? _menuViewer;

    /// <summary>左右のページの枠線</summary>
    private IBrush? _pageBorderBrush;

    private void InitializeZoom()
    {
        _pageBorderBrush = ImageGrid.Children.OfType<Border>().First().BorderBrush;
        ImageGrid.SizeChanged += (_, _) => RefreshView();
        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            viewer.SizeChanged += (_, _) => RefreshView();
            // 移動を始めたときではなく、画像が替わるときに戻し、前の画像が縮んで見えないようにする
            viewer.ContentChanging += (_, _) => ResetView(viewer);

            // 隣のページから広がった画像より前に置く
            var bar = viewer.DetachControlBar();
            bar.ZIndex = 1;
            Grid.SetColumn(bar, viewer == LeftImage ? 0 : 1);
            ImageGrid.Children.Add(bar);
        }

        ImageGrid.PointerPressed += OnDragStarted;
        ImageGrid.PointerMoved += OnDragMoved;
        ImageGrid.PointerReleased += (_, _) => EndDrag();
        ImageGrid.PointerCaptureLost += (_, _) => EndDrag();

        // それぞれのメニューが開く前に受け取る
        ImageGrid.AddHandler(
            ContextRequestedEvent,
            (_, e) => _menuViewer = e.TryGetPosition(ImageGrid, out var position) ? GetViewer(position) : null,
            RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// 倍率と位置を画面に反映する。
    /// </summary>
    private void ApplyView()
    {
        var size = ImageGrid.Bounds.Size;
        _view.Resize(size);

        _view.SetContent(GetContentBounds());

        // 左右のページは、それぞれ自分の側だけに表示する
        var isDouble = PageMode != ImageWindowPageMode.Single;
        var visibleBoundary = new Point(ImageGrid.ColumnDefinitions[0].ActualWidth, 0).Transform(_view.GetMatrix(default)).X;
        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            var origin = GetOrigin(viewer);
            viewer.ViewMatrix = GetPageMatrix(viewer) * _view.GetMatrix(new Point(origin.X, origin.Y));
            viewer.ImageClip = isDouble ? GetSide(viewer, visibleBoundary).Translate(-origin) : null;
        }
        PageBoundary.RenderTransform = new TranslateTransform(visibleBoundary - PageBoundary.Width / 2, 0);

        UpdatePageBorders();
        UpdateZoomBar();
    }

    /// <summary>
    /// 1 倍のときに、画像がある範囲を求める。上下と外側にはみ出した部分も、動かして見られるように含める。
    /// </summary>
    private Rect GetContentBounds()
    {
        var content = new Rect(ImageGrid.Bounds.Size);
        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            var page = GetPageMatrix(viewer);
            if (viewer.Rotation == 0 && page.IsIdentity)
                continue;
            var bounds = viewer.RotatedImageBounds.TransformToAABB(page).Translate(GetOrigin(viewer));
            content = content.Union(PageMode == ImageWindowPageMode.Single
                ? bounds
                : bounds.Intersect(GetSide(viewer, ImageGrid.ColumnDefinitions[0].ActualWidth)));
        }
        return content;
    }

    private Vector GetOrigin(MediaViewerControl viewer) => viewer.TranslatePoint(default, ImageGrid) ?? default;

    /// <summary>
    /// 見開きの境界から、左右どちらかの側のすべてを表す範囲を求める。
    /// </summary>
    private Rect GetSide(MediaViewerControl viewer, double boundary)
    {
        const double Far = 1_000_000;
        return viewer == LeftImage
            ? new Rect(new Point(-Far, -Far), new Point(boundary, Far))
            : new Rect(new Point(boundary, -Far), new Point(Far, Far));
    }

    /// <summary>
    /// 大きさや角度を変えた画像には、元の大きさの枠線を重ねず、ページの境界だけに線を表示する。全画面表示では、どちらも表示しない。
    /// </summary>
    private void UpdatePageBorders()
    {
        var isDefault = _view.IsDefault && !HasPageLayout && LeftImage.Rotation == 0 && RightImage.Rotation == 0;
        foreach (var border in ImageGrid.Children.OfType<Border>())
            border.BorderBrush = isDefault ? _pageBorderBrush : null;
        PageBoundary.IsVisible = !isDefault && !_isFullScreen && PageMode != ImageWindowPageMode.Single;
    }

    /// <summary>
    /// 位置と角度を元に戻し、大きさは、ボタンで選んだフィットか原寸に戻す。
    /// </summary>
    /// <param name="viewers">角度を戻す画像</param>
    private void ResetView(params MediaViewerControl[] viewers)
    {
        EndDrag();
        foreach (var viewer in viewers)
            viewer.Rotation = 0;
        ResetZoomToFit();
        if (_keepsActualSize)
            _pixelScale = 1;
        _centersView = true;
        RefreshView();
    }

    /// <summary>
    /// 指定した位置に、左右どちらのページが見えているかを求める。拡大すると、境界も動く。
    /// </summary>
    private MediaViewerControl GetViewer(Point position)
        => PageMode == ImageWindowPageMode.Single
            || _view.ToContent(position).X < ImageGrid.ColumnDefinitions[0].ActualWidth
                ? LeftImage
                : RightImage;

    private ThumbnailItemViewModel? GetItem(MediaViewerControl viewer)
        => viewer == LeftImage ? _currentLeft : _currentRight;

    /// <param name="owner">メニューを付けるコントロール。マウスで開いた場合は、見えている画像を対象にする</param>
    private ImageContextMenu CreateMenu(MediaViewerControl owner)
        => new(owner, () => GetItem(_menuViewer ?? owner))
        {
            GetRotation = () => (_menuViewer ?? owner).Rotation,
            GetFrame = () => (_menuViewer ?? owner).CaptureFrame()
        };

    /// <summary>
    /// 拡大した画像の移動か、Ctrl を押している場合は、画像の回転を始める。
    /// </summary>
    private void OnDragStarted(object? sender, PointerPressedEventArgs e)
    {
        // 動画などの操作バーの上では、つまみなどの操作を優先する
        if (!e.GetCurrentPoint(ImageGrid).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<MediaControlBar>(includeSelf: true) != null)
            return;

        var position = e.GetPosition(ImageGrid);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var viewer = GetViewer(position);
            if (GetItem(viewer) == null
                || viewer.TranslatePoint(new Rect(viewer.Bounds.Size).Center.Transform(GetPageMatrix(viewer)), ImageGrid) is not { } center)
                return;

            _rotating = (viewer, new RotationDrag(center.Transform(_view.GetMatrix(default)), position, viewer.Rotation));
            ImageGrid.Cursor = _rotateCursor;
        }
        else if (_view.CanPan)
        {
            _panPosition = position;
            ImageGrid.Cursor = _panCursor;
        }
        else
        {
            return;
        }
        e.Pointer.Capture(ImageGrid);
    }

    private void OnDragMoved(object? sender, PointerEventArgs e)
    {
        var position = e.GetPosition(ImageGrid);
        (position.X < ImageGrid.ColumnDefinitions[0].ActualWidth ? LeftImage : RightImage).ShowControlBar();

        if (_rotating is { } rotating)
        {
            rotating.Viewer.Rotation = rotating.Drag.Move(position);
            UpdatePageBorders();
            return;
        }

        if (_panPosition is not { } from)
            return;

        _centersView = false;
        _view.Pan(position - from);
        _panPosition = position;
        ApplyView();
    }

    private void EndDrag()
    {
        var rotated = _rotating != null;
        _panPosition = null;
        _rotating = null;
        ImageGrid.Cursor = null;

        // 動かせる範囲を、回した後の大きさに合わせる
        if (rotated)
            ApplyView();
    }
}
