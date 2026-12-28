namespace IMV.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using IMV.State;
using RadianTools.UI.Common;
using RadianTools.UI.IO;

public partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty]
    private IFolderItem? _selectedFolder;

    /// <summary>一覧に表示するフォルダ。ツリーにないフォルダをアドレス欄から開くこともある</summary>
    [ObservableProperty]
    private string? _currentFolder;

    [ObservableProperty]
    private ImageViewState _viewState = ImageViewState.Shared;

    partial void OnSelectedFolderChanged(IFolderItem? value)
    {
        // ツリーの選択が外れても、一覧は開いたままにする
        // スマートフォンの中は、先に読み込む必要があるため、メインウィンドウで開く
        if (value != null && !PortableDevices.IsPortablePath(value.FilePath))
            CurrentFolder = value.FilePath;
    }
}
