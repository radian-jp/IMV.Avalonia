using Avalonia.Controls;
using Avalonia.Interactivity;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.Interop;

namespace IMV.Views;

/// <summary>
/// キャッシュ管理画面の1行
/// </summary>
public sealed class ThumbnailCacheRow(ThumbnailCacheFolder folder)
{
    public ThumbnailCacheFolder Folder => folder;
    public string Path => folder.Path;
    public string ImageCount => folder.ImageCount.ToString("N0");
    public string Size => FormatSize(folder.Size);
    public string LastAccess => folder.LastAccessUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm");

    /// <summary>
    /// サイズをMB単位の文字列にする。0 でない場合は、小さくても 0.01MB と表示する。
    /// </summary>
    public static string FormatSize(long size)
        => $"{(size > 0 ? Math.Max(size / 1024.0 / 1024, 0.01) : 0):N2}MB";
}

/// <summary>
/// 保存されているサムネイルのキャッシュを、フォルダ単位で表示し、削除する画面
/// </summary>
public partial class WindowThumbnailCache : Window
{
    private readonly string _cacheFolder = "";
    private bool _deleting;

    /// <summary>
    /// デザイン画面・Runtime Loader用
    /// </summary>
    public WindowThumbnailCache() => InitializeComponent();

    /// <param name="cacheFolder">キャッシュの保存先</param>
    public WindowThumbnailCache(string cacheFolder) : this()
    {
        _cacheFolder = cacheFolder;
        var scale = DialogLayout.GetFontScale(this);
        Resources["CountWidth"] = 70 * scale;
        Resources["SizeWidth"] = 96 * scale;
        Resources["DateWidth"] = 140 * scale;
        this.FitToScreen();
        cacheFolderText.Text = $"保存先: {cacheFolder}";
        Opened += async (_, _) => await LoadAsync();
    }

    /// <summary>
    /// 一覧を読み込み直す。選択は解除される。
    /// </summary>
    private async Task LoadAsync()
    {
        folderList.ItemsSource = null;
        message.Text = "読み込み中…";
        try
        {
            var folders = await ThumbnailCacheManager.GetFoldersAsync(_cacheFolder);
            folderList.ItemsSource = folders
                .OrderBy(x => x.Path, NaturalStringComparer.Shared)
                .Select(x => new ThumbnailCacheRow(x))
                .ToArray();
            message.Text = folders.Count == 0 ? "キャッシュはありません" : "";
        }
        catch (Exception ex)
        {
            message.Text = "キャッシュを読み込めませんでした";
            await MessageBoxWindow.ShowError(this, $"キャッシュを読み込めませんでした。\n\n{ex.Message}", Title!);
        }
        UpdateSelection();
    }

    private ThumbnailCacheFolder[] GetSelectedFolders()
        => folderList.SelectedItems!.OfType<ThumbnailCacheRow>().Select(x => x.Folder).ToArray();

    private void UpdateSelection()
    {
        var selected = GetSelectedFolders();
        var rows = folderList.ItemsSource as ThumbnailCacheRow[] ?? [];

        selectAll.IsEnabled = rows.Length > 0;
        selectAll.IsChecked = selected.Length == 0 ? false : selected.Length == rows.Length ? true : null;
        deleteButton.IsEnabled = selected.Length > 0;
        summary.Text = $"全 {rows.Length:N0} フォルダ  {ThumbnailCacheRow.FormatSize(rows.Sum(x => x.Folder.Size))}"
            + $"    選択 {selected.Length:N0} フォルダ  {ThumbnailCacheRow.FormatSize(selected.Sum(x => x.Size))}";
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        // クリックした時点で表示は切り替わっている。一部だけを選択していた場合は、解除になる
        if (selectAll.IsChecked == true)
            folderList.SelectAll();
        else
            folderList.UnselectAll();
        UpdateSelection();
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        var selected = GetSelectedFolders();
        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            $"選択したキャッシュサイズ合計{ThumbnailCacheRow.FormatSize(selected.Sum(x => x.Size))}\n削除してよろしいですか？",
            "キャッシュ削除",
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.OK)
            return;

        _deleting = true;
        IsEnabled = false;
        summary.Text = "削除中…";
        try
        {
            await ThumbnailCacheManager.DeleteFoldersAsync(_cacheFolder, selected.Select(x => x.Path));
        }
        catch (Exception ex)
        {
            await MessageBoxWindow.ShowError(this, $"キャッシュを削除できませんでした。\n\n{ex.Message}", "キャッシュ削除");
        }
        finally
        {
            _deleting = false;
            IsEnabled = true;
        }
        await LoadAsync();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    /// <inheritdoc/>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // 削除の途中では閉じない
        if (_deleting && e.CloseReason != WindowCloseReason.OSShutdown)
            e.Cancel = true;

        base.OnClosing(e);
    }
}
