using Avalonia.Interactivity;
using IMV.IO;
using RadianTools.UI.ViewModels;

namespace IMV.Views;

/// <summary>「関連付け」タブの1行</summary>
public sealed class FileAssociationItem(string extension, string kind) : ViewModelBase
{
    public string Extension => extension;
    public string Kind => kind;

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
    private bool _isChecked;

    /// <summary>今の既定のアプリの名前</summary>
    public string DefaultApp
    {
        get => _defaultApp;
        set => SetProperty(ref _defaultApp, value);
    }
    private string _defaultApp = "";
}

/// <summary>
/// 「関連付け」タブ。設定ファイルには書かず、「変更を適用」で Windows に登録する
/// </summary>
public partial class WindowConfigs
{
    private readonly FileAssociationItem[] _associations =
        [.. FileAssociations.Extensions.Select(x => new FileAssociationItem(x.Extension, x.Kind))];

    /// <summary>表示したときに登録してあった拡張子</summary>
    private IReadOnlyCollection<string> _registered = [];

    /// <summary>登録してあるのが、別の場所の IMV.exe かどうか</summary>
    private bool _isOtherExe;

    private string[] CheckedExtensions => [.. _associations.Where(x => x.IsChecked).Select(x => x.Extension)];

    /// <summary>Windows に登録する拡張子。登録を変える必要がない場合は null</summary>
    public IReadOnlyCollection<string>? AssociationsToApply
    {
        get
        {
            var extensions = CheckedExtensions;
            var isSame = _registered.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(extensions);
            return isSame && !(_isOtherExe && extensions.Length > 0) ? null : extensions;
        }
    }

    /// <summary>新しく登録する拡張子があるかどうか</summary>
    public bool AddsAssociations => CheckedExtensions.Except(_registered, StringComparer.OrdinalIgnoreCase).Any();

    private void InitializeAssociations(FileAssociations associations)
    {
        _registered = associations.GetRegistered();
        _isOtherExe = associations.RegisteredExePath is { } path
            && !path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

        foreach (var item in _associations)
        {
            item.IsChecked = _registered.Contains(item.Extension, StringComparer.OrdinalIgnoreCase);
            item.PropertyChanged += (_, _) => UpdateDefaultAppsButton();
        }
        associationList.ItemsSource = _associations;
        associationTab.IsVisible = true;
        UpdateDefaultAppsButton();

        // Windows の設定で変えて戻ったときも、今の状態を表示する
        Activated += async (_, _) => await UpdateDefaultAppsAsync();
    }

    private async Task UpdateDefaultAppsAsync()
    {
        var names = await Task.Run(() => _associations.Select(x => FileAssociations.GetDefaultApp(x.Extension)).ToArray());
        foreach (var (item, name) in _associations.Zip(names))
            item.DefaultApp = name;
    }

    /// <summary>Windows の設定には、登録した後でなければ IMV が出てこない</summary>
    private void UpdateDefaultAppsButton()
        => defaultAppsButton.IsEnabled = _registered.Count > 0 && AssociationsToApply == null;

    private void CheckAll(bool isChecked)
    {
        foreach (var item in _associations)
            item.IsChecked = isChecked;
    }

    private void OnCheckAllClick(object? sender, RoutedEventArgs e) => CheckAll(true);

    private void OnUncheckAllClick(object? sender, RoutedEventArgs e) => CheckAll(false);

    private async void OnDefaultAppsClick(object? sender, RoutedEventArgs e)
        => await Launcher.LaunchUriAsync(new Uri(FileAssociations.SettingsUrl));
}
