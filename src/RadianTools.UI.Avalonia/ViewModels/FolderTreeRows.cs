using Avalonia.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace RadianTools.UI.ViewModels;

/// <summary>
/// フォルダツリーのうち、展開されていて見えるアイテムを、上から順に並べた平らな一覧。
/// 仮想化に対応した一覧のコントロールで、ツリーを表示するために使う。画面のスレッドから使うこと
/// </summary>
public sealed class FolderTreeRows
{
    private readonly ObservableCollection<FolderTreeItemViewModel> _roots;

    public AvaloniaList<FolderTreeItemViewModel> Rows { get; } = [];

    /// <summary>一覧を変えている間は true。この間の選択の変化は、利用者の操作によるものではない</summary>
    public bool IsUpdating { get; private set; }

    /// <summary>一覧を変え終えたときに発生するイベント</summary>
    public event Action? Updated;

    public FolderTreeRows(ObservableCollection<FolderTreeItemViewModel> roots)
    {
        _roots = roots;
        _roots.CollectionChanged += OnRootsChanged;
        Update(() => Insert(0, _roots));
    }

    private void Update(Action action)
    {
        IsUpdating = true;
        try
        {
            action();
        }
        finally
        {
            IsUpdating = false;
        }
        Updated?.Invoke();
    }

    private void OnRootsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Update(() =>
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            Remove(0, Rows.Count);
            Insert(0, _roots);
            return;
        }

        foreach (var item in e.OldItems?.OfType<FolderTreeItemViewModel>() ?? [])
        {
            var index = Rows.IndexOf(item);
            if (index >= 0)
                Remove(index, 1 + CountDescendants(index));
        }

        if (e.NewItems == null)
            return;

        var next = e.NewStartingIndex + e.NewItems.Count;
        Insert(next < _roots.Count ? Rows.IndexOf(_roots[next]) : Rows.Count, e.NewItems.OfType<FolderTreeItemViewModel>());
    });

    /// <summary>展開と折りたたみ、または子アイテムの入れ替え</summary>
    private void OnStructureChanged(FolderTreeItemViewModel item)
    {
        var index = Rows.IndexOf(item);
        if (index < 0)
            return;

        var count = CountDescendants(index);
        if (count == 0 && !(item.IsExpanded && item.Children.Count > 0))
            return;

        Update(() =>
        {
            Remove(index + 1, count);
            if (item.IsExpanded)
                Insert(index + 1, item.Children);
        });
    }

    private int CountDescendants(int index)
    {
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Depth > Rows[index].Depth)
            end++;
        return end - index - 1;
    }

    private void Remove(int index, int count)
    {
        if (count == 0)
            return;

        for (int i = index; i < index + count; i++)
            Rows[i].StructureChanged -= OnStructureChanged;
        Rows.RemoveRange(index, count);
    }

    private void Insert(int index, IEnumerable<FolderTreeItemViewModel> items)
    {
        // 1件ずつ加えると、そのたびに一覧の並べ直しが起きるため、まとめて加える
        var rows = new List<FolderTreeItemViewModel>();
        AddVisible(items);
        if (rows.Count == 0)
            return;

        foreach (var row in rows)
            row.StructureChanged += OnStructureChanged;
        Rows.InsertRange(index, rows);

        void AddVisible(IEnumerable<FolderTreeItemViewModel> items)
        {
            foreach (var item in items)
            {
                rows.Add(item);
                if (item.IsExpanded)
                    AddVisible(item.Children);
            }
        }
    }
}
