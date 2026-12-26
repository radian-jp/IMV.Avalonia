using Avalonia;
using Avalonia.Media.Imaging;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace RadianTools.UI.Imaging;

public interface IImageFactory : IDisposable
{
    bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory);
    Task<Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Size thumbnailSize, CancellationToken cancellationToken);
    Task<Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken cancellationToken);
    Bitmap? CreateThumbnail(string fileName, Stream image, Size thumbnailSize);
    Bitmap? CreateImage(string fileName, Stream image);
}
