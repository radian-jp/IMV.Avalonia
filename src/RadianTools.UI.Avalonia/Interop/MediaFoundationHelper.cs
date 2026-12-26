using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RadianTools.UI.Interop;
using System.Buffers;

namespace RadianTools.UI.Interop;

// RadianTools.UI の同名クラスから、WPF に依存する画像生成部分だけを差し替えたもの
public class MediaFoundationHelper
{
    /// <summary>
    /// バッファロッククラス
    /// (参考URL) https://learn.microsoft.com/en-us/windows/win32/medfound/uncompressed-video-buffers
    /// </summary>
    private unsafe class BufferLock : IDisposable
    {
        private ComPtr<IMFMediaBuffer> _pMediaBuffer;
        private ComPtr<IMF2DBuffer> _p2DBuffer;
        private bool _locked;

        public BufferLock(IMFMediaBuffer* buffer)
        {
            _pMediaBuffer = ComPtr.Create(buffer);
            _pMediaBuffer.Value->AddRef();
            _p2DBuffer = _pMediaBuffer.As<IMF2DBuffer>();
        }

        public HRESULT Lock(int defaultStride, uint height, byte** ppScanLine0, int* actualStride)
        {
            if ( _pMediaBuffer.IsNull ) 
                return Constants.E_POINTER;

            HRESULT hr;
            if( _p2DBuffer.IsNull )
            {
                uint maxLength;
                uint currentLength;
                byte* pImage;
                hr = _pMediaBuffer.Value->Lock(&pImage, &maxLength, &currentLength);
                if (hr.Succeeded)
                {
                    *actualStride = defaultStride;
                }

                if (defaultStride < 0)
                {
                    // Bottom-up orientation. Return a pointer to the start of the
                    // last row *in memory* which is the top row of the image.
                    *ppScanLine0 = pImage - defaultStride * (height - 1);
                }
                else
                {
                    // Top-down orientation. Return a pointer to the start of the
                    // buffer.
                    *ppScanLine0 = pImage;
                }
            }
            else
            {
                hr = _p2DBuffer.Value->Lock2D(ppScanLine0, actualStride);
            }

            _locked = hr.Succeeded;

            return hr;
        }

        public void Unlock()
        {
            var locked = Interlocked.Exchange(ref _locked, false);
            if (!locked)
                return;

            Unlock();
            if (_p2DBuffer.IsNull)
                _pMediaBuffer.Value->Unlock();
            else
                _p2DBuffer.Value->Unlock2D();            
        }

        public void Dispose()
        {
            _pMediaBuffer.Dispose();
            _p2DBuffer.Dispose();
        }
    }

    /// <summary>
    /// 画像作成関数Delegate
    /// </summary>
    /// <typeparam name="TImage">画像の型</typeparam>
    /// <param name="pImage">転送元画像ポインタ</param>
    /// <param name="width">転送元画像の幅</param>
    /// <param name="height">転送元画像の高さ</param>
    /// <param name="stride">転送元画像のストライド（常に正方向）</param>
    /// <returns>画像オブジェクト(TImage)</returns>
    public delegate TImage CreateImageFunc<TImage>(
        IntPtr pImage,
        uint width,
        uint height,
        int stride
    );

    public static HRESULT MFStartupSimple()
        => Mfplat.MFStartup((Constants.MF_SDK_VERSION << 16) | Constants.MF_API_VERSION, Constants.MFSTARTUP_FULL);

    public unsafe static HRESULT MFGetAttributeSize(
        IMFAttributes* attributes,
        Guid* key,
        out uint width,
        out uint height)
    {
        ulong packed;
        var hr = attributes->GetUINT64(
            key,
            &packed);

        if (hr.Failed)
        {
            width = 0;
            height = 0;
            return hr;
        }

        width = (uint)(packed >> 32);
        height = (uint)(packed & 0xffffffff);

        return hr;
    }

    public unsafe static HRESULT MFSetAttributeSize(
        IMFAttributes* attributes,
        Guid* key,
        uint width,
        uint height)
    {
        ulong packed = (ulong)width << 32 | (ulong)height;

        var hr = attributes->SetUINT64(
            key,
            packed);

        return hr;
    }

    public unsafe static uint MFGetAttributeUINT32(
        IMFAttributes* attributes,
        Guid* key,
        uint defaultValue)
    {
        uint value;
        HRESULT hr = attributes->GetUINT32(key, &value);
        if (hr.Succeeded)
            return value;

        return defaultValue;
    }

