using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using System.Text;

[assembly: DoNotParallelize]

namespace RadianTools.UI.Tests;

[TestClass]
public static class TestSetup
{
    [AssemblyInitialize]
    public static void Initialize(TestContext _)
    {
        // 文字コード 932 の ZIP を作るために使用
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        // コントロールのテストでも使えるよう、専用のスレッドを UI スレッドにする
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            AppBuilder.Configure<Application>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();
            Dispatcher.UIThread.Post(ready.Set);
            Dispatcher.UIThread.MainLoop(CancellationToken.None);
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(30)));
    }
}

/// <summary>
/// テストごとに一時フォルダを用意する。IMV.Tests でも使用する。利用者の設定ファイルやキャッシュには触れないよう、ファイルは必ずこの中に作る。
/// </summary>
public abstract class TestBase
{
    protected string Folder { get; private set; } = "";

    [TestInitialize]
    public void CreateFolder()
        => Folder = Directory.CreateTempSubdirectory("RadianTools.Tests_").FullName;

    [TestCleanup]
    public void DeleteFolder()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(Folder, recursive: true);
    }

    /// <summary>一時フォルダにファイルを作り、完全なパスを返す。</summary>
    protected string WriteFile(string relativePath, byte[]? data = null)
    {
        var path = Path.Combine(Folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data ?? []);
        return path;
    }
}
