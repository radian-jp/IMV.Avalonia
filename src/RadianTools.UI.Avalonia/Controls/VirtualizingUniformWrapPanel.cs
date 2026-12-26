using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using System.Collections.Specialized;

namespace RadianTools.UI.Controls;

/// <summary>
/// 同じ大きさのアイテムを横方向に並べて折り返し、表示範囲の行だけを生成する仮想化パネル。
/// アイテムの大きさは、生成済みのコンテナを計測して決める。
/// </summary>
public class VirtualizingUniformWrapPanel : VirtualizingPanel
{
    /// <summary>表示範囲の前後に余分に生成しておく行数</summary>
    private const int CacheRows = 1;

    private record struct Element(Control Control, object? RecycleKey, bool IsOwnContainer);

    /// <summary>生成済みのコンテナ（キーはアイテムのインデックス）</summary>
    private readonly SortedDictionary<int, Element> _realized = new();

    /// <summary>再利用待ちのコンテナ</summary>
    private readonly Dictionary<object, Stack<Control>> _recyclePool = new();

    /// <summary>パネル座標系での表示範囲（未確定の場合は null）</summary>
    private Rect? _viewport;

    private Size _itemSize;
    private int _columns = 1;

    /// <summary>ScrollIntoView 処理中のインデックス（表示範囲外でも破棄しない）</summary>
    private int _scrollingIndex = -1;

    public VirtualizingUniformWrapPanel()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var oldRange = GetRange();
        _viewport = e.EffectiveViewport;
        if (oldRange != GetRange())
            InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Items.Count;
        if (count == 0)
        {
            RecycleAll();
            return default;
        }

        // 全アイテムが同じ大きさなので、1つを計測して代表とする
        var sample = _realized.Count > 0 ? _realized.First().Value.Control : Realize(0);
        sample.Measure(Size.Infinity);
        _itemSize = sample.DesiredSize;
        if (_itemSize.Width <= 0 || _itemSize.Height <= 0)
            return default;

        _columns = double.IsInfinity(availableSize.Width)
            ? count
            : Math.Max(1, (int)Math.Floor(availableSize.Width / _itemSize.Width + 0.001));

        var (first, last) = GetRange();

        foreach (var index in _realized.Keys.Where(i => i < first || i > last).ToArray())
        {
            // フォーカス中のコンテナを破棄するとキーボード操作が途切れるため残す
            if (index != _scrollingIndex && !_realized[index].Control.IsKeyboardFocusWithin)
                Recycle(index);
        }

        for (var i = first; i <= last; i++)
            Realize(i);

        foreach (var element in _realized.Values)
            element.Control.Measure(Size.Infinity);

