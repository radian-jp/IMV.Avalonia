using LibVLCSharp.Shared;

namespace IMV.Media;

/// <summary>
/// 動画の再生とサムネイル作成で共有する LibVLC
/// </summary>
internal static class LibVlcHost
{
    private static readonly Lazy<LibVLC> _libVLC = new(() =>
    {
        Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
        return new LibVLC("--no-video-title-show");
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
