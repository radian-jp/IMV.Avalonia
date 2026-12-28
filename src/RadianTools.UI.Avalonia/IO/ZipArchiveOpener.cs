using System.IO.Compression;
using System.Text;

namespace RadianTools.UI.IO;

/// <summary>
/// 項目の名前を正しく読み取れるように、ZIP を開くクラス
/// </summary>
public static class ZipArchiveOpener
{
    /// <summary>名前が UTF-8 と記録されていない項目の文字コード。初期値は Shift_JIS（932）</summary>
    public static Encoding DefaultNameEncoding { get; set; }

    static ZipArchiveOpener()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        DefaultNameEncoding = Encoding.GetEncoding(932);
    }

    /// <summary>
    /// ZIP を読み取り用に開く。
    /// </summary>
    public static ZipArchive Open(string zipPath)
    {
        var stream = File.OpenRead(zipPath);
        try
        {
            // UTF-8 と記録されている項目は、ここで指定した文字コードに関係なく、UTF-8 で読み取られる
            return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false, DefaultNameEncoding);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