    public unsafe static ulong GetSourceDuration(IMFSourceReader* reader)
    {
        PROPVARIANT prop;
        var hr = reader->GetPresentationAttribute(
            (uint)MF_SOURCE_READER.MF_SOURCE_READER_MEDIASOURCE,
            Guids.MF_PD_DURATION.Ptr(),
            &prop
        );

        ulong result = 0;
        if (hr.Succeeded && prop.vt == (ushort)VARENUM.VT_I8)
            result = (ulong)prop.hVal;
        else if (hr.Succeeded && prop.vt == (ushort)VARENUM.VT_UI8)
            result = prop.uhVal;

        Ole32.PropVariantClear(&prop);
        return result;
    }

    public unsafe static (HRESULT HResult, int Value) GetDefaultStride(IMFMediaType* pMediaType)
    {
        int stride;
        var hr = pMediaType->GetUINT32(Guids.MF_MT_DEFAULT_STRIDE.Ptr(), (uint*)&stride);
        if (hr.Succeeded)
            return (hr, stride);

        Guid subType;
        hr = pMediaType->GetGUID(Guids.MF_MT_SUBTYPE.Ptr(), &subType);
        if (hr.Failed)
            return (hr, 0);

        uint width, height;
        hr = MFGetAttributeSize((IMFAttributes*)pMediaType, Guids.MF_MT_FRAME_SIZE.Ptr(), out width, out height);
        if (hr.Failed)
            return (hr, 0);

        hr = Mfplat.MFGetStrideForBitmapInfoHeader(subType.Data1(), width, &stride);
        if (hr.Failed)
            return (hr, 0);

        pMediaType->SetUINT32(Guids.MF_MT_DEFAULT_STRIDE.Ptr(), unchecked((uint)stride));
        return (hr, stride);
    }

    /// <summary>
    /// 動画の指定位置から画像を取得し、Bitmapを作成する。
    /// </summary>
    /// <param name="movie">動画のStream</param>
    /// <param name="positionOfPercent">取得する再生位置(0～100%)</param>
    /// <returns>作成したBitmap</returns>
    public static Bitmap CreateVideoBitmap(Stream movie, double positionOfPercent)
        => CreateVideoImage(movie, positionOfPercent, CreateBitmap);

