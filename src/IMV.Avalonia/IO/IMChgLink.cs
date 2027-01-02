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

    /// <summary>プロセスの名前と、exe に書かれた製品名</summary>
    private const string Name = "IMChg";

    /// <summary>起動中のウィンドウにまとめる最初のバージョン。これより古いと、送るたびに新しいウィンドウが開く</summary>
    public static readonly Version SingleWindowVersion = new(0, 5, 0);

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
    /// exe のバージョンを調べる。
    /// </summary>
    /// <param name="productName">exe に書かれた製品名。テストで変える</param>
    /// <returns>ファイルがない場合と、名前が同じだけの別のソフトの場合は null</returns>
    public static Version? GetVersion(string path, string productName = Name)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductName == productName ? new(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 起動する exe を決める。記憶したものが古い場合は、起動中の新しいものに替える。
    /// </summary>
    /// <param name="saved">記憶している exe のパス。記憶していない場合は空</param>
    /// <param name="findRunning">起動中の IMChg の場所を調べる処理</param>
    /// <param name="getVersion">exe のバージョンを調べる処理</param>
    /// <returns>見つからない場合は null</returns>
    public static string? Resolve(string saved, Func<string?> findRunning, Func<string, Version?> getVersion)
    {
        var version = getVersion(saved);
        if (version >= SingleWindowVersion)
            return saved;

        var running = findRunning();
        return version == null || (running != null && getVersion(running) >= SingleWindowVersion) ? running : saved;
    }

    /// <summary>
    /// 起動中の IMChg の場所を調べる。複数ある場合は、最も新しいバージョンのものにする。
    /// </summary>
    /// <param name="processName">調べるプロセスの名前。テストで変える</param>
    /// <param name="productName">exe に書かれた製品名。テストで変える</param>
    /// <returns>exe のパス。起動していない場合と、場所が分からない場合は null</returns>
    public static string? FindRunning(string processName = Name, string productName = Name)
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } path)
                        paths.Add(path);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // 終了する途中の場合や、管理者として起動している場合
                }
            }
        }
        return paths.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(x => (Path: x, Version: GetVersion(x, productName)))
            .Where(x => x.Version != null)
            .OrderByDescending(x => x.Version)
            .FirstOrDefault().Path;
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
