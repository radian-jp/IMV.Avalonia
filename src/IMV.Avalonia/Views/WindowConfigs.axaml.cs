using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using IMV.Config;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;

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
/// 設定画面。<see cref="Window.ShowDialog{TResult}"/> で <see cref="WindowConfigsResult"/> を返す。
/// </summary>
public partial class WindowConfigs : Window
{
    /// <summary>フォントを指定しない場合に表示する名前</summary>
    private const string DefaultFontName = "（既定）";

    /// <summary>表示したときの設定</summary>
    private readonly IMVConfig _original = new();

    /// <summary>
    /// デザイン画面・Runtime Loader用
    /// </summary>
    public WindowConfigs() => InitializeComponent();

    /// <param name="config">現在の設定（この画面では書き換えない）</param>
    public WindowConfigs(IMVConfig config) : this()
    {
        _original = config;
        loadThreads.Maximum = Environment.ProcessorCount;
        loadThreadsNote.Text = string.Format(loadThreadsNote.Text!, ThumbnailListView.DefaultLoadThreads, Environment.ProcessorCount);
        cacheFolder.PlaceholderText = IMVConfig.DefaultThumbnailCacheFolder;

        fontSize.Minimum = IMVConfig.MinFontSize;
        fontSize.Maximum = IMVConfig.MaxFontSize;
        thumbnailSize.Minimum = IMVConfig.MinThumbnailSize;
        thumbnailSize.Maximum = IMVConfig.MaxThumbnailSize;
        nameLines.Maximum = IMVConfig.MaxThumbnailNameLines;
        maxImage.Minimum = IMVConfig.MinMaxImageMB;
        maxImage.Maximum = IMVConfig.MaxMaxImageMB;
        prefetchSize.Maximum = IMVConfig.MaxImagePrefetchMB;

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
        ShowConfig(config);
    }

    private void ShowConfig(IMVConfig config)
    {
        var cache = config.ThumbnailCacheInfo;

        fontFamily.SelectedItem = fontFamily.Items.OfType<string>()
            .FirstOrDefault(x => x.Equals(config.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? DefaultFontName;
        fontSize.Value = Math.Clamp(config.FontSize, IMVConfig.MinFontSize, IMVConfig.MaxFontSize);
        maxHistory.Value = config.MaxHistory;
        checkUpdate.SelectedIndex = config.CheckUpdateOnStartup ? 1 : 0;
        pageMode.SelectedIndex = Math.Max(0, config.ImageWindowPageMode - ImageWindowPageMode.Single);
        maxImage.Value = Math.Clamp(config.MaxImageMB, IMVConfig.MinMaxImageMB, IMVConfig.MaxMaxImageMB);
        prefetchSize.Value = Math.Clamp(config.ImagePrefetchMB, 0, IMVConfig.MaxImagePrefetchMB);
        thumbnailSize.Value = Math.Clamp(config.ThumbnailSize, IMVConfig.MinThumbnailSize, IMVConfig.MaxThumbnailSize);
        nameLines.Value = Math.Clamp(config.ThumbnailNameLines, 0, IMVConfig.MaxThumbnailNameLines);
        loadThreads.Value = Math.Clamp(config.ThumbnailLoadThreads, 0, Environment.ProcessorCount);
        searchDepth.Value = config.MaxThumbnailSearchDepth;
        bufferSize.Value = config.MaxThumbnailBufferMB;
        cacheEnabled.IsChecked = cache.Enabled;
        cacheFolder.Text = cache.Folder;
        retentionDays.Value = cache.RetentionDays;
        maxSize.Value = cache.MaxSizeMB;
        quality.Value = cache.Quality;
        skipThreshold.Value = cache.SkipThresholdMs;
        exitMode.SelectedIndex = (int)config.ThumbnailCacheOnExit;
    }

    /// <summary>
    /// 画面の内容を設定に書き込む。画面にない項目は変更しない。
    /// </summary>
    public void WriteTo(IMVConfig config)
    {
        var cache = _original.ThumbnailCacheInfo;

        config.FontFamily = fontFamily.SelectedItem is string name && name != DefaultFontName ? name : "";
        config.FontSize = GetValue(fontSize, _original.FontSize);
        config.ThumbnailSize = GetValue(thumbnailSize, _original.ThumbnailSize);
        config.ThumbnailNameLines = GetValue(nameLines, _original.ThumbnailNameLines);
        config.MaxImageMB = GetValue(maxImage, _original.MaxImageMB);
        config.ImagePrefetchMB = GetValue(prefetchSize, _original.ImagePrefetchMB);
        config.MaxHistory = GetValue(maxHistory, _original.MaxHistory);
        config.CheckUpdateOnStartup = checkUpdate.SelectedIndex == 1;
        config.ThumbnailLoadThreads = GetValue(loadThreads, _original.ThumbnailLoadThreads);
        config.MaxThumbnailSearchDepth = GetValue(searchDepth, _original.MaxThumbnailSearchDepth);
        config.MaxThumbnailBufferMB = GetValue(bufferSize, _original.MaxThumbnailBufferMB);
        config.ThumbnailCacheInfo = new ThumbnailCacheInfo
        {
            Enabled = cacheEnabled.IsChecked == true,
            Folder = cacheFolder.Text?.Trim() ?? "",
            RetentionDays = GetValue(retentionDays, cache.RetentionDays),
            MaxSizeMB = GetValue(maxSize, cache.MaxSizeMB),
            Quality = GetValue(quality, cache.Quality),
            SkipThresholdMs = GetValue(skipThreshold, cache.SkipThresholdMs)
        };
        config.ThumbnailCacheOnExit = (ThumbnailCacheExitMode)exitMode.SelectedIndex;

        // この画面を開いている間に、画像ウィンドウのボタンで変更されることがあるため、変更した場合だけ書き込む
        var mode = ImageWindowPageMode.Single + pageMode.SelectedIndex;
        if (mode != _original.ImageWindowPageMode)
            config.ImageWindowPageMode = mode;
    }

    /// <returns>入力された値。空の場合は元の値</returns>
    private static int GetValue(NumericUpDown control, int original) => (int?)control.Value ?? original;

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
        await ApplyAsync();
    }

    private async void OnDeleteAllClick(object? sender, RoutedEventArgs e)
    {
        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            "サムネイルのキャッシュ、設定ファイル、エラーの記録をすべて削除して、IMV を終了します。よろしいですか？\n\n" +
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
        var config = new IMVConfig();
        WriteTo(config);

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
        var config = new IMVConfig();
        WriteTo(config);
        var current = config.GetResolvedThumbnailCacheInfo().Folder;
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