    /// <summary>
    /// 動画の指定位置から画像を取得し、画像オブジェクトを作成する。
    /// </summary>
    /// <param name="movie">動画のStream</param>
    /// <param name="positionOfPercent">取得する再生位置(0～100%)</param>
    /// <param name="createFunc">画像作成関数</param>
    /// <returns>作成した画像オブジェクト</returns>
    public unsafe static TImage CreateVideoImage<TImage>(Stream movie, double positionOfPercent, CreateImageFunc<TImage> createFunc)
    {
        using ComPtr<IMFSourceReader> reader = new();
        using ComPtr<IMFAttributes> attr = new();
        using ComPtr<IMFMediaType> mediaTypeSet = new();
        using ComPtr<IMFMediaType> mediaTypeGet = new();
        using ComPtr<IMFByteStream> movieBStrm = new();

        Mfplat.MFCreateAttributes(attr.Address, 1).ThrowIfFailed();
        Mfplat.MFCreateMediaType(mediaTypeSet.Address).ThrowIfFailed();

        //SourceReaderに動画のパスを設定
        attr.Value->SetUINT32(Guids.MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING.Ptr(), 1).ThrowIfFailed();
        using ComPtr<IStream> istream = new((IStream*)IStreamAdapter.Create(movie));
        Mfplat.MFCreateMFByteStreamOnStream(istream, movieBStrm.Address).ThrowIfFailed();
        Mfreadwrite.MFCreateSourceReaderFromByteStream(movieBStrm, attr, reader.Address).ThrowIfFailed();

        //出力メディアタイプをRGB32bitに設定
        mediaTypeSet.Value->SetGUID(Guids.MF_MT_MAJOR_TYPE.Ptr(), Guids.MFMediaType_Video.Ptr()).ThrowIfFailed();
        mediaTypeSet.Value->SetGUID(Guids.MF_MT_SUBTYPE.Ptr(), Guids.MFVideoFormat_RGB32.Ptr()).ThrowIfFailed();
        reader.Value->SetCurrentMediaType(
            (uint)MF_SOURCE_READER.MF_SOURCE_READER_FIRST_VIDEO_STREAM,
            null,
            mediaTypeSet.Value).ThrowIfFailed();

        //メディアタイプから動画情報を取得する
        // duration:ビデオの総フレーム数
        // frameSize:フレーム画像サイズ（上位32bit:幅 下位32bit:高さ）
        // stride:フレーム画像一ライン辺りのバイト数
        reader.Value->GetCurrentMediaType(
            (uint)MF_SOURCE_READER.MF_SOURCE_READER_FIRST_VIDEO_STREAM,
            mediaTypeGet.Address).ThrowIfFailed();
        var duration = GetSourceDuration(reader);
        var defaultStride = GetDefaultStride(mediaTypeGet);
        defaultStride.HResult.ThrowIfFailed();
        MFGetAttributeSize((IMFAttributes*)mediaTypeGet.Value, Guids.MF_MT_FRAME_SIZE.Ptr(), out var width, out var height).ThrowIfFailed();

        //取得する動画の位置を設定
        var mulPositionOfPercent = Math.Min(Math.Max(positionOfPercent, 0), 100.0) / 100.0;
        var guidEmpty = Guid.Empty;
        var prop = new PROPVARIANT();
        prop.vt = (ushort)VARENUM.VT_I8;
        prop.hVal = (long)(duration * mulPositionOfPercent);
        reader.Value->SetCurrentPosition(guidEmpty.Ptr(), &prop).ThrowIfFailed();

        //動画から1フレーム取得
        uint actualStreamIndex;
        uint readerFlags;
        long timeStampRef;
        using ComPtr<IMFSample> sample = new();
        reader.Value->ReadSample(
            (uint)MF_SOURCE_READER.MF_SOURCE_READER_FIRST_VIDEO_STREAM,
            0,
            &actualStreamIndex,
            &readerFlags,
            &timeStampRef,
            sample.Address).ThrowIfFailed();

        // デコーダやVideo Processorによって出力メディアタイプが確定・変更された場合。
        // SetCurrentMediaType直後に取得したメディアタイプは暫定的な場合があるため、
        // 実際にReadSampleで返されるフレームのフォーマット情報を再取得する。
        if ((readerFlags & (uint)MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0)
        {
            reader.Value->GetCurrentMediaType(
                (uint)MF_SOURCE_READER.MF_SOURCE_READER_FIRST_VIDEO_STREAM,
                mediaTypeGet.Address).ThrowIfFailed();

            defaultStride = GetDefaultStride(mediaTypeGet);
            MFGetAttributeSize(
                (IMFAttributes*)mediaTypeGet.Value,
                Guids.MF_MT_FRAME_SIZE.Ptr(),
                out width,
                out height);
        }

        using ComPtr<IMFMediaBuffer> buffer = new();
        sample.Value->ConvertToContiguousBuffer(buffer.Address).ThrowIfFailed();

        // Bitmapオブジェクトを作成してメモリコピー
        byte* pImage;
        int actualStride;
        using var bufferLock = new BufferLock(buffer);
        bufferLock.Lock(defaultStride.Value, height, &pImage, &actualStride).ThrowIfFailed();
        try
        {
            return createFunc((IntPtr)pImage, width, height, actualStride);
        }
        finally
        {
            bufferLock.Unlock();
        }
    }

    /// <summary>
    /// 画像メモリからBitmapを作成する。
    /// </summary>
    /// <param name="pImage">画像メモリ</param>
    /// <param name="width">幅</param>
    /// <param name="height">高さ</param>
    /// <param name="stride">ストライド（下から上に並ぶ画像では負の値）</param>
    /// <returns>作成したBitmap</returns>
    private unsafe static Bitmap CreateBitmap(
        IntPtr pImage,
        uint width,
        uint height,
        int stride)
    {
        // MF RGB32 = BGRX32。Xの値は不定（0の場合もある）で、そのままでは縮小時に透明になるため、
        // 不透明のアルファ値で埋める。あわせて、下から上に並ぶ画像は上から下の並びに直す
        var pixelCount = checked((int)(width * height));
        var buffer = ArrayPool<uint>.Shared.Rent(pixelCount);
        try
        {
            fixed (uint* pBuffer = buffer)
            {
                var dst = pBuffer;
                for (uint y = 0; y < height; y++)
                {
                    var src = (uint*)((byte*)pImage + (long)y * stride);
                    for (uint x = 0; x < width; x++)
                        *dst++ = src[x] | 0xFF000000;
                }

                return new Bitmap(
                    PixelFormat.Bgra8888,
                    AlphaFormat.Opaque,
                    (IntPtr)pBuffer,
                    new PixelSize((int)width, (int)height),
                    new Vector(96, 96),
                    checked((int)width * 4));
            }
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(buffer);
        }
    }
}
