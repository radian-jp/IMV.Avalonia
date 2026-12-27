using Avalonia;
using IMV.Config;
using RadianTools.UI.Logging;

namespace IMV;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        InitializeLog();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// エラーをファイルに記録する。アプリが終了してしまうエラーも、終了する前に記録する。
    /// </summary>
    private static void InitializeLog()
    {
        Logger.Shared.FilePath = IMVConfig.LogFilePath;

        var version = typeof(Program).Assembly.GetName().Version?.ToString(3);
        AppDomain.CurrentDomain.UnhandledException += (_, e)
            => Logger.Shared.Error($"予期しないエラーのため終了します。（IMV {version}、{Environment.OSVersion}）\n{e.ExceptionObject}");

        // 結果を待っていない処理のエラー。アプリは終了しない
        TaskScheduler.UnobservedTaskException += (_, e) => Logger.Shared.Error(e.Exception.ToString());
    }

    // XAML プレビューアーからも参照される
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