        var rows = (count + _columns - 1) / _columns;
        var width = Math.Min(count, _columns) * _itemSize.Width;
        return new Size(
            double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width),
            rows * _itemSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, element) in _realized)
            element.Control.Arrange(GetItemRect(index));

        return finalSize;
    }

    private Rect GetItemRect(int index)
        => new(new Point(index % _columns * _itemSize.Width, index / _columns * _itemSize.Height), _itemSize);

    /// <summary>
    /// 生成が必要なインデックス範囲を取得する。（表示範囲 + 前後 <see cref="CacheRows"/> 行）
    /// </summary>
    private (int First, int Last) GetRange()
    {
        var count = Items.Count;
        if (count == 0 || _itemSize.Height <= 0)
            return (0, -1);

        var lastRow = (count - 1) / _columns;
        var top = _viewport?.Top ?? 0;
        var bottom = _viewport?.Bottom ?? 0;
        var from = Math.Clamp((int)Math.Floor(top / _itemSize.Height) - CacheRows, 0, lastRow);
        var to = Math.Clamp((int)Math.Floor(bottom / _itemSize.Height) + CacheRows, from, lastRow);
        return (from * _columns, Math.Min(count - 1, (to + 1) * _columns - 1));
    }

    #region コンテナの生成と再利用

    private Control Realize(int index)
    {
        if (_realized.TryGetValue(index, out var existing))
            return existing.Control;

        var generator = ItemContainerGenerator!;
        var item = Items[index];

        if (!generator.NeedsContainer(item, index, out var recycleKey))
        {
            // アイテム自身がコンテナの場合
            var own = (Control)item!;
            generator.PrepareItemContainer(own, item, index);
            AddInternalChild(own);
            _realized.Add(index, new Element(own, null, true));
            generator.ItemContainerPrepared(own, item, index);
            return own;
        }

        if (recycleKey != null && _recyclePool.TryGetValue(recycleKey, out var pool) && pool.TryPop(out var recycled))
        {
            recycled.SetCurrentValue(IsVisibleProperty, true);
            generator.PrepareItemContainer(recycled, item, index);
            _realized.Add(index, new Element(recycled, recycleKey, false));
            generator.ItemContainerPrepared(recycled, item, index);
            return recycled;
        }

        var container = generator.CreateContainer(item, index, recycleKey);
        generator.PrepareItemContainer(container, item, index);
        AddInternalChild(container);
        _realized.Add(index, new Element(container, recycleKey, false));
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    private void Recycle(int index)
    {
        if (!_realized.Remove(index, out var element))
            return;

        if (element.IsOwnContainer)
        {
            RemoveInternalChild(element.Control);
            return;
        }

        ItemContainerGenerator!.ClearItemContainer(element.Control);

        if (element.RecycleKey == null)
        {
            RemoveInternalChild(element.Control);
            return;
        }

        element.Control.SetCurrentValue(IsVisibleProperty, false);
        if (!_recyclePool.TryGetValue(element.RecycleKey, out var pool))
            _recyclePool.Add(element.RecycleKey, pool = new());
        pool.Push(element.Control);
    }

    private void RecycleAll()
    {
        foreach (var index in _realized.Keys.ToArray())
            Recycle(index);
    }

    #endregion

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);

        // 末尾への追加は生成済みコンテナに影響しない。それ以外は番号がずれるため作り直す
        var isAppend = e.Action == NotifyCollectionChangedAction.Add &&
            e.NewStartingIndex + (e.NewItems?.Count ?? 0) == items.Count;
        if (!isAppend)
            RecycleAll();

        InvalidateMeasure();
    }

    protected override void OnItemsControlChanged(ItemsControl? oldValue)
    {
        base.OnItemsControlChanged(oldValue);

        // 以前の ItemsControl が生成したコンテナは再利用できない
        _realized.Clear();
        _recyclePool.Clear();
        Children.Clear();
    }

    protected override Control? ContainerFromIndex(int index)
        => _realized.TryGetValue(index, out var element) ? element.Control : null;

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, element) in _realized)
        {
            if (element.Control == container)
                return index;
        }
        return -1;
    }

    protected override IEnumerable<Control> GetRealizedContainers()
        => _realized.Values.Select(x => x.Control);

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count || !IsEffectivelyVisible)
            return null;

        _scrollingIndex = index;
        try
        {
            // アイテム数の変更などを反映し、全体の高さを確定させる
            UpdateLayout();
            if (index >= Items.Count || _itemSize.Height <= 0)
                return null;

            var container = Realize(index);
            container.Measure(Size.Infinity);
            container.Arrange(GetItemRect(index));
            container.BringIntoView();
            UpdateLayout();
            return container;
        }
        finally
        {
            _scrollingIndex = -1;
        }
    }

    /// <summary>
    /// キーボード操作での移動先を取得する。
    /// </summary>
    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Items.Count;
        if (count == 0)
            return null;

        var current = from is Control control ? IndexFromContainer(control) : -1;
        var pageRows = _itemSize.Height > 0 && _viewport is { } viewport
            ? Math.Max(1, (int)(viewport.Height / _itemSize.Height))
            : 1;

        var target = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.Next or NavigationDirection.Right => current + 1,
            NavigationDirection.Previous or NavigationDirection.Left => current - 1,
            NavigationDirection.Up => current - _columns,
            NavigationDirection.Down => current + _columns,
            NavigationDirection.PageUp => Math.Max(current - pageRows * _columns, current % _columns),
            NavigationDirection.PageDown => Math.Min(current + pageRows * _columns, count - 1),
            _ => -1
        };

        if (current < 0 && direction is not (NavigationDirection.First or NavigationDirection.Last))
            target = 0;

        if (wrap && (target < 0 || target >= count))
            target = target < 0 ? count - 1 : 0;

        return target < 0 || target >= count || target == current ? null : ScrollIntoView(target);
    }
}
