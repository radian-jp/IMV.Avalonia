using IMV.Config;
using LibVLCSharp.Shared;
using System.Reflection;

namespace IMV.Media;

/// <summary>
/// 動画の再生とサムネイル作成で共有する LibVLC
/// </summary>
internal static class LibVlcHost
{
    private static readonly Lazy<LibVLC> _libVLC = new(() =>
    {
        Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
        var libVLC = new LibVLC("--no-video-title-show");

        // Windows の音量ミキサーに表示される名前。設定しないと「VLC media player」になる
        var assembly = Assembly.GetEntryAssembly()!;
        var name = assembly.Product();
        libVLC.SetUserAgent(name, $"{name}/{assembly.GetName().Version?.ToString(3)}");
        return libVLC;
    });

    /// <summary>
    /// LibVLC を取得する。初回はプラグインの読み込みに時間がかかるため、UI スレッドを止めないよう別スレッドで準備する。
    /// </summary>
    public static Task<LibVLC> GetAsync(CancellationToken token)
        => _libVLC.IsValueCreated ? Task.FromResult(_libVLC.Value) : Task.Run(() => _libVLC.Value, token);

    /// <summary>
    /// 動画の情報（長さやトラック）を調べる。
    /// </summary>
    public static async Task ParseAsync(LibVLCSharp.Shared.Media media, CancellationToken token)
    {
        await media.Parse(MediaParseOptions.ParseLocal, timeout: 10_000, cancellationToken: token);

        // ここは LibVLC の通知スレッドで実行されることがあり、そのまま media を破棄すると異常終了するため、別のスレッドに移る
        await Task.Yield();
        token.ThrowIfCancellationRequested();
    }
}
