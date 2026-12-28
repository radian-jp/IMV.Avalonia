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

        // 機器の中の ZIP などは開けないため、名前では区別しない
        if (PortableDevices.IsPortablePath(folder))
            return new FileSourceSpec(FileSourceKind.Portable, folder, null);

        var normalized = folder.Replace('\\', '/');

        var zipIndex = normalized.IndexOf(".zip/", StringComparison.OrdinalIgnoreCase);
        if (zipIndex >= 0)
        {
            var zipPath = normalized[..(zipIndex + 4)].Replace('/', '\\');
            var inner = normalized[(zipIndex + 5)..].Trim('/');
            if (ZipDocumentFinder.Find(zipPath, inner) != null)
                return new FileSourceSpec(FileSourceKind.Document, zipPath, inner);

            return new FileSourceSpec(FileSourceKind.ZipArchiveDirectory, zipPath, inner);
        }

        if (normalized.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return new FileSourceSpec(FileSourceKind.ZipArchive, folder, null);

        if (HasDocumentExtension(folder) && !Directory.Exists(folder))
            return new FileSourceSpec(FileSourceKind.Document, folder, null);

        return new FileSourceSpec(FileSourceKind.Directory, folder, null);
    }

    /// <summary>
    /// ページを並べて表示できるファイル（PDF と TIFF。ZIP の中のものを含む）のパスかどうかを、拡張子から判定します。
    /// 「.pdf」などで終わる名前のフォルダは除きます。TIFF が複数ページかどうかは <see cref="TiffFile"/> で調べます。
    /// </summary>
    public static bool IsDocument(string path)
        => HasDocumentExtension(path) && Create(path).Kind == FileSourceKind.Document;

    internal static bool HasDocumentExtension(string path) => IsPdf(path) || TiffFile.IsTiff(path);

    /// <summary>ファイル名から、PDF かどうかを判定します。</summary>
    public static bool IsPdf(string fileName)
        => fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
}