using Avalonia.Controls;
using IMV.Config;
using IMV.Views;
using RadianTools.UI.Imaging;
using System.Text.Json;

namespace IMV.Tests;

/// <summary>設定ファイルの形式。利用者の設定ファイルを読み書きしないよう、ファイルは一時フォルダに作る</summary>
[TestClass]
public class ConfigTests : TestBase
{
    private static IMVConfig Load(string json) => JsonSerializer.Deserialize(json, IMVConfigJsonContext.ConfigTypeInfo)!;

    [TestMethod]
    public void 過去のバージョンの設定を読み込む()
    {
        // 0.0.5 の形式に、さらに前の、今はない項目（SelectedTreePath）を加えたもの
        var config = Load("""
            {
              "MainWindowInfo": { "Left": 10, "Top": 20.5, "Width": 1200, "Height": 700, "State": "Maximized" },
              "TreeColumnWidth": 300,
              "SelectedTreePath": "PC\\C:",
              "LastFolder": "C:\\写真",
              "MaxHistory": 30,
              "MaxThumbnailSearchDepth": 2,
              "MaxThumbnailBufferMB": 128,
              "ThumbnailCacheInfo": {
                "Enabled": false, "Folder": "D:\\cache", "RetentionDays": 7, "MaxSizeMB": 100, "Quality": 70, "SkipThresholdMs": 0
              },
              "ThumbnailCacheOnExit": "Discard",
              "ImageWindowInfo": { "Left": null, "Top": null, "Width": 800, "Height": 600, "State": "Normal" },
              "ImageWindowPageMode": "DoubleRL"
            }
            """);

        Assert.AreEqual((10.0, 20.5, 1200.0, WindowState.Maximized),
            (config.MainWindowInfo.Left, config.MainWindowInfo.Top, config.MainWindowInfo.Width, config.MainWindowInfo.State));
        Assert.AreEqual(300, config.TreeColumnWidth);
        Assert.AreEqual(@"C:\写真", config.LastFolder);
        Assert.AreEqual(30, config.MaxHistory);
        Assert.AreEqual(2, config.MaxThumbnailSearchDepth);
        Assert.AreEqual(128, config.MaxThumbnailBufferMB);
        Assert.AreEqual(new ThumbnailCacheInfo
        {
            Enabled = false, Folder = @"D:\cache", RetentionDays = 7, MaxSizeMB = 100, Quality = 70, SkipThresholdMs = 0
        }, config.ThumbnailCacheInfo);
        Assert.AreEqual(ThumbnailCacheExitMode.Discard, config.ThumbnailCacheOnExit);
        Assert.IsNull(config.ImageWindowInfo.Left);
        Assert.AreEqual(ImageWindowPageMode.DoubleRL, config.ImageWindowPageMode);

        // 後から追加した項目は、既定値になる
        Assert.IsEmpty(config.AddressHistory);
        Assert.AreEqual(0, config.ThumbnailLoadThreads);
        Assert.AreEqual(("", 14, 120, 2), (config.FontFamily, config.FontSize, config.ThumbnailSize, config.ThumbnailNameLines));
        Assert.IsFalse(config.CheckUpdateOnStartup, "尋ねていないため、通信しない");
        Assert.AreEqual((512, 1024), (config.ImagePrefetchMB, config.MaxImageMB));
    }

    [TestMethod]
    public void 項目がない場合は既定値になる()
    {
        var config = Load("{}");
        Assert.AreEqual(20, config.MaxHistory);
        Assert.AreEqual(new ThumbnailCacheInfo(), config.ThumbnailCacheInfo);
    }

    [TestMethod]
    public void フォントとサムネイルの設定を保存して読み込む()
    {
        var source = new IMVConfig { FontFamily = "游ゴシック", FontSize = 18, ThumbnailSize = 180, ThumbnailNameLines = 0 };
        var config = Load(JsonSerializer.Serialize(source, IMVConfigJsonContext.ConfigTypeInfo));
        Assert.AreEqual(("游ゴシック", 18, 180, 0), (config.FontFamily, config.FontSize, config.ThumbnailSize, config.ThumbnailNameLines));
    }

