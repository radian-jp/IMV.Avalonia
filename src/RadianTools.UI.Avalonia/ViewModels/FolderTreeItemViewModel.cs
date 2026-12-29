namespace RadianTools.UI.ViewModels;

using Avalonia.Threading;
using RadianTools.UI.Common;
using RadianTools.UI.Interop;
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
            if (SetProperty(ref _isExpanded, value) && _isExpanded)
                _ = LoadChildrenAsync();
        }
    }
    private bool _isExpanded;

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

    /// <summary>一度に追加する子アイテムの数。増やしても全体はほとんど速くならず、画面の止まる時間が延びる</summary>
    private const int AddBatchSize = 100;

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

        // 子フォルダを持つ可能性がある場合、ダミーアイテムを追加して「展開矢印」を表示させる
        if (Item.HasSubFolder)
            _children.Add(new FolderTreeItemViewModel(itemFactory, itemFactory.GetDummyItem(), parent));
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

        // 「読み込み中」のダミーアイテムを削除
        _children.Clear();

        // TreeView は画面外の項目も生成するため、まとめて追加すると固まる。少しずつ追加し、合間に操作や描画を処理する
        for (int i = 0; i < folders.Length; i++)
        {
            if (i > 0 && i % AddBatchSize == 0)
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);

            if (_loadCts.IsCancellationRequested)
                return;

            _children.Add(new FolderTreeItemViewModel(ItemFactory, folders[i], this));
        }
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
