using Avalonia.Media.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.Memory;

namespace RadianTools.UI.Imaging;

public static class ImageFactoryExtensions
{
    /// <summary>
    /// ファイルから、元の大きさの画像を作成する。ZIP 内などシークできない Stream は、メモリに読み込んでから渡す。
    /// </summary>
    public static async Task<Bitmap?> CreateImageFromEntryAsync(
        this IImageFactory factory,
        IFileEntry entry,
        CancellationToken token)
    {
        if (entry is IRenderableFileEntry renderable)
            return await renderable.RenderAsync(null, token);

        await using var stream = await entry.OpenReadAsync(token);
        if (stream.CanSeek)
            return await factory.CreateImageAsync(entry.DisplayName, stream, token);

        // 一部しか読み取らない場合は、必要な位置までだけを読み込む
        if (factory.ReadsPartially(entry.DisplayName))
        {
            using var buffered = new SeekableBufferedStream(stream, entry.Length);
            return await factory.CreateImageAsync(entry.DisplayName, buffered, token);
        }

        using var pool = new ArrayPoolStream(stream, (int)entry.Length);
        return await factory.CreateImageAsync(entry.DisplayName, pool, token);
    }
}
