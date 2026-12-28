namespace IMV.Views;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using IMV.Common;
using IMV.Config;
using IMV.Media;
using IMV.State;
using RadianTools.UI.ViewModels;

public enum ImageWindowPageMode
{
    /// <summary>未設定</summary>
    NotSet,
    /// <summary>1ページ</summary>
    Single = 1,
    /// <summary>2ページ(右→左)</summary>
    DoubleRL,
    /// <summary>2ページ(左→右)</summary>
    DoubleLR
}

public partial class ImageWindow : Window
{
    private record struct CurrentPages(ThumbnailItemViewModel? Left, ThumbnailItemViewModel? Right);

    private IReadOnlyList<ThumbnailItemViewModel> _items = Array.Empty<ThumbnailItemViewModel>();

    public ImageWindowPageMode PageMode
    {
        get => _pageMode;
        private set
        {
            if (value == _pageMode)
                return;

            _pageMode = value;
            switch (_pageMode)
            {
                case ImageWindowPageMode.Single:
                    ButtonPageModeSingle.IsChecked = true;
                    PageSlider.SmallChange = 1;
                    break;

                case ImageWindowPageMode.DoubleRL:
                    ButtonPageModeDoubleRL.IsChecked = true;
                    PageSlider.SmallChange = 2;
                    break;

                case ImageWindowPageMode.DoubleLR:
                    ButtonPageModeDoubleLR.IsChecked = true;
                    PageSlider.SmallChange = 2;
                    break;
            }

            OnPageModeChanged(value);
        }
    }
    private ImageWindowPageMode _pageMode = ImageWindowPageMode.NotSet;

    private int _loadVersion;
    private CancellationTokenSource? _loadCts;
    private ImageViewState? _imageViewState;
    private ThumbnailItemViewModel? _currentLeft;
    private ThumbnailItemViewModel? _currentRight;
    private bool _initialized = false;

    private readonly DispatcherTimer _delayPageLoadTimer =
        new() { Interval = TimeSpan.FromMilliseconds(100) };

    private int _delayLoadPageIndex = -1;

    private int SelectedIndex
    {
        get => _imageViewState!.SelectedThumbnailIndex;
        set => _imageViewState!.SelectedThumbnailIndex = value;
    }

    public ImageWindow()
    {
        InitializeComponent();

        // 設定の読み込み
        var config = IMVConfig.Shared.Load();

        // ウィンドウ状態を復元
        config.ImageWindowInfo.Restore(this);
        PageMode = config.ImageWindowPageMode;

        _delayPageLoadTimer.Tick += OnDelayPageLoadStart;

        // フォーカス中のコントロールより先にキー操作を処理する
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            viewer.ImageFactory = IMVImageFactory.Shared;
            viewer.PlaybackFactory = VideoPlaybackFactory.Shared;
        }

        LeftImage.ContextMenu = new ImageContextMenu(LeftImage, () => _currentLeft);
        RightImage.ContextMenu = new ImageContextMenu(RightImage, () => _currentRight);

        _initialized = true;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _delayPageLoadTimer.Stop();
        _loadCts?.Cancel();

        // 現在の状態を Config オブジェクトに格納
        var config = IMVConfig.Shared.Load();
        config.ImageWindowInfo = WindowInfo.FromWindow(this);
        config.ImageWindowPageMode = PageMode;
        IMVConfig.Shared.Save(config);

        LeftImage.Clear();
        RightImage.Clear();

