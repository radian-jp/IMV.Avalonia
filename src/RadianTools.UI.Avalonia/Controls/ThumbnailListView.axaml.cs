using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RadianTools.UI.Imaging;
using RadianTools.UI.Threading;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Windows.Interop;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;

namespace RadianTools.UI.Controls;

/// <summary>
/// 画像やサムネイルをリスト表示するための ListView コントロール。
/// 可視範囲内のアイテムのみをロードする最適化処理を含んでいる。
/// </summary>
public partial class ThumbnailListView : UserControl, IDisposable
{
    public static readonly StyledProperty<double> ThumbnailWidthProperty =
        AvaloniaProperty.Register<ThumbnailListView, double>(nameof(ThumbnailWidth), 120.0);

    public static readonly StyledProperty<double> ThumbnailHeightProperty =
        AvaloniaProperty.Register<ThumbnailListView, double>(nameof(ThumbnailHeight), 120.0);

    public static readonly StyledProperty<int> NameLinesProperty =
        AvaloniaProperty.Register<ThumbnailListView, int>(nameof(NameLines), 2);

    public static readonly StyledProperty<string?> FolderProperty =
        AvaloniaProperty.Register<ThumbnailListView, string?>(nameof(Folder));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<ThumbnailListView, int>(nameof(SelectedIndex), -1, coerce: static (o, v) => ((ThumbnailListView)o).CoerceSelectedIndex(v));

    /// <summary><see cref="LoadThreads"/> の既定値。論理プロセッサ数の半分</summary>
    public static int DefaultLoadThreads => Math.Max(1, Environment.ProcessorCount / 2);

    public static readonly StyledProperty<int> LoadThreadsProperty =
        AvaloniaProperty.Register<ThumbnailListView, int>(nameof(LoadThreads), DefaultLoadThreads);

    public static readonly StyledProperty<ThumbnailCacheInfo?> CacheInfoProperty =
        AvaloniaProperty.Register<ThumbnailListView, ThumbnailCacheInfo?>(nameof(CacheInfo));

    /// <summary>
    /// サムネイルのキャッシュ設定。null の場合、キャッシュは使われない。
    /// 変更する場合は、新しいインスタンスを設定する（値の書き換えは反映されない）。
    /// </summary>
    public ThumbnailCacheInfo? CacheInfo
    {
        get => GetValue(CacheInfoProperty);
        set => SetValue(CacheInfoProperty, value);
    }

    /// <summary>サムネイルの幅。画面の拡大率によらない、画面のピクセル単位。</summary>
    public double ThumbnailWidth
    {
        get => GetValue(ThumbnailWidthProperty);
        set => SetValue(ThumbnailWidthProperty, value);
    }

    /// <summary>サムネイルの高さ。画面の拡大率によらない、画面のピクセル単位。</summary>
    public double ThumbnailHeight
    {
        get => GetValue(ThumbnailHeightProperty);
        set => SetValue(ThumbnailHeightProperty, value);
    }

    /// <summary>ファイル名を表示する行数。0 の場合は表示しない。</summary>
    public int NameLines
    {
        get => GetValue(NameLinesProperty);
        set => SetValue(NameLinesProperty, value);
    }

    /// <summary>表示するフォルダ（ZIP、PDF、複数ページのTIFFも可）。</summary>
    public string? Folder
    {
        get => GetValue(FolderProperty);
        set => SetValue(FolderProperty, value);
    }

    /// <summary>選択中の画像のインデックス（<see cref="Items"/> 内の位置）。フォルダを選択している間は、直前の値のまま。</summary>
    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>サムネイルを並列で読み込むスレッド数。1～論理プロセッサ数の範囲で使う。</summary>
    public int LoadThreads
    {
        get => GetValue(LoadThreadsProperty);
        set => SetValue(LoadThreadsProperty, value);
    }

    /// <summary>
    /// 選択アイテム変更時のイベントハンドラ。
    /// </summary>
    public event EventHandler<ThumbnailItemEventArgs>? SelectedItemChanged;

    public event EventHandler<ThumbnailItemEventArgs>? ItemDoubleClick;

    /// <summary>
    /// フォルダがダブルクリックまたは Enter で開かれたときのイベントハンドラ。
    /// </summary>
    public event EventHandler<FolderInvokedEventArgs>? FolderInvoked;

    /// <summary>画像の一覧（フォルダは含まない）。</summary>
    public IReadOnlyList<ThumbnailItemViewModel> Items => _items;
    private ObservableCollection<ThumbnailItemViewModel> _items = new();

    /// <summary>画面に並べるアイテム。先頭にフォルダ、その後ろに <see cref="_items"/> と同じ順で画像が続く。</summary>
    private readonly ObservableCollection<ThumbnailItemViewModel> _entries = new();

    /// <summary><see cref="_entries"/> の先頭にあるフォルダの数。</summary>
    private int _folderCount;

    /// <summary>フォルダの内容を入れ替えている間かどうか。</summary>
    private bool _isLoadingFolder;

    /// <summary>選択中のアイテム（フォルダを含む）。</summary>
    public ThumbnailItemViewModel? SelectedItem => PART_ListBox.SelectedItem as ThumbnailItemViewModel;

