using Avalonia.Media.Imaging;
using RadianTools.UI.IO;

namespace RadianTools.UI.Imaging;

public static class ImageFactoryExtensions
{
    /// <summary>
    /// ファイルから、元の大きさの画像を作成する。ファイルは、画像を作成する処理が必要な所だけを読み込む。
    /// </summary>
    public static async Task<Bitmap?> CreateImageFromEntryAsync(
        this IImageFactory factory,
        IFileEntry entry,
        CancellationToken token)
    {
        if (entry is IRenderableFileEntry renderable)
            return await renderable.RenderAsync(null, token);

        await using var stream = await entry.OpenSeekableAsync(token: token);
        return await factory.CreateImageAsync(entry.DisplayName, stream, token);
    }
}
