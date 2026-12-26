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

namespace IMV.Views;

/// <summary>
/// メインウィンドウ
/// </summary>
public partial class MainWindow : Window
{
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
        thumbnailList.ContextMenu = new ImageContextMenu(thumbnailList, () => thumbnailList.SelectedImage);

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
        var config = IMVConfig.Shared.Load();

        _history.MaxCount = config.MaxHistory;
        thumbnailList.MaxSearchDepth = config.MaxThumbnailSearchDepth;
        thumbnailList.MaxBufferSize = config.MaxThumbnailBufferMB * 1024L * 1024;

        // ウィンドウ状態を復元
        config.MainWindowInfo.Restore(this);

        if (!string.IsNullOrEmpty(config.SelectedTreePath))
            _vm.SelectedTreePath = config.SelectedTreePath;

        FolderTreeColumn.Width = new GridLength(config.TreeColumnWidth);
    }

    /// <summary>
    /// ウィンドウクローズ時
    /// </summary>
    /// <param name="e">イベント引数</param>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _imageWindow?.Close();

        // 現在の状態を Config オブジェクトに格納
        var config = IMVConfig.Shared.Load();
        config.MainWindowInfo = WindowInfo.FromWindow(this);
        config.TreeColumnWidth = FolderTreeColumn.ActualWidth;
        config.SelectedTreePath = _vm.SelectedTreePath ?? "";
        IMVConfig.Shared.Save(config);

        // ユーザーコントロール開放
        folderTree.Dispose();
        thumbnailList.Dispose();

        // テンポラリファイルとフォルダ削除
        TempFileManager.Shared.Cleanup();

        base.OnClosing(e);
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
        if (_imageWindow == null || _navigating)
            return;

        // このイベントはバインディングより先に発生するため、一覧を新しいフォルダに切り替えてから表示する
        _vm.SelectedFolder = e.Item;
        _vm.ViewState.SelectedThumbnailIndex = 0;

        await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }

    #region アドレス欄

    /// <summary>
    /// アドレス欄を現在のフォルダに戻す
    /// </summary>
    private void ResetAddress()
    {
        // 「PC」などの仮想フォルダのパス（::{GUID}）は表示しない
        var folder = _vm.CurrentFolder ?? "";
        addressBox.Text = IsVirtualFolder(folder) ? "" : folder;
        ShowAddressError(null);
    }

    private static bool IsVirtualFolder(string folder) => folder.StartsWith("::");

    private void ShowAddressError(string? message)
    {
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
        var target = await Task.Run(resolve);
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
        // アドレス欄からの移動を待っている場合は、こちらを優先する
        _navigateVersion++;
        await OpenTargetAsync(new AddressTarget(e.FolderPath, null));
    }

    private async Task OpenTargetAsync(AddressTarget target, FolderHistoryEntry? entry = null)
    {
        var selected = OpenFolder(target, entry?.TreePath);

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

        if (_imageWindow != null)
            await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }

    /// <param name="target">開くフォルダと選択するファイル</param>
    /// <param name="treePath">仮想フォルダの場合はツリーパス</param>
    /// <returns>ファイルが指定されていて、一覧で選択できなかった場合は false</returns>
    private bool OpenFolder(AddressTarget target, string? treePath)
    {
        _navigating = true;
        try
        {
            var previous = _vm.CurrentFolder;

            // ツリーにないフォルダ（ネットワーク共有など）は、一覧だけで開く
            var found = treePath != null
                ? folderTree.SelectItemFromTreePath(treePath)
                : folderTree.SelectItemFromFilePath(target.Folder);
            if (!found)
            {
                folderTree.ClearSelection();
                _vm.CurrentFolder = target.Folder;
            }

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
    }

    #endregion
}
