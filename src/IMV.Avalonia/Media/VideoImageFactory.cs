using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;
using RadianTools.UI.Logging;
using System.Diagnostics.CodeAnalysis;

namespace IMV.Media;

/// <summary>
/// 動画の1フレームを画像として取り出すファクトリ。
/// </summary>
public sealed class VideoImageFactory : IImageFactory
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".avi", ".wmv", ".mov", ".mpeg", ".mpg"
    };

    /// <summary>
    /// 動画として扱うファイルかどうか
    /// </summary>
    public static bool IsVideo(string fileName) => Extensions.Contains(Path.GetExtension(fileName));

    public bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory)
    {
        factory = IsVideo(fileName) ? this : null;
        return factory != null;
    }

    public bool ReadsPartially(string fileName) => true;

    public Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size thumbnailSize, CancellationToken cancellationToken)
        => CreateAsync(fileName, image, PixelSize.FromSize(thumbnailSize, 1), cancellationToken);

    public Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken cancellationToken)
        => CreateAsync(fileName, image, new PixelSize(int.MaxValue, int.MaxValue), cancellationToken);

    public Bitmap? CreateThumbnail(string fileName, Stream image, Size thumbnailSize)
        => CreateThumbnailAsync(fileName, image, thumbnailSize, CancellationToken.None).GetAwaiter().GetResult();

    public Bitmap? CreateImage(string fileName, Stream image)
        => CreateImageAsync(fileName, image, CancellationToken.None).GetAwaiter().GetResult();

    private static Task<Bitmap?> CreateAsync(string fileName, Stream image, PixelSize maxSize, CancellationToken token)
        => Task.Run(async () =>
        {
            if (!IsVideo(fileName))
                return null;

            try
            {
                return await VideoFrameGrabber.GrabAsync(image, maxSize, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Shared.Debug(ex.ToString());
                return null;
            }
        }, token);

    public void Dispose()
    {
    }
}
