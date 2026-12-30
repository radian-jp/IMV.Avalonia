using Avalonia;
using IMV.Config;
using IMV.State;
using RadianTools.UI.Logging;
using RadianTools.UI.Windows.Interop;

namespace IMV;

internal static class Program
{
    /// <summary>起動時に渡された、開くファイルかフォルダ。ない場合は null</summary>
    public static string? StartupPath { get; private set; }

    /// <summary>後から起動した IMV に渡されたファイルの受け付け。使えない場合は null</summary>
    public static OpenRequestChannel? OpenRequests { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        InitializeLog();

        // 起動中の IMV に渡す場合は、そのウィンドウを前に出せるようにする
        StartupPath = GetPath(args);
        if (StartupPath != null)
            User32.AllowSetForegroundWindow(Constants.ASFW_ANY);
        if (OpenRequestChannel.SendOrListen(StartupPath, out var channel))
            return;

        OpenRequests = channel;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static string? GetPath(string[] args)
    {
        if (args is not [{ Length: > 0 } path, ..])
            return null;

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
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
