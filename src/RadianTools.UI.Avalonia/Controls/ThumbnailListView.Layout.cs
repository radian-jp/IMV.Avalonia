using Avalonia;
using Avalonia.Controls;
using RadianTools.UI.Imaging;

namespace RadianTools.UI.Controls;

/// <summary>
/// 項目の大きさの計算。サムネイルは画面のピクセル単位、名前は画面の拡大率に合わせた大きさにする。
/// </summary>
public partial class ThumbnailListView
{
    // 全体のフォントの大きさ（既定は 14）に対する、名前の文字の大きさ
    private const double NameFontScale = 12.0 / 14.0;

    // 文字の大きさに対する、行の高さ
    private const double NameLineScale = 1.45;

    /// <summary>種類を示すアイコンの高さ（画面のピクセル単位）</summary>
    private const double KindIconPixels = 25.0;

    public static readonly DirectProperty<ThumbnailListView, double> ItemWidthProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailListView, double>(nameof(ItemWidth), x => x.ItemWidth);

    public static readonly DirectProperty<ThumbnailListView, double> ItemHeightProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailListView, double>(nameof(ItemHeight), x => x.ItemHeight);

    public static readonly DirectProperty<ThumbnailListView, double> KindIconHeightProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailListView, double>(nameof(KindIconHeight), x => x.KindIconHeight);

    public static readonly DirectProperty<ThumbnailListView, double> NameFontSizeProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailListView, double>(nameof(NameFontSize), x => x.NameFontSize);

    public static readonly DirectProperty<ThumbnailListView, double> NameLineHeightProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailListView, double>(nameof(NameLineHeight), x => x.NameLineHeight);

    public static readonly DirectProperty<ThumbnailListView, double> TextHeightProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailListView, double>(nameof(TextHeight), x => x.TextHeight);

    private double _itemWidth = 120, _itemHeight = 120, _kindIconHeight = KindIconPixels;
    private double _nameFontSize = 12, _nameLineHeight = 17.4, _textHeight = 34.8;

    /// <summary>サムネイルの幅を、画面の拡大率に応じた Avalonia の単位にしたもの。</summary>
    public double ItemWidth
    {
        get => _itemWidth;
        private set => SetAndRaise(ItemWidthProperty, ref _itemWidth, value);
    }

    /// <summary>サムネイルの高さを、画面の拡大率に応じた Avalonia の単位にしたもの。</summary>
    public double ItemHeight
    {
        get => _itemHeight;
        private set => SetAndRaise(ItemHeightProperty, ref _itemHeight, value);
    }

    /// <summary>種類を示すアイコンの高さ。</summary>
    public double KindIconHeight
    {
        get => _kindIconHeight;
        private set => SetAndRaise(KindIconHeightProperty, ref _kindIconHeight, value);
    }

    /// <summary>名前の文字の大きさ。</summary>
    public double NameFontSize
    {
        get => _nameFontSize;
        private set => SetAndRaise(NameFontSizeProperty, ref _nameFontSize, value);
    }

    /// <summary>名前の1行の高さ。</summary>
    public double NameLineHeight
    {
        get => _nameLineHeight;
        private set => SetAndRaise(NameLineHeightProperty, ref _nameLineHeight, value);
    }

    /// <summary>ファイル名表示部の高さ。</summary>
    public double TextHeight
    {
        get => _textHeight;
        private set => SetAndRaise(TextHeightProperty, ref _textHeight, value);
    }

    private TopLevel? _topLevel;

    /// <summary>大きさを変える前に、見えている範囲の先頭にあった項目。並べ直した後に、同じ項目が先頭になる位置へスクロールする。</summary>
    private int? _anchorIndex;

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel != null)
            _topLevel.ScalingChanged += OnScalingChanged;
        UpdateItemLayout();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_topLevel != null)
            _topLevel.ScalingChanged -= OnScalingChanged;
        _topLevel = null;
    }

    private void OnScalingChanged(object? sender, EventArgs e) => UpdateItemLayout();

    /// <summary>
    /// 項目の大きさを計算し直す。変わった場合は、見えるようになった項目を読み込む。
    /// </summary>
    private void UpdateItemLayout()
    {
        var before = (ItemWidth, ItemHeight, TextHeight);
        var anchor = _anchorIndex ?? FindFirstVisibleIndex();

        var scaling = _topLevel?.RenderScaling ?? 1.0;
        ItemWidth = ThumbnailWidth / scaling;
        ItemHeight = ThumbnailHeight / scaling;
        KindIconHeight = KindIconPixels / scaling;
        NameFontSize = FontSize * NameFontScale;
        NameLineHeight = NameFontSize * NameLineScale;
        TextHeight = NameLineHeight * Math.Max(0, NameLines);

        if (before != (ItemWidth, ItemHeight, TextHeight))
        {
            _anchorIndex = anchor;
            RestartLoading();
        }
    }

    private int? FindFirstVisibleIndex()
    {
        if (_scrollViewer == null)
            return null;

        return PART_ListBox.GetRealizedContainers()
            .Where(x => x.IsVisible && x.TranslatePoint(new Point(0, x.Bounds.Height / 2), _scrollViewer) is { Y: >= 0 })
            .Select(PART_ListBox.IndexFromContainer)
            .Where(x => x >= 0)
            .Cast<int?>()
            .Min();
    }

    private void RestoreAnchor()
    {
        if (_anchorIndex is not { } index)
            return;

        _anchorIndex = null;
        if (_scrollViewer == null || index >= _entries.Count)
            return;

        PART_ListBox.ScrollIntoView(index);
        if (PART_ListBox.ContainerFromIndex(index)?.TranslatePoint(default, _scrollViewer) is { } position)
            _scrollViewer.Offset = _scrollViewer.Offset.WithY(_scrollViewer.Offset.Y + position.Y);
    }

    /// <summary>
    /// サムネイルの大きさを変えたときに、作成済みのものを破棄し、新しい大きさで読み込み直す。
    /// </summary>
    private void ResetThumbnails()
    {
        CancelLoading(null);
        foreach (var item in _entries)
        {
            item.Thumbnail = null;
            item.IsCacheChecked = false;
        }
        UpdateItemLayout();
        RestartLoading();
    }

    /// <summary>
    /// 少し待ってから、見えている範囲を読み込む。
    /// </summary>
    private void RestartLoading()
    {
        if (!_initialized || _disposed)
            return;

        CancelLoading(null);
        _scrollStopTimer.Stop();
        _scrollStopTimer.Start();
    }
}
