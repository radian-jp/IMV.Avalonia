using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using RadianTools.UI.Common;
using RadianTools.UI.Controls;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using RadianTools.UI.Windows;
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

    /// <summary>実際のフォルダを読み取るアイテム</summary>
    private sealed class DiskItem(string path) : IFolderItem
    {
        public IFolderItem? Parent => null;
        public string FilePath => path;
        public string TreePath => path;
        public string DisplayName => Path.GetFileName(path);
        public bool IsFolder => true;
        public bool HasSubFolder => Directory.EnumerateDirectories(path).Any();
        public object? Icon => null;
        public bool IsDummy => false;
        public IEnumerable<IFolderItem> EnumFolders() => Directory.GetDirectories(path).Select(x => new DiskItem(x));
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

    private IPortableShell _originalShell = null!;

    // 実際につながっているスマートフォンなどが、ツリーに加わらないようにする
    [TestInitialize]
    public void Setup()
    {
        _originalShell = PortableDevices.Shell;
        PortableDevices.Shell = new FakePortableShell();
    }

    [TestCleanup]
    public void Cleanup() => PortableDevices.Shell = _originalShell;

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
    public Task 右クリックでは選択を変えずにメニューを求める() => RunOnUI(() =>
    {
        var view = new FolderTreeView();
        view._rootItems.Clear();
        view._rootItems.Add(Root("a", 2));
        view._rootItems.Add(Root("b", 0));
        var window = new Window { Content = view, Width = 300, Height = 400 };
        window.Show();
        try
        {
            var list = view.FindControl<ListBox>("treeList")!;
            list.UpdateLayout();
            view.SelectItem(view._rootItems[0]);

            var requests = new List<(string Name, bool IsPointer)>();
            view.ItemContextRequested += (_, e) => requests.Add((e.Item.DisplayName, e.IsPointer));
            var changes = 0;
            view.SelectedItemChanged += (_, _) => changes++;

            // 描画した内容で、マウスの位置にあるものが判定される
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var row = list.ContainerFromIndex(1)!;
            var point = row.TranslatePoint(new(60, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            CollectionAssert.AreEqual(new[] { ("b", true) }, requests);
            Assert.AreEqual(0, changes);
            Assert.AreEqual(0, list.SelectedIndex);

            // アイテムのない場所では、何も起こらない
            window.MouseDown(new(60, 380), MouseButton.Right);
            window.MouseUp(new(60, 380), MouseButton.Right);
            Assert.HasCount(1, requests);

            // 左クリックでは、これまでどおり選択する
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.AreEqual(1, changes);
            Assert.AreEqual("b", view.SelectedItem?.DisplayName);
        }
        finally
        {
            view.Dispose();
            window.Close();
        }
        return Task.CompletedTask;
    });

    [TestMethod]
    public void USBでないドライブは取り出しの対象にしない()
    {
        // Windows が入っているドライブと、ドライブではないもの
        Assert.IsNull(UsbStorage.Find(Path.GetPathRoot(Environment.SystemDirectory)!));
        Assert.IsNull(UsbStorage.Find(@"\\server\share"));
        Assert.IsNull(UsbStorage.Find(@"PC\Phone"));
        Assert.IsNull(UsbStorage.Find(""));
    }

    [TestMethod]
    public Task ツリーの更新では増減だけを反映する() => RunOnUI(async () =>
    {
        var path = Path.Combine(Folder, "r");
        void Create(string name) => Directory.CreateDirectory(Path.Combine(path, name));
        Create(@"b\1");
        Create("c");
        Create("d");

        var view = new FolderTreeView();
        var window = new Window { Content = view, Width = 300, Height = 400 };
        window.Show();
        try
        {
            var root = new FolderTreeItemViewModel(new FakeItemFactory(), new DiskItem(path), null);
            view._rootItems.Clear();
            view._rootItems.Add(root);
            root.IsExpanded = true;
            await root.LoadChildrenAsync();
            var (b, c) = (root.Children[0], root.Children[1]);
            b.IsExpanded = true;
            await b.LoadChildrenAsync();
            var selected = b.Children[0];
            view.SelectItem(selected);
            var list = view.FindControl<ListBox>("treeList")!;
            string Rows() => string.Join(" ", list.Items.Select(x => $"{((FolderTreeItemViewModel)x!).Depth}{((FolderTreeItemViewModel)x).Name}"));
            var changes = 0;
            view.SelectedItemChanged += (_, _) => changes++;

            Create("a");
            Create(@"b\2");
            Create(@"c\1");
            Directory.Delete(Path.Combine(path, "d"));
            Assert.IsFalse(c.HasChildren);
            await view.RefreshAsync();
            Assert.AreEqual("0r 1a 1b 21 22 1c", Rows());
            Assert.AreSame(b, root.Children[1]);
            Assert.AreSame(selected, list.SelectedItem);
            Assert.IsTrue(c.HasChildren, "展開の矢印が付く");
            Assert.AreEqual(0, changes);

            // 開き直した行も、これまでどおり展開できる
            c.IsExpanded = true;
            await c.LoadChildrenAsync();
            Assert.AreEqual("0r 1a 1b 21 22 1c 21", Rows());

            // 選択中のフォルダがなくなった場合は、別のフォルダを選択しない
            Directory.Delete(Path.Combine(path, "b"), true);
            await view.RefreshAsync();
            Assert.AreEqual("0r 1a 1c 21", Rows());
            Assert.IsNull(view.SelectedItem);
            Assert.AreEqual(-1, list.SelectedIndex);
            Assert.AreEqual(1, changes);
        }
        finally
        {
            window.Close();
            view.Dispose();
        }
    });

    [TestMethod]
    public Task ツリーはホイールで設定の行数だけ動く() => RunOnUI(async () =>
    {
        var original = WheelScroll.GetLines;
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
            var row = list.GetRealizedContainers().First().Bounds.Height;
            var viewer = list.FindDescendantOfType<ScrollViewer>()!;
            WheelScroll.GetLines = () => 3;
            for (var i = 1; i <= 20; i++)
            {
                window.MouseWheel(new Point(100, 100), new Vector(0, -1));
                list.UpdateLayout();
                Assert.AreEqual(row * 3 * i, viewer.Offset.Y, 0.5);
            }
        }
        finally
        {
            WheelScroll.GetLines = original;
            window.Close();
        }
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
