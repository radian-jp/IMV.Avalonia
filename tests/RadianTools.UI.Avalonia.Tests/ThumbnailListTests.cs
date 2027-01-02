using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.Tests;

/// <summary>サムネイル一覧の読み込みの順番と中断、項目を並べるパネル</summary>
[TestClass]
public class ThumbnailListTests : TestBase
{
    /// <summary>読み込みを記録し、<see cref="Gate"/> が閉じている間は待たせるファクトリ</summary>
    private sealed class FakeFactory : IImageFactory
    {
        public ConcurrentQueue<(string Name, Size Size)> Requests { get; } = new();
        public string[] Names => [.. Requests.Select(x => x.Name)];

        /// <summary>スクロールバーの表示などで表示領域が変わると読み込み直すため、同じ項目が続けて記録されることがある。それを除いたもの</summary>
        public string[] DistinctNames => [.. Names.Distinct()];

        /// <summary>完了させるまで、サムネイルを作り終わらない</summary>
        public TaskCompletionSource Gate { get; set; } = Opened();
        public static TaskCompletionSource Opened()
        {
            var source = new TaskCompletionSource();
            source.SetResult();
            return source;
        }

        public bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory)
        {
            factory = fileName.EndsWith(".img") ? this : null;
            return factory != null;
        }

