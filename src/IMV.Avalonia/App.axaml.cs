using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using IMV.Config;
using IMV.IO;
using IMV.Views;
using RadianTools.UI.Logging;

namespace IMV;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(Program.StartupPath);
            desktop.MainWindow = window;

            if (Program.OpenRequests is { } requests)
            {
                window.Opened += (_, _) => requests.Start(path => Dispatcher.UIThread.Post(() => _ = window.OpenExternalAsync(path)));
                window.Closing += (_, _) => requests.Dispose();
            }
            _ = Task.Run(RepairAssociations);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// IMV.exe が移された場合に、関連付けの登録を直す。登録していない場合は何もしない。
    /// </summary>
    private static void RepairAssociations()
    {
        try
        {
            FileAssociations.Shared.Repair();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Shared.Error($"関連付けの登録を直せませんでした。\n{ex}");
        }
    }

    /// <summary>
    /// 全体のフォントを設定する。テーマの値を置き換えるため、表示中の画面にもすぐに反映される。
    /// </summary>
    public static void ApplyFont(IMVConfig config)
    {
        if (Current is not { } app)
            return;

        if (string.IsNullOrWhiteSpace(config.FontFamily))
            app.Resources.Remove("ContentControlThemeFontFamily");
        else
            app.Resources["ContentControlThemeFontFamily"] = new FontFamily(config.FontFamily);

        var size = Math.Clamp(config.FontSize, IMVConfig.MinFontSize, IMVConfig.MaxFontSize);
        app.Resources["ControlContentThemeFontSize"] = (double)size;

        // 説明やツールチップなどの小さい文字
        app.Resources["ToolTipContentThemeFontSize"] = size * 12.0 / 14.0;
    }
}
