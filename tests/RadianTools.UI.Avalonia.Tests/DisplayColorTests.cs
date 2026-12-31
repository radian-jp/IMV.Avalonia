using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using SkiaSharp;
using System.Buffers.Binary;
using System.Text;

namespace RadianTools.UI.Tests;

/// <summary>モニターの色のプロファイルに合わせた表示</summary>
[TestClass]
public class DisplayColorTests : TestBase
{
    private static readonly double[] _srgb = [0.43607, 0.22249, 0.01392, 0.38515, 0.71687, 0.09708, 0.14307, 0.06061, 0.71410];
    private static readonly double[] _displayP3 = [0.51512, 0.24120, -0.00105, 0.29198, 0.69225, 0.04189, 0.15710, 0.06657, 0.78407];

    #region プロファイルの作成

    /// <param name="primaries">赤、緑、青の順の XYZ</param>
    private static byte[] Profile(double[] primaries, byte[] curve)
    {
        List<(string Name, byte[] Data)> tags = [("rTRC", curve), ("gTRC", curve), ("bTRC", curve)];
        string[] names = ["rXYZ", "gXYZ", "bXYZ"];
        for (var i = 0; i < 3; i++)
            tags.Add((names[i], [.. Encoding.ASCII.GetBytes("XYZ \0\0\0\0"), .. primaries.Skip(i * 3).Take(3).SelectMany(Fixed)]));

        var profile = new List<byte>(new byte[128]);
        profile.AddRange(Int(tags.Count));
        var offset = 132 + tags.Count * 12;
        foreach (var (name, data) in tags)
        {
            profile.AddRange([.. Encoding.ASCII.GetBytes(name), .. Int(offset), .. Int(data.Length)]);
            offset += data.Length;
        }
        foreach (var (_, data) in tags)
            profile.AddRange(data);
        return [.. profile];
    }

