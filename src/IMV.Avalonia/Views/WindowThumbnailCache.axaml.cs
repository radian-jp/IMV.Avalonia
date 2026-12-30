using Avalonia.Controls;
using Avalonia.Controls.Selection;
using Avalonia.Interactivity;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.Windows.Interop;

namespace IMV.Views;

/// <summary>
/// キャッシュ管理画面の並べ替えの基準
/// </summary>
public enum ThumbnailCacheSort
{
    Path,
    Size,
    LastAccess
}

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

    /// <summary>
    /// 行を並べ替える。サイズか日時が同じ場合は、常にフォルダの順にする。
    /// </summary>
    public static ThumbnailCacheRow[] Sort(IEnumerable<ThumbnailCacheRow> rows, ThumbnailCacheSort sort, bool descending)
    {
        if (sort == ThumbnailCacheSort.Path)
        {
            return (descending
                ? rows.OrderByDescending(x => x.Path, NaturalStringComparer.Shared)
                : rows.OrderBy(x => x.Path, NaturalStringComparer.Shared)).ToArray();
        }

        long GetKey(ThumbnailCacheRow row) => sort == ThumbnailCacheSort.Size ? row.Folder.Size : row.Folder.LastAccessUtc.Ticks;
        return (descending ? rows.OrderByDescending(GetKey) : rows.OrderBy(GetKey))
            .ThenBy(x => x.Path, NaturalStringComparer.Shared)
            .ToArray();
    }
}

/// <summary>
/// 保存されているサムネイルのキャッシュを、フォルダ単位で表示し、削除する画面
/// </summary>
public partial class WindowThumbnailCache : Window
{
    private readonly string _cacheFolder = "";
    private bool _deleting;
    private ThumbnailCacheSort _sort = ThumbnailCacheSort.Path;
    private bool _descending;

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
        UpdateHeaders();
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
            folderList.ItemsSource = ThumbnailCacheRow.Sort(folders.Select(x => new ThumbnailCacheRow(x)), _sort, _descending);
            message.Text = folders.Count == 0 ? "キャッシュはありません" : "";
        }
        catch (Exception ex)
        {
            message.Text = "キャッシュを読み込めませんでした";
            await MessageBoxWindow.ShowError(this, $"キャッシュを読み込めませんでした。\n\n{ex.Message}", Title!);
        }
        UpdateSelection();
    }

    private void OnSortClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ThumbnailCacheSort sort })
            return;

        // 同じ見出しなら逆順にする。サイズと日時は、大きい順と新しい順から始める
        _descending = sort == _sort ? !_descending : sort != ThumbnailCacheSort.Path;
        _sort = sort;
        UpdateHeaders();

        // 読み込み中の場合は、読み込んだ後に並べ替わる
        if (folderList.ItemsSource is not ThumbnailCacheRow[] { Length: > 0 } rows)
            return;

        // 選択は、並べ替えた後の行に移す
        var selected = folderList.SelectedItems!.OfType<ThumbnailCacheRow>().ToHashSet();
        rows = ThumbnailCacheRow.Sort(rows, _sort, _descending);
        folderList.ItemsSource = rows;
        using (folderList.Selection.BatchUpdate())
        {
            for (var i = 0; i < rows.Length; i++)
            {
                if (selected.Contains(rows[i]))
                    folderList.Selection.Select(i);
            }
        }
        folderList.ScrollIntoView(0);
        UpdateSelection();
    }

    /// <summary>
    /// 並べ替えの基準の見出しに、向きを表示する。
    /// </summary>
    private void UpdateHeaders()
    {
        var mark = _descending ? "▼" : "▲";
        pathHeader.Text = _sort == ThumbnailCacheSort.Path ? $"フォルダ {mark}" : "フォルダ";
        // 右揃えのため、文字の位置が変わらないように左側に付ける
        sizeHeader.Text = _sort == ThumbnailCacheSort.Size ? $"{mark} サイズ" : "サイズ";
        dateHeader.Text = _sort == ThumbnailCacheSort.LastAccess ? $"最終使用日時 {mark}" : "最終使用日時";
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
