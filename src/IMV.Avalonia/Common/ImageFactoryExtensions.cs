using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Memory;

namespace IMV.Common;

public static class ImageFactoryExtensions
{
    /// <summary>
    /// アイテムの Stream から画像を作成する。ZIP 内などシークできない Stream は、メモリに読み込んでから渡す。
    /// </summary>
    public static async Task<Bitmap?> CreateImageFromEntryStreamAsync(
        this IImageFactory factory,
        ThumbnailItemViewModel item,
        Stream stream,
        CancellationToken token)
    {
        if (stream.CanSeek)
            return await factory.CreateImageAsync(item.DisplayName, stream, token);

        using var pool = new ArrayPoolStream(stream, (int)item.FileEntry!.Length);
        return await factory.CreateImageAsync(item.DisplayName, pool, token);
    }
}
