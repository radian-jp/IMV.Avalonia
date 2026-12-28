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
}
