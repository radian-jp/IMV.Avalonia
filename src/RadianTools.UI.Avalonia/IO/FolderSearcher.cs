using RadianTools.UI.Logging;
using System.Diagnostics.CodeAnalysis;

namespace RadianTools.UI.IO;

/// <summary>
/// サブフォルダまで含めて、名前でファイルとフォルダを探す。途中でやめた場合も、それまでに見つけたものを使える
/// </summary>
/// <remarks>ZIP と PDF は、名前だけを調べて、中は探さない。ZIP の中から探し始めた場合は、その ZIP の中のフォルダを探す</remarks>
/// <param name="canShow">結果に含めるファイルかどうか</param>
public sealed class FolderSearcher(Func<IFileEntry, bool> canShow)
{
    /// <summary>見つける数の上限</summary>
    public const int MaxResults = 10000;

    private int _searchedFolders;
    private int _foundCount;

    /// <summary>調べ終えたフォルダの数。検索中も、別のスレッドから参照できる</summary>
    public int SearchedFolders => Volatile.Read(ref _searchedFolders);

    /// <summary>見つけた数。検索中も、別のスレッドから参照できる</summary>
    public int FoundCount => Volatile.Read(ref _foundCount);

    /// <summary>見つけたフォルダ（ZIP と PDF を含む）。検索が終わってから参照すること</summary>
    public List<string> Folders { get; } = [];

    /// <summary>見つけたファイル。検索が終わってから参照すること</summary>
    public List<IFileEntry> Files { get; } = [];

    /// <summary>探せるフォルダかどうか。スマートフォンの中は、時間がかかりすぎるため対象にしない</summary>
    public static bool CanSearch([NotNullWhen(true)] string? folder)
        => !string.IsNullOrEmpty(folder) && !folder.StartsWith("::") && !PortableDevices.IsPortablePath(folder)
            && !FileSourceFactory.IsDocument(folder);

    /// <returns>最後まで探した場合は true。中止した場合と、上限に達した場合は false</returns>
    public Task<bool> SearchAsync(string root, NameFilter filter, CancellationToken token)
        => Task.Run(() => Search(root, filter, token), CancellationToken.None);

    private bool Search(string root, NameFilter filter, CancellationToken token)
    {
        // 近い階層のものから見つける
        var folders = new Queue<string>([root]);
        while (folders.TryDequeue(out var folder))
        {
            try
            {
                var enumerator = FileEnumeratorFactory.Create(folder);
                foreach (var file in enumerator.Enumerate())
                {
                    if (token.IsCancellationRequested || _foundCount >= MaxResults)
                        return false;

                    if (filter.IsMatch(file.DisplayName) && canShow(file))
                    {
                        Files.Add(file);
                        Interlocked.Increment(ref _foundCount);
                    }
                }

                foreach (var child in enumerator.EnumerateFolders())
                {
                    if (token.IsCancellationRequested || _foundCount >= MaxResults)
                        return false;

                    if (filter.IsMatch(Path.GetFileName(child)))
                    {
                        Folders.Add(child);
                        Interlocked.Increment(ref _foundCount);
                    }
                    if (CanDescend(child))
                        folders.Enqueue(child);
                }
            }
            catch (Exception ex)
            {
                // アクセスできないフォルダや、壊れた ZIP は飛ばす
                Logger.Shared.Debug($"{folder}: {ex.Message}");
            }
            Interlocked.Increment(ref _searchedFolders);
        }
        return true;
    }

    private static bool CanDescend(string folder) => FileSourceFactory.Create(folder).Kind switch
    {
        FileSourceKind.ZipArchiveDirectory => true,

        // リンクをたどると、同じ場所を繰り返し探すことがある。OneDrive のフォルダはリンクではないため、たどる
        FileSourceKind.Directory => (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0
            || new DirectoryInfo(folder).LinkTarget == null,
        _ => false
    };
}