    [TestMethod]
    public void 保存した設定を読み込むと元に戻る()
    {
        var source = new IMVConfig { LastFolder = @"C:\表紙 & 本", AddressHistory = [@"C:\a", @"D:\本.zip"], ThumbnailLoadThreads = 5 };
        var json = JsonSerializer.Serialize(source, IMVConfigJsonContext.ConfigTypeInfo);
        Assert.Contains("表紙", json, "日本語は、そのまま読める形で書き込む");

        var config = Load(json);
        Assert.AreEqual(source.LastFolder, config.LastFolder);
        CollectionAssert.AreEqual(source.AddressHistory, config.AddressHistory);
        Assert.AreEqual(5, config.ThumbnailLoadThreads);
    }

    [TestMethod]
    public void キャッシュの保存先のパス()
    {
        string Resolve(string folder)
            => new IMVConfig { ThumbnailCacheInfo = new() { Folder = folder } }.GetResolvedThumbnailCacheInfo().Folder;

        Environment.SetEnvironmentVariable("IMV_TESTS_CACHE", @"D:\cache");
        Assert.AreEqual(IMVConfig.DefaultThumbnailCacheFolder, Resolve(" "));
        Assert.AreEqual(@"D:\cache\imv", Resolve(@" %IMV_TESTS_CACHE%\imv "));
        Assert.AreEqual(Path.Combine(AppContext.BaseDirectory, "cache"), Resolve("cache"));
    }

    private JsonConfigSerializer<IMVConfig> CreateSerializer()
        => new(IMVConfigJsonContext.ConfigTypeInfo, Path.Combine(Folder, "Sub", "test.json"));

    [TestMethod]
    public void 設定ファイルを保存して読み込む()
    {
        var serializer = CreateSerializer();
        Assert.IsFalse(serializer.Exists);
        Assert.AreEqual(20, serializer.Load().MaxHistory, "ファイルがない場合は初期設定");

        serializer.Save(new IMVConfig { MaxHistory = 5, LastFolder = new string('a', 1000) });
        Assert.IsTrue(serializer.Exists);
        serializer.Save(new IMVConfig { MaxHistory = 6 });
        Assert.AreEqual(6, serializer.Load().MaxHistory);

        // 途中の状態のファイルを残さない
        Assert.AreEqual(serializer.FilePath, Directory.GetFiles(Path.GetDirectoryName(serializer.FilePath)!).Single());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{ \"MaxHistory\": 3")]
    [DataRow("{ \"MaxHistory\": \"abc\" }")]
    [DataRow("\0\0\0\0")]
    public void 壊れた設定ファイルは別の名前で残す(string content)
    {
        var serializer = CreateSerializer();
        WriteFile(@"Sub\test.json", System.Text.Encoding.UTF8.GetBytes(content));

        Assert.AreEqual(20, serializer.Load().MaxHistory);
        Assert.IsFalse(File.Exists(serializer.FilePath));
        Assert.AreEqual(content, File.ReadAllText(serializer.BrokenFilePath));

        // 以後は、普通に保存して使える
        serializer.Save(new IMVConfig { MaxHistory = 7 });
        Assert.AreEqual(7, serializer.Load().MaxHistory);

        serializer.DeleteFile();
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(serializer.FilePath)!));
    }

    [TestMethod]
    public void 保存に失敗しても元の設定を残す()
    {
        var serializer = CreateSerializer();
        serializer.Save(new IMVConfig { MaxHistory = 5 });

        using (File.Open(serializer.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<Exception>(() => serializer.Save(new IMVConfig { MaxHistory = 6 }));

        Assert.AreEqual(5, serializer.Load().MaxHistory);
        Assert.HasCount(1, Directory.GetFiles(Path.GetDirectoryName(serializer.FilePath)!));
    }
}
