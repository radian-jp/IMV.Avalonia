using Avalonia;
using IMV.Media;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using SkiaSharp;

namespace IMV.Tests;

/// <summary>画像の展開と、アニメーションの再生</summary>
[TestClass]
public class ImageTests : TestBase
{
    [TestMethod]
    [DataRow("a.png", SKEncodedImageFormat.Png)]
    [DataRow("a.JPG", SKEncodedImageFormat.Jpeg)]
    [DataRow("a.webp", SKEncodedImageFormat.Webp)]
    public void 画像の展開と縮小(string name, SKEncodedImageFormat format)
    {
        var color = new SKColor(200, 100, 50);
        var data = Samples.Image(format, 80, 40, color);
        using var factory = new RsImageFactory();

        using var image = factory.CreateImage(name, new MemoryStream(data));
        Assert.AreEqual(new PixelSize(80, 40), image?.PixelSize);
        Samples.AssertColor(color, image!.GetPixel(40, 20), 3);

        using var thumbnail = factory.CreateThumbnail(name, new MemoryStream(data), new Size(20, 20));
        Assert.AreEqual(new PixelSize(20, 10), thumbnail?.PixelSize);
        Samples.AssertColor(color, thumbnail!.GetPixel(10, 5), 3);
    }

    [TestMethod]
    public void 向き情報に合わせて回転する()
    {
        var data = Samples.JpegWithOrientation(80, 40, SKColors.Gray, orientation: 6);
        using var factory = new RsImageFactory();
        using var image = factory.CreateImage("a.jpg", new MemoryStream(data));
        Assert.AreEqual(new PixelSize(40, 80), image?.PixelSize);
    }

    [TestMethod]
    public void 展開できない画像()
    {
        using var factory = new RsImageFactory();
        Assert.IsNull(factory.CreateImage("a.png", new MemoryStream([1, 2, 3])));
        Assert.IsNull(factory.CreateImage("a.png", new MemoryStream([])));
        Assert.IsFalse(factory.CanCreate("a.txt", out _));
    }

    private Task<bool> MayBeAnimationAsync(string name, byte[] data)
        => AnimationPlayback.MayBeAnimationAsync(name, new DirectoryFileEntry(WriteFile(name, data)), CancellationToken.None);

    [TestMethod]
    public async Task アニメーションの判定()
    {
        var still = Samples.Image(SKEncodedImageFormat.Webp, 10, 10, SKColors.Red);
        var animated = Samples.AnimatedWebp(100, SKColors.Red, SKColors.Blue);

        Assert.IsTrue(await MayBeAnimationAsync("a.WebP", animated));
        Assert.IsFalse(await MayBeAnimationAsync("b.webp", still));
        Assert.IsFalse(await MayBeAnimationAsync("c.webp", [1, 2, 3]));
        Assert.IsFalse(await MayBeAnimationAsync("d.png", animated));

        Assert.IsNull(await AnimationPlayback.OpenAsync(still, CancellationToken.None));
        Assert.IsNull(await AnimationPlayback.OpenAsync(Samples.Gif((0, 0, 10, 10, 0, 10, 1)), CancellationToken.None));
        Assert.IsNull(await AnimationPlayback.OpenAsync([1, 2, 3], CancellationToken.None));
    }

    /// <summary>一時停止したまま、指定した位置のフレームを表示する。</summary>
    private static async Task SeekAsync(AnimationPlayback playback, double position)
    {
        var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnUpdated() => updated.TrySetResult();
        playback.FrameUpdated += OnUpdated;
        playback.Position = position;
        await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        playback.FrameUpdated -= OnUpdated;
    }

    [TestMethod]
    public async Task WebPのフレームを順不同に表示する()
    {
        SKColor[] colors = [SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.White];
        using var playback = await AnimationPlayback.OpenAsync(Samples.AnimatedWebp(200, colors), CancellationToken.None);
        Assert.IsNotNull(playback);
        Assert.AreEqual(TimeSpan.FromMilliseconds(800), playback.Duration);
        Samples.AssertColor(colors[0], playback.Bitmap.GetPixel(5, 5));

        playback.Pause();
        playback.Play();
        foreach (var index in new[] { 2, 1, 3, 0 })
        {
            await SeekAsync(playback, (index + 0.5) / colors.Length);
            Samples.AssertColor(colors[index], playback.Bitmap.GetPixel(5, 5));
        }
    }

    [TestMethod]
    public async Task GIFの直前に戻すフレーム()
    {
        // 赤の上に、左上だけの青（表示後に戻す）、右下だけの緑を重ねる
        var data = Samples.Gif((0, 0, 10, 10, 0, 20, 1), (0, 0, 4, 4, 2, 20, 3), (6, 6, 4, 4, 1, 20, 1));
        using var playback = await AnimationPlayback.OpenAsync(data, CancellationToken.None);
        Assert.IsNotNull(playback);

        playback.Pause();
        playback.Play();
        await SeekAsync(playback, 0.5);
        Samples.AssertColor(SKColors.Blue, playback.Bitmap.GetPixel(1, 1));
        Samples.AssertColor(SKColors.Red, playback.Bitmap.GetPixel(8, 8));

        await SeekAsync(playback, 0.9);
        Samples.AssertColor(SKColors.Red, playback.Bitmap.GetPixel(1, 1));
        Samples.AssertColor(SKColors.Lime, playback.Bitmap.GetPixel(8, 8));
    }

    [TestMethod]
    public async Task 間隔が短すぎる場合は100ミリ秒にする()
    {
        var data = Samples.Gif((0, 0, 10, 10, 0, 0, 1), (0, 0, 10, 10, 1, 1, 1), (0, 0, 10, 10, 2, 2, 1));
        using var playback = await AnimationPlayback.OpenAsync(data, CancellationToken.None);
        Assert.AreEqual(TimeSpan.FromMilliseconds(100 + 100 + 20), playback?.Duration);
    }
}
