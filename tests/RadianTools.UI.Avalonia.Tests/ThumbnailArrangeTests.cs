using Avalonia.Controls;
using RadianTools.UI.Controls;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using SkiaSharp;

namespace RadianTools.UI.Tests;

/// <summary>一覧の並べ替え、名前の絞り込み、サブフォルダの検索</summary>
[TestClass]
public class ThumbnailArrangeTests : TestBase
{
    private string CreateFile(string name, int length, int day)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
        return path;
    }

    private static string[] Names(ThumbnailListView list) => [.. list.Items.Select(x => x.DisplayName)];

    private static async Task WithList(string folder, Func<ThumbnailListView, Task> action)
    {
        var list = new ThumbnailListView();
        var window = new Window { Content = list, Width = 600, Height = 400 };
        window.Show();
        try
        {
            list.Folder = folder;
            await action(list);
        }
        finally
        {
            list.Dispose();
            window.Close();
        }
    }

    [TestMethod]
    [DataRow(ThumbnailSortKey.Name, false, "1.jpg 2.jpg 3.jpg 10.jpg")]
    [DataRow(ThumbnailSortKey.Name, true, "10.jpg 3.jpg 2.jpg 1.jpg")]
    [DataRow(ThumbnailSortKey.Time, false, "10.jpg 3.jpg 1.jpg 2.jpg")]
    [DataRow(ThumbnailSortKey.Time, true, "1.jpg 2.jpg 3.jpg 10.jpg")]
    [DataRow(ThumbnailSortKey.Size, false, "2.jpg 1.jpg 10.jpg 3.jpg")]
    [DataRow(ThumbnailSortKey.Size, true, "3.jpg 1.jpg 10.jpg 2.jpg")]
    public Task 並べ替え(ThumbnailSortKey key, bool descending, string expected) => RunOnUI(() =>
    {
        // 1 と 2 は日時が同じ、1 と 10 はサイズが同じ
        CreateFile("1.jpg", 20, 9);
        CreateFile("2.jpg", 10, 9);
        CreateFile("10.jpg", 20, 1);
        CreateFile("3.jpg", 30, 5);
        return WithList(Folder, list =>
        {
            list.SelectedIndex = 1;
            var selected = list.SelectedImage;
            (list.SortKey, list.SortDescending) = (key, descending);
            list.Rearrange();
            Assert.AreEqual(expected, string.Join(" ", Names(list)));
            Assert.AreSame(selected, list.SelectedImage, "選択を保つ");
            Assert.AreSame(selected, list.Items[list.SelectedIndex]);
            return Task.CompletedTask;
        });
    });

    [TestMethod]
    public Task 絞り込みと解除() => RunOnUI(() =>
    {
        CreateFile("Cat1.jpg", 1, 1);
        CreateFile("dog.jpg", 1, 1);
        CreateFile("ネコ.jpg", 1, 1);
        Directory.CreateDirectory(Path.Combine(Folder, "cats"));
        Directory.CreateDirectory(Path.Combine(Folder, "その他"));
        return WithList(Folder, list =>
        {
            list.SelectedIndex = 1;
            list.Filter = new NameFilter("ＣＡＴ");
            list.Rearrange();
            CollectionAssert.AreEqual(new[] { "Cat1.jpg" }, Names(list));
            Assert.AreEqual((2, 5), (list.VisibleCount, list.TotalCount));

            list.Filter = new NameFilter("ねこ");
            list.Rearrange();
            CollectionAssert.AreEqual(new[] { "ネコ.jpg" }, Names(list));
            Assert.AreEqual(0, list.SelectedIndex);

            list.Filter = new NameFilter("cat dog");
            list.Rearrange();
            Assert.IsEmpty(list.Items);
            Assert.AreEqual(-1, list.SelectedIndex);

            list.Filter = new NameFilter(" ");
            list.Rearrange();
            Assert.HasCount(3, list.Items);
            return Task.CompletedTask;
        });
    });

    [TestMethod]
    public async Task サブフォルダの検索()
    {
        CreateFile(@"a\cat.jpg", 1, 1);
        CreateFile(@"a\b\cat.png", 1, 1);
        CreateFile(@"a\b\cat.txt", 1, 1);
        CreateFile(@"cats\dog.jpg", 1, 1);
        File.WriteAllBytes(Path.Combine(Folder, "cat.zip"), Samples.Zip(("sub/cat.jpg", [1]), ("dog.jpg", [1])));

        var searcher = new FolderSearcher(x => Path.GetExtension(x.DisplayName) is ".jpg" or ".png");
        Assert.IsTrue(await searcher.SearchAsync(Folder, new NameFilter("cat"), CancellationToken.None));
        CollectionAssert.AreEquivalent(new[] { "cat.jpg", "cat.png" }, searcher.Files.Select(x => x.DisplayName).ToArray());
        CollectionAssert.AreEquivalent(new[] { "cats", "cat.zip" }, searcher.Folders.Select(x => Path.GetFileName(x)).ToArray());
        Assert.AreEqual(4, searcher.FoundCount);

        // ZIP の中から始めた場合は、その中を探す
        searcher = new FolderSearcher(_ => true);
        Assert.IsTrue(await searcher.SearchAsync(Path.Combine(Folder, "cat.zip"), new NameFilter("cat"), CancellationToken.None));
        Assert.HasCount(1, searcher.Files);

        searcher = new FolderSearcher(_ => true);
        Assert.IsFalse(await searcher.SearchAsync(Folder, new NameFilter("cat"), new CancellationToken(true)), "中止");
    }

    [TestMethod]
    public async Task リンクで循環するフォルダの検索が終わる()
    {
        CreateFile(@"a\cat.jpg", 1, 1);
        var info = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Folder}\\a\\loop\" \"{Folder}\"") { CreateNoWindow = true };
        await System.Diagnostics.Process.Start(info)!.WaitForExitAsync();
        Assert.IsTrue(Directory.Exists(Path.Combine(Folder, @"a\loop\a")));

        var searcher = new FolderSearcher(_ => true);
        Assert.IsTrue(await searcher.SearchAsync(Folder, new NameFilter("cat"), CancellationToken.None));
        Assert.HasCount(1, searcher.Files);
        Directory.Delete(Path.Combine(Folder, @"a\loop"));
    }

    [TestMethod]
    public Task 検索の結果を表示して元に戻す() => RunOnUI(() =>
    {
        CreateFile("top.jpg", 1, 1);
        var found = CreateFile(@"a\found.jpg", 1, 1);
        return WithList(Folder, list =>
        {
            list.ShowSearchResult(Folder, [Path.Combine(Folder, "a")], [new DirectoryFileEntry(found)]);
            Assert.IsTrue(list.IsSearchResult);
            CollectionAssert.AreEqual(new[] { "found.jpg" }, Names(list));
            Assert.AreEqual(Path.Combine(Folder, "a"), list.Items[0].Location);

            list.Reload();
            Assert.IsFalse(list.IsSearchResult);
            CollectionAssert.AreEqual(new[] { "top.jpg" }, Names(list));

            // 別のフォルダから、検索の結果に戻る
            list.Folder = Path.Combine(Folder, "a");
            list.ShowSearchResult(Folder, [Path.Combine(Folder, "a")], [new DirectoryFileEntry(found)]);
            Assert.AreEqual(Folder, list.Folder);
            CollectionAssert.AreEqual(new[] { "found.jpg" }, Names(list));
            Assert.IsTrue(list.SelectPath(found));
            Assert.AreEqual(found, list.SelectedItem?.FullPath);
            Assert.IsTrue(list.SelectPath(Path.Combine(Folder, "A")), "フォルダ");
            Assert.IsFalse(list.SelectPath(Path.Combine(Folder, "ない")));
            return Task.CompletedTask;
        });
    });

    [TestMethod]
    [DataRow(ThumbnailSortKey.Name)]
    [DataRow(ThumbnailSortKey.Time)]
    public async Task ページはいつもページの順に並べる(ThumbnailSortKey key)
    {
        var path = Path.Combine(Folder, "a.pdf");
        await File.WriteAllBytesAsync(path, Samples.Pdf(SKColors.Red, SKColors.Green, SKColors.Blue));
        var pages = FileEnumeratorFactory.Create(path).Enumerate().Reverse().Select(x => new ThumbnailItemViewModel { FileEntry = x });
        var names = ThumbnailSort.Sort(pages, key, descending: true).Select(x => x.DisplayName).ToArray();
        Assert.IsGreaterThan(1, names.Length);
        StringAssert.Contains(names[0], "1");
    }

    [TestMethod]
    public void ZIPの中のファイルは中の日時で並べる()
    {
        var path = Path.Combine(Folder, "a.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var (name, day) in new[] { ("a.jpg", 3), ("b.jpg", 1), ("c.jpg", 2) })
                zip.CreateEntry(name).LastWriteTime = new DateTimeOffset(2026, 1, day, 0, 0, 0, TimeSpan.Zero);
        }
        var items = FileEnumeratorFactory.Create(path).Enumerate().Select(x => new ThumbnailItemViewModel { FileEntry = x });
        Assert.AreEqual("b.jpg c.jpg a.jpg", string.Join(" ", ThumbnailSort.Sort(items, ThumbnailSortKey.Time, false).Select(x => x.DisplayName)));
    }

    [TestMethod]
    public async Task 壊れたZIPがあっても検索を続ける()
    {
        CreateFile("bad.zip", 100, 1);
        CreateFile(@"z\cat.jpg", 1, 1);
        var searcher = new FolderSearcher(_ => true);
        Assert.IsTrue(await searcher.SearchAsync(Path.Combine(Folder, "bad.zip"), new NameFilter("cat"), CancellationToken.None));
        Assert.IsTrue(await searcher.SearchAsync(Folder, new NameFilter("cat"), CancellationToken.None));
        Assert.HasCount(1, searcher.Files);
    }
}
