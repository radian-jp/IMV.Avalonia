using Avalonia.Media.Imaging;
using IMV.Media;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Memory;

namespace IMV.Common;

public static class ImageFactoryExtensions
{
    /// <summary>
    /// アイテムから、元の大きさの画像を作成する。ZIP 内などシークできない Stream は、メモリに読み込んでから渡す。
    /// </summary>
    public static async Task<Bitmap?> CreateImageFromEntryAsync(
        this IImageFactory factory,
        ThumbnailItemViewModel item,
        CancellationToken token)
    {
        if (item.FileEntry is IRenderableFileEntry renderable)
            return await renderable.RenderAsync(null, token);

        await using var stream = await item.FileEntry!.OpenReadAsync(token);
        if (stream.CanSeek)
            return await factory.CreateImageAsync(item.DisplayName, stream, token);

        // 動画は一部しか読み取らないため、必要な位置までだけを読み込む
        if (VideoImageFactory.IsVideo(item.DisplayName))
        {
            using var buffered = new SeekableBufferedStream(stream, item.FileEntry.Length);
            return await factory.CreateImageAsync(item.DisplayName, buffered, token);
        }

        using var pool = new ArrayPoolStream(stream, (int)item.FileEntry.Length);
        return await factory.CreateImageAsync(item.DisplayName, pool, token);
    }
}
