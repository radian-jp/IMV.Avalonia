using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using SkiaSharp;
using System.Diagnostics;

namespace RadianTools.UI.Media;

/// <summary>
/// GIF または WebP のアニメーション1本分のループ再生。
/// 全フレームを保持するとメモリを大量に使うため、表示するフレームをその都度展開する。
/// </summary>
/// <remarks>展開以外は、すべて UI スレッドで動作する。</remarks>
public sealed class AnimationPlayback : IMediaPlayback
{
    // 間隔が 0 や 10ms のものは、主要なブラウザーに合わせて 100ms で再生する
    private const int MinDelay = 10;
    private const int DefaultDelay = 100;

    // 展開が間に合わない場合に、遅れを取り戻そうとする限度
    private static readonly TimeSpan MaxLag = TimeSpan.FromMilliseconds(100);

    private readonly SKCodec _codec;
    private readonly SKCodecFrameInfo[] _frames;
    private readonly SKImageInfo _info;

    /// <summary>各フレームの開始時刻。末尾に全体の長さを加えたもの。</summary>
    private readonly TimeSpan[] _starts;

    // 展開用。_decodedIndex は _pixels に入っているフレーム
    private readonly byte[] _pixels;
    private int _decodedIndex = -1;

    // 「表示後に直前の状態へ戻す」フレームのための控え
    private byte[]? _savedPixels;
    private int _savedIndex = -1;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SemaphoreSlim _wake = new(0);
    private int _index;
    private int? _seekIndex;
    private TimeSpan _frameStart;
    private TimeSpan _pausedElapsed;
    private bool _started;
    private bool _disposed;

    public WriteableBitmap Bitmap { get; }

    public event Action? FrameUpdated;

    public bool HasVolume => false;

    public bool IsPaused { get; private set; }

    public TimeSpan Duration => _starts[^1];

    /// <summary>
    /// アニメーションの可能性があるファイルかどうかを調べる。
    /// WebP の多くは静止画のため、全体を読み込まずに先頭だけで判定する。
    /// </summary>
    public static async Task<bool> MayBeAnimationAsync(string fileName, IFileEntry entry, CancellationToken token)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".gif", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
            return false;

