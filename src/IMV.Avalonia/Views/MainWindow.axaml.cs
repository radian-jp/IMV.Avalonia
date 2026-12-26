using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using IMV.Common;
using IMV.Config;
using IMV.IO;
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
            if (e.PropertyName == nameof(MainWindowViewModel.CurrentFolder))
                ResetAddress();
        };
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
        addressBox.Text = folder.StartsWith("::") ? "" : folder;
        ShowAddressError(null);
    }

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

        // 応答の遅いドライブやネットワークで画面が固まらないよう、存在確認は別スレッドで行う
        var version = ++_navigateVersion;
        var target = await Task.Run(() => AddressResolver.Resolve(address));
        if (version != _navigateVersion || !IsVisible)
            return;

        if (target == null)
        {
            ShowAddressError("見つかりません");
            return;
        }

        await OpenTargetAsync(target);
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

    private async Task OpenTargetAsync(AddressTarget target)
    {
        var selected = OpenFolder(target);

        // 同じフォルダを開き直した場合も、入力した文字列を実際のパスに揃える
        ResetAddress();
        if (!selected)
            ShowAddressError("一覧に表示できないファイルです");

        if (_imageWindow != null)
            await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }

    /// <returns>ファイルが指定されていて、一覧で選択できなかった場合は false</returns>
    private bool OpenFolder(AddressTarget target)
    {
        _navigating = true;
        try
        {
            var previous = _vm.CurrentFolder;

            // ツリーにないフォルダ（ネットワーク共有など）は、一覧だけで開く
            if (!folderTree.SelectItemFromFilePath(target.Folder))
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
}
