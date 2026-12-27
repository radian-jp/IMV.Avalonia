using System.IO.Compression;

namespace RadianTools.UI.IO;

/// <summary>
/// ZIP の中の PDF と TIFF を、パスから探すクラス
/// </summary>
/// <remarks>
/// 「.pdf」などで終わる名前のフォルダと区別するには、ZIP を読み取る必要がある。
/// 一覧を作るときなどに同じ ZIP を何度も読み取らないよう、最後に調べた ZIP の結果を保持する。
/// </remarks>
internal static class ZipDocumentFinder
{
    private sealed record Index(string ZipPath, long Length, DateTime LastWriteTimeUtc, Dictionary<string, ZipFileEntry> Entries);

    private static readonly Lock _lock = new();
    private static Index? _last;

    /// <param name="zipPath">ZIP のパス</param>
    /// <param name="innerPath">ZIP の中のパス</param>
    /// <returns>見つからない場合や、ZIP を読み取れない場合は null</returns>
    public static ZipFileEntry? Find(string zipPath, string innerPath)
    {
        if (!FileSourceFactory.HasDocumentExtension(innerPath))
            return null;

        try
        {
            return GetIndex(zipPath)?.Entries.GetValueOrDefault(Normalize(innerPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static Index? GetIndex(string zipPath)
    {
        var info = new FileInfo(zipPath);
        if (!info.Exists)
            return null;

        lock (_lock)
        {
            if (_last is { } last
                && last.ZipPath.Equals(zipPath, StringComparison.OrdinalIgnoreCase)
                && last.Length == info.Length && last.LastWriteTimeUtc == info.LastWriteTimeUtc)
                return last;

            var encoding = ZipEntryNameEncodingSelector.GetEncoding(zipPath);
            using var archive = new ZipArchive(File.OpenRead(zipPath), ZipArchiveMode.Read, leaveOpen: false, encoding);

            var entries = new Dictionary<string, ZipFileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries.Where(x => FileSourceFactory.HasDocumentExtension(x.FullName)))
                entries.TryAdd(Normalize(entry.FullName), new ZipFileEntry(zipPath, entry.Length, entry.FullName, encoding));

            return _last = new Index(zipPath, info.Length, info.LastWriteTimeUtc, entries);
        }
    }

    private static string Normalize(string path) => path.Replace('\\', '/').Trim('/');
}
