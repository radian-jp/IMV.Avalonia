using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RadianTools.UI.Windows;
using RadianTools.UI.Collections;
using RadianTools.UI.Common;
using RadianTools.UI.ViewModels;
using System.Collections.ObjectModel;

namespace RadianTools.UI.Controls;

/// <summary>
/// ファイルシステムや仮想フォルダ階層を表示・操作するためのツリービューコントロール。
/// </summary>
public partial class FolderTreeView : UserControl, IDisposable
{
    public static readonly StyledProperty<FolderRootMode> RootModeProperty =
        AvaloniaProperty.Register<FolderTreeView, FolderRootMode>(nameof(RootMode), FolderRootMode.DesktopVirtualFolders);

    public static readonly StyledProperty<IFolderItem?> SelectedItemProperty =
        AvaloniaProperty.Register<FolderTreeView, IFolderItem?>(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> SelectedTreePathProperty =
        AvaloniaProperty.Register<FolderTreeView, string?>(nameof(SelectedTreePath), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<FolderTreeView, double>(nameof(IconSize), 16.0);

    public static readonly StyledProperty<Thickness> IconMarginProperty =
        AvaloniaProperty.Register<FolderTreeView, Thickness>(nameof(IconMargin), new Thickness(2));

    public static readonly StyledProperty<Thickness> TextMarginProperty =
        AvaloniaProperty.Register<FolderTreeView, Thickness>(nameof(TextMargin), new Thickness(2));

    /// <summary>ルート階層の表示モード。</summary>
    public FolderRootMode RootMode
    {
        get => GetValue(RootModeProperty);
        set => SetValue(RootModeProperty, value);
    }

    /// <summary>選択中のフォルダ。</summary>
    public IFolderItem? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>選択中のフォルダのツリーパス。</summary>
    public string? SelectedTreePath
    {
        get => GetValue(SelectedTreePathProperty);
        set => SetValue(SelectedTreePathProperty, value);
    }

    /// <summary>アイコンの表示サイズ。</summary>
    public double IconSize
    {
        get => GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    /// <summary>アイコンの余白。</summary>
    public Thickness IconMargin
    {
        get => GetValue(IconMarginProperty);
        set => SetValue(IconMarginProperty, value);
    }

    /// <summary>フォルダ名の余白。</summary>
    public Thickness TextMargin
    {
        get => GetValue(TextMarginProperty);
        set => SetValue(TextMarginProperty, value);
    }

    /// <summary>
    /// 選択アイテム変更時のイベントハンドラ。
    /// </summary>
    public event EventHandler<FolderItemEventArgs>? SelectedItemChanged;

    private FolderTreeItemViewModel? _loadingTreeItemVm = null;

    private IFolderItemFactory _factory;

    /// <summary>初期化済みかどうか</summary>
    private bool _initialized;

    /// <summary>
    /// ツリーの最上位に表示されるアイテムのコレクション。
    /// </summary>
    public ObservableCollection<FolderTreeItemViewModel> _rootItems = new ();

    /// <summary>
    /// <see cref="FolderTreeView"/> のインスタンスを初期化します。
    /// </summary>
    public FolderTreeView()
    {
        InitializeComponent();

        _factory = new WindowsFolderItemFactory { RootMode = RootMode };
        treeView.ItemsSource = _rootItems;

        CreateRootItems();

        Loaded += OnLoaded;
    }

    /// <summary>
    /// ロード時イベント
    /// </summary>
    /// <param name="sender">送信元</param>
    /// <param name="e">イベント引数</param>
    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;

        if (string.IsNullOrEmpty(SelectedTreePath))
            return;

        try
        {
            if (await FindItemFromTreePathAsync(SelectedTreePath) is { } item)
                SelectItem(item);
        }
        catch (OperationCanceledException)
        {
            // 読み込み中に別のフォルダが開かれた場合は、そちらを優先する
        }
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SelectedItemProperty)
            OnSelectedItemChanged();
        else if (change.Property == RootModeProperty)
            CreateRootItems();
    }

    private void OnSelectedItemChanged()
    {
        SetCurrentValue(SelectedTreePathProperty, SelectedItem?.TreePath);
        SelectedItemChanged?.Invoke(
            this,
            new FolderItemEventArgs(SelectedItem));
    }

    /// <summary>
    /// 指定されたファイルパスに対応するアイテムを、ツリーを展開しながら探します。
    /// 別の検索を始めるか、アイテムが選択された場合は <see cref="OperationCanceledException"/> が発生します。
    /// </summary>
    /// <param name="filePath">ターゲットのファイルパス。</param>
    /// <returns>見つからない場合は null。</returns>
    public async Task<FolderTreeItemViewModel?> FindItemFromFilePathAsync(string filePath)
    {
        var token = BeginFind();
        if (string.IsNullOrEmpty(filePath))
            return null;

        IEnumerable<FolderTreeItemViewModel> drives = Array.Empty<FolderTreeItemViewModel>();

        // ルートモードに応じた探索開始位置の設定
        switch (RootMode)
        {
            case FolderRootMode.DesktopVirtualFolders:
                var pcNode = _rootItems.FirstOrDefault(item => item.Item.DisplayName == "PC");
                if (pcNode == null) return null;
                pcNode.IsExpanded = true;
                await pcNode.LoadChildrenAsync();
                token.ThrowIfCancellationRequested();
                drives = pcNode.Children;
                break;
            default:
                drives = _rootItems;
                break;
        }

        // 再帰的にパスを探索
        return await SearchChildFromFilePathAsync(filePath, drives, token);
    }

    /// <summary>
    /// 前の検索を中止し、新しい検索を始めます。
    /// </summary>
    private CancellationToken BeginFind()
    {
        _findCts?.Cancel();
        _findCts = new CancellationTokenSource();
        if (_disposed)
            _findCts.Cancel();
        return _findCts.Token;
    }

    private CancellationTokenSource? _findCts;

    /// <summary>
    /// 選択を解除します。
    /// </summary>
    public void ClearSelection() => treeView.SelectedItem = null;

    /// <summary>
    /// 指定したパスが、フォルダの配下にあるかどうかを判定します。
    /// </summary>
    private static bool IsUnder(string filePath, string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath))
            return false;

