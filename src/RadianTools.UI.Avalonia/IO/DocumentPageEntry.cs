using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Logging;

namespace RadianTools.UI.IO;

/// <summary>
/// PDF や、複数ページの TIFF のページ
/// </summary>
public sealed class DocumentPageEntry : IRenderableFileEntry
{
    /// <summary>これより大きいファイルは、メモリを使いすぎないよう、一時的に開く場合は1つずつ開く</summary>
    private const long LargeFileSize = 64 * 1024 * 1024;

    private static readonly SemaphoreSlim _largeFileSemaphore = new(1, 1);

    private readonly PagedDocument? _document;
    private readonly int _index;

    /// <inheritdoc/>
    public IFileEntry Source { get; }

    public string DisplayName => GetDisplayName(_index);
    public string LogicalPath => $"{PagedDocument.GetFolderPath(Source)}/{DisplayName}";
    public long Length => _document?.Length ?? Source.Length;

    /// <summary>元のファイルの更新日時（ZIP の中の場合は、ZIP の更新日時）</summary>
    public DateTime LastWriteTimeUtc => _document?.LastWriteTimeUtc ?? Source.LastWriteTimeUtc;

    /// <param name="index">ページの番号（0 から）</param>
    internal DocumentPageEntry(PagedDocument document, int index)
    {
        _document = document;
        _index = index;
        Source = document.Source;
    }

    private DocumentPageEntry(IFileEntry source)
    {
        Source = source;
    }

    /// <summary>
    /// ファイルを開かずに、最初のページの項目を作る。ファイルは画像を作成するときだけ開く。
    /// </summary>
    internal static DocumentPageEntry CreateFirstPage(IFileEntry source) => new(source);

    /// <param name="index">ページの番号（0 から）</param>
    internal static string GetDisplayName(int index) => $"ページ {index + 1}";

    /// <summary>元のファイルを開く。</summary>
    public Task<Stream> OpenReadAsync(CancellationToken token = default)
        => Source.OpenReadAsync(token);

    /// <inheritdoc/>
    public async Task<Bitmap?> RenderAsync(Size? maxSize, CancellationToken token = default)
    {
        try
        {
            if (_document != null)
                return await Task.Run(() => _document.RenderPage(_index, maxSize), token).ConfigureAwait(false);

            var isLarge = Length > LargeFileSize;
            if (isLarge)
                await _largeFileSemaphore.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    using var document = new PagedDocument(Source);
                    return document.RenderPage(_index, maxSize);
                }, token).ConfigureAwait(false);
            }
            finally
            {
                if (isLarge)
                    _largeFileSemaphore.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.Shared.Debug(ex.Message);
            return null;
        }
    }
}
