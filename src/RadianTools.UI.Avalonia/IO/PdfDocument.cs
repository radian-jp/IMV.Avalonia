using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;
using System.Runtime.InteropServices;
using static RadianTools.UI.Imaging.RsImage;

namespace RadianTools.UI.IO;

/// <summary>
/// 開いた PDF。内容はメモリに読み込まれ、ファイルは開いたままにならない。
/// 複数のスレッドから同時に描画でき、参照がなくなると解放される。
/// </summary>
public sealed class PdfDocument : IDisposable
{
    /// <summary>画面に表示するときの解像度</summary>
    private const float ViewDpi = 200;

    /// <summary>画面に表示するときの長辺の範囲（ピクセル）。小さなページは拡大し、大きなページは縮小する</summary>
    private const float MinViewPixels = 2400;
    private const float MaxViewPixels = 6000;

    private static readonly Lock _sharedLock = new();
    private static WeakReference<PdfDocument>? _shared;

    private readonly PdfHandle _handle;

    /// <summary>PDF ファイルのパス</summary>
    public string FilePath { get; }

    /// <summary>開いたときのファイルのサイズ</summary>
    public long Length { get; }

    /// <summary>開いたときのファイルの更新日時</summary>
    public DateTime LastWriteTimeUtc { get; }

    public int PageCount { get; }

    /// <exception cref="IOException">読み込めない場合</exception>
    /// <exception cref="InvalidDataException">壊れている場合や、パスワード付きなど、対応していない PDF の場合</exception>
    public PdfDocument(string filePath)
    {
        FilePath = filePath;

        // 読み込み中に更新された場合に、古い内容を新しい日時で扱わないよう、先に取得する
        var info = new FileInfo(filePath);
        Length = info.Length;
        LastWriteTimeUtc = info.LastWriteTimeUtc;

        var result = rsimage_pdf_open(filePath, out var document, out var pageCount);
        if (result == RSIDecodeResult.FileReadFailure)
            throw new IOException($"Failed to read: {filePath}");
        if (result != RSIDecodeResult.Ok)
            throw new InvalidDataException($"Failed to open PDF ({result}): {filePath}");

        _handle = new PdfHandle(document, Length);
        PageCount = (int)pageCount;
    }

    /// <summary>
    /// PDF を開く。同じ PDF を使っている間は、読み込み済みのものを返すため、<see cref="Dispose"/> を呼び出さないこと。
    /// </summary>
    /// <exception cref="IOException">読み込めない場合</exception>
    /// <exception cref="InvalidDataException">壊れている場合や、パスワード付きなど、対応していない PDF の場合</exception>
    public static PdfDocument OpenShared(string filePath)
    {
        lock (_sharedLock)
        {
            var info = new FileInfo(filePath);
            if (_shared?.TryGetTarget(out var shared) == true
                && shared.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase)
                && info.Exists && shared.Length == info.Length && shared.LastWriteTimeUtc == info.LastWriteTimeUtc)
                return shared;

            var document = new PdfDocument(filePath);
            _shared = new WeakReference<PdfDocument>(document);
            return document;
        }
    }

    /// <summary>
    /// ページを描画する。
    /// </summary>
    /// <param name="index">ページの番号（0 から）</param>
    /// <param name="maxSize">この範囲に収まる大きさで描画する。null の場合は、画面での表示に適した大きさ</param>
    /// <exception cref="InvalidDataException">描画できない場合</exception>
    public Bitmap RenderPage(int index, Size? maxSize)
    {
        var (width, height) = maxSize is { } size
            ? ((uint)Math.Max(1, size.Width), (uint)Math.Max(1, size.Height))
            : GetViewSize(index);

        var decoded = new RSIDecodedImage();
        ThrowIfFailed(rsimage_pdf_render_page(
            _handle, (uint)index, width, height, RSIPixelFormat.BGRA, IntPtr.Zero, ref decoded), index);
        try
        {
            return RsImageFactory.CreateBitmap(decoded);
        }
        finally
        {
            rsimage_free(decoded.image_data);
        }
    }

    private (uint Width, uint Height) GetViewSize(int index)
    {
        ThrowIfFailed(rsimage_pdf_page_size(_handle, (uint)index, out var width, out var height), index);
        var pixels = (uint)Math.Clamp(Math.Max(width, height) / 72 * ViewDpi, MinViewPixels, MaxViewPixels);
        return (pixels, pixels);
    }

    private void ThrowIfFailed(RSIDecodeResult result, int index)
    {
        if (result != RSIDecodeResult.Ok)
            throw new InvalidDataException($"Failed to render PDF page {index + 1} ({result}): {FilePath}");
    }

    /// <summary>描画中の場合は、描画が終わった後に解放される。</summary>
    public void Dispose() => _handle.Dispose();

    internal sealed class PdfHandle : SafeHandle
    {
        private readonly long _memorySize;

        public PdfHandle(IntPtr document, long fileSize) : base(IntPtr.Zero, ownsHandle: true)
        {
            SetHandle(document);

            // ファイルの内容は .NET の管理外のメモリにあるため、大きさを伝えて、不要になったら早めに解放されるようにする
            _memorySize = Math.Max(1, fileSize);
            GC.AddMemoryPressure(_memorySize);
        }

        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle()
        {
            rsimage_pdf_close(handle);
            GC.RemoveMemoryPressure(_memorySize);
            return true;
        }
    }
}