        // 「C:\abc」が「C:\a」の配下と判定されないよう、区切り文字まで含めて比較する
        var prefix = folderPath.TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return filePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 指定されたアイテムリストからパスに一致するノードを再帰的に検索します。
    /// </summary>
    private static async Task<FolderTreeItemViewModel?> SearchChildFromFilePathAsync(
        string filePath, IEnumerable<FolderTreeItemViewModel> items, CancellationToken token)
    {
        foreach (var child in items)
        {
            var childPath = child.Item.FilePath;
            if (childPath.Equals(filePath, StringComparison.OrdinalIgnoreCase))
            {
                child.IsExpanded = true;
                return child;
            }

            // パスの階層を掘り下げて探索
            if (IsUnder(filePath, childPath))
            {
                child.IsExpanded = true;
                await child.LoadChildrenAsync();
                token.ThrowIfCancellationRequested();
                var result = await SearchChildFromFilePathAsync(filePath, child.Children, token);
                if (result != null) return result;
            }
        }
        return null;
    }

    /// <summary>
    /// アイテムを選択し、表示範囲までスクロールします。
    /// </summary>
    /// <param name="vmItem">選択するアイテム</param>
    public void SelectItem(FolderTreeItemViewModel vmItem)
    {
        // SelectedItem / SelectedTreePath は TreeView_SelectionChanged で更新される
        treeView.SelectedItem = vmItem;

        if (treeView.TreeContainerFromItem(vmItem) is { } container)
            container.BringIntoView();
        else
            // 展開直後でコンテナが未生成の場合は、生成後（TreeViewItem_Loaded）にスクロールする
            _loadingTreeItemVm = vmItem;
    }

    #region IDisposable

    private bool _disposed = false;

