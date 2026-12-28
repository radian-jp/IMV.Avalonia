using Avalonia.Media.Imaging;

namespace RadianTools.UI.Media;

/// <summary>
/// 操作バーで操作できる、動画またはアニメーション1本分のループ再生。
/// </summary>
public interface IMediaPlayback : IDisposable
{
    /// <summary>表示する画像。内容はフレームごとに書き換わる。</summary>
    WriteableBitmap Bitmap { get; }

    /// <summary><see cref="Bitmap"/> を書き換えたときに UI スレッドで発生する。</summary>
    event Action? FrameUpdated;

    /// <summary>音量の操作に対応しているかどうか。</summary>
    bool HasVolume { get; }

    /// <summary>音量（0～100）。<see cref="HasVolume"/> が false の場合は使用しない。</summary>
    int Volume { get => 0; set { } }

    /// <summary>一時停止中かどうか。</summary>
    bool IsPaused { get; }

    /// <summary>1周の長さ。</summary>
    TimeSpan Duration { get; }

    /// <summary>再生位置（0～1）。</summary>
    double Position { get; set; }

    void Play();

    void Pause();

    void Resume();

    /// <summary>停止する。先頭のフレームで一時停止した状態にする。</summary>
    void Rewind();
}
