namespace RadianTools.UI.ViewModels;

using RadianTools.UI.Common;
using RadianTools.UI.Windows.Interop;
using RadianTools.UI.IO;
using System.Collections.ObjectModel;
using System.IO;

/// <summary>
/// ツリービューの各階層におけるフォルダアイテムのビューモデル。
/// </summary>
public class FolderTreeItemViewModel : ViewModelBase, IDisposable
{
    /// <summary>親階層のアイテム。ルートの場合はnull。</summary>
    public FolderTreeItemViewModel? Parent { get; }

    /// <summary>内部データとしてのフォルダアイテム本体。</summary>
    public IFolderItem Item { get; }

    /// <summary>子アイテムを生成するためのファクトリ。</summary>
    public IFolderItemFactory ItemFactory { get; }

    public string Name => Item.DisplayName;
    public string FilePath => Item.FilePath;
    public string TreePath => Item.TreePath;

    /// <summary>子階層のアイテムリスト。</summary>
    public ObservableCollection<FolderTreeItemViewModel> Children => _children;
    private ObservableCollection<FolderTreeItemViewModel> _children = new();

    /// <summary>
    /// フォルダの展開状態
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!SetProperty(ref _isExpanded, value))
                return;

            StructureChanged?.Invoke(this);
            if (_isExpanded)
                _ = LoadChildrenAsync();
        }
    }
    private bool _isExpanded;

    /// <summary>展開と折りたたみをしたときと、子アイテムを読み込んだときに発生するイベント</summary>
    internal event Action<FolderTreeItemViewModel>? StructureChanged;

    /// <summary>ツリーの階層。最上位は 0</summary>
    public int Depth { get; }

    /// <summary>展開できるかどうか（展開の矢印を表示するかどうか）</summary>
    public bool HasChildren => _children.Count > 0;

    /// <summary>
    /// フォルダ選択有無
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
    private bool _isSelected;

    /// <summary>選択できるかどうか（「読み込み中」の表示は選択できない）</summary>
    public bool IsSelectable => !Item.IsDummy;

    private readonly CancellationTokenSource _loadCts = new();
    private Task? _loadTask;

    /// <summary>
    /// <see cref="FolderTreeItemViewModel"/> のインスタンスを初期化します。
    /// </summary>
    /// <param name="itemFactory">アイテム生成用ファクトリ</param>
    /// <param name="item">保持するデータモデル</param>
    /// <param name="parent">親ビューモデル</param>
    public FolderTreeItemViewModel(IFolderItemFactory itemFactory, IFolderItem item, FolderTreeItemViewModel? parent)
    {
        ItemFactory = itemFactory;
        Item = item;
        Parent = parent;
        Depth = parent == null ? 0 : parent.Depth + 1;

        // 子フォルダを持つ可能性がある場合、ダミーアイテムを追加して「展開矢印」を表示させる
        if (Item.HasSubFolder)
            _children.Add(new FolderTreeItemViewModel(itemFactory, itemFactory.GetDummyItem(), this));
    }

    /// <summary>
    /// 子階層のアイテムを読み込みます（遅延読み込み）。読み込み済みの場合は何もしません。
    /// </summary>
    public Task LoadChildrenAsync() => _loadTask ??= LoadChildrenCoreAsync();

    private async Task LoadChildrenCoreAsync()
    {
        IFolderItem[] folders = [];
        try
        {
            // フォルダが多いと時間がかかるため、取得とソートは別スレッドで行う
            var items = await Item.EnumFoldersAsync(_loadCts.Token);

            // フォルダ優先で名前順に並び替え
            folders = await Task.Run(() => items
                .OrderBy(x => string.IsNullOrEmpty(x.FilePath))
                .ThenBy(x => !Directory.Exists(x.FilePath))
                .ThenBy(x => x.FilePath, NaturalStringComparer.Shared)
                .ThenBy(x => x.DisplayName, NaturalStringComparer.Shared)
                .ToArray(), _loadCts.Token);
        }
        catch
        {
            // アクセス権限エラー等を想定、特に処理はしない
        }

        // スマートフォンは、ロックを解除してファイル転送を許可するまで中身が見えない。もう一度開けるように、読み込む前の状態に戻す
        if (folders.Length == 0 && PortableDevices.GetDevicePath(FilePath) == FilePath && !_loadCts.IsCancellationRequested)
        {
            _loadTask = null;
            IsExpanded = false;
            return;
        }

        // 子フォルダがあるかどうかを1件ずつ調べるため、別スレッドで作る
        var children = await Task.Run(() => folders.Select(x => new FolderTreeItemViewModel(ItemFactory, x, this)).ToArray());
        if (_loadCts.IsCancellationRequested)
        {
            foreach (var child in children)
                child.Dispose();
            return;
        }

        // 画面に見える行だけが作られるため、「読み込み中」のダミーアイテムと、まとめて入れ替えてよい
        _children.Clear();
        foreach (var child in children)
            _children.Add(child);
        OnPropertyChanged(nameof(HasChildren));
        StructureChanged?.Invoke(this);
    }

    /// <summary>
    /// 読み込みを中止し、子階層も含めてアイテムを解放します。
    /// </summary>
    public void Dispose()
    {
        _loadCts.Cancel();

        // 別スレッドで使用中の場合は、使い終わった後にファイナライザーで解放される
        if (_loadTask is null or { IsCompleted: true })
            Item.Dispose();

        foreach (var child in _children)
            child.Dispose();
    }
}
