using System.Buffers.Binary;
using System.IO.Compression;

namespace RadianTools.UI.IO;

/// <summary>
/// ZIPエントリのデータ（圧縮されている場合は展開前のもの）を、ZIPファイルから直接読み取るシーク可能な Stream。
/// </summary>
/// <remarks>
/// <see cref="ZipArchive"/> で読み取ると、.NET 11 以降は内容が少し壊れているだけでもエラーになる。
/// 壊れた画像も読める範囲で表示するため、位置だけを求めて直接読み取る。
/// </remarks>
public sealed class ZipEntryDataStream : Stream
{
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint LocalHeaderSignature = 0x04034b50;
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;

    private const ushort MethodStored = 0;
    private const ushort MethodDeflate = 8;

    private readonly Stream _zip;
    private readonly long _start;
    private readonly long _length;
    private long _position;

    private ZipEntryDataStream(Stream zip, long start, long length)
    {
        _zip = zip;
        _start = start;
        _length = length;
    }

    /// <summary>
    /// エントリの内容を読み取る Stream を開く。無圧縮の場合はシークできる。
    /// </summary>
    /// <param name="zipPath">ZIPファイルのパス</param>
    /// <param name="archive">同じZIPファイルを開いた <see cref="ZipArchive"/></param>
    /// <param name="entry"><paramref name="archive"/> 内のエントリ</param>
    /// <returns>暗号化されている、特殊な方式で圧縮されているなど、直接読み取れない場合は null</returns>
    public static Stream? TryOpen(string zipPath, ZipArchive archive, ZipArchiveEntry entry)
    {
        var zip = File.OpenRead(zipPath);
        try
        {
            // ZipArchive.Entries は、中央ディレクトリに記録された順に並ぶ
            if (FindData(zip, archive.Entries.IndexOf(entry), entry.CompressedLength) is var (start, method))
            {
                var data = new ZipEntryDataStream(zip, start, entry.CompressedLength);
                if (method == MethodDeflate)
                    return new InflatedStream(new DeflateStream(data, CompressionMode.Decompress), entry.Length);
                if (entry.CompressedLength == entry.Length)
                    return data;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            // 通常の方法で開く
        }

        zip.Dispose();
        return null;
    }

    /// <summary>
    /// 中央ディレクトリの index 番目のエントリについて、データの開始位置と圧縮方式を求める。
    /// </summary>
    private static (long Start, ushort Method)? FindData(Stream zip, int index, long length)
    {
        if (index < 0 || FindCentralDirectory(zip) is not { } position)
            return null;

        zip.Position = position;
        // Dispose すると zip も閉じられるため、Dispose しない（読み取り専用なので後始末は不要）
        var reader = new BufferedStream(zip, 64 * 1024);
        var header = new byte[46];
        for (int i = 0; ; i++)
        {
            reader.ReadExactly(header);
            if (U32(header, 0) != CentralHeaderSignature)
                return null;

            var variableLength = U16(header, 28) + U16(header, 30) + U16(header, 32);
            if (i < index)
            {
                reader.Seek(variableLength, SeekOrigin.Current);
                continue;
            }

            var variable = new byte[variableLength];
            reader.ReadExactly(variable);

            var encrypted = (U16(header, 8) & 1) != 0;
            var method = U16(header, 10);
            if (encrypted || method is not (MethodStored or MethodDeflate))
                return null;

            var extra = variable.AsSpan(U16(header, 28), U16(header, 30));
            if (GetLocalHeaderOffset(header, extra) is not { } offset)
                return null;

            return GetDataStart(zip, offset, length) is { } start ? (start, method) : null;
        }
    }

    private static long? GetLocalHeaderOffset(byte[] header, ReadOnlySpan<byte> extra)
    {
        long offset = U32(header, 42);
        if (offset != uint.MaxValue)
            return offset;

        // ZIP64 の拡張情報には、本来の欄に収まらない値だけが順に並ぶ
        while (extra.Length >= 4)
        {
            var size = U16(extra, 2);
            if (extra.Length < 4 + size)
                return null;

            if (U16(extra, 0) == 1)
            {
                var skip = (U32(header, 24) == uint.MaxValue ? 8 : 0) + (U32(header, 20) == uint.MaxValue ? 8 : 0);
                return size >= skip + 8 ? I64(extra, 4 + skip) : null;
            }
            extra = extra[(4 + size)..];
        }
        return null;
    }

    private static long? GetDataStart(Stream zip, long offset, long length)
    {
        var header = new byte[30];
        zip.Position = offset;
        zip.ReadExactly(header);
        if (U32(header, 0) != LocalHeaderSignature)
            return null;

        // 名前と拡張情報の長さは、中央ディレクトリ側と異なることがある
        var start = offset + header.Length + U16(header, 26) + U16(header, 28);
        return start + length <= zip.Length ? start : null;
    }

    private static long? FindCentralDirectory(Stream zip)
    {
        // 終端レコード（22バイト）の後ろには、最大 65535 バイトのコメントが付く
        var tail = new byte[Math.Min(zip.Length, 22 + ushort.MaxValue)];
        var tailStart = zip.Length - tail.Length;
        zip.Position = tailStart;
        zip.ReadExactly(tail);

        for (int i = tail.Length - 22; i >= 0; i--)
        {
            if (U32(tail, i) != EndSignature)
                continue;

            // 終端レコードの直前に ZIP64 の位置情報があれば、そちらを使う
            var locator = new byte[20];
            var locatorStart = tailStart + i - locator.Length;
            if (locatorStart >= 0)
            {
                zip.Position = locatorStart;
                zip.ReadExactly(locator);
                if (U32(locator, 0) == Zip64LocatorSignature)
                {
                    var end = new byte[56];
                    zip.Position = I64(locator, 8);
                    zip.ReadExactly(end);
                    return U32(end, 0) == Zip64EndSignature ? I64(end, 48) : null;
                }
            }
            return U32(tail, i + 16);
        }
        return null;
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private static uint U32(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

    /// <summary>壊れたZIPの負の位置は、不正なデータとして扱う</summary>
    private static long I64(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadInt64LittleEndian(data[offset..]) is >= 0 and var value
            ? value
            : throw new InvalidDataException();

    public override bool CanRead => _zip.CanRead;
    public override bool CanSeek => _zip.CanSeek;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var count = (int)Math.Clamp(_length - _position, 0, buffer.Length);
        if (count == 0)
            return 0;

        _zip.Position = _start + _position;
        var read = _zip.Read(buffer[..count]);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        if (position < 0)
            throw new IOException("シーク位置が範囲外です。");

        return _position = position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _zip.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// 圧縮されたデータを展開する Stream。細工されたZIPが際限なく展開されないよう、ZIPに記録された大きさで打ち切る。
    /// </summary>
    private sealed class InflatedStream(DeflateStream inner, long length) : Stream
    {
        private long _remaining = length;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            _remaining -= read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
