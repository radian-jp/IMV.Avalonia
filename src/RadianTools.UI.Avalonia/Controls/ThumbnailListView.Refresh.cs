using Avalonia;
using Avalonia.Controls;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using RadianTools.UI.ViewModels;

namespace RadianTools.UI.Controls;

/// <summary>
/// 表示中のフォルダの変化の反映
/// </summary>
public partial class ThumbnailListView
{
    /// <summary>一覧の内容の番号。読み直している間に、別のフォルダなどに変わった場合に、結果を捨てるために使う</summary>
    private int _contentVersion;

    /// <summary>
    /// フォルダを読み直し、増えたもの、なくなったもの、更新されたものだけを反映します。
    /// 選択とスクロールの位置は保ち、表示済みのサムネイルは、作り直すまでそのまま表示します。
    /// </summary>
    /// <returns>画像の一覧が変わったか、更新された画像がある場合は true。検索の結果を表示している場合は、何もせずに false</returns>
    public async Task<bool> RefreshAsync()
    {
        if (_disposed || IsSearchResult || Folder is not { Length: > 0 } folder)
            return false;

        var version = ++_contentVersion;
        string[] folders;
        IFileEntry[] files;
        try
        {
            (folders, files) = await Task.Run(() => ReadFolder(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.Shared.Debug($"{folder}: {ex.Message}");
            return false;
        }

        if (_disposed || version != _contentVersion)
            return false;

        // 読み込み中のものが、更新前の内容を設定しないようにする
        CancelLoading(null);
        MergeFolders(folders);
        var isUpdated = MergeFiles(files);

        ThumbnailItemViewModel[] images = [.. GetArrangedFiles()];
        var isRearranged = !_items.SequenceEqual(images);
        if (isRearranged || !_entries.SequenceEqual(GetArrangedFolders().Concat(images)))
            ReplaceKeepingPosition();

        RestartLoading();
        return isUpdated || isRearranged;
    }

    /// <summary>
    /// なくなった項目だけを、フォルダを読み直さずに取り除きます。サブフォルダの検索の結果で、探し直さずに済ませるために使います。
    /// </summary>
    /// <returns>取り除いたものがある場合は true</returns>
    public bool RemoveItems(IReadOnlyCollection<ThumbnailItemViewModel> items)
    {
        if (_allFolders.RemoveAll(items.Contains) + _allFiles.RemoveAll(items.Contains) == 0)
            return false;

        CancelLoading(null);
        ReplaceKeepingPosition();
        RestartLoading();
        return true;
    }

    private void MergeFolders(string[] folders)
    {
        var current = ToDictionary(_allFolders);
        _allFolders.Clear();
        foreach (var folder in folders)
        {
            if (!current.Remove(folder, out var item))
            {
                _allFolders.Add(CreateFolderItem(folder));
                continue;
            }

            // サムネイルに使う画像は、深い階層にあることもあり、更新日時では変化が分からない
            MarkOutdated(item);
            _allFolders.Add(item);
        }
    }

    /// <returns>更新された画像があるかどうか</returns>
    private bool MergeFiles(IFileEntry[] files)
    {
        var current = ToDictionary(_allFiles);
        var isUpdated = false;
        _allFiles.Clear();
        foreach (var file in files)
        {
            if (!current.Remove(file.LogicalPath, out var item))
            {
                _allFiles.Add(new ThumbnailItemViewModel { FileEntry = file });
                continue;
            }

            _allFiles.Add(item);
            var old = item.FileEntry!;
            if (old.ListedLength != file.ListedLength || old.ListedTimeUtc != file.ListedTimeUtc)
            {
                item.FileEntry = file;
                item.Kind = ThumbnailItemKind.File;
                MarkOutdated(item);
                isUpdated = true;
            }
            else if (item.Thumbnail == null)
            {
                // ほかのアプリが使用中で、前は読み込めなかった場合など
                item.HasNoThumbnail = false;
            }
        }
        return isUpdated;
    }

    private static Dictionary<string, ThumbnailItemViewModel> ToDictionary(List<ThumbnailItemViewModel> items)
    {
        // ZIP には、同じ名前のファイルが入っていることがある
        var result = new Dictionary<string, ThumbnailItemViewModel>();
        foreach (var item in items)
            result.TryAdd(item.FullPath!, item);
        return result;
    }

    private static void MarkOutdated(ThumbnailItemViewModel item)
    {
        item.IsOutdated = item.Thumbnail != null;
        item.HasNoThumbnail = false;
        item.IsCacheChecked = false;
    }

    /// <summary>
    /// 並べ直した後も、選択と、見えている範囲の先頭の項目の位置を保つ。なくなった場合は、その次に残っている項目に合わせる。
    /// </summary>
    private void ReplaceKeepingPosition()
    {
        ThumbnailItemViewModel[] old = [.. _entries];
        var (oldFolderCount, selected, image) = (_folderCount, PART_ListBox.SelectedIndex, SelectedIndex);
        var hasFocus = PART_ListBox.IsKeyboardFocusWithin;
        var isTop = _scrollViewer is not { Offset.Y: > 0 };
        var anchor = _anchorIndex ?? FindFirstVisibleIndex();
        var anchorY = GetTop(anchor) ?? 0;

        _anchorIndex = null;
        _isLoadingFolder = true;
        try
        {
            ArrangeEntries();

            // フォルダを選択している間も、画像ウィンドウに表示中の画像を保つ
            var index = FindRemaining(old, image < 0 ? -1 : image + oldFolderCount) - _folderCount;
            SetCurrentValue(SelectedIndexProperty, _items.Count == 0 ? -1 : Math.Max(0, index));
        }
        finally
        {
            _isLoadingFolder = false;
        }

        if (_entries.Count > 0)
            SelectAndFocus(Math.Max(0, FindRemaining(old, selected)), hasFocus);
        PART_ListBox.UpdateLayout();
        if (_scrollViewer == null || _entries.Count == 0)
            return;

        if (isTop)
        {
            _scrollViewer.Offset = default;
            return;
        }

        var target = FindRemaining(old, anchor ?? -1);
        if (target < 0)
            return;

        PART_ListBox.ScrollIntoView(target);
        if (GetTop(target) is { } y)
            _scrollViewer.Offset = _scrollViewer.Offset.WithY(_scrollViewer.Offset.Y + y - anchorY);
    }

    private double? GetTop(int? index)
        => index is { } i && _scrollViewer != null ? PART_ListBox.ContainerFromIndex(i)?.TranslatePoint(default, _scrollViewer)?.Y : null;

    /// <param name="old">並べ直す前の項目</param>
    /// <param name="index"><paramref name="old"/> の中の位置</param>
    /// <returns>その項目か、その次に残っている項目の、今の位置。後ろにない場合は、前の項目にする。見つからない場合は -1</returns>
    private int FindRemaining(ThumbnailItemViewModel[] old, int index)
    {
        if (index < 0 || index >= old.Length)
            return -1;

        var positions = _entries.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i);
        foreach (var item in old.Skip(index).Concat(old.Take(index).Reverse()))
        {
            if (positions.TryGetValue(item, out var position))
                return position;
        }
        return -1;
    }
}
