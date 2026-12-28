using RadianTools.UI.Logging;

namespace RadianTools.UI.Tests;

[TestClass]
public class LoggerTests : TestBase
{
    [TestMethod]
    public void ファイルに記録する()
    {
        var logger = new Logger { FilePath = Path.Combine(Folder, "Sub", "test.log") };
        logger.Debug("詳細");
        logger.Error("失敗1");
        logger.Error("失敗2");

        var lines = File.ReadAllLines(logger.FilePath);
        Assert.HasCount(2, lines);
        Assert.Contains("失敗1", lines[0]);
        Assert.Contains("失敗2", lines[1]);

        logger.DeleteFiles();
        Assert.IsFalse(File.Exists(logger.FilePath));
    }

    [TestMethod]
    public void 大きくなったら古い記録を分ける()
    {
        var logger = new Logger { FilePath = Path.Combine(Folder, "test.log") };
        for (var i = 0; i < 25; i++)
            logger.Error($"{i}:" + new string('x', 100_000));

        Assert.AreEqual(Path.Combine(Folder, "test.old.log"), logger.OldFilePath);
        Assert.HasCount(2, Directory.GetFiles(Folder), "2つより増えない");
        Assert.IsLessThan(1_200_000, new FileInfo(logger.FilePath).Length);
        Assert.Contains("24:", File.ReadAllText(logger.FilePath));
    }

    [TestMethod]
    public void 複数のスレッドから記録する()
    {
        var logger = new Logger { FilePath = Path.Combine(Folder, "test.log") };
        Parallel.For(0, 200, i => logger.Error($"{i}"));
        Assert.HasCount(200, File.ReadAllLines(logger.FilePath));
    }

    [TestMethod]
    public void 記録できない場合も例外にしない()
    {
        // フォルダと同じ名前なので、ファイルを作れない
        var logger = new Logger { FilePath = Folder };
        logger.Error("失敗");
        new Logger().Error("記録先なし");
    }
}
