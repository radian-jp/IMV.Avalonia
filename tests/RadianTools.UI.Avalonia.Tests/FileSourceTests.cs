using RadianTools.UI.Imaging;
using RadianTools.UI.Windows.Interop;
using RadianTools.UI.IO;
using SkiaSharp;
using System.Collections.Concurrent;
using System.Text;

namespace RadianTools.UI.Tests;

/// <summary>ZIP、PDF、TIFF の判定と列挙</summary>
[TestClass]
public class FileSourceTests : TestBase
{
    private static string[] GetNames(string folder)
        => FileEnumeratorFactory.Create(folder).Enumerate().Select(x => x.DisplayName).Order(StringComparer.Ordinal).ToArray();

    private static string[] GetFolders(string folder)
        => FileEnumeratorFactory.Create(folder).EnumerateFolders().Order(StringComparer.Ordinal).ToArray();

    [TestMethod]
    public void ZIPの階層ごとに列挙する()
    {
        var zip = WriteFile("a.zip", Samples.Zip(
            ("a.jpg", [1]), ("sub/b.jpg", [1]), ("sub/deep/c.jpg", [1]), ("sub/doc.pdf", [1]), ("empty/", [])));

        CollectionAssert.AreEqual(new[] { "a.jpg" }, GetNames(zip));
        CollectionAssert.AreEqual(new[] { zip + @"\empty", zip + @"\sub" }, GetFolders(zip));
        CollectionAssert.AreEqual(new[] { "b.jpg", "doc.pdf" }, GetNames(zip + @"\sub"));
        CollectionAssert.AreEqual(new[] { zip + @"\sub\deep", zip + @"\sub\doc.pdf" }, GetFolders(zip + @"\sub"));
    }

    [TestMethod]
    [DataRow(932)]
    [DataRow(65001)]
    public void ZIPの日本語のファイル名(int codePage)
    {
        var data = Samples.Zip(Encoding.GetEncoding(codePage), ("写真/表紙ソ.jpg", [1, 2, 3], true));
        var zip = WriteFile("a.zip", data);

        CollectionAssert.AreEqual(new[] { zip + @"\写真" }, GetFolders(zip));
        CollectionAssert.AreEqual(new[] { "表紙ソ.jpg" }, GetNames(zip + @"\写真"));
    }

