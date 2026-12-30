using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using IMV.Config;
using IMV.IO;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using System.Globalization;

namespace IMV.Views;

/// <summary>設定画面を閉じた後に行う処理</summary>
public enum WindowConfigsResult
{
    /// <summary>何もしない（×ボタンで閉じた場合を含む）</summary>
    Cancel,

    /// <summary>画面の内容を保存して反映する</summary>
    Apply,

    /// <summary>キャッシュと設定ファイルを削除して、アプリを終了する</summary>
    DeleteAll
}

/// <summary>
/// 数値の入力欄を設定につなぐための変換。欄が空の間は、設定に書き込まない。
/// </summary>
public sealed class NumberInputConverter : IValueConverter
{
    public static NumberInputConverter Shared { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => System.Convert.ToDecimal(value, culture);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is decimal number ? (int)number : BindingOperations.DoNothing;
}

/// <summary>
/// 設定画面。<see cref="Window.ShowDialog{TResult}"/> で <see cref="WindowConfigsResult"/> を返す。
/// </summary>
public partial class WindowConfigs : Window
{
    /// <summary>フォントを指定しない場合に表示する名前</summary>
    private const string DefaultFontName = "（既定）";

    /// <summary>表示したときの設定</summary>
    private readonly IMVConfig _original = new();

    /// <summary>画面で編集している設定。フォント以外は、バインディングで直接書き換わる</summary>
    private IMVConfig _editing = new();

    /// <summary>数値の入力欄と、表示したときの値</summary>
    private readonly Dictionary<NumericUpDown, decimal> _numbers = [];

    /// <summary>
    /// デザイン画面・Runtime Loader用
    /// </summary>
    public WindowConfigs() => InitializeComponent();

    /// <param name="config">現在の設定（この画面では書き換えない）</param>
    /// <param name="associations">ファイルの関連付け。null の場合は「関連付け」タブを表示しない</param>
    public WindowConfigs(IMVConfig config, FileAssociations? associations = null) : this()
    {
        _original = config;
        loadThreadsNote.Text = string.Format(loadThreadsNote.Text!, ThumbnailListView.DefaultLoadThreads, Environment.ProcessorCount);

        // 設定済みのフォントは、この PC になくても残す
        string[] installed = [.. FontManager.Current.SystemFonts.Select(x => x.Name)];
        fontFamily.ItemsSource = installed
            .Append(config.FontFamily)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .Prepend(DefaultFontName)
            .ToArray();
        Resources["InputWidth"] = 190 * Math.Max(1.0, DialogLayout.GetFontScale(this));
        this.FitToScreen();
        AddHandler(LostFocusEvent, (_, _) => RestoreEmptyNumbers(), handledEventsToo: true);
        ShowConfig(config);
        if (associations != null)
            InitializeAssociations(associations);
    }

