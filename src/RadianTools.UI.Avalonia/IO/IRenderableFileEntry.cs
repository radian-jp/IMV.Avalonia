using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;

namespace RadianTools.UI.IO;

/// <summary>
/// PDF や複数ページの TIFF のページのように、画像ファイルそのものではなく、ファイルの一部から画像を作成する項目
/// </summary>
public interface IRenderableFileEntry : IFileEntry
{
    /// <summary>元のファイルのパス</summary>
    string SourcePath { get; }

    /// <summary>
    /// 別スレッドで画像を作成する。
    /// </summary>
    /// <param name="maxSize">この範囲に収まる大きさにする。null の場合は、元の大きさか、画面での表示に適した大きさ</param>
    /// <returns>作成できない場合と、キャンセルされた場合は null</returns>
    Task<Bitmap?> RenderAsync(Size? maxSize, CancellationToken token = default);
}

public static class RenderableFileEntryExtensions
{
    /// <summary>画像を作成できる項目かどうかを、名前と種類から判定する。</summary>
    public static bool CanCreate(this IImageFactory factory, IFileEntry entry)
        => entry is IRenderableFileEntry || factory.CanCreate(entry.DisplayName, out _);
}