    /// <summary>選択中の画像。フォルダを選択している場合は null。</summary>
    public ThumbnailItemViewModel? SelectedImage
        => PART_ListBox.SelectedItem is ThumbnailItemViewModel { IsFolder: false } item ? item : null;

    /// <summary>リスト内の ScrollViewer を保持。</summary>
    private ScrollViewer? _scrollViewer;

    /// <summary>初期化済みかどうか</summary>
    private bool _initialized;

    /// <summary>ロード処理に使用する CancellationTokenSource。</summary>
    private CancellationTokenSource? _loadCts;

    /// <summary>並列ロード数を制御する Semaphore。</summary>
    private SemaphoreSlim _loadSemaphore;

    /// <summary>スレッド数毎セマフォのキャッシュ。（大した数にはならないのでDisposeしない設計）</summary>
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> _semaphoreCache = new();

    /// <summary>画像生成ファクトリ。</summary>
    public IImageFactory ImageFactory { get; set; } = new RsImageFactory();

    /// <summary>サムネイルの保存と取り出しを行うファクトリ。キャッシュを使わない場合と、まだ一度も読み込んでいない場合は null。</summary>
    public ThumbnailFactory? ThumbnailFactory { get; private set; }

    /// <summary>
    /// フォルダのサムネイルに使う画像を探す階層数。1 はフォルダの直下だけ、2 はその中のフォルダの直下まで探す。
    /// </summary>
    /// <remarks>別スレッドから参照するため、StyledProperty にはしない</remarks>
    public int MaxSearchDepth { get; set; } = 3;

    /// <summary>
    /// ZIP内の圧縮されたファイルを、サムネイル作成のためにメモリへ読み込むサイズの上限（バイト単位）。
    /// </summary>
    public long MaxBufferSize { get; set; } = 256L * 1024 * 1024;

