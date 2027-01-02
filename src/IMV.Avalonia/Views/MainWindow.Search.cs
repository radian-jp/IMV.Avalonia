using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using IMV.Config;
using IMV.State;
using RadianTools.UI.Controls;
using RadianTools.UI.IO;

namespace IMV.Views;

/// <summary>
/// 一覧の並べ替えと検索
/// </summary>
public partial class MainWindow
{
    /// <summary>検索中の件数の表示を更新する間隔</summary>
    private readonly DispatcherTimer _searchStatusTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private CancellationTokenSource? _searchCts;

    /// <summary>検索中のサブフォルダの検索。検索していない場合は null</summary>
    private FolderSearcher? _searcher;

    /// <summary>検索の結果が、途中までの場合の理由</summary>
    private string _searchNote = "";

    private void InitializeSearch(IMVConfig config)
    {
        thumbnailList.SortKey = Enum.IsDefined(config.ThumbnailSortKey) ? config.ThumbnailSortKey : ThumbnailSortKey.Name;
        thumbnailList.SortDescending = config.ThumbnailSortDescending;
        sortKeyBox.SelectedIndex = (int)thumbnailList.SortKey;
        UpdateSortDirection();
        sortKeyBox.SelectionChanged += OnSortKeyChanged;

        _searchStatusTimer.Tick += (_, _) => UpdateSearchStatus();
        searchBox.KeyDown += OnSearchKeyDown;
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await RefreshAsync();
                return;
            }

