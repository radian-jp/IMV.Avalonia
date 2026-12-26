using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LibVLCSharp.Shared;
using RadianTools.UI.Logging;
using System.Globalization;
using System.Runtime.InteropServices;

namespace IMV.Media;

/// <summary>
/// LibVLC で動画の1フレームを画像として取り出す。
/// </summary>
internal static class VideoFrameGrabber
{
    /// <summary>取り出す位置（動画全体に対する割合）</summary>
    private const double PositionRate = 0.05;

    /// <summary>長さを事前に調べられない場合に取り出す位置（秒）</summary>
    private const double PositionSeconds = 1.0;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 1フレームを取り出す。
    /// </summary>
    /// <param name="stream">動画。シークできること</param>
    /// <param name="maxSize">画像の最大サイズ（これより大きい動画は縮小する）</param>
    /// <returns>取り出せない場合は null</returns>
    public static async Task<Bitmap?> GrabAsync(Stream stream, PixelSize maxSize, CancellationToken token)
    {
        // 通常のファイルは、LibVLC に直接読ませる方が速く、長さも事前に分かる
        if (stream is FileStream file)
            return await GrabAsync(file.Name, maxSize, token);

        var libVLC = await LibVlcHost.GetAsync(token);
        return await GrabWithRetryAsync(
            async start =>
            {
                stream.Position = 0;
                using var input = new StreamMediaInput(stream);
                using var media = new LibVLCSharp.Shared.Media(libVLC, input);
                return await GrabAsync(libVLC, media, start, maxSize, token);
            },
            PositionSeconds);
    }

    /// <inheritdoc cref="GrabAsync(Stream, PixelSize, CancellationToken)"/>
    /// <param name="path">動画ファイルのパス</param>
    public static async Task<Bitmap?> GrabAsync(string path, PixelSize maxSize, CancellationToken token)
    {
        var libVLC = await LibVlcHost.GetAsync(token);

        double start;
        using (var media = new LibVLCSharp.Shared.Media(libVLC, path, FromType.FromPath))
        {
            await LibVlcHost.ParseAsync(media, token);

            // MPEG-PS のように、再生するまでトラックが分からない形式もある
            var tracks = media.Tracks;
            if (tracks.Length > 0 && !tracks.Any(x => x.TrackType == TrackType.Video))
                return null;

            start = media.Duration > 0 ? media.Duration / 1000.0 * PositionRate : PositionSeconds;
        }

        return await GrabWithRetryAsync(
            async position =>
            {
                using var media = new LibVLCSharp.Shared.Media(libVLC, path, FromType.FromPath);
                return await GrabAsync(libVLC, media, position, maxSize, token);
            },
            start);
    }

    /// <summary>
    /// 短い動画などで、指定位置に着く前に末尾へ達した場合は、先頭から取り出す。
    /// </summary>
    private static async Task<Bitmap?> GrabWithRetryAsync(Func<double, Task<(Bitmap? Bitmap, bool Ended)>> grab, double start)
    {
        var result = await grab(start);
        if (result.Bitmap == null && result.Ended && start > 0)
            result = await grab(0);
        return result.Bitmap;
    }

    private static async Task<(Bitmap? Bitmap, bool Ended)> GrabAsync(
        LibVLC libVLC,
        LibVLCSharp.Shared.Media media,
        double start,
        PixelSize maxSize,
        CancellationToken token)
    {
        media.AddOption(":no-audio");
        media.AddOption(":no-spu");
        media.AddOption(":avcodec-hw=none");
        media.AddOption(":input-fast-seek");
        if (start > 0)
            media.AddOption(":start-time=" + start.ToString("0.###", CultureInfo.InvariantCulture));

        // 結果: true = フレームを受け取った、false = 受け取れずに終わった
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var frame = new Frame(media, maxSize, () => completion.TrySetResult(true));
        using var player = new MediaPlayer(libVLC);
        player.SetVideoFormatCallbacks(frame.FormatCallback, null);
        player.SetVideoCallbacks(frame.LockCallback, null, frame.DisplayCallback);
        player.EndReached += (_, _) => completion.TrySetResult(false);
        player.EncounteredError += (_, _) => completion.TrySetResult(false);

        try
        {
            token.ThrowIfCancellationRequested();
            player.Play(media);
            var received = await completion.Task.WaitAsync(Timeout, token).ConfigureAwait(false);

            // 停止後はコールバックが呼ばれないため、安全に読み取れる
            player.Stop();
            return (received ? frame.ToBitmap() : null, !received);
        }
        catch (TimeoutException)
        {
            Logger.Shared.Debug("動画のフレームを時間内に取り出せませんでした。");
            return (null, false);
        }
        finally
        {
            player.Stop();
        }
    }

    /// <summary>
    /// LibVLC から映像を受け取るメモリ
    /// </summary>
    private sealed unsafe class Frame : IDisposable
    {
        private readonly LibVLCSharp.Shared.Media _media;
        private readonly PixelSize _maxSize;
        private readonly Action _received;
        private IntPtr _buffer;
        private PixelSize _size;

        // LibVLC から呼ばれるデリゲート。回収されないようフィールドで保持する
        public readonly MediaPlayer.LibVLCVideoFormatCb FormatCallback;
        public readonly MediaPlayer.LibVLCVideoLockCb LockCallback;
        public readonly MediaPlayer.LibVLCVideoDisplayCb DisplayCallback;

        public Frame(LibVLCSharp.Shared.Media media, PixelSize maxSize, Action received)
        {
            _media = media;
            _maxSize = maxSize;
            _received = received;
            FormatCallback = OnFormat;
            LockCallback = OnLock;
            DisplayCallback = (_, _) => _received();
        }

        private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            // width / height には符号化用の余白が含まれることがあるため、分かる場合はトラックの情報を使う
            _size = VideoPlayback.FindVideoSize(_media, _maxSize)
                ?? VideoPlayback.FitSize(width, height, _maxSize);

            // 途中で映像の形式が変わると、もう一度呼ばれる。
            // 32バイト境界に揃えないと LibVLC の変換処理で問題が出ることがある
            NativeMemory.AlignedFree((void*)_buffer);
            _buffer = (IntPtr)NativeMemory.AlignedAlloc((nuint)_size.Width * 4 * (nuint)_size.Height, 32);

            // RV32 = BGRX32
            "RV32"u8.CopyTo(new Span<byte>((void*)chroma, 4));
            width = (uint)_size.Width;
            height = (uint)_size.Height;
            pitches = (uint)_size.Width * 4;
            lines = (uint)_size.Height;
            return 1;
        }

        private IntPtr OnLock(IntPtr opaque, IntPtr planes)
        {
            *(IntPtr*)planes = _buffer;
            return IntPtr.Zero;
        }

        public Bitmap ToBitmap()
        {
            // X の値は不定で、そのままでは縮小時に透明になることがあるため、不透明にする
            foreach (ref var pixel in new Span<uint>((void*)_buffer, _size.Width * _size.Height))
                pixel |= 0xFF000000;

            return new Bitmap(
                PixelFormat.Bgra8888, AlphaFormat.Opaque, _buffer, _size, new Vector(96, 96), _size.Width * 4);
        }

        public void Dispose()
        {
            NativeMemory.AlignedFree((void*)_buffer);
            _buffer = IntPtr.Zero;
        }
    }
}
