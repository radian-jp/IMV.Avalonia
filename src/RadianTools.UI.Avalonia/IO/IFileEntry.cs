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

    /// <summary>並べ替えに使う更新日時。一覧を作ったときの値で、ZIP の中では、中のファイルの日時になる</summary>
    DateTime ListedTimeUtc => LastWriteTimeUtc;

    /// <summary>並べ替えに使うサイズ。一覧を作ったときの値</summary>
    long ListedLength => Length;

    Task<Stream> OpenReadAsync(CancellationToken token = default);
}

public static class FileEntryExtensions
{
    /// <summary>
    /// ファイルがなくなっているかどうかを調べる。ZIP の中などの場合は、元のファイルを調べる。機器の中のファイルは、いつもあるとみなす
    /// </summary>
    public static bool IsMissing(this IFileEntry entry) => entry switch
    {
        IRenderableFileEntry page => page.Source.IsMissing(),
        ZipFileEntry zip => !File.Exists(zip.ZipPath),
        DirectoryFileEntry => !File.Exists(entry.LogicalPath),
        _ => false
    };

    /// <summary>
    /// 途中の位置から読み取れる形で開く。ZIP の中の圧縮されたファイルなどは、読み取った位置までをメモリに残す。
    /// </summary>
    /// <param name="maxBufferSize">
    /// サムネイルの作成など、裏で多数のファイルを読む場合に、メモリに残すサイズの上限（バイト単位）。超える位置を読み取ると、<see cref="IOException"/> が発生する。
    /// 指定した場合は、大きいファイルを1つずつ開く（前に開いたものを閉じるまで待つ）。利用者が開いたファイルは、待たせないよう null にする
    /// </param>
    public static async Task<Stream> OpenSeekableAsync(
        this IFileEntry entry, long? maxBufferSize = null, CancellationToken token = default)
    {
        var stream = await entry.OpenReadAsync(token).ConfigureAwait(false);
        if (stream.CanSeek)
            return stream;

        try
        {
            return await BufferedEntryStream.CreateAsync(stream, entry.Length, maxBufferSize, token).ConfigureAwait(false);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>元の Stream も一緒に閉じる <see cref="SeekableBufferedStream"/></summary>
    private sealed class BufferedEntryStream : SeekableBufferedStream
    {
        /// <summary>これより大きいファイルは、メモリを使いすぎないよう1つずつ開く</summary>
        private const long LargeFileSize = 32 * 1024 * 1024;

        private static readonly SemaphoreSlim _largeFileSemaphore = new(1, 1);

        private readonly bool _isLarge;
        private Stream? _source;

        private BufferedEntryStream(Stream source, long length, long maxBufferSize, bool isLarge)
            : base(source, length, maxBufferSize)
        {
            _source = source;
            _isLarge = isLarge;
        }

        public static async Task<Stream> CreateAsync(Stream source, long length, long? maxBufferSize, CancellationToken token)
        {
            var isLarge = maxBufferSize != null && length > LargeFileSize;
            if (isLarge)
                await _largeFileSemaphore.WaitAsync(token).ConfigureAwait(false);
            return new BufferedEntryStream(source, length, maxBufferSize ?? long.MaxValue, isLarge);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (Interlocked.Exchange(ref _source, null) is not { } source)
                return;

            source.Dispose();
            if (_isLarge)
                _largeFileSemaphore.Release();
        }
    }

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