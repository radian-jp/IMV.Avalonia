using Avalonia;
using RadianTools.UI.Imaging;
using SkiaSharp;

namespace RadianTools.UI.Tests;

/// <summary>画像の展開</summary>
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

    /// <summary>画像に付いているプロファイル（ICC）に合わせて、色を sRGB に直す</summary>
    [TestMethod]
    [DataRow("a.png", SKEncodedImageFormat.Png)]
    [DataRow("a.jpg", SKEncodedImageFormat.Jpeg)]
    [DataRow("a.webp", SKEncodedImageFormat.Webp)]
    public void DisplayP3の画像の色を直す(string name, SKEncodedImageFormat format)
    {
        using var colorSpace = Samples.DisplayP3();
        var data = Samples.Image(format, 80, 40, new SKColor(200, 50, 50), colorSpace);
        using var factory = new RsImageFactory();

        // Display P3 と sRGB の定義から計算した値
        var expected = new SKColor(218, 24, 40);
        using var image = factory.CreateImage(name, new MemoryStream(data));
        Samples.AssertColor(expected, image!.GetPixel(40, 20), 3);
        using var thumbnail = factory.CreateThumbnail(name, new MemoryStream(data), new Size(20, 20));
        Samples.AssertColor(expected, thumbnail!.GetPixel(10, 5), 3);
    }

    /// <summary>部品が入っていない PC では、DLL を読み込めず、画像をすべて表示できなくなる</summary>
    [TestMethod]
    [DataRow("rsimage.dll")]
    [DataRow("dav1d.dll")]
    public void 画像の展開用のDLLはVisualCppの部品を必要としない(string name)
    {
        var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name));
        Assert.AreEqual(-1, data.AsSpan().IndexOf("VCRUNTIME140"u8));
        Assert.AreEqual(-1, data.AsSpan().IndexOf("MSVCP140"u8));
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
    public void DDSを展開する()
    {
        var color = new SKColor(255, 0, 0);
        using var factory = new RsImageFactory();
        using var image = factory.CreateImage("a.dds", new MemoryStream(Samples.Dds(16, 8, color)));
        Assert.AreEqual(new PixelSize(16, 8), image?.PixelSize);
        Samples.AssertColor(color, image!.GetPixel(8, 4));
    }

    [TestMethod]
    public void AVIFを展開する()
    {
        using var factory = new RsImageFactory();
        using var image = factory.CreateImage("a.avif", new MemoryStream(Samples.Avif()));
        Assert.IsNotNull(image);
        Assert.AreEqual(64 * 32, image.PixelSize.Width * image.PixelSize.Height);

        using var thumbnail = factory.CreateThumbnail("a.avif", new MemoryStream(Samples.Avif()), new Size(16, 16));
        Assert.AreEqual(16, Math.Max(thumbnail!.PixelSize.Width, thumbnail.PixelSize.Height));
    }

    [TestMethod]
    public void 展開すると512MBを超える画像も開き1GBを超える画像は開かない()
    {
        using var factory = new RsImageFactory();
        using var thumbnail = factory.CreateThumbnail("a.png", new MemoryStream(Samples.LargePng(12000, 12000)), new Size(100, 100));
        Assert.AreEqual(new PixelSize(100, 100), thumbnail?.PixelSize);

        Assert.IsNull(factory.CreateThumbnail("a.png", new MemoryStream(Samples.LargePng(17000, 17000, writePixels: false)), new Size(100, 100)));
    }

    [TestMethod]
    public void 展開した画像の上限を変更する()
    {
        using var factory = new RsImageFactory();
        var data = Samples.LargePng(600, 600);
        try
        {
            RsImageFactory.MaxImageBytes = 1024 * 1024;
            Assert.IsNull(factory.CreateImage("a.png", new MemoryStream(data)));
            RsImageFactory.MaxImageBytes = 2 * 1024 * 1024;
            using var image = factory.CreateImage("a.png", new MemoryStream(data));
            Assert.AreEqual(new PixelSize(600, 600), image?.PixelSize);
        }
        finally
        {
            RsImageFactory.MaxImageBytes = RsImageFactory.DefaultMaxImageBytes;
        }
    }

    [TestMethod]
    public void 展開できない画像()
    {
        using var factory = new RsImageFactory();
        Assert.IsNull(factory.CreateImage("a.png", new MemoryStream([1, 2, 3])));
        Assert.IsNull(factory.CreateImage("a.png", new MemoryStream([])));
        Assert.IsFalse(factory.CanCreate("a.txt", out _));
    }
}
