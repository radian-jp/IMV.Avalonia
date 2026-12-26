using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Interop;
using RadianTools.UI.Logging;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.Imaging;

/// <summary>
/// Media Foundation で動画の1フレームを画像として取り出すファクトリ。
/// </summary>
public sealed class MFImageFactory : IImageFactory
{
    private readonly static string[] _extensions =
    {
        ".mp4",
    };

    private readonly double _thumbnailPosition;

    public MFImageFactory(double thumbnailPosition = 5.0)
    {
        MediaFoundationHelper.MFStartupSimple();
        _thumbnailPosition = thumbnailPosition;
    }

    public bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory)
    {
        var ext = Path.GetExtension(fileName);
        factory = _extensions.Contains(ext, StringComparer.OrdinalIgnoreCase) ? this : null;
        return factory != null;
    }

    public Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size thumbnailSize, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return CreateThumbnail(fileName, image, thumbnailSize);
        }, cancellationToken);

    public Bitmap? CreateThumbnail(string fileName, Stream image, Size thumbnailSize)
        => CanCreate(fileName, out _) ? CreateBitmap(image, thumbnailSize) : null;

    public Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return CreateImage(fileName, image);
        }, cancellationToken);

    public Bitmap? CreateImage(string fileName, Stream image)
        => CanCreate(fileName, out _) ? CreateBitmap(image, default) : null;

    private Bitmap? CreateBitmap(Stream image, Size thumbnailSize)
    {
        try
        {
            var bitmap = MediaFoundationHelper.CreateVideoBitmap(image, _thumbnailPosition);

            if (thumbnailSize.Width <= 0 || thumbnailSize.Height <= 0)
                return bitmap;

            var scale = Math.Min(
                thumbnailSize.Width / bitmap.PixelSize.Width,
                thumbnailSize.Height / bitmap.PixelSize.Height);

            if (scale >= 1.0)
                return bitmap;

            using (bitmap)
            {
                return bitmap.CreateScaledBitmap(new PixelSize(
                    Math.Max(1, (int)Math.Round(bitmap.PixelSize.Width * scale)),
                    Math.Max(1, (int)Math.Round(bitmap.PixelSize.Height * scale))));
            }
        }
        catch (Exception ex)
        {
            Logger.Shared.Debug(ex.ToString());
            return null;
        }
    }

    public void Dispose()
    {
        Mfplat.MFShutdown();
    }
}
