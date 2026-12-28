using Avalonia;
using Avalonia.Media.Imaging;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.Imaging;

public interface IImageFactory : IDisposable
{
    bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory);
    Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size thumbnailSize, CancellationToken cancellationToken);
    Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken cancellationToken);
    Bitmap? CreateThumbnail(string fileName, Stream image, Size thumbnailSize);
    Bitmap? CreateImage(string fileName, Stream image);

    /// <summary>
    /// 動画のように、ファイルの一部だけを読み取る形式かどうか。true の場合は、全体をメモリに読み込まずに Stream を渡す。
    /// </summary>
    bool ReadsPartially(string fileName) => false;
}
