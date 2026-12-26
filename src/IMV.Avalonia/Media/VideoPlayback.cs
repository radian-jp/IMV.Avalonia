using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using RadianTools.UI.Logging;
using System.Runtime.InteropServices;

namespace IMV.Media;

/// <summary>
/// LibVLC による動画1本分のループ再生。
/// 映像をメモリで受け取って <see cref="Bitmap"/> に書き込む。専用のウィンドウを重ねる方式と違い、
/// 動画の上でもホイールや右クリックなどの操作を通常どおり受け取れる。
/// </summary>
public sealed class VideoPlayback : IMediaPlayback
{
    // 初期値は WPF 版の MediaElement の既定値 0.5 に近い大きさ（LibVLC の音量は知覚に合わせた目盛り）
    private static int _volume = 80;
    private static event Action? VolumeChanged;

    /// <summary>
    /// 音量（0～100）。すべての動画で共通とし、次に開く動画にも引き継ぐ。
    /// </summary>
    public static int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            VolumeChanged?.Invoke();
        }
    }

    private readonly LibVLCSharp.Shared.Media _media;
    private readonly MediaPlayer _player;
    private readonly PixelSize _size;
    private readonly int _stride;

    // LibVLC から呼ばれるデリゲート。再生中に回収されないようフィールドで保持する
    private readonly MediaPlayer.LibVLCVideoFormatCb _formatCallback;
    private readonly MediaPlayer.LibVLCVideoLockCb _lockCallback;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCallback;

    // 書き込み中・最新・表示用の3枚を入れ替えて使う
    private readonly object _bufferLock = new();
    private IntPtr _writing, _latest, _showing;
    private bool _hasNewFrame;
    private bool _disposed;
    private float? _seekedWhilePaused;

    /// <summary>
    /// 表示する画像。内容はフレームごとに書き換わる。
    /// </summary>
    public WriteableBitmap Bitmap { get; }

    /// <summary>
    /// <see cref="Bitmap"/> を書き換えたときに UI スレッドで発生する。
    /// </summary>
    public event Action? FrameUpdated;

    /// <summary>
    /// 動画を開く。映像がない場合は null を返す。
    /// </summary>
    /// <param name="maxSize">映像の最大サイズ（これより大きい動画は縮小して受け取る）</param>
    public static async Task<VideoPlayback?> OpenAsync(string path, PixelSize maxSize, CancellationToken token)
    {
        var libVLC = await LibVlcHost.GetAsync(token);

        // input-repeat: 末尾から先頭へ途切れずに繰り返す
        var media = new LibVLCSharp.Shared.Media(libVLC, path, FromType.FromPath, ":input-repeat=65535");
        try
        {
            await LibVlcHost.ParseAsync(media, token);

            var size = FindVideoSize(media, maxSize);
            if (size == null && media.Tracks.Length == 0)
            {
                // MPEG-PS のように再生するまでトラックが分からない形式は、1フレーム取り出して調べる
                using var frame = await VideoFrameGrabber.GrabAsync(path, maxSize, token);
                size = frame?.PixelSize;
            }

            if (size != null)
                return new VideoPlayback(libVLC, media, size.Value);
        }
        catch
        {
            media.Dispose();
            throw;
        }

        media.Dispose();
        return null;
    }

    private unsafe VideoPlayback(LibVLC libVLC, LibVLCSharp.Shared.Media media, PixelSize size)
    {
        _media = media;
        _size = size;
        _stride = size.Width * 4;
        Bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);

        // 32バイト境界に揃えないと LibVLC の変換処理で問題が出ることがある
        var length = (nuint)_stride * (nuint)size.Height;
        _writing = (IntPtr)NativeMemory.AlignedAlloc(length, 32);
        _latest = (IntPtr)NativeMemory.AlignedAlloc(length, 32);
        _showing = (IntPtr)NativeMemory.AlignedAlloc(length, 32);

        _formatCallback = OnFormat;
        _lockCallback = OnLock;
        _displayCallback = OnDisplay;

        _player = new MediaPlayer(libVLC) { Volume = Volume };
        _player.SetVideoFormatCallbacks(_formatCallback, null);
        _player.SetVideoCallbacks(_lockCallback, null, _displayCallback);
        VolumeChanged += ApplyVolume;
        _player.EncounteredError += (_, _) => Logger.Shared.Error("動画の再生に失敗しました。");
    }

    public bool HasVolume => true;

    public void Play() => _player.Play(_media);

    /// <summary>
    /// 一時停止中かどうか。LibVLC の状態は遅れて変わるため、指示した時点の状態を保持する。
    /// </summary>
    public bool IsPaused { get; private set; }

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, _media.Duration));

    /// <summary>
    /// 再生位置（0～1）
    /// </summary>
    public double Position
    {
        get => Math.Clamp(_player.Position, 0f, 1f);
        set
        {
            var position = (float)Math.Clamp(value, 0.0, 1.0);
            _player.Position = position;
            if (IsPaused)
                _seekedWhilePaused = position;
        }
    }

    public void Pause()
    {
        // 再生が始まる前の一時停止は LibVLC に無視される
        if (!_player.CanPause)
            return;

        _player.SetPause(true);
        IsPaused = true;
    }

    public void Resume()
    {
        _player.SetPause(false);
        IsPaused = false;

        // 一時停止中にシークすると LibVLC の時計がずれ、一時停止していた時間だけ末尾で映像が固まることがある。
        // 再開後に同じ位置へシークし直して、時計を合わせる
        if (_seekedWhilePaused is { } position)
            _player.Position = position;
        _seekedWhilePaused = null;
    }

    /// <summary>
    /// 停止する。画面が消えないよう、先頭のフレームで一時停止した状態にする。
    /// </summary>
    public void Rewind()
    {
        Pause();
        Position = 0;
    }

    private void ApplyVolume() => _player.Volume = _volume;

    public unsafe void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        VolumeChanged -= ApplyVolume;

        // Stop はコールバックの終了を待つ。コールバック側は UI スレッドを待たないためデッドロックしない
        _player.Stop();
        _player.Dispose();
        _media.Dispose();

        NativeMemory.AlignedFree((void*)_writing);
        NativeMemory.AlignedFree((void*)_latest);
        NativeMemory.AlignedFree((void*)_showing);
    }

    /// <summary>
    /// 映像の表示サイズを求める。映像の情報がない場合は null を返す。
    /// </summary>
    internal static PixelSize? FindVideoSize(LibVLCSharp.Shared.Media media, PixelSize maxSize)
    {
        foreach (var track in media.Tracks)
        {
            if (track.TrackType == TrackType.Video && track.Data.Video is { Width: > 0, Height: > 0 } video)
                return GetDisplaySize(video, maxSize);
        }
        return null;
    }

    /// <summary>
    /// 回転と画素の縦横比を反映した表示サイズを求める。
    /// </summary>
    private static PixelSize GetDisplaySize(VideoTrack video, PixelSize maxSize)
    {
        double width = video.Width, height = video.Height;
        if (video.SarNum > 0 && video.SarDen > 0)
            width = width * video.SarNum / video.SarDen;

        // LeftTop 以降は縦横が入れ替わる向き
        if (video.Orientation >= VideoOrientation.LeftTop)
            (width, height) = (height, width);

        return FitSize(width, height, maxSize);
    }

    internal static PixelSize FitSize(double width, double height, PixelSize maxSize)
    {
        var scale = Math.Min(1.0, Math.Min(maxSize.Width / width, maxSize.Height / height));
        return new PixelSize(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));
    }

    #region LibVLC のスレッドで呼ばれるコールバック

    private unsafe uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        // RV32 = BGRX32
        "RV32"u8.CopyTo(new Span<byte>((void*)chroma, 4));
        width = (uint)_size.Width;
        height = (uint)_size.Height;
        pitches = (uint)_stride;
        lines = (uint)_size.Height;
        return 1;
    }

    private unsafe IntPtr OnLock(IntPtr opaque, IntPtr planes)
    {
        *(IntPtr*)planes = _writing;
        return IntPtr.Zero;
    }

    private void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        lock (_bufferLock)
        {
            (_writing, _latest) = (_latest, _writing);

            // UI が前のフレームをまだ処理していなければ、最新のフレームへの差し替えだけで済ませる
            if (_hasNewFrame)
                return;
            _hasNewFrame = true;
        }

        Dispatcher.UIThread.Post(UpdateBitmap, DispatcherPriority.Render);
    }

    #endregion

    private unsafe void UpdateBitmap()
    {
        if (_disposed)
            return;

        lock (_bufferLock)
        {
            (_showing, _latest) = (_latest, _showing);
            _hasNewFrame = false;
        }

        using (var target = Bitmap.Lock())
        {
            for (var y = 0; y < _size.Height; y++)
            {
                var src = new ReadOnlySpan<uint>((byte*)_showing + (long)y * _stride, _size.Width);
                var dst = new Span<uint>((byte*)target.Address + (long)y * target.RowBytes, _size.Width);
                src.CopyTo(dst);
            }
        }

        FrameUpdated?.Invoke();
    }
}
