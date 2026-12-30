using Avalonia;

namespace IMV.State;

/// <summary>
/// 画像を表示する範囲の、拡大と移動。全体が収まる大きさを 1 倍とする
/// </summary>
public sealed class ViewTransform
{
    public const double MinZoom = 0.1;
    public const double MaxZoom = 32;

    private Size _viewport;

    public double Zoom { get; private set; } = 1;

    /// <summary>拡大した内容の左上の位置</summary>
    public Point Offset { get; private set; }

    public bool IsDefault => Zoom == 1;

    /// <summary>範囲に収まらない部分があり、見える場所を動かせるかどうか</summary>
    public bool CanPan => Zoom > 1;

    public void Reset() => (Zoom, Offset) = (1, default);

    /// <summary>
    /// 表示する範囲の大きさを変える。同じ場所が見えるようにする。
    /// </summary>
    public void Resize(Size viewport)
    {
        // 表示する前などは、位置を失わないよう、そのままにする
        if (viewport == _viewport || viewport.Width <= 0 || viewport.Height <= 0)
            return;

        if (_viewport != default)
            Offset = new Point(Offset.X * viewport.Width / _viewport.Width, Offset.Y * viewport.Height / _viewport.Height);
        _viewport = viewport;
        Clamp();
    }

    /// <summary>
    /// 指定した位置に見えているものを動かさずに、倍率を変える。1 倍より小さい場合は、中央に置く。
    /// </summary>
    public void ZoomTo(double zoom, Point center)
    {
        // 1 倍を通り過ぎるときは、1 倍で止める。計算の誤差や、上限と下限での端数で、1 倍に戻せなくなるのも防ぐ
        zoom = Math.Abs(zoom - 1) < 0.001 || (Zoom - 1) * (zoom - 1) < 0
            ? 1
            : Math.Clamp(zoom, MinZoom, MaxZoom);

        Offset = center + (Offset - center) * (zoom / Zoom);
        Zoom = zoom;
        Clamp();
    }

    /// <summary>
    /// 見える場所を動かす。
    /// </summary>
    public void Pan(Vector delta)
    {
        Offset += delta;
        Clamp();
    }

    /// <summary>内容の外側が見えないようにする。範囲より小さい場合は、中央に置く</summary>
    private void Clamp()
    {
        Offset = new Point(ClampAxis(Offset.X, _viewport.Width), ClampAxis(Offset.Y, _viewport.Height));

        double ClampAxis(double offset, double length)
        {
            var space = length * (1 - Zoom);
            return space >= 0 ? space / 2 : Math.Clamp(offset, space, 0);
        }
    }

    /// <summary>
    /// 見えている位置を、拡大していないときの位置に直す。
    /// </summary>
    public Point ToContent(Point position) => (position - Offset) / Zoom;

    /// <summary>
    /// 範囲の一部だけを受け持つコントロールに使う行列を求める。
    /// </summary>
    /// <param name="origin">範囲の中での、コントロールの左上の位置</param>
    public Matrix GetMatrix(Point origin)
        => Matrix.CreateScale(Zoom, Zoom)
            * Matrix.CreateTranslation(Offset.X + origin.X * (Zoom - 1), Offset.Y + origin.Y * (Zoom - 1));
}
