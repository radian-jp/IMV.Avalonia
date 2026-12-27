using Avalonia.Controls;
using IMV.Config;
using IMV.Views;
using RadianTools.UI.Imaging;
using System.Text.Json;

namespace IMV.Tests;

/// <summary>設定ファイルの形式。利用者の設定ファイルを読み書きしないよう、文字列との変換だけを確認する</summary>
[TestClass]
public class ConfigTests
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
    }

    [TestMethod]
    public void 項目がない場合は既定値になる()
    {
        var config = Load("{}");
        Assert.AreEqual(20, config.MaxHistory);
        Assert.AreEqual(new ThumbnailCacheInfo(), config.ThumbnailCacheInfo);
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
}
