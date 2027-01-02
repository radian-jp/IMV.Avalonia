using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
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

    private static ColorManagedImage ImageOf(MediaViewerControl viewer) => viewer.FindControl<ColorManagedImage>("PART_Image")!;

    [TestMethod]
    public Task 大きさを変えずに回し指定した範囲だけに表示する() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl();
        await viewer.ShowAsync(Entry("wide.png", Samples.Image(SKEncodedImageFormat.Png, 20, 10, SKColors.Red)));
        viewer.Width = viewer.Height = 200;
        var window = new Window { Content = viewer, Width = 300, Height = 300, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        viewer.UpdateLayout();
        Assert.AreEqual(new Rect(0, 50, 200, 100), viewer.RotatedImageBounds);

        viewer.Rotation = 90;
        var bounds = viewer.RotatedImageBounds;
        Assert.AreEqual(50, bounds.X, 1e-6);
        Assert.AreEqual(0, bounds.Y, 1e-6);
        Assert.AreEqual(100, bounds.Width, 1e-6);
        Assert.AreEqual(200, bounds.Height, 1e-6);
        Assert.IsFalse(viewer.ClipToBounds);

        // 回転や拡大とは別に、コントロールの位置を基準にして切り取る
        using var bitmap = new RenderTargetBitmap(new PixelSize(300, 300));
        viewer.ViewMatrix = Matrix.CreateScale(2, 2) * Matrix.CreateTranslation(-100, -100);
        viewer.ImageClip = new Rect(-1000, -1000, 1100, 2000);
        Assert.AreEqual(new Rect(-1000, -1000, 1100, 2000), viewer.ImageClip);
        bitmap.Render(window);
        var origin = viewer.TranslatePoint(default, window)!.Value;
        Samples.AssertColor(SKColors.Red, bitmap.GetPixel((int)origin.X + 90, (int)origin.Y + 100));
        Assert.AreNotEqual(SKColors.Red, bitmap.GetPixel((int)origin.X + 110, (int)origin.Y + 100));
        viewer.ImageClip = null;
        bitmap.Render(window);
        Samples.AssertColor(SKColors.Red, bitmap.GetPixel((int)origin.X + 110, (int)origin.Y + 100));
        viewer.Clear();
        window.Close();
    });

    [TestMethod]
    public Task 表示中のフレームを複製する() => RunOnUI(async () =>
    {
        var playback = new FakePlayback();
        var viewer = new MediaViewerControl { PlaybackFactory = new FakeFactory(() => playback) };
        Assert.IsNull(viewer.CaptureFrame());
        await viewer.ShowAsync(Png(this));
        Assert.IsNull(viewer.CaptureFrame(), "静止画は、元のファイルを使う");

        await viewer.ShowAsync(Entry("a.vid"));
        Fill(255);
        using var frame = viewer.CaptureFrame()!;
        Fill(0);
        Assert.AreEqual(playback.Bitmap.PixelSize, frame.PixelSize);
        Samples.AssertColor(SKColors.White, frame.GetPixel(3, 3));

        // 透明度のない動画でも、回した画像は不透明になる
        using var rotated = BitmapRotator.Rotate(frame, 90);
        Samples.AssertColor(SKColors.White, rotated.GetPixel(0, 0));
        viewer.Clear();
        Assert.IsNull(viewer.CaptureFrame());

        // 使わない透明度の部分は、LibVLC と同じく 0 のままにする
        void Fill(byte value)
        {
            using var buffer = playback.Bitmap.Lock();
            for (var i = 0; i < buffer.RowBytes * buffer.Size.Height; i++)
                System.Runtime.InteropServices.Marshal.WriteByte(buffer.Address, i, i % 4 == 3 ? (byte)0 : value);
        }
    });

    [TestMethod]
    public Task 操作バーを取り外しても動画に合わせて表示する() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl { PlaybackFactory = new FakeFactory(() => new FakePlayback()) };
        var bar = viewer.DetachControlBar();
        Assert.IsNull(bar.Parent);
        viewer.ShowControlBar();
        Assert.IsFalse(bar.IsVisible, "再生していなければ表示しない");
        await viewer.ShowAsync(Entry("a.vid"));
        viewer.ShowControlBar();
        Assert.IsTrue(bar.IsVisible);
        viewer.Clear();
        Assert.IsFalse(bar.IsVisible);
    });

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
    public Task なくなったファイルでは理由を表示できる() => RunOnUI(async () =>
    {
        var viewer = new MediaViewerControl();
        var missing = new DirectoryFileEntry(Path.Combine(Folder, "ない.png"));
        await viewer.ShowAsync(Png(this));
        Assert.IsFalse(viewer.IsEmpty);

        await viewer.ShowAsync(missing);
        Assert.IsTrue(viewer.IsEmpty);
        viewer.Message = "見つかりません";

        var existing = Png(this);
        await viewer.ShowAsync(existing);
        Assert.IsTrue(string.IsNullOrEmpty(viewer.Message), "次の画像には重ねない");

        Assert.IsTrue(missing.IsMissing());
        Assert.IsTrue(new ZipFileEntry(Path.Combine(Folder, "ない.zip"), 1, "a.png").IsMissing());
        Assert.IsFalse(new DirectoryFileEntry(WriteFile("ある.png")).IsMissing());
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