    /// <inheritdoc/>
    public void Dispose()
    {
        var disposed = Interlocked.Exchange(ref _disposed, true);
        if (disposed)
            return;

        Loaded -= OnLoaded;
        _findCts?.Cancel();

        // ViewModelリソース破棄
        foreach (var item in _rootItems)
            item.Dispose();

        treeView.DataContext = null;
        _loadingTreeItemVm = null;
    }

    #endregion

    /// <summary>
    /// TreeViewの選択変更をプロパティへ反映します。
    /// </summary>
    /// <param name="sender">送信元</param>
    /// <param name="e">イベント引数</param>
    private void TreeView_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var vmItem = treeView.SelectedItem as FolderTreeItemViewModel;

        // ViewModel の選択状態を同期する
        foreach (var removed in e.RemovedItems.OfType<FolderTreeItemViewModel>())
            removed.IsSelected = false;
        if (vmItem != null)
        {
            vmItem.IsSelected = true;

            // 検索中に別のアイテムが選ばれた場合は、そちらを優先する
            _findCts?.Cancel();
        }

        SetCurrentValue(SelectedItemProperty, vmItem?.Item);
        SetCurrentValue(SelectedTreePathProperty, vmItem?.Item.TreePath ?? "");
    }

    /// <summary>
    /// 新しいViewModelインスタンスを生成し、イベント紐付けを行います。
    /// </summary>
    private void CreateRootItems()
    {
        _factory = new WindowsFolderItemFactory { RootMode = RootMode };

        // ルートアイテムの初期化：ファクトリから取得したアイテムをViewModelでラップする
        var items = _factory.GetRootItems()
            .DistinctBy(x => x.DisplayName)
            .Select(
                item => new FolderTreeItemViewModel(_factory, item, null)
            );

        _rootItems.Clear();
        _rootItems.AddRange(items);
    }

    /// <summary>
    /// UIのロード完了時に、選択待ちのアイテムを表示範囲までスクロールします。
    /// </summary>
    private void TreeViewItem_Loaded(object? sender, RoutedEventArgs e)
    {
        if (_loadingTreeItemVm == null ||
            sender is not TextBlock { DataContext: FolderTreeItemViewModel vmItem } textBlock ||
            vmItem != _loadingTreeItemVm)
            return;

        textBlock.FindAncestorOfType<TreeViewItem>()?.BringIntoView();
        _loadingTreeItemVm = null;
    }

    /// <summary>
    /// 指定されたツリーパスに対応するアイテムを、ツリーを展開しながら探します。
    /// 別の検索を始めるか、アイテムが選択された場合は <see cref="OperationCanceledException"/> が発生します。
    /// </summary>
    /// <param name="treePath">対象のツリーパス（ディレクトリ区切り文字で連結された文字列）。</param>
    /// <returns>途中の階層までしか見つからない場合は、その階層のアイテム。最上位も見つからない場合は null。</returns>
    public async Task<FolderTreeItemViewModel?> FindItemFromTreePathAsync(string treePath)
    {
        var token = BeginFind();
        if (string.IsNullOrEmpty(treePath))
            return null;

        // パスを分解してルートから順に辿る
        var parts = treePath.Split(Path.DirectorySeparatorChar);
        FolderTreeItemViewModel? current = null;

        foreach (var part in parts)
        {
            if (current != null)
            {
                await current.LoadChildrenAsync();
                token.ThrowIfCancellationRequested();
            }

            // 現在の階層から該当する名前のアイテムを探す
            var next = (current?.Children ?? _rootItems).FirstOrDefault(x => x.Name == part);
            if (next == null)
                break; // 途中の階層が見つからない場合は探索終了

            current = next;

            // 探索経路を自動的に展開する
            current.IsExpanded = true;
        }

        return current;
    }
}

/// <summary>
/// フォルダ選択変更イベントの引数クラス。
/// </summary>
public class FolderItemEventArgs
{
    public IFolderItem? Item { get; }

    public FolderItemEventArgs(IFolderItem? item)
    {
        Item = item;
    }
}
