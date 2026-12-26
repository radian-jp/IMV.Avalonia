using Avalonia.Controls;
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

    private ColumnDefinition FolderTreeColumn => rootGrid.ColumnDefinitions[0];

    /// <summary>
    /// コンストラクタ
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        thumbnailList.ImageFactory = IMVImageFactory.Shared;
        thumbnailList.ContextMenu = new ImageContextMenu(thumbnailList, () =>
            thumbnailList.SelectedIndex >= 0 ? thumbnailList.Items[thumbnailList.SelectedIndex] : null);

        DataContext = _vm;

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
        if (_imageWindow == null)
            return;

        // このイベントはバインディングより先に発生するため、一覧を新しいフォルダに切り替えてから表示する
        _vm.SelectedFolder = e.Item;
        _vm.ViewState.SelectedThumbnailIndex = 0;

        await _imageWindow.ShowImagesAsync(thumbnailList.Items, _vm.ViewState);
    }
}
