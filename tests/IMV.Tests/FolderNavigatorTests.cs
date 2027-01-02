using IMV.IO;
using IMV.State;
using RadianTools.UI.Common;
using RadianTools.UI.Controls;
using SkiaSharp;
using System.Text;

namespace IMV.Tests;

[TestClass]
public class FolderNavigatorTests : TestBase
{
    /// <summary>行われた操作を記録する画面</summary>
    private sealed class FakeView : IFolderView
    {
        public List<string> Calls { get; } = [];
        public string? Message { get; private set; }
        public AddressTarget? Target { get; private set; }
        public bool IsVisible { get; set; } = true;
        public bool IsListEmpty { get; set; }
        public bool CanSelectFile { get; set; } = true;

        /// <summary>ツリーの検索が終わるまで待たせる場合に設定する</summary>
        public Task TreeSearch { get; set; } = Task.CompletedTask;

        public string? SelectedPath { get; set; }
        public FolderHistoryEntry? Entry { get; private set; }

        public bool ShowFolder(AddressTarget target, bool focus, FolderHistoryEntry? entry)
        {
            Entry = entry;
            Target = target;
            Calls.Add($"一覧 {target.Folder}{(focus ? " フォーカス" : "")}");
            return target.FileName == null || CanSelectFile;
        }

        public async Task<bool> SelectInTreeAsync(string path, bool isTreePath, Func<bool> isCurrent)
        {
            await TreeSearch;
            if (!isCurrent())
                return false;
            Calls.Add($"ツリー {path}");
            return true;
        }

        public Task RefreshListAsync()
        {
            Calls.Add("一覧の更新");
            return Task.CompletedTask;
        }

        public Task RefreshTreeAsync()
        {
            Calls.Add("ツリーの更新");
            return Task.CompletedTask;
        }

