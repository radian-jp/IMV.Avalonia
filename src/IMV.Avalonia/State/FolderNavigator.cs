using IMV.IO;
using RadianTools.UI.Common;
using RadianTools.UI.Controls;
using RadianTools.UI.IO;

namespace IMV.State;

/// <summary>
/// <see cref="FolderNavigator"/> が操作する画面
/// </summary>
public interface IFolderView
{
    /// <summary>画面が表示されているかどうか。閉じた後は、待っていた移動を行わない</summary>
    bool IsVisible { get; }

    /// <summary>一覧に、画像もファイルもないかどうか</summary>
    bool IsListEmpty { get; }

    /// <summary>
    /// 一覧にフォルダを表示する。表示中のフォルダの場合は、読み込み直す。
    /// </summary>
    /// <param name="focus">ファイルか先頭の項目を選択して、フォーカスを移すかどうか</param>
    /// <param name="entry">「戻る」「進む」の場合は、移動先の履歴。検索と選択も元に戻す</param>
    /// <returns>ファイルが指定されていて、一覧で選択できなかった場合は false</returns>
    bool ShowFolder(AddressTarget target, bool focus, FolderHistoryEntry? entry);

    /// <summary>
    /// 一覧に表示中のフォルダの変化を、選択と位置を保ったまま反映する。画像ウィンドウを開いている場合は、そこにも反映する。
    /// </summary>
    Task RefreshListAsync();

    /// <summary>ツリーの、読み込み済みのフォルダの増減を反映する。</summary>
    Task RefreshTreeAsync();

    /// <summary>一覧で選択しているファイルかフォルダのパス。ない場合は null</summary>
    string? SelectedPath { get; }

    /// <summary>
    /// ツリーでフォルダを探して選択する。ツリーにないフォルダ（ネットワーク共有など）の場合は、選択を外す。
    /// </summary>
    /// <param name="path">フォルダのパス、または仮想フォルダのツリーパス</param>
    /// <param name="isCurrent">探している間に、別のフォルダが開かれていないかどうか</param>
    /// <returns>探している間に、別のフォルダが開かれた場合は false</returns>
    Task<bool> SelectInTreeAsync(string path, bool isTreePath, Func<bool> isCurrent);

    /// <summary>アドレス欄と移動のボタンを、今のフォルダに合わせる。メッセージは消す</summary>
    void UpdateLocation();

    void ShowMessage(string message, bool isError = true);

    /// <summary>画像ウィンドウを開いている場合は、一覧の画像に切り替える</summary>
    /// <param name="open">開いていない場合も、一覧で選択している画像で開くかどうか</param>
    Task UpdateImageWindowAsync(bool open);

    /// <summary>画像ウィンドウの表示をそのまま残し、これから一覧に表示する画像には移動できないようにする</summary>
    void KeepImageWindow();
}

/// <summary>
/// 開くフォルダを切り替えるクラス。ツリー、一覧、アドレス欄、履歴のどこから開く場合も、ここを通る。画面のスレッドから使うこと
/// </summary>
/// <remarks>読み込みを待つ間に別のフォルダを開いた場合は、後から開いたほうを優先する</remarks>
public sealed class FolderNavigator(IFolderView view)
{
    /// <summary>移動の番号。古い移動の結果を捨てるために使う</summary>
    private int _version;

    /// <summary>復元中のフォルダか、ほかのアプリから渡されたファイルを開く前のフォルダ。別のフォルダに移ると使わなくなる</summary>
    private (string Folder, int Version)? _restoring;

    /// <summary>移動してきたフォルダの履歴</summary>
    public FolderHistory History { get; } = new();

    /// <summary>開いているフォルダ（ZIP、PDF、複数ページのTIFFも可）。まだ開いていない場合は空</summary>
    public string CurrentFolder { get; private set; } = "";

    /// <summary>表示できるパス。「ごみ箱」などの仮想フォルダ（::{GUID}）の場合は空</summary>
    public string DisplayFolder => IsVirtualFolder(CurrentFolder) ? "" : CurrentFolder;

    /// <summary>
    /// 次の起動で開くフォルダ。復元が終わっていない場合は、次回も同じ場所を復元する。
    /// ほかのアプリから渡されたファイルを見ただけの場合は、その前のフォルダにする。
    /// </summary>
    public string FolderToRestore
        => _restoring is { } restoring && restoring.Version == _version ? restoring.Folder : DisplayFolder;

