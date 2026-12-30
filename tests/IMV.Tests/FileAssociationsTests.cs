using IMV.Config;
using IMV.IO;
using IMV.Views;
using Microsoft.Win32;

namespace IMV.Tests;

/// <summary>関連付けの登録。実際の登録には触れず、テスト用のキーの中だけに書く</summary>
[TestClass]
public class FileAssociationsTests : TestBase
{
    private readonly string _rootPath = $@"Software\RadianTools.IMV.Tests.{Guid.NewGuid():N}";
    private RegistryKey _root = null!;

    [TestInitialize]
    public void CreateRoot() => _root = Registry.CurrentUser.CreateSubKey(_rootPath);

    [TestCleanup]
    public void DeleteRoot()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_rootPath, throwOnMissingSubKey: false);
    }

    private object? GetValue(string path, string? name)
    {
        using var key = _root.OpenSubKey(path);
        return key?.GetValue(name);
    }

    [TestMethod]
    public void 選んだ拡張子だけを登録し外したものは消す()
    {
        var exe = WriteFile("I M V.exe", []);
        var associations = new FileAssociations(_root, exe);
        Assert.IsEmpty(associations.GetRegistered());
        Assert.IsNull(associations.RegisteredExePath);

        associations.Apply([".png", ".pdf"]);
        CollectionAssert.AreEquivalent(new[] { ".png", ".pdf" }, associations.GetRegistered().ToArray());
        Assert.AreEqual(exe, associations.RegisteredExePath);
        Assert.AreEqual($"\"{exe}\" \"%1\"", GetValue(@"Software\Classes\RadianTools.IMV.png\shell\open\command", null));
        Assert.AreEqual("", GetValue(@"Software\Classes\.png\OpenWithProgids", "RadianTools.IMV.png"));
        var capabilities = (string)GetValue(@"Software\RegisteredApplications", "RadianTools.IMV")!;
        Assert.AreEqual("RadianTools.IMV.pdf", GetValue($@"{capabilities}\FileAssociations", ".pdf"));

        associations.Apply([".pdf"]);
        CollectionAssert.AreEqual(new[] { ".pdf" }, associations.GetRegistered().ToArray());
        Assert.IsNull(GetValue($@"{capabilities}\FileAssociations", ".png"));
    }

    [TestMethod]
    public void すべて外すとほかのアプリの登録だけが残る()
    {
        using (var other = _root.CreateSubKey(@"Software\Classes\.png\OpenWithProgids"))
            other.SetValue("Other.png", "");
        using (var apps = _root.CreateSubKey(@"Software\RegisteredApplications"))
            apps.SetValue("Other", "x");

        var associations = new FileAssociations(_root, @"C:\IMV.exe");
        associations.Apply([.. FileAssociations.Extensions.Select(x => x.Extension)]);
        associations.Apply([]);

        using var classes = _root.OpenSubKey(@"Software\Classes")!;
        CollectionAssert.AreEqual(new[] { ".png" }, classes.GetSubKeyNames());
        using var progIds = classes.OpenSubKey(@".png\OpenWithProgids")!;
        CollectionAssert.AreEqual(new[] { "Other.png" }, progIds.GetValueNames());
        using var software = _root.OpenSubKey("Software")!;
        CollectionAssert.AreEquivalent(new[] { "Classes", "RegisteredApplications" }, software.GetSubKeyNames());
        using var registered = software.OpenSubKey("RegisteredApplications")!;
        CollectionAssert.AreEqual(new[] { "Other" }, registered.GetValueNames());

        associations.Apply([]);
    }

    [TestMethod]
    public void 移された場合だけ今の場所で登録し直す()
    {
        var first = WriteFile("1.exe", []);
        var second = new FileAssociations(_root, WriteFile("2.exe", []));
        second.Repair();
        Assert.IsEmpty(second.GetRegistered(), "登録していない場合は何もしない");

        new FileAssociations(_root, first).Apply([".gif"]);
        second.Repair();
        Assert.AreEqual(first, second.RegisteredExePath);

        File.Delete(first);
        second.Repair();
        Assert.AreEqual(Path.Combine(Folder, "2.exe"), second.RegisteredExePath);
        CollectionAssert.AreEqual(new[] { ".gif" }, second.GetRegistered().ToArray());
    }

    [TestMethod]
    public void 拡張子は名前の順に並ぶ()
    {
        var extensions = FileAssociations.Extensions.Select(x => x.Extension).ToArray();
        CollectionAssert.AreEqual(extensions.Order(StringComparer.Ordinal).ToArray(), extensions);
        CollectionAssert.AllItemsAreUnique(extensions);
        CollectionAssert.DoesNotContain(extensions, ".zip");
        CollectionAssert.IsSubsetOf(new[] { ".avif", ".mp4", ".pdf" }, extensions);
    }

    [TestMethod]
    public Task 設定画面で変えた場合だけ登録する() => RunOnUI(() =>
    {
        var associations = new FileAssociations(_root, Environment.ProcessPath!);
        WindowConfigs Open() => new(new IMVConfig(), associations);

        Assert.IsFalse(new WindowConfigs(new IMVConfig()).associationTab.IsVisible);
        var window = Open();
        Assert.IsTrue(window.associationTab.IsVisible);
        Assert.IsNull(window.AssociationsToApply);
        Assert.IsFalse(window.defaultAppsButton.IsEnabled);

        var item = window.associationList.Items.OfType<FileAssociationItem>().Single(x => x.Extension == ".png");
        item.IsChecked = true;
        CollectionAssert.AreEqual(new[] { ".png" }, window.AssociationsToApply!.ToArray());
        Assert.IsTrue(window.AddsAssociations);
        associations.Apply(window.AssociationsToApply!);

        window = Open();
        Assert.IsNull(window.AssociationsToApply);
        Assert.IsTrue(window.defaultAppsButton.IsEnabled);
        window.associationList.Items.OfType<FileAssociationItem>().Single(x => x.IsChecked).IsChecked = false;
        Assert.IsEmpty(window.AssociationsToApply!);
        Assert.IsFalse(window.AddsAssociations);
        Assert.IsFalse(window.defaultAppsButton.IsEnabled);

        // 別の場所の IMV.exe で登録してある場合は、適用すると、この IMV.exe に変わる
        new FileAssociations(_root, @"C:\IMV.exe").Apply([".png"]);
        window = Open();
        CollectionAssert.AreEqual(new[] { ".png" }, window.AssociationsToApply!.ToArray());
        Assert.IsFalse(window.AddsAssociations);
        return Task.CompletedTask;
    });
}
