using Avalonia;
using RadianTools.UI.IO;

namespace RadianTools.UI.Imaging;

/// <summary>
/// キャッシュしたサムネイルを識別するキー
/// </summary>
/// <param name="Path">元のファイルのパス（ZIP内の場合は、ZIPのパスとエントリ名。PDFなどのページの場合は、元のファイルのパスとページ）</param>
/// <param name="Width">サムネイルの最大の幅</param>
/// <param name="Height">サムネイルの最大の高さ</param>
/// <param name="LastWriteTime">元のファイルの更新日時（ZIP内や、PDFなどのページの場合は、元のファイルの更新日時）</param>
/// <param name="Length">元のファイルのサイズ</param>
public sealed record ThumbnailKey(string Path, int Width, int Height, long LastWriteTime, long Length)
{
    /// <summary>
    /// ファイルの現在の状態からキーを作成する。ディスクやネットワークへのアクセスを伴う。
    /// </summary>
    public static ThumbnailKey Create(IFileEntry entry, Size size)
        => new(entry.LogicalPath, (int)size.Width, (int)size.Height, entry.LastWriteTimeUtc.Ticks, entry.Length);
}
