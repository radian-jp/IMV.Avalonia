using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Controls;
using RadianTools.UI.IO;
using RadianTools.UI.Media;
using SkiaSharp;

namespace RadianTools.UI.Tests;

/// <summary>画像、アニメーション、動画を表示するコントロール</summary>
[TestClass]
public class MediaViewerTests : TestBase
{
    private sealed class FakePlayback : IMediaPlayback
    {
        public WriteableBitmap Bitmap { get; } =
            new(new PixelSize(4, 4), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        public event Action? FrameUpdated;
        public bool HasVolume => true;
        public int Volume { get; set; } = 30;
        public bool IsPaused => false;
        public TimeSpan Duration => TimeSpan.FromSeconds(1);
        public double Position { get; set; }
        public bool Disposed { get; private set; }

        public void Play() => FrameUpdated?.Invoke();
        public void Pause() { }
        public void Resume() { }
        public void Rewind() { }
        public void Dispose() => Disposed = true;
    }

    /// <summary>「.vid」を動画として開く。</summary>
    private sealed class FakeFactory(Func<IMediaPlayback?> open) : IMediaPlaybackFactory
    {
        public bool CanOpen(string fileName) => fileName.EndsWith(".vid");
        public Task<IMediaPlayback?> OpenAsync(IFileEntry entry, PixelSize maxSize, CancellationToken token)
            => Task.FromResult(open());
    }

    private IFileEntry Entry(string name, byte[]? data = null) => new DirectoryFileEntry(WriteFile(name, data));

    private static IFileEntry Png(MediaViewerTests test)
        => test.Entry("a.png", Samples.Image(SKEncodedImageFormat.Png, 10, 10, SKColors.Red));

    private static Image ImageOf(MediaViewerControl viewer) => viewer.FindControl<Image>("PART_Image")!;

    [TestMethod]
    public Task 拡大しても操作バーは変わらず替わる直前に知らせる() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl();
        var changing = new List<bool>();
        viewer.ContentChanging += (_, _) => changing.Add(ImageOf(viewer).Source != null);
        await viewer.ShowAsync(Png(this));
        CollectionAssert.AreEqual(new[] { false }, changing);

        var matrix = Matrix.CreateScale(2, 2) * Matrix.CreateTranslation(-5, -3);
        viewer.ViewMatrix = matrix;
        Assert.AreEqual(matrix, ImageOf(viewer).Parent is Visual { RenderTransform: { } transform } ? transform.Value : default);
        Assert.IsFalse(viewer.ClipToBounds, "コントロールの外に広がった部分も表示する");
        Assert.IsNull(viewer.FindControl<MediaControlBar>("PART_ControlBar")!.RenderTransform);

        await viewer.ShowAsync(Png(this));
        CollectionAssert.AreEqual(new[] { false, true }, changing, "前の画像が残っているうちに知らせる");
        Assert.AreEqual(matrix, viewer.ViewMatrix);
        viewer.ViewMatrix = Matrix.Identity;
        Assert.IsNull(((Visual)ImageOf(viewer).Parent!).RenderTransform);
        Assert.IsTrue(viewer.ClipToBounds);
        viewer.Clear();
    });

    [TestMethod]
    public Task 動画の処理がなくても画像とアニメーションを表示する() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl();
        await viewer.ShowAsync(Png(this));
        Assert.AreEqual(new Size(10, 10), ImageOf(viewer).Source?.Size);

        var animated = Entry("b.webp", Samples.AnimatedWebp(100, SKColors.Red, SKColors.Blue));
        await viewer.ShowAsync(animated);
        Assert.IsInstanceOfType<WriteableBitmap>(ImageOf(viewer).Source);

        await viewer.ShowAsync(Entry("c.vid"));
        Assert.IsNull(ImageOf(viewer).Source);
    });

    [TestMethod]
    public Task 表示し終えた画像をすぐに破棄する() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl();
        await viewer.ShowAsync(Png(this));
        var first = (Bitmap)ImageOf(viewer).Source!;
        await viewer.ShowAsync(Png(this));
        var second = (Bitmap)ImageOf(viewer).Source!;
        Assert.Throws<ObjectDisposedException>(() => first.Size);
        Assert.AreEqual(new Size(10, 10), second.Size, "表示中の画像は破棄しない");

        viewer.Clear();
        Assert.Throws<ObjectDisposedException>(() => second.Size);
    });

    [TestMethod]
    public Task 動画を表示し次の表示で破棄する() => RunOnUI(async () =>
    {
        var playback = new FakePlayback();
        var viewer = new MediaViewerControl { PlaybackFactory = new FakeFactory(() => playback) };
        await viewer.ShowAsync(Entry("a.vid"));
        Assert.AreSame(playback.Bitmap, ImageOf(viewer).Source);

        await viewer.ShowAsync(Png(this));
        Assert.IsTrue(playback.Disposed);
        Assert.AreNotSame(playback.Bitmap, ImageOf(viewer).Source);
    });

    [TestMethod]
    public Task 開いている間に取り消された動画は表示せずに破棄する() => RunOnUI(async () =>
    {
        using var cts = new CancellationTokenSource();
        var playback = new FakePlayback();
        var viewer = new MediaViewerControl
        {
            PlaybackFactory = new FakeFactory(() =>
            {
                cts.Cancel();
                return playback;
            })
        };
        await viewer.ShowAsync(Png(this));
        var before = ImageOf(viewer).Source;

        await viewer.ShowAsync(Entry("a.vid"), cts.Token);
        Assert.IsTrue(playback.Disposed);
        Assert.AreSame(before, ImageOf(viewer).Source);
    });

    [TestMethod]
    public Task 動画を開けない場合は表示を消す() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl
        {
            PlaybackFactory = new FakeFactory(() => throw new InvalidOperationException())
        };
        await viewer.ShowAsync(Png(this));
        await viewer.ShowAsync(Entry("a.vid"));
        Assert.IsNull(ImageOf(viewer).Source);
    });

    [TestMethod]
    public Task 操作バーの音量は再生中のものと連動する() => RunOnUI(() =>
    {
        var playback = new FakePlayback();
        var bar = new MediaControlBar();
        var slider = bar.FindControl<Slider>("VolumeSlider")!;
        bar.SetMedia(playback);
        bar.NotifyPointerActivity();
        Assert.IsTrue(slider.IsVisible);
        Assert.AreEqual(30, slider.Value);

        slider.Value = 70;
        Assert.AreEqual(70, playback.Volume);

        bar.SetMedia(null);
        Assert.IsFalse(bar.IsVisible);
        return Task.CompletedTask;
    });
}
