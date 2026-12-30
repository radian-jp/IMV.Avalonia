using Avalonia.Media.Imaging;
using RadianTools.UI.IO;

namespace RadianTools.UI.Imaging;

/// <summary>
/// ファイルから読み込んだ、元の大きさの画像
/// </summary>
public sealed class LoadedImage : IDisposable
{
    private readonly DateTime _fileTime;

    /// <summary>PDF のページなどを描画したときの解像度。それ以外の画像では 0</summary>
    private readonly int _viewDpi;

    public IFileEntry Entry { get; }
    public Bitmap Bitmap { get; }

    /// <summary>画素のメモリ使用量</summary>
    public long ByteCount { get; }

    private LoadedImage(IFileEntry entry, Bitmap bitmap, DateTime fileTime, int viewDpi)
    {
        Entry = entry;
        Bitmap = bitmap;
        ByteCount = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
        _fileTime = fileTime;
        _viewDpi = viewDpi;
    }

    /// <returns>読み込めない場合と、キャンセルされた場合は null</returns>
    public static async Task<LoadedImage?> LoadAsync(IImageFactory factory, IFileEntry entry, CancellationToken token)
    {
        var time = await GetFileTimeAsync(entry);
        var viewDpi = GetViewDpi(entry);
        var bitmap = await factory.CreateImageFromEntryAsync(entry, token);
        return bitmap == null ? null : new LoadedImage(entry, bitmap, time, viewDpi);
    }

    private static int GetViewDpi(IFileEntry entry) => entry is IRenderableFileEntry ? PagedDocument.ViewDpi : 0;

    /// <summary>
    /// 読み込んだ後に、ファイルが書き換えられたり削除されたり、PDF の解像度が変えられたりしていないかを調べる。
    /// ZIP の中などのファイルは、書き換えられていないとみなす。
    /// </summary>
    public async Task<bool> IsCurrentAsync()
        => _viewDpi == GetViewDpi(Entry) && _fileTime == await GetFileTimeAsync(Entry);

    // ネットワークドライブなどでは時間がかかるため、別スレッドで調べる。ファイルがない場合は例外にならず、決まった日時になる
    private static Task<DateTime> GetFileTimeAsync(IFileEntry entry) => Task.Run(() =>
    {
        try
        {
            return File.GetLastWriteTimeUtc(entry.LogicalPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    });

    public void Dispose() => Bitmap.Dispose();
}
