using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RadianTools.UI.Media;

namespace RadianTools.UI.Controls;

/// <summary>
/// 動画とアニメーションの操作バー（再生・一時停止・停止・シーク・音量）
/// </summary>
public partial class MediaControlBar : UserControl
{
    // マウスを動かさなくなってから隠すまでの時間
    private static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(2.5);

    // シーク直後は、再生側（LibVLC など）がまだ古い位置を返すことがあるため、その間はつまみを戻さない
    private static readonly TimeSpan SeekSettleTime = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private IMediaPlayback? _media;
    private DateTime _lastActivity;
    private DateTime _lastSeek;
    private bool _updating;

    public MediaControlBar()
    {
        InitializeComponent();
        IsVisible = false;
        _timer.Tick += (_, _) => OnTimer();
    }

    /// <summary>
    /// 操作対象の動画またはアニメーションを設定する。null で解除して隠す。
    /// </summary>
    public void SetMedia(IMediaPlayback? media)
    {
        _media = media;
        VolumeIcon.IsVisible = VolumeSlider.IsVisible = media?.HasVolume == true;
        _lastSeek = default;
        if (media == null)
            Hide();
    }

    /// <summary>
    /// 表示部分の上でマウスが動いたときに呼び出し、しばらくの間バーを表示する。
    /// </summary>
    public void NotifyPointerActivity()
    {
        if (_media == null)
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
        if (_media == null)
            return;

        _updating = true;
        try
        {
            PlayIcon.IsVisible = _media.IsPaused;
            PauseIcon.IsVisible = !_media.IsPaused;
            ToolTip.SetTip(PlayPauseButton, _media.IsPaused ? "再生" : "一時停止");
            VolumeSlider.Value = _media.Volume;

            if (DateTime.UtcNow - _lastSeek > SeekSettleTime)
                SeekSlider.Value = _media.Position;

            var duration = _media.Duration;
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
        if (_media == null)
            return;

        if (_media.IsPaused)
            _media.Resume();
        else
            _media.Pause();
        UpdateView();
    }

    private void StopButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_media == null)
            return;

        _media.Rewind();
        MoveSeekSlider(0);
    }

    private void SeekSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating || _media == null)
            return;

        _media.Position = e.NewValue;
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
        if (!_updating && _media != null)
            _media.Volume = (int)Math.Round(e.NewValue);
    }
}
