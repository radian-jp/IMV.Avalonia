using Avalonia.Controls;
using IMV.IO;
using IMV.State;
using RadianTools.UI.Controls;
using RadianTools.UI.Windows;

namespace IMV.Views;

/// <summary>
/// USB メモリなどの取り出し
/// </summary>
public partial class MainWindow
{
    private const string EjectTitle = "ドライブの取り出し";

    private bool _ejecting;

    /// <summary>
    /// ツリーの右クリックメニュー。USB でつながっているドライブでは取り出しを、ドライブ以外のフォルダでは IMChg に送る項目を表示する
    /// </summary>
    private async void OnTreeContextRequested(object? sender, FolderContextEventArgs e)
    {
        // ドライブ以外の項目では、機器を調べない
        var drive = e.Item.FilePath;
        if (IMChgLink.GetSendPath(drive) is { } path && Path.GetPathRoot(path) != path)
        {
            var itemIMChg = new MenuItem { Header = "IMChgに送る" };
            itemIMChg.Click += async (_, _) => await WindowIMChg.SendAsync(this, path);
            OpenTreeMenu(e, itemIMChg);
            return;
        }

        if (_ejecting || Path.GetPathRoot(drive) != drive || await Task.Run(() => UsbStorage.Find(drive)) is not { } storage)
            return;

        // 調べている間に閉じられたり、ツリーが変わったりした場合
        if (_closing || TopLevel.GetTopLevel(e.Target) == null)
            return;

        var item = new MenuItem { Header = "取り出し" };
        item.Click += async (_, _) => await EjectAsync(e.Item.DisplayName, storage);
        OpenTreeMenu(e, item);
    }

    private static void OpenTreeMenu(FolderContextEventArgs e, MenuItem item)
    {
        var menu = new ContextMenu
        {
            ItemsSource = new[] { item },
            Placement = e.IsPointer ? PlacementMode.Pointer : PlacementMode.Bottom
        };
        menu.Open(e.Target);
    }

    /// <summary>
    /// 確認してから、ドライブのある機器を取り出す。
    /// </summary>
    private async Task EjectAsync(string name, UsbStorage storage)
    {
        var message = $"「{name}」を取り出しますか？";
        if (storage.Drives.Count > 1)
            message += "\n\n同じ機器にある、次のドライブも一緒に取り出します。\n"
                + string.Join("、", storage.Drives.Select(x => x.TrimEnd('\\')));
        if (_ejecting || await MessageBoxWindow.ShowOKCancel(this, message, EjectTitle) != DialogResult.OK || _closing)
            return;

        _ejecting = true;
        try
        {
            // 開いたままでは使用中になるため、先に別のドライブへ移る
            var folder = _navigator.CurrentFolder;
            var left = await _navigator.LeaveDrivesAsync(storage.Drives, Environment.GetLogicalDrives());

            IFolderView view = this;
            view.ShowMessage("取り出しています…", isError: false);
            var ejected = await Task.Run(storage.Eject);
            if (_closing)
                return;

            ShowAddressError(null);
            if (ejected)
            {
                view.ShowMessage("取り出しました。抜いても大丈夫です", isError: false);
                return;
            }

            // 取り出しを待つ間に別のフォルダを開いていなければ、元のフォルダに戻る
            if (left && _navigator.History.Previous is { } previous && previous.Folder == folder)
                await _navigator.MoveInHistoryAsync(previous);
            await MessageBoxWindow.ShowError(
                this,
                $"「{name}」は使用中のため、取り出せませんでした。\n\n"
                    + "ほかのアプリで開いているファイルやフォルダを閉じてから、もう一度試してください。",
                EjectTitle);
        }
        finally
        {
            _ejecting = false;
        }
    }
}
