using Avalonia.Controls;
using Avalonia.LogicalTree;
using IMV.Config;
using IMV.Views;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IMV.Tests;

/// <summary>設定画面と設定のつながり。設定ファイルの読み書きはしない</summary>
[TestClass]
public class WindowConfigsTests : TestBase
{
    /// <summary>設定画面にない項目</summary>
    private static readonly string[] StateNames =
    [
        nameof(IMVConfig.MainWindowInfo), nameof(IMVConfig.ImageWindowInfo), nameof(IMVConfig.TreeColumnWidth),
        nameof(IMVConfig.LastFolder), nameof(IMVConfig.AddressHistory),
        nameof(IMVConfig.ThumbnailSortKey), nameof(IMVConfig.ThumbnailSortDescending),
        nameof(IMVConfig.IMChgPath)
    ];

    /// <summary>設定の項目名と値。サムネイルのキャッシュの設定は、中の項目に分ける</summary>
    private static Dictionary<string, string?> GetValues(IMVConfig config)
    {
        var root = JsonSerializer.SerializeToNode(config, IMVConfigJsonContext.ConfigTypeInfo)!.AsObject();
        var cache = root[nameof(IMVConfig.ThumbnailCacheInfo)]!.AsObject();
        root.Remove(nameof(IMVConfig.ThumbnailCacheInfo));
        return root.Concat(cache.Select(x => new KeyValuePair<string, JsonNode?>("Cache." + x.Key, x.Value)))
            .ToDictionary(x => x.Key, x => x.Value?.ToJsonString());
    }

    private static string[] GetChanges(IMVConfig before, IMVConfig after)
    {
        var old = GetValues(before);
        return [.. GetValues(after).Where(x => x.Value != old[x.Key]).Select(x => x.Key)];
    }

    private static Control[] GetInputs(WindowConfigs window)
        => [.. window.GetLogicalDescendants().OfType<Control>()
            .Where(x => x is NumericUpDown or ComboBox or CheckBox || x is TextBox { Name: "cacheFolder" })];

    [TestMethod]
    public Task 入力欄を変えると対応する設定だけが変わる() => RunOnUI(() =>
    {
        var config = new IMVConfig();
        Assert.IsEmpty(GetChanges(config, new WindowConfigs(config).GetConfig(config)), "開いただけでは変わらない");

        var changed = new List<string>();
        for (var i = 0; i < GetInputs(new WindowConfigs(config)).Length; i++)
        {
            var window = new WindowConfigs(config);
            var input = GetInputs(window)[i];
            switch (input)
            {
                case NumericUpDown x: x.Value++; break;
                case ComboBox x: x.SelectedIndex = x.SelectedIndex == 0 ? 1 : 0; break;
                case CheckBox x: x.IsChecked = !x.IsChecked; break;
                case TextBox x: x.Text = @" D:\cache "; break;
            }

            var changes = GetChanges(config, window.GetConfig(config));
            Assert.HasCount(1, changes, $"{i} 番目の {input.GetType().Name} {input.Name}: {string.Join(", ", changes)}");
            changed.AddRange(changes);
        }

        // 設定に項目を増やしたら、設定画面に加えるか、CopyStateFrom で引き継ぐ
        CollectionAssert.AreEquivalent(GetValues(config).Keys.Except(StateNames).ToArray(), changed);
        Assert.IsEmpty(GetChanges(new IMVConfig(), config), "渡した設定は書き換えない");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task 設定を表示して同じ値を返す() => RunOnUI(() =>
    {
        var config = new IMVConfig
        {
            FontSize = 20, ThumbnailSize = 200, ThumbnailNameLines = 0, CheckUpdateOnStartup = true, MaxHistory = 5,
            MaxImageMB = 2048, ThumbnailLoadThreads = 1, MaxThumbnailSearchDepth = 7, MaxThumbnailBufferMB = 0,
            ImageWindowPageMode = ImageWindowPageMode.DoubleLR, ImagePrefetchMB = 0, PdfDpi = 400,
            ThumbnailCacheInfo = new ThumbnailCacheInfo
            {
                Enabled = false, FillMode = ThumbnailFillMode.All, Folder = @"D:\cache", RetentionDays = 0, MaxSizeMB = 100, Quality = 70, SkipThresholdMs = 9
            }
        };
        var window = new WindowConfigs(config);

        Assert.AreEqual(20, window.fontSize.Value);
        Assert.AreEqual((2, 1, 2, 2),
            (window.pageMode.SelectedIndex, window.checkUpdate.SelectedIndex, window.fillMode.SelectedIndex, window.pdfDpi.SelectedIndex));
        Assert.AreEqual((false, @"D:\cache"), (window.cacheEnabled.IsChecked, window.cacheFolder.Text));
        Assert.IsEmpty(GetChanges(config, window.GetConfig(config)));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task 画面を開いている間に変わった項目は上書きしない() => RunOnUI(() =>
    {
        var window = new WindowConfigs(new IMVConfig { ImageWindowPageMode = ImageWindowPageMode.Single });
        var current = new IMVConfig
        {
            LastFolder = @"C:\写真", AddressHistory = [@"C:\写真"], TreeColumnWidth = 300,
            MainWindowInfo = new WindowInfo { Left = 1 }, ImageWindowInfo = new WindowInfo { Left = 2 },
            ThumbnailSortKey = ThumbnailSortKey.Time, ThumbnailSortDescending = true,
            ImageWindowPageMode = ImageWindowPageMode.DoubleLR
        };
        Assert.IsEmpty(GetChanges(current, window.GetConfig(current)));

        window.pageMode.SelectedIndex = 1;
        Assert.AreEqual(ImageWindowPageMode.DoubleRL, window.GetConfig(current).ImageWindowPageMode, "画面で変えた場合");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task 範囲の外の値と空の欄を直す() => RunOnUI(() =>
    {
        var config = new IMVConfig { FontSize = 100, ThumbnailSize = 1, MaxImageMB = 0, PdfDpi = 1000, ImageWindowPageMode = ImageWindowPageMode.NotSet };
        var window = new WindowConfigs(config);
        var result = window.GetConfig(config);
        Assert.AreEqual((IMVConfig.MaxFontSize, IMVConfig.MinThumbnailSize, IMVConfig.MinMaxImageMB, ImageWindowPageMode.Single),
            (result.FontSize, result.ThumbnailSize, result.MaxImageMB, result.ImageWindowPageMode));

        Assert.AreEqual(200, result.PdfDpi, "選べない値");

        // 1文字ずつ消した場合。途中の「2」ではなく、表示したときの値に戻る
        window.maxHistory.Value = 2;
        window.maxHistory.Value = null;
        Assert.IsFalse(DataValidationErrors.GetHasErrors(window.maxHistory));
        Assert.AreEqual(config.MaxHistory, window.GetConfig(config).MaxHistory, "空の場合は元の値");
        return Task.CompletedTask;
    });
}