            if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control)
                return;

            e.Handled = true;
            searchBox.Focus();
            searchBox.SelectAll();
        };
        UpdateSearchStatus();
    }

    #region 並べ替え

    private async void OnSortKeyChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sortKeyBox.SelectedItem is not ComboBoxItem { Tag: ThumbnailSortKey key })
            return;

        thumbnailList.SortKey = key;
        UpdateSortDirection();
        await RearrangeAsync();
    }

    private async void OnSortDirectionClick(object? sender, RoutedEventArgs e)
    {
        thumbnailList.SortDescending = !thumbnailList.SortDescending;
        UpdateSortDirection();
        await RearrangeAsync();
    }

    private void UpdateSortDirection()
    {
        var descending = thumbnailList.SortDescending;
        sortAscendingIcon.IsVisible = !descending;
        sortDescendingIcon.IsVisible = descending;

        var order = thumbnailList.SortKey switch
        {
            ThumbnailSortKey.Time => descending ? "新しい順" : "古い順",
            ThumbnailSortKey.Size => descending ? "大きい順" : "小さい順",
            _ => descending ? "名前の逆順" : "名前の順"
        };
        ToolTip.SetTip(sortDirectionButton, $"{(descending ? "降順" : "昇順")}（{order}）");
    }

    /// <summary>今の並び順と絞り込みで並べ直し、画像ウィンドウにも反映する</summary>
    private Task RearrangeAsync()
    {
        thumbnailList.Rearrange();
        return ShowArrangedAsync();
    }

    private Task ShowArrangedAsync()
    {
        UpdateSearchStatus();
        return ((IFolderView)this).UpdateImageWindowAsync(open: false);
    }

    #endregion

    #region 検索

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                await SearchAsync();
                break;

            // 探すのをやめ、それまでに見つけたものを表示する
            case Key.Escape when _searcher != null:
                e.Handled = true;
                _searchCts?.Cancel();
                break;

            case Key.Escape:
                e.Handled = true;
                searchBox.Text = "";
                await SearchAsync();
                break;

            case Key.Down:
                e.Handled = true;
                thumbnailList.SelectFirstItem();
                break;
        }
    }

    private void OnSearchCancelClick(object? sender, RoutedEventArgs e) => _searchCts?.Cancel();

    /// <summary>
    /// 検索欄の名前で探す。空の場合は、すべてを表示する状態に戻す。
    /// </summary>
    private async Task SearchAsync()
    {
        StopSearch();
        var filter = new NameFilter(searchBox.Text);
        if (!filter.IsEmpty && subfoldersButton.IsChecked == true && thumbnailList.Folder is { } folder && FolderSearcher.CanSearch(folder))
        {
            await SearchSubfoldersAsync(folder, filter);
            return;
        }

        if (thumbnailList.Filter.IsEmpty && filter.IsEmpty && !thumbnailList.IsSearchResult)
        {
            UpdateSearchStatus();
            return;
        }

        _navigator.SetSearch(filter.IsEmpty ? null : new FolderSearch(searchBox.Text!));
        UpdateNavigationButtons();
        thumbnailList.Filter = filter;
        if (thumbnailList.IsSearchResult)
        {
            // サブフォルダの検索の結果から、フォルダの内容に戻す
            thumbnailList.Reload();
            await ShowArrangedAsync();
        }
        else
        {
            await RearrangeAsync();
        }
    }

    /// <param name="selectedPath">結果を表示するときに選択するもの。ない場合は、先頭を選択する</param>
    private async Task SearchSubfoldersAsync(string folder, NameFilter filter, string? selectedPath = null)
    {
        var text = searchBox.Text!;
        var cts = _searchCts = new CancellationTokenSource();
        var searcher = _searcher = new FolderSearcher(thumbnailList.CanShow);
        _searchStatusTimer.Start();
        UpdateSearchStatus();

        var isCompleted = await searcher.SearchAsync(folder, filter, cts.Token);

        // 探している間に、別のフォルダを開いたか、別の条件で探し始めた場合
        if (_searcher != searcher || _closing)
            return;

        StopSearch();
        if (!isCompleted)
            _searchNote = searcher.FoundCount >= FolderSearcher.MaxResults ? "（多いため途中まで）" : "（途中で中止）";
        _navigator.SetSearch(new FolderSearch(text, searcher.Folders, searcher.Files, _searchNote));
        UpdateNavigationButtons();
        thumbnailList.Filter = new NameFilter("");
        thumbnailList.ShowSearchResult(folder, searcher.Folders, searcher.Files);
        if (selectedPath != null)
            thumbnailList.SelectPath(selectedPath, focus: false);
        await ShowArrangedAsync();
    }

    /// <summary>
    /// 表示中のサブフォルダの検索の結果を、同じ条件で探し直して更新する。
    /// </summary>
    private async Task RefreshSearchResultAsync()
    {
        // 別の条件で探している途中の場合は、その結果が表示されるのを待つ
        if (_searcher != null || _navigator.History.Current?.Search is not { } search || thumbnailList.Folder is not { } folder)
            return;

        searchBox.Text = search.Text;
        subfoldersButton.IsChecked = true;
        StopSearch();
        await SearchSubfoldersAsync(folder, new NameFilter(search.Text), thumbnailList.SelectedItem?.FullPath);
    }

    /// <summary>
    /// サブフォルダの検索をやめる。結果は表示しない。
    /// </summary>
    private void StopSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        _searcher = null;
        _searchNote = "";
        _searchStatusTimer.Stop();
    }

    /// <summary>
    /// 別のフォルダを開くときに、すべてを表示する状態に戻す。
    /// </summary>
    private void ClearSearch()
    {
        StopSearch();
        thumbnailList.Filter = new NameFilter("");
        searchBox.Text = "";
    }

    /// <summary>
    /// 「戻る」「進む」で、検索欄と絞り込みを、そのときの状態に戻す。
    /// </summary>
    private void RestoreSearch(FolderSearch search)
    {
        searchBox.Text = search.Text;
        subfoldersButton.IsChecked = search.Files != null;
        _searchNote = search.Note;
        if (search.Files == null)
            thumbnailList.Filter = new NameFilter(search.Text);
    }

    private void UpdateSearchStatus()
    {
        subfoldersButton.IsEnabled = FolderSearcher.CanSearch(thumbnailList.Folder);
        searchCancelButton.IsVisible = _searcher != null;
        searchStatusBar.IsVisible = _searcher != null || thumbnailList.IsSearchResult || !thumbnailList.Filter.IsEmpty;
        searchStatus.Text = _searcher != null
            ? $"検索中… {_searcher.SearchedFolders:N0} フォルダ、{_searcher.FoundCount:N0} 件"
            : thumbnailList.IsSearchResult
                ? $"検索結果 {thumbnailList.TotalCount:N0} 件{_searchNote}"
                : $"{thumbnailList.VisibleCount:N0} / {thumbnailList.TotalCount:N0} 件";
    }

    #endregion
}
