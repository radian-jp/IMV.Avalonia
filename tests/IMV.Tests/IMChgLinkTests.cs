using Avalonia.Controls;
using IMV.IO;
using IMV.Views;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using System.Diagnostics;

namespace IMV.Tests;

/// <summary>「IMChgに送る」。実際の IMChg は起動しない</summary>
[TestClass]
public class IMChgLinkTests : TestBase
{
    private static string? GetSendPath(IFileEntry entry) => IMChgLink.GetSendPath(new ThumbnailItemViewModel { FileEntry = entry });

    [TestMethod]
    public void 実際のファイルとフォルダだけを渡す()
    {
        Assert.AreEqual(@"C:\写真\a.png", GetSendPath(new DirectoryFileEntry(@"C:\写真\a.png")));
        Assert.IsNull(GetSendPath(new DirectoryFileEntry(@"C:\写真\a.mp4")));
        Assert.IsNull(IMChgLink.GetSendPath(new ThumbnailItemViewModel()));
        Assert.IsNull(IMChgLink.GetSendPath((ThumbnailItemViewModel?)null));

        foreach (var path in new[] { @"C:\写真", @"C:\a.zip", @"C:\a.pdf" })
            Assert.AreEqual(path, IMChgLink.GetSendPath(new ThumbnailItemViewModel { FolderPath = path }));
        foreach (var path in new[] { @"C:\a.zip\写真", @"C:\a.ZIP\b.pdf", @"PC\スマートフォン\DCIM", "ごみ箱", "" })
            Assert.IsNull(IMChgLink.GetSendPath(path), path);
    }

    [TestMethod]
    public void ZIPの中の画像は渡さない()
    {
        var path = Path.Combine(Folder, "a.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
            zip.CreateEntry("1.png");
        Assert.IsNull(GetSendPath(FileEnumeratorFactory.Create(path).Enumerate().Single()));
    }

    [TestMethod]
    public void 起動中のものの場所を調べる()
    {
        // 並行して実行しているほかのテストも同じ名前のため、場所までは比べない
        using var current = Process.GetCurrentProcess();
        var path = IMChgLink.FindRunning(current.ProcessName);
        Assert.IsTrue(File.Exists(path));
        Assert.AreEqual(current.ProcessName, Path.GetFileNameWithoutExtension(path), ignoreCase: true);
        Assert.IsNull(IMChgLink.FindRunning("IMV.Tests.NotRunning"));
    }

    [TestMethod]
    public void 空白のあるパスも1つの引数で渡す()
    {
        var info = IMChgLink.CreateStartInfo(@"C:\tool\IMChg.exe", @"C:\写真 1\a b.png");
        CollectionAssert.AreEqual(new[] { @"C:\写真 1\a b.png" }, info.ArgumentList.ToArray());
        Assert.AreEqual(@"C:\tool", info.WorkingDirectory);
    }

    [TestMethod]
    public Task 起動されるまで待つ() => RunOnUI(async () =>
    {
        string? running = null;
        var owner = new Window();
        owner.Show();
        var window = new WindowIMChg(@"C:\old\IMChg.exe", () => running);
        StringAssert.Contains(window.FindControl<TextBlock>("missingText")!.Text, @"C:\old\IMChg.exe");
        var result = window.ShowDialog<string?>(owner);
        await Task.Delay(1200);
        Assert.IsFalse(result.IsCompleted);

        running = @"C:\new\IMChg.exe";
        Assert.AreEqual(running, await result.WaitAsync(TimeSpan.FromSeconds(10)));

        window = new WindowIMChg("", () => null);
        Assert.IsFalse(window.FindControl<TextBlock>("missingText")!.IsVisible);
        result = window.ShowDialog<string?>(owner);
        window.Close();
        Assert.IsNull(await result.WaitAsync(TimeSpan.FromSeconds(10)));
        owner.Close();
    });
}
