using Avalonia;
using Avalonia.Media.Imaging;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.Imaging;

public sealed class ImageFactoryGroup : IImageFactory
{
    private readonly IReadOnlyList<IImageFactory> _factories;

    public ImageFactoryGroup(params IReadOnlyList<IImageFactory> factories)
    {
        if (factories.Count == 0)
            throw new ArgumentException("factories is empty.");

        _factories = factories.ToArray();
    }

    public bool CanCreate(string fileName, [NotNullWhen(true)] out IImageFactory? factory)
    { 
        foreach (var tmpFactory in _factories)
        {
            if (tmpFactory.CanCreate(fileName, out factory))
                return true;
        }

        factory = null;
        return false;
    }

    public bool ReadsPartially(string fileName)
        => CanCreate(fileName, out var factory) && factory.ReadsPartially(fileName);

    public Bitmap? CreateImage(string fileName, Stream image)
    {
        if (!CanCreate(fileName, out var factory))
            return null;

        return factory.CreateImage(fileName, image);
    }

    public async Task<Bitmap?> CreateImageAsync(
        string fileName,
        Stream image,
        CancellationToken cancellationToken)
    {
        if (!CanCreate(fileName, out var factory))
            return null;

        var imgSrc = await factory.CreateImageAsync(fileName, image, cancellationToken);
        return imgSrc;
    }

    public Bitmap? CreateThumbnail(
        string fileName,
        Stream image,
        Size thumbnailSize)
    {
        if (!CanCreate(fileName, out var factory))
            return null;

        return factory.CreateThumbnail(fileName, image, thumbnailSize);
    }

    public async Task<Bitmap?> CreateThumbnailAsync(
        string fileName,
        Stream image,
        Size thumbnailSize,
        CancellationToken cancellationToken)
    {
        if (!CanCreate(fileName, out var factory))
            return null;

        var imgSrc = await factory.CreateThumbnailAsync(fileName, image, thumbnailSize, cancellationToken);
        return imgSrc;
    }

    public void Dispose()
    {
    }
}
