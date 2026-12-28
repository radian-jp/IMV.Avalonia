namespace IMV.ViewModels;

using IMV.State;
using RadianTools.UI.Common;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    public IFolderItem? SelectedFolder
    {
        get => _selectedFolder;
        set
        {
            // ツリーの選択が外れても、一覧は開いたままにする
            // スマートフォンの中は、先に読み込む必要があるため、メインウィンドウで開く
            if (SetProperty(ref _selectedFolder, value) && value != null && !PortableDevices.IsPortablePath(value.FilePath))
                CurrentFolder = value.FilePath;
        }
    }
    private IFolderItem? _selectedFolder;

    /// <summary>一覧に表示するフォルダ。ツリーにないフォルダをアドレス欄から開くこともある</summary>
    public string? CurrentFolder
    {
        get => _currentFolder;
        set => SetProperty(ref _currentFolder, value);
    }
    private string? _currentFolder;

    public ImageViewState ViewState => ImageViewState.Shared;
}
