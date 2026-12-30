using Avalonia.Controls;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Windows;
using SkiaSharp;

namespace RadianTools.UI.Tests;

/// <summary>スマートフォンなどの機器の中のファイル。機器の代わりに <see cref="FakePortableShell"/> を使う</summary>
[TestClass]
public class PortableDeviceTests : TestBase
{
    private static int _number;

    // 見つけたフォルダはテストの間も覚えているため、機器の名前を毎回変える
    private readonly string _device = $"Phone{_number++}";
    private readonly FakePortableShell _shell = new();
    private IPortableShell _original = null!;

    private string PathOf(string path) => $@"PC\{_device}\{path}";

    [TestInitialize]
    public void Setup()
    {
        _original = PortableDevices.Shell;
        PortableDevices.Shell = _shell;
        _shell.Add($@"{_device}\Storage\DCIM\Camera\b.jpg", Samples.Image(SKEncodedImageFormat.Jpeg, 40, 20, SKColors.Red));
        _shell.Add($@"{_device}\Storage\DCIM\Camera\a.jpg", Samples.Image(SKEncodedImageFormat.Jpeg, 40, 20, SKColors.Blue));
        _shell.Add($@"{_device}\Storage\DCIM\Camera\c.mp4", [1]);
        _shell.Add($@"{_device}\Storage\DCIM\Camera\d.txt", [1]);
        _shell.Add($@"{_device}\Storage\DCIM\Old");
        _shell.Add($@"{_device}\Storage\x.zip", [1]);
    }

    [TestCleanup]
    public void Cleanup() => PortableDevices.Shell = _original;

    [TestMethod]
    public void パスの形を判定する()
    {
        Assert.IsTrue(PortableDevices.IsPortablePath(@"PC\Phone"));
        Assert.IsFalse(PortableDevices.IsPortablePath(@"C:\PC\Phone"));
        Assert.IsFalse(PortableDevices.IsPortablePath(@"PCX\Phone"));
        Assert.IsFalse(PortableDevices.IsPortablePath(null));

        Assert.AreEqual(@"PC\Phone", PortableDevices.GetDevicePath(@"PC\Phone\DCIM\Camera"));
        Assert.IsNull(PortableDevices.GetDevicePath(@"C:\PC\Phone"));
        Assert.AreEqual(@"PC\Phone\DCIM", PortableDevices.GetParent(@"PC\Phone\DCIM\Camera"));
        Assert.IsNull(PortableDevices.GetParent(@"PC\Phone"));

        // 機器の中の ZIP は、フォルダとして開かない
        Assert.AreEqual(FileSourceKind.Portable, FileSourceFactory.Create(@"PC\Phone\x.zip").Kind);
    }

    [TestMethod]
    public void フォルダとファイルを開く()
    {
        Assert.AreEqual((PathOf(@"Storage\DCIM"), null), PortableDevices.Open(PathOf(@"storage\dcim")));
        Assert.AreEqual((PathOf(@"Storage\DCIM\Camera"), "a.jpg"), PortableDevices.Open(PathOf(@"Storage\DCIM\Camera\A.JPG")));
        Assert.IsNull(PortableDevices.Open(PathOf(@"Storage\None")));
        Assert.IsNull(PortableDevices.Open(@"PC\None\Storage"));
        Assert.IsNull(PortableDevices.Open("PC"));
    }

