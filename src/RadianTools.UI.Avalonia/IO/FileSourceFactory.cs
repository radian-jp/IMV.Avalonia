namespace RadianTools.UI.IO;

using System;

public sealed record FileSourceSpec(
    FileSourceKind Kind,
    string RootPath,
    string? InnerPath);

public static class FileSourceFactory
{
    public static FileSourceSpec Create(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new ArgumentException("Folder is empty.", nameof(folder));

        var normalized = folder.Replace('\\', '/');

        var zipIndex = normalized.IndexOf(".zip/", StringComparison.OrdinalIgnoreCase);
        if (zipIndex >= 0)
        {
            var zipPath = normalized[..(zipIndex + 4)].Replace('/', '\\');
            var inner = normalized[(zipIndex + 5)..].Trim('/');
            return new FileSourceSpec(FileSourceKind.ZipArchiveDirectory, zipPath, inner);
        }

        if (normalized.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return new FileSourceSpec(FileSourceKind.ZipArchive, folder, null);

        if (IsPdf(folder))
            return new FileSourceSpec(FileSourceKind.PdfDocument, folder, null);

        return new FileSourceSpec(FileSourceKind.Directory, folder, null);
    }

    /// <summary>
    /// PDFファイルのパスかどうかを判定します。「.pdf」で終わる名前のフォルダは除きます。
    /// </summary>
    public static bool IsPdf(string path)
        => path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(path);
}