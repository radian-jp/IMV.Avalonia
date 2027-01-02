using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IMV.Common;
using IMV.Config;
using IMV.IO;
using IMV.State;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Windows.Interop;

namespace IMV.Views;

/// <summary>
/// メインウィンドウ
/// </summary>
public partial class MainWindow : Window, IFolderView
{
    private const string ManualUrl = "https://radian-jp.github.io/IMV.Avalonia/";

    private readonly FolderNavigator _navigator;
    private ImageWindow? _imageWindow;

    /// <summary>プログラムからツリーの選択を変えている間は true</summary>
    private bool _selectingInTree;

    private ColumnDefinition FolderTreeColumn => rootGrid.ColumnDefinitions[0];

    /// <summary>デザイナー用</summary>
    public MainWindow() : this(null)
    {
    }

    /// <summary>
    /// コンストラクタ
    /// </summary>
    /// <param name="startupPath">起動時に渡された、開くファイルかフォルダ。ない場合は、前回終了時のフォルダを開く</param>
    public MainWindow(string? startupPath)
    {
        InitializeComponent();

        thumbnailList.ImageFactory = IMVImageFactory.Shared;
        thumbnailList.ContextMenu = new ImageContextMenu(thumbnailList, () => thumbnailList.SelectedItem)
        {
            OpenLocation = item => _navigator!.OpenPathAsync(item.FileEntry?.LogicalPath.Replace('/', '\\') ?? item.Location!)
        };

        // 一覧と画像ウィンドウで、選択中の画像を共有する
        DataContext = ImageViewState.Shared;

        _navigator = new FolderNavigator(this);
        historyList.ItemsSource = _navigator.History.Recent;
        historyList.AddHandler(KeyDownEvent, OnHistoryKeyDown, RoutingStrategies.Tunnel);
        historyList.Tapped += OnHistoryTapped;
        addressBox.KeyDown += OnAddressKeyDown;
        // TextChanged は遅れて発生し、直後に表示したメッセージまで消してしまうため使わない
        addressBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                ShowAddressError(null);
        };
        addressBox.AddHandler(PointerPressedEvent, OnAddressPointerPressed, RoutingStrategies.Tunnel);

        DisplayColor.Track(this);

        // 設定の読み込み
        var isFirstRun = !IMVConfig.Shared.Exists;
        var config = IMVConfig.Shared.Load();

        ApplyConfig(config);
        _navigator.History.LoadRecent(config.AddressHistory ?? []);
        UpdateNavigationButtons();

        // ウィンドウ状態を復元
        config.MainWindowInfo.Restore(this);
        InitializeSearch(config);

        if (startupPath != null)
            Opened += async (_, _) => await _navigator.OpenExternalAsync(startupPath, config.LastFolder ?? "");
        else if (!string.IsNullOrEmpty(config.LastFolder))
            Opened += async (_, _) => await _navigator.RestoreAsync(config.LastFolder);
        if (isFirstRun || config.CheckUpdateOnStartup)
            Opened += async (_, _) => await CheckUpdateAsync(isFirstRun);

        FolderTreeColumn.Width = new GridLength(config.TreeColumnWidth);
    }

    /// <summary>
    /// 設定画面で変更できる設定を、このウィンドウに反映する。
    /// </summary>
    private void ApplyConfig(IMVConfig config)
    {
        App.ApplyFont(config);
        thumbnailList.ThumbnailWidth = thumbnailList.ThumbnailHeight =
            Math.Clamp(config.ThumbnailSize, IMVConfig.MinThumbnailSize, IMVConfig.MaxThumbnailSize);
        thumbnailList.NameLines = Math.Clamp(config.ThumbnailNameLines, 0, IMVConfig.MaxThumbnailNameLines);
        _navigator.History.MaxCount = config.MaxHistory;
        thumbnailList.LoadThreads = config.ThumbnailLoadThreads > 0
            ? config.ThumbnailLoadThreads
            : ThumbnailListView.DefaultLoadThreads;
        thumbnailList.MaxSearchDepth = config.MaxThumbnailSearchDepth;
        thumbnailList.MaxBufferSize = config.MaxThumbnailBufferMB * 1024L * 1024;
        RsImageFactory.MaxImageBytes =
            Math.Clamp(config.MaxImageMB, IMVConfig.MinMaxImageMB, IMVConfig.MaxMaxImageMB) * 1024L * 1024;
        PagedDocument.ViewDpi = IMVConfig.PdfDpiChoices.Contains(config.PdfDpi) ? config.PdfDpi : IMVConfig.PdfDpiChoices[0];
        DisplayColor.Enabled = config.MatchDisplayColor;
        thumbnailList.CacheInfo = config.GetResolvedThumbnailCacheInfo();
        if (!config.CheckUpdateOnStartup)
            updateButton.IsVisible = false;
    }

    /// <summary>
    /// ウィンドウクローズ時
    /// </summary>
    /// <param name="e">イベント引数</param>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_closing)
        {
            _closing = true;
            StopSearch();
            SaveAndRelease();

            // Windows の終了時は、待つとシャットダウンを妨げるため破棄する
            if (e.CloseReason == WindowCloseReason.OSShutdown)
                thumbnailList.ThumbnailFactory?.Discard();
            else if (thumbnailList.ThumbnailFactory is { PendingCount: > 0 } factory)
                _ = WaitThumbnailsAndCloseAsync(factory);
        }

        // 登録や削除を待っている間は閉じない。待ち終わると、もう一度閉じる
        if (_waitingToClose && e.CloseReason != WindowCloseReason.OSShutdown)
            e.Cancel = true;
        else
            // テンポラリファイルとフォルダ削除
            TempFileManager.Shared.Cleanup();

        base.OnClosing(e);
    }

    private bool _closing;
    private bool _waitingToClose;

    /// <summary>
    /// サムネイルの登録が終わるのを待ってから、ウィンドウを閉じる。
    /// </summary>
    private async Task WaitThumbnailsAndCloseAsync(ThumbnailFactory factory)
    {
        _waitingToClose = true;
        IsEnabled = false;
        try
        {
            // 閉じる処理の途中で Close を呼び出さないようにする
            await Task.Yield();

            // 件数が少なければすぐに終わるため、少し待ってからダイアログを表示する
            var task = factory.CompleteAsync();
            if (await Task.WhenAny(task, Task.Delay(300)) != task)
                await ThumbnailCacheProgressWindow.ShowAsync(this, factory);
        }
        finally
        {
            _waitingToClose = false;
            Close();
        }
    }

    /// <summary>
    /// サムネイルのキャッシュ、設定ファイル、エラーの記録、関連付けの登録を削除し、設定を保存せずにウィンドウを閉じる。
    /// </summary>
    private async Task DeleteAllAndCloseAsync()
    {
        // 終了時の保存を行わないようにし、削除が終わるまでは閉じられないようにする
        _closing = true;
        _waitingToClose = true;
        StopSearch();
        IsEnabled = false;
        try
        {
            // 画像ウィンドウは閉じるときに設定を保存するため、削除する前に閉じる
            _imageWindow?.Close();
            _navigator.Cancel();
            folderTree.Dispose();
            thumbnailList.Dispose();
            if (thumbnailList.ThumbnailFactory is { } factory)
            {
                factory.Discard();
                await factory.CompleteAsync();
            }

            // 保存先を変更した場合に備えて、既定の保存先も削除する
            var folders = new[] { thumbnailList.CacheInfo?.Folder, IMVConfig.DefaultThumbnailCacheFolder }
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();
            foreach (var folder in folders)
                await DeleteAsync(() => ThumbnailFactory.DeleteFilesAsync(folder), errors);
            await DeleteAsync(() => { IMVConfig.Shared.DeleteFile(); return Task.CompletedTask; }, errors);
            await DeleteAsync(() => { Logger.Shared.DeleteFiles(); return Task.CompletedTask; }, errors);
            await DeleteAsync(() => { FileAssociations.Shared.Apply([]); return Task.CompletedTask; }, errors);

            if (errors.Count > 0)
                await MessageBoxWindow.ShowError(
                    this, $"削除できないものがありました。\n\n{string.Join("\n", errors)}", "全削除して終了");
        }
        finally
        {
            _waitingToClose = false;
            Close();
        }

        static async Task DeleteAsync(Func<Task> delete, List<string> errors)
        {
            try
            {
                await Task.Run(delete);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(ex.Message);
            }
        }
    }

    /// <summary>
    /// 設定を保存し、読み込みなどの処理を終了する。
    /// </summary>
    private void SaveAndRelease()
    {
        _imageWindow?.Close();

        // 現在の状態を Config オブジェクトに格納
        var config = IMVConfig.Shared.Load();
        config.MainWindowInfo = WindowInfo.FromWindow(this);
        config.TreeColumnWidth = FolderTreeColumn.ActualWidth;
        config.LastFolder = _navigator.FolderToRestore;
        config.ThumbnailSortKey = thumbnailList.SortKey;
        config.ThumbnailSortDescending = thumbnailList.SortDescending;
        config.AddressHistory = [.. _navigator.History.Recent];
        IMVConfig.Shared.Save(config);

        // ユーザーコントロール開放
        folderTree.Dispose();
        thumbnailList.Dispose();
    }

    private async void OnThumbnailDoubleClick(object? sender, ThumbnailItemEventArgs e)
        => await OpenImageWindowAsync(e.Index);

    /// <summary>
    /// 画像ウィンドウを前に出し、一覧の画像を表示する。
    /// </summary>
    private async Task OpenImageWindowAsync(int index)
    {
        if (_imageWindow == null)
        {
            _imageWindow = new ImageWindow();
            _imageWindow.Closed += (_, _) => _imageWindow = null;
            _imageWindow.FilesMissing += OnFilesMissing;
        }

        var window = _imageWindow;
        ImageViewState.Shared.SelectedThumbnailIndex = index;

        if (!window.IsVisible)
        {
            window.Topmost = true;
            window.Show();
            window.Topmost = false;
        }
        RestoreFromMinimized(window);

        // 画像の読み込みを待つ間に閉じられることがあるため、先に前面へ出す
        window.Activate();
        await window.ShowImagesAsync(thumbnailList.Items, ImageViewState.Shared);
    }

    /// <summary>
    /// 最小化されているウィンドウを、その前の状態に戻す。
    /// </summary>
    private static void RestoreFromMinimized(Window window)
    {
        // 最大化していた場合も戻せるよう、Windows に任せる
        if (window.WindowState == WindowState.Minimized && window.TryGetPlatformHandle() is { } handle)
            User32.ShowWindow(handle.Handle, Constants.SW_RESTORE);
    }

    /// <summary>
    /// 後から起動した IMV に渡されたファイルかフォルダを、このウィンドウで開く。
    /// </summary>
    public async Task OpenExternalAsync(string path)
    {
        if (_closing)
            return;

        // 読み込みに時間がかかる場合も、すぐに反応が見えるようにする。画像ウィンドウがあれば、画像はそこに表示するため隠さない
        RestoreFromMinimized(this);
        if (_imageWindow == null)
            Activate();

        // 画像を開いた場合は、画像ウィンドウが前に出ている
        _openedImage = false;
        await _navigator.OpenExternalAsync(path);
        if (!_closing && !_openedImage)
            Activate();
    }

    /// <summary>渡されたファイルを、画像ウィンドウで開いたかどうか</summary>
    private bool _openedImage;

    #region フォルダの移動

    private async void OnSelectedFolderChanged(object? sender, FolderItemEventArgs e)
    {
        // 選択が外れただけの場合は、開いていたフォルダと画像のままにする
        if (!_selectingInTree && e.Item != null)
            await _navigator.OpenFromTreeAsync(e.Item);
    }

    private async void OnFolderInvoked(object? sender, FolderInvokedEventArgs e)
        => await _navigator.OpenFolderAsync(e.FolderPath);

    private async void OnDrivesChanged(object? sender, DrivesChangedEventArgs e)
    {
        if (!_closing)
            await _navigator.UpdateDrivesAsync(e);
    }

    string? IFolderView.SelectedPath => thumbnailList.SelectedItem?.FullPath;

    bool IFolderView.IsListEmpty => thumbnailList.Items.Count == 0;

    bool IFolderView.ShowFolder(AddressTarget target, bool focus, FolderHistoryEntry? entry)
    {
        ClearSearch();
        if (entry?.Search is { } search)
            RestoreSearch(search);

        // 表示中のフォルダの場合も、後から追加されたファイルを表示する
        if (entry?.Search is { Folders: { } folders, Files: { } files })
            thumbnailList.ShowSearchResult(target.Folder, folders, files);
        else if (thumbnailList.Folder == target.Folder)
            thumbnailList.Reload();
        else
            thumbnailList.Folder = target.Folder;
        UpdateSearchStatus();

        if (target.FileName != null)
            return thumbnailList.SelectItem(target.FileName);

        if (focus && (entry?.SelectedPath is not { } path || !thumbnailList.SelectPath(path)))
            thumbnailList.SelectFirstItem();
        return true;
    }

    Task IFolderView.RefreshTreeAsync() => folderTree.RefreshAsync();

    async Task IFolderView.RefreshListAsync()
    {
        if (thumbnailList.IsSearchResult)
        {
            await RefreshSearchResultAsync();
            return;
        }

        var isChanged = await thumbnailList.RefreshAsync();
        UpdateSearchStatus();
        if (isChanged && _imageWindow != null)
            await _imageWindow.UpdateImagesAsync(thumbnailList.Items, ImageViewState.Shared);
    }

    /// <summary>画像ウィンドウで開いたファイルが、なくなっていた場合</summary>
    private async void OnFilesMissing(IReadOnlyList<ThumbnailItemViewModel> items)
    {
        if (!thumbnailList.IsSearchResult)
        {
            // ZIP やフォルダごとなくなっていた場合も、画像ウィンドウで知らせたまま、続けて操作できるようにする
            await RefreshAsync(keepImage: true);
            return;
        }

        // サブフォルダの検索は、探し直すと時間がかかるため、なくなったものだけを取り除く
        if (!_closing && thumbnailList.RemoveItems(items))
        {
            UpdateSearchStatus();
            if (_imageWindow != null)
                await _imageWindow.UpdateImagesAsync(thumbnailList.Items, ImageViewState.Shared);
        }
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) => await RefreshAsync();

    /// <summary>
    /// 一覧とツリーを最新の状態にする。終わる前に、もう一度求められた場合は何もしない。
    /// </summary>
    private async Task RefreshAsync(bool keepImage = false)
    {
        if (_refreshing || _closing)
            return;

        const string Message = "読み込んでいます…";
        _refreshing = true;
        try
        {
            ShowAddressError(null);
            var task = _navigator.RefreshAsync(keepImage);
            if (await Task.WhenAny(task, Task.Delay(500)) != task && !_closing)
                ((IFolderView)this).ShowMessage(Message, isError: false);
            await task;
        }
        finally
        {
            _refreshing = false;
            if (addressError.Text == Message)
                ShowAddressError(null);
        }
    }

    private bool _refreshing;

    async Task<bool> IFolderView.SelectInTreeAsync(string path, bool isTreePath, Func<bool> isCurrent)
    {
        var find = isTreePath ? folderTree.FindItemFromTreePathAsync(path) : folderTree.FindItemFromFilePathAsync(path);

        // 検索中は、前のフォルダが選択されたままにしない
        if (!find.IsCompleted)
            Select(null);

        FolderTreeItemViewModel? item;
        try
        {
            item = await find;
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        if (!isCurrent())
            return false;

        Select(item);
        return true;

        void Select(FolderTreeItemViewModel? item)
        {
            _selectingInTree = true;
            try
            {
                if (item != null)
                    folderTree.SelectItem(item);
                else
                    folderTree.ClearSelection();
            }
            finally
            {
                _selectingInTree = false;
            }
        }
    }

    void IFolderView.UpdateLocation()
    {
        ResetAddress();
        UpdateNavigationButtons();
    }

    void IFolderView.ShowMessage(string message, bool isError)
    {
        ShowAddressError(message);

        // エラーでない場合は、同じ色では表示しない
        if (!isError)
            addressError.Foreground = addressBox.Foreground;
    }

    void IFolderView.KeepImageWindow() => _imageWindow?.DetachItems();

    async Task IFolderView.UpdateImageWindowAsync(bool open)
    {
        if (open && thumbnailList.SelectedItem is { } item && thumbnailList.Items.ToList().IndexOf(item) is >= 0 and var index)
        {
            _openedImage = true;
            await OpenImageWindowAsync(index);
        }
        else if (_imageWindow != null)
            await _imageWindow.ShowImagesAsync(thumbnailList.Items, ImageViewState.Shared);
    }

    #endregion

    #region 新しいバージョンの確認

    /// <summary>
    /// 新しいバージョンがあれば、ツールバーの一番上に表示する。
    /// </summary>
    /// <param name="ask">確認してよいかどうかを、先に尋ねる（初めて起動したとき）</param>
    private async Task CheckUpdateAsync(bool ask)
    {
        if (ask && !await AskCheckUpdateAsync())
            return;

        if (await UpdateChecker.FindNewVersionAsync() is not { } version || _closing)
            return;

        ToolTip.SetTip(updateButton, $"新しいバージョン {version} があります（ブラウザーで開く）");
        updateButton.IsVisible = true;
    }

    /// <returns>起動時に確認する場合は true</returns>
    private async Task<bool> AskCheckUpdateAsync()
    {
        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            "起動時に、新しいバージョンがあるかどうかを確認しますか？\n\n" +
            "確認するときは、GitHub に接続します。\nこの設定は、後から設定画面で変更できます。",
            "新しいバージョンの確認");
        if (_closing)
            return false;

        // 次の起動でもう一度尋ねないよう、終了を待たずに保存する
        var config = IMVConfig.Shared.Load();
        config.CheckUpdateOnStartup = result == DialogResult.OK;
        try
        {
            IMVConfig.Shared.Save(config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageBoxWindow.ShowError(this, $"設定を保存できませんでした。\n\n{ex.Message}", "新しいバージョンの確認");
        }
        return config.CheckUpdateOnStartup;
    }

    private async void OnUpdateClick(object? sender, RoutedEventArgs e)
        => await OpenUrlAsync(UpdateChecker.ReleaseUrl, "新しいバージョン");

    #endregion

    #region ツールバー

    private async void OnConfigsClick(object? sender, RoutedEventArgs e)
    {
        var config = IMVConfig.Shared.Load();
        if (_imageWindow != null)
            config.ImageWindowPageMode = _imageWindow.PageMode;

        var dialog = new WindowConfigs(config, FileAssociations.Shared);
        switch (await dialog.ShowDialog<WindowConfigsResult>(this))
        {
            case WindowConfigsResult.Cancel:
                return;

            case WindowConfigsResult.DeleteAll:
                await DeleteAllAndCloseAsync();
                return;
        }

        // 表示中に画像ウィンドウが設定を保存することがあるため、読み込み直してから書き込む
        config = IMVConfig.Shared.Load();
        if (_imageWindow != null)
            config.ImageWindowPageMode = _imageWindow.PageMode;
        config = dialog.GetConfig(config);
        try
        {
            IMVConfig.Shared.Save(config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageBoxWindow.ShowError(this, $"設定を保存できませんでした。\n\n{ex.Message}", "設定");
            return;
        }

        var searchDepth = thumbnailList.MaxSearchDepth;
        var bufferSize = thumbnailList.MaxBufferSize;
        var maxImageBytes = RsImageFactory.MaxImageBytes;
        var pdfDpi = PagedDocument.ViewDpi;
        ApplyConfig(config);
        UpdateNavigationButtons();

        // サムネイルを表示できる範囲が変わった場合は、選択を保ったまま一覧を読み込み直す
        if (searchDepth != thumbnailList.MaxSearchDepth ||
            bufferSize != thumbnailList.MaxBufferSize ||
            maxImageBytes != RsImageFactory.MaxImageBytes)
        {
            var index = ImageViewState.Shared.SelectedThumbnailIndex;
            thumbnailList.Reload();
            ImageViewState.Shared.SelectedThumbnailIndex = index;
        }

        if (_imageWindow is { } imageWindow)
        {
            imageWindow.SetPrefetchLimit(config.ImagePrefetchMB);
            await imageWindow.SetPageModeAsync(config.ImageWindowPageMode);
            if (pdfDpi != PagedDocument.ViewDpi)
                await imageWindow.ReloadPagesAsync();
        }

        if (dialog.AssociationsToApply is { } extensions)
            await ApplyAssociationsAsync(extensions, dialog.AddsAssociations);
    }

    /// <param name="adds">新しく登録する拡張子があるかどうか。ある場合は、既定のアプリを選ぶ画面を案内する</param>
    private async Task ApplyAssociationsAsync(IReadOnlyCollection<string> extensions, bool adds)
    {
        const string Title = "関連付け";
        try
        {
            await Task.Run(() => FileAssociations.Shared.Apply(extensions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageBoxWindow.ShowError(this, $"関連付けを登録できませんでした。\n\n{ex.Message}", Title);
            return;
        }

        if (!adds)
            return;

        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            "IMV を Windows に登録しました。\n\n" +
            "ダブルクリックで IMV を開くには、Windows の設定で既定のアプリに選びます。設定を開きますか？",
            Title);
        if (result == DialogResult.OK)
            await OpenUrlAsync(FileAssociations.SettingsUrl, Title);
    }

    private async void OnManualClick(object? sender, RoutedEventArgs e) => await OpenUrlAsync(ManualUrl, "マニュアル");

    /// <summary>
    /// ブラウザーか、Windows の設定で開く
    /// </summary>
    /// <param name="url">開くページ</param>
    /// <param name="title">開けなかった場合のメッセージのタイトル</param>
    private async Task OpenUrlAsync(string url, string title)
    {
        if (!await Launcher.LaunchUriAsync(new Uri(url)))
            await MessageBoxWindow.ShowError(this, $"開けませんでした。\n\n{url}", title);
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e) => await new WindowAbout().ShowDialog(this);

    #endregion

    #region アドレス欄

    /// <summary>
    /// アドレス欄を現在のフォルダに戻す
    /// </summary>
    private void ResetAddress()
    {
        addressBox.Text = _navigator.DisplayFolder;
        ShowAddressError(null);
    }

    private void ShowAddressError(string? message)
    {
        addressError.ClearValue(TextBlock.ForegroundProperty);
        addressError.Text = message;
        addressError.IsVisible = message != null;
    }

    /// <summary>
    /// 最初のクリックで全体を選択する
    /// </summary>
    private void OnAddressPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // 履歴ボタンのクリックは妨げない
        if (e.Source is Visual source && (source == historyButton || historyButton.IsVisualAncestorOf(source)))
            return;

        if (addressBox.IsFocused || !e.GetCurrentPoint(addressBox).Properties.IsLeftButtonPressed)
            return;

        addressBox.Focus();
        addressBox.SelectAll();
        e.Handled = true;
    }

    private async void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                await _navigator.OpenAddressAsync(addressBox.Text);
                break;

            case Key.Escape:
                e.Handled = true;
                ResetAddress();
                addressBox.SelectAll();
                break;

            case Key.Down:
            case Key.F4 when e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                OpenHistory();
                break;
        }
    }

    #endregion

    #region 履歴と移動ボタン

    private void UpdateNavigationButtons()
    {
        var history = _navigator.History;
        backButton.IsEnabled = history.Previous != null;
        forwardButton.IsEnabled = history.Next != null;
        upButton.IsEnabled = _navigator.ParentFolder != null;
        clearHistoryButton.IsEnabled = history.Recent.Count > 0 || history.Previous != null || history.Next != null;
    }

    private async void OnBackClick(object? sender, RoutedEventArgs e)
        => await _navigator.MoveInHistoryAsync(_navigator.History.Previous);

    private async void OnForwardClick(object? sender, RoutedEventArgs e)
        => await _navigator.MoveInHistoryAsync(_navigator.History.Next);

    private async void OnUpClick(object? sender, RoutedEventArgs e)
    {
        if (_navigator.ParentFolder is { } parent)
            await _navigator.OpenPathAsync(parent);
    }

    private void OnHistoryClick(object? sender, RoutedEventArgs e) => OpenHistory();

    private void OpenHistory()
    {
        if (_navigator.History.Recent.Count == 0)
            return;

        historyPopup.IsOpen = true;
        historyList.SelectedIndex = 0;
        historyList.ScrollIntoView(0);
        historyList.UpdateLayout();
        historyList.ContainerFromIndex(0)?.Focus();
    }

    private async void OnHistoryTapped(object? sender, TappedEventArgs e)
    {
        // スクロールバーなど、項目以外のクリックは無視する
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: string folder })
            await OpenFromHistoryAsync(folder);
    }

    private async void OnHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when historyList.SelectedItem is string folder:
                e.Handled = true;
                await OpenFromHistoryAsync(folder);
                break;

            case Key.Escape:
                e.Handled = true;
                historyPopup.IsOpen = false;
                addressBox.Focus();
                break;
        }
    }

    private async Task OpenFromHistoryAsync(string folder)
    {
        historyPopup.IsOpen = false;
        await _navigator.OpenPathAsync(folder);
    }

    private async void OnClearHistoryClick(object? sender, RoutedEventArgs e)
    {
        var result = await MessageBoxWindow.ShowOKCancel(this, "アドレス履歴を削除しますか？", "アドレス履歴の削除");
        if (result != DialogResult.OK)
            return;

        _navigator.History.Clear();
        UpdateNavigationButtons();

        // 終了時の保存を待たずに、設定ファイルからも削除する
        try
        {
            var config = IMVConfig.Shared.Load();
            config.AddressHistory = [];
            IMVConfig.Shared.Save(config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageBoxWindow.ShowError(this, $"設定ファイルから履歴を削除できませんでした。\n\n{ex.Message}", "アドレス履歴の削除");
        }
    }

    #endregion
}
