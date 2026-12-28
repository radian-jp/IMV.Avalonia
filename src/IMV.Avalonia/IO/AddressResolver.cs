using RadianTools.UI.IO;

namespace IMV.IO;

/// <summary>
/// アドレス入力の解決結果
/// </summary>
/// <param name="Folder">開くフォルダ（ZIP、PDF、複数ページのTIFFも可）</param>
/// <param name="FileName">選択するファイルの名前。フォルダが入力された場合は null</param>
/// <param name="Document">PDFなどの場合に、先に読み込んだもの。一覧に表示するときに再利用されるよう、参照を保持しておく</param>
public record AddressTarget(string Folder, string? FileName, PagedDocument? Document = null);

/// <summary>
/// 入力されたアドレスから、開くフォルダと選択するファイルを求める
/// </summary>
public static class AddressResolver
{
    /// <summary>
    /// アドレスを解決する。ディスクやネットワークへのアクセスを伴う。
    /// </summary>
    /// <param name="input">入力文字列（前後の引用符と環境変数も可）</param>
    /// <returns>解決結果。見つからない場合は null</returns>
    public static AddressTarget? Resolve(string? input)
    {
        try
        {
            return Normalize(input) is { } path ? ResolvePath(path) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// 完全なパスを解決する。入力文字列と違い、環境変数などの置き換えは行わない。ディスクやネットワークへのアクセスを伴う。
    /// </summary>
    /// <param name="path">完全なパス。スマートフォンなどの中のパス（<see cref="PortableDevices"/>）も可</param>
    /// <returns>解決結果。見つからない場合は null</returns>
    public static AddressTarget? ResolvePath(string path)
    {
        if (PortableDevices.IsPortablePath(path))
            return PortableDevices.Open(path) is var (folder, fileName) ? new AddressTarget(folder, fileName) : null;

        try
        {
            if (Directory.Exists(path))
                return new AddressTarget(GetActualPath(path), null);

            if (File.Exists(path))
            {
                path = GetActualPath(path);

                // ZIP、PDF、複数ページのTIFFは、フォルダとして開く
                if (FileSourceFactory.IsPdf(path) || (TiffFile.IsTiff(path) && TiffFile.HasMultiplePages(new DirectoryFileEntry(path))))
                    return new AddressTarget(path, null, TryOpenDocument(path));

                return IsZip(path)
                    ? new AddressTarget(path, null)
                    : new AddressTarget(Path.GetDirectoryName(path)!, Path.GetFileName(path));
            }

            return ResolveDocumentPage(path) ?? ResolveDocumentInsideZip(path) ?? ResolveInsideZip(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidDataException)
        {
            return null;
        }
    }

    private static string? Normalize(string? input)
    {
        var path = Environment.ExpandEnvironmentVariables(input ?? "").Trim().Trim('"').Trim();

        // 「PC\スマートフォンの名前\…」の形
        if (PortableDevices.IsPortablePath(path))
            return Path.TrimEndingDirectorySeparator(path);

        // 「C:」はカレントフォルダではなくドライブのルートとして扱う
        if (path.Length == 2 && path[1] == ':')
            path += Path.DirectorySeparatorChar;

        return Path.IsPathFullyQualified(path)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
            : null;
    }

    /// <summary>
    /// 大文字と小文字を、実際のフォルダ名とファイル名に揃える
    /// </summary>
    private static string GetActualPath(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
            return path;

        var current = root.Length > 1 && root[1] == ':' ? root.ToUpperInvariant() : root;
        foreach (var name in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            current = FindActualName(current, name) ?? Path.Combine(current, name);
        return current;

        static string? FindActualName(string folder, string name)
        {
            try
            {
                return Directory.EnumerateFileSystemEntries(folder, name)
                    .FirstOrDefault(x => Path.GetFileName(x).Equals(name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    private static bool IsZip(string path)
        => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <returns>開けない場合は null。一覧は空で表示される</returns>
    private static PagedDocument? TryOpenDocument(string path)
    {
        try
        {
            return GetDocumentSource(path) is { } source ? PagedDocument.OpenShared(source) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static AddressTarget? ResolveDocumentPage(string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent || GetDocumentSource(parent) is not { } source)
            return null;

        if (source is ZipFileEntry)
            parent = PagedDocument.GetFolderPath(source);
        else if (File.Exists(parent))
            parent = GetActualPath(parent);
        else
            return null;

        var document = TryOpenDocument(parent);
        var name = Path.GetFileName(path);
        var exists = FileEnumeratorFactory.Create(parent).Enumerate()
            .Any(x => x.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));

        return exists ? new AddressTarget(parent, name, document) : null;
    }

    /// <returns>PDF と TIFF 以外の場合は null</returns>
    private static IFileEntry? GetDocumentSource(string path)
        => FileSourceFactory.IsDocument(path)
            ? (FileEnumeratorFactory.Create(path) as DocumentFileEnumerator)?.Source
            : null;

    /// <summary>
    /// ZIP の中の、PDF と TIFF を解決する。
    /// </summary>
    private static AddressTarget? ResolveDocumentInsideZip(string path)
    {
        if (GetDocumentSource(path) is not ZipFileEntry source)
            return null;

        path = PagedDocument.GetFolderPath(source);

        // 1ページの TIFF は、画像として選択する
        if (!FileSourceFactory.IsPdf(path) && !TiffFile.HasMultiplePages(source))
            return new AddressTarget(Path.GetDirectoryName(path)!, source.DisplayName);

        return new AddressTarget(path, null, TryOpenDocument(path));
    }

    private static AddressTarget? ResolveInsideZip(string path)
    {
        var spec = FileSourceFactory.Create(path);
        if (spec.Kind != FileSourceKind.ZipArchiveDirectory || !File.Exists(spec.RootPath))
            return null;

        var enumerator = FileEnumeratorFactory.Create(path);
        if (enumerator.Enumerate().Any() || enumerator.EnumerateFolders().Any())
            return new AddressTarget(path, null);

        var parent = Path.GetDirectoryName(path)!;
        var name = Path.GetFileName(path);
        var exists = FileEnumeratorFactory.Create(parent).Enumerate()
            .Any(x => x.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));

        return exists ? new AddressTarget(parent, name) : null;
    }
}
