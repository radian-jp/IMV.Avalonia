using RadianTools.UI.ViewModels;

namespace IMV.State;

public class ImageViewState : ViewModelBase
{
    public static ImageViewState Shared { get; } = new();

    public int SelectedThumbnailIndex
    {
        get => _selectedThumbnailIndex;
        set => SetProperty(ref _selectedThumbnailIndex, value);
    }
    private int _selectedThumbnailIndex = -1;
}
