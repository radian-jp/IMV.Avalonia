namespace RadianTools.UI.IO;

/// <summary>
/// スマートフォンなどの機器の中のフォルダを列挙する。先に <see cref="PortableDevices.Open"/> で開いてあれば、待たずに列挙できる
/// </summary>
public sealed class PortableFileEnumerator(string folder) : IFileEnumerator
{
    public IEnumerable<IFileEntry> Enumerate() => PortableDevices.GetListing(folder)?.Files ?? [];

    public IEnumerable<string> EnumerateFolders() => PortableDevices.GetListing(folder)?.Folders ?? [];
}
