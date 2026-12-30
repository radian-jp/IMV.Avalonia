namespace RadianTools.UI.Windows.Interop;

using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using static RadianTools.UI.Windows.Interop.Constants;

public class ShellImageList
{
    public delegate object Converter(int width, int height, int stride, IntPtr src);

    private readonly Dictionary<int, object> _cache = new();

    private ComPtr<IImageList> _pImageList;

    private Converter _converter;

    public ShellImageList(uint shil, Converter converter)
    {
        _pImageList = GetSysImageList(shil);
        _converter = converter;
    }

    /// <summary>
    /// アイコンのハンドルを取得する。使い終わったら DestroyIcon で破棄すること。
    /// </summary>
    public HICON GetHIcon(int iconIndex)
    {
        unsafe
        {
            HICON hIcon;
            _pImageList.Value->GetIcon(iconIndex, 0, &hIcon).ThrowIfFailed();
            return hIcon;
        }
    }

    public object GetIcon(int iconIndex)
    {
        if (_cache.TryGetValue(iconIndex, out var image))
            return image;

        var hIcon = GetHIcon(iconIndex);
        ICONINFO iconInfo;
        unsafe
        {
            // GetIconInfo は画像の複製を返すため、アイコンはすぐに破棄してよい
            var succeeded = User32.GetIconInfo(hIcon, &iconInfo);
            User32.DestroyIcon(hIcon);
            if (!succeeded)
                throw new Win32Exception($"IImageList.GetIconInfo failed.");

            var hdc = User32.GetDC(HWND.Null);
            try
            {
                BITMAPINFO bmi = new();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
                var result = Gdi32.GetDIBits(hdc, iconInfo.hbmColor, 0, 0, null, &bmi, DIB_RGB_COLORS);

                if ( bmi.bmiHeader.biHeight>0 )
                {
                    bmi.bmiHeader.biHeight = -bmi.bmiHeader.biHeight; // 上下反転
                }
                int width = bmi.bmiHeader.biWidth;
                int height = -bmi.bmiHeader.biHeight;

                var pixels = ArrayPool<byte>.Shared.Rent(width * height * 4);
                try
                {
                    fixed(byte* pImage = pixels)
                    {
                        Gdi32.GetDIBits(hdc, iconInfo.hbmColor, 0, (uint)height, pImage, &bmi, DIB_RGB_COLORS);
                    }
                    unsafe
                    {

                        fixed(void* pImage = &pixels[0])
                        {
                            var icon = _converter(width, height, width * 4, (IntPtr)pImage);
                            _cache[iconIndex] = icon;
                            return icon;
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(pixels);
                }
            }
            finally
            {
                User32.ReleaseDC(HWND.Null, hdc);
                Gdi32.DeleteObject((void*)iconInfo.hbmColor.Value);
                Gdi32.DeleteObject((void*)iconInfo.hbmMask.Value);
            }
        }
    }

    private static ComPtr<IImageList> GetSysImageList(uint shil)
    {
        unsafe
        {
            var iid = IImageList.IID;
            ComPtr<IImageList> pImageList = new();
            Shell32.SHGetImageList((int)shil, iid.Ptr(), (void**)pImageList.Address).ThrowIfFailed();
            return pImageList;
        }
    }
}