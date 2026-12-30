using Avalonia;

namespace IMV.State;

/// <summary>
/// 画像を掴んで回しているときの、マウスの位置から角度への変換
/// </summary>
/// <param name="center">回転の中心</param>
/// <param name="start">掴んだ位置</param>
/// <param name="angle">掴んだときの角度（時計回り、度）</param>
public sealed class RotationDrag(Point center, Point start, double angle)
{
    /// <summary>90 度ごとの角度に吸い付く範囲（度）</summary>
    public const double SnapRange = 4;

    /// <summary>これより中心に近いと、わずかな動きで大きく回るため、角度を変えない</summary>
    private const double MinDistance = 8;

    private double _angle = Unsnap(angle);
    private Point _position = start;

    /// <summary>
    /// マウスの移動先から、画像の角度を求める。
    /// </summary>
    public double Move(Point position)
    {
        var from = _position - center;
        var to = position - center;
        if (((Vector)to).Length < MinDistance)
            return Snap(_angle);

        _position = position;
        if (((Vector)from).Length >= MinDistance)
        {
            // 前の位置からの差を足していき、何周でも続けて回せるようにする
            var delta = (Math.Atan2(to.Y, to.X) - Math.Atan2(from.Y, from.X)) * 180 / Math.PI;
            _angle += Math.IEEERemainder(delta, 360);
        }
        return Snap(_angle);
    }

    /// <summary>
    /// 90 度ごとの角度の近くでは、その角度にする。吸い付いた分は範囲の外で少しずつ追いつかせ、わずかな傾きにもできるようにする。
    /// </summary>
    private static double Snap(double angle)
    {
        var offset = Math.IEEERemainder(angle, 90);
        var distance = Math.Abs(offset);
        return distance >= SnapRange * 3
            ? angle
            : angle - offset + Math.Sign(offset) * Math.Max(0, distance - SnapRange) * 1.5;
    }

    /// <summary><see cref="Snap"/> の逆。傾けた画像を掴み直したときに、角度が飛ばないようにする</summary>
    private static double Unsnap(double angle)
    {
        var offset = Math.IEEERemainder(angle, 90);
        var distance = Math.Abs(offset);
        return distance >= SnapRange * 3 || distance < 0.001
            ? angle
            : angle - offset + Math.Sign(offset) * (distance / 1.5 + SnapRange);
    }
}