    /// <summary>スクロール停止後タイマー</summary>
    private readonly DispatcherTimer _scrollStopTimer =
        new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SelectedIndexProperty)
            OnSelectedIndexChanged(change.GetNewValue<int>());
        else if (change.Property == FolderProperty)
        {
            if (!_skipLoadingFolder)
                OnFolderChanged(change.GetOldValue<string?>(), change.GetNewValue<string?>());
        }
        else if (change.Property == LoadThreadsProperty)
            UpdateSemaphore();
        else if (change.Property == CacheInfoProperty)
            ResetThumbnailFactory();
        else if (change.Property == ThumbnailWidthProperty || change.Property == ThumbnailHeightProperty)
            ResetThumbnails();
        else if (change.Property == NameLinesProperty || change.Property == FontSizeProperty)
            UpdateItemLayout();
    }

    /// <summary>
    /// 次の読み込みから新しい設定のキャッシュを使うようにします。登録済みのサムネイルは、前の設定のまま書き込みます。
    /// </summary>
    private void ResetThumbnailFactory()
    {
        ThumbnailFactory?.CompleteAsync();
        ThumbnailFactory = null;

        foreach (var item in _entries)
            item.IsCacheChecked = false;
        RestartLoading();
    }

    private ThumbnailFactory? GetThumbnailFactory()
    {
        if (CacheInfo is not { Enabled: true } info || string.IsNullOrEmpty(info.Folder))
            return null;

        return ThumbnailFactory ??= new ThumbnailFactory(info);
    }

    /// <summary>
    /// 選択インデックス変更時
    /// </summary>
    /// <param name="newValue">新しい値</param>
    private void OnSelectedIndexChanged(int newValue)
    {
        if (_isLoadingFolder)
            return;

        var entryIndex = newValue < 0 ? -1 : newValue + _folderCount;
        if (PART_ListBox.SelectedIndex == entryIndex)
            return;

        PART_ListBox.SelectedIndex = entryIndex;

        if ((uint)entryIndex < (uint)_entries.Count)
            PART_ListBox.ScrollIntoView(entryIndex);
    }

    /// <summary>
    /// SelectedIndex範囲制限
    /// </summary>
    /// <param name="index">SelectedIndexに指定された値</param>
    /// <returns>制限後の値</returns>
    private int CoerceSelectedIndex(int index)
    {
        if (_items.Count == 0)
            return -1;

        return Math.Clamp(index, 0, _items.Count - 1);
    }

    /// <summary>
    /// コンストラクタ
    /// </summary>
    public ThumbnailListView()
    {
        InitializeComponent();

        _loadSemaphore = GetCurrentSemaphore();

        PART_ListBox.ItemsSource = _entries;
        PART_ListBox.AddHandler(KeyDownEvent, PART_ListBox_PreviewKeyDown, RoutingStrategies.Tunnel);
        WheelScroll.Attach(PART_ListBox);

        _scrollStopTimer.Tick += OnScrollStopped;

        Loaded += OnLoaded;
    }

    /// <summary>
    /// ViewModel の Folder 変更イベントハンドラ
    /// </summary>
    private void OnFolderChanged(string? oldValue, string? newValue)
    {
        if (oldValue == newValue)
            return;

        Logger.Shared.Debug($"OnFolderChanged oldValue:{oldValue} newValue:{newValue}");
        _ = ReloadFolderAsync();
    }

    /// <summary>
    /// スクロール停止後処理
    /// </summary>
    private async void OnScrollStopped(object? sender, EventArgs e)
    {
        _scrollStopTimer.Stop();
        try
        {
            RestoreAnchor();
            await LoadVisibleItemsAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// フォルダ再読み込み
    /// </summary>
    private async Task ReloadFolderAsync()
    {
        CancelLoading(null);
        _anchorIndex = null;
        ResetScrollToTop();
        LoadFolder();

        if (_entries.Count == 0)
            return;

        await LoadVisibleItemsAsync();
    }

    /// <summary>
    /// 現在のフォルダを読み込み直します。
    /// </summary>
    public void Reload() => _ = ReloadFolderAsync();

    /// <summary>
    /// 指定した名前のファイルを選択し、見える位置までスクロールしてフォーカスを移します。
    /// </summary>
    /// <param name="displayName">ファイル名</param>
    /// <returns>一覧に見つかった場合は true。</returns>
    public bool SelectItem(string displayName)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (!_items[i].DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase))
                continue;

            SelectAndFocus(i + _folderCount);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 指定したパスのフォルダかファイルを選択し、見える位置までスクロールしてフォーカスを移します。
    /// </summary>
    /// <param name="path"><see cref="ThumbnailItemViewModel.FullPath"/> の値</param>
    /// <param name="focus">フォーカスを移すかどうか</param>
    /// <returns>一覧に見つかった場合は true。</returns>
    public bool SelectPath(string path, bool focus = true)
    {
        var index = _entries.ToList().FindIndex(x => path.Equals(x.FullPath, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return false;

        SelectAndFocus(index, focus);
        return true;
    }

    /// <summary>
    /// 先頭のアイテムを選択し、フォーカスを移します。
    /// </summary>
    public void SelectFirstItem()
    {
        if (_entries.Count > 0)
            SelectAndFocus(0);
    }

    /// <param name="index"><see cref="_entries"/> 内の位置</param>
    private void SelectAndFocus(int index, bool focus = true)
    {
        PART_ListBox.SelectedIndex = index;
        PART_ListBox.ScrollIntoView(index);
        PART_ListBox.UpdateLayout();
        if (focus)
            PART_ListBox.ContainerFromIndex(index)?.Focus();
    }

    /// <summary>
    /// スクロールを最上部に移動
    /// </summary>
    private void ResetScrollToTop()
    {
        if (_scrollViewer == null)
            return;

        _scrollViewer.Offset = default;
    }

    /// <summary>
    /// ロード時イベント
    /// </summary>
    /// <param name="sender">送信元</param>
    /// <param name="e">イベント引数</param>
    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;

        // ListBox のテンプレート内の ScrollViewer を取得
        _scrollViewer = PART_ListBox.FindDescendantOfType<ScrollViewer>();

        Logger.Shared.Debug($"ScrollViewer found: {_scrollViewer != null}");
        if (_scrollViewer != null)
        {
            Logger.Shared.Debug(
                $"Initial: Offset={_scrollViewer.Offset.Y}, Viewport={_scrollViewer.Viewport.Height}, Extent={_scrollViewer.Extent.Height}");
            // スクロールイベントの登録
            _scrollViewer.ScrollChanged += ScrollViewer_ScrollChanged;
        }

        Logger.Shared.Debug("Initial LoadVisible_itemsAsync called");
        await LoadVisibleItemsAsync();
    }

    #region IDisposable

    /// <summary>Dispose 済みかどうか。</summary>
    private bool _disposed;

    /// <inheritdoc/>
    public void Dispose()
    {
        var disposed = Interlocked.Exchange(ref _disposed, true);
        if (disposed)
            return;

        Loaded -= OnLoaded;

        _scrollStopTimer.Stop();
        _scrollStopTimer.Tick -= OnScrollStopped;

        if (_scrollViewer != null)
            _scrollViewer.ScrollChanged -= ScrollViewer_ScrollChanged;

        CancelLoading(null);
        ThumbnailFactory?.CompleteAsync();
    }

    #endregion

    /// <summary>
    /// ScrollViewer スクロールイベント
    /// </summary>
    private void ScrollViewer_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        // 小さな変化は無視
        if (Math.Abs(e.OffsetDelta.Y) < 0.1 &&
            Math.Abs(e.OffsetDelta.X) < 0.1 &&
            Math.Abs(e.ViewportDelta.Y) < 0.1 &&
            Math.Abs(e.ViewportDelta.X) < 0.1)
            return;

        // 現在のロードをキャンセル
        CancelLoading(null);

        // スクロール停止待ち
        _scrollStopTimer.Stop();
        _scrollStopTimer.Start();
    }

    /// <summary>
    /// 現在 ScrollViewer で可視となっているアイテムのインデックス範囲を計算します。
    /// </summary>
    /// <returns>
    /// <tuple>
    ///   <member name="startIndex">開始インデックス</member>
    ///   <member name="endIndex">終了インデックス</member>
    /// </tuple>
    /// </returns>
    public (int startIndex, int endIndex) GetVisibleIndices()
    {
        if (_entries.Count == 0)
            return (0, -1);

        if (_scrollViewer == null)
        {
            // ScrollViewer が未取得の場合はダミー範囲を返す
            var visibleCount = Math.Min(10, _entries.Count);
            return (0, visibleCount - 1);
        }

        // ScrollViewer のビューポート矩形
        var listBox = PART_ListBox;
        var viewportRect = new Rect(_scrollViewer.Viewport);

        int? first = null;
        int? last = null;

        // 各アイテムの矩形を ScrollViewer 座標系に変換し、ビューポートと交差するか確認
        for (int i = 0; i < _entries.Count; i++)
        {
            if (listBox.ContainerFromIndex(i) is not { } container)
                continue;

            // ScrollViewer への変換を取得
            if (container.TransformToVisual(_scrollViewer) is not { } transform)
                continue;

            var itemRect = new Rect(container.Bounds.Size).TransformToAABB(transform);
            if (!itemRect.Intersects(viewportRect))
                continue;

            // 最初の可視アイテムと最後の可視アイテムを記録
            first ??= i;
            last = i;
        }

        if (first == null || last == null)
        {
            // 可視アイテムが未取得の場合はダミー範囲を返す
            var visibleCount = Math.Min(10, _entries.Count);
            return (0, visibleCount - 1);
        }

        // 可視範囲の前後にリザーブ領域を追加
        var reserve = 10;
        var start = Math.Max(0, first.Value - reserve);
        var end = Math.Min(_entries.Count - 1, last.Value + reserve);

        Logger.Shared.Debug($"Measured visible indices: first={first.Value}, last={last.Value}, start={start}, end={end}");
        return (start, end);
    }

    /// <summary>
    /// 可視範囲内のアイテムをロードします。
    /// ViewModel 経由で、指定インデックス範囲のデータを取得します。
    /// </summary>
    /// <param name="token">キャンセル用の <see cref="CancellationToken"/>.</param>
    public async Task LoadVisibleItemsAsync(CancellationToken token = default)
    {
        if (_entries.Count == 0)
            return;

        // 可視インデックス範囲を計算
        var (startIndex, endIndex) = GetVisibleIndices();
        Logger.Shared.Debug($"LoadVisible_itemsAsync: startIndex={startIndex}, endIndex={endIndex}, total={_entries.Count}");

        // 指定範囲のロードを要求
        await LoadVisibleRangeAsync(startIndex, endIndex, token);
    }

    /// <summary>
    /// 指定フォルダ内のサブフォルダと画像ファイルを検出し、<see cref="_entries"/> と <see cref="_items"/> に登録します。
    /// 既存のロード処理はキャンセルされ、アイテムコレクションはクリアされます。
    /// </summary>
    private void LoadFolder()
    {
        // 既存のロード処理をキャンセル
        CancelLoading(null);

        IsSearchResult = false;
        _isLoadingFolder = true;
        try
        {
            LoadEntries();

            // 画像の選択は先頭に戻す
            SetCurrentValue(SelectedIndexProperty, _items.Count > 0 ? 0 : -1);
        }
        finally
        {
            _isLoadingFolder = false;
        }

        if (_entries.Count > 0)
            PART_ListBox.SelectedIndex = 0;

        // レイアウト生成を強制する
        PART_ListBox.UpdateLayout();
    }

    private static ThumbnailItemKind GetFolderKind(string folder) => FileSourceFactory.Create(folder).Kind switch
    {
        FileSourceKind.ZipArchive => ThumbnailItemKind.Zip,
        FileSourceKind.Document => ThumbnailItemKind.Pdf,
        _ => ThumbnailItemKind.Folder
    };

    /// <summary>
    /// 複数ページの TIFF かどうかを調べます。調べた結果は <see cref="ThumbnailItemViewModel.Kind"/> に反映します。
    /// </summary>
    /// <remarks>一覧を作るときにすべてのファイルを調べると表示が遅くなるため、必要になったときに調べます</remarks>
    /// <param name="maxBufferSize"><see cref="FileEntryExtensions.OpenSeekableAsync"/> と同じ</param>
    private static async Task<bool> CheckMultiPageAsync(ThumbnailItemViewModel item, long? maxBufferSize = null)
    {
        // 機器の中の TIFF は、フォルダとして開けないため、最初のページだけを表示する
        if (item.Kind != ThumbnailItemKind.File || item.FileEntry is not { } file || file is PortableFileEntry || !TiffFile.IsTiff(file.DisplayName))
            return item.Kind == ThumbnailItemKind.MultiPageImage;

        if (!await Task.Run(() => TiffFile.HasMultiplePages(file, maxBufferSize)).ConfigureAwait(false))
            return false;

        await SafeDispatcher.InvokeAsync(() => item.Kind = ThumbnailItemKind.MultiPageImage);
        return true;
    }

    private static readonly RsImageFactory _stillImageFactory = new();

    #region 並べ替え、絞り込み、検索の結果

    /// <summary>絞り込む前の、すべてのフォルダとファイル。</summary>
    private readonly List<ThumbnailItemViewModel> _allFolders = [], _allFiles = [];

    /// <summary>並び順。変えた後に <see cref="Rearrange"/> を呼び出す。フォルダは、常に名前の順に並べる。</summary>
    public ThumbnailSortKey SortKey { get; set; }

    /// <summary>降順に並べるかどうか。</summary>
    public bool SortDescending { get; set; }

    /// <summary>名前の絞り込み。変えた後に <see cref="Rearrange"/> を呼び出す。</summary>
    public NameFilter Filter { get; set; } = new("");

    /// <summary>フォルダの内容ではなく、検索の結果を表示しているかどうか。フォルダを読み込み直すと、元の表示に戻る。</summary>
    public bool IsSearchResult { get; private set; }

    /// <summary>検索の結果を表示するために、内容を読み込まずに <see cref="Folder"/> だけを変えている間は true。</summary>
    private bool _skipLoadingFolder;

    /// <summary>表示しているフォルダとファイルの数。</summary>
    public int VisibleCount => _entries.Count;

    /// <summary>絞り込む前の、フォルダとファイルの数。</summary>
    public int TotalCount => _allFolders.Count + _allFiles.Count;

    /// <summary>
    /// 読み込み済みのサムネイルと選択を保ったまま、今の並び順と絞り込みで並べ直します。
    /// </summary>
    public void Rearrange()
    {
        var selected = SelectedItem;
        ReplaceEntries(() => { }, selected);
    }

    /// <summary>
    /// フォルダの内容の代わりに、検索の結果を表示します。
    /// </summary>
    /// <param name="folder">検索したフォルダ。<see cref="Folder"/> もこのフォルダになりますが、内容は読み込みません。</param>
    /// <param name="folders">見つけたフォルダ</param>
    /// <param name="files">見つけたファイル</param>
    public void ShowSearchResult(string folder, IEnumerable<string> folders, IEnumerable<IFileEntry> files)
    {
        _contentVersion++;
        IsSearchResult = true;
        _skipLoadingFolder = true;
        try
        {
            Folder = folder;
        }
        finally
        {
            _skipLoadingFolder = false;
        }

        ReplaceEntries(() =>
        {
            _allFolders.Clear();
            _allFolders.AddRange(folders
                .Select(x => new ThumbnailItemViewModel { FolderPath = x, Kind = GetFolderKind(x), Location = Path.GetDirectoryName(x) })
                .OrderBy(x => x.DisplayName, NaturalStringComparer.Shared));
            _allFiles.Clear();
            _allFiles.AddRange(files
                .Select(x => new ThumbnailItemViewModel { FileEntry = x, Location = Path.GetDirectoryName(x.LogicalPath) }));
        }, null);
    }

    private void ReplaceEntries(Action update, ThumbnailItemViewModel? selected)
    {
        CancelLoading(null);
        _anchorIndex = null;
        _isLoadingFolder = true;
        try
        {
            update();
            ArrangeEntries();
            var index = selected == null ? -1 : _items.IndexOf(selected);
            SetCurrentValue(SelectedIndexProperty, _items.Count == 0 ? -1 : Math.Max(0, index));
        }
        finally
        {
            _isLoadingFolder = false;
        }

        if (_entries.Count > 0)
        {
            var index = Math.Max(0, selected == null ? 0 : _entries.IndexOf(selected));
            PART_ListBox.SelectedIndex = index;
            PART_ListBox.ScrollIntoView(index);
        }
        PART_ListBox.UpdateLayout();
        RestartLoading();
    }

    /// <summary>一覧に表示できるファイルかどうか。</summary>
    public bool CanShow(IFileEntry file)
        // サムネイル生成可能なファイルのみ。機器の中の動画は、全体を読み込む必要があるため対象にしない
        => ImageFactory.CanCreate(file) && (file is not PortableFileEntry || _stillImageFactory.CanCreate(file));

    private bool CanShowPortable(string fileName)
        => ImageFactory.CanCreate(fileName, out _) && _stillImageFactory.CanCreate(fileName, out _);

    /// <summary>
    /// 機器の中のフォルダのサムネイルを作るときに、調べる項目の数の上限。
    /// 初めて調べるときは1件に 10～20 ミリ秒かかり、その間は写真の読み込みが待たされる。
    /// </summary>
    private const int MaxPortableSearchCount = 50;

    /// <summary>
    /// 今の並び順と絞り込みで、<see cref="_entries"/> と <see cref="_items"/> を作り直します。
    /// </summary>
    private void ArrangeEntries()
    {
        _items.Clear();
        _entries.Clear();

        foreach (var folder in GetArrangedFolders())
            _entries.Add(folder);
        _folderCount = _entries.Count;

        foreach (var file in GetArrangedFiles())
        {
            _items.Add(file);
            _entries.Add(file);
        }
    }

    private IEnumerable<ThumbnailItemViewModel> GetArrangedFolders() => _allFolders.Where(x => Filter.IsMatch(x.DisplayName));

    private IEnumerable<ThumbnailItemViewModel> GetArrangedFiles()
        => ThumbnailSort.Sort(_allFiles.Where(x => Filter.IsMatch(x.DisplayName)), SortKey, SortDescending);

    #endregion

    private void LoadEntries()
    {
        _contentVersion++;
        _allFolders.Clear();
        _allFiles.Clear();

        var (folders, files) = ReadFolder(Folder);
        _allFolders.AddRange(folders.Select(CreateFolderItem));
        _allFiles.AddRange(files.Select(x => new ThumbnailItemViewModel { FileEntry = x }));

        ArrangeEntries();
    }

    private static ThumbnailItemViewModel CreateFolderItem(string folder) => new() { FolderPath = folder, Kind = GetFolderKind(folder) };

    /// <summary>フォルダの中の、一覧に表示できるフォルダとファイルを調べます。フォルダは名前の順に並べます。</summary>
    private (string[] Folders, IFileEntry[] Files) ReadFolder(string? folder)
    {
        var enumerator = FileEnumeratorFactory.Create(folder);
        return (
            [.. enumerator.EnumerateFolders().OrderBy(x => Path.GetFileName(x), NaturalStringComparer.Shared)],
            [.. enumerator.Enumerate().Where(CanShow)]);
    }

    /// <summary>
    /// フォルダのサムネイルに使う画像を取得します。
    /// 直下にない場合は、浅い階層から順に <see cref="MaxSearchDepth"/> 階層まで探します。
    /// </summary>
    /// <param name="skipOnlineOnly">オンラインにだけあるファイルを除くかどうか</param>
    private IFileEntry? FindFirstImage(string folder, CancellationToken token, bool skipOnlineOnly = false)
    {
        // 機器の中では時間がかかるため、直下だけを調べ、名前の順ではなく、最初に見つかった画像を使う
        if (PortableDevices.IsPortablePath(folder))
            return PortableDevices.FindFile(folder, CanShowPortable, MaxPortableSearchCount, token);

        var maxDepth = Math.Max(1, MaxSearchDepth);
        List<string> folders = [folder];

        for (int depth = 1; folders.Count > 0; depth++)
        {
            foreach (var path in folders)
            {
                token.ThrowIfCancellationRequested();

                if (skipOnlineOnly && OnlineOnlyFile.Check(path))
                    continue;

                if (TryRead(path, FindImageDirectlyUnder) is { } image)
                    return image;
            }

            if (depth >= maxDepth)
                break;

            var children = new List<string>();
            foreach (var path in folders)
            {
                token.ThrowIfCancellationRequested();

                if (skipOnlineOnly && OnlineOnlyFile.Check(path))
                    continue;

                if (TryRead(path, x => x.EnumerateFolders().ToArray()) is { } found)
                    children.AddRange(found.OrderBy(x => Path.GetFileName(x), NaturalStringComparer.Shared));
            }
            folders = children;
        }

        return null;
    }

    private IFileEntry? FindImageDirectlyUnder(IFileEnumerator enumerator)
    {
        // サムネイルがキャッシュにある場合もあるため、PDF はまだ開かない
        if (enumerator is DocumentFileEnumerator document)
        {
            // ZIP 内のものは、メモリに読み込む上限に従う
            return document.Source is ZipFileEntry && document.Source.Length > MaxBufferSize
                ? null
                : document.GetFirstPage();
        }


        return enumerator.Enumerate()
            .Where(ImageFactory.CanCreate)
            .MinBy(x => x.DisplayName, NaturalStringComparer.Shared);
    }

    /// <summary>
    /// フォルダを読み取ります。アクセスできないフォルダや壊れたZIPの場合は、ほかのフォルダを探せるよう null を返します。
    /// </summary>
    private static T? TryRead<T>(string folder, Func<IFileEnumerator, T?> read) where T : class
    {
        try
        {
            return read(FileEnumeratorFactory.Create(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.Shared.Debug($"{folder}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 指定インデックス範囲（可視範囲）内のサムネイルをロードします。
    /// 既存のロード処理はキャンセルされます。
    /// </summary>
    /// <param name="startIndex">開始インデックス（0 以上）。</param>
    /// <param name="endIndex">終了インデックス（startIndex 以上）。</param>
    /// <param name="token">キャンセル用の <see cref="CancellationToken"/>.</param>
    public async Task LoadVisibleRangeAsync(int startIndex, int endIndex, CancellationToken token = default)
    {
        // Dispose 済みまたはアイテムが存在しない場合は終了
        if (_disposed || _entries.Count == 0)
            return;

        // インデックス範囲が不正の場合は終了
        if (startIndex < 0 || endIndex < startIndex)
            return;

        // インデックスを範囲内に制限
        startIndex = Math.Max(0, startIndex);
        endIndex = Math.Min(_entries.Count - 1, endIndex);

        // 既存のロードをキャンセルし、新しく開始
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        CancelLoading(linkedCts);

        var linkedToken = linkedCts.Token;

        // サムネイル未生成のアイテムをターゲットとして抽出
        var targets = _entries
            .Skip(startIndex)
            .Take(endIndex - startIndex + 1)
            .Where(x => (x.Thumbnail == null && !x.HasNoThumbnail) || x.IsOutdated)
            .ToArray();

        // サムネイルサイズを構成
        var size = new Size(ThumbnailWidth, ThumbnailHeight);

        var cache = GetThumbnailFactory();

        // 各アイテムに対してサムネイルロードタスクを生成し、並列実行
        // 機器の中は1つずつしか読めないため、写真を先に読み込み、フォルダは後で1つずつ調べる
        var portableFolders = PortableDevices.IsPortablePath(Folder) ? targets.Where(x => x.FolderPath != null).ToArray() : [];
        var tasks = targets.Except(portableFolders).Select(item => LoadThumbnailAsync(item, size, cache, linkedToken));
        var fillTargets = cache != null ? GetFillTargets(startIndex, endIndex) : [];
        var ssdOnlyFolder = CacheInfo?.FillMode == ThumbnailFillMode.SsdOnly ? Folder : null;
        var fillThreads = Math.Max(1, LoadThreads / 4);
        await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (var item in portableFolders)
            await LoadThumbnailAsync(item, size, cache, linkedToken).ConfigureAwait(false);

        if (cache != null)
            StartFilling(fillTargets, ssdOnlyFolder, size, cache, fillThreads, linkedToken);
    }

    /// <summary>
    /// 指定アイテムのサムネイルを生成します。
    /// Semaphore で並列数を制御し、キャンセルされていないかを確認します。
    /// </summary>
    /// <param name="item">サムネイルを生成するアイテム。</param>
    /// <param name="size">サムネイルサイズ。</param>
    /// <param name="cache">キャッシュ。使わない場合は null。</param>
    /// <param name="token">キャンセル用の <see cref="CancellationToken"/>.</param>
    private async Task LoadThumbnailAsync(
        ThumbnailItemViewModel item,
        Size size,
        ThumbnailFactory? cache,
        CancellationToken token)
    {
        // Dispose や、別の読み込みの開始でも、キャンセルされる
        if (token.IsCancellationRequested)
            return;

        try
        {
            // Semaphore で並列数を制御
            var semaphore = _loadSemaphore;
            await semaphore.WaitAsync(token).ConfigureAwait(false);
            try
            {
                // セマフォ取得後にも再度チェック
                if (token.IsCancellationRequested)
                    return;

                await CheckMultiPageAsync(item, MaxBufferSize).ConfigureAwait(false);

                var entry = item.FolderPath is { } folder
                    ? await Task.Run(() => FindFirstImage(folder, token), token).ConfigureAwait(false)
                    : item.FileEntry;

                if (entry == null)
                {
                    item.HasNoThumbnail = true;
                    await SetThumbnailAsync(item, null, token).ConfigureAwait(false);
                    return;
                }

                // 更新日時などを確認し、キャッシュがあれば使う
                var key = cache != null
                    ? await Task.Run(() => ThumbnailKey.Create(entry, size), token).ConfigureAwait(false)
                    : null;
                var cached = key != null
                    ? await cache!.GetAsync(key, token).ConfigureAwait(false)
                    : default;
                var thumbnail = cached.Bitmap;
                if (thumbnail == null)
                {
                    var startTime = Stopwatch.GetTimestamp();
                    thumbnail = await CreateThumbnailAsync(entry, size, token).ConfigureAwait(false);
                    if (thumbnail != null && key != null)
                        cache!.Add(key, thumbnail, Stopwatch.GetElapsedTime(startTime), cached.IsSkipped);
                }

                // 再度キャンセルを確認
                if (token.IsCancellationRequested)
                    return;

                // 開けない PDF などは、表示するたびに読み込み直さない
                if (thumbnail == null && entry is IRenderableFileEntry)
                    item.HasNoThumbnail = true;

                await SetThumbnailAsync(item, thumbnail, token).ConfigureAwait(false);
            }
            finally
            {
                // セマフォを解放
                semaphore.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は何もしない
        }
        catch (ObjectDisposedException)
        {
            // Dispose 済み時は何もしない
        }
        catch (Exception ex)
        {
            // アクセスできないフォルダや壊れたZIPなど。ほかのアイテムの読み込みは続ける
            Logger.Shared.Error(ex.ToString());
            item.HasNoThumbnail = true;
            await SetThumbnailAsync(item, null, token).ConfigureAwait(false);
        }
    }

    /// <summary>作成したサムネイルを表示します。古いサムネイルがある場合は、入れ替えます。</summary>
    /// <param name="thumbnail">作成できなかった場合は null</param>
    private static Task SetThumbnailAsync(ThumbnailItemViewModel item, Bitmap? thumbnail, CancellationToken token)
        => SafeDispatcher.InvokeAsync(() =>
        {
            if (token.IsCancellationRequested || (item.Thumbnail != null && !item.IsOutdated))
                return;

            item.Thumbnail = thumbnail;
            item.IsOutdated = false;
        });

    /// <summary>
    /// ファイルを読み込んでサムネイルを生成します。
    /// </summary>
    private async Task<Bitmap?> CreateThumbnailAsync(IFileEntry entry, Size size, CancellationToken token)
    {
        if (entry is IRenderableFileEntry renderable)
            return await renderable.RenderAsync(size, token).ConfigureAwait(false);

        using var stream = await entry.OpenSeekableAsync(MaxBufferSize, token).ConfigureAwait(false);
        return await ImageFactory.CreateThumbnailAsync(entry.DisplayName, stream, size, token).ConfigureAwait(false);
    }

    /// <summary>
    /// 現在のロード処理をキャンセルし、新しいものに入れ替えます。
    /// </summary>
    /// <param name="newCts">新しいCancellationTokenSource</param>
    private void CancelLoading(CancellationTokenSource? newCts)
    {
        var oldCts = Interlocked.Exchange(ref _loadCts, newCts);
        if (oldCts == null)
            return;

        try
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Semaphore のスレッド数を更新します。
    /// </summary>
    private void UpdateSemaphore()
    {
        CancelLoading(null);
        _loadSemaphore = GetCurrentSemaphore();

        // 中断した読み込みを、新しいスレッド数で再開する
        RestartLoading();
    }

    /// <summary>
    /// 現在のスレッド数に対応するセマフォを取得する。
    /// </summary>
    /// <returns>セマフォオブジェクト</returns>
    private SemaphoreSlim GetCurrentSemaphore()
    {
        var threads = Math.Clamp(
            LoadThreads,
            1,
            Environment.ProcessorCount);

        return _semaphoreCache.GetOrAdd(
            threads,
            static count => new SemaphoreSlim(count, count));
    }

    private ThumbnailItemEventArgs CreateThumbnailItemEventArgs(ThumbnailItemViewModel item)
    {
        int count = _items.Count;
        var index = _items.IndexOf(item);
        return new ThumbnailItemEventArgs(count, index, item);
    }

    private void PART_ListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var item = PART_ListBox.SelectedItem as ThumbnailItemViewModel;
        if (item is { IsFolder: true })
            return;

        var index = item == null ? -1 : PART_ListBox.SelectedIndex - _folderCount;
        if (SelectedIndex != index)
            SetCurrentValue(SelectedIndexProperty, index);

        if (item == null)
            return;

        SelectedItemChanged?.Invoke(this, CreateThumbnailItemEventArgs(item));
    }

    /// <summary>
    /// Enter でフォルダを開く。PageUp / PageDown で選択を1画面分移動する。（Avalonia の ListBox はスクロールのみで選択が移動しないため）
    /// </summary>
    private void PART_ListBox_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Enter &&
            PART_ListBox.SelectedItem is ThumbnailItemViewModel { FolderPath: { } folder })
        {
            e.Handled = true;
            InvokeFolder(folder);
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Enter &&
            PART_ListBox.SelectedItem is ThumbnailItemViewModel { Kind: ThumbnailItemKind.MultiPageImage, FileEntry: { } file })
        {
            e.Handled = true;
            InvokeFolder(PagedDocument.GetFolderPath(file));
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.PageUp or Key.PageDown))
            return;

        if (PART_ListBox.ItemsPanelRoot is not INavigableContainer panel || PART_ListBox.SelectedIndex < 0)
            return;

        // 選択中のアイテムが表示範囲外でも移動の起点にできるよう、先に表示させる
        PART_ListBox.ScrollIntoView(PART_ListBox.SelectedIndex);
        var from = PART_ListBox.ContainerFromIndex(PART_ListBox.SelectedIndex);
        var direction = e.Key == Key.PageUp ? NavigationDirection.PageUp : NavigationDirection.PageDown;

        if (panel.GetControl(direction, from, false) is Control target)
        {
            PART_ListBox.SelectedIndex = PART_ListBox.IndexFromContainer(target);
            target.Focus(NavigationMethod.Directional);
        }

        e.Handled = true;
    }

    /// <summary>
    /// 入力イベントの処理中に一覧を入れ替えないよう、処理後にフォルダを開く。
    /// </summary>
    private void InvokeFolder(string folder)
        => Dispatcher.UIThread.Post(() => FolderInvoked?.Invoke(this, new FolderInvokedEventArgs(folder)));

    /// <summary>
    /// 名前が表示しきれていない場合と、検索の結果の場合だけ、ツールチップを表示する。
    /// </summary>
    private void Item_ToolTipOpening(object? sender, CancelRoutedEventArgs e)
    {
        if (sender is StyledElement { DataContext: ThumbnailItemViewModel { Location: not null } })
            return;

        var text = (sender as Visual)?.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
        e.Cancel = text == null || !IsTextClipped(text);
    }

    private static bool IsTextClipped(TextBlock text)
    {
        using var layout = new TextLayout(
            text.Text,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            foreground: null,
            textWrapping: text.TextWrapping,
            maxWidth: text.Bounds.Width,
            lineHeight: text.LineHeight);

        // 端数の処理によるわずかなはみ出しは無視する
        return layout.Height > text.Bounds.Height + 1;
    }

    /// <summary>
    /// ダブルクリックでフォルダまたは画像を開く。複数ページの TIFF は、フォルダとして開く。
    /// </summary>
    private async void PART_ListBox_DoubleTapped(object? sender, TappedEventArgs e)
    {
        // 余白やスクロールバー上のダブルクリックは無視する
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) == null)
            return;

        var item = PART_ListBox.SelectedItem as ThumbnailItemViewModel;
        if (item == null)
            return;

        if (item.FolderPath is { } folder)
        {
            InvokeFolder(folder);
            return;
        }

        if (await CheckMultiPageAsync(item))
        {
            InvokeFolder(PagedDocument.GetFolderPath(item.FileEntry!));
            return;
        }

        // 調べている間に、別のフォルダに移動した場合
        if (_disposed || !_items.Contains(item))
            return;

        ItemDoubleClick?.Invoke(this, CreateThumbnailItemEventArgs(item));
    }
}

/// <summary>
/// フォルダを開くイベントの引数クラス。
/// </summary>
public class FolderInvokedEventArgs(string folderPath) : EventArgs
{
    /// <summary>開くフォルダ（ZIP、PDF、複数ページのTIFFも可）のフルパス。</summary>
    public string FolderPath { get; } = folderPath;
}

/// <summary>
/// サムネイル選択変更イベントの引数クラス。
/// </summary>
public class ThumbnailItemEventArgs
{
    public int TotalCount { get; }
    public int Index { get; }
    public ThumbnailItemViewModel Item { get; }

    public ThumbnailItemEventArgs(
        int totalCount,
        int index,
        ThumbnailItemViewModel item)
    {
        TotalCount = totalCount;
        Index = index;
        Item = item;
    }
}
