using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using RadianTools.UI.Common;
using RadianTools.UI.Controls;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using System.Collections.ObjectModel;

namespace RadianTools.UI.Tests;

/// <summary>フォルダツリーの行と、選択、キー操作</summary>
[TestClass]
public class FolderTreeTests : TestBase
{
    private sealed class FakeItem(string path, int children, bool isDummy = false) : IFolderItem
    {
        public IFolderItem? Parent => null;
        public string FilePath => path;
        public string TreePath => path;
        public string DisplayName => isDummy ? "読み込み中" : Path.GetFileName(path);
        public bool IsFolder => true;
        public bool HasSubFolder => children > 0;
        public object? Icon => null;
        public bool IsDummy => isDummy;
        public IEnumerable<IFolderItem> EnumFolders()
            => Enumerable.Range(1, children).Select(x => new FakeItem($@"{path}\{x}", path.Length < 6 ? 2 : 0));
        public Task<IReadOnlyList<IFolderItem>> EnumFoldersAsync(CancellationToken token)
            => Task.FromResult<IReadOnlyList<IFolderItem>>([.. EnumFolders()]);
        public IEnumerable<IFolderItem> EnumFiles() => [];
        public IEnumerable<IFolderItem> EnumAllChilds() => [];
        public void Dispose() { }
    }

    private sealed class FakeItemFactory : IFolderItemFactory
    {
        public FolderRootMode RootMode { get; set; }
        public IEnumerable<IFolderItem> GetRootItems() => [];
        public IEnumerable<IFolderItem> GetDriveItems() => [];
        public IEnumerable<IFolderItem> GetDeviceItems() => [];
        public IFolderItem GetDummyItem() => new FakeItem("", 0, true);
    }

    private static FolderTreeItemViewModel Root(string name, int children)
        => new(new FakeItemFactory(), new FakeItem(@"Q:\" + name, children), null);

    private static string Text(FolderTreeRows rows) => string.Join(" ", rows.Rows.Select(x => $"{x.Depth}{x.Name}"));

    [TestMethod]
    public Task ツリーの行は展開と折りたたみに合わせて変わる() => RunOnUI(async () =>
    {
        var roots = new ObservableCollection<FolderTreeItemViewModel> { Root("a", 2), Root("b", 0) };
        var rows = new FolderTreeRows(roots);
        Assert.AreEqual("0a 0b", Text(rows));

        roots[0].IsExpanded = true;
        Assert.AreEqual("0a 1読み込み中 0b", Text(rows));
        await roots[0].LoadChildrenAsync();
        Assert.AreEqual("0a 11 12 0b", Text(rows));

        roots[0].Children[0].IsExpanded = true;
        await roots[0].Children[0].LoadChildrenAsync();
        Assert.AreEqual("0a 11 21 22 12 0b", Text(rows));

        // 閉じても、中の展開の状態は残る
        roots[0].IsExpanded = false;
        Assert.AreEqual("0a 0b", Text(rows));
        roots[0].Children[1].IsExpanded = true;
        await roots[0].Children[1].LoadChildrenAsync();
        Assert.AreEqual("0a 0b", Text(rows), "見えない場所の展開");
        roots[0].IsExpanded = true;
        Assert.AreEqual("0a 11 21 22 12 21 22 0b", Text(rows));

        // ドライブの増減
        roots.Insert(1, Root("c", 0));
        Assert.AreEqual("0a 11 21 22 12 21 22 0c 0b", Text(rows));
        roots.RemoveAt(0);
        Assert.AreEqual("0c 0b", Text(rows));
        roots.Add(Root("d", 0));
        Assert.AreEqual("0c 0b 0d", Text(rows));
    });

    [TestMethod]
    public Task ツリーで見えるアイテムだけを作る() => RunOnUI(async () =>
    {
        var view = new FolderTreeView();
        var window = new Window { Content = view, Width = 300, Height = 400 };
        window.Show();
        try
        {
            var root = Root("a", 3000);
            view._rootItems.Clear();
            view._rootItems.Add(root);
            root.IsExpanded = true;
            await root.LoadChildrenAsync();
            var list = view.FindControl<ListBox>("treeList")!;
            list.UpdateLayout();
            Assert.AreEqual(3001, list.ItemCount);
            Assert.IsLessThan(100, list.GetRealizedContainers().Count());

            // 離れた場所のアイテムを選択すると、そこまでスクロールする
            var changes = new List<string?>();
            view.SelectedItemChanged += (_, e) => changes.Add(e.Item?.DisplayName);
            view.SelectItem(root.Children[2499]);
            list.UpdateLayout();
            Assert.IsNotNull(list.ContainerFromItem(root.Children[2499]));

            // 親を閉じて開いても、選択は変わらない
            root.IsExpanded = false;
            Assert.AreEqual(-1, list.SelectedIndex);
            root.IsExpanded = true;
            Assert.AreEqual(2500, list.SelectedIndex);
            CollectionAssert.AreEqual(new[] { "2500" }, changes);

            // キー操作
            list.ScrollIntoView(2500);
            list.UpdateLayout();
            list.ContainerFromIndex(2500)!.Focus();
            void Press(Key key) => window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            Press(Key.Down);
            Press(Key.Up);
            Press(Key.Left);
            Press(Key.Right);
            Press(Key.End);
            Press(Key.Home);
            CollectionAssert.AreEqual(new[] { "2500", "2501", "2500", "a", "1", "3000", "a" }, changes);
            Press(Key.Left);
            Assert.IsFalse(root.IsExpanded);
            Press(Key.Right);
            Assert.IsTrue(root.IsExpanded);
            Press(Key.Enter);
            Assert.IsFalse(root.IsExpanded);
            Press(Key.Enter);
            Assert.IsTrue(root.IsExpanded);
            Press(Key.Subtract);
            Assert.IsFalse(root.IsExpanded);
            Press(Key.Add);
            Assert.IsTrue(root.IsExpanded);
            Press(Key.PageDown);
            Assert.IsGreaterThan(5, list.SelectedIndex);

            view.ClearSelection();
            Assert.IsNull(view.SelectedItem);
        }
        finally
        {
            view.Dispose();
            window.Close();
        }
    });
}