        public async Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size size, CancellationToken token)
        {
            Requests.Enqueue((fileName, size));
            await Gate.Task;
            return new WriteableBitmap(PixelSize.FromSize(size, 1), new Vector(96, 96));
        }

        public Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken token) => throw new NotSupportedException();
        public Bitmap? CreateThumbnail(string fileName, Stream image, Size thumbnailSize) => throw new NotSupportedException();
        public Bitmap? CreateImage(string fileName, Stream image) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private readonly FakeFactory _factory = new();

    /// <summary>「000.img」から始まる、空のファイルを作る。</summary>
    private string CreateImages(string folder, int count)
    {
        for (var i = 0; i < count; i++)
            WriteFile(Path.Combine(folder, $"{i:000}.img"));
        return Path.Combine(Folder, folder);
    }

    private (Window Window, ThumbnailListView List) Show(string? folder, int threads = 1, double height = 500)
    {
        var list = new ThumbnailListView { ImageFactory = _factory, LoadThreads = threads };
        var window = new Window { Width = 660, Height = height, Content = list };
        window.Show();
        list.Folder = folder;
        return (window, list);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Assert.IsTrue(condition(), "時間内に終わらなかった");
    }

    private static ListBox ListOf(ThumbnailListView list) => list.FindControl<ListBox>("PART_ListBox")!;
    private static ScrollViewer ScrollerOf(ThumbnailListView list) => list.FindDescendantOfType<ScrollViewer>()!;
    private static int[] RealizedOf(ThumbnailListView list)
        => [.. ListOf(list).GetRealizedContainers().Where(x => x.IsVisible).Select(ListOf(list).IndexFromContainer).Order()];

    /// <summary>1行に並ぶ数</summary>
    private static int ColumnsOf(ThumbnailListView list)
        => ListOf(list).GetRealizedContainers().Where(x => x.IsVisible).GroupBy(x => x.Bounds.Y).Max(x => x.Count());

    [TestMethod]
    public Task 見えている範囲だけを先頭から順に読み込む() => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 500));
        await WaitAsync(() => list.Items[0].Thumbnail != null);
        var (first, last) = list.GetVisibleIndices();
        await WaitAsync(() => list.Items[last].Thumbnail != null);
        await Task.Delay(200);

        Assert.AreEqual(0, first);
        Assert.IsLessThan(100, last);
        CollectionAssert.AreEqual(Enumerable.Range(0, last + 1).Select(i => $"{i:000}.img").ToArray(), _factory.DistinctNames);
        window.Close();
    });

    [TestMethod]
    [DataRow(3u, 1000.0, 3)]
    [DataRow(3u, 350.0, 2)] // 3 段見えているときは、1 段を残す
    [DataRow(3u, 90.0, 1)] // 1 段も入らない高さでも動く
    [DataRow(1u, 1000.0, 1)]
    [DataRow(0u, 1000.0, 0)]
    [DataRow(uint.MaxValue, 350.0, 3)] // 1 画面ずつ
    public void ホイールで動かす段数は_設定の行数と見えている段数から決まる(uint lines, double viewport, int rows)
        => Assert.AreEqual(rows, WheelScroll.GetRows(lines, viewport, 100));

    [TestMethod]
    public Task ホイールで設定の行数と同じ段数だけ動く() => RunOnUI(async () =>
    {
        var original = WheelScroll.GetLines;
        var (window, list) = Show(CreateImages("a", 500), height: 1000);
        try
        {
            await WaitAsync(() => list.Items[0].Thumbnail != null);
            var (viewer, row) = (ScrollerOf(list), ListOf(list).GetRealizedContainers().First().Bounds.Height);
            void Wheel(double delta)
            {
                window.MouseWheel(new Point(100, 100), new Vector(0, delta));
                ListOf(list).UpdateLayout();
            }

            Assert.IsGreaterThan(row * 4, viewer.Viewport.Height);
            WheelScroll.GetLines = () => 1;
            Wheel(-1);
            Assert.AreEqual(row, viewer.Offset.Y, 0.01);
            WheelScroll.GetLines = () => 2;
            Wheel(-2);
            Assert.AreEqual(row * 5, viewer.Offset.Y, 0.01);
            Wheel(1);
            Assert.AreEqual(row * 3, viewer.Offset.Y, 0.01);

            // 目盛りより細かい動きは、これまでどおりの量だけ動かす
            Wheel(-0.1);
            Assert.AreEqual(row * 3 + 5, viewer.Offset.Y, 0.01);

            // 端で止まる
            Wheel(100);
            Assert.AreEqual(0, viewer.Offset.Y);
            Wheel(-1000);
            Assert.AreEqual(viewer.Extent.Height - viewer.Viewport.Height, viewer.Offset.Y, 0.01);
        }
        finally
        {
            WheelScroll.GetLines = original;
            window.Close();
        }
    });

    [TestMethod]
    public Task スクロールすると前の範囲の残りをやめて新しい範囲を読み込む() => RunOnUI(async () =>
    {
        _factory.Gate = new TaskCompletionSource();
        var (window, list) = Show(CreateImages("a", 500));
        await WaitAsync(() => _factory.Requests.Count == 1);

        ScrollerOf(list).Offset = new Vector(0, 5000);
        await Task.Delay(300);
        Assert.HasCount(1, _factory.Requests, "読み込み中のものが終わるまで、次は始めない");
        _factory.Gate.SetResult();

        var (first, last) = list.GetVisibleIndices();
        await WaitAsync(() => list.Items[last].Thumbnail != null);
        Assert.IsGreaterThan(50, first);
        Assert.AreEqual($"{first:000}.img", _factory.Names[1]);
        Assert.IsNull(list.Items[0].Thumbnail, "中断した読み込みの結果は表示しない");
        window.Close();
    });

    [TestMethod]
    public Task 更新しても選択と位置を保つ() => RunOnUI(async () =>
    {
        var folder = CreateImages("a", 500);
        var (window, list) = Show(folder);
        try
        {
            await WaitAsync(() => list.Items[0].Thumbnail != null);
            var (viewer, box) = (ScrollerOf(list), ListOf(list));
            list.SelectPath(Path.Combine(folder, "300.img"));
            viewer.Offset = viewer.Offset.WithY(viewer.Offset.Y + 30);
            box.UpdateLayout();
            var selected = list.SelectedItem!;
            await WaitAsync(() => selected.Thumbnail != null);
            var thumbnail = selected.Thumbnail;
            double Top() => box.ContainerFromItem(selected)!.TranslatePoint(default, viewer)!.Value.Y;
            var top = Top();

            Assert.IsFalse(await list.RefreshAsync(), "変化がない");
            Assert.AreEqual(top, Top(), 0.01);

            // 前に、ちょうど 2 行分を加える
            for (var i = 0; i < ColumnsOf(list) * 2; i++)
                WriteFile(Path.Combine(folder, $"100_{i}.img"));
            Assert.IsTrue(await list.RefreshAsync());
            box.UpdateLayout();
            Assert.AreSame(selected, list.SelectedItem);
            Assert.AreSame(thumbnail, selected.Thumbnail);
            Assert.AreSame(selected, list.Items[list.SelectedIndex]);
            Assert.AreEqual(top, Top(), 0.01);
            Assert.IsTrue(box.IsKeyboardFocusWithin, "続けてキーで操作できる");

            // 選択中のファイルがなくなると、次のファイルを選択する
            File.Delete(Path.Combine(folder, "300.img"));
            File.Delete(Path.Combine(folder, "301.img"));
            Assert.IsTrue(await list.RefreshAsync());
            Assert.AreEqual("302.img", list.SelectedItem!.DisplayName);
            Assert.AreEqual("302.img", list.Items[list.SelectedIndex].DisplayName);
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    public Task 検索の結果から項目だけを取り除く() => RunOnUI(async () =>
    {
        var folder = CreateImages("a", 4);
        var (window, list) = Show(null);
        try
        {
            list.ShowSearchResult(folder, [], [.. Enumerable.Range(0, 4).Select(i => new DirectoryFileEntry(Path.Combine(folder, $"{i:000}.img")))]);
            list.SelectPath(Path.Combine(folder, "001.img"));
            Assert.IsFalse(await list.RefreshAsync());

            var removed = list.SelectedItem!;
            Assert.IsTrue(list.RemoveItems([removed]));
            Assert.IsFalse(list.RemoveItems([removed]));
            CollectionAssert.AreEqual(new[] { "000.img", "002.img", "003.img" }, list.Items.Select(x => x.DisplayName).ToArray());
            Assert.AreEqual("002.img", list.SelectedItem!.DisplayName);
            Assert.IsTrue(list.IsSearchResult);
            Assert.AreEqual(3, list.TotalCount);
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    public Task 更新すると変わったファイルのサムネイルだけを作り直す() => RunOnUI(async () =>
    {
        var folder = CreateImages("a", 3);
        var (window, list) = Show(folder);
        try
        {
            await WaitAsync(() => list.Items.All(x => x.Thumbnail != null));
            var item = list.Items[1];
            var (entry, old) = (item.FileEntry, item.Thumbnail);
            _factory.Requests.Clear();

            File.SetLastWriteTimeUtc(Path.Combine(folder, "001.img"), new DateTime(2020, 1, 1));
            Assert.IsTrue(await list.RefreshAsync());
            Assert.AreSame(item, list.Items[1]);
            Assert.AreNotSame(entry, item.FileEntry);
            Assert.AreSame(old, item.Thumbnail, "作り直すまでは、前のものを表示する");
            await WaitAsync(() => item.Thumbnail != old);
            CollectionAssert.AreEqual(new[] { "001.img" }, _factory.DistinctNames);

            // すべてなくなった後に、加わった場合
            Directory.Delete(folder, true);
            Assert.IsTrue(await list.RefreshAsync());
            Assert.IsEmpty(list.Items);
            Assert.AreEqual(-1, list.SelectedIndex);
            CreateImages("a", 2);
            Assert.IsTrue(await list.RefreshAsync());
            Assert.AreEqual(0, list.SelectedIndex);
            await WaitAsync(() => list.Items.All(x => x.Thumbnail != null));
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    public Task 更新するとフォルダの増減とサムネイルを反映する() => RunOnUI(async () =>
    {
        WriteFile(@"a\x\1.img");
        WriteFile(@"a\y\1.img");
        var folder = CreateImages("a", 2);
        var (window, list) = Show(folder);
        try
        {
            var box = ListOf(list);
            var x = (ThumbnailItemViewModel)box.Items[0]!;
            var y = (ThumbnailItemViewModel)box.Items[1]!;
            await WaitAsync(() => x.Thumbnail != null && y.Thumbnail != null);
            list.SelectPath(Path.Combine(folder, "y"));
            File.Delete(Path.Combine(folder, @"x\1.img"));
            Directory.CreateDirectory(Path.Combine(folder, "w"));

            Assert.IsFalse(await list.RefreshAsync(), "画像に変化はない");
            CollectionAssert.AreEqual(
                new[] { "w", "x", "y", "000.img", "001.img" }, box.Items.Select(i => ((ThumbnailItemViewModel)i!).DisplayName).ToArray());
            Assert.AreSame(y, list.SelectedItem);
            await WaitAsync(() => x.Thumbnail == null);
            Assert.IsNotNull(y.Thumbnail);

            // 読み直している間に別のフォルダを開いた場合は、結果を捨てる
            var refresh = list.RefreshAsync();
            list.Folder = Path.Combine(folder, "y");
            Assert.IsFalse(await refresh);
            Assert.HasCount(1, list.Items);
        }
        finally
        {
            window.Close();
        }
    });

    private ThumbnailCacheInfo CacheInfo => new() { Folder = Path.Combine(Folder, "cache"), SkipThresholdMs = 0, FillMode = ThumbnailFillMode.All };

    [TestMethod]
    public Task 見えている範囲の後に残りのキャッシュを作る() => RunOnUI(async () =>
    {
        var folder = CreateImages("a", 200);
        File.SetAttributes(Path.Combine(folder, "150.img"), FileAttributes.Offline);
        var (window, list) = Show(null);
        list.CacheInfo = CacheInfo;
        list.Folder = folder;
        await WaitAsync(() => _factory.DistinctNames.Length == 199);
        await Task.Delay(200);

        CollectionAssert.AreEqual(
            Enumerable.Range(0, 200).Where(i => i != 150).Select(i => $"{i:000}.img").ToArray(), _factory.DistinctNames,
            "オンラインにだけあるファイルは読み込まない");
        Assert.IsNull(list.Items[199].Thumbnail, "メモリには残さない");
        await list.ThumbnailFactory!.CompleteAsync();
        window.Close();

        // 開き直したときは、キャッシュを使う
        _factory.Requests.Clear();
        (window, list) = Show(null);
        list.CacheInfo = CacheInfo;
        list.Folder = folder;
        await WaitAsync(() => list.Items[0].Thumbnail != null);
        await Task.Delay(500);
        Assert.IsEmpty(_factory.Requests);
        list.Dispose();
        await list.ThumbnailFactory!.CompleteAsync();
        window.Close();
    });

    [TestMethod]
    [DataRow(ThumbnailFillMode.All, false, true)]
    [DataRow(ThumbnailFillMode.SsdOnly, true, true)]
    [DataRow(ThumbnailFillMode.SsdOnly, false, false)]
    [DataRow(ThumbnailFillMode.None, true, false)]
    public Task 残りのキャッシュより見えている範囲を優先する(ThumbnailFillMode mode, bool isSsd, bool fill) => RunOnUI(async () =>
    {
        var (window, list) = Show(null);
        list.IsSsd = _ => isSsd;
        list.CacheInfo = CacheInfo with { FillMode = mode };
        list.Folder = CreateImages("a", 500);
        await WaitAsync(() => list.GetVisibleIndices().Item2 > 0 && list.Items[list.GetVisibleIndices().Item2].Thumbnail != null);
        _factory.Gate = new TaskCompletionSource();
        await Task.Delay(200);
        var count = _factory.Requests.Count;

        ScrollerOf(list).Offset = new Vector(0, 5000);
        await Task.Delay(300);
        _factory.Gate.SetResult();
        var (first, last) = list.GetVisibleIndices();
        await WaitAsync(() => list.Items[last].Thumbnail != null);
        var next = _factory.Names[count..].Distinct().Take(last - first + 1).ToArray();
        Assert.IsTrue(next.All(x => int.Parse(x[..3]) >= first && int.Parse(x[..3]) <= last), string.Join(",", next));

        if (fill)
        {
            await WaitAsync(() => _factory.DistinctNames.Length == 500);
        }
        else
        {
            await Task.Delay(300);
            Assert.IsLessThan(300, _factory.DistinctNames.Length);
        }
        list.Dispose();
        await list.ThumbnailFactory!.CompleteAsync();
        window.Close();
    });

    [TestMethod]
    public Task フォルダを切り替えると前のフォルダの読み込みをやめる() => RunOnUI(async () =>
    {
        _factory.Gate = new TaskCompletionSource();
        var (window, list) = Show(CreateImages("a", 50));
        await WaitAsync(() => _factory.Requests.Count == 1);
        var old = list.Items[0];

        for (var i = 0; i < 3; i++)
            WriteFile($@"b\new{i}.img");
        list.Folder = Path.Combine(Folder, "b");
        _factory.Gate.SetResult();
        await WaitAsync(() => list.Items[2].Thumbnail != null);

        CollectionAssert.AreEqual(new[] { "000.img", "new0.img", "new1.img", "new2.img" }, _factory.DistinctNames);
        Assert.IsNull(old.Thumbnail);
        window.Close();
    });

    [TestMethod]
    public Task 表示範囲の行だけを生成する() => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 500));
        await Task.Delay(50);
        var scroller = ScrollerOf(list);
        var columns = ColumnsOf(list);
        var item = ListOf(list).ContainerFromIndex(0)!.Bounds;
        Assert.AreEqual((int)(scroller.Viewport.Width / item.Width), columns);
        Assert.AreEqual((500 + columns - 1) / columns * item.Height, scroller.Extent.Height, 0.5);

        // 途中の行の先頭に合わせる。選択中の先頭の項目は、フォーカスがなければ残らない
        scroller.Offset = new Vector(0, item.Height * 20);
        window.UpdateLayout();
        await Task.Delay(50);
        var realized = RealizedOf(list);
        Assert.AreEqual(19 * columns, realized[0]);
        Assert.IsLessThan(columns * 10, realized.Length);
        CollectionAssert.AreEqual(Enumerable.Range(realized[0], realized.Length).ToArray(), realized);
        window.Close();
    });

    [TestMethod]
    public Task 選択した項目が見える位置までスクロールする() => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 500));
        await Task.Delay(50);
        Assert.IsTrue(list.SelectItem("321.img"));
        Assert.AreEqual(321, list.SelectedIndex);

        var container = ListOf(list).ContainerFromIndex(321)!;
        var top = container.TranslatePoint(default, ScrollerOf(list))!.Value.Y;
        Assert.IsTrue(top >= -0.5 && top + container.Bounds.Height <= ScrollerOf(list).Viewport.Height + 0.5, $"{top}");
        window.Close();
    });

    [TestMethod]
    public Task PageDownとPageUpで選択を1画面分移動する() => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 500));
        await Task.Delay(50);
        list.SelectFirstItem();
        var scroller = ScrollerOf(list);
        var rows = (int)(scroller.Viewport.Height / ListOf(list).ContainerFromIndex(0)!.Bounds.Height);

        void Press(Key key) => ListOf(list).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        Press(Key.PageDown);
        Assert.AreEqual(rows * ColumnsOf(list), list.SelectedIndex);
        Press(Key.PageUp);
        Assert.AreEqual(0, list.SelectedIndex);
        window.Close();
    });

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public Task 拡大率によらず画面のピクセル数が同じになる(double scaling) => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 20));
        window.SetRenderScaling(scaling);
        await WaitAsync(() => list.Items[19].Thumbnail != null);

        var image = ListOf(list).ContainerFromIndex(0)!.FindDescendantOfType<ThumbnailImage>()!;
        Assert.AreEqual(120, image.Bounds.Width * scaling, 0.01);
        Assert.AreEqual(120, image.Bounds.Height * scaling, 0.01);
        Assert.IsTrue(_factory.Requests.All(x => x.Size == new Size(120, 120)));

        // 名前の文字は、拡大率に合わせて大きくなる（Avalonia の単位では変わらない）
        Assert.AreEqual(12, list.NameFontSize, 0.01);
        window.Close();
    });

    [TestMethod]
    public Task 表示中に大きさを変えると作り直して見ていた項目を先頭に残す() => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 500), threads: 4);
        await WaitAsync(() => list.Items[0].Thumbnail != null);
        var height = ListOf(list).ContainerFromIndex(0)!.Bounds.Height;
        ScrollerOf(list).Offset = new Vector(0, height * 30);
        await Task.Delay(300);
        var top = 30 * ColumnsOf(list);
        await WaitAsync(() => list.Items[top].Thumbnail != null);

        list.ThumbnailWidth = list.ThumbnailHeight = 180;
        Assert.IsTrue(list.Items.All(x => x.Thumbnail == null));
        await WaitAsync(() => list.Items[top].Thumbnail?.PixelSize == new PixelSize(180, 180));
        await Task.Delay(200);

        var container = ListOf(list).ContainerFromIndex(top)!;
        Assert.AreEqual(0, container.TranslatePoint(default, ScrollerOf(list))!.Value.Y, 1);
        Assert.IsTrue(list.Items.All(x => x.Thumbnail is null or { PixelSize.Width: 180 }));
        window.Close();
    });

    [TestMethod]
    public Task 前の大きさで作っている途中のサムネイルは使わない() => RunOnUI(async () =>
    {
        var gate = _factory.Gate = new TaskCompletionSource();
        var (window, list) = Show(CreateImages("a", 5));
        await WaitAsync(() => _factory.Requests.Count == 1);

        list.ThumbnailWidth = list.ThumbnailHeight = 60;
        gate.SetResult();
        await WaitAsync(() => list.Items[4].Thumbnail != null);
        Assert.IsTrue(list.Items.All(x => x.Thumbnail!.PixelSize.Width == 60));
        window.Close();
    });

    [TestMethod]
    public Task 名前の行数とフォントの大きさで項目の高さが変わる() => RunOnUI(async () =>
    {
        var (window, list) = Show(CreateImages("a", 200));
        await WaitAsync(() => list.Items[0].Thumbnail != null);
        double HeightOf()
        {
            window.UpdateLayout();
            return ListOf(list).ContainerFromIndex(0)!.Bounds.Height;
        }

        var none = 0.0;
        list.NameLines = 0;
        none = HeightOf();
        foreach (var lines in new[] { 1, 2, 5 })
        {
            list.NameLines = lines;
            Assert.AreEqual(none + lines * list.NameLineHeight, HeightOf(), 1);
        }

        window.FontSize = 21;
        Assert.AreEqual(18, list.NameFontSize, 0.01);
        Assert.AreEqual(none + 5 * list.NameLineHeight, HeightOf(), 1);

        // 項目が小さくなって新しく見えた分も読み込む
        list.NameLines = 0;
        window.UpdateLayout();
        await WaitAsync(() => list.Items[list.GetVisibleIndices().endIndex].Thumbnail != null);
        window.Close();
    });

    [TestMethod]
    [DataRow(120, 68, 120, 120, 0, 26, 120, 68)]
    [DataRow(67, 120, 120, 120, 26, 0, 67, 120)]
    [DataRow(120, 80, 121, 121, 0, 20, 120, 80)]
    [DataRow(60, 30, 120, 120, 0, 30, 120, 60)]
    [DataRow(240, 120, 120, 120, 0, 30, 120, 60)]
    public void 大きさが合う画像は拡大も縮小もしない(int w, int h, int areaW, int areaH, int x, int y, int width, int height)
        => Assert.AreEqual(new PixelRect(x, y, width, height), ThumbnailImage.GetPixelRect(new PixelSize(w, h), new PixelSize(areaW, areaH)));
}
