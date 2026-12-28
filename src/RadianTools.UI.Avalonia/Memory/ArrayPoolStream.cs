using System.Buffers;

namespace RadianTools.UI.Memory;

public class ArrayPoolStream : Stream
{
    public byte[] Buffer => _buffer;
    private byte[] _buffer;

    private bool _disposed;

    public override bool CanRead => !_disposed;

    public override bool CanSeek => !_disposed;

    public override bool CanWrite => !_disposed;

    public override long Length
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _length;
        }
    }
    private int _length;

    public override long Position
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _position;
        }
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }
    private long _position;

    /// <summary>今の位置から末尾までのバイト数。Position は末尾より後ろにもできるため、その場合は 0 とする。</summary>
    private int Remaining => (int)Math.Max(0, _length - _position);

    /// <summary>今の位置から始まる、指定した大きさの範囲。</summary>
    private Span<byte> GetRange(int size) => size == 0 ? default : _buffer.AsSpan((int)_position, size);

    private ArrayPool<byte> _pool;

    public ArrayPoolStream(Span<byte> buffer) : this(ArrayPool<byte>.Shared, buffer.Length)
    {
        buffer.CopyTo(Buffer);
    }

    public ArrayPoolStream(int size) : this(ArrayPool<byte>.Shared, size)
    {
    }

    public ArrayPoolStream(ArrayPool<byte> pool, int size)
    {
        _pool = pool;
        _buffer = pool.Rent(size);
        _length = size;
    }

    public ArrayPoolStream(Stream stream, int size) : this(ArrayPool<byte>.Shared, size)
    {
        stream.ReadExactly(_buffer, 0, size);
    }

    public override void Flush() { }

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var readSize = Math.Min(Remaining, buffer.Length);
        GetRange(readSize).CopyTo(buffer);
        _position += readSize;
        return readSize;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (buffer.Length < offset + count)
            throw new ArgumentException("The size of the buffer is smaller than the offset + count.");

        var readSize = Math.Min(Remaining, count);
        GetRange(readSize).CopyTo(buffer.AsSpan(offset));
        _position += readSize;
        return readSize;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        long newPos;
        switch (origin)
        {
            case SeekOrigin.Current:
                newPos = _position + offset;
                break;

            case SeekOrigin.End:
                newPos = _length + offset;
                break;

            default:
                newPos = offset;
                break;
        }

        if (newPos < 0)
        {
            newPos = 0;
        }
        else if (newPos > _length)
        {
            newPos = _length;
        }

        _position = newPos;
        return newPos;
    }

    public override void SetLength(long value)
    {
        throw new NotImplementedException();
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var writeSize = Math.Min(Remaining, buffer.Length);
        buffer.Slice(0, writeSize).CopyTo(GetRange(writeSize));
        _position += writeSize;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (buffer.Length < offset + count)
            throw new ArgumentException("The size of the buffer is smaller than the offset + count.");

        var writeSize = Math.Min(Remaining, count);
        buffer.AsSpan(offset, writeSize).CopyTo(GetRange(writeSize));
        _position += writeSize;
    }

    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        var buf = Interlocked.Exchange(ref _buffer, Array.Empty<byte>());
        if (buf.Length > 0)
            _pool.Return(buf);
    }

    public Span<byte> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _buffer.AsSpan(0, _length);
        }
    }
}
