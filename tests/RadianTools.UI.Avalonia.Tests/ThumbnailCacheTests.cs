using Avalonia.Media.Imaging;
using Microsoft.Data.Sqlite;
using RadianTools.UI.Imaging;
using SkiaSharp;

namespace RadianTools.UI.Tests;

/// <summary>サムネイルのキャッシュ。保存先は、必ずテスト用の一時フォルダにする</summary>
[TestClass]
public class ThumbnailCacheTests : TestBase
{
    private static readonly TimeSpan _slow = TimeSpan.FromSeconds(1);

    private string DatabasePath => Path.Combine(Folder, "thumbnails.sqlite");

    private ThumbnailCacheInfo Info => new() { Folder = Folder };

    private static ThumbnailKey Key(string path, long time = 1) => new(path, 160, 120, time, 1000);

    private static Bitmap CreateBitmap()
        => new(new MemoryStream(Samples.Image(SKEncodedImageFormat.Png, 16, 12, SKColors.Red)));

    private async Task AddAsync(ThumbnailCacheInfo info, TimeSpan time, params ThumbnailKey[] keys)
    {
        var factory = new ThumbnailFactory(info);
        foreach (var key in keys)
            factory.Add(key, CreateBitmap(), time, isSkipped: false);
        await factory.CompleteAsync();
    }

    private static async Task<CachedThumbnail> GetAsync(ThumbnailCacheInfo info, ThumbnailKey key)
    {
        var factory = new ThumbnailFactory(info);
        var result = await factory.GetAsync(key, CancellationToken.None);
        await factory.CompleteAsync();
        return result;
    }

