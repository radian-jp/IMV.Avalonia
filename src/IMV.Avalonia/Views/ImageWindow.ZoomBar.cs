using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using IMV.State;
using RadianTools.UI.Controls;

namespace IMV.Views;

/// <summary>
/// 上部のバーの、拡大のボタンと倍率の入力
/// </summary>
public partial class ImageWindow
{
    /// <summary>これより狭い場合は、ページの操作を優先し、拡大のボタンを隠す</summary>
    private const double ZoomPanelMinBarWidth = 600;

    private static readonly IBrush _selectedBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x6E, 0x94));

    private void InitializeZoomBar()
    {
        TopBar.SizeChanged += (_, e) => ZoomPanel.IsVisible = e.NewSize.Width >= ZoomPanelMinBarWidth;
        foreach (var viewer in new[] { LeftImage, RightImage })
            viewer.ImageScaleChanged += (_, _) => RefreshView();
        ScalingChanged += (_, _) => RefreshView();

        // クリックした位置にカーソルが置かれた後で、すべてを選択する
        ZoomInput.GotFocus += (_, _) => Dispatcher.UIThread.Post(ZoomInput.SelectAll);
        ZoomInput.LostFocus += (_, _) => UpdateZoomBar();
    }

    /// <summary>
    /// 1 倍（全体が収まる大きさ）のときの、画像の1ピクセルに対する画面のピクセル数。見開きでは、番号の小さいページを基準にする。
    /// </summary>
    private double? BaseScale
    {
        get
        {
            var first = PageMode == ImageWindowPageMode.DoubleRL ? RightImage : LeftImage;
            return first.ImageScale ?? (first == LeftImage ? RightImage : LeftImage).ImageScale;
        }
    }

    /// <summary>
    /// 原寸や数字で指定した倍率（画像の1ピクセルに対する画面のピクセル数）。左右のページをそれぞれこの倍率にし、
    /// ウィンドウの大きさを変えても保つ。null の場合は、枠に収めた大きさを基準に、左右をまとめて拡大する
    /// </summary>
    private double? _pixelScale;

    /// <summary>原寸のボタンを選んだかどうか。別のページに移っても、選んだほうの大きさで表示する</summary>
    private bool _keepsActualSize;

    /// <summary>ページを移ってから、まだ動かしていないかどうか。画像の大きさが決まるまで、中央に置き直す</summary>
    private bool _centersView;

    /// <summary>左右のページの倍率を揃えるための、大きさと位置の調整</summary>
    private Matrix _leftPageMatrix = Matrix.Identity, _rightPageMatrix = Matrix.Identity;

    /// <summary>見開きで、左右のページの倍率を揃えているかどうか</summary>
    private bool HasPageLayout => _pixelScale != null && PageMode != ImageWindowPageMode.Single;

    private Matrix GetPageMatrix(MediaViewerControl viewer) => viewer == LeftImage ? _leftPageMatrix : _rightPageMatrix;

    /// <summary>
    /// 左右のページをそれぞれ指定した倍率にする。
    /// </summary>
    private void SetPixelScale(double scale)
    {
        if (BaseScale is not { } baseScale)
            return;

        _pixelScale = scale;
        if (_centersView)
            _view.Reset();
        _view.Resize(ImageGrid.Bounds.Size);
        _view.SetActualZoom(1 / baseScale);
        _leftPageMatrix = CreatePageMatrix(LeftImage, baseScale);
        _rightPageMatrix = CreatePageMatrix(RightImage, baseScale);
        _view.SetContent(GetContentBounds());
        _view.ZoomTo(scale / baseScale, new Rect(ImageGrid.Bounds.Size).Center);
        ApplyView();
    }

    /// <summary>
    /// 基準のページと同じ倍率にし、内側の端を見開きの境界に寄せる。大きい画像は、外側と上下に広がる。
    /// </summary>
    private Matrix CreatePageMatrix(MediaViewerControl viewer, double baseScale)
    {
        if (!HasPageLayout || viewer.ImageScale is not { } scale)
            return Matrix.Identity;

        var center = new Rect(viewer.Bounds.Size).Center;
        var ratio = baseScale / scale;
        var matrix = Matrix.CreateTranslation(-center.X, -center.Y)
            * Matrix.CreateScale(ratio, ratio)
            * Matrix.CreateTranslation(center.X, center.Y);

        var bounds = viewer.RotatedImageBounds.TransformToAABB(matrix);
        var boundary = ImageGrid.ColumnDefinitions[0].ActualWidth - GetOrigin(viewer).X;
        return matrix * Matrix.CreateTranslation(boundary - (viewer == LeftImage ? bounds.Right : bounds.Left), 0);
    }

    private void ResetZoomToFit()
    {
        _pixelScale = null;
        _leftPageMatrix = _rightPageMatrix = Matrix.Identity;
        _view.Reset();
    }

    /// <summary>
    /// 今の左右の比のまま、倍率を変える。
    /// </summary>
    private void ZoomBy(double factor, Point center)
    {
        _centersView = false;
        _view.ZoomBy(factor, center);
        if (_pixelScale != null)
            _pixelScale = IsFit ? null : _view.Zoom * BaseScale;
        ApplyView();
    }

    /// <summary>
    /// ウィンドウの大きさや画像が変わったときに、表示を合わせ直す。倍率を指定している場合は、その倍率を保つ。
    /// </summary>
    private void RefreshView()
    {
        if (_pixelScale is { } scale && BaseScale != null)
            SetPixelScale(scale);
        else
            ApplyView();
    }

    /// <summary>
    /// 今の角度で、全体が収まる倍率を求める。
    /// </summary>
    private double GetFitZoom()
    {
        if (LeftImage.Rotation == 0 && RightImage.Rotation == 0)
            return 1;

        var size = ImageGrid.Bounds.Size;
        if (PageMode == ImageWindowPageMode.Single)
        {
            var bounds = LeftImage.RotatedImageBounds;
            return bounds.Width > 0 && bounds.Height > 0
                ? Math.Min(size.Width / bounds.Width, size.Height / bounds.Height)
                : 1;
        }

        // 見開きは、もう片方のページもあるため、元の大きさより大きくはしない
        var content = GetContentBounds();
        return Math.Min(1, Math.Min(size.Width / content.Width, size.Height / content.Height));
    }

    /// <summary>表示しているページが、すべて原寸かどうか</summary>
    private bool IsActualSize => BaseScale != null && new[] { LeftImage, RightImage }.All(viewer =>
        viewer.ImageScale is not { } scale || Math.Abs(scale * GetPageMatrix(viewer).M11 * _view.Zoom - 1) < 0.0001);

    private bool IsFit => !HasPageLayout && Math.Abs(_view.Zoom - GetFitZoom()) < 0.001;

    /// <summary>
    /// 今の倍率をボタンと入力欄に反映する。
    /// </summary>
    private void UpdateZoomBar()
    {
        var scale = BaseScale;
        ZoomPanel.IsEnabled = scale != null;

        // 小さい画像や大きい画像でも、原寸にできるようにする
        if (scale is { } s)
            _view.SetActualZoom(1 / s);

        FitButton.Background = IsFit ? _selectedBrush : Brushes.Transparent;
        ActualSizeButton.Background = IsActualSize ? _selectedBrush : Brushes.Transparent;

        if (!ZoomInput.IsFocused)
            ZoomInput.Text = scale is { } value ? ZoomText.Format(_view.Zoom * value) : "";

        // 枠に収めた大きさを基準にしている間は、左右の倍率が違うことがある
        var tip = "原寸を 100% とした倍率（Enter で決定）";
        if (PageMode != ImageWindowPageMode.Single && !HasPageLayout
            && LeftImage.ImageScale is { } left && RightImage.ImageScale is { } right)
        {
            var (leftText, rightText) = (ZoomText.Format(_view.Zoom * left), ZoomText.Format(_view.Zoom * right));
            if (leftText != rightText)
                tip += $"\n左 {leftText}　右 {rightText}";
        }
        ToolTip.SetTip(ZoomInput, tip);
    }

    private void FitButton_Click(object? sender, RoutedEventArgs e)
    {
        _keepsActualSize = false;
        ResetZoomToFit();
        _view.ZoomTo(GetFitZoom(), new Rect(ImageGrid.Bounds.Size).Center);
        ApplyView();
    }

    private void ActualSizeButton_Click(object? sender, RoutedEventArgs e)
    {
        _keepsActualSize = true;
        SetPixelScale(1);
    }

    private void ZoomStepButton_Click(object? sender, RoutedEventArgs e)
    {
        ZoomBy(sender == ZoomInButton ? ZoomStep : 1 / ZoomStep, new Rect(ImageGrid.Bounds.Size).Center);
    }

    /// <summary>
    /// 倍率の入力中のキーを処理する。
    /// </summary>
    /// <returns>入力欄に任せる場合は false</returns>
    private bool HandleZoomInputKey(Key key)
    {
        if (key is not (Key.Enter or Key.Escape))
            return false;

        if (key == Key.Enter && ZoomText.Parse(ZoomInput.Text) is { } scale)
            SetPixelScale(scale);

        // 入力欄から離れると、実際の倍率の表示に戻る
        ImageGrid.Focus();
        return true;
    }
}
