using RadianTools.UI.Logging;

namespace RadianTools.UI.IO;

/// <summary>
/// PDF や、複数ページの TIFF（ZIP の中のものを含む）のページを、フォルダ内のファイルのように列挙するクラス
/// </summary>
public sealed class DocumentFileEnumerator(IFileEntry source) : IFileEnumerator
{
    /// <summary>元のファイル</summary>
    public IFileEntry Source => source;

    /// <summary>
    /// ページを列挙する。壊れている場合や、パスワード付きなどで開けない場合は、空になる。
    /// </summary>
    public IEnumerable<IFileEntry> Enumerate()
    {
        PagedDocument document;
        try
        {
            document = PagedDocument.OpenShared(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.Shared.Debug(ex.Message);
            return [];
        }

        return Enumerable.Range(0, document.PageCount).Select(x => new DocumentPageEntry(document, x));
    }

    public IEnumerable<string> EnumerateFolders() => [];

    /// <summary>
    /// ファイルを開かずに、最初のページを取得する。
    /// </summary>
    public IFileEntry GetFirstPage() => DocumentPageEntry.CreateFirstPage(source);
}
