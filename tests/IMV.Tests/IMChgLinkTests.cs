using Avalonia.Controls;
using Avalonia.Interactivity;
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
        var product = FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).ProductName!;
        var path = IMChgLink.FindRunning(current.ProcessName, product);
        Assert.IsTrue(File.Exists(path));
        Assert.AreEqual(current.ProcessName, Path.GetFileNameWithoutExtension(path), ignoreCase: true);
        Assert.IsNull(IMChgLink.FindRunning("IMV.Tests.NotRunning", product));

        // 名前が同じだけの、別のソフト
        Assert.IsNull(IMChgLink.FindRunning(current.ProcessName));
        Assert.IsNotNull(IMChgLink.GetVersion(path, product));
        Assert.IsNull(IMChgLink.GetVersion(path));
        Assert.IsNull(IMChgLink.GetVersion(WriteFile("IMChg.exe", [1])));
        Assert.IsNull(IMChgLink.GetVersion(""));
    }

    [TestMethod]
    [DataRow("", "", "")]
    [DataRow("", "0.4.0", "0.4.0")]
    [DataRow("0.5.0", "0.6.0", "0.5.0")]
    [DataRow("0.4.0", "", "0.4.0", DisplayName = "古いものでも、ほかになければ使う")]
    [DataRow("0.4.0", "0.3.0", "0.4.0")]
    [DataRow("0.4.0", "0.5.0", "0.5.0", DisplayName = "古いものを記憶していても、新しいものが起動していれば替える")]
    [DataRow("なくなった", "0.4.0", "0.4.0")]
    [DataRow("なくなった", "", "")]
    public void 起動するものを決める(string saved, string running, string expected)
        => Assert.AreEqual(
            expected.Length > 0 ? expected : null,
            IMChgLink.Resolve(saved, () => running.Length > 0 ? running : null, x => Version.TryParse(x, out var version) ? version : null));

    [TestMethod]
    public Task 古い版は知らせてから送る() => RunOnUI(async () =>
    {
        var owner = new Window();
        owner.Show();
        foreach (var sends in new[] { true, false })
        {
            var window = new WindowIMChg(@"C:\tool\IMChg.exe", new Version(0, 4, 0));
            var result = window.ShowDialog<string?>(owner);
            StringAssert.Contains(window.FindControl<TextBlock>("oldText")!.Text, "0.4.0");
            Assert.IsFalse(window.FindControl<Control>("waitPanel")!.IsVisible);
            await Task.Delay(700);
            Assert.IsFalse(result.IsCompleted);

            if (sends)
                window.FindControl<Button>("sendButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else
                window.Close();
            Assert.AreEqual(sends ? @"C:\tool\IMChg.exe" : null, await result.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        owner.Close();
    });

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
