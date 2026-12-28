namespace RadianTools.UI.IO;

using System.IO;
using System.Threading;
using System.Threading.Tasks;

public enum FileSourceKind
{
    Directory,
    ZipArchive,
    ZipArchiveDirectory,

    /// <summary>PDF や、複数ページの TIFF（ZIP の中のものを含む）</summary>
    Document,

    /// <summary>スマートフォンなど、ドライブとして見えない機器の中のフォルダ</summary>
    Portable
}

public interface IFileEntry
{
    string DisplayName { get; }
    string LogicalPath { get; }
    long Length { get; }

    /// <summary>更新日時。ZIP内や、PDFなどのページの場合は、元のファイルの更新日時</summary>
    DateTime LastWriteTimeUtc { get; }

    Task<Stream> OpenReadAsync(CancellationToken token = default);
}

public static class FileEntryExtensions
{
    public static async Task<byte[]?> ReadAllBytesAsync(
        this IFileEntry entry,
        CancellationToken token = default)
    {
        try
        {
            await using var stream = await entry.OpenReadAsync(token).ConfigureAwait(false);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, token).ConfigureAwait(false);
            return ms.ToArray();
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public static int ReadHeader(
        this IFileEntry entry,
        Span<byte> buffer)
    { 
        using var stream = entry.OpenReadAsync().ConfigureAwait(false).GetAwaiter().GetResult();
        return stream.Read(buffer);
    }
}