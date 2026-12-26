namespace RadianTools.UI.IO;

public interface IFileEnumerator
{
    /// <summary>直下のファイルを列挙します。</summary>
    IEnumerable<IFileEntry> Enumerate();

    /// <summary>直下のフォルダ（ZIPファイルとPDFファイルを含む）のフルパスを列挙します。</summary>
    IEnumerable<string> EnumerateFolders();
}