    /// <summary>一つ上のフォルダ。ドライブのルートや仮想フォルダの場合は null</summary>
    public string? ParentFolder
    {
        get
        {
            if (DisplayFolder.Length == 0)
                return null;

            return PortableDevices.IsPortablePath(CurrentFolder)
                ? PortableDevices.GetParent(CurrentFolder)
                : Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(CurrentFolder));
        }
    }

    private static bool IsVirtualFolder(string folder) => folder.StartsWith("::");

    private bool IsCurrent(int version) => version == _version && view.IsVisible;

    /// <summary>
    /// 待っている移動を取り消す。
    /// </summary>
    public void Cancel() => _version++;

    /// <summary>
    /// 入力されたフォルダを開く。ファイルの場合は、そのフォルダを開いてファイルを選択する。
    /// </summary>
    public Task OpenAddressAsync(string? address)
        => string.IsNullOrWhiteSpace(address)
            ? Task.CompletedTask
            : ResolveAndOpenAsync(() => AddressResolver.Resolve(address));

    /// <summary>
    /// なくなっている可能性のあるフォルダを、確認してから開く。
    /// </summary>
    public Task OpenPathAsync(string path) => ResolveAndOpenAsync(() => AddressResolver.ResolvePath(path));

    /// <summary>
    /// 一覧に表示されているフォルダを開く。
    /// </summary>
    public Task OpenFolderAsync(string folder) => OpenFolderAsync(folder, null);

    /// <summary>
    /// ツリーで選択されたフォルダを開く。キーで選択を続けて動かせるよう、フォーカスはツリーに残す。
    /// </summary>
    public Task OpenFromTreeAsync(IFolderItem item) => OpenFolderAsync(item.FilePath, item);

    private async Task OpenFolderAsync(string folder, IFolderItem? treeItem)
    {
        // PDF やスマートフォンの中は、読み込みに時間がかかることがあるため、別スレッドで読み込んでから開く
        if (FileSourceFactory.IsDocument(folder) || PortableDevices.IsPortablePath(folder))
        {
            await ResolveAndOpenAsync(() => AddressResolver.ResolvePath(folder), treeItem: treeItem);
            if (FileSourceFactory.IsDocument(folder) && !Exists(folder) && view.IsVisible && CurrentFolder != folder)
                await RefreshAfterMissingAsync(treeItem);
            return;
        }

        _version++;
        if (!Exists(folder))
        {
            view.ShowMessage("見つかりません");
            await RefreshAfterMissingAsync(treeItem);
            return;
        }

        await OpenAsync(new AddressTarget(folder, null), treeItem: treeItem);
    }

    /// <summary>
    /// フォルダ（ZIP、PDF なども可）があるかどうかを調べる。仮想フォルダと、ディスクの入っていないドライブなどは、あるとみなす。
    /// </summary>
    private static bool Exists(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || Path.GetPathRoot(folder) == folder || Directory.Exists(folder) || File.Exists(folder))
            return true;

        // ZIP の中のもの
        for (var path = Path.GetDirectoryName(folder); path != null && !Directory.Exists(path); path = Path.GetDirectoryName(path))
        {
            if (File.Exists(path))
                return true;
        }
        return false;
    }

    /// <summary>開こうとしたフォルダがなくなっていた場合に、今のフォルダのまま、一覧とツリーを最新の状態にする。</summary>
    private async Task RefreshAfterMissingAsync(IFolderItem? treeItem)
    {
        var version = _version;
        await RefreshAsync();

        // ツリーでは、なくなったフォルダが選択されていた
        if (treeItem != null && IsCurrent(version) && DisplayFolder.Length > 0)
            await view.SelectInTreeAsync(CurrentFolder, isTreePath: false, () => IsCurrent(version));
    }

    /// <summary>
    /// 「戻る」「進む」のフォルダを開く。
    /// </summary>
    /// <param name="entry"><see cref="History"/> の移動先。null の場合は何もしない</param>
    public Task MoveInHistoryAsync(FolderHistoryEntry? entry)
        => entry == null
            ? Task.CompletedTask
            : ResolveAndOpenAsync(
                () => entry.TreePath != null
                    ? new AddressTarget(entry.Folder, null)
                    : AddressResolver.ResolvePath(entry.Folder),
                entry);

    /// <summary>
    /// ほかのアプリから渡されたファイルかフォルダを開く。画像、動画、PDF、複数ページの TIFF は、画像ウィンドウでも開く。
    /// </summary>
    /// <param name="path">完全なパス</param>
    /// <param name="lastFolder">起動時に渡された場合は、前回終了時のフォルダ。渡されたものが見つからなければ、ここを開く</param>
    /// <returns>開けたかどうか</returns>
    public async Task<bool> OpenExternalAsync(string path, string? lastFolder = null)
    {
        var version = _version + 1;
        var previous = lastFolder ?? FolderToRestore;
        _restoring = previous.Length > 0 ? (previous, version) : null;
        if (await ResolveAndOpenAsync(() => AddressResolver.ResolvePath(path), openImage: true))
            return true;

        if (IsCurrent(version) && !string.IsNullOrEmpty(lastFolder))
        {
            await RestoreAsync(lastFolder);
            if (IsCurrent(version + 1))
                view.ShowMessage("渡されたファイルが見つかりません");
        }
        return false;
    }

    /// <summary>
    /// 前回終了時のフォルダを開く。なくなっている場合は、残っている階層を開く。
    /// </summary>
    /// <param name="keepImage">画像ウィンドウの表示を残し、フォーカスも移さない</param>
    public async Task RestoreAsync(string folder, bool keepImage = false)
    {
        var version = ++_version;
        _restoring = (folder, version);
        try
        {
            var target = await Task.Run(FindExistingFolder);
            if (IsCurrent(version) && target != null)
                await OpenAsync(target, keepImage: keepImage);
        }
        finally
        {
            if (_restoring?.Version == version)
                _restoring = null;
        }

        AddressTarget? FindExistingFolder()
        {
            for (string? path = folder; !string.IsNullOrEmpty(path); path = Path.GetDirectoryName(path))
            {
                if (AddressResolver.ResolvePath(path) is { FileName: null } target)
                    return target;
            }
            return null;
        }
    }

    /// <summary>
    /// 開いているフォルダと、ツリーを最新の状態にする。フォルダがなくなっている場合は、残っている階層を開く。
    /// 前の更新が終わっていない場合は、それを待つ。
    /// </summary>
    /// <param name="keepImage">上のフォルダを開く場合に、画像ウィンドウの表示を残し、フォーカスも移さない</param>
    public Task RefreshAsync(bool keepImage = false)
        => _refreshTask.IsCompleted ? _refreshTask = RefreshCoreAsync(keepImage) : _refreshTask;

    private Task _refreshTask = Task.CompletedTask;

    private async Task RefreshCoreAsync(bool keepImage)
    {
        var (folder, version) = (CurrentFolder, _version);
        var treeTask = view.RefreshTreeAsync();
        if (folder.Length > 0)
        {
            // PDF は、ここで読み込んだものを一覧の更新で使うため、終わるまで参照を残す
            var target = IsVirtualFolder(folder)
                ? new AddressTarget(folder, null)
                : await Task.Run(() => AddressResolver.ResolvePath(folder));
            if (IsCurrent(version))
            {
                if (target != null)
                    await view.RefreshListAsync();
                else
                    await LeaveMissingFolderAsync(folder, keepImage);
            }
            GC.KeepAlive(target);
        }
        await treeTask;
    }

    private async Task LeaveMissingFolderAsync(string folder, bool keepImage)
    {
        var version = _version + 1;
        await RestoreAsync(folder, keepImage);
        if (IsCurrent(version))
            view.ShowMessage(CurrentFolder == folder ? "見つかりません" : "フォルダがなくなったため、上のフォルダを開きました");
    }

    /// <summary>
    /// 開いているフォルダのドライブがなくなった場合に、残っているドライブに移る。
    /// </summary>
    public async Task UpdateDrivesAsync(DrivesChangedEventArgs e)
    {
        if (CurrentFolder.Length == 0)
            return;

        // 開いているフォルダのドライブに変化がなければ、そのままにする
        var folder = CurrentFolder;
        var drive = PortableDevices.GetDevicePath(folder) ?? Path.GetPathRoot(folder);
        if (!e.Removed.Contains(drive, StringComparer.OrdinalIgnoreCase))
            return;

        // メディアの入れ替えなどでドライブが残っている場合は、同じフォルダを開き直す
        var version = ++_version;
        AddressTarget? target = null;
        if (e.Drives.Contains(drive, StringComparer.OrdinalIgnoreCase))
            target = await Task.Run(() => AddressResolver.ResolvePath(folder) ?? AddressResolver.ResolvePath(drive!));

        // なくなった場合は、先頭のドライブに移る
        target ??= e.Drives.Count > 0 ? new AddressTarget(e.Drives[0], null) : null;
        if (IsCurrent(version) && target != null)
            await OpenAsync(target);
    }

    /// <summary>
    /// 取り出すドライブを開いている場合に、残るドライブに移る。待っている移動は取り消す。
    /// </summary>
    /// <param name="leaving">取り出すドライブ</param>
    /// <param name="drives">今のドライブ</param>
    /// <returns>移った場合は true</returns>
    public async Task<bool> LeaveDrivesAsync(IReadOnlyCollection<string> leaving, IEnumerable<string> drives)
    {
        _version++;
        if (!leaving.Contains(Path.GetPathRoot(CurrentFolder), StringComparer.OrdinalIgnoreCase)
            || drives.Except(leaving, StringComparer.OrdinalIgnoreCase).FirstOrDefault() is not { } drive)
            return false;

        await OpenAsync(new AddressTarget(drive, null));
        return true;
    }

    /// <summary>
    /// 開くフォルダを別スレッドで求めてから開く。応答の遅いドライブやネットワークで、画面が固まらないようにする。
    /// </summary>
    /// <param name="resolve">開くフォルダを求める処理。見つからない場合は null を返す</param>
    /// <param name="entry">「戻る」「進む」の場合は、移動先の履歴</param>
    /// <param name="treeItem">ツリーで選択された場合は、その項目</param>
    /// <param name="openImage">画像、動画、PDF などの場合に、画像ウィンドウでも開くかどうか</param>
    /// <returns>開いた場合は true。見つからない場合と、待つ間に別のフォルダを開いた場合は false</returns>
    private async Task<bool> ResolveAndOpenAsync(
        Func<AddressTarget?> resolve, FolderHistoryEntry? entry = null, IFolderItem? treeItem = null, bool openImage = false)
    {
        var version = ++_version;
        var task = Task.Run(resolve);
        if (await Task.WhenAny(task, Task.Delay(500)) != task && IsCurrent(version))
            view.ShowMessage("読み込んでいます…", isError: false);

        var target = await task;
        if (!IsCurrent(version))
            return false;

        if (target != null)
        {
            await OpenAsync(target, entry, treeItem, openImage);
            return true;
        }

        if (entry != null)
        {
            History.Remove(entry);
            view.UpdateLocation();
        }
        view.ShowMessage(treeItem != null ? "読み込めませんでした" : "見つかりません");
        return false;
    }

    /// <summary>
    /// 今のフォルダで行った検索を、履歴に加える。一覧を検索の結果に変える前に呼び出す。
    /// </summary>
    /// <param name="search">検索をやめて、元の一覧に戻す場合は null</param>
    public void SetSearch(FolderSearch? search)
    {
        SaveSelection();
        History.SetSearch(search);
    }

    private void SaveSelection()
    {
        if (History.Current is { } current)
            current.SelectedPath = view.SelectedPath;
    }

    private async Task OpenAsync(
        AddressTarget target, FolderHistoryEntry? entry = null, IFolderItem? treeItem = null, bool openImage = false, bool keepImage = false)
    {
        var version = _version;

        // 仮想フォルダは、ツリーで見つけてから開く
        if (entry?.TreePath is { } treePath &&
            !await view.SelectInTreeAsync(treePath, isTreePath: true, () => IsCurrent(version)))
            return;

        SaveSelection();
        CurrentFolder = target.Folder;
        if (keepImage)
            view.KeepImageWindow();
        var selected = view.ShowFolder(target, focus: treeItem == null && !keepImage, entry);

        if (entry != null)
            History.MoveTo(entry);
        else if (CurrentFolder.Length > 0)
            History.Visit(new FolderHistoryEntry(CurrentFolder, IsVirtualFolder(CurrentFolder) ? treeItem?.TreePath : null));

        // 同じフォルダを開き直した場合も、入力した文字列を実際のパスに揃える
        view.UpdateLocation();
        if (entry?.Search == null && GetProblem(target, selected) is { } message)
            view.ShowMessage(message);

        // ツリーの読み込みには時間がかかることがあるため、一覧を開いた後に選択を合わせる
        var treeTask = treeItem == null && entry?.TreePath == null
            ? view.SelectInTreeAsync(target.Folder, isTreePath: false, () => IsCurrent(version))
            : Task.CompletedTask;

        // PDF などは、最初のページから表示する。開けなかった場合は、Document がない
        var hasImage = selected && (target.FileName != null || target.Document != null);
        if (!keepImage)
            await view.UpdateImageWindowAsync(open: openImage && hasImage);
        await treeTask;
    }

    /// <returns>開いたフォルダの内容を表示できない理由。問題がない場合は null</returns>
    private string? GetProblem(AddressTarget target, bool selected)
    {
        if (!selected)
            return "一覧に表示できないファイルです";

        if (!view.IsListEmpty)
            return null;

        if (FileSourceFactory.IsDocument(target.Folder))
            return FileSourceFactory.IsPdf(target.Folder)
                ? "開けない PDF です（破損しているか、パスワード付きなど）"
                : "開けない画像です（破損しているなど）";

        return PortableDevices.GetDevicePath(target.Folder) == target.Folder
            && !FileEnumeratorFactory.Create(target.Folder).EnumerateFolders().Any()
                ? "ロックを解除し、USB の用途を「ファイル転送」にしてください"
                : null;
    }
}
