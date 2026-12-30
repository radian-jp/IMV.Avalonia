using RadianTools.UI.Windows.Interop;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;

namespace RadianTools.UI.Controls;

/// <summary>サムネイル一覧の並び順</summary>
public enum ThumbnailSortKey
{
    /// <summary>名前</summary>
    Name,

    /// <summary>更新日時</summary>
    Time,

    /// <summary>サイズ</summary>
    Size
}

internal static class ThumbnailSort
{
    /// <summary>
    /// ファイルを並べ替える。日時やサイズが同じものは、降順の場合も名前の順にする。PDF などのページは、いつもページの順にする。
    /// </summary>
    public static IEnumerable<ThumbnailItemViewModel> Sort(
        IEnumerable<ThumbnailItemViewModel> files, ThumbnailSortKey key, bool descending)
    {
        var names = NaturalStringComparer.Shared;
        if (files.FirstOrDefault()?.FileEntry is DocumentPageEntry)
            return files.OrderBy(x => x.DisplayName, names);

        return (key, descending) switch
        {
            (ThumbnailSortKey.Time, false) => files.OrderBy(x => x.FileEntry!.ListedTimeUtc).ThenBy(x => x.DisplayName, names),
            (ThumbnailSortKey.Time, true) => files.OrderByDescending(x => x.FileEntry!.ListedTimeUtc).ThenBy(x => x.DisplayName, names),
            (ThumbnailSortKey.Size, false) => files.OrderBy(x => x.FileEntry!.ListedLength).ThenBy(x => x.DisplayName, names),
            (ThumbnailSortKey.Size, true) => files.OrderByDescending(x => x.FileEntry!.ListedLength).ThenBy(x => x.DisplayName, names),
            (_, true) => files.OrderByDescending(x => x.DisplayName, names),
            _ => files.OrderBy(x => x.DisplayName, names)
        };
    }
}