        base.OnClosing(e);
    }

    private void BeginDelayPageLoad(int index)
    {
        _delayLoadPageIndex = index;

        // タイトル更新（ロード開始）
        var pages = GetCurrentPageViewModel(index);
        UpdateTitle(index, pages, true);

        _delayPageLoadTimer.Stop();
        _delayPageLoadTimer.Start();
    }

    private async void OnDelayPageLoadStart(object? sender, EventArgs e)
    {
        _delayPageLoadTimer.Stop();

        var page = Interlocked.Exchange(ref _delayLoadPageIndex, -1);
        if (page < 0)
            return;

        await SetPageIndexAsync(page);
    }

    /// <summary>
    /// 外部から表示開始
    /// </summary>
    public async Task ShowImagesAsync(
        IReadOnlyList<ThumbnailItemViewModel> items,
        ImageViewState imageViewState)
    {
        _items = items ?? Array.Empty<ThumbnailItemViewModel>();
        _imageViewState = imageViewState;
        PageSlider.Maximum = (int)_items.Count - 1;

        if (_items.Count == 0)
        {
            SelectedIndex = 0;
            await ClearAsync();
            UpdateTitle(0, null);
            return;
        }

        await RefreshAsync();
    }

    /// <summary>
    /// 画像更新
    /// </summary>
    private async Task UpdateImagesAsync(int index, CurrentPages pages)
    {
        var token = _loadCts?.Token ?? CancellationToken.None;
        var version = _loadVersion;

        var left = pages.Left;
        var right = pages.Right;

        await LeftImage.ShowAsync(left?.FileEntry, token);
        await RightImage.ShowAsync(right?.FileEntry, token);

        // 古い結果なら破棄
        if (version != _loadVersion)
            return;

        _currentLeft = left;
        _currentRight = right;

        // タイトル更新（ロード完了）
        UpdateTitle(index, pages);
    }

    /// <summary>
    /// ページモードレイアウト反映
    /// </summary>
    private void ApplyPageModeLayout(ImageWindowPageMode pageMode)
    {
        switch (pageMode)
        {
            case ImageWindowPageMode.Single:
                ImageGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                ImageGrid.ColumnDefinitions[1].Width = new GridLength(0);
                break;

            case ImageWindowPageMode.DoubleRL:
            case ImageWindowPageMode.DoubleLR:
                ImageGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                ImageGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
                break;
        }
    }

    /// <summary>
    /// タイトル更新
    /// </summary>
    private void UpdateTitle(int currentIndex, CurrentPages? pages, bool loading = false)
    {
        if (!pages.HasValue)
        {
            Title = "";
            return;
        }

        var left = pages.Value.Left;
        var right = pages.Value.Right;

        var total = _items.Count;
        var page = _items.Count == 0 ? 0 : currentIndex + 1;
        var strLoading = loading ? " (Loading...)" : "";

        if (left != null && right != null)
        {
            if (PageMode == ImageWindowPageMode.DoubleLR)
            {
                Title = $"({page}, {page + 1} / {total}) L:{left?.DisplayName} R:{right?.DisplayName}{strLoading}";
            }
            else
            {
                Title = $"({page + 1}, {page} / {total}) L:{left?.DisplayName} R:{right?.DisplayName}{strLoading}";
            }
            return;
        }
        if (left != null)
        {
            Title = $"({page} / {total}) {left?.DisplayName}{strLoading}";
            return;
        }

        Title = $"({page} / {total}) {right?.DisplayName}{strLoading}";
    }

    /// <summary>
    /// 表示クリア
    /// </summary>
    private Task ClearAsync()
    {
        LeftImage.Clear();
        RightImage.Clear();
        return Task.CompletedTask;
    }

    private async Task SetPageIndexAsync(int index)
    {
        if (_items.Count == 0)
            return;

        if (SelectedIndex == index)
            return;

        SelectedIndex = index;
        await RefreshAsync();
    }

    private CurrentPages GetCurrentPageViewModel(int index)
    {
        ThumbnailItemViewModel? right = null;
        ThumbnailItemViewModel? left = null;
        switch (PageMode)
        {
            case ImageWindowPageMode.Single:
                left = GetItem(index);
                break;

            case ImageWindowPageMode.DoubleRL:
                left = GetItem(index + 1);
                right = GetItem(index);
                break;

            case ImageWindowPageMode.DoubleLR:
                left = GetItem(index);
                right = GetItem(index + 1);
                break;
        }

        return new CurrentPages(left, right);
    }

    /// <summary>
    /// 再描画
    /// </summary>
    private async Task RefreshAsync()
    {
        //バージョンを更新し、以前のロードをキャンセル
        Interlocked.Increment(ref _loadVersion);
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();

        var index = SelectedIndex;

        // スライダー位置の同期
        PageSlider.Value = index;

        var pages = GetCurrentPageViewModel(index);

        // タイトル更新（ロード開始）
        UpdateTitle(index, pages, true);

        await UpdateImagesAsync(index, pages);
    }

    /// <summary>
    /// キーボード操作
    /// </summary>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        // Alt+F4 などのシステム操作は妨げない
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;

        switch (e.Key)
        {
            case Key.Right:
                PageSlider.Value += PageSlider.SmallChange;
                break;

            case Key.Left:
                PageSlider.Value -= PageSlider.SmallChange;
                break;

            case Key.Escape:
                Close();
                break;
        }

        e.Handled = true;
    }

    /// <summary>
    /// ホイール操作
    /// </summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (e.Delta.Y == 0)
            return;

        if (e.Delta.Y > 0)
            PageSlider.Value -= PageSlider.SmallChange;
        else
            PageSlider.Value += PageSlider.SmallChange;

        e.Handled = true;
    }

    /// <summary>
    /// インデックス安全取得
    /// </summary>
    private ThumbnailItemViewModel? GetItem(int index)
    {
        if ((uint)index >= (uint)_items.Count)
            return null;

        return _items[index];
    }

    private async void ButtonPageMode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb)
            return;

        if (rb.Tag is not ImageWindowPageMode mode)
            return;

        await SetPageModeAsync(mode);
    }

    /// <summary>
    /// ページの表示方法を変更し、表示し直す。
    /// </summary>
    public async Task SetPageModeAsync(ImageWindowPageMode mode)
    {
        if (mode == PageMode)
            return;

        PageMode = mode;
        await RefreshAsync();
    }

    private void OnPageModeChanged(ImageWindowPageMode newValue)
    {
        ApplyPageModeLayout(newValue);
    }

    private void PageSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_initialized || !IsVisible)
            return;

        BeginDelayPageLoad((int)e.NewValue);
    }
}
