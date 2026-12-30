using Avalonia;

namespace IMV.State;

/// <summary>
/// 画像を表示する範囲の、拡大と移動。全体が収まる大きさを 1 倍とする
/// </summary>
public sealed class ViewTransform
{
    public double MinZoom { get; private set; } = 0.1;
    public double MaxZoom { get; private set; } = 32;

    private Size _viewport;

    /// <summary>1 倍のときに、内容がある範囲</summary>
    private Rect _content;

    public double Zoom { get; private set; } = 1;

    /// <summary>拡大した内容の左上の位置</summary>
    public Point Offset { get; private set; }

    public bool IsDefault => Zoom == 1 && Offset == default;

    /// <summary>範囲に収まらない部分があり、見える場所を動かせるかどうか</summary>
    public bool CanPan => _content.Width * Zoom > _viewport.Width + 0.5 || _content.Height * Zoom > _viewport.Height + 0.5;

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
        SetContent(default);
    }

    /// <summary>
    /// 表示する範囲の外にも内容がある場合に、その範囲を設定する。
    /// </summary>
    /// <param name="content">1 倍のときに、内容がある範囲。表示する範囲の内側は、常に含める</param>
    public void SetContent(Rect content)
    {
        _content = new Rect(_viewport).Union(content);
        Clamp();
    }

    /// <summary>
    /// 原寸にする倍率を設定する。画像が大きくても小さくても原寸にでき、大きい画像はその先まで拡大できるように、上限と下限を広げる。
    /// </summary>
    public void SetActualZoom(double zoom)
    {
        MinZoom = Math.Min(0.1, zoom);
        MaxZoom = Math.Max(32, zoom * 8);
    }

    /// <summary>
    /// 今の倍率に掛けて、少しずつ変える。1 倍を通り過ぎるときは、1 倍で止める。
    /// </summary>
    public void ZoomBy(double factor, Point center)
    {
        // 上限と下限で端数になった後も、1 倍に戻せるようにする
        var zoom = Zoom * factor;
        ZoomTo((Zoom - 1) * (zoom - 1) < 0 ? 1 : zoom, center);
    }

    /// <summary>
    /// 指定した位置に見えているものを動かさずに、倍率を変える。1 倍より小さい場合は、中央に置く。
    /// </summary>
    public void ZoomTo(double zoom, Point center)
    {
        // 計算の誤差で、1 倍に戻らなくなるのを防ぐ
        zoom = Math.Abs(zoom - 1) < 0.001 ? 1 : Math.Clamp(zoom, MinZoom, MaxZoom);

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

    /// <summary>内容の外側が見えないようにする。全体が収まる場合は、はみ出さない範囲で中央に置く</summary>
    private void Clamp()
    {
        Offset = new Point(
            ClampAxis(Offset.X, _viewport.Width, _content.Left, _content.Right),
            ClampAxis(Offset.Y, _viewport.Height, _content.Top, _content.Bottom));

        double ClampAxis(double offset, double length, double start, double end)
        {
            var atStart = -start * Zoom;
            var atEnd = length - end * Zoom;
            return atStart <= atEnd
                ? Math.Clamp(length * (1 - Zoom) / 2, atStart, atEnd)
                : Math.Clamp(offset, atEnd, atStart);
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
