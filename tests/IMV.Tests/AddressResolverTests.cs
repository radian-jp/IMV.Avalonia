using IMV.IO;
using SkiaSharp;
using System.Text;

namespace IMV.Tests;

[TestClass]
public class AddressResolverTests : TestBase
{
    private static readonly byte[] _pdf = Samples.Pdf(SKColors.Red, SKColors.Blue);
    private static readonly byte[] _singleTiff = Samples.Tiff([0]);
    private static readonly byte[] _multiTiff = Samples.Tiff([0, 0]);

    private static void AssertTarget(string folder, string? fileName, string input)
    {
        var target = AddressResolver.Resolve(input);
        Assert.IsNotNull(target, $"見つかりません: {input}");
        Assert.AreEqual(folder, target.Folder);
        Assert.AreEqual(fileName, target.FileName);
    }

    [TestMethod]
    public void フォルダとファイル()
    {
        var file = WriteFile(@"Sub\Photo.jpg");
        var sub = Path.GetDirectoryName(file)!;

        AssertTarget(sub, null, sub);
        AssertTarget(sub, null, sub + @"\");
        AssertTarget(sub, "Photo.jpg", file);
    }

    [TestMethod]
    public void 入力の揺れを吸収する()
    {
        var file = WriteFile(@"Sub\Photo.jpg");
        var sub = Path.GetDirectoryName(file)!;

        AssertTarget(sub, "Photo.jpg", $"  \"{file}\" ");
        AssertTarget(sub, "Photo.jpg", file.Replace('\\', '/'));
        AssertTarget(sub, "Photo.jpg", Path.Combine(Folder, "sUB", "pHOTO.JPG"));
        AssertTarget(sub, null, Path.Combine(sub, "..", "Sub"));

        Environment.SetEnvironmentVariable("IMV_TESTS_FOLDER", Folder);
        AssertTarget(sub, null, @"%IMV_TESTS_FOLDER%\Sub");
    }

    [TestMethod]
    public void ドライブ名だけの場合はルートを開く()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        AssertTarget(root, null, root[..2].ToLowerInvariant());
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("abc")]
    [DataRow(@"..\abc")]
    [DataRow(@"C:abc")]
    public void 完全なパスでない場合は開かない(string? input)
        => Assert.IsNull(AddressResolver.Resolve(input));

    [TestMethod]
    public void 存在しない場合は開かない()
    {
        var zip = WriteFile("a.zip", Samples.Zip(("b.jpg", [1])));

        Assert.IsNull(AddressResolver.Resolve(Path.Combine(Folder, "none")));
        Assert.IsNull(AddressResolver.Resolve(Path.Combine(Folder, "none.pdf")));
        Assert.IsNull(AddressResolver.Resolve(Path.Combine(Folder, "none.zip", "a.jpg")));
        Assert.IsNull(AddressResolver.Resolve(zip + @"\none.jpg"));
        Assert.IsNull(AddressResolver.Resolve(zip + @"\none.pdf"));
    }

    [TestMethod]
    public void パスの環境変数を置き換えない場合()
    {
        var folder = Path.GetDirectoryName(WriteFile(@"%TEMP%\a.jpg"))!;
        Assert.AreEqual(folder, AddressResolver.ResolvePath(folder)?.Folder);
    }

    [TestMethod]
    public void ZIPの中()
    {
        var zip = WriteFile("a.zip", Samples.Zip(("top.jpg", [1]), ("sub/deep/b.jpg", [2])));

        AssertTarget(zip, null, zip);
        AssertTarget(zip, "top.jpg", zip + @"\top.jpg");
        AssertTarget(zip + @"\sub", null, zip + @"\sub");
        AssertTarget(zip + @"\sub\deep", "b.jpg", zip + @"\sub\deep\b.jpg");
    }

    [TestMethod]
    public void PDFはフォルダとして開く()
    {
        var pdf = WriteFile("a.pdf", _pdf);

        AssertTarget(pdf, null, pdf);
        Assert.AreEqual(2, AddressResolver.Resolve(pdf)?.Document?.PageCount);
        AssertTarget(pdf, "ページ 2", pdf + @"\ページ 2");
        Assert.IsNull(AddressResolver.Resolve(pdf + @"\ページ 3"));
    }

    [TestMethod]
    public void 複数ページのTIFFだけをフォルダとして開く()
    {
        var multi = WriteFile("multi.tif", _multiTiff);
        var single = WriteFile("single.tif", _singleTiff);

        AssertTarget(multi, null, multi);
        AssertTarget(multi, "ページ 1", multi + @"\ページ 1");
        AssertTarget(Folder, "single.tif", single);
    }

    [TestMethod]
    public void ZIPの中のPDFとTIFF()
    {
        var zip = WriteFile("a.zip", Samples.Zip(("sub/a.pdf", _pdf), ("multi.tif", _multiTiff), ("single.tif", _singleTiff)));

        AssertTarget(zip + @"\sub\a.pdf", null, zip + @"\sub\a.pdf");
        AssertTarget(zip + @"\sub\a.pdf", "ページ 2", zip + @"\sub\a.pdf\ページ 2");
        AssertTarget(zip + @"\multi.tif", null, zip + @"\multi.tif");
        AssertTarget(zip, "single.tif", zip + @"\single.tif");
    }

    [TestMethod]
    public void 拡張子のような名前のフォルダ()
    {
        var folder = Path.GetDirectoryName(WriteFile(@"folder.pdf\a.jpg"))!;
        var zip = WriteFile("a.zip", Samples.Zip(("inner.pdf/b.jpg", [1])));

        AssertTarget(folder, null, folder);
        AssertTarget(folder, "a.jpg", folder + @"\a.jpg");
        AssertTarget(zip + @"\inner.pdf", null, zip + @"\inner.pdf");
        AssertTarget(zip + @"\inner.pdf", "b.jpg", zip + @"\inner.pdf\b.jpg");
    }

    [TestMethod]
    public void 壊れたPDFとZIP()
    {
        var pdf = WriteFile("broken.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 broken"));
        var zip = WriteFile("broken.zip", [1, 2, 3]);

        AssertTarget(pdf, null, pdf);
        Assert.IsNull(AddressResolver.Resolve(pdf)?.Document);
        Assert.IsNull(AddressResolver.Resolve(zip + @"\a.jpg"));
    }
}
