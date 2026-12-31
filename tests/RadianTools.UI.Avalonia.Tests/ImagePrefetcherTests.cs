using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.Tests;

/// <summary>画像の先読み</summary>
[TestClass]
public class ImagePrefetcherTests : TestBase
{
    /// <summary>10×10（400 バイト）の画像を作るファクトリ。<see cref="Gate"/> を設定すると、終わらせるまで待つ</summary>
    private sealed class FakeFactory : IImageFactory
    {
        public List<string> Loads { get; } = [];
        public TaskCompletionSource? Gate { get; set; }
        public int Active { get; private set; }
        public int MaxActive { get; private set; }

        public bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory)
        {
            factory = fileName.EndsWith(".txt") ? null : this;
            return factory != null;
        }

        public async Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken token)
        {
            Loads.Add(fileName);
            MaxActive = Math.Max(MaxActive, ++Active);
            if (Gate is { } gate)
                await gate.Task;
            Active--;
            return new WriteableBitmap(new PixelSize(10, 10), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        }

        public Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size size, CancellationToken token) => throw new NotSupportedException();
        public Bitmap? CreateThumbnail(string fileName, Stream image, Size size) => throw new NotSupportedException();
        public Bitmap? CreateImage(string fileName, Stream image) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private readonly FakeFactory _factory = new();

    private IFileEntry[] Entries(params string[] names)
        => [.. names.Select(x => new DirectoryFileEntry(WriteFile(x, [1])))];

    private static void AssertDisposed(LoadedImage image)
        => Assert.Throws<ObjectDisposedException>(() => image.Bitmap.Size);

    private void AssertLoads(params string[] names) => CollectionAssert.AreEqual(names, _factory.Loads);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Assert.IsTrue(condition());
    }

    [TestMethod]
    public Task 先読みした画像は読み込み直さずに取り出せる() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 10000);
        var e = Entries("a", "b", "c");
        await prefetcher.StartAsync(e[..2]);
        AssertLoads("a", "b");

        Assert.AreSame(e[1], (await prefetcher.GetAsync(e[1], default))?.Entry);
        AssertLoads("a", "b");
        await prefetcher.GetAsync(e[2], default);
        AssertLoads("a", "b", "c");
    });

    [TestMethod]
    public Task 先読み中の画像は終わるのを待ち二重に読み込まない() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 10000);
        var e = Entries("a", "b");
        _factory.Gate = new();
        var start = prefetcher.StartAsync(e);
        await WaitUntil(() => _factory.Active == 1);

        prefetcher.Keep(e);
        var get = prefetcher.GetAsync(e[0], default);
        _factory.Gate.SetResult();
        Assert.IsNotNull(await get);
        await start;
        AssertLoads("a");
    });

    [TestMethod]
    public Task 先読みは同時に1枚だけ行い止めた後は続けない() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 10000);
        var e = Entries("a", "b", "c", "d");
        _factory.Gate = new();
        var first = prefetcher.StartAsync(e[..2]);
        await WaitUntil(() => _factory.Active == 1);
        var second = prefetcher.StartAsync(e[2..3]);
        var third = prefetcher.StartAsync(e[3..]);
        _factory.Gate.SetResult();
        await Task.WhenAll(first, second, third);

        AssertLoads("a", "d");
        Assert.AreEqual(1, _factory.MaxActive);
    });

    [TestMethod]
    public Task 上限を超える分は読み込まない() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 1000);
        var e = Entries("a", "b", "c", "d");
        await prefetcher.StartAsync(e);
        AssertLoads("a", "b");
        await prefetcher.StartAsync(e);
        AssertLoads("a", "b");
    });

    [TestMethod]
    public Task 上限を下げると優先順位の低い画像を破棄し0なら先読みしない() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 1000);
        var e = Entries("a", "b");
        await prefetcher.StartAsync(e);
        prefetcher.MaxBytes = 500;
        var a = (await prefetcher.GetAsync(e[0], default))!;
        AssertLoads("a", "b");
        await prefetcher.GetAsync(e[1], default);
        AssertLoads("a", "b", "b");

        prefetcher.MaxBytes = 0;
        await prefetcher.StartAsync(e);
        AssertLoads("a", "b", "b");
        prefetcher.Return(a);
        AssertDisposed(a);
    });

    [TestMethod]
    public Task 返した画像は残す項目なら使い回しそれ以外は破棄する() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 1000);
        var e = Entries("a", "b", "c", "d");
        var a = (await prefetcher.GetAsync(e[0], default))!;
        var b = (await prefetcher.GetAsync(e[1], default))!;
        prefetcher.Keep([e[2], e[3], e[0]]);
        prefetcher.Return(b);
        AssertDisposed(b);
        prefetcher.Return(a);
        Assert.AreEqual(new Size(10, 10), a.Bitmap.Size);

        // 優先順位の高いものを読み込むために、低いものを破棄する
        await prefetcher.StartAsync([e[2], e[3], e[0]]);
        AssertLoads("a", "b", "c", "d");
        AssertDisposed(a);
    });

    [TestMethod]
    public Task 先読みした後に書き換えられたファイルは読み込み直す() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 10000);
        var e = Entries("a");
        await prefetcher.StartAsync(e);
        File.SetLastWriteTimeUtc(e[0].LogicalPath, new DateTime(2020, 1, 1));
        Assert.IsNotNull(await prefetcher.GetAsync(e[0], default));
        AssertLoads("a", "a");
    });

    [TestMethod]
    public Task 画像でないものとアニメーションと除外したものは先読みしない() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 10000) { CanPrefetch = x => x.DisplayName != "c" };
        await prefetcher.StartAsync(Entries("a.txt", "b.gif", "c", "d"));
        AssertLoads("d");
    });

    [TestMethod]
    public Task 破棄した後は読み込み中の画像も残さない() => RunOnUI(async () =>
    {
        var prefetcher = new ImagePrefetcher(_factory, 10000);
        var e = Entries("a", "b", "c");
        var shown = (await prefetcher.GetAsync(e[2], default))!;
        _factory.Gate = new();
        var start = prefetcher.StartAsync(e);
        await WaitUntil(() => _factory.Active == 1);
        prefetcher.Dispose();
        _factory.Gate.SetResult();
        await start;
        AssertLoads("c", "a");

        prefetcher.Return(shown);
        AssertDisposed(shown);
    });

    [TestMethod]
    public Task 表示するコントロールは画像を先読みから取り出し終わったら返す() => RunOnUI(async () =>
    {
        using var prefetcher = new ImagePrefetcher(_factory, 10000);
        var viewer = new MediaViewerControl { Prefetcher = prefetcher };
        var e = Entries("a", "b");
        await viewer.ShowAsync(e[0]);
        await prefetcher.StartAsync(e[1..]);
        AssertLoads("a", "b");

        prefetcher.Keep(e);
        await viewer.ShowAsync(e[1]);
        await viewer.ShowAsync(e[0]);
        AssertLoads("a", "b");
        Assert.AreEqual(new Size(10, 10), viewer.FindControl<ColorManagedImage>("PART_Image")!.Source?.Size);
    });
}
