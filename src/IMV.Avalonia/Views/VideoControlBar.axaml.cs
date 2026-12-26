using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using IMV.Media;

namespace IMV.Views;

/// <summary>
/// 動画と GIF アニメーションの操作バー（再生・一時停止・停止・シーク・音量）
/// </summary>
public partial class VideoControlBar : UserControl
{
    // マウスを動かさなくなってから隠すまでの時間
    private static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(2.5);

    // シーク直後は LibVLC がまだ古い位置を返すため、その間はつまみを戻さない
    private static readonly TimeSpan SeekSettleTime = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private IMediaPlayback? _video;
    private DateTime _lastActivity;
    private DateTime _lastSeek;
    private bool _updating;

    public VideoControlBar()
    {
        InitializeComponent();
        IsVisible = false;
        _timer.Tick += (_, _) => OnTimer();
    }

    /// <summary>
    /// 操作対象の動画または GIF アニメーションを設定する。null で解除して隠す。
    /// </summary>
    public void SetVideo(IMediaPlayback? video)
    {
        _video = video;
        VolumeIcon.IsVisible = VolumeSlider.IsVisible = video?.HasVolume == true;
        _lastSeek = default;
        if (video == null)
            Hide();
    }

    /// <summary>
    /// 動画の上でマウスが動いたときに呼び出し、しばらくの間バーを表示する。
    /// </summary>
    public void NotifyPointerActivity()
    {
        if (_video == null)
            return;

        _lastActivity = DateTime.UtcNow;
        if (IsVisible)
            return;

        IsVisible = true;
        UpdateView();
        _timer.Start();
    }

    private void Hide()
    {
        _timer.Stop();
        IsVisible = false;
    }

    private void OnTimer()
    {
        // バーの上にある間（ドラッグ中を含む）は隠さない
        if (!IsPointerOver && DateTime.UtcNow - _lastActivity > HideDelay)
        {
            Hide();
            return;
        }

        UpdateView();
    }

    private void UpdateView()
    {
        if (_video == null)
            return;

        _updating = true;
        try
        {
            PlayIcon.IsVisible = _video.IsPaused;
            PauseIcon.IsVisible = !_video.IsPaused;
            ToolTip.SetTip(PlayPauseButton, _video.IsPaused ? "再生" : "一時停止");
            VolumeSlider.Value = VideoPlayback.Volume;

            if (DateTime.UtcNow - _lastSeek > SeekSettleTime)
                SeekSlider.Value = _video.Position;

            var duration = _video.Duration;
            TimeText.Text = $"{Format(duration * SeekSlider.Value)} / {Format(duration)}";
        }
        finally
        {
            _updating = false;
        }
    }

    private static string Format(TimeSpan time)
        => time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    private void PlayPauseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_video == null)
            return;

        if (_video.IsPaused)
            _video.Resume();
        else
            _video.Pause();
        UpdateView();
    }

    private void StopButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_video == null)
            return;

        _video.Rewind();
        MoveSeekSlider(0);
    }

    private void SeekSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating || _video == null)
            return;

        _video.Position = e.NewValue;
        MoveSeekSlider(e.NewValue);
    }

    private void MoveSeekSlider(double position)
    {
        _lastSeek = DateTime.UtcNow;
        _updating = true;
        SeekSlider.Value = position;
        _updating = false;
        UpdateView();
    }

    private void VolumeSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_updating)
            VideoPlayback.Volume = (int)Math.Round(e.NewValue);
    }
}