        // アニメーションは必ず拡張形式 (VP8X) で、フラグの 0x02 が立っている
        var header = new byte[21];
        await using var stream = await entry.OpenReadAsync(token);
        var length = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, token);
        return length == header.Length
            && header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            && header.AsSpan(8, 8).SequenceEqual("WEBPVP8X"u8)
            && (header[20] & 0x02) != 0;
    }

    /// <summary>
    /// アニメーションを開く。アニメーションでない場合や、読み取れない場合は null を返す。
    /// </summary>
    public static async Task<AnimationPlayback?> OpenAsync(byte[] data, CancellationToken token)
    {
        var decoded = await Task.Run(() =>
        {
            var codec = SKCodec.Create(new MemoryStream(data));
            if (codec == null)
                return null;

            var frames = codec.FrameInfo;
            if (frames.Length <= 1 || codec.Info.Width <= 0 || codec.Info.Height <= 0)
            {
                codec.Dispose();
                return null;
            }

            return new Tuple<SKCodec, SKCodecFrameInfo[]>(codec, frames);
        }, token);

        if (decoded == null)
            return null;

        var playback = new AnimationPlayback(decoded.Item1, decoded.Item2);
        try
        {
            await Task.Run(() => playback.Decode(0), token);
            playback.UpdateBitmap();
            return playback;
        }
        catch
        {
            playback.Dispose();
            throw;
        }
    }

    private AnimationPlayback(SKCodec codec, SKCodecFrameInfo[] frames)
    {
        _codec = codec;
        _frames = frames;
        // 画像にプロファイル（ICC）が付いている場合は、展開するときに sRGB に直す
        _info = new SKImageInfo(
            codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        _pixels = new byte[_info.BytesSize];
        Bitmap = new WriteableBitmap(
            new PixelSize(_info.Width, _info.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

        _starts = new TimeSpan[frames.Length + 1];
        for (var i = 0; i < frames.Length; i++)
        {
            var delay = frames[i].Duration <= MinDelay ? DefaultDelay : frames[i].Duration;
            _starts[i + 1] = _starts[i] + TimeSpan.FromMilliseconds(delay);
        }
    }

    public void Play()
    {
        if (_started || _disposed)
            return;

        _started = true;
        _frameStart = _clock.Elapsed;
        FrameUpdated?.Invoke();
        _ = RunAsync();
    }

    public double Position
    {
        get
        {
            var time = _seekIndex is { } seek ? _starts[seek] : _starts[_index] + ElapsedInFrame;
            return Math.Clamp(time / Duration, 0, 1);
        }
        set
        {
            var time = Duration * Math.Clamp(value, 0, 1);

            // 開始時刻が time 以前の、最後のフレーム
            var found = Array.BinarySearch(_starts, time);
            var index = found >= 0 ? found : ~found - 1;
            _seekIndex = Math.Clamp(index, 0, _frames.Length - 1);
            Wake();
        }
    }

    public void Pause()
    {
        if (IsPaused)
            return;

        _pausedElapsed = ElapsedInFrame;
        IsPaused = true;
        Wake();
    }

    public void Resume()
    {
        if (!IsPaused)
            return;

        _frameStart = _clock.Elapsed - _pausedElapsed;
        IsPaused = false;
        Wake();
    }

    public void Rewind()
    {
        Pause();
        Position = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // 再生中は、展開の終了を待って RunAsync が解放する
        if (_started)
            Wake();
        else
            _codec.Dispose();
    }

    private TimeSpan FrameDuration(int index) => _starts[index + 1] - _starts[index];

    /// <summary>表示中のフレームを表示してからの時間</summary>
    private TimeSpan ElapsedInFrame
    {
        get
        {
            if (IsPaused)
                return _pausedElapsed;

            var elapsed = _clock.Elapsed - _frameStart;
            var duration = FrameDuration(_index);
            return elapsed < duration ? elapsed : duration;
        }
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    private async Task RunAsync()
    {
        try
        {
            while (!_disposed)
            {
                int next;
                TimeSpan? due = null;
                if (_seekIndex is { } seek)
                {
                    next = seek;
                }
                else if (IsPaused)
                {
                    await _wake.WaitAsync();
                    continue;
                }
                else
                {
                    due = _frameStart + FrameDuration(_index);
                    var remaining = due.Value - _clock.Elapsed;
                    if (remaining > TimeSpan.Zero)
                    {
                        await _wake.WaitAsync(remaining);
                        continue;
                    }

                    next = (_index + 1) % _frames.Length;
                }

                await Task.Run(() => Decode(next));
                if (_disposed)
                    break;

                // 展開中に操作された場合は、そちらを優先する
                if (due != null && (IsPaused || _seekIndex != null))
                    continue;

                UpdateBitmap();
                _index = next;
                if (_seekIndex == next)
                    _seekIndex = null;

                var now = _clock.Elapsed;
                _frameStart = due is { } time && now - time < MaxLag ? time : now;
                _pausedElapsed = TimeSpan.Zero;
                FrameUpdated?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Logger.Shared.Error(ex.ToString());
        }
        finally
        {
            _codec.Dispose();
        }
    }

    /// <summary>
    /// 指定したフレームを <see cref="_pixels"/> に展開する。前のフレームとの差分で記録されているため、途中のフレームも順に展開する。
    /// </summary>
    private void Decode(int target)
    {
        if (target == _decodedIndex)
            return;

        // 前のフレームに依存しない、最も近いフレームから始める
        var start = target;
        while (start > 0 && start != _decodedIndex + 1 && _frames[start].RequiredFrame >= 0)
            start--;

        for (var i = start; i <= target && !_disposed; i++)
            DecodeNext(i);
    }

    private unsafe void DecodeNext(int index)
    {
        var prior = -1;
        if (_frames[index].RequiredFrame >= 0)
        {
            if (_frames[index - 1].DisposalMethod == SKCodecAnimationDisposalMethod.RestorePrevious && _savedIndex >= 0)
            {
                _savedPixels!.CopyTo(_pixels, 0);
                prior = _savedIndex;
            }
            else
            {
                prior = index - 1;
            }
        }
        else
        {
            Array.Clear(_pixels);
        }

        if (_frames[index].DisposalMethod == SKCodecAnimationDisposalMethod.RestorePrevious)
        {
            _savedPixels ??= new byte[_pixels.Length];
            _pixels.CopyTo(_savedPixels, 0);
            _savedIndex = prior;
        }

        fixed (byte* pixels = _pixels)
        {
            // 壊れたフレームは、展開できたところまでを表示して続ける
            var result = _codec.GetPixels(_info, (IntPtr)pixels, _info.RowBytes, new SKCodecOptions(index, prior));
            if (result != SKCodecResult.Success)
                Logger.Shared.Debug($"Animation frame {index}: {result}");
        }

        _decodedIndex = index;
    }

    private unsafe void UpdateBitmap()
    {
        using var target = Bitmap.Lock();
        for (var y = 0; y < _info.Height; y++)
        {
            var dst = new Span<byte>((byte*)target.Address + (long)y * target.RowBytes, _info.RowBytes);
            _pixels.AsSpan(y * _info.RowBytes, _info.RowBytes).CopyTo(dst);
        }
    }
}