    private static byte[] Int(int value)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(data, value);
        return data;
    }

    private static byte[] Fixed(double value) => Int((int)Math.Round(value * 65536));

    /// <summary>sRGB の階調を、式で表したもの</summary>
    private static byte[] SrgbCurve() =>
        [.. Encoding.ASCII.GetBytes("para\0\0\0\0"), 0, 3, 0, 0,
         .. Fixed(2.4), .. Fixed(1 / 1.055), .. Fixed(0.055 / 1.055), .. Fixed(1 / 12.92), .. Fixed(0.04045)];

    /// <summary>階調を、値の表で表したもの</summary>
    private static byte[] TableCurve(Func<double, double> curve, int count = 1024)
        => [.. Encoding.ASCII.GetBytes("curv\0\0\0\0"), .. Int(count),
            .. Enumerable.Range(0, count).Select(i => (int)Math.Round(curve(i / (count - 1.0)) * 65535))
                .SelectMany(x => new[] { (byte)(x >> 8), (byte)x })];

    private static byte[] GammaCurve(double gamma)
        => [.. Encoding.ASCII.GetBytes("curv\0\0\0\0"), .. Int(1), (byte)gamma, (byte)Math.Round(gamma % 1 * 256)];

    #endregion

    private static SKColor Convert(SKColorFilter filter, SKColor color)
    {
        using var bitmap = new SKBitmap(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = color, ColorFilter = filter };
        canvas.Clear();
        canvas.DrawRect(0, 0, 1, 1, paint);
        return bitmap.GetPixel(0, 0);
    }

    private static void AssertColor(SKColor expected, SKColor actual, int tolerance = 1)
    {
        foreach (var (e, a) in new[] { (expected.Red, actual.Red), (expected.Green, actual.Green), (expected.Blue, actual.Blue), (expected.Alpha, actual.Alpha) })
            Assert.IsLessThanOrEqualTo(tolerance, Math.Abs(e - a), $"{expected} と {actual}");
    }

    [TestMethod]
    [DataRow(255, 0, 0, 234, 51, 35)]
    [DataRow(0, 255, 0, 117, 251, 76)]
    [DataRow(0, 0, 255, 0, 0, 245)]
    [DataRow(255, 255, 255, 255, 255, 255)]
    [DataRow(128, 128, 128, 128, 128, 128)]
    [DataRow(0, 0, 0, 0, 0, 0)]
    public void DisplayP3の値に変換する(int r, int g, int b, int r2, int g2, int b2)
    {
        var source = new SKColor((byte)r, (byte)g, (byte)b);
        var expected = new SKColor((byte)r2, (byte)g2, (byte)b2);
        AssertColor(expected, Convert(DisplayColorFilter.Create(Profile(_displayP3, SrgbCurve()))!, source));

        // 階調を表で表したプロファイルでも同じ色になる
        var table = TableCurve(x => x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4));
        AssertColor(expected, Convert(DisplayColorFilter.Create(Profile(_displayP3, table))!, source));
    }

    [TestMethod]
    public void 階調の違いを合わせる()
    {
        // sRGB の 30 の明るさは 0.01298。2.2 乗でこの明るさになるのは 35.4
        using var filter = DisplayColorFilter.Create(Profile(_srgb, GammaCurve(2.2)))!;
        AssertColor(new SKColor(35, 35, 35), Convert(filter, new SKColor(30, 30, 30)));
    }

    [TestMethod]
    public void 半透明の色も変換し透明度は変えない()
    {
        using var filter = DisplayColorFilter.Create(Profile(_displayP3, SrgbCurve()))!;
        AssertColor(new SKColor(234, 51, 35, 128), Convert(filter, new SKColor(255, 0, 0, 128)), 2);
        Assert.AreEqual(0, Convert(filter, SKColors.Transparent).Alpha);
    }

    [TestMethod]
    public void sRGBのモニターでは変換を省く()
        => Assert.IsNull(DisplayColorFilter.Create(Profile(_srgb, SrgbCurve())));

    [TestMethod]
    public void 使えないプロファイルは決まった例外になる()
    {
        var profile = Profile(_displayP3, SrgbCurve());
        Assert.ThrowsExactly<NotSupportedException>(() => DisplayColorFilter.Create(new byte[200]));
        Assert.ThrowsExactly<InvalidDataException>(() => DisplayColorFilter.Create(Profile(new double[9], SrgbCurve())));

        // 途中で切れたもの
        for (var length = 0; length < profile.Length; length++)
        {
            try
            {
                DisplayColorFilter.Create(profile[..length]);
                Assert.Fail($"{length} バイト");
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
            {
            }
        }
    }

    private static SKBitmap Capture(Window window)
    {
        using var frame = window.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream, new PngBitmapEncoderOptions());
        return SKBitmap.Decode(stream.ToArray());
    }

    /// <summary>モニターが変わったときと、設定を切り替えたときは、ウィンドウの変換が替わる</summary>
    [TestMethod]
    public Task ウィンドウの変換を替えると表示中の画像の色も替わる() => RunOnUI(() =>
    {
        using var red = new Bitmap(new MemoryStream(Samples.Image(SKEncodedImageFormat.Png, 20, 20, SKColors.Red)));
        var image = new ColorManagedImage { Source = red, Width = 20, Height = 20 };
        var thumbnail = new ThumbnailImage { Source = red, Width = 20, Height = 20 };
        var other = new Border { Background = Brushes.Red, Width = 20, Height = 20 };
        var window = new Window
        {
            Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { image, thumbnail, other } },
            Width = 100, Height = 20, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        try
        {
            void AssertShown(SKColor expected)
            {
                using var frame = Capture(window);
                AssertColor(expected, frame.GetPixel(10, 10));
                AssertColor(expected, frame.GetPixel(30, 10));
                AssertColor(SKColors.Red, frame.GetPixel(50, 10)); // 画像以外は変えない
            }

            AssertShown(SKColors.Red);
            DisplayColor.SetFilter(window, DisplayColorFilter.Create(Profile(_displayP3, SrgbCurve())));
            AssertShown(new SKColor(234, 51, 35));
            DisplayColor.SetFilter(window, SKColorFilter.CreateBlendMode(SKColors.Blue, SKBlendMode.Src));
            AssertShown(SKColors.Blue);
            DisplayColor.SetFilter(window, null);
            AssertShown(SKColors.Red);
        }
        finally
        {
            window.Close();
        }
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(20, 10, 100, 100)]
    [DataRow(10, 20, 100, 50)]
    [DataRow(300, 200, 100, 100)]
    public Task 標準のImageと同じ大きさで配置する(int width, int height, double areaWidth, double areaHeight) => RunOnUI(() =>
    {
        using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        Control[] images = [new Image { Source = bitmap, Stretch = Stretch.Uniform }, new ColorManagedImage { Source = bitmap }];
        foreach (var image in images)
        {
            image.Measure(new Size(areaWidth, areaHeight));
            image.Arrange(new Rect(0, 0, areaWidth, areaHeight));
        }
        Assert.AreEqual(images[0].DesiredSize, images[1].DesiredSize);
        Assert.AreEqual(images[0].Bounds, images[1].Bounds);
        return Task.CompletedTask;
    });
}
