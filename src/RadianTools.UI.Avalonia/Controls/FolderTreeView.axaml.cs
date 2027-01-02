using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RadianTools.UI.Windows;
using RadianTools.UI.Collections;
using RadianTools.UI.Common;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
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

    /// <summary>
    /// 右クリックなどで、アイテムのメニューが求められたときのイベント。アイテムは選択されません。
    /// </summary>
    public event EventHandler<FolderContextEventArgs>? ItemContextRequested;

    /// <summary>
    /// ドライブや機器の増減と、名前の変化を、ツリーに反映した後に発生するイベント。
    /// </summary>
    public event EventHandler<DrivesChangedEventArgs>? DrivesChanged;

    /// <summary>階層を、行の左の余白にする変換</summary>
    public static readonly IValueConverter IndentConverter =
        new FuncValueConverter<int, Thickness>(static depth => new Thickness(depth * 16, 0, 0, 0));

    /// <summary>見えるアイテムだけを並べた一覧</summary>
    private readonly FolderTreeRows _rows;

    /// <summary>選択中のアイテム。親が折りたたまれて見えない場合も残し、もう一度展開したときに選択を戻す</summary>
    private FolderTreeItemViewModel? _selected;

    /// <summary>プログラムから、一覧の選択だけを合わせている間は true</summary>
    private bool _syncingSelection;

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
        _rows = new FolderTreeRows(_rootItems);
        _rows.Updated += SyncSelection;
        treeList.ItemsSource = _rows.Rows;
        treeList.AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        WheelScroll.Attach(treeList);
        treeList.AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);
        treeList.AddHandler(ContextRequestedEvent, OnContextRequested);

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
        {
            CreateRootItems();
            if (_driveWatcher != null)
                _updateDevicesTask = UpdateDevicesAsync(++_updateDrivesVersion);
        }
    }

    private void OnSelectedItemChanged()
    {
        SetCurrentValue(SelectedTreePathProperty, SelectedItem?.TreePath);
        SelectedItemChanged?.Invoke(
            this,
            new FolderItemEventArgs(SelectedItem));
    }

    /// <summary>
    /// 指定されたファイルパスに対応するアイテムを、ドライブの配下から、ツリーを展開しながら探します。
    /// 別の検索を始めるか、アイテムが選択された場合は <see cref="OperationCanceledException"/> が発生します。
    /// </summary>
    /// <param name="filePath">ターゲットのファイルパス。</param>
    /// <returns>見つからない場合は null。</returns>
    public async Task<FolderTreeItemViewModel?> FindItemFromFilePathAsync(string filePath)
    {
        var token = BeginFind();
        if (string.IsNullOrEmpty(filePath))
            return null;

        // 機器は、ツリーを作った後で追加される
        if (PortableDevices.IsPortablePath(filePath))
        {
            await _updateDevicesTask;
            token.ThrowIfCancellationRequested();
        }

        // 「ピクチャ」などの特殊フォルダは対象にしない
        var drives = GetDrives().Concat(GetDevices()).ToArray();

        // 再帰的にパスを探索
        return await SearchChildFromFilePathAsync(filePath, drives, token);
    }

    /// <summary>ツリーの最上位にあるドライブを取得します。</summary>
    private IEnumerable<FolderTreeItemViewModel> GetDrives()
        => _rootItems.Where(x => x.FilePath.Length > 0 && Path.GetPathRoot(x.FilePath) == x.FilePath);

    /// <summary>ツリーの最上位にある、スマートフォンなどの機器を取得します。ドライブのすぐ後に並びます。</summary>
    private IEnumerable<FolderTreeItemViewModel> GetDevices()
        => _rootItems.Where(x => PortableDevices.IsPortablePath(x.FilePath));

    #region ドライブと機器の増減

    private DriveChangeWatcher? _driveWatcher;
    private int _updateDrivesVersion;
    private Task _updateDevicesTask = Task.CompletedTask;

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (!_disposed && _driveWatcher == null && TopLevel.GetTopLevel(this) is { } topLevel)
        {
            _driveWatcher = new DriveChangeWatcher(topLevel);
            _driveWatcher.Changed += OnDriveChanged;
            _updateDevicesTask = UpdateDevicesAsync(_updateDrivesVersion);
        }
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        StopDriveWatcher();
    }

    private void StopDriveWatcher()
    {
        _driveWatcher?.Dispose();
        _driveWatcher = null;
    }

    private async void OnDriveChanged(object? sender, EventArgs e)
    {
        var version = ++_updateDrivesVersion;
        _updateDevicesTask = UpdateDevicesAsync(version);

        IFolderItem[] items;
        try
        {
            // ドライブの名前の取得には時間がかかることがあるため、別スレッドで行う
            var factory = _factory;
            items = await Task.Run(() => factory.GetDriveItems().ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (version == _updateDrivesVersion && !_disposed)
            UpdateRootItems(GetDrives().ToArray(), items, 0);
    }

    /// <summary>
    /// 接続中の機器をツリーに反映します。写真の読み込みなどで待たされることがあるため、ドライブとは別に行います。
    /// </summary>
    private async Task UpdateDevicesAsync(int version)
    {
        var factory = _factory;
        IFolderItem[] items;
        try
        {
            items = await Task.Run(() => factory.GetDeviceItems().ToArray());
        }
        catch (Exception ex)
        {
            // 機器のドライバーによって様々なエラーがありえる。機器が使えないだけで、ほかの操作は続けられるようにする
            Logger.Shared.Error(ex.ToString());
            return;
        }

        if (version == _updateDrivesVersion && !_disposed)
            UpdateRootItems(GetDevices().ToArray(), items, GetDrives().Count());
    }

    /// <summary>
    /// ドライブまたは機器の一覧を、パスと名前で今のツリーと比べ、変化した分だけを反映します。変化のないものの展開や選択は保たれます。
    /// </summary>
    /// <param name="current">今のツリーにあるもの</param>
    /// <param name="items">新しい一覧</param>
    /// <param name="start">ツリーの最上位で、一覧の先頭になる位置</param>
    private void UpdateRootItems(
        IReadOnlyList<FolderTreeItemViewModel> current, IReadOnlyList<IFolderItem> items, int start)
    {
        var removed = current.Where(x => !items.Any(item => IsSame(x, item))).ToArray();
        foreach (var drive in removed)
        {
            // 配下を選択したまま取り除くと、残ったアイテムが選択されることがあるため、先に解除する
            if (_selected != null && IsInTree(_selected, drive))
                ClearSelection();

            _rootItems.Remove(drive);
            drive.Dispose();
        }

        // 続けて並び、残っているものの順番は変わらないため、違う位置に挿入していく
        var added = false;
        for (int i = 0; i < items.Count; i++)
        {
            var index = start + i;
            if (index < _rootItems.Count && IsSame(_rootItems[index], items[i]))
            {
                items[i].Dispose();
                continue;
            }

            _rootItems.Insert(index, new FolderTreeItemViewModel(_factory, items[i], null));
            added = true;
        }

        if (removed.Length > 0 || added)
            DrivesChanged?.Invoke(this, new DrivesChangedEventArgs(
                GetDrives().Concat(GetDevices()).Select(x => x.FilePath).ToArray(),
                removed.Select(x => x.FilePath).ToArray()));

        static bool IsSame(FolderTreeItemViewModel vm, IFolderItem item)
            => vm.FilePath == item.FilePath && vm.Name == item.DisplayName;
    }

    private static bool IsInTree(FolderTreeItemViewModel? item, FolderTreeItemViewModel root)
    {
        while (item != null && item != root)
            item = item.Parent;
        return item != null;
    }

    #endregion

    /// <summary>
    /// 読み込み済みの階層を読み直し、フォルダの増減を反映します。展開と選択は保ち、選択中のフォルダがなくなった場合は、選択を外します。
    /// </summary>
    /// <remarks>終わる前に、もう一度呼び出さないこと</remarks>
    public async Task RefreshAsync()
    {
        // 機器とのやり取りには時間がかかるため、機器の中を開いているときだけ読み直す
        await Task.WhenAll(_rootItems
            .Where(x => !PortableDevices.IsPortablePath(x.FilePath) || IsInTree(_selected, x))
            .Select(x => x.RefreshAsync())
            .ToArray());

        for (var item = _selected; item != null; item = item.Parent)
        {
            if ((item.Parent?.Children ?? _rootItems).Contains(item))
                continue;

            ClearSelection();
            return;
        }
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
    public void ClearSelection() => Select(null);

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
                var result = await SearchChildFromFilePathAsync(filePath, [.. child.Children], token);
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
        for (var parent = vmItem.Parent; parent != null; parent = parent.Parent)
            parent.IsExpanded = true;

        Select(vmItem);
        treeList.ScrollIntoView(vmItem);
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
        StopDriveWatcher();

        // ViewModelリソース破棄
        foreach (var item in _rootItems)
            item.Dispose();

        treeList.DataContext = null;
    }

    #endregion

    /// <summary>
    /// 利用者が選択を変えたときに、プロパティへ反映します。
    /// </summary>
    private void TreeList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingSelection && !_rows.IsUpdating)
            Select(treeList.SelectedItem as FolderTreeItemViewModel);
    }

    /// <summary>
    /// 一覧の選択を、選択中のアイテムに合わせます。折りたたまれていて見えない場合は、一覧では何も選択しません。
    /// </summary>
    private void SyncSelection()
    {
        _syncingSelection = true;
        try
        {
            treeList.SelectedIndex = _selected == null ? -1 : _rows.Rows.IndexOf(_selected);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void Select(FolderTreeItemViewModel? vmItem)
    {
        if (_selected == vmItem)
        {
            SyncSelection();
            return;
        }

        if (_selected != null)
            _selected.IsSelected = false;
        _selected = vmItem;
        SyncSelection();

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
    /// 矢印以外の場所をダブルクリックしたときに、展開と折りたたみを切り替えます。
    /// </summary>
    private void TreeList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<ToggleButton>(includeSelf: true) == null &&
            source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: FolderTreeItemViewModel { HasChildren: true } item })
            item.IsExpanded = !item.IsExpanded;
    }

    /// <summary>
    /// 右クリックでは選択を変えません。取り出すドライブを、メニューを出すだけで開いてしまわないようにするためです。
    /// </summary>
    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(treeList).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
            e.Handled = true;
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (ItemContextRequested is not { } handler ||
            (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)
                is not { DataContext: FolderTreeItemViewModel { IsSelectable: true } item } container)
            return;

        e.Handled = true;
        handler(this, new FolderContextEventArgs(item.Item, container, e.TryGetPosition(container, out _)));
    }

    /// <summary>
    /// ツリーのキー操作。↑ と ↓ は、一覧のコントロールに任せます。
    /// </summary>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || treeList.SelectedItem is not FolderTreeItemViewModel item)
            return;

        var rows = _rows.Rows;
        var index = treeList.SelectedIndex;
        switch (e.Key)
        {
            case Key.Enter when item.HasChildren:
                item.IsExpanded = !item.IsExpanded;
                break;

            case Key.Add when item.HasChildren:
                item.IsExpanded = true;
                break;

            case Key.Subtract:
                item.IsExpanded = false;
                break;

            case Key.Left when item is { IsExpanded: true, HasChildren: true }:
                item.IsExpanded = false;
                break;

            case Key.Left when item.Parent != null:
                MoveTo(rows.IndexOf(item.Parent));
                break;

            case Key.Right when item is { IsExpanded: false, HasChildren: true }:
                item.IsExpanded = true;
                break;

            case Key.Right when item is { IsExpanded: true, HasChildren: true } && item.Children[0].IsSelectable:
                MoveTo(index + 1);
                break;

            case Key.Home:
                MoveTo(0);
                break;

            case Key.End:
                MoveTo(rows.Count - 1);
                break;

            case Key.PageUp:
                MoveTo(Math.Max(0, index - GetPageRows()));
                break;

            case Key.PageDown:
                MoveTo(Math.Min(rows.Count - 1, index + GetPageRows()));
                break;

            case Key.Left or Key.Right:
                break;

            default:
                return;
        }
        e.Handled = true;

        void MoveTo(int target)
        {
            if (!rows[target].IsSelectable)
                return;

            Select(rows[target]);
            treeList.ScrollIntoView(target);
            treeList.UpdateLayout();
            treeList.ContainerFromIndex(target)?.Focus(NavigationMethod.Directional);
        }

        int GetPageRows()
        {
            var height = treeList.ContainerFromIndex(index)?.Bounds.Height ?? 0;
            return height > 0 ? Math.Max(1, (int)(treeList.Bounds.Height / height) - 1) : 1;
        }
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
/// ドライブ変更イベントの引数クラス。
/// </summary>
/// <param name="Drives">現在のドライブと機器のルートパス（ツリーに並んでいる順）</param>
/// <param name="Removed">ツリーから取り除いたドライブのルートパス。名前が変わって入れ替えたドライブも含む</param>
public record DrivesChangedEventArgs(IReadOnlyList<string> Drives, IReadOnlyList<string> Removed);

/// <summary>
/// アイテムのメニューが求められたときのイベントの引数クラス。
/// </summary>
/// <param name="Item">対象のアイテム</param>
/// <param name="Target">メニューを表示するコントロール</param>
/// <param name="IsPointer">マウスなどで求められたかどうか。キーの場合は false</param>
public record FolderContextEventArgs(IFolderItem Item, Control Target, bool IsPointer);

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
