using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace RadianTools.UI.IO;

/// <summary>
/// TIFF のファイル全体を読み込まずに、ページの有無だけを調べるクラス
/// </summary>
public static class TiffFile
{
    /// <summary>調べる画像の数の上限。縮小版が多数入っているファイルで、読み込みが長引かないようにする</summary>
    private const int MaxDirectories = 64;

    /// <summary>これより大きい、ZIP の中の圧縮されたファイルは、1つずつ調べる</summary>
    private const long LargeFileSize = 32 * 1024 * 1024;

    private static readonly SemaphoreSlim _largeFileSemaphore = new(1, 1);

    /// <summary>ZIP の中のファイルを調べた結果</summary>
    private static readonly ConcurrentDictionary<(string Path, long Length, DateTime LastWriteTimeUtc), bool> _results = new();

    private const ushort TagNewSubfileType = 254;
    private const ushort TagSubfileType = 255;

    /// <summary>ファイル名から、TIFF かどうかを判定する。</summary>
    public static bool IsTiff(string fileName)
        => fileName.EndsWith(".tif", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 2ページ以上あるかどうかを調べる。縮小版や、透明部分のマスクはページに数えない。
    /// </summary>
    /// <param name="entry">TIFF ファイル（ZIP の中のものも可）</param>
    /// <param name="maxBufferSize">ZIP の中の圧縮されたファイルを、メモリに展開するサイズの上限（バイト単位）</param>
    /// <returns>読み込めない場合や、壊れている場合、上限を超える場合は false</returns>
    public static bool HasMultiplePages(IFileEntry entry, long maxBufferSize = long.MaxValue)
    {
        try
        {
            if (entry is DirectoryFileEntry file)
            {
                using var fileStream = file.OpenShared(bufferSize: 1024);
                return HasMultiplePages(fileStream);
            }

            // 圧縮されている場合は、ページの情報の位置まで展開する必要があるため、結果を覚えておく
            var key = (entry.LogicalPath, entry.Length, entry.LastWriteTimeUtc);
            if (_results.TryGetValue(key, out var result))
                return result;

            using var stream = entry.OpenReadAsync().GetAwaiter().GetResult();
            if (stream.CanSeek)
            {
                result = HasMultiplePages(stream);
            }
            else
            {
                // メモリを使いすぎないよう、大きいファイルは1つずつ調べる
                var isLarge = entry.Length > LargeFileSize;
                if (isLarge)
                    _largeFileSemaphore.Wait();
                try
                {
                    using var buffered = new SeekableBufferedStream(stream, entry.Length, maxBufferSize);
                    result = HasMultiplePages(buffered);
                }
                finally
                {
                    if (isLarge)
                        _largeFileSemaphore.Release();
                }
            }

            _results[key] = result;
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static bool HasMultiplePages(Stream stream)
    {
        Span<byte> header = stackalloc byte[8];
        stream.ReadExactly(header);
        if (!(header[0] == 'I' && header[1] == 'I') && !(header[0] == 'M' && header[1] == 'M'))
            return false;

        var reader = new Reader(stream, header[0] == 'I');
        var version = reader.ToNumber(header[2..4]);
        if (version is not (42 or 43))
            return false;

        // 43 は、4GB を超えるファイル向けの BigTIFF
        var isBig = version == 43;
        var (countSize, entrySize, offsetSize) = isBig ? (8, 20, 8) : (2, 12, 4);
        var position = isBig ? reader.ReadNumber(8) : reader.ToNumber(header[4..8]);

        // ページの情報は、次のページの情報の位置で連結されている
        var pages = 0;
        Span<byte> entry = stackalloc byte[20];
        for (var i = 0; i < MaxDirectories && position != 0 && position < (ulong)stream.Length; i++)
        {
            stream.Position = (long)position;
            var count = reader.ReadNumber(countSize);
            if (count > 65535)
                return false;

            var isSubImage = false;
            for (ulong n = 0; n < count; n++)
            {
                var data = entry[..entrySize];
                stream.ReadExactly(data);
                var tag = reader.ToNumber(data[..2]);

                // 1: 縮小版、4: マスク。SubfileType は古い形式の指定で、2 が縮小版
                if (tag == TagNewSubfileType)
                    isSubImage |= (reader.ToNumber(data.Slice(isBig ? 12 : 8, 4)) & 5) != 0;
                else if (tag == TagSubfileType)
                    isSubImage |= reader.ToNumber(data.Slice(isBig ? 12 : 8, 2)) == 2;
            }

            if (!isSubImage && ++pages >= 2)
                return true;

            var next = reader.ReadNumber(offsetSize);
            if (next == position)
                return false;
            position = next;
        }
        return false;
    }

    private readonly struct Reader(Stream stream, bool isLittleEndian)
    {
        public ulong ReadNumber(int size)
        {
            Span<byte> data = stackalloc byte[8];
            stream.ReadExactly(data[..size]);
            return ToNumber(data[..size]);
        }

        public ulong ToNumber(ReadOnlySpan<byte> data) => (data.Length, isLittleEndian) switch
        {
            (2, true) => BinaryPrimitives.ReadUInt16LittleEndian(data),
            (2, false) => BinaryPrimitives.ReadUInt16BigEndian(data),
            (4, true) => BinaryPrimitives.ReadUInt32LittleEndian(data),
            (4, false) => BinaryPrimitives.ReadUInt32BigEndian(data),
            (_, true) => BinaryPrimitives.ReadUInt64LittleEndian(data),
            (_, false) => BinaryPrimitives.ReadUInt64BigEndian(data),
        };
    }
}