    [TestMethod]
    public void ZIPの項目ごとに文字コードが違うファイル名()
    {
        // 2つの名前は、どちらも 10 バイト。1つ目だけを UTF-8 に書き換え、そのことを示すフラグを立てる
        var data = Samples.Zip(Encoding.GetEncoding(932), ("AAAAAA.jpg", [1], true), ("写真ソ.jpg", [2], true));
        var before = "AAAAAA.jpg"u8;
        var local = data.AsSpan().IndexOf(before);
        var central = data.AsSpan().LastIndexOf(before);
        "表紙.jpg"u8.CopyTo(data.AsSpan(local));
        "表紙.jpg"u8.CopyTo(data.AsSpan(central));
        data[local - 30 + 7] |= 0x08;
        data[central - 46 + 9] |= 0x08;

        var entries = FileEnumeratorFactory.Create(WriteFile("a.zip", data)).Enumerate();
        CollectionAssert.AreEqual(new[] { "表紙.jpg", "写真ソ.jpg" }, entries.Select(x => x.DisplayName).ToArray());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ZIPの中のファイルを読み込む(bool compress)
    {
        var data = Enumerable.Range(0, 100_000).Select(x => (byte)(x * 7 / 3)).ToArray();
        var zip = WriteFile("a.zip", Samples.Zip(Encoding.UTF8, ("first.bin", [9, 9], compress), ("b.bin", data, compress)));
        var entry = FileEnumeratorFactory.Create(zip).Enumerate().Single(x => x.DisplayName == "b.bin");

        CollectionAssert.AreEqual(data, await entry.ReadAllBytesAsync());

        // 無圧縮の場合は、途中から直接読み取れる
        await using var stream = await entry.OpenReadAsync();
        Assert.AreEqual(!compress, stream.CanSeek);
        if (!compress)
        {
            stream.Seek(-10, SeekOrigin.End);
            var tail = new byte[20];
            Assert.AreEqual(10, stream.ReadAtLeast(tail, tail.Length, throwOnEndOfStream: false));
            CollectionAssert.AreEqual(data[^10..], tail[..10]);
        }
    }

    /// <summary>壊れた画像も読める範囲で表示するため、.NET の版に関係なく、エラーにせずに読み取る。</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task 内容が壊れたZIPも読み込む(bool compress)
    {
        var random = new Random(1);
        var data = Enumerable.Range(0, 100_000).Select(_ => (byte)random.Next(64)).ToArray();
        var zip = Samples.Zip(Encoding.UTF8, ("a.bin", data, compress));
        zip[zip.Length / 2] ^= 0xFF;
        var entry = FileEnumeratorFactory.Create(WriteFile("a.zip", zip)).Enumerate().Single();

        var actual = new byte[data.Length];
        await using var stream = await entry.OpenReadAsync();
        await stream.ReadExactlyAsync(actual);
        CollectionAssert.AreNotEqual(data, actual);
        CollectionAssert.AreEqual(data[..40_000], actual[..40_000]);
    }

    [TestMethod]
    public async Task 記録された大きさを超えて展開しない()
    {
        // ZIP の目次に記録された、展開後の大きさだけを書き換える
        var zip = Samples.Zip(Encoding.UTF8, ("a.bin", new byte[1_000_000], true));
        var directory = BitConverter.ToInt32(zip, zip.Length - 6);
        BitConverter.GetBytes(1000).CopyTo(zip, directory + 24);

        var entry = FileEnumeratorFactory.Create(WriteFile("a.zip", zip)).Enumerate().Single();
        Assert.AreEqual(1000, entry.Length);
        Assert.HasCount(1000, (await entry.ReadAllBytesAsync())!);
    }

    [TestMethod]
    public async Task 多数の項目のあるZIP()
    {
        // 名前の長さを変え、目次の中で項目の位置がずれないことを確かめる
        var files = Enumerable.Range(0, 3000)
            .Select(i => (Name: $"{new string('x', i % 90)}{i}.bin", Data: BitConverter.GetBytes(i * 7919), Compress: i % 2 == 0))
            .ToArray();
        var entries = FileEnumeratorFactory.Create(WriteFile("a.zip", Samples.Zip(Encoding.UTF8, files))).Enumerate().ToArray();
        foreach (var i in new[] { 0, 1, 1498, 1499, 2998, 2999 })
            CollectionAssert.AreEqual(files[i].Data, await entries[i].ReadAllBytesAsync(), files[i].Name);
    }

    [TestMethod]
    public async Task 拡張情報の付いた無圧縮のZIP()
    {
        // ファイル本体の前にある見出しにだけ、4 バイトの拡張情報を加える
        var data = Samples.Zip(Encoding.UTF8, ("a.bin", [1, 2, 3, 4, 5], false));
        const int nameEnd = 30 + 5;
        data = [.. data[..28], 4, 0, .. data[30..nameEnd], 0x99, 0x99, 0, 0, .. data[nameEnd..]];
        var directory = BitConverter.ToInt32(data, data.Length - 6);
        BitConverter.GetBytes(directory + 4).CopyTo(data, data.Length - 6);

        var entry = FileEnumeratorFactory.Create(WriteFile("a.zip", data)).Enumerate().Single();
        await using var stream = await entry.OpenReadAsync();
        Assert.IsTrue(stream.CanSeek);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5 }, await entry.ReadAllBytesAsync());
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(false, true)]
    public void TIFFのページ数の判定(bool littleEndian, bool big)
    {
        bool Check(params uint[] types)
            => TiffFile.HasMultiplePages(new DirectoryFileEntry(WriteFile("a.tif", Samples.Tiff(types, littleEndian, big))));

        Assert.IsFalse(Check(0));
        Assert.IsTrue(Check(0, 0));
        Assert.IsFalse(Check(0, 1), "縮小版はページに数えない");
        Assert.IsFalse(Check(0, 4), "マスクはページに数えない");
        Assert.IsTrue(Check(0, 1, 0));
    }

    [TestMethod]
    public void TIFFの判定は壊れたファイルでも終わる()
    {
        bool Check(byte[] data) => TiffFile.HasMultiplePages(new DirectoryFileEntry(WriteFile("a.tif", data)));
        var valid = Samples.Tiff([0, 0]);

        Assert.IsFalse(Check([]));
        Assert.IsFalse(Check([.. "II*\0"u8]));
        Assert.IsFalse(Check(new byte[100]));
        for (var length = 0; length < valid.Length / 2; length++)
            Assert.IsFalse(Check(valid[..length]));

        // 次のページの位置が、自分自身を指す
        var loop = Samples.Tiff([0]);
        BitConverter.GetBytes(BitConverter.ToInt32(loop, 4)).CopyTo(loop, loop.Length - 4);
        Assert.IsFalse(Check(loop));
    }

    [TestMethod]
    [DataRow("a.pdf")]
    [DataRow("a.tif")]
    public async Task ページの列挙と描画(string name)
    {
        var isPdf = FileSourceFactory.IsPdf(name);
        var data = isPdf ? Samples.Pdf(SKColors.Red, SKColors.Blue) : Samples.Tiff([0, 0]);
        var file = WriteFile(name, data);
        var zip = WriteFile("a.zip", Samples.Zip((name, data)));

        foreach (var path in new[] { file, $@"{zip}\{name}" })
        {
            var pages = FileEnumeratorFactory.Create(path).Enumerate().Cast<IRenderableFileEntry>().ToArray();
            CollectionAssert.AreEqual(new[] { "ページ 1", "ページ 2" }, pages.Select(x => x.DisplayName).ToArray());

            using var bitmap = await pages[1].RenderAsync(isPdf ? new Avalonia.Size(100, 100) : null);
            Assert.IsNotNull(bitmap);
            Assert.AreEqual(isPdf ? new Avalonia.PixelSize(50, 100) : new Avalonia.PixelSize(8, 4), bitmap.PixelSize);
            Samples.AssertColor(isPdf ? SKColors.Blue : new SKColor(200, 200, 200), bitmap.GetPixel(4, 2), 1);
        }
    }

    [TestMethod]
    public async Task PDFを画面に表示する大きさ()
    {
        using var document = new PagedDocument(new DirectoryFileEntry(WriteFile("a.pdf", Samples.Pdf(SKColors.Red))));
        using var bitmap = await Task.Run(() => document.RenderPage(0, null));

        // 小さなページは、長辺が 2400 になるように拡大する
        Assert.AreEqual(new Avalonia.PixelSize(1200, 2400), bitmap.PixelSize);
        Assert.ThrowsExactly<InvalidDataException>(() => document.RenderPage(1, null));
    }

    [TestMethod]
    public async Task PDFの解像度を変えると描き直す()
    {
        using var document = new PagedDocument(new DirectoryFileEntry(WriteFile("a.pdf", Samples.Pdf(SKColors.Red))));
        var entry = FileEnumeratorFactory.Create(Path.Combine(Folder, "a.pdf")).Enumerate().Single();
        using var factory = new RsImageFactory();
        using var image = await LoadedImage.LoadAsync(factory, entry, CancellationToken.None);
        Assert.IsTrue(await image!.IsCurrentAsync());
        try
        {
            PagedDocument.ViewDpi = 400;
            Assert.IsFalse(await image.IsCurrentAsync());
            using var bitmap = await Task.Run(() => document.RenderPage(0, null));
            Assert.AreEqual(new Avalonia.PixelSize(2400, 4800), bitmap.PixelSize);

            // サムネイルの大きさは変わらない
            using var thumbnail = await Task.Run(() => document.RenderPage(0, new Avalonia.Size(100, 100)));
            Assert.AreEqual(new Avalonia.PixelSize(50, 100), thumbnail.PixelSize);
        }
        finally
        {
            PagedDocument.ViewDpi = PagedDocument.DefaultViewDpi;
        }
        Assert.IsTrue(await image.IsCurrentAsync());
    }

    [TestMethod]
    public void 読み込み済みの文書は更新されるまで再利用する()
    {
        var path = WriteFile("a.pdf", Samples.Pdf(SKColors.Red));
        var first = PagedDocument.OpenShared(new DirectoryFileEntry(path));
        Assert.AreSame(first, PagedDocument.OpenShared(new DirectoryFileEntry(path)));

        // 開いている間も、ファイルを書き換えられる
        WriteFile("a.pdf", Samples.Pdf(SKColors.Red, SKColors.Blue));
        var second = PagedDocument.OpenShared(new DirectoryFileEntry(path));
        Assert.AreEqual(1, first.PageCount);
        Assert.AreEqual(2, second.PageCount);
    }

    [TestMethod]
    public void 後戻りできないデータを途中から読み取る()
    {
        var data = Enumerable.Range(0, 100_000).Select(x => (byte)(x * 7 / 3)).ToArray();
        using var stream = new SeekableBufferedStream(new ForwardOnlyStream(data), data.Length);
        var buffer = new byte[1000];
        foreach (var position in new[] { 70_000, 10, 32_000, 99_000 })
        {
            stream.Position = position;
            stream.ReadExactly(buffer);
            CollectionAssert.AreEqual(data[position..(position + buffer.Length)], buffer);
        }
        Assert.AreEqual(0, stream.Read(buffer, 0, buffer.Length));

        using var limited = new SeekableBufferedStream(new ForwardOnlyStream(data), data.Length, maxBufferSize: 40_000);
        limited.ReadExactly(buffer);
        limited.Position = 90_000;
        Assert.ThrowsExactly<IOException>(() => limited.ReadExactly(buffer));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task 途中の位置から読み取れる形で開く(bool compress)
    {
        var data = Enumerable.Range(0, 100_000).Select(x => (byte)(x * 7 / 3)).ToArray();
        var zip = WriteFile("a.zip", Samples.Zip(Encoding.UTF8, ("a.bin", data, compress)));
        var entry = FileEnumeratorFactory.Create(zip).Enumerate().Single();

        await using (var stream = await entry.OpenSeekableAsync())
        {
            Assert.AreEqual(data.Length, stream.Length);
            var tail = new byte[10];
            stream.Position = data.Length - tail.Length;
            stream.ReadExactly(tail);
            CollectionAssert.AreEqual(data[^10..], tail);
            stream.Position = 0;
            Assert.AreEqual(data[0], stream.ReadByte());
        }

        // 閉じた後は、ZIP を開いたままにしない
        File.Delete(zip);
    }

    [TestMethod]
    public async Task 裏で読む場合は大きいファイルを1つずつ開く()
    {
        const long limit = 64 * 1024 * 1024;
        var zip = WriteFile("a.zip", Samples.Zip(Encoding.UTF8, ("a.bin", new byte[33 * 1024 * 1024], true), ("b.bin", new byte[1000], true)));
        var entries = FileEnumeratorFactory.Create(zip).Enumerate().ToDictionary(x => x.DisplayName);
        var large = entries["a.bin"];

        var first = await large.OpenSeekableAsync(limit);
        var second = large.OpenSeekableAsync(limit);
        await Task.Delay(50);
        Assert.IsFalse(second.IsCompleted);

        // 小さいファイルと、利用者が開いたファイルは待たせない
        (await entries["b.bin"].OpenSeekableAsync(limit).WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        (await large.OpenSeekableAsync().WaitAsync(TimeSpan.FromSeconds(5))).Dispose();

        // 待っている間に取り消した場合
        using var cts = new CancellationTokenSource();
        var canceled = large.OpenSeekableAsync(limit, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);

        // 2回閉じても、次に待っている1つだけを開く
        first.Dispose();
        first.Dispose();
        using (await second.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            var third = large.OpenSeekableAsync(limit);
            await Task.Delay(50);
            Assert.IsFalse(third.IsCompleted);
            second.Result.Dispose();
            (await third.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        }

        // 上限を超える位置は読み取れない
        using var limited = await large.OpenSeekableAsync(1024 * 1024);
        limited.Position = 2 * 1024 * 1024;
        Assert.ThrowsExactly<IOException>(() => limited.ReadByte());
        limited.Dispose();
        File.Delete(zip);
    }

    /// <summary>圧縮されたファイルの展開で、画面が止まらないようにする</summary>
    [TestMethod]
    public Task ZIPの中の画像は別スレッドで展開する() => RunOnUI(async () =>
    {
        var thread = Environment.CurrentManagedThreadId;
        var entry = new RecordingEntry(Samples.Image(SKEncodedImageFormat.Png, 20, 10, SKColors.Red));
        using var bitmap = await new RsImageFactory().CreateImageFromEntryAsync(entry, CancellationToken.None);
        Assert.AreEqual(20, bitmap?.PixelSize.Width);
        Assert.IsNotEmpty(entry.Threads);
        Assert.DoesNotContain(thread, entry.Threads);
    });

    private sealed class RecordingEntry(byte[] data) : IFileEntry
    {
        public ConcurrentQueue<int> Threads { get; } = new();
        public string DisplayName => "a.png";
        public string LogicalPath => "a.png";
        public long Length => data.Length;
        public DateTime LastWriteTimeUtc => default;
        public Task<Stream> OpenReadAsync(CancellationToken token = default) => Task.FromResult<Stream>(new RecordingStream(data, Threads));

        private sealed class RecordingStream(byte[] data, ConcurrentQueue<int> threads) : MemoryStream(data)
        {
            public override bool CanSeek => false;
            public override int Read(byte[] buffer, int offset, int count)
            {
                threads.Enqueue(Environment.CurrentManagedThreadId);
                return base.Read(buffer, offset, count);
            }
        }
    }

    [TestMethod]
    public void 数字を含む名前の並び順()
    {
        string[] names = ["10.jpg", "2.jpg", "1.jpg", "a20.jpg", "a3.jpg"];
        CollectionAssert.AreEqual(
            new[] { "1.jpg", "2.jpg", "10.jpg", "a3.jpg", "a20.jpg" }, names.Order(NaturalStringComparer.Shared).ToArray());
    }

    private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 5000));
    }

    [TestMethod]
    [DataRow(@"\\server\share\a")]
    [DataRow(@"PC\機器\DCIM")]
    [DataRow("")]
    public void ドライブを調べられない場所はSSDとして扱わない(string path) => Assert.IsFalse(DriveSpeed.IsSsd(path));
}
