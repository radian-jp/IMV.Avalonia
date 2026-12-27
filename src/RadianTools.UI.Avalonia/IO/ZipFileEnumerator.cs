namespace RadianTools.UI.IO;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

public sealed class ZipFileEnumerator : IFileEnumerator
{
    private readonly string _zipPath;
    private readonly string _innerFolder;
    private readonly Encoding _encoding;

    public ZipFileEnumerator(string zipPath, string innerFolder)
    {
        _zipPath = zipPath;
        _innerFolder = Normalize(innerFolder);
        _encoding = ZipEntryNameEncodingSelector.GetEncoding(zipPath);
    }

    public IEnumerable<IFileEntry> Enumerate()
    {
        if (!File.Exists(_zipPath))
            yield break;

        using var fs = File.OpenRead(_zipPath);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false, _encoding);

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            if (!IsTarget(entry.FullName))
                continue;

            yield return new ZipFileEntry(_zipPath, entry.Length, entry.FullName, _encoding);
        }
    }

    public IEnumerable<string> EnumerateFolders()
    {
        if (!File.Exists(_zipPath))
            return [];

        using var fs = File.OpenRead(_zipPath);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false, _encoding);

        // フォルダ自体のエントリがないZIPもあるため、ファイルのパスからも求める
        var prefix = _innerFolder.Length == 0 ? "" : _innerFolder + "/";
        return archive.Entries
            .Select(x => x.FullName.Replace('\\', '/').TrimStart('/'))
            .Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(x => x[prefix.Length..])
            .Where(x => x.IndexOf('/') > 0 || (FileSourceFactory.IsPdf(x) && !x.Contains('/')))
            .Select(x => x.Contains('/') ? x[..x.IndexOf('/')] : x)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(x => Path.Combine(_zipPath, prefix.Replace('/', '\\'), x))
            .ToArray();
    }

    private bool IsTarget(string fullName)
    {
        var normalized = Normalize(fullName);

        if (string.IsNullOrEmpty(_innerFolder))
        {
            return normalized.IndexOf('/') < 0;
        }

        if (!normalized.StartsWith(_innerFolder + "/", StringComparison.OrdinalIgnoreCase))
            return false;

        // innerFolder/ を除いた残り
        var relative = normalized.Substring(_innerFolder.Length + 1);

        // さらに '/' があればサブフォルダ配下
        return relative.IndexOf('/') < 0;
    }

    private static string Normalize(string path)
        => path.Replace('\\', '/').Trim('/');
}
