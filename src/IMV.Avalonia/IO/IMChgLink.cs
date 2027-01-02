using IMV.Media;
using RadianTools.UI.IO;
using RadianTools.UI.ViewModels;
using System.ComponentModel;
using System.Diagnostics;

namespace IMV.IO;

/// <summary>
/// 画像の変換ツール IMChg との連携
/// </summary>
/// <remarks>
/// パスを渡して起動するだけにし、起動中の IMChg に渡す処理は IMChg に任せる。
/// </remarks>
internal static class IMChgLink
{
    public const string DownloadUrl = "https://github.com/radian-jp/IMChg/releases";

    private const string ProcessName = "IMChg";

    /// <summary>
    /// 一覧の項目や表示中の画像から、IMChg に渡すファイルかフォルダを求める。PDF などのページでは、元のファイルにする。
    /// </summary>
    /// <returns>ZIP やスマートフォンの中のものと動画は、IMChg で扱えないため null</returns>
    public static string? GetSendPath(ThumbnailItemViewModel? item)
    {
        if (item?.FolderPath is { } folder)
            return GetSendPath(folder);

        var source = item?.FileEntry is IRenderableFileEntry page ? page.Source : item?.FileEntry;
        return source is DirectoryFileEntry file && !VideoImageFactory.IsVideo(file.LogicalPath) ? file.LogicalPath : null;
    }

    /// <param name="folder">フォルダか、フォルダとして扱っている ZIP や PDF のパス</param>
    /// <returns>ZIP やスマートフォンの中のフォルダと、実際の場所がないフォルダは null</returns>
    public static string? GetSendPath(string folder)
        => Path.IsPathFullyQualified(folder)
            && !PortableDevices.IsPortablePath(folder)
            && !folder.Replace('/', '\\').Contains(@".zip\", StringComparison.OrdinalIgnoreCase)
                ? folder
                : null;

    /// <summary>
    /// 起動中の IMChg の場所を調べる。
    /// </summary>
    /// <param name="processName">調べるプロセスの名前。テストで変える</param>
    /// <returns>exe のパス。起動していない場合と、場所が分からない場合は null</returns>
    public static string? FindRunning(string processName = ProcessName)
    {
        string? path = null;
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try
                {
                    path ??= process.MainModule?.FileName;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // 終了する途中の場合や、管理者として起動している場合
                }
            }
        }
        return path;
    }

    /// <summary>
    /// IMChg を起動して、ファイルかフォルダを渡す。
    /// </summary>
    /// <exception cref="Win32Exception">起動できなかった場合</exception>
    public static void Send(string exePath, string path) => Process.Start(CreateStartInfo(exePath, path))?.Dispose();

    internal static ProcessStartInfo CreateStartInfo(string exePath, string path) => new(exePath, [path])
    {
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(exePath)
    };
}
