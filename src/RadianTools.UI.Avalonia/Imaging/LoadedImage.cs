using Avalonia.Media.Imaging;
using RadianTools.UI.IO;

namespace RadianTools.UI.Imaging;

/// <summary>
/// ファイルから読み込んだ、元の大きさの画像
/// </summary>
public sealed class LoadedImage : IDisposable
{
    private readonly DateTime _fileTime;

    public IFileEntry Entry { get; }
    public Bitmap Bitmap { get; }

    /// <summary>画素のメモリ使用量</summary>
    public long ByteCount { get; }

    private LoadedImage(IFileEntry entry, Bitmap bitmap, DateTime fileTime)
    {
        Entry = entry;
        Bitmap = bitmap;
        ByteCount = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
        _fileTime = fileTime;
    }

    /// <returns>読み込めない場合と、キャンセルされた場合は null</returns>
    public static async Task<LoadedImage?> LoadAsync(IImageFactory factory, IFileEntry entry, CancellationToken token)
    {
        var time = await GetFileTimeAsync(entry);
        var bitmap = await factory.CreateImageFromEntryAsync(entry, token);
        return bitmap == null ? null : new LoadedImage(entry, bitmap, time);
    }

    /// <summary>
    /// 読み込んだ後に、ファイルが書き換えられたり削除されたりしていないかを調べる。ZIP の中などは調べず、true を返す。
    /// </summary>
    public async Task<bool> IsCurrentAsync() => _fileTime == await GetFileTimeAsync(Entry);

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
