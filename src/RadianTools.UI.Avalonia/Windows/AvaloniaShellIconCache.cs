using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Windows.Interop;

namespace RadianTools.UI.Windows;

/// <summary>
/// Avalonia シェルアイコンキャッシュクラス。
/// </summary>
internal class AvaloniaShellIconCache
{
    private readonly ShellImageList _shellImageList;

    /// <summary>
    /// 指定された画像解像度サイズでキャッシュを初期化します。
    /// </summary>
    /// <param name="shil">アイコンのサイズ指定（SHIL.SMALLなど）。</param>
    public AvaloniaShellIconCache(uint shil)
    {
        _shellImageList = new ShellImageList(shil, BitmapConverter);
    }

    /// <summary>
    /// アイコンを取得する
    /// </summary>
    /// <param name="index">ShellImageListのアイコンのインデックス。</param>
    /// <returns>アイコンオブジェクト。(Bitmap)</returns>
    public object GetIcon(int index) => _shellImageList.GetIcon(index);

    /// <summary>
    /// ネイティブのアイコンポインタから Avalonia の Bitmap を生成します。（画素はコピーされる）
    /// </summary>
    /// <param name="width">アイコンの幅。</param>
    /// <param name="height">アイコンの高さ。</param>
    /// <param name="stride">ビットマップのストライド。</param>
    /// <param name="src">ネイティブ画像データのポインタ。</param>
    /// <returns>変換されたビットマップオブジェクト。</returns>
    private static object BitmapConverter(int width, int height, int stride, IntPtr src)
        => new Bitmap(
            PixelFormat.Bgra8888,
            AlphaFormat.Unpremul,
            src,
            new PixelSize(width, height),
            new Vector(96, 96),
            stride);
}
