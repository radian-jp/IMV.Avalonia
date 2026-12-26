namespace RadianTools.UI.IO;

public interface IFileEnumerator
{
    IEnumerable<IFileEntry> Enumerate();
}