    private long Execute(string sql, object? value = null)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$value", value ?? DBNull.Value);
        return command.ExecuteScalar() as long? ?? 0;
    }

    [TestMethod]
    public async Task 保存して取り出す()
    {
        await AddAsync(Info, _slow, Key(@"C:\a\1.jpg"));

        var cached = await GetAsync(Info, Key(@"C:\a\1.jpg"));
        Assert.AreEqual(new Avalonia.PixelSize(16, 12), cached.Bitmap?.PixelSize);
        Samples.AssertColor(SKColors.Red, cached.Bitmap!.GetPixel(8, 6), 6);

        Assert.IsNull((await GetAsync(Info, Key(@"C:\a\2.jpg"))).Bitmap);
        Assert.IsNull((await GetAsync(Info, Key(@"C:\a\1.jpg", time: 2))).Bitmap, "更新されたファイルには使わない");
    }

    [TestMethod]
    public async Task すぐに作れる場合は記録だけにする()
    {
        await AddAsync(Info, TimeSpan.FromMilliseconds(1), Key("fast"));

        var cached = await GetAsync(Info, Key("fast"));
        Assert.IsNull(cached.Bitmap);
        Assert.IsTrue(cached.IsSkipped);
    }

    [TestMethod]
    public async Task 登録済みかどうかを調べる()
    {
        await AddAsync(Info, _slow, Key("slow"));
        await AddAsync(Info, TimeSpan.Zero, Key("fast"));

        var factory = new ThumbnailFactory(Info);
        Assert.IsTrue(await factory.ContainsAsync(Key("slow"), CancellationToken.None));
        Assert.IsTrue(await factory.ContainsAsync(Key("fast"), CancellationToken.None), "記録だけの場合");
        Assert.IsFalse(await factory.ContainsAsync(Key("slow", time: 2), CancellationToken.None));
        Assert.IsFalse(factory.IsClosed);
        await factory.CompleteAsync();
        Assert.IsTrue(factory.IsClosed);
    }

    [TestMethod]
    public async Task 破棄を頼んだ画像は書き込んだ後に破棄し取り出された場合は残す()
    {
        var factory = new ThumbnailFactory(Info);
        var (unused, taken) = (CreateBitmap(), CreateBitmap());
        factory.Add(Key("taken"), taken, _slow, isSkipped: false, dispose: true);
        var cached = await factory.GetAsync(Key("taken"), CancellationToken.None);
        factory.Add(Key("unused"), unused, _slow, isSkipped: false, dispose: true);
        await factory.CompleteAsync();

        // 先に書き込みが終わった場合は、保存されたものから読むため、別の画像になる
        Assert.AreEqual(new Avalonia.PixelSize(16, 12), cached.Bitmap!.PixelSize);
        Assert.ThrowsExactly<ObjectDisposedException>(() => unused.CreateScaledBitmap(new Avalonia.PixelSize(4, 4)));
        Assert.IsNotNull((await GetAsync(Info, Key("unused"))).Bitmap);
    }

    [TestMethod]
    public async Task 保存期間を過ぎたものを削除する()
    {
        await AddAsync(Info, _slow, Key("old"), Key("new"));
        Execute("UPDATE Thumbnails SET LastAccess = $value WHERE Path = 'old'", DateTime.UtcNow.AddDays(-31).Ticks);

        Assert.IsNotNull((await GetAsync(Info with { RetentionDays = 0 }, Key("new"))).Bitmap);
        Assert.AreEqual(2, Execute("SELECT count(*) FROM Thumbnails"), "0 は無期限");

        Assert.IsNotNull((await GetAsync(Info, Key("new"))).Bitmap);
        Assert.AreEqual(0, Execute("SELECT count(*) FROM Thumbnails WHERE Path = 'old'"));
        Assert.AreEqual(1, Execute("SELECT count(*) FROM Thumbnails WHERE Path = 'new'"));
    }

    [TestMethod]
    public async Task 最大サイズを超えたら古いものから削除する()
    {
        // 削除は 500 件単位で行われるため、それより多く登録しておく（1件 2KB、1200 件で約 2.4MB）
        await AddAsync(Info, _slow, Key("first"));
        Execute("""
            WITH RECURSIVE Numbers(N) AS (SELECT 1 UNION ALL SELECT N + 1 FROM Numbers WHERE N < 1200)
            INSERT INTO Thumbnails (Path, Width, Height, LastWriteTime, Length, LastAccess, Image)
            SELECT N, 160, 120, 1, 1000, $value + N, zeroblob(2000) FROM Numbers
            """, DateTime.UtcNow.AddHours(-1).Ticks);

        await AddAsync(Info with { MaxSizeMB = 1 }, _slow);

        Assert.IsLessThanOrEqualTo(1024 * 1024, Execute("SELECT sum(length(Image)) FROM Thumbnails"));
        Assert.IsGreaterThan(100, Execute("SELECT count(*) FROM Thumbnails"), "消しすぎない");
        Assert.AreEqual(0, Execute("SELECT count(*) FROM Thumbnails WHERE Path = '1'"));
        Assert.AreEqual(1, Execute("SELECT count(*) FROM Thumbnails WHERE Path = '1200'"));
    }

    [TestMethod]
    public async Task 異なる版や壊れたキャッシュは作り直す()
    {
        await AddAsync(Info, _slow, Key("a"));
        Execute("PRAGMA user_version = 1");
        Assert.IsNull((await GetAsync(Info, Key("a"))).Bitmap);

        SqliteConnection.ClearAllPools();
        File.WriteAllBytes(DatabasePath, Enumerable.Repeat((byte)'x', 10_000).ToArray());
        await AddAsync(Info, _slow, Key("b"));
        Assert.IsNotNull((await GetAsync(Info, Key("b"))).Bitmap);
    }

    [TestMethod]
    public async Task フォルダごとの集計と削除()
    {
        await AddAsync(Info, _slow, Key(@"C:\a\1.jpg"), Key(@"C:\a\2.jpg"), Key(@"C:\a\sub\3.jpg"), Key(@"C:\b.zip/x/4.jpg"));

        var folders = await ThumbnailCacheManager.GetFoldersAsync(Folder);
        CollectionAssert.AreEquivalent(
            new[] { (@"C:\a", 2), (@"C:\a\sub", 1), (@"C:\b.zip\x", 1) }, folders.Select(x => (x.Path, x.ImageCount)).ToArray());

        await ThumbnailCacheManager.DeleteFoldersAsync(Folder, [@"C:\A", @"C:\b.zip\x"]);
        folders = await ThumbnailCacheManager.GetFoldersAsync(Folder);
        Assert.AreEqual(@"C:\a\sub", folders.Single().Path);
    }

    [TestMethod]
    public async Task キャッシュのファイルをすべて削除する()
    {
        await AddAsync(Info, _slow, Key("a"));
        await ThumbnailFactory.DeleteFilesAsync(Folder);

        Assert.IsEmpty(Directory.GetFiles(Folder));
        Assert.IsEmpty(await ThumbnailCacheManager.GetFoldersAsync(Folder));
    }
}
