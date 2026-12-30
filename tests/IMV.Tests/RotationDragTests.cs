using Avalonia;
using IMV.State;

namespace IMV.Tests;

/// <summary>画像を掴んで回すときの角度</summary>
[TestClass]
public class RotationDragTests
{
    private static readonly Point _center = new(400, 300);

    private static Point At(double degrees, double distance = 200)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return _center + new Point(cos, sin) * distance;
    }

    [TestMethod]
    public void マウスの向きに付いて何周でも回る()
    {
        var drag = new RotationDrag(_center, At(170), 0);
        Assert.AreEqual(30, drag.Move(At(200)), 1e-6, "左側の境目をまたいでも飛ばない");
        Assert.AreEqual(60, drag.Move(At(230, 50)), 1e-6, "中心からの距離は関係しない");
        for (var i = 1; i <= 10; i++)
            drag.Move(At(230 + i * 40));
        Assert.AreEqual(465, drag.Move(At(635)), 1e-6);
        Assert.AreEqual(-40, new RotationDrag(_center, At(10), 0).Move(At(-30)), 1e-6);
    }

    [TestMethod]
    public void 九十度ごとに吸い付き小さい傾きにもできる()
    {
        foreach (var angle in new[] { -90.0, 0, 90, 180 })
        {
            var drag = new RotationDrag(_center, At(0), 0);
            drag.Move(At(angle / 2));
            Assert.AreEqual(angle, drag.Move(At(angle + 3)), 1e-6);
            Assert.AreEqual(angle, drag.Move(At(angle - 3)), 1e-6);
            Assert.AreEqual(angle + 1.5, drag.Move(At(angle + 5)), 1e-6);
            Assert.AreEqual(angle - 12, drag.Move(At(angle - 12)), 1e-6);
        }
    }

    [TestMethod]
    public void 掴み直しても角度が飛ばない()
    {
        foreach (var angle in new[] { 0.0, 1.5, -8, 12, 45, 90, 91 })
            Assert.AreEqual(angle, new RotationDrag(_center, At(70), angle).Move(At(70)), 1e-6);
    }

    [TestMethod]
    public void 中心の近くでは回らない()
    {
        var drag = new RotationDrag(_center, At(0), 0);
        Assert.AreEqual(30, drag.Move(At(30)), 1e-6);
        Assert.AreEqual(30, drag.Move(At(200, 3)), 1e-6);
        Assert.AreEqual(40, drag.Move(At(40)), 1e-6);

        drag = new RotationDrag(_center, _center, 0);
        Assert.AreEqual(0, drag.Move(At(100)), 1e-6);
        Assert.AreEqual(20, drag.Move(At(120)), 1e-6);
    }
}
