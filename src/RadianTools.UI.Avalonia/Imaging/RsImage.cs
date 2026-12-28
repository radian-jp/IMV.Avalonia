using RadianTools.UI.IO;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Imaging;

internal static unsafe partial class RsImage
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RSIDecodedImage
    {
        public uint width;
        public uint height;
        public ulong size;
        public IntPtr image_data;

        /// <summary>コールバック版の関数でだけ使われる</summary>
        public IntPtr image_object_handle;
    }

    public enum RSIDecodeResult : int
    {
        Ok = 0,
        InvalidInput = -1,
        HeaderParseFailure = -2,
        FrameDecodeFailure = -3,
        AllocationFailure = -4,
        UnsupportedFormat = -5,
        InternalError = -6,
        PasswordRequired = -7,
    }

    public enum RSIResizeFilter : int
    {
        /// <summary>最近傍補間</summary>
        Nearest = 0,

        /// <summary>双一次補間 (バイリニア)</summary>
        Triangle = 1,

        /// <summary>双三次補間 (Catmull-Rom)</summary>
        CatmullRom = 2,

        /// <summary>ガウス補間</summary>
        Gaussian = 3,

        /// <summary>ランツォス補間 (ウィンドウ 3)</summary>
        Lanczos3 = 4,
    }

    public enum RSIPixelFormat : int
    {
        RGBA = 0,
        BGRA = 1,
    }

    public enum RSIDocumentFormat : int
    {
        /// <summary>1枚の画像（TIFF 以外）</summary>
        Image = 0,
        Tiff = 1,
        Pdf = 2,
    }

    public enum RSIPageKind : int
    {
        /// <summary>画像。大きさの単位はピクセル</summary>
        Raster = 0,

        /// <summary>任意の大きさで描画できるページ。大きさの単位はポイント（1/72 インチ）</summary>
        Vector = 1,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RSIDocumentInfo
    {
        public RSIDocumentFormat format;
        public uint page_count;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RSIPageInfo
    {
        public RSIPageKind kind;
        public float width;
        public float height;
    }

    [LibraryImport("rsimage.dll")]
    public static partial IntPtr rsimage_alloc(ulong size);

    // rsimage_free
    [LibraryImport("rsimage.dll")]
    public static partial void rsimage_free(IntPtr image_data);

    /// <param name="max_bytes">展開した画像の最大サイズ。0 の場合は初期値（1GB）に戻す。PDF の描画には影響しない</param>
    [LibraryImport("rsimage.dll")]
    public static partial void rsimage_set_max_image_bytes(ulong max_bytes);

    [LibraryImport("rsimage.dll")]
    public static partial RSIDecodeResult rsimage_generic_decode_memory(
        IntPtr image_data,
        uint image_data_size,
        RSIPixelFormat format,
        IntPtr allocator,
        ref RSIDecodedImage output
    );

    [LibraryImport("rsimage.dll")]
    public static partial RSIDecodeResult rsimage_generic_decode_resize_memory(
        IntPtr image_data,
        uint image_data_size,
        uint image_width,
        uint image_height,
        RSIResizeFilter filter,
        RSIPixelFormat format,
        IntPtr allocator,
        ref RSIDecodedImage output
    );

    /// <param name="data">ファイルの内容。文書を閉じるまで、解放や書き換えをしないこと</param>
    [LibraryImport("rsimage.dll")]
    public static partial RSIDecodeResult rsimage_document_open(
        byte* data,
        nuint size,
        out IntPtr document,
        out RSIDocumentInfo info
    );

    [LibraryImport("rsimage.dll")]
    public static partial RSIDecodeResult rsimage_document_page_info(
        PagedDocument.DocumentHandle document,
        uint page_index,
        out RSIPageInfo info
    );

    [LibraryImport("rsimage.dll")]
    public static partial RSIDecodeResult rsimage_document_decode_page(
        PagedDocument.DocumentHandle document,
        uint page_index,
        uint max_width,
        uint max_height,
        RSIResizeFilter filter,
        RSIPixelFormat format,
        IntPtr allocator,
        ref RSIDecodedImage output
    );

    [LibraryImport("rsimage.dll")]
    public static partial void rsimage_document_close(IntPtr document);
}
