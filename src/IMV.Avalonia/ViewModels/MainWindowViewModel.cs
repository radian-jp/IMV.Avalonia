namespace IMV.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using IMV.State;
using RadianTools.UI.Common;

public partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty]
    private IFolderItem? _selectedFolder;

    /// <summary>一覧に表示するフォルダ。ツリーにないフォルダをアドレス欄から開くこともある</summary>
    [ObservableProperty]
    private string? _currentFolder;

    [ObservableProperty]
    private string _selectedTreePath = "";

    [ObservableProperty]
    private ImageViewState _viewState = ImageViewState.Shared;

    partial void OnSelectedFolderChanged(IFolderItem? value) => CurrentFolder = value?.FilePath;
}
