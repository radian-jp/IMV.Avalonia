using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Logging;
using RadianTools.UI.Memory;
using System.Diagnostics.CodeAnalysis;
using static RadianTools.UI.Imaging.RsImage;

namespace RadianTools.UI.Imaging;

/// <summary>
/// rsimage.dll で画像をデコードするファクトリ。
/// </summary>
public sealed class RsImageFactory : IImageFactory
{
    private readonly static string[] _extensions =
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".gif",
        ".bmp",
        ".tif",
        ".tiff",
        ".webp",
        ".dds",
        ".avif",
    };

    public bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory)
    {
        var ext = Path.GetExtension(fileName);
        factory = _extensions.Contains(ext, StringComparer.OrdinalIgnoreCase) ? this : null;
        return factory != null;
    }

    public Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size thumbnailSize, CancellationToken cancellationToken)
        => Task.Run(() => Create(fileName, image, thumbnailSize, cancellationToken), cancellationToken);

    public Bitmap? CreateThumbnail(string fileName, Stream image, Size thumbnailSize)
        => Create(fileName, image, thumbnailSize, CancellationToken.None);

    public Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken cancellationToken)
        => Task.Run(() => Create(fileName, image, null, cancellationToken), cancellationToken);

    public Bitmap? CreateImage(string fileName, Stream image)
        => Create(fileName, image, null, CancellationToken.None);

    /// <summary>
    /// 画像をデコードして Bitmap を作成する。
    /// </summary>
    /// <param name="size">縮小後のサイズ。null の場合は元のサイズ</param>
    private Bitmap? Create(string fileName, Stream image, Size? size, CancellationToken token)
    {
        try
        {
            if (!CanCreate(fileName, out _))
                return null;

            token.ThrowIfCancellationRequested();

            var decoded = Decode(image, size);
            if (decoded == null)
                return null;

            try
            {
                token.ThrowIfCancellationRequested();
                return CreateBitmap(decoded.Value);
            }
            finally
            {
                rsimage_free(decoded.Value.image_data);
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Logger.Shared.Debug(ex.ToString());
            return null;
        }
    }

    private static unsafe RSIDecodedImage? Decode(Stream image, Size? size)
    {
        var decoded = new RSIDecodedImage();
        using var array = new ArrayPoolStream(image, (int)image.Length);

        fixed (byte* pImage = array.Span)
        {
            var result = size is { } s
                ? rsimage_generic_decode_resize_memory(
                    (IntPtr)pImage,
                    (uint)image.Length,
                    (uint)s.Width,
                    (uint)s.Height,
                    RSIResizeFilter.Triangle,
                    RSIPixelFormat.BGRA,
                    IntPtr.Zero,
                    ref decoded)
                : rsimage_generic_decode_memory(
                    (IntPtr)pImage,
                    (uint)image.Length,
                    RSIPixelFormat.BGRA,
                    IntPtr.Zero,
                    ref decoded);

            if (result != RSIDecodeResult.Ok)
            {
                Logger.Shared.Debug($"RsImage decode error: {result}");
                return null;
            }
        }

        return decoded;
    }

    /// <summary>
    /// 展開した画像から Bitmap を作成する。
    /// </summary>
    internal static Bitmap CreateBitmap(RSIDecodedImage decoded)
    {
        if (decoded.width == 0 || decoded.height == 0)
            throw new InvalidOperationException("Invalid image size.");

        // 画素はコピーされるため、呼び出し後に image_data を解放してよい
        return new Bitmap(
            PixelFormat.Bgra8888,
            AlphaFormat.Unpremul,
            decoded.image_data,
            new PixelSize((int)decoded.width, (int)decoded.height),
            new Vector(96, 96),
            (int)decoded.width * 4);
    }

    public void Dispose()
    {
    }
}
