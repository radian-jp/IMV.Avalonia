using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using IMV.Config;
using IMV.IO;
using RadianTools.UI.Controls;
using RadianTools.UI.Logging;
using System.ComponentModel;

namespace IMV.Views;

/// <summary>
/// IMChg の場所が分からないときに、起動されるのを待つ画面。古いバージョンを使うときのお知らせも兼ねる。
/// <see cref="Window.ShowDialog{TResult}"/> で、起動する exe のパス（やめた場合は null）を返す。
/// </summary>
public partial class WindowIMChg : Window
{
    private readonly Func<string?> _find;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private bool _finding;

    /// <summary>デザイナー用</summary>
    public WindowIMChg() : this("", () => null)
    {
    }

    /// <param name="missingPath">記憶していたが、なくなっていた exe のパス。記憶していなかった場合は空</param>
    /// <param name="find">起動中の IMChg の場所を調べる処理。画面とは別のスレッドで呼び出す</param>
    internal WindowIMChg(string missingPath, Func<string?> find)
    {
        InitializeComponent();
        _find = find;
        missingText.Text = missingPath.Length > 0
            ? $"前に使った場所に、IMChg.exe がありません。\n{missingPath}"
            : "";
        missingText.IsVisible = missingPath.Length > 0;
        Width *= Math.Max(1.0, DialogLayout.GetFontScale(this));

        _timer.Tick += async (_, _) => await FindAsync();
        Opened += (_, _) => _timer.IsEnabled = waitPanel.IsVisible;
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>
    /// 古いバージョンでは、送るたびにウィンドウが開くことを知らせる画面にする。
    /// </summary>
    internal WindowIMChg(string exe, Version version) : this("", () => null)
    {
        waitPanel.IsVisible = false;
        oldPanel.IsVisible = sendButton.IsVisible = true;
        oldText.Text = $"使用中の IMChg {version} では、送るたびに新しいウィンドウが開きます。{IMChgLink.SingleWindowVersion} 以降では、1つのウィンドウにまとまります。";
        sendButton.Click += (_, _) => Close(exe);
    }

    /// <summary>
    /// ファイルかフォルダを IMChg に送る。場所を記憶していない場合や、exe がなくなっている場合は、起動中のものを調べ、なければ起動を待つ。
    /// </summary>
    public static async Task SendAsync(Window owner, string path)
    {
        try
        {
            var saved = IMVConfig.Shared.Load().IMChgPath;
            var exe = await Task.Run(() => IMChgLink.Resolve(saved, () => IMChgLink.FindRunning(), x => IMChgLink.GetVersion(x)))
                ?? await new WindowIMChg(saved, () => IMChgLink.FindRunning()).ShowDialog<string?>(owner);
            if (exe == null)
                return;

            // 知らせるのは、記憶するときの1回だけ。やめた場合は、新しいものを使えるよう、記憶しない
            if (exe != saved)
            {
                if (await Task.Run(() => IMChgLink.GetVersion(exe)) is { } version && version < IMChgLink.SingleWindowVersion
                    && await new WindowIMChg(exe, version).ShowDialog<string?>(owner) == null)
                    return;
                SavePath(exe);
            }
            await Task.Run(() => IMChgLink.Send(exe, path));
        }
        catch (Exception ex)
        {
            Logger.Shared.Error(ex.ToString());

            // 起動時の確認画面で、利用者がやめた場合
            if (ex is Win32Exception { NativeErrorCode: 1223 } || !owner.IsVisible)
                return;
            await MessageBoxWindow.ShowError(owner, $"IMChg に送れませんでした。\n\n{ex.Message}", "IMChgに送る");
        }
    }

    /// <summary>場所を記憶する。保存できなくても、送ることはできる</summary>
    private static void SavePath(string exe)
    {
        try
        {
            var config = IMVConfig.Shared.Load();
            config.IMChgPath = exe;
            IMVConfig.Shared.Save(config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Shared.Error(ex.ToString());
        }
    }

    private async Task FindAsync()
    {
        if (_finding)
            return;

        _finding = true;
        try
        {
            if (await Task.Run(_find) is { } exe && IsVisible)
                Close(exe);
        }
        finally
        {
            _finding = false;
        }
    }

    private async void OnDownloadClick(object? sender, RoutedEventArgs e)
    {
        if (!await Launcher.LaunchUriAsync(new Uri(IMChgLink.DownloadUrl)))
            await MessageBoxWindow.ShowError(this, $"開けませんでした。\n\n{IMChgLink.DownloadUrl}", "IMChgに送る");
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
