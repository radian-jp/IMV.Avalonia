using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace RadianTools.UI.Imaging;

/// <summary>
/// 画像の回転
/// </summary>
public static class BitmapRotator
{
    /// <summary>
    /// 画像を回した、新しい画像を作る。画素の大きさは変えず、回した結果の全体が収まる大きさにする。余白は透明になる。
    /// </summary>
    /// <param name="degrees">角度（時計回り、度）</param>
    public static WriteableBitmap Rotate(Bitmap source, double degrees)
    {
        var size = source.PixelSize;
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        var result = new WriteableBitmap(
            new PixelSize(
                GetLength(size.Width * cos, size.Height * sin),
                GetLength(size.Width * sin, size.Height * cos)),
            source.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);

        using var pixels = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var buffer = new LockedFramebuffer(
            pixels.GetPixels(), size, pixels.RowBytes, source.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul, null))
        {
            source.CopyPixels(buffer);
        }
        pixels.SetImmutable();

        using var image = SKImage.FromBitmap(pixels);
        using var target = result.Lock();
        using var surface = SKSurface.Create(
            new SKImageInfo(target.Size.Width, target.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul),
            target.Address, target.RowBytes);
        using var paint = new SKPaint { IsAntialias = true };

        // 90 度ごとの角度では、画素をそのまま並べ替える
        var sampling = Math.IEEERemainder(degrees, 90) == 0
            ? new SKSamplingOptions(SKFilterMode.Nearest)
            : new SKSamplingOptions(SKCubicResampler.CatmullRom);
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Translate(target.Size.Width / 2f, target.Size.Height / 2f);
        surface.Canvas.RotateDegrees((float)Math.IEEERemainder(degrees, 360));
        surface.Canvas.DrawImage(image, -size.Width / 2f, -size.Height / 2f, sampling, paint);
        surface.Canvas.Flush();
        return result;
    }

    /// <summary>計算の誤差で、1画素大きくならないようにする</summary>
    private static int GetLength(double a, double b) => (int)Math.Ceiling(Math.Abs(a) + Math.Abs(b) - 0.001);
}
