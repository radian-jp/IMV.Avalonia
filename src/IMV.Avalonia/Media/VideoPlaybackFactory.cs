using Avalonia;
using IMV.IO;
using RadianTools.UI.IO;
using RadianTools.UI.Media;

namespace IMV.Media;

/// <summary>
/// LibVLC で動画を開くファクトリ
/// </summary>
public sealed class VideoPlaybackFactory : IMediaPlaybackFactory
{
    public static VideoPlaybackFactory Shared { get; } = new();

    public bool CanOpen(string fileName) => VideoImageFactory.IsVideo(fileName);

    public async Task<IMediaPlayback?> OpenAsync(IFileEntry entry, PixelSize maxSize, CancellationToken token)
    {
        // ZIP 内などの動画はテンポラリに展開して再生する。（削除はアプリ終了時）
        var path = File.Exists(entry.LogicalPath)
            ? entry.LogicalPath
            : await TempFileManager.Shared.CreateFromEntryAsync(entry, token);

        return await VideoPlayback.OpenAsync(path, maxSize, token);
    }
}