    [TestMethod]
    public async Task 開いたフォルダは読み込み直さずに列挙する()
    {
        PortableDevices.Open(PathOf(@"Storage\DCIM\Camera"));
        _shell.Calls.Clear();
        var enumerator = FileEnumeratorFactory.Create(PathOf(@"Storage\DCIM\Camera"));
        var files = enumerator.Enumerate().ToArray();
        CollectionAssert.AreEquivalent(new[] { "a.jpg", "b.jpg", "c.mp4", "d.txt" }, files.Select(x => x.DisplayName).ToArray());
        Assert.IsFalse(enumerator.EnumerateFolders().Any());
        Assert.IsEmpty(_shell.Calls);

        // 続けて開いても、機器からの読み込みは1回だけ
        var photo = files.First(x => x.DisplayName == "a.jpg");
        Assert.AreEqual(PathOf(@"Storage\DCIM\Camera\a.jpg"), photo.LogicalPath);
        using var first = await photo.OpenReadAsync();
        using var second = await photo.OpenReadAsync();
        Assert.AreEqual(photo.Length, second.Length);
        CollectionAssert.AreEqual(new[] { "読込 a.jpg" }, _shell.Calls.ToArray());
    }

    [TestMethod]
    public void つなぎ直した後は機器からたどり直す()
    {
        var path = PathOf(@"Storage\DCIM\Camera");
        Assert.IsNotNull(PortableDevices.Open(path));

        _shell.Disconnected = true;
        Assert.IsNull(PortableDevices.Open(path));

        _shell.Disconnected = false;
        _shell.Connection++;
        Assert.AreEqual((path, null), PortableDevices.Open(path));
    }

    [TestMethod]
    public async Task 取り外した後の読み込みは例外になる()
    {
        PortableDevices.Open(PathOf(@"Storage\DCIM\Camera"));
        var file = FileEnumeratorFactory.Create(PathOf(@"Storage\DCIM\Camera")).Enumerate().First();
        _shell.Disconnected = true;
        await Assert.ThrowsExactlyAsync<IOException>(() => file.OpenReadAsync());
    }

    [TestMethod]
    public Task 一覧に写真とフォルダだけを表示し1つずつ読み込む() => RunOnUI(async () =>
    {
        PortableDevices.Open(PathOf(@"Storage\DCIM\Camera"));
        var list = new ThumbnailListView { ImageFactory = new AnyFactory(), LoadThreads = 4 };
        var window = new Window { Width = 660, Height = 500, Content = list };
        window.Show();
        list.Folder = PathOf(@"Storage\DCIM\Camera");
        CollectionAssert.AreEqual(new[] { "a.jpg", "b.jpg" }, list.Items.Select(x => x.DisplayName).ToArray());

        for (var i = 0; i < 500 && list.Items.Any(x => x.Thumbnail == null); i++)
            await Task.Delay(10);
        Assert.IsTrue(list.Items.All(x => x.Thumbnail != null));
        Assert.AreEqual(1, _shell.MaxConcurrency);
        window.Close();
    });

    [TestMethod]
    public Task フォルダのサムネイルは写真の後に直下の最初の画像で作る() => RunOnUI(async () =>
    {
        _shell.Add($@"{_device}\Storage\DCIM\top1.jpg", Samples.Image(SKEncodedImageFormat.Jpeg, 40, 20, SKColors.Red));
        _shell.Add($@"{_device}\Storage\DCIM\top2.jpg", Samples.Image(SKEncodedImageFormat.Jpeg, 40, 20, SKColors.Red));
        _shell.Add($@"{_device}\Storage\DCIM\Movies\m.mp4", [1]);
        PortableDevices.Open(PathOf(@"Storage\DCIM"));
        _shell.Calls.Clear();
        var list = new ThumbnailListView { ImageFactory = new AnyFactory(), LoadThreads = 1 };
        var window = new Window { Width = 660, Height = 500, Content = list };
        window.Show();
        list.Folder = PathOf(@"Storage\DCIM");
        var folders = list.FindControl<ListBox>("PART_ListBox")!.ItemsSource!.Cast<ThumbnailItemViewModel>()
            .Where(x => x.FolderPath != null).ToDictionary(x => x.DisplayName);

        for (var i = 0; i < 500 && !folders.Values.All(x => x.Thumbnail != null || x.HasNoThumbnail); i++)
            await Task.Delay(10);

        // 列挙した順で最初の画像を使う。動画だけのフォルダと空のフォルダは、アイコンのまま
        Assert.IsNotNull(folders["Camera"].Thumbnail);
        Assert.IsTrue(folders["Movies"].HasNoThumbnail);
        Assert.IsTrue(folders["Old"].HasNoThumbnail);
        var calls = _shell.Calls.Distinct().ToArray();
        CollectionAssert.AreEquivalent(
            new[] { "読込 top1.jpg", "読込 top2.jpg", "検索 Camera", "読込 b.jpg", "検索 Movies", "検索 Old" }, calls);
        CollectionAssert.AreEquivalent(new[] { "読込 top1.jpg", "読込 top2.jpg" }, calls[..2]);
        Assert.AreEqual(1, _shell.MaxConcurrency);
        window.Close();
    });

    [TestMethod]
    public void 調べる数の上限を超えたら画像を探すのをやめる()
    {
        PortableDevices.Open(PathOf(@"Storage\DCIM"));
        static bool IsText(string name) => name.EndsWith(".txt");
        var path = PathOf(@"Storage\DCIM\Camera");
        Assert.AreEqual($@"{path}\d.txt", PortableDevices.FindFile(path, IsText, 4, default)?.LogicalPath);
        Assert.IsNull(PortableDevices.FindFile(path, IsText, 3, default));

        _shell.Disconnected = true;
        Assert.IsNull(PortableDevices.FindFile(path, IsText, 4, default));
    }

    [TestMethod]
    public async Task 別のフォルダを開くと画像を探す処理を中止する()
    {
        PortableDevices.Open(PathOf(@"Storage\DCIM"));
        using var started = new ManualResetEventSlim();
        _shell.Finding = token =>
        {
            started.Set();
            token.WaitHandle.WaitOne(5000);
            token.ThrowIfCancellationRequested();
        };
        var find = Task.Run(() => PortableDevices.FindFile(PathOf(@"Storage\DCIM\Camera"), _ => true, 50, default));
        Assert.IsTrue(started.Wait(5000));

        Assert.IsNotNull(PortableDevices.Open(PathOf("Storage")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => find);
    }

    [TestMethod]
    public Task ツリーの機器は中身が見えるまで開き直せる() => RunOnUI(async () =>
    {
        var locked = $"{_device}L";
        _shell.Add(locked);
        var factory = new WindowsFolderItemFactory();
        var items = factory.GetDeviceItems().ToArray();
        CollectionAssert.AreEqual(new[] { _device, locked }, items.Select(x => x.DisplayName).ToArray());

        var device = new FolderTreeItemViewModel(factory, items[1], null);
        await device.LoadChildrenAsync();
        Assert.IsTrue(device.Children.Single().Item.IsDummy);

        _shell.Add($@"{locked}\Storage");
        await device.LoadChildrenAsync();
        Assert.AreEqual($@"PC\{locked}\Storage", device.Children.Single().FilePath);
    });

    /// <summary>動画も含め、テキスト以外を作れるファクトリ</summary>
    private sealed class AnyFactory : IImageFactory
    {
        private readonly RsImageFactory _inner = new();

        public bool CanCreate(string fileName, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IImageFactory? factory)
        {
            factory = fileName.EndsWith(".txt") ? null : this;
            return factory != null;
        }

        public Task<Avalonia.Media.Imaging.Bitmap?> CreateThumbnailAsync(string fileName, Stream image, Avalonia.Size size, CancellationToken token)
            => _inner.CreateThumbnailAsync(fileName, image, size, token);
        public Task<Avalonia.Media.Imaging.Bitmap?> CreateImageAsync(string fileName, Stream image, CancellationToken token)
            => _inner.CreateImageAsync(fileName, image, token);
        public Avalonia.Media.Imaging.Bitmap? CreateThumbnail(string fileName, Stream image, Avalonia.Size size) => _inner.CreateThumbnail(fileName, image, size);
        public Avalonia.Media.Imaging.Bitmap? CreateImage(string fileName, Stream image) => _inner.CreateImage(fileName, image);
        public void Dispose() { }
    }
}
