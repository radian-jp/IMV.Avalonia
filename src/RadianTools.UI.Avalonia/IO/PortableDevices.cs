using RadianTools.UI.Windows.Interop;
using RadianTools.UI.Windows;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.IO;

/// <summary>
/// スマートフォンなど、ドライブとして見えない機器（MTP）の中のファイルを、パスで扱うためのクラス。
/// </summary>
/// <remarks>
/// パスは、エクスプローラーの表示と同じ「PC\機器の名前\内部共有ストレージ\DCIM」の形。
/// 機器は同時に読み込むと遅くなりやすいため、やり取りはすべて1つのスレッドで順番に行う。
/// </remarks>
public static class PortableDevices
{
    private const string Root = "PC";
    private const string Prefix = Root + @"\";

    private static readonly Lazy<STAThreadPool> _thread = new(() => new STAThreadPool(threadCount: 1));

    /// <summary>見つけたフォルダ。パスから探すときに、上の階層から一覧を取得し直さないようにする</summary>
    private static readonly ConcurrentDictionary<string, (string Path, PortableItem Item)> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>最後に開いたフォルダの中身。一覧に表示するときに使う</summary>
    private static Listing? _listing;
    private static CancellationTokenSource? _openCts;

    /// <summary>ファイルを探している途中の処理。フォルダを開くときに中止し、待たせないようにする</summary>
    private static CancellationTokenSource? _findCts;

    /// <summary>中身を読む処理。テストで置き換える</summary>
    internal static IPortableShell Shell { get; set; } = new PortableShell();

    internal sealed record Listing(string Path, IReadOnlyList<string> Folders, IReadOnlyList<PortableFileEntry> Files);

    /// <summary>機器の中のパスかどうかを、形だけで判定する。機器が接続されているかどうかは調べない</summary>
    public static bool IsPortablePath([NotNullWhen(true)] string? path)
        => path != null &&
            (path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || path.Equals(Root, StringComparison.OrdinalIgnoreCase));

    /// <returns>パスに含まれる、機器の最上位のパス。機器の中のパスでない場合は null</returns>
    public static string? GetDevicePath(string? path)
    {
        if (!IsPortablePath(path) || path.Length <= Prefix.Length)
            return null;

        var end = path.IndexOf('\\', Prefix.Length);
        return end < 0 ? path : path[..end];
    }

    /// <returns>一つ上のフォルダ。機器の最上位の場合は null</returns>
    public static string? GetParent(string path)
        => string.Equals(GetDevicePath(path), path, StringComparison.OrdinalIgnoreCase) ? null : Path.GetDirectoryName(path);

    /// <summary>
    /// パスを開き、一覧に表示するための中身を読み込む。前に始めた読み込みが終わっていない場合は、中止する。
    /// </summary>
    /// <returns>
    /// 実際の名前に揃えたフォルダのパスと、ファイルが指定された場合はその名前。
    /// 見つからない場合と、別の読み込みが始まって中止された場合は null
    /// </returns>
    public static (string Folder, string? FileName)? Open(string path)
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _openCts, cts)?.Cancel();
        Interlocked.Exchange(ref _findCts, null)?.Cancel();
        try
        {
            return Run(token => OpenCore(path, token), cts.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private static (string, string?)? OpenCore(string path, CancellationToken token)
    {
        if (LoadFolder(path, token) is { } listing)
        {
            _listing = listing;
            return (listing.Path, null);
        }

        // ファイルの場合は、親のフォルダを開く
        if (GetParent(path) is not { } parent || LoadFolder(parent, token) is not { } files)
            return null;

        var name = Path.GetFileName(path);
        if (files.Files.FirstOrDefault(x => x.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } file)
            return null;

        _listing = files;
        return (files.Path, file.DisplayName);
    }

    /// <summary>フォルダの中身を取得する。開いてあるフォルダの場合は、そのときに読み込んだものを返す</summary>
    /// <returns>見つからない場合と、読み込めない場合は null</returns>
    internal static Listing? GetListing(string path)
    {
        if (_listing is { } listing && listing.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            return listing;

        try
        {
            return Run(token => LoadFolder(path, token), default);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// フォルダの直下から、最初に見つかったファイルを取得する。探している間に <see cref="Open"/> が呼ばれた場合は、中止する。
    /// </summary>
    /// <param name="isMatch">名前から、対象のファイルかどうかを判定する処理</param>
    /// <param name="maxCount">調べる項目の数の上限</param>
    /// <returns>見つからない場合と、読み込めない場合は null</returns>
    /// <exception cref="OperationCanceledException">中止された場合</exception>
    internal static PortableFileEntry? FindFile(string path, Func<string, bool> isMatch, int maxCount, CancellationToken token)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        Interlocked.Exchange(ref _findCts, cts);
        try
        {
            return Run(ct =>
            {
                if (GetDevicePath(path) is not { } devicePath || FindFolder(path, devicePath, ct) is not { } folder)
                    return null;

                return Shell.FindFile(folder.Item, isMatch, maxCount, ct) is { } file
                    ? new PortableFileEntry($@"{folder.Path}\{ToFileName(file.Name)}", file)
                    : null;
            }, cts.Token);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>接続中の機器を取得する</summary>
    internal static IReadOnlyList<(string Path, PortableItem Item)> GetDevices()
    {
        try
        {
            return Run(GetDevicesCore, default);
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>直下のフォルダを取得する</summary>
    /// <exception cref="IOException">取り外された場合など</exception>
    internal static Task<IReadOnlyList<(string Path, PortableItem Item)>> GetFoldersAsync(
        string path, PortableItem folder, CancellationToken token)
        => _thread.Value.RunAsync(ct => GetChildren(path, folder, true, ct), token);

    internal static Task<byte[]> ReadAsync(PortableItem file, CancellationToken token)
        => _thread.Value.RunAsync(ct => Shell.Read(file, ct), token);

    private static T Run<T>(Func<CancellationToken, T> func, CancellationToken token)
        => _thread.Value.RunAsync(func, token).GetAwaiter().GetResult();

    private static IReadOnlyList<(string Path, PortableItem Item)> GetDevicesCore(CancellationToken token)
        => Remember(Shell.GetDevices(token).Select(x => (Prefix + ToFileName(x.Name), x)));

    private static IReadOnlyList<(string Path, PortableItem Item)> GetChildren(
        string path, PortableItem folder, bool foldersOnly, CancellationToken token)
        => Remember(Shell.GetChildren(folder, foldersOnly, token).Select(x => ($@"{path}\{ToFileName(x.Name)}", x)));

    /// <summary>フォルダのパスを覚える。同じ名前のものがある場合は、先のものだけを残す</summary>
    private static (string Path, PortableItem Item)[] Remember(IEnumerable<(string Path, PortableItem Item)> items)
    {
        var result = items.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var (path, item) in result.Where(x => x.Item.IsFolder))
            _folders[path] = (path, item);
        return result;
    }

    /// <summary>名前に区切り文字が含まれる場合は、パスを分けられるように置き換える</summary>
    private static string ToFileName(string name) => name.Replace('\\', '_').Replace('/', '_');

    /// <summary>
    /// フォルダを探し、中身を読み込む。覚えている階層から読めない場合は、機器をつなぎ直した後などのため、機器からたどり直す
    /// </summary>
    /// <returns>見つからない場合は null</returns>
    /// <exception cref="IOException">取り外された場合など</exception>
    private static Listing? LoadFolder(string path, CancellationToken token)
    {
        if (GetDevicePath(path) is not { } devicePath)
            return null;

        path = path.TrimEnd('\\');
        try
        {
            return Load();
        }
        catch (IOException)
        {
            foreach (var key in _folders.Keys.Where(x => IsSameOrUnder(x, devicePath)))
                _folders.TryRemove(key, out _);
            return Load();
        }

        Listing? Load()
        {
            if (FindFolder(path, devicePath, token) is not { } folder)
                return null;

            var children = GetChildren(folder.Path, folder.Item, false, token);
            return new Listing(
                folder.Path,
                children.Where(x => x.Item.IsFolder).Select(x => x.Path).ToArray(),
                children.Where(x => !x.Item.IsFolder).Select(x => new PortableFileEntry(x.Path, x.Item)).ToArray());
        }
    }

    /// <summary>フォルダを、覚えている階層か、機器の最上位からたどって探す</summary>
    private static (string Path, PortableItem Item)? FindFolder(string path, string devicePath, CancellationToken token)
    {
        if (_folders.TryGetValue(path, out var known))
            return known;

        var isDevice = path.Length <= devicePath.Length;
        IReadOnlyList<(string Path, PortableItem Item)> siblings;
        if (isDevice)
            siblings = GetDevicesCore(token);
        else if (FindFolder(Path.GetDirectoryName(path)!, devicePath, token) is { } parent)
            siblings = GetChildren(parent.Path, parent.Item, true, token);
        else
            return null;

        var name = Path.GetFileName(path);
        return siblings
            .Where(x => Path.GetFileName(x.Path).Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(x => ((string, PortableItem)?)x)
            .FirstOrDefault();
    }

    private static bool IsSameOrUnder(string path, string folder)
        => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || path[folder.Length] == '\\');
}
