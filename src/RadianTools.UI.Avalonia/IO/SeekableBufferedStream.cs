namespace RadianTools.UI.IO;

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;

/// <summary>
/// シーク不可Streamをキャッシュし、シーク可能にするStream。
/// </summary>
public class SeekableBufferedStream : Stream
{
    // チャンクと有効なサイズを保持するための record struct
    private record struct ChunkInfo(byte[] Array, int ValidLength);

    // 元のストリーム
    private readonly Stream _baseStream;

    // キャッシュされたデータ（各要素は (バイト配列, 有効なサイズ) の record struct）
    private readonly List<ChunkInfo> _cache;

    // EOF到達時の位置
    private long? _eofPosition;

    // 現在読み込んだバイト数
    private long _position;

    // Dispose済みフラグ
    private bool _disposed;

    // キャッシュするサイズの上限
    private readonly long _maxBufferSize;

    // チャンクサイズ（32KB）
    private const int ChunkSize = 32 * 1024;

    /// <summary>
    /// シーク可能なバッファ付きストリームを初期化します。
    /// </summary>
    /// <param name="baseStream">元のストリーム</param>
    /// <param name="length">データの合計サイズ（バイト単位）。不明な場合は 0 を指定します。</param>
    /// <param name="maxBufferSize">メモリに保持するサイズの上限（バイト単位）。超える位置を読み取ると <see cref="IOException"/> が発生します。</param>
    public SeekableBufferedStream(Stream baseStream, long length = 0, long maxBufferSize = long.MaxValue)
    {
        _baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        Length = length;
        _maxBufferSize = maxBufferSize;
        _baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
        _cache = new List<ChunkInfo>(
            length > 0
            ? (int)((length + ChunkSize - 1) / ChunkSize)
            : 4
        );
    }

    /// <inheritdoc />
    public override bool CanRead 
        => !_disposed && _baseStream.CanRead;

    /// <inheritdoc />
    public override bool CanSeek
        => !_disposed;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length { get; }

    /// <inheritdoc />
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
            Seek(value, SeekOrigin.Begin);
        }
    }

    /// <inheritdoc />
    public override void Flush()
    {
        // 読み取り専用のため何もしない
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">ストリームが既に破棄されている場合。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="buffer"/> が null の場合。</exception>
    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return Read(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">ストリームが既に破棄されている場合。</exception>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        int bytesRead = 0;

        while (bytesRead < buffer.Length)
        {
            int chunkIndex = (int)(_position / ChunkSize);
            int chunkOffset = (int)(_position % ChunkSize);

            // キャッシュにチャンクが存在しない場合は順番に読み込む
            if( _eofPosition==null )
            {
                while (chunkIndex >= _cache.Count)
                {
                    if (!ReadNextChunk())
                    {
                        return bytesRead;
                    }
                }
            }

            if (chunkIndex >= _cache.Count)
                return bytesRead;

            var chunkInfo = _cache[chunkIndex];
            int toRead = Math.Min(chunkInfo.ValidLength - chunkOffset, buffer.Length - bytesRead);

            if (toRead <= 0)
                break;

            chunkInfo.Array
                .AsSpan(chunkOffset, toRead)
                .CopyTo(buffer.Slice(bytesRead));

            _position += toRead;
            bytesRead += toRead;
        }

        return bytesRead;
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">ストリームが既に破棄されている場合。</exception>
    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">ストリームが既に破棄されている場合。</exception>
    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        cancellationToken.ThrowIfCancellationRequested();

        return ValueTask.FromResult(Read(buffer.Span));
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">ストリームが既に破棄されている場合。</exception>
    /// <exception cref="IOException">シーク先の位置が不正な場合。</exception>
    public override long Seek(long offset, SeekOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        long newPosition = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };

        if (newPosition < 0)
            throw new IOException("シーク位置が範囲外です。");

        // 末尾チェック
        if (Length > 0 && newPosition > Length)
            throw new IOException("シーク位置がストリームの末尾を超えています。");
        if( _eofPosition.HasValue && newPosition > _eofPosition.Value )
            throw new IOException("シーク位置がストリームの末尾を超えています。");

        _position = newPosition;
        return _position;
    }

    /// <inheritdoc />
    public override void SetLength(long value)
    {
        throw new NotSupportedException("このストリームは書き込みをサポートしていません。");
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException("このストリームは書き込みをサポートしていません。");
    }

    /// <summary>
    /// ベースストリームから次のチャンクを読み込んでキャッシュに追加します。
    /// </summary>
    /// <returns>データを読み込めた場合は true、終端に達した場合は false。</returns>
    private bool ReadNextChunk()
    {
        if ((long)_cache.Count * ChunkSize >= _maxBufferSize)
            throw new IOException("メモリに保持できるサイズの上限を超えました。");

        byte[] rental = ArrayPool<byte>.Shared.Rent(ChunkSize);

        int totalRead = 0;

        // Read() が要求バイト数を返さない実装に対応するためループで読み込む
        while (totalRead < ChunkSize)
        {
            int read = _baseStream.Read(rental, totalRead, ChunkSize - totalRead);
            if (read == 0) break;
            totalRead += read;
        }

        if (totalRead == 0)
        {
            _eofPosition = _cache.Count == 0
                ? 0
                : (_cache.Count - 1L) * ChunkSize + _cache[^1].ValidLength;
            ArrayPool<byte>.Shared.Return(rental);
            return false;
        }

        _cache.Add(new ChunkInfo(rental, totalRead));
        return true;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        var disposed = Interlocked.Exchange(ref _disposed, true);
        if (disposed)
            return;

        try
        {
            foreach (var chunkInfo in _cache)
                ArrayPool<byte>.Shared.Return(chunkInfo.Array);

            _cache.Clear();
        }
        finally
        {
            base.Dispose(disposing);
        }
    }
}