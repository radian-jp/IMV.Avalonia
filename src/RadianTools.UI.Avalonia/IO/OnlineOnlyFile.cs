namespace RadianTools.UI.IO;

/// <summary>
/// 中身がオンラインにだけあり、開くとダウンロードが始まるファイル（OneDrive など）を調べる
/// </summary>
internal static class OnlineOnlyFile
{
    // FileAttributes にない、FILE_ATTRIBUTE_RECALL_ON_OPEN と FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
    private const FileAttributes Mask = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    /// <returns>ファイルがないなど、調べられない場合は false</returns>
    public static bool Check(string path)
    {
        try
        {
            return (File.GetAttributes(path) & Mask) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
