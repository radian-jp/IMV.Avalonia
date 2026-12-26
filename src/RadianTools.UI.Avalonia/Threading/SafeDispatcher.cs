using Avalonia.Threading;

namespace RadianTools.UI.Threading;

/// <summary>
/// UIスレッド安全実行ラッパー（shutdown時の例外を吸収する）
/// </summary>
public static class SafeDispatcher
{
    /// <summary>
    /// UIスレッドで安全に実行（戻り値なし）
    /// </summary>
    public static async Task InvokeAsync(Action action)
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(action);
        }
        catch (TaskCanceledException)
        {
            // shutdown時の典型例なので無視
        }
    }
}
