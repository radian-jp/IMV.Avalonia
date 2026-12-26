using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;

namespace RadianTools.UI.IO;

/// <summary>
/// PDF のページのように、画像ファイルではなく、描画して画像にする項目
/// </summary>
public interface IRenderableFileEntry : IFileEntry
{
    /// <summary>元のファイルのパス</summary>
    string SourcePath { get; }

    /// <summary>
    /// 別スレッドで描画する。
    /// </summary>
    /// <param name="maxSize">この範囲に収まる大きさで描画する。null の場合は、画面での表示に適した大きさ</param>
    /// <returns>描画できない場合と、キャンセルされた場合は null</returns>
    Task<Bitmap?> RenderAsync(Size? maxSize, CancellationToken token = default);
}

public static class RenderableFileEntryExtensions
{
    /// <summary>画像を作成できる項目かどうかを、名前と種類から判定する。</summary>
    public static bool CanCreate(this IImageFactory factory, IFileEntry entry)
        => entry is IRenderableFileEntry || factory.CanCreate(entry.DisplayName, out _);
}
