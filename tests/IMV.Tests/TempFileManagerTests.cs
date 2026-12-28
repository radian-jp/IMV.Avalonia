using IMV.IO;
using RadianTools.UI.IO;
using RadianTools.UI.Tests;

namespace IMV.Tests;

[TestClass]
public class TempFileManagerTests : TestBase
{
    /// <summary>開いたときの動作を差し替えられるファイル</summary>
    private sealed class FakeEntry(Func<Stream> open) : IFileEntry
    {
        public int OpenCount { get; private set; }
        public string DisplayName => "a.mp4";
        public string LogicalPath => @"Z:\a.zip/a.mp4";
        public long Length => 3;
        public DateTime LastWriteTimeUtc => default;

        public Task<Stream> OpenReadAsync(CancellationToken token = default)
        {
            OpenCount++;
            return Task.FromResult(open());
        }
    }

    /// <summary>1バイトを渡した後、キャンセルされるまで待つ Stream</summary>
    private sealed class WaitingStream : MemoryStream
    {
        private bool _started;

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken token)
        {
            await destination.WriteAsync(new byte[] { 1 }, token);
            _started = true;
            await Task.Delay(Timeout.Infinite, token);
        }

        public bool Started => _started;
    }

    private string Root => Path.Combine(Folder, "temp");

    [TestMethod]
    public async Task 展開済みのファイルは使い回し消えていれば展開し直す()
    {
        var manager = new TempFileManager(Root);
        var entry = new FakeEntry(() => new MemoryStream([1, 2, 3]));

        var path = await manager.CreateFromEntryAsync(entry);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        Assert.AreEqual(path, await manager.CreateFromEntryAsync(entry));
        Assert.AreEqual(1, entry.OpenCount);

        File.Delete(path);
        Assert.IsTrue(File.Exists(await manager.CreateFromEntryAsync(entry)));
        Assert.AreEqual(2, entry.OpenCount);

        manager.Cleanup();
        Assert.IsFalse(Directory.Exists(Root));
    }

    [TestMethod]
    public async Task 失敗しても次は展開し直す()
    {
        var manager = new TempFileManager(Root);
        var fail = true;
        var entry = new FakeEntry(() => fail ? throw new IOException() : new MemoryStream([1, 2, 3]));

        await Assert.ThrowsExactlyAsync<IOException>(() => manager.CreateFromEntryAsync(entry));
        fail = false;
        Assert.IsTrue(File.Exists(await manager.CreateFromEntryAsync(entry)));
    }

    [TestMethod]
    [Timeout(30_000)]
    public async Task キャンセルすると途中のファイルを残さず待っていた側は展開し直す()
    {
        var manager = new TempFileManager(Root);
        var waiting = new WaitingStream();
        var first = true;
        var entry = new FakeEntry(() =>
        {
            var stream = first ? waiting : new MemoryStream([1, 2, 3]);
            first = false;
            return stream;
        });

        using var cts = new CancellationTokenSource();
        var canceled = manager.CreateFromEntryAsync(entry, cts.Token);
        var other = manager.CreateFromEntryAsync(entry);
        while (!waiting.Started)
            await Task.Delay(10);

        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled);
        var path = await other;
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFiles(Root));
    }
}
