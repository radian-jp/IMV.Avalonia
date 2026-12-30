using Avalonia;
using Avalonia.Media.Imaging;
using RadianTools.UI.Imaging;
using System.Runtime.InteropServices;
using static RadianTools.UI.Imaging.RsImage;

namespace RadianTools.UI.IO;

/// <summary>
/// 開いた PDF や TIFF など、複数のページがあるファイル。内容はメモリに読み込まれ、ファイルは開いたままにならない。ZIP の中のファイルも扱える。
/// 複数のスレッドから同時にページの画像を作成でき、参照がなくなると解放される。
/// </summary>
public sealed class PagedDocument : IDisposable
{
    /// <summary><see cref="ViewDpi"/> の初期値</summary>
    public const int DefaultViewDpi = 200;

    /// <summary>
    /// PDF を画面に表示するときの解像度。上げると、拡大してもぼやけにくくなるが、描画の時間とメモリ使用量が増える。
    /// アプリ全体で共通で、サムネイルには影響しない
    /// </summary>
    public static int ViewDpi
    {
        get => _viewDpi;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _viewDpi = value;
        }
    }
    private static volatile int _viewDpi = DefaultViewDpi;

    /// <summary>
    /// 初期値の解像度で、PDF を画面に表示するときの長辺の範囲（ピクセル）。小さなページは拡大し、大きなページは縮小する。
    /// 解像度を変えると、同じ割合で変わる
    /// </summary>
    private const float MinViewPixels = 2400;
    private const float MaxViewPixels = 6000;

    /// <summary>描画できる画素数。rsimage の上限（512MB）より、端数の分だけ小さくする</summary>
    private const double MaxRenderPixels = 512.0 * 1024 * 1024 / 4 * 0.999;

    /// <summary>
    /// PDF を縮小して表示するときに、描画する大きさの倍率。
    /// 細い線は 1 ピクセルより細く描かれず、小さく描くと目立ちすぎるため、大きく描いてから縮小する
    /// </summary>
    private const int ThumbnailScale = 4;

    private static readonly Lock _sharedLock = new();
    private static WeakReference<PagedDocument>? _shared;

    private readonly DocumentHandle _handle;

    /// <summary>元のファイル</summary>
    public IFileEntry Source { get; }

    /// <summary>フォルダとして扱うときのパス</summary>
    public string FilePath { get; }

    /// <summary>開いたときのファイルのサイズ</summary>
    public long Length { get; }

    /// <summary>開いたときのファイルの更新日時（ZIP の中の場合は、ZIP の更新日時）</summary>
    public DateTime LastWriteTimeUtc { get; }

    public int PageCount { get; }

    /// <exception cref="IOException">読み込めない場合</exception>
    /// <exception cref="InvalidDataException">壊れている場合や、パスワード付きなど、対応していない場合</exception>
    public PagedDocument(IFileEntry source)
    {
        Source = source;
        FilePath = GetFolderPath(source);

        // 読み込み中に更新された場合に、古い内容を新しい日時で扱わないよう、先に取得する
        Length = source.Length;
        LastWriteTimeUtc = source.LastWriteTimeUtc;

        using var stream = source is DirectoryFileEntry file
            ? file.OpenShared(bufferSize: 0)
            : source.OpenReadAsync().GetAwaiter().GetResult();
        _handle = DocumentHandle.Open(stream, Length, FilePath, out var pageCount);
        PageCount = pageCount;
    }

    /// <summary>ZIP の中のファイルも、フォルダと同じ形のパスにする。</summary>
    public static string GetFolderPath(IFileEntry source) => source.LogicalPath.Replace('/', '\\');

    /// <summary>
    /// ファイルを開く。同じファイルを使っている間は、読み込み済みのものを返すため、<see cref="Dispose"/> を呼び出さないこと。
    /// </summary>
    /// <exception cref="IOException">読み込めない場合</exception>
    /// <exception cref="InvalidDataException">壊れている場合や、パスワード付きなど、対応していない場合</exception>
    public static PagedDocument OpenShared(IFileEntry source)
    {
        lock (_sharedLock)
        {
            if (_shared?.TryGetTarget(out var shared) == true
                && shared.FilePath.Equals(GetFolderPath(source), StringComparison.OrdinalIgnoreCase)
                && shared.Length == source.Length && shared.LastWriteTimeUtc == source.LastWriteTimeUtc)
                return shared;

            var document = new PagedDocument(source);
            _shared = new WeakReference<PagedDocument>(document);
            return document;
        }
    }

    /// <summary>
    /// ページの画像を作成する。
    /// </summary>
    /// <param name="index">ページの番号（0 から）</param>
    /// <param name="maxSize">この範囲に収まる大きさにする。null の場合は、画像なら元の大きさ、PDF なら画面での表示に適した大きさ</param>
    /// <exception cref="InvalidDataException">作成できない場合</exception>
    public Bitmap RenderPage(int index, Size? maxSize)
    {
        if (maxSize is not { } size)
        {
            var (viewWidth, viewHeight) = GetViewSize(index);
            return DecodePage(index, viewWidth, viewHeight);
        }

        var width = (uint)Math.Max(1, size.Width);
        var height = (uint)Math.Max(1, size.Height);
        if (GetPageInfo(index).kind == RSIPageKind.Raster || Math.Max(width, height) * ThumbnailScale > MaxViewPixels)
            return DecodePage(index, width, height);

        using var large = DecodePage(index, width * ThumbnailScale, height * ThumbnailScale);
        var scaledSize = new PixelSize(
            Math.Max(1, (int)Math.Round((double)large.PixelSize.Width / ThumbnailScale)),
            Math.Max(1, (int)Math.Round((double)large.PixelSize.Height / ThumbnailScale)));
        return large.CreateScaledBitmap(scaledSize, BitmapInterpolationMode.MediumQuality);
    }

    private Bitmap DecodePage(int index, uint maxWidth, uint maxHeight)
    {
        var decoded = new RSIDecodedImage();
        ThrowIfFailed(rsimage_document_decode_page(
            _handle, (uint)index, maxWidth, maxHeight, RSIResizeFilter.Triangle, RSIPixelFormat.BGRA, IntPtr.Zero, ref decoded), index);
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
        var info = GetPageInfo(index);

        // 0 は元の大きさ
        if (info.kind == RSIPageKind.Raster)
            return (0, 0);

        var dpi = ViewDpi;
        var (longSide, shortSide) = (Math.Max(info.width, info.height), Math.Min(info.width, info.height));
        var pixels = Math.Clamp(longSide / 72 * DefaultViewDpi, MinViewPixels, MaxViewPixels) * dpi / DefaultViewDpi;

        // 図面などの大きなページは、描画できる大きさに収める
        var side = (uint)Math.Min(pixels, Math.Sqrt(MaxRenderPixels * longSide / shortSide));
        return (side, side);
    }

    private RSIPageInfo GetPageInfo(int index)
    {
        ThrowIfFailed(rsimage_document_page_info(_handle, (uint)index, out var info), index);
        return info;
    }

    private void ThrowIfFailed(RSIDecodeResult result, int index)
    {
        if (result == RSIDecodeResult.AllocationFailure)
            RsImageFactory.LogTooLarge($"{FilePath} ({index + 1})");
        if (result != RSIDecodeResult.Ok)
            throw new InvalidDataException($"Failed to decode page {index + 1} ({result}): {FilePath}");
    }

    /// <summary>画像を作成中の場合は、終わった後に解放される。</summary>
    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// 開いた文書と、その内容を読み込んだメモリ。rsimage は内容をコピーせずに参照するため、文書を閉じた後にメモリを解放する。
    /// </summary>
    internal sealed unsafe class DocumentHandle : SafeHandle
    {
        private readonly byte* _data;
        private readonly long _size;

        private DocumentHandle(IntPtr document, byte* data, long size) : base(IntPtr.Zero, ownsHandle: true)
        {
            SetHandle(document);
            _data = data;
            _size = size;

            // .NET の管理外のメモリなので、大きさを伝えて、不要になったら早めに解放されるようにする
            GC.AddMemoryPressure(size);
        }

        public static DocumentHandle Open(Stream stream, long size, string filePath, out int pageCount)
        {
            var data = Read(stream, size, filePath);
            var result = rsimage_document_open(data, (nuint)size, out var document, out var info);
            if (result != RSIDecodeResult.Ok)
            {
                NativeMemory.Free(data);
                throw new InvalidDataException($"Failed to open document ({result}): {filePath}");
            }

            pageCount = (int)info.page_count;
            return new DocumentHandle(document, data, size);
        }

        private static byte* Read(Stream stream, long size, string filePath)
        {
            if (size == 0)
                throw new InvalidDataException($"File is empty: {filePath}");

            byte* data;
            try
            {
                data = (byte*)NativeMemory.Alloc((nuint)size);
            }
            catch (OutOfMemoryException ex)
            {
                throw new IOException($"File is too large ({size:N0} bytes): {filePath}", ex);
            }

            try
            {
                // Span で扱える大きさに分けて読み込む
                const int maxLength = 1 << 30;
                for (long position = 0; position < size; position += maxLength)
                    stream.ReadExactly(new Span<byte>(data + position, (int)Math.Min(maxLength, size - position)));
                return data;
            }
            catch
            {
                NativeMemory.Free(data);
                throw;
            }
        }

        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle()
        {
            rsimage_document_close(handle);
            NativeMemory.Free(_data);
            GC.RemoveMemoryPressure(_size);
            return true;
        }
    }
}
