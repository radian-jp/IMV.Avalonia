namespace RadianTools.UI.IO;

using System.Collections.Generic;
using System.IO;

public sealed class DirectoryFileEnumerator : IFileEnumerator
{
    private readonly string _folder;

    public DirectoryFileEnumerator(string folder)
    {
        _folder = folder;
    }

    public IEnumerable<IFileEntry> Enumerate()
    {
        if (!Directory.Exists(_folder))
            yield break;

        foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
            yield return new DirectoryFileEntry(file);
    }

    public IEnumerable<string> EnumerateFolders()
    {
        if (!Directory.Exists(_folder))
            return [];

        // 既定のオプションで、隠しフォルダ・システムフォルダと、アクセスできないものは除かれる
        var options = new EnumerationOptions();
        return Directory.EnumerateDirectories(_folder, "*", options)
            .Concat(Directory.EnumerateFiles(_folder, "*.zip", options))
            .Concat(Directory.EnumerateFiles(_folder, "*.pdf", options));
    }
}