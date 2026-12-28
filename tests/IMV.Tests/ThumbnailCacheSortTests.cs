using IMV.Views;
using RadianTools.UI.Imaging;

namespace IMV.Tests;

[TestClass]
public class ThumbnailCacheSortTests
{
    private static readonly ThumbnailCacheRow[] Rows =
    [
        Row(@"C:\a10", 100, 3),
        Row(@"C:\a2", 300, 1),
        Row(@"C:\b", 100, 2),
        Row(@"C:\a1", 200, 3),
    ];

    private static ThumbnailCacheRow Row(string path, long size, int day)
        => new(new ThumbnailCacheFolder(path, 1, size, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc)));

    [TestMethod]
    [DataRow(ThumbnailCacheSort.Path, false, "a1 a2 a10 b")]
    [DataRow(ThumbnailCacheSort.Path, true, "b a10 a2 a1")]
    [DataRow(ThumbnailCacheSort.Size, false, "a10 b a1 a2")]
    [DataRow(ThumbnailCacheSort.Size, true, "a2 a1 a10 b")]
    [DataRow(ThumbnailCacheSort.LastAccess, false, "a2 b a1 a10")]
    [DataRow(ThumbnailCacheSort.LastAccess, true, "a1 a10 b a2")]
    public void キャッシュの一覧を並べ替える(ThumbnailCacheSort sort, bool descending, string expected)
        => Assert.AreEqual(expected, string.Join(' ', ThumbnailCacheRow.Sort(Rows, sort, descending).Select(x => x.Path[3..])));
}
