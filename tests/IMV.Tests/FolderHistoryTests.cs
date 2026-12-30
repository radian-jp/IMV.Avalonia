using IMV.State;

namespace IMV.Tests;

[TestClass]
public class FolderHistoryTests
{
    private static FolderHistory Create(params string[] folders)
    {
        var history = new FolderHistory();
        foreach (var folder in folders)
            history.Visit(new FolderHistoryEntry(folder));
        return history;
    }

    [TestMethod]
    public void 戻ると進む()
    {
        var history = Create("a", "b", "c");
        Assert.IsNull(history.Next);

        history.MoveTo(history.Previous!);
        Assert.AreEqual("a", history.Previous?.Folder);
        Assert.AreEqual("c", history.Next?.Folder);

        // 戻ってから別のフォルダを開くと、先の履歴は消える
        history.Visit(new FolderHistoryEntry("d"));
        Assert.AreEqual("b", history.Previous?.Folder);
        Assert.IsNull(history.Next);
    }

    [TestMethod]
    public void 同じフォルダは重複させない()
    {
        var history = Create("a", "b", "B", "A");
        CollectionAssert.AreEqual(new[] { "A", "B" }, history.Recent);
        Assert.AreEqual("b", history.Previous?.Folder);
    }

    [TestMethod]
    public void 仮想フォルダは最近のフォルダに含めない()
    {
        var history = Create("a");
        history.Visit(new FolderHistoryEntry("ごみ箱", "tree"));
        CollectionAssert.AreEqual(new[] { "a" }, history.Recent);
        Assert.AreEqual("a", history.Previous?.Folder);
    }

    [TestMethod]
    public void 最大件数を超えたら古いものから消す()
    {
        var history = Create("a", "b", "c", "d");
        history.MaxCount = 2;
        CollectionAssert.AreEqual(new[] { "d", "c" }, history.Recent);
        history.MoveTo(history.Previous!);
        Assert.IsNull(history.Previous);

        history.LoadRecent(["x", "", "X", "y", "z"]);
        CollectionAssert.AreEqual(new[] { "x", "y" }, history.Recent);
    }

    [TestMethod]
    public void 見つからないフォルダを取り除く()
    {
        var history = Create("a", "b", "a");
        history.Remove(history.Previous!);

        // 前後が同じフォルダになった場合は、1つにまとめる
        Assert.IsNull(history.Previous);
        Assert.IsNull(history.Next);
    }

    [TestMethod]
    public void 履歴の削除後も現在のフォルダには戻れる()
    {
        var history = Create("a", "b");
        history.Clear();
        Assert.IsEmpty(history.Recent);
        Assert.IsNull(history.Previous);

        history.Visit(new FolderHistoryEntry("c"));
        Assert.AreEqual("b", history.Previous?.Folder);
    }

    [TestMethod]
    public void 検索をやり直すと入れ替えてやめると元に戻る()
    {
        var history = Create("a", "b");
        history.SetSearch(null);
        history.SetSearch(new FolderSearch("1"));
        history.SetSearch(new FolderSearch("2"));
        Assert.AreEqual(("b", "2"), (history.Current?.Folder, history.Current?.Search?.Text));
        Assert.AreEqual(("b", null), (history.Previous?.Folder, history.Previous?.Search));
        CollectionAssert.AreEqual(new[] { "b", "a" }, history.Recent);

        history.SetSearch(null);
        Assert.IsNull(history.Current?.Search);
        Assert.AreEqual("a", history.Previous?.Folder);
        Assert.AreEqual("2", history.Next?.Search?.Text, "「進む」で結果に戻れる");
    }

    [TestMethod]
    public void 検索する前のフォルダが履歴から消えていても検索をやめられる()
    {
        var history = Create("a");
        history.SetSearch(new FolderSearch("1"));
        history.MaxCount = 1;
        history.SetSearch(null);
        Assert.AreEqual(new FolderHistoryEntry("a"), history.Current);
        Assert.IsNull(history.Previous);

        new FolderHistory().SetSearch(new FolderSearch("1"));
    }
}
