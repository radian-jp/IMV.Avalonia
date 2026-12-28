using Avalonia;
using RadianTools.UI.IO;

namespace RadianTools.UI.Media;

/// <summary>
/// 動画などを開いて、再生できるようにするファクトリ。再生に使うライブラリに依存する処理は、これを実装してアプリ側で用意する。
/// </summary>
public interface IMediaPlaybackFactory
{
    /// <summary>対応する形式かどうかを、名前から判定する。</summary>
    bool CanOpen(string fileName);

    /// <summary>
    /// 開く。映像がないなど、再生できない場合は null を返す。
    /// </summary>
    /// <param name="maxSize">映像の最大サイズ（これより大きいものは縮小してよい）</param>
    Task<IMediaPlayback?> OpenAsync(IFileEntry entry, PixelSize maxSize, CancellationToken token);
}