    private void ShowConfig(IMVConfig config)
    {
        _editing = config.Clone();
        if (!Enum.IsDefined(_editing.ImageWindowPageMode) || _editing.ImageWindowPageMode == ImageWindowPageMode.NotSet)
            _editing.ImageWindowPageMode = ImageWindowPageMode.Single;
        if (!IMVConfig.PdfDpiChoices.Contains(_editing.PdfDpi))
            _editing.PdfDpi = IMVConfig.PdfDpiChoices[0];
        DataContext = _editing;

        foreach (var input in this.GetLogicalDescendants().OfType<NumericUpDown>())
        {
            // 設定ファイルの値が範囲の外の場合は、範囲に収める
            var value = Math.Clamp(input.Value ?? input.Minimum, input.Minimum, input.Maximum);
            input.Value = value;
            _numbers[input] = value;
        }

        fontFamily.SelectedItem = fontFamily.Items.OfType<string>()
            .FirstOrDefault(x => x.Equals(config.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? DefaultFontName;
    }

    /// <summary>
    /// 空にした数値の欄を、表示したときの値に戻す。
    /// </summary>
    private void RestoreEmptyNumbers()
    {
        foreach (var (input, value) in _numbers)
            input.Value ??= value;
    }

    /// <summary>
    /// 画面の内容を反映した設定を作成する。
    /// </summary>
    /// <param name="current">現在の設定。画面にない項目は、この値にする</param>
    public IMVConfig GetConfig(IMVConfig current)
    {
        RestoreEmptyNumbers();
        var config = _editing.Clone();
        config.CopyStateFrom(current);
        config.FontFamily = fontFamily.SelectedItem is string name && name != DefaultFontName ? name : "";
        config.ThumbnailCacheInfo.Folder = config.ThumbnailCacheInfo.Folder?.Trim() ?? "";

        // この画面を開いている間に、画像ウィンドウのボタンで変更されることがあるため、変更した場合だけ反映する
        if (config.ImageWindowPageMode == _original.ImageWindowPageMode)
            config.ImageWindowPageMode = current.ImageWindowPageMode;
        return config;
    }

    private async void OnApplyClick(object? sender, RoutedEventArgs e) => await ApplyAsync();

    private async void OnResetClick(object? sender, RoutedEventArgs e)
    {
        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            "すべてのタブの設定を初期状態に戻します。よろしいですか？\n\n戻した設定はすぐに反映されます。",
            "初期状態に戻す",
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.OK)
            return;

        ShowConfig(new IMVConfig());
        CheckAll(false);
        await ApplyAsync();
    }

    private async void OnDeleteAllClick(object? sender, RoutedEventArgs e)
    {
        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            "サムネイルのキャッシュ、設定ファイル、エラーの記録、関連付けの登録をすべて削除して、IMV を終了します。よろしいですか？\n\n" +
            "削除したファイルは元に戻せません。画像や動画のファイルは削除しません。",
            "全削除して終了",
            MessageBoxDefaultButton.Button2);
        if (result == DialogResult.OK)
            Close(WindowConfigsResult.DeleteAll);
    }

    /// <summary>
    /// 入力内容を確認し、問題がなければ画面を閉じて反映する。
    /// </summary>
    private async Task ApplyAsync()
    {
        var config = GetConfig(_original);

        IsEnabled = false;
        try
        {
            if (config.ThumbnailCacheInfo.Enabled &&
                await GetFolderErrorAsync(config.GetResolvedThumbnailCacheInfo().Folder) is { } error)
            {
                tabs.SelectedItem = cacheTab;
                await MessageBoxWindow.ShowError(this, $"キャッシュの保存先のフォルダを使用できません。\n\n{error}", "設定");
                return;
            }
        }
        finally
        {
            IsEnabled = true;
        }

        Close(WindowConfigsResult.Apply);
    }

    /// <summary>
    /// フォルダを作成し、書き込めるかどうかを確認する。
    /// </summary>
    /// <returns>使用できない場合は、その理由</returns>
    private static Task<string?> GetFolderErrorAsync(string folder) => Task.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
            using var _ = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    });

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(WindowConfigsResult.Cancel);

    /// <remarks>保存先の欄を変更していても、適用するまでは、使用中の保存先を対象にする</remarks>
    private async void OnManageCacheClick(object? sender, RoutedEventArgs e)
        => await new WindowThumbnailCache(_original.GetResolvedThumbnailCacheInfo().Folder).ShowDialog(this);

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        // 現在の保存先を開く。まだ作成されていない場合は、残っている上の階層を開く
        var current = GetConfig(_original).GetResolvedThumbnailCacheInfo().Folder;
        var start = await Task.Run(() => FindExistingFolder(current));

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "キャッシュの保存先",
            SuggestedStartLocation = start != null ? await StorageProvider.TryGetFolderFromPathAsync(start) : null
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            cacheFolder.Text = path;

        static string? FindExistingFolder(string? folder)
        {
            while (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                folder = Path.GetDirectoryName(folder);
            return folder;
        }
    }
}
