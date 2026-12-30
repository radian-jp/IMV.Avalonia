using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;
using SkiaSharp;

namespace RadianTools.UI.Tests;

/// <summary>画像の回転</summary>
[TestClass]
public class BitmapRotatorTests : TestBase
{
    /// <summary>左上の画素だけが青い、赤い画像</summary>
    private static Bitmap Create(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Red);
        bitmap.SetPixel(0, 0, SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new Bitmap(data.AsStream());
    }

    [TestMethod]
    public Task 九十度ごとでは画素が変わらない() => RunOnUI(() =>
    {
        using var source = Create(31, 20);
        foreach (var (degrees, size, x, y) in new[]
        {
            (90.0, new PixelSize(20, 31), 19, 0),
            (180, new PixelSize(31, 20), 30, 19),
            (-90, new PixelSize(20, 31), 0, 30),
            (450, new PixelSize(20, 31), 19, 0),
            (360, new PixelSize(31, 20), 0, 0),
        })
        {
            using var result = BitmapRotator.Rotate(source, degrees);
            Assert.AreEqual(size, result.PixelSize);
            for (var py = 0; py < size.Height; py++)
            {
                for (var px = 0; px < size.Width; px++)
                    Samples.AssertColor((px, py) == (x, y) ? SKColors.Blue : SKColors.Red, result.GetPixel(px, py));
            }
        }
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task 傾けた全体が収まり余白は透明になる() => RunOnUI(() =>
    {
        using var source = Create(300, 400);
        using var result = BitmapRotator.Rotate(source, 30);
        Assert.AreEqual(new PixelSize(460, 497), result.PixelSize);
        Assert.AreEqual(0, result.GetPixel(0, 0).Alpha);
        Assert.AreEqual(0, result.GetPixel(459, 496).Alpha);
        Samples.AssertColor(SKColors.Red, result.GetPixel(230, 248));

        // 時計回りなので、左上の角は上の辺に、右上の角は右の辺に来る
        Samples.AssertColor(SKColors.Red, result.GetPixel(202, 6));
        Samples.AssertColor(SKColors.Red, result.GetPixel(454, 151));
        return Task.CompletedTask;
    });
}
