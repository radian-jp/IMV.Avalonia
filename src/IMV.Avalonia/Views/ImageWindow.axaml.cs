namespace IMV.Views;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using IMV.Common;
using IMV.Config;
using IMV.Media;
using IMV.State;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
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

    /// <summary>表示中のページの読み込み。別のページを表示するときにキャンセルする</summary>
    private CancellationTokenSource? _loadCts;
    private ImageViewState? _imageViewState;
    private ThumbnailItemViewModel? _currentLeft;
    private ThumbnailItemViewModel? _currentRight;
    private bool _initialized = false;

    /// <summary>スライダーのドラッグや、続けての操作で、通り過ぎるページを読み込まないための待ち</summary>
    private readonly DispatcherTimer _delayPageLoadTimer =
        new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <summary>操作が止まるのを待っているページ。待っていない場合は null</summary>
    private int? _delayLoadPageIndex;

    private readonly PageRequestQueue _pageRequests;

    /// <summary>プログラムからスライダーを動かしている間は true</summary>
    private bool _updatingSlider;

    /// <summary><see cref="SelectedIndex"/> のページを表示し終えたかどうか。読み込み中と、途中でやめた場合は false</summary>
    private bool _isShown;

    /// <summary>表示し終えたファイル。一覧が更新されたときに、表示し直す必要があるかどうかを調べるために使う</summary>
    private (IFileEntry? Left, IFileEntry? Right) _shownFiles;

    /// <summary>
    /// 表示しようとしたファイルがなくなっていた場合の、そのときの一覧と位置。一覧から取り除かれた後も、そこから前後に移動できるようにする。
    /// それ以外の場合は null
    /// </summary>
    private (ThumbnailItemViewModel[] Items, int Index)? _missing;

    /// <summary>表示しようとしたファイルが、なくなっていたときに発生するイベント。一覧の更新を求める</summary>
    public event Action<IReadOnlyList<ThumbnailItemViewModel>>? FilesMissing;

    private readonly ImagePrefetcher _prefetcher = new(IMVImageFactory.Shared, 0)
    {
        CanPrefetch = entry => !VideoPlaybackFactory.Shared.CanOpen(entry.DisplayName)
    };

    /// <summary>最後に前のページへ移動した場合は true。先読みで、移動した方向のページを優先する</summary>
    private bool _isMovingBack;

    /// <summary>スライダーをマウスで押している間は true</summary>
    private bool _isDragging;

    /// <summary>最後に全画面表示にしたときの、その前の状態</summary>
    private WindowInfo? _infoBeforeFullScreen;

    /// <summary>全画面表示かどうか。全画面表示から最小化している間も true</summary>
    private bool _isFullScreen;

    /// <summary>全画面表示の、戻り方の案内を消すまでの時間</summary>
    private readonly DispatcherTimer _fullScreenHintTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    /// <summary>押したままの Esc か F11。押し続けたときの繰り返しで、全画面表示の終了に続けて閉じないようにする</summary>
    private Key? _heldKey;

    private int SelectedIndex
    {
        get => _imageViewState!.SelectedThumbnailIndex;
        set => _imageViewState!.SelectedThumbnailIndex = value;
    }

    public ImageWindow()
    {
        InitializeComponent();
        _pageRequests = new PageRequestQueue(SetPageIndexAsync);
        DisplayColor.Track(this);

        // 設定の読み込み
        var config = IMVConfig.Shared.Load();

        // ウィンドウ状態を復元
        config.ImageWindowInfo.Restore(this);
        PageMode = config.ImageWindowPageMode;
        SetPrefetchLimit(config.ImagePrefetchMB);

        _delayPageLoadTimer.Tick += OnDelayPageLoadStart;

        // フォーカス中のコントロールより先にキー操作を処理する
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, _) => _heldKey = null, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _heldKey = null;

        _fullScreenHintTimer.Tick += (_, _) => HideFullScreenHint();
        AddHandler(PointerMovedEvent, (_, e) => UpdateTopBar(e.GetPosition(this).Y), RoutingStrategies.Tunnel);
        PointerExited += (_, _) => UpdateTopBar(null);

        foreach (var viewer in new[] { LeftImage, RightImage })
        {
            viewer.ImageFactory = IMVImageFactory.Shared;
            viewer.PlaybackFactory = VideoPlaybackFactory.Shared;
            viewer.Prefetcher = _prefetcher;
        }

        // ドラッグ中は先読みしない。離したことは、スライダーの外でも分かるようにウィンドウで受け取る
        PageSlider.AddHandler(PointerPressedEvent, (_, _) => _isDragging = true, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPreviewPointerReleased, RoutingStrategies.Tunnel);

        LeftImage.ContextMenu = CreateMenu(LeftImage);
        RightImage.ContextMenu = CreateMenu(RightImage);
        InitializeZoom();
        InitializeZoomBar();

        _initialized = true;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        CancelPageRequests();
        _loadCts?.Cancel();
        _fullScreenHintTimer.Stop();

        // 現在の状態を Config オブジェクトに格納
        var config = IMVConfig.Shared.Load();
        // 全画面表示のまま閉じても、次は元の大きさで開く
        config.ImageWindowInfo = _isFullScreen && _infoBeforeFullScreen != null
            ? _infoBeforeFullScreen
            : WindowInfo.FromWindow(this);
        config.ImageWindowPageMode = PageMode;
        IMVConfig.Shared.Save(config);

        _prefetcher.Dispose();
        LeftImage.Clear();
        RightImage.Clear();

        base.OnClosing(e);
    }

    /// <summary>
    /// 操作が止まってから、ページを表示する。
    /// </summary>
    private void BeginDelayPageLoad(int index)
    {
        CancelPageRequests();
        _prefetcher.Stop();
        _delayLoadPageIndex = index;

        // 読み込み中のページは通り過ぎたため、後から表示されないようにする
        if (!_isShown)
            _loadCts?.Cancel();

        // タイトル更新（ロード開始）
        UpdateTitle(index, GetCurrentPageViewModel(index), true);

        _delayPageLoadTimer.Start();
    }

    /// <summary>
    /// 表示を待っているページを取り消す。
    /// </summary>
    /// <returns>待っていたページ。ない場合は null</returns>
    private int? CancelPageRequests()
    {
        var index = _delayLoadPageIndex ?? _pageRequests.Next;
        _delayPageLoadTimer.Stop();
        _delayLoadPageIndex = null;
        _pageRequests.Clear();
        return index;
    }

    /// <summary>
    /// キーやホイールでページを移動する。待たずに表示を始めるが、前のページを読み込んでいる間は、操作が止まるのを待つ。
    /// </summary>
    /// <param name="direction">次へは 1、前へは -1</param>
    /// <param name="onePage">見開きでも1ページだけ動かし、左右の組み合わせを変える</param>
    private async Task MovePageAsync(int direction, bool onePage = false)
    {
        var step = onePage ? 1 : (int)PageSlider.SmallChange;
        if (_missing is { } missing && _isShown)
        {
            if (FindRemaining(missing.Items, missing.Index + direction * step, direction) is not { } page)
                return;

            CancelPageRequests();
            UpdateSlider(page);
            await _pageRequests.RequestAsync(page);
            return;
        }

        // 続けて操作した場合は、表示を待っているページから数える
        var current = (int)PageSlider.Value;
        var index = Math.Clamp(current + direction * step, 0, Math.Max(0, _items.Count - 1));
        if (index == current)
            return;

        UpdateSlider(index);
        if (!_isShown)
        {
            BeginDelayPageLoad(index);
            return;
        }

        CancelPageRequests();
        UpdateTitle(index, GetCurrentPageViewModel(index), true);
        await _pageRequests.RequestAsync(index);
    }

    /// <param name="old">なくなったファイルを含む、前の一覧</param>
    /// <param name="index">移動先の、前の一覧での位置。なくなっている場合は、その先に残っているものにする</param>
    /// <returns>今の一覧での位置。残っているものがない場合は null</returns>
    private int? FindRemaining(ThumbnailItemViewModel[] old, int index, int direction)
    {
        if (_items.Count == 0)
            return null;

        index = Math.Clamp(index, 0, old.Length - 1);
        var positions = _items.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i);
        var (before, after) = (old.Take(index).Reverse(), old.Skip(index + 1));
        foreach (var item in direction > 0 ? [old[index], .. after, .. before] : new[] { old[index] }.Concat(before).Concat(after))
        {
            if (positions.TryGetValue(item, out var position))
                return position;
        }
        return null;
    }

    private void OnePageButton_Click(object? sender, RoutedEventArgs e) =>
        _ = MovePageAsync(sender == NextPageButton ? 1 : -1, onePage: true);

    /// <summary>
    /// スライダーをページに合わせる。同じページの範囲にある場合は、ドラッグ中のつまみを引き戻さないよう、そのままにする。
    /// </summary>
    private void UpdateSlider(int index)
    {
        if ((int)PageSlider.Value == index)
            return;

        _updatingSlider = true;
        PageSlider.Value = index;
        _updatingSlider = false;
    }

    private async void OnDelayPageLoadStart(object? sender, EventArgs e)
    {
        if (CancelPageRequests() is { } page)
            await _pageRequests.RequestAsync(page);
    }

    /// <summary>
    /// 外部から表示開始
    /// </summary>
    public async Task ShowImagesAsync(
        IReadOnlyList<ThumbnailItemViewModel> items,
        ImageViewState imageViewState)
    {
        // 前の一覧のページを、新しい一覧で表示しない
        CancelPageRequests();

        _items = items ?? Array.Empty<ThumbnailItemViewModel>();
        _imageViewState = imageViewState;
        _isMovingBack = false;

        // 範囲が狭くなると、スライダーの位置も変わる
        _updatingSlider = true;
        PageSlider.Maximum = (int)_items.Count - 1;
        _updatingSlider = false;

        if (_items.Count == 0)
        {
            SelectedIndex = 0;
            _prefetcher.Keep([]);
            await ClearAsync();
            UpdateTitle(0, null);
            return;
        }

        await RefreshAsync();
    }

    /// <summary>
    /// 表示をそのまま残し、一覧から切り離す。フォルダごとなくなり、一覧に別のフォルダを表示するときに使う。
    /// </summary>
    public void DetachItems()
    {
        CancelPageRequests();
        _prefetcher.Keep([]);
        _items = [];

        _updatingSlider = true;
        PageSlider.Maximum = 0;
        _updatingSlider = false;
    }

    /// <summary>
    /// 一覧の内容が変わったことを反映する。表示中の画像に変化がなければ、動画の再生や拡大を妨げないよう、そのままにする。
    /// ファイルがなくなったことを表示している場合も、移動するまでそのままにする。
    /// </summary>
    public Task UpdateImagesAsync(IReadOnlyList<ThumbnailItemViewModel> items, ImageViewState imageViewState)
    {
        // フォルダごとなくなった場合は、次に開かれるまで、別のフォルダの画像を表示しない
        if (_missing != null && _isShown && _items.Count == 0)
            return Task.CompletedTask;

        if (_missing != null && _isShown && _items == items)
        {
            _updatingSlider = true;
            PageSlider.Maximum = items.Count - 1;
            _updatingSlider = false;
            UpdateSlider(Math.Max(0, SelectedIndex));
            return Task.CompletedTask;
        }

        if (_items != items || items.Count == 0 || !_isShown || _pageRequests.Next != null || _delayLoadPageIndex != null)
            return ShowImagesAsync(items, imageViewState);

        var index = SelectedIndex;
        var pages = GetCurrentPageViewModel(index);
        if (_shownFiles != (pages.Left?.FileEntry, pages.Right?.FileEntry))
            return ShowImagesAsync(items, imageViewState);

        _updatingSlider = true;
        PageSlider.Maximum = items.Count - 1;
        _updatingSlider = false;
        UpdateSlider(index);
        UpdateTitle(index, pages);
        _prefetcher.Keep([.. GetEntries(index), .. GetNeighborEntries(index)]);
        StartPrefetch();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 画像更新
    /// </summary>
    private async Task UpdateImagesAsync(int index, CurrentPages pages, CancellationToken token)
    {
        var left = pages.Left;
        var right = pages.Right;
        var files = (left?.FileEntry, right?.FileEntry);

        await LeftImage.ShowAsync(left?.FileEntry, token);
        await RightImage.ShowAsync(right?.FileEntry, token);

        // 表示できなかった場合だけ、ファイルがあるかどうかを調べる
        var isLeftMissing = await IsMissingAsync(LeftImage, left);
        var isRightMissing = await IsMissingAsync(RightImage, right);

        // 古い結果と、途中でやめた結果なら破棄
        if (token.IsCancellationRequested)
            return;

        _isShown = true;
        _shownFiles = files;

        // なくなったファイルでは、右クリックメニューを表示しない
        _currentLeft = isLeftMissing ? null : left;
        _currentRight = isRightMissing ? null : right;

        // タイトル更新（ロード完了）
        UpdateTitle(index, pages);

        if (isLeftMissing || isRightMissing)
        {
            LeftImage.Message = isLeftMissing ? GetMissingMessage(left!) : null;
            RightImage.Message = isRightMissing ? GetMissingMessage(right!) : null;
            _missing = ([.. _items], index);
            FilesMissing?.Invoke([.. new[] { isLeftMissing ? left : null, isRightMissing ? right : null }.OfType<ThumbnailItemViewModel>()]);
            return;
        }

        StartPrefetch();

        static async Task<bool> IsMissingAsync(MediaViewerControl viewer, ThumbnailItemViewModel? item)
            => viewer.IsEmpty && item?.FileEntry is { } entry && await Task.Run(entry.IsMissing);

        static string GetMissingMessage(ThumbnailItemViewModel item) => $"ファイルが見つかりません\n{item.DisplayName}";
    }

    /// <summary>
    /// 先に読み込んでおく画像の、メモリ使用量の上限を変更する。
    /// </summary>
    /// <param name="megabytes">0 の場合は先に読み込まない</param>
    public void SetPrefetchLimit(int megabytes)
    {
        _prefetcher.MaxBytes = Math.Clamp(megabytes, 0, IMVConfig.MaxImagePrefetchMB) * 1024L * 1024;
        StartPrefetch();
    }

    /// <summary>
    /// 表示し終えて操作も止まっている場合に、次と前のページを先に読み込む。
    /// </summary>
    private void StartPrefetch()
    {
        if (_isShown && !_isDragging && _delayLoadPageIndex == null && _pageRequests.Next == null)
            _ = _prefetcher.StartAsync(GetNeighborEntries(SelectedIndex));
    }

    /// <summary>
    /// 次と前のページのファイルを、先読みで優先する順に返す。
    /// </summary>
    private IReadOnlyList<IFileEntry> GetNeighborEntries(int index)
    {
        var step = (int)PageSlider.SmallChange * (_isMovingBack ? -1 : 1);
        return [.. GetEntries(index + step), .. GetEntries(index - step)];
    }

    private IEnumerable<IFileEntry> GetEntries(int index)
    {
        // 左から順に表示するため、同じ順にする
        var pages = GetCurrentPageViewModel(index);
        return new[] { pages.Left?.FileEntry, pages.Right?.FileEntry }.OfType<IFileEntry>();
    }

    private void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging)
            return;

        _isDragging = false;
        UpdateTopBar(e.GetPosition(this).Y);
        StartPrefetch();
    }

    #region 全画面表示

    /// <summary>
    /// 全画面表示と、その前の状態を切り替える。
    /// </summary>
    private void ToggleFullScreen()
    {
        if (_isFullScreen)
        {
            WindowState = _infoBeforeFullScreen?.State ?? WindowState.Normal;
            return;
        }

        _infoBeforeFullScreen = WindowInfo.FromWindow(this);
        WindowState = WindowState.FullScreen;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // Windows の操作で状態が変わることもあるため、変わった結果に合わせる
        if (change.Property != WindowStateProperty || !_initialized || WindowState == WindowState.Minimized)
            return;

        var fullScreen = WindowState == WindowState.FullScreen;
        if (fullScreen != _isFullScreen)
        {
            _isFullScreen = fullScreen;
            ApplyFullScreenLayout(fullScreen);
        }
        else if (fullScreen)
        {
            // 最小化から戻すと、枠の分だけ画面からはみ出すため、合わせ直す
            Dispatcher.UIThread.Post(() =>
            {
                if (WindowState == WindowState.FullScreen)
                    WindowInfo.FitToScreen(this);
            });
        }
    }

    private void ApplyFullScreenLayout(bool fullScreen)
    {
        TopBar.IsVisible = !fullScreen;
        FullScreenButtonText.IsVisible = fullScreen;
        ToolTip.SetTip(FullScreenButton, fullScreen ? null : "全画面表示（F11）");

        // 画像を画面いっぱいに広げる。上部のバーは重ねて表示し、出し入れしても画像の大きさを変えない
        Grid.SetRow(ImageGrid, fullScreen ? 0 : 1);
        Grid.SetRowSpan(ImageGrid, fullScreen ? 2 : 1);
        foreach (var border in ImageGrid.Children.OfType<Border>())
            border.BorderThickness = new Thickness(fullScreen ? 0 : 1);

        HideFullScreenHint();
        if (fullScreen)
        {
            FullScreenHint.IsVisible = true;
            _fullScreenHintTimer.Start();
        }
    }

    private void HideFullScreenHint()
    {
        _fullScreenHintTimer.Stop();
        FullScreenHint.IsVisible = false;
    }

    /// <summary>
    /// 全画面表示のとき、マウスの位置に合わせて上部のバーを出し入れする。
    /// </summary>
    /// <param name="y">マウスの縦の位置。ウィンドウの外の場合は null</param>
    private void UpdateTopBar(double? y)
    {
        if (!_isFullScreen || _isDragging)
            return;

        // 上端に着いたら表示し、操作中に消えないよう、バーから少し離れるまでは残す
        TopBar.IsVisible = y <= (TopBar.IsVisible ? 60 : 4);
    }

    private void FullScreenButton_Click(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    #endregion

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

        if (SelectedIndex == index && _isShown && _missing == null)
        {
            // 移動した後、読み込む前に元のページに戻った場合。タイトルだけが移動先のものになっている
            UpdateTitle(index, GetCurrentPageViewModel(index));
            return;
        }

        _isMovingBack = index < SelectedIndex;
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
        // 以前のロードをキャンセル
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        _isShown = false;
        _missing = null;

        var index = SelectedIndex;

        // スライダー位置の同期
        UpdateSlider(index);

        var pages = GetCurrentPageViewModel(index);

        // 今まで表示していた画像は、隣のページになる場合は残し、それ以外は表示が変わったときに破棄する
        _prefetcher.Keep([.. GetEntries(index), .. GetNeighborEntries(index)]);

        // タイトル更新（ロード開始）
        UpdateTitle(index, pages, true);

        await UpdateImagesAsync(index, pages, _loadCts.Token);
    }

    /// <summary>
    /// キーボード操作
    /// </summary>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        // Alt+F4 などのシステム操作は妨げない
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;

        if (e.Key is Key.Escape or Key.F11)
        {
            e.Handled = true;
            if (_heldKey == e.Key)
                return;
            _heldKey = e.Key;
        }

        if (ZoomInput.IsFocused && e.Key != Key.F11)
        {
            e.Handled = HandleZoomInputKey(e.Key);
            return;
        }

        switch (e.Key)
        {
            case Key.F11:
                ToggleFullScreen();
                break;

            case Key.Right:
                _ = MovePageAsync(1, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;

            case Key.Left:
                _ = MovePageAsync(-1, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                break;

            case Key.D0 or Key.NumPad0 when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                _keepsActualSize = false;
                ResetView(LeftImage, RightImage);
                break;

            case Key.Escape when _isFullScreen:
                ToggleFullScreen();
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

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ZoomBy(Math.Pow(ZoomStep, e.Delta.Y), e.GetPosition(ImageGrid));
        }
        else
        {
            _ = MovePageAsync(e.Delta.Y > 0 ? -1 : 1);
        }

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

        // 移動先のページを待っている場合は、そのページから表示する
        if (CancelPageRequests() is { } page)
            SelectedIndex = page;
        await RefreshAsync();
    }

    /// <summary>
    /// PDF のページを表示している場合に、今の解像度で表示し直す。
    /// </summary>
    public async Task ReloadPagesAsync()
    {
        if (_currentLeft?.FileEntry is IRenderableFileEntry || _currentRight?.FileEntry is IRenderableFileEntry)
            await RefreshAsync();
    }

    private void OnPageModeChanged(ImageWindowPageMode newValue)
    {
        ApplyPageModeLayout(newValue);
    }

    private void PageSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_initialized || !IsVisible || _updatingSlider)
            return;

        // 止めている間のわずかな動きで、読み込みをやり直さない
        var index = (int)e.NewValue;
        if (index == (_delayLoadPageIndex ?? _pageRequests.Next ?? _imageViewState?.SelectedThumbnailIndex))
            return;

        BeginDelayPageLoad(index);
    }
}