        public void UpdateLocation() => Message = null;
        public void ShowMessage(string message, bool isError) => Message = message;
        public void KeepImageWindow() => Calls.Add("画像を残す");
        public Task UpdateImageWindowAsync(bool open)
        {
            if (open)
                Calls.Add($"画像 {Target?.FileName}");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeItem(string path, string treePath) : IFolderItem
    {
        public IFolderItem? Parent => null;
        public string FilePath => path;
        public string TreePath => treePath;
        public string DisplayName => treePath;
        public bool IsFolder => true;
        public bool HasSubFolder => false;
        public object? Icon => null;
        public bool IsDummy => false;
        public IEnumerable<IFolderItem> EnumFolders() => [];
        public Task<IReadOnlyList<IFolderItem>> EnumFoldersAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<IFolderItem>>([]);
        public IEnumerable<IFolderItem> EnumFiles() => [];
        public IEnumerable<IFolderItem> EnumAllChilds() => [];
        public void Dispose() { }
    }

    private const string Virtual = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    private readonly FakeView _view = new();
    private FolderNavigator _navigator = null!;
    private string _a = "", _b = "";

    [TestInitialize]
    public void Prepare()
    {
        _navigator = new FolderNavigator(_view);
        _a = Directory.CreateDirectory(Path.Combine(Folder, "a")).FullName;
        _b = Directory.CreateDirectory(Path.Combine(Folder, "b")).FullName;
    }

    private static FakeItem Item(string path) => new(path, path);

    [TestMethod]
    public Task ツリーから開くとフォーカスも選択も変えない() => RunOnUI(async () =>
    {
        await _navigator.OpenFromTreeAsync(Item(_a));
        CollectionAssert.AreEqual(new[] { $"一覧 {_a}" }, _view.Calls);
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.AreEqual(Folder, _navigator.ParentFolder);
        CollectionAssert.AreEqual(new[] { _a }, _navigator.History.Recent);
    });

    [TestMethod]
    public Task 一覧とアドレス欄から開くとツリーの選択を合わせる() => RunOnUI(async () =>
    {
        await _navigator.OpenFolderAsync(_a);
        await _navigator.OpenAddressAsync(_b.ToUpperInvariant());
        await _navigator.OpenAddressAsync(" ");
        CollectionAssert.AreEqual(
            new[] { $"一覧 {_a} フォーカス", $"ツリー {_a}", $"一覧 {_b} フォーカス", $"ツリー {_b}" }, _view.Calls);
        CollectionAssert.AreEqual(new[] { _b, _a }, _navigator.History.Recent);
    });

    [TestMethod]
    public Task 開けない場合はメッセージを出して今のフォルダのままにする() => RunOnUI(async () =>
    {
        await _navigator.OpenFolderAsync(_a);
        _view.Calls.Clear();

        await _navigator.OpenAddressAsync(Path.Combine(Folder, "ない"));
        Assert.AreEqual("見つかりません", _view.Message);
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.IsEmpty(_view.Calls);

        _view.CanSelectFile = false;
        await _navigator.OpenAddressAsync(WriteFile(@"b\a.txt"));
        Assert.AreEqual("一覧に表示できないファイルです", _view.Message);
        Assert.AreEqual(_b, _navigator.CurrentFolder);
    });

    [TestMethod]
    public Task 待っている間に開いたフォルダを優先する() => RunOnUI(async () =>
    {
        var first = _navigator.OpenPathAsync(_a);
        await _navigator.OpenFromTreeAsync(Item(_b));
        await first;
        CollectionAssert.AreEqual(new[] { $"一覧 {_b}" }, _view.Calls);

        // ツリーの検索中に、別のフォルダを開いた場合
        var search = new TaskCompletionSource();
        _view.TreeSearch = search.Task;
        first = _navigator.OpenFolderAsync(_a);
        await _navigator.OpenFromTreeAsync(Item(_b));
        search.SetResult();
        await first;
        Assert.DoesNotContain($"ツリー {_a}", _view.Calls);
        Assert.AreEqual(_b, _navigator.CurrentFolder);
    });

    [TestMethod]
    public Task 更新では今のフォルダを開き直さずに反映する() => RunOnUI(async () =>
    {
        // まだ開いていない場合は、ツリーだけを更新する
        await _navigator.RefreshAsync();
        CollectionAssert.AreEqual(new[] { "ツリーの更新" }, _view.Calls);

        await _navigator.OpenFolderAsync(_a);
        _view.Calls.Clear();
        await _navigator.RefreshAsync();
        CollectionAssert.AreEqual(new[] { "ツリーの更新", "一覧の更新" }, _view.Calls);
        Assert.IsNull(_navigator.History.Previous);

        // 調べている間に、別のフォルダを開いた場合
        _view.Calls.Clear();
        var refresh = _navigator.RefreshAsync();
        await _navigator.OpenFolderAsync(_b);
        await refresh;
        Assert.DoesNotContain("一覧の更新", _view.Calls);
    });

    [TestMethod]
    public Task 更新したときにフォルダがなくなっていれば上のフォルダを開く() => RunOnUI(async () =>
    {
        await _navigator.OpenFolderAsync(_a);
        Directory.Delete(_a);
        await _navigator.RefreshAsync();
        Assert.AreEqual(Folder, _navigator.CurrentFolder);
        Assert.AreEqual("フォルダがなくなったため、上のフォルダを開きました", _view.Message);
        Assert.DoesNotContain("一覧の更新", _view.Calls);
    });

    [TestMethod]
    public Task 画像ウィンドウから更新した場合は上のフォルダを開いても画像とフォーカスを残す() => RunOnUI(async () =>
    {
        var zip = WriteFile("x.zip", Samples.Zip(("a.png", [1])));
        await _navigator.OpenFolderAsync(zip);
        Assert.AreEqual(zip, _navigator.CurrentFolder);
        _view.Calls.Clear();

        // なくなっていない場合は、ふつうの更新と同じ
        await _navigator.RefreshAsync(keepImage: true);
        CollectionAssert.AreEqual(new[] { "ツリーの更新", "一覧の更新" }, _view.Calls);

        _view.Calls.Clear();
        File.Move(zip, Path.Combine(Folder, "y.zip"));
        await _navigator.RefreshAsync(keepImage: true);
        CollectionAssert.AreEqual(new[] { "ツリーの更新", "画像を残す", $"一覧 {Folder}", $"ツリー {Folder}" }, _view.Calls);
        Assert.AreEqual("フォルダがなくなったため、上のフォルダを開きました", _view.Message);
    });

    [TestMethod]
    public Task なくなったフォルダは開かずに今のフォルダを更新する() => RunOnUI(async () =>
    {
        await _navigator.OpenFolderAsync(_a);
        _view.Calls.Clear();

        await _navigator.OpenFolderAsync(Path.Combine(_a, "ない"));
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.AreEqual("見つかりません", _view.Message);
        Assert.IsNull(_navigator.History.Previous);
        CollectionAssert.AreEqual(new[] { "ツリーの更新", "一覧の更新" }, _view.Calls);

        // ツリーで選択した場合は、選択を今のフォルダに戻す。ZIP と PDF も同じ
        foreach (var name in new[] { "ない", "ない.zip", @"ない.zip\x", "ない.pdf" })
        {
            _view.Calls.Clear();
            await _navigator.OpenFromTreeAsync(Item(Path.Combine(_a, name)));
            CollectionAssert.AreEqual(new[] { "ツリーの更新", "一覧の更新", $"ツリー {_a}" }, _view.Calls, name);
            Assert.AreEqual(_a, _navigator.CurrentFolder);
            Assert.IsNotNull(_view.Message);
        }
    });

    [TestMethod]
    public Task 取り消した後と閉じた後は開かない() => RunOnUI(async () =>
    {
        var task = _navigator.OpenPathAsync(_a);
        _navigator.Cancel();
        await task;

        task = _navigator.OpenPathAsync(_a);
        _view.IsVisible = false;
        await task;
        Assert.IsEmpty(_view.Calls);
        Assert.IsNull(_view.Message);
    });

    [TestMethod]
    public Task 戻ると進む() => RunOnUI(async () =>
    {
        await _navigator.OpenFolderAsync(_a);
        await _navigator.OpenFolderAsync(_b);
        await _navigator.MoveInHistoryAsync(_navigator.History.Previous);
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.AreEqual(_b, _navigator.History.Next?.Folder);
        await _navigator.MoveInHistoryAsync(null);
        Assert.AreEqual(_a, _navigator.CurrentFolder);

        // なくなったフォルダは、履歴から取り除く
        Directory.Delete(_b);
        await _navigator.MoveInHistoryAsync(_navigator.History.Next);
        Assert.AreEqual("見つかりません", _view.Message);
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.IsNull(_navigator.History.Next);
    });

    [TestMethod]
    public Task 仮想フォルダはツリーで見つけてから開く() => RunOnUI(async () =>
    {
        await _navigator.OpenFromTreeAsync(new FakeItem(Virtual, "ごみ箱"));
        Assert.AreEqual("", _navigator.DisplayFolder);
        Assert.AreEqual("", _navigator.FolderToRestore);
        Assert.IsNull(_navigator.ParentFolder);
        Assert.IsEmpty(_navigator.History.Recent);

        await _navigator.OpenFolderAsync(_a);
        _view.Calls.Clear();
        await _navigator.MoveInHistoryAsync(_navigator.History.Previous);
        CollectionAssert.AreEqual(new[] { "ツリー ごみ箱", $"一覧 {Virtual} フォーカス" }, _view.Calls);
    });

    [TestMethod]
    public Task 復元できない場合は残っている階層を開く() => RunOnUI(async () =>
    {
        var lost = Path.Combine(_a, "ない", "ない");
        var task = _navigator.RestoreAsync(lost);
        Assert.AreEqual(lost, _navigator.FolderToRestore);
        await task;
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.AreEqual(_a, _navigator.FolderToRestore);

        // 復元中に別のフォルダを開いた場合
        task = _navigator.RestoreAsync(lost);
        await _navigator.OpenFolderAsync(_b);
        Assert.AreEqual(_b, _navigator.FolderToRestore);
        await task;
        Assert.AreEqual(_b, _navigator.CurrentFolder);
    });

    [TestMethod]
    public Task 渡された画像は画像ウィンドウでも開き次の起動のフォルダは変えない() => RunOnUI(async () =>
    {
        var image = Path.Combine(_b, "1.png");
        File.WriteAllText(image, "");

        // 起動時に渡された場合
        var task = _navigator.OpenExternalAsync(image, _a);
        Assert.AreEqual(_a, _navigator.FolderToRestore);
        Assert.IsTrue(await task);
        Assert.AreEqual(_b, _navigator.CurrentFolder);
        Assert.AreEqual(_a, _navigator.FolderToRestore);
        CollectionAssert.AreEqual(new[] { $"一覧 {_b} フォーカス", $"ツリー {_b}", "画像 1.png" }, _view.Calls);

        // 続けて渡されても、元のフォルダのままにする。自分でフォルダを開いたら、そこを次に開く
        Assert.IsTrue(await _navigator.OpenExternalAsync(Folder));
        Assert.AreEqual(_a, _navigator.FolderToRestore);
        Assert.HasCount(1, _view.Calls.Where(x => x.StartsWith("画像")));
        await _navigator.OpenFolderAsync(_b);
        Assert.AreEqual(_b, _navigator.FolderToRestore);
        Assert.IsTrue(await _navigator.OpenExternalAsync(_a));
        Assert.AreEqual(_b, _navigator.FolderToRestore);
    });

    [TestMethod]
    public Task 渡されたPDFも画像ウィンドウで開く() => RunOnUI(async () =>
    {
        var pdf = Path.Combine(_a, "1.pdf");
        File.WriteAllBytes(pdf, Samples.Pdf(SkiaSharp.SKColors.Red, SkiaSharp.SKColors.Blue));
        var broken = Path.Combine(_a, "2.pdf");
        File.WriteAllText(broken, "PDF ではない");

        await _navigator.OpenExternalAsync(pdf);
        Assert.AreEqual(pdf, _navigator.CurrentFolder);
        Assert.HasCount(1, _view.Calls.Where(x => x.StartsWith("画像")));

        // 一覧などから開いた場合と、開けない場合は、一覧だけに表示する
        await _navigator.OpenFolderAsync(pdf);
        await _navigator.OpenExternalAsync(broken);
        Assert.AreEqual(broken, _navigator.CurrentFolder);
        Assert.HasCount(1, _view.Calls.Where(x => x.StartsWith("画像")));
    });

    [TestMethod]
    public Task 前回のフォルダがなければ渡されたフォルダを次に開く() => RunOnUI(async () =>
    {
        Assert.IsTrue(await _navigator.OpenExternalAsync(_a, ""));
        Assert.AreEqual(_a, _navigator.FolderToRestore);
    });

    [TestMethod]
    public Task 渡されたファイルがない場合は前回のフォルダを開く() => RunOnUI(async () =>
    {
        var lost = Path.Combine(_b, "ない.png");
        Assert.IsFalse(await _navigator.OpenExternalAsync(lost, _a));
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.AreEqual("渡されたファイルが見つかりません", _view.Message);

        // 起動中に渡された場合は、今のフォルダのままにする
        _view.Calls.Clear();
        Assert.IsFalse(await _navigator.OpenExternalAsync(lost));
        Assert.IsEmpty(_view.Calls);
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.AreEqual("見つかりません", _view.Message);
    });

    [TestMethod]
    public Task ドライブがなくなった場合は先頭のドライブに移る() => RunOnUI(async () =>
    {
        var root = Path.GetPathRoot(_a)!;
        await _navigator.UpdateDrivesAsync(new DrivesChangedEventArgs([_b], [root]));
        Assert.IsEmpty(_view.Calls);

        await _navigator.OpenFolderAsync(_a);
        _view.Calls.Clear();
        await _navigator.UpdateDrivesAsync(new DrivesChangedEventArgs([_b, root], [@"0:\"]));
        Assert.IsEmpty(_view.Calls);

        // 名前が変わって入れ替わった場合は、同じフォルダを開き直す
        await _navigator.UpdateDrivesAsync(new DrivesChangedEventArgs([_b, root], [root]));
        Assert.AreEqual(_a, _navigator.CurrentFolder);
        Assert.HasCount(2, _view.Calls);

        await _navigator.UpdateDrivesAsync(new DrivesChangedEventArgs([_b], [root]));
        Assert.AreEqual(_b, _navigator.CurrentFolder);
    });

    [TestMethod]
    public Task ドライブを取り出す前に残るドライブへ移る() => RunOnUI(async () =>
    {
        var root = Path.GetPathRoot(_a)!;
        await _navigator.OpenFolderAsync(_a);
        _view.Calls.Clear();

        // ほかのドライブを開いている場合と、残るドライブがない場合は、そのままにする
        Assert.IsFalse(await _navigator.LeaveDrivesAsync([@"0:\"], [_b, @"0:\"]));
        Assert.IsFalse(await _navigator.LeaveDrivesAsync([root], [root]));
        Assert.IsEmpty(_view.Calls);

        Assert.IsTrue(await _navigator.LeaveDrivesAsync([root.ToLowerInvariant(), @"0:\"], [@"0:\", root, _b]));
        Assert.AreEqual(_b, _navigator.CurrentFolder);

        // 取り出せなかった場合は、履歴から元のフォルダに戻れる
        Assert.AreEqual(_a, _navigator.History.Previous?.Folder);
    });

    [TestMethod]
    public Task ツリーからPDFを開くと先に読み込む() => RunOnUI(async () =>
    {
        var pdf = WriteFile("a.pdf", Samples.Pdf(SKColors.Red));
        await _navigator.OpenFromTreeAsync(Item(pdf));
        Assert.AreEqual(pdf, _navigator.CurrentFolder);
        Assert.IsNotNull(_view.Target?.Document);
        Assert.IsNull(_view.Message);

        _view.IsListEmpty = true;
        await _navigator.OpenFromTreeAsync(Item(WriteFile("b.pdf", Encoding.ASCII.GetBytes("broken"))));
        StringAssert.StartsWith(_view.Message, "開けない PDF です");

        await _navigator.OpenFromTreeAsync(Item(Path.Combine(Folder, "c.pdf")));
        Assert.AreEqual("読み込めませんでした", _view.Message);
    });

    [TestMethod]
    public Task 検索の結果と選択に戻る() => RunOnUI(async () =>
    {
        await _navigator.OpenFolderAsync(Folder);
        _view.SelectedPath = "検索前の選択";
        var search = new FolderSearch("a", [_a], []);
        _navigator.SetSearch(search);

        _view.SelectedPath = _a;
        await _navigator.OpenFolderAsync(_a);
        Assert.IsNull(_view.Entry);

        await _navigator.MoveInHistoryAsync(_navigator.History.Previous);
        Assert.AreSame(search, _view.Entry?.Search);
        Assert.AreEqual(_a, _view.Entry?.SelectedPath);
        Assert.AreEqual(Folder, _navigator.CurrentFolder);

        await _navigator.MoveInHistoryAsync(_navigator.History.Previous);
        Assert.AreEqual(new FolderHistoryEntry(Folder) { SelectedPath = "検索前の選択" }, _view.Entry);
        Assert.IsNull(_navigator.History.Previous);

        await _navigator.MoveInHistoryAsync(_navigator.History.Next);
        await _navigator.MoveInHistoryAsync(_navigator.History.Next);
        Assert.AreEqual(_a, _navigator.CurrentFolder);

        // 結果が0件で、開けない PDF などと間違えたメッセージを出さない
        _view.IsListEmpty = true;
        await _navigator.MoveInHistoryAsync(_navigator.History.Previous);
        Assert.IsNull(_view.Message);
    });
}
