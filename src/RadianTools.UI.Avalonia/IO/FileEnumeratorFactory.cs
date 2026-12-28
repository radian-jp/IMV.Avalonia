namespace RadianTools.UI.IO;

using System;

public static class FileEnumeratorFactory
{
    private class EmptyFileEnumerator : IFileEnumerator
    {
        public IEnumerable<IFileEntry> Enumerate()
            => Array.Empty<IFileEntry>();

        public IEnumerable<string> EnumerateFolders()
            => Array.Empty<string>();
    }

    private static EmptyFileEnumerator _emptyEnumerator = new ();

    public static IFileEnumerator Create(string? folder)
    {
        if (folder == null)
            return _emptyEnumerator;

        var spec = FileSourceFactory.Create(folder);

        return spec.Kind switch
        {
            FileSourceKind.Directory => new DirectoryFileEnumerator(spec.RootPath),
            FileSourceKind.Portable => new PortableFileEnumerator(spec.RootPath),
            FileSourceKind.ZipArchive => new ZipFileEnumerator(spec.RootPath, ""),
            FileSourceKind.ZipArchiveDirectory => new ZipFileEnumerator(spec.RootPath, spec.InnerPath ?? ""),
            FileSourceKind.Document when spec.InnerPath == null => new DocumentFileEnumerator(new DirectoryFileEntry(spec.RootPath)),

            // 調べた後に ZIP が変更された場合は、見つからないことがある
            FileSourceKind.Document => ZipDocumentFinder.Find(spec.RootPath, spec.InnerPath) is { } entry
                ? new DocumentFileEnumerator(entry)
                : _emptyEnumerator,
            _ => throw new NotSupportedException()
        };
    }
}