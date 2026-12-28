using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using IMV.Common;
using IMV.Config;
using IMV.IO;
using IMV.State;
using IMV.ViewModels;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using RadianTools.UI.ViewModels;

namespace IMV.Views;

/// <summary>
/// メインウィンドウ
/// </summary>
public partial class MainWindow : Window
{
    private const string ManualUrl = "https://radian-jp.github.io/IMV.Avalonia/";

    private readonly MainWindowViewModel _vm = new();
    private ImageWindow? _imageWindow;

    /// <summary>アドレス欄からの移動の番号（古い移動の結果を捨てるため）</summary>
    private int _navigateVersion;

    /// <summary>アドレス欄からの移動中かどうか</summary>
    private bool _navigating;

    /// <summary>移動してきたフォルダの履歴</summary>
    private readonly FolderHistory _history = new();

    private ColumnDefinition FolderTreeColumn => rootGrid.ColumnDefinitions[0];

    /// <summary>
    /// コンストラクタ
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        thumbnailList.ImageFactory = IMVImageFactory.Shared;
        thumbnailList.ContextMenu = new ImageContextMenu(thumbnailList, () => thumbnailList.SelectedItem);

        DataContext = _vm;

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainWindowViewModel.CurrentFolder))
                return;

            ResetAddress();

            // アドレス欄などからの移動は、途中の状態を残さないよう OpenTargetAsync で記録する
            if (!_navigating)
            {
                // 結果を待っている移動があれば、ツリーでの選択を優先する
                _navigateVersion++;
                RecordHistory();
            }
        };
        historyList.ItemsSource = _history.Recent;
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

        // 設定の読み込み
        var isFirstRun = !IMVConfig.Shared.Exists;
        var config = IMVConfig.Shared.Load();

        ApplyConfig(config);
        _history.LoadRecent(config.AddressHistory ?? []);
        UpdateNavigationButtons();

        // ウィンドウ状態を復元
        config.MainWindowInfo.Restore(this);

        if (!string.IsNullOrEmpty(config.LastFolder))
            Opened += async (_, _) => await RestoreFolderAsync(config.LastFolder);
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
        _history.MaxCount = config.MaxHistory;
        thumbnailList.LoadThreads = config.ThumbnailLoadThreads > 0
            ? config.ThumbnailLoadThreads
            : ThumbnailListView.DefaultLoadThreads;
        thumbnailList.MaxSearchDepth = config.MaxThumbnailSearchDepth;
        thumbnailList.MaxBufferSize = config.MaxThumbnailBufferMB * 1024L * 1024;
        RsImageFactory.MaxImageBytes =
            Math.Clamp(config.MaxImageMB, IMVConfig.MinMaxImageMB, IMVConfig.MaxMaxImageMB) * 1024L * 1024;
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
            SaveAndRelease(out var exitMode);

            // Windows の終了時は、待つとシャットダウンを妨げるため破棄する
            if (exitMode == ThumbnailCacheExitMode.Discard || e.CloseReason == WindowCloseReason.OSShutdown)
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
    /// サムネイルのキャッシュ、設定ファイル、エラーの記録を削除し、設定を保存せずにウィンドウを閉じる。
    /// </summary>
    private async Task DeleteAllAndCloseAsync()
    {
        // 終了時の保存を行わないようにし、削除が終わるまでは閉じられないようにする
        _closing = true;
        _waitingToClose = true;
        IsEnabled = false;
        try
        {
            // 画像ウィンドウは閉じるときに設定を保存するため、削除する前に閉じる
            _imageWindow?.Close();
            _navigateVersion++;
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

            if (errors.Count > 0)
                await MessageBoxWindow.ShowError(
                    this, $"削除できないファイルがありました。\n\n{string.Join("\n", errors)}", "全削除して終了");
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
    private void SaveAndRelease(out ThumbnailCacheExitMode exitMode)
    {
        _imageWindow?.Close();

        // 現在の状態を Config オブジェクトに格納
        var config = IMVConfig.Shared.Load();
        config.MainWindowInfo = WindowInfo.FromWindow(this);
        config.TreeColumnWidth = FolderTreeColumn.ActualWidth;
        if (_restoring is { } restoring && restoring.Version == _navigateVersion)
        {
            // 復元が終わる前に閉じた場合は、次回も同じ場所を復元する
            config.LastFolder = restoring.Folder;
        }
        else
        {
            // 実際のフォルダがない場合は、何も選択していないものとして扱う
            var folder = _vm.CurrentFolder ?? "";
            config.LastFolder = IsVirtualFolder(folder) ? "" : folder;
        }
        config.AddressHistory = [.. _history.Recent];
        IMVConfig.Shared.Save(config);
        exitMode = config.ThumbnailCacheOnExit;

        // ユーザーコントロール開放
        folderTree.Dispose();
        thumbnailList.Dispose();
    }

    private async void OnThumbnailDoubleClick(object? sender, ThumbnailItemEventArgs e)
    {
        if (_imageWindow == null)
        {
            _imageWindow = new ImageWindow();
            _imageWindow.Closed += (_, _) => _imageWindow = null;
        }

        var window = _imageWindow;
        _vm.ViewState.SelectedThumbnailIndex = e.Index;

        if (!window.IsVisible)
        {
            window.Topmost = true;
            window.Show();
            window.Topmost = false;
        }

        // 画像の読み込みを待つ間に閉じられることがあるため、先に前面へ出す
        window.Activate();
        await window.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }

    private async void OnSelectedFolderChanged(object? sender, FolderItemEventArgs e)
    {
        // 選択が外れただけの場合は、一覧と同じく、開いていた画像のままにする
        if (_navigating || e.Item == null)
            return;

        if (PortableDevices.IsPortablePath(e.Item.FilePath))
        {
            await OpenPortableFolderAsync(e.Item.FilePath);
            return;
        }

        // スマートフォンの読み込み中に、一覧に表示しているフォルダを選び直した場合も、読み込みの結果で上書きしない
        _navigateVersion++;
        ResetAddress();

        if (_imageWindow == null)
            return;

        // このイベントはバインディングより先に発生するため、一覧を新しいフォルダに切り替えてから表示する
        _vm.SelectedFolder = e.Item;
        _vm.ViewState.SelectedThumbnailIndex = 0;

        await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }

    /// <summary>
    /// ツリーで選択された、スマートフォンなどの中のフォルダを開く。読み込みに時間がかかるため、別スレッドで読み込んでから表示する。
    /// </summary>
    private async Task OpenPortableFolderAsync(string folder)
    {
        var version = ++_navigateVersion;
        var target = await ResolveAsync(() => AddressResolver.ResolvePath(folder), version);
        if (version != _navigateVersion || !IsVisible)
            return;

        if (target == null)
        {
            ShowAddressError("読み込めませんでした");
            return;
        }

        // キーで選択を続けて動かせるよう、フォーカスはツリーに残す
        if (string.Equals(_vm.CurrentFolder, target.Folder, StringComparison.OrdinalIgnoreCase))
            thumbnailList.Reload();
        else
            _vm.CurrentFolder = target.Folder;
        ResetAddress();
        ShowDeviceLocked(target.Folder);
        _vm.ViewState.SelectedThumbnailIndex = 0;

        if (_imageWindow != null)
            await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }

    /// <summary>
    /// スマートフォンを開いて何も見えない場合に、必要な操作を表示する。
    /// </summary>
    private void ShowDeviceLocked(string folder)
    {
        if (PortableDevices.GetDevicePath(folder) == folder
            && thumbnailList.Items.Count == 0
            && !FileEnumeratorFactory.Create(folder).EnumerateFolders().Any())
            ShowAddressError("ロックを解除し、USB の用途を「ファイル転送」にしてください");
    }

    /// <summary>
    /// 開くフォルダを、別スレッドで求める。時間がかかる場合は、読み込み中であることを表示する。
    /// </summary>
    /// <param name="version">始めたときの <see cref="_navigateVersion"/></param>
    private async Task<AddressTarget?> ResolveAsync(Func<AddressTarget?> resolve, int version)
    {
        var task = Task.Run(resolve);
        if (await Task.WhenAny(task, Task.Delay(500)) != task && version == _navigateVersion && IsVisible)
        {
            ShowAddressError("読み込んでいます…");

            // エラーと同じ色では表示しない
            addressError.Foreground = addressBox.Foreground;
        }
        return await task;
    }

    /// <summary>
    /// ドライブの増減がツリーに反映されたとき
    /// </summary>
    private async void OnDrivesChanged(object? sender, DrivesChangedEventArgs e)
    {
        if (_closing || _vm.CurrentFolder is not { Length: > 0 } folder)
            return;

        // 開いているフォルダのドライブに変化がなければ、そのままにする
        var drive = PortableDevices.GetDevicePath(folder) ?? Path.GetPathRoot(folder);
        if (!e.Removed.Contains(drive, StringComparer.OrdinalIgnoreCase))
            return;

        // メディアの入れ替えなどでドライブが残っている場合は、同じフォルダを開き直す
        var version = ++_navigateVersion;
        AddressTarget? target = null;
        if (e.Drives.Contains(drive, StringComparer.OrdinalIgnoreCase))
            target = await Task.Run(() => AddressResolver.ResolvePath(folder) ?? AddressResolver.ResolvePath(drive!));

        // なくなった場合は、先頭のドライブに移る
        target ??= e.Drives.Count > 0 ? new AddressTarget(e.Drives[0], null) : null;
        if (version == _navigateVersion && IsVisible && target != null)
            await OpenTargetAsync(target);
    }

    /// <summary>復元中のフォルダ。復元していないときは null</summary>
    private (string Folder, int Version)? _restoring;

    /// <summary>
    /// 前回終了時のフォルダを開き、ツリーではドライブの配下から選択する。ツリーの読み込みを待たずに、一覧を先に表示する。
    /// </summary>
    private async Task RestoreFolderAsync(string folder)
    {
        var version = ++_navigateVersion;
        _restoring = (folder, version);
        try
        {
            var target = await Task.Run(() => FindExistingFolder(folder));
            if (version == _navigateVersion && IsVisible && target != null)
                await OpenTargetAsync(target);
        }
        finally
        {
            _restoring = null;
        }

        // フォルダがなくなっている場合は、残っている階層を開く
        static AddressTarget? FindExistingFolder(string folder)
        {
            for (string? path = folder; !string.IsNullOrEmpty(path); path = Path.GetDirectoryName(path))
            {
                if (AddressResolver.ResolvePath(path) is { FileName: null } target)
                    return target;
            }
            return null;
        }
    }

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

        var dialog = new WindowConfigs(config);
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
        ApplyConfig(config);
        UpdateNavigationButtons();

        // サムネイルを表示できる範囲が変わった場合は、選択を保ったまま一覧を読み込み直す
        if (searchDepth != thumbnailList.MaxSearchDepth ||
            bufferSize != thumbnailList.MaxBufferSize ||
            maxImageBytes != RsImageFactory.MaxImageBytes)
        {
            var index = _vm.ViewState.SelectedThumbnailIndex;
            thumbnailList.Reload();
            _vm.ViewState.SelectedThumbnailIndex = index;
        }

        if (_imageWindow is { } imageWindow)
        {
            imageWindow.SetPrefetchLimit(config.ImagePrefetchMB);
            await imageWindow.SetPageModeAsync(config.ImageWindowPageMode);
        }
    }

    private async void OnManualClick(object? sender, RoutedEventArgs e) => await OpenUrlAsync(ManualUrl, "マニュアル");

    /// <summary>
    /// ブラウザーで開く
    /// </summary>
    /// <param name="url">開くページ</param>
    /// <param name="title">開けなかった場合のメッセージのタイトル</param>
    private async Task OpenUrlAsync(string url, string title)
    {
        if (!await Launcher.LaunchUriAsync(new Uri(url)))
            await MessageBoxWindow.ShowError(this, $"ブラウザーを開けませんでした。\n\n{url}", title);
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e) => await new WindowAbout().ShowDialog(this);

    #endregion

    #region アドレス欄

    /// <summary>
    /// アドレス欄を現在のフォルダに戻す
    /// </summary>
    private void ResetAddress()
    {
        // 「ごみ箱」などの仮想フォルダのパス（::{GUID}）は表示しない
        var folder = _vm.CurrentFolder ?? "";
        addressBox.Text = IsVirtualFolder(folder) ? "" : folder;
        ShowAddressError(null);
    }

    private static bool IsVirtualFolder(string folder) => folder.StartsWith("::");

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
                await NavigateAsync(addressBox.Text);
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

    /// <summary>
    /// 入力されたフォルダを開く。ファイルの場合は、そのフォルダを開いてファイルを選択する。
    /// </summary>
    /// <param name="address">フォルダまたはファイルのパス</param>
    public async Task NavigateAsync(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return;

        await NavigateAsync(() => AddressResolver.Resolve(address));
    }

    /// <param name="resolve">開くフォルダを求める処理。見つからない場合は null を返す</param>
    /// <param name="entry">「戻る」「進む」の場合は、移動先の履歴</param>
    private async Task NavigateAsync(Func<AddressTarget?> resolve, FolderHistoryEntry? entry = null)
    {
        // 応答の遅いドライブやネットワークで画面が固まらないよう、存在確認は別スレッドで行う
        var version = ++_navigateVersion;
        var target = await ResolveAsync(resolve, version);
        if (version != _navigateVersion || !IsVisible)
            return;

        if (target == null)
        {
            if (entry != null)
            {
                _history.Remove(entry);
                UpdateNavigationButtons();
            }
            ShowAddressError("見つかりません");
            return;
        }

        await OpenTargetAsync(target, entry);
    }

    /// <summary>
    /// 一覧でフォルダが選ばれたとき
    /// </summary>
    private async void OnFolderInvoked(object? sender, FolderInvokedEventArgs e)
    {
        // PDF やスマートフォンの中は、読み込みに時間がかかることがあるため、別スレッドで読み込んでから開く
        if (FileSourceFactory.IsDocument(e.FolderPath) || PortableDevices.IsPortablePath(e.FolderPath))
        {
            await NavigateAsync(() => AddressResolver.ResolvePath(e.FolderPath));
            return;
        }

        // アドレス欄からの移動を待っている場合は、こちらを優先する
        _navigateVersion++;
        await OpenTargetAsync(new AddressTarget(e.FolderPath, null));
    }

    /// <param name="target">開くフォルダと選択するファイル</param>
    /// <param name="entry">「戻る」「進む」の場合は、移動先の履歴</param>
    private async Task OpenTargetAsync(AddressTarget target, FolderHistoryEntry? entry = null)
    {
        var version = _navigateVersion;
        var previous = _vm.CurrentFolder;

        // 仮想フォルダは、ツリーで見つけてから開く
        if (entry?.TreePath is { } virtualPath &&
            !await SelectInTreeAsync(folderTree.FindItemFromTreePathAsync(virtualPath), version))
            return;

        var selected = OpenFolder(target, previous);

        if (entry != null)
        {
            _history.MoveTo(entry);
            UpdateNavigationButtons();
        }
        else
        {
            RecordHistory();
        }

        // 同じフォルダを開き直した場合も、入力した文字列を実際のパスに揃える
        ResetAddress();
        if (!selected)
            ShowAddressError("一覧に表示できないファイルです");
        else if (thumbnailList.Items.Count == 0 && FileSourceFactory.IsDocument(target.Folder))
            ShowAddressError(FileSourceFactory.IsPdf(target.Folder)
                ? "開けない PDF です（破損しているか、パスワード付きなど）"
                : "開けない画像です（破損しているなど）");
        else
            ShowDeviceLocked(target.Folder);

        // ツリーの読み込みには時間がかかることがあるため、一覧を開いた後に選択を合わせる
        var treeTask = entry?.TreePath == null
            ? SelectInTreeAsync(folderTree.FindItemFromFilePathAsync(target.Folder), version)
            : Task.CompletedTask;

        if (_imageWindow != null)
            await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);

        await treeTask;
    }

    /// <summary>
    /// ツリーで見つかったフォルダを選択する。ツリーにないフォルダ（ネットワーク共有など）の場合は、選択を外す。
    /// </summary>
    /// <param name="find">ツリーの検索</param>
    /// <param name="version">検索を始めたときの <see cref="_navigateVersion"/></param>
    /// <returns>待っている間に、別のフォルダが開かれた場合は false</returns>
    private async Task<bool> SelectInTreeAsync(Task<FolderTreeItemViewModel?> find, int version)
    {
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

        if (version != _navigateVersion || !IsVisible)
            return false;

        Select(item);
        return true;

        void Select(FolderTreeItemViewModel? item)
        {
            _navigating = true;
            try
            {
                if (item != null)
                    folderTree.SelectItem(item);
                else
                    folderTree.ClearSelection();
            }
            finally
            {
                _navigating = false;
            }
        }
    }

    /// <summary>
    /// 一覧にフォルダを表示する
    /// </summary>
    /// <param name="target">開くフォルダと選択するファイル</param>
    /// <param name="previous">移動前に開いていたフォルダ</param>
    /// <returns>ファイルが指定されていて、一覧で選択できなかった場合は false</returns>
    private bool OpenFolder(AddressTarget target, string? previous)
    {
        _navigating = true;
        try
        {
            _vm.CurrentFolder = target.Folder;

            // 開いていたフォルダの場合は、後から追加されたファイルも表示する
            if (string.Equals(previous, _vm.CurrentFolder, StringComparison.OrdinalIgnoreCase))
                thumbnailList.Reload();

            if (target.FileName != null)
                return thumbnailList.SelectItem(target.FileName);

            thumbnailList.SelectFirstItem();
            return true;
        }
        finally
        {
            _navigating = false;
        }
    }

    #endregion

    #region 履歴と移動ボタン

    /// <summary>
    /// 現在のフォルダを履歴に追加する
    /// </summary>
    private void RecordHistory()
    {
        if (_vm.CurrentFolder is { Length: > 0 } folder)
        {
            var treePath = IsVirtualFolder(folder) ? _vm.SelectedFolder?.TreePath : null;
            _history.Visit(new FolderHistoryEntry(folder, treePath));
        }

        UpdateNavigationButtons();
    }

    private void UpdateNavigationButtons()
    {
        backButton.IsEnabled = _history.Previous != null;
        forwardButton.IsEnabled = _history.Next != null;
        upButton.IsEnabled = GetParentFolder() != null;
        clearHistoryButton.IsEnabled =
            _history.Recent.Count > 0 || _history.Previous != null || _history.Next != null;
    }

    /// <returns>一つ上のフォルダ。ドライブのルートや仮想フォルダの場合は null</returns>
    private string? GetParentFolder()
    {
        var folder = _vm.CurrentFolder;
        if (string.IsNullOrEmpty(folder) || IsVirtualFolder(folder))
            return null;

        if (PortableDevices.IsPortablePath(folder))
            return PortableDevices.GetParent(folder);

        return Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder));
    }

    private async void OnBackClick(object? sender, RoutedEventArgs e) => await MoveInHistoryAsync(_history.Previous);

    private async void OnForwardClick(object? sender, RoutedEventArgs e) => await MoveInHistoryAsync(_history.Next);

    private async Task MoveInHistoryAsync(FolderHistoryEntry? entry)
    {
        if (entry == null)
            return;

        await NavigateAsync(
            () => entry.TreePath != null
                ? new AddressTarget(entry.Folder, null)
                : AddressResolver.ResolvePath(entry.Folder),
            entry);
    }

    private async void OnUpClick(object? sender, RoutedEventArgs e)
    {
        if (GetParentFolder() is { } parent)
            await NavigateAsync(() => AddressResolver.ResolvePath(parent));
    }

    private void OnHistoryClick(object? sender, RoutedEventArgs e) => OpenHistory();

    private void OpenHistory()
    {
        if (_history.Recent.Count == 0)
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
        await NavigateAsync(() => AddressResolver.ResolvePath(folder));
    }

    private async void OnClearHistoryClick(object? sender, RoutedEventArgs e)
    {
        var result = await MessageBoxWindow.ShowOKCancel(this, "アドレス履歴を削除しますか？", "アドレス履歴の削除");
        if (result != DialogResult.OK)
            return;

        _history.Clear();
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
