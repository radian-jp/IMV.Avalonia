using Avalonia;
using IMV.State;

namespace IMV.Tests;

/// <summary>画像の拡大と移動の計算</summary>
[TestClass]
public class ViewTransformTests
{
    private readonly ViewTransform _view = new();

    [TestInitialize]
    public void Prepare() => _view.Resize(new Size(800, 600));

    [TestMethod]
    public void 拡大してもマウスの位置のものは動かない()
    {
        var mouse = new Point(600, 150);
        _view.ZoomTo(2, mouse);
        Assert.AreEqual(mouse, mouse.Transform(_view.GetMatrix(default)));
        Assert.AreEqual(mouse, _view.ToContent(mouse));
        Assert.AreEqual(new Point(-600, -150), _view.Offset);

        // 見開きの右側のコントロールも、全体を1枚として拡大した位置になる
        var right = new Point(400, 0);
        Assert.AreEqual(
            new Point(700, 100).Transform(_view.GetMatrix(default)) - right,
            (new Point(700, 100) - right).Transform(_view.GetMatrix(right)));

        // 左のページが広がり、右側の場所に見えている
        Assert.IsLessThan(400, _view.ToContent(new Point(190, 0)).X);
        _view.Pan(new Vector(600, 0));
        Assert.AreEqual(new Point(300, 75), _view.ToContent(new Point(600, 0)));
    }

    [TestMethod]
    public void 画像の外側が見えるまでは移動しない()
    {
        _view.Pan(new Vector(50, 50));
        Assert.AreEqual(default, _view.Offset, "拡大していなければ動かない");

        _view.ZoomTo(3, new Point(400, 300));
        _view.Pan(new Vector(9999, -9999));
        Assert.AreEqual(new Point(0, -1200), _view.Offset);
    }

    [TestMethod]
    public void はみ出した内容の端まで動かせる()
    {
        Assert.IsFalse(_view.CanPan);
        _view.SetContent(new Rect(0, -100, 900, 800));
        Assert.AreEqual(default, _view.Offset, "はみ出しても、見えている場所は変わらない");
        Assert.IsTrue(_view.IsDefault);
        Assert.IsTrue(_view.CanPan);
        _view.Pan(new Vector(-999, 999));
        Assert.AreEqual(new Point(-100, 100), _view.Offset);
        Assert.IsFalse(_view.IsDefault);

        _view.ZoomTo(2, default);
        _view.Pan(new Vector(-9999, 9999));
        Assert.AreEqual(new Point(-1000, 200), _view.Offset);

        // 全体が収まれば動かせない。中央に置くとはみ出す場合は、その分だけずらす
        _view.Reset();
        _view.SetContent(new Rect(0, 0, 1600, 600));
        _view.ZoomTo(0.5, default);
        Assert.IsFalse(_view.CanPan);
        Assert.AreEqual(new Point(0, 150), _view.Offset);

        _view.Reset();
        _view.SetContent(default);
        Assert.IsTrue(_view.IsDefault);
        Assert.IsFalse(_view.CanPan);
    }

    [TestMethod]
    public void 大きさを変えても同じ場所が見える()
    {
        _view.ZoomTo(3, new Point(400, 300));
        _view.Pan(new Vector(9999, -9999));
        _view.Resize(default);
        _view.Resize(new Size(400, 300));
        Assert.AreEqual(new Point(0, -600), _view.Offset);
    }

    [TestMethod]
    public void 続けて倍率を変えても1倍で止まる()
    {
        for (var i = 0; i < 10; i++)
            _view.ZoomBy(1.25, new Point(100, 100));
        for (var i = 0; i < 10; i++)
            _view.ZoomBy(1 / 1.25, new Point(700, 500));
        Assert.IsTrue(_view.IsDefault);
        Assert.AreEqual(default, _view.Offset);

        // 上限と下限で端数になった後も、1 倍を飛び越えない
        foreach (var (first, step) in new[] { (1000.0, 1 / 1.25), (0.001, 1.25) })
        {
            _view.ZoomTo(first, default);
            Assert.AreEqual(first > 1 ? _view.MaxZoom : _view.MinZoom, _view.Zoom);
            for (var i = 0; i < 30 && !_view.IsDefault; i++)
                _view.ZoomBy(step, default);
            Assert.IsTrue(_view.IsDefault);
            Assert.AreEqual(default, _view.Offset);
        }
    }

    [TestMethod]
    public void 縮小すると中央に置き動かせない()
    {
        _view.ZoomTo(0.5, new Point(700, 100));
        Assert.AreEqual(new Point(200, 150), _view.Offset);
        Assert.IsFalse(_view.CanPan);
        _view.Pan(new Vector(50, 50));
        Assert.AreEqual(new Point(200, 150), _view.Offset);
        _view.Resize(new Size(400, 300));
        Assert.AreEqual(new Point(100, 75), _view.Offset);

        _view.Reset();
        Assert.IsTrue(_view.IsDefault);
        Assert.AreEqual(default, _view.Offset);
    }

    [TestMethod]
    public void 大きい画像も小さい画像も原寸にできる()
    {
        _view.SetActualZoom(50);
        _view.ZoomTo(50, default);
        Assert.AreEqual(50, _view.Zoom);
        _view.SetActualZoom(0.02);
        _view.ZoomTo(0.02, default);
        Assert.AreEqual(0.02, _view.Zoom, "倍率を直接指定したときは、1 倍で止めない");
        _view.ZoomTo(1000, default);
        Assert.AreEqual(32, _view.Zoom);
    }

    [TestMethod]
    public void 倍率を文字に変換して読み取る()
    {
        foreach (var (scale, text) in new[] { (0.03512, "3.51%"), (0.05, "5%"), (0.6349, "63.5%"), (1, "100%"), (12.5, "1250%") })
            Assert.AreEqual(text, ZoomText.Format(scale));

        foreach (var (text, scale) in new (string?, double?)[]
        {
            ("63.5%", 0.635), (" 200 ", 2), ("１５０％", 1.5), ("100 %", 1),
            ("", null), (null, null), ("abc", null), ("0", null), ("-50", null), ("1e999", null), ("NaN", null),
        })
            Assert.AreEqual(scale, ZoomText.Parse(text), text);
    }
}
