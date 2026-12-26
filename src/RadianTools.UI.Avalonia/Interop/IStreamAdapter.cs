namespace RadianTools.UI.Interop;

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable CS9192

public unsafe struct IStreamAdapter : IComObj<IStreamAdapter>
{
    public static Guid IID => IStream.IID;

    private IStream IStream;
    public IStream* IStreamPtr
        => (IStream*)Unsafe.AsPointer(Unsafe.AsRef(in IStream));

    private GCHandle _hStream;
    private Stream CSStream => (Stream)_hStream.Target!;

    private int _refCount;

    private static readonly void** _vtable = CreateVTable();
    private static void** CreateVTable()
    {
        var vtable = (void**)NativeMemory.Alloc((nuint)(14 * sizeof(void*)));

        vtable[0] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, Guid*, void**, HRESULT>)&QueryInterface;
        vtable[1] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, uint>)&AddRef;
        vtable[2] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, uint>)&Release;
        vtable[3] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, void*, uint, uint*, HRESULT>)&Read;
        vtable[4] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, void*, uint, uint*, HRESULT>)&Write;
        vtable[5] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, long, uint, ulong*, HRESULT>)&Seek;
        vtable[6] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, ulong, HRESULT>)&SetSize;
        vtable[7] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, IStream*, ulong, ulong*, ulong*, HRESULT>)&CopyTo;
        vtable[8] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, uint, HRESULT>)&Commit;
        vtable[9] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, HRESULT>)&Revert;
        vtable[10] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, ulong, ulong, uint, HRESULT>)&LockRegion;
        vtable[11] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, ulong, ulong, uint, HRESULT>)&UnlockRegion;
        vtable[12] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, STATSTG*, uint, HRESULT>)&Stat;
        vtable[13] = (delegate* unmanaged[Stdcall]<IStreamAdapter*, IStream**, HRESULT>)&Clone;
        return vtable;
    }

    public HRESULT QueryInterface(Guid* riid, void** ppvObject)
        => IStream.QueryInterface(riid, ppvObject);

    public uint AddRef()
        => IStream.AddRef();

    public uint Release()
        => IStream.Release();

    public static IStreamAdapter* Create(Stream stream)
    {
        var pThis = (IStreamAdapter*)NativeMemory.AllocZeroed((nuint)sizeof(IStreamAdapter));
        pThis->IStream.SetVTable(_vtable);
        pThis->_hStream = GCHandle.Alloc(stream);
        pThis->_refCount = 1;
        return pThis;
    }
 
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT QueryInterface(
        IStreamAdapter* self,
        Guid* riid,
        void** ppvObject)
    {
        if (ppvObject == null)
            return Constants.E_POINTER;

        if (*riid == IStream.IID ||
            *riid == typeof(IUnknown).GUID)
        {
            *ppvObject = self;

            AddRefInternal(self);

            return HRESULT.S_OK;
        }

        *ppvObject = null;

        return Constants.E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint AddRef(IStreamAdapter* self)
    { 
        return AddRefInternal(self);
    }

    private static uint AddRefInternal(IStreamAdapter* self)
    {
        return (uint)Interlocked.Increment(ref self->_refCount);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint Release(IStreamAdapter* self)
    {
        int count = Interlocked.Decrement(ref self->_refCount);

        if (count == 0)
        {
            if(self->_hStream.IsAllocated )
                self->_hStream.Free();

            NativeMemory.Free(self);
        }

        return (uint)Math.Max(count, 0);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Read(
        IStreamAdapter* self,
        void* pv,
        uint cb,
        uint* pcbRead)
    {
        if (pv == null)
            return Constants.E_POINTER;

        Span<byte> buffer = new(pv, checked((int)cb));

        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        int read = stream.Read(buffer);
        if (pcbRead != null)
            *pcbRead = (uint)read;

        return read == 0
            ? HRESULT.S_FALSE
            : HRESULT.S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Seek(
        IStreamAdapter* self,
        long offset,
        uint origin,
        ulong* newPosition)
    {
        SeekOrigin? seekOrigin = origin switch
        {
            0 => SeekOrigin.Begin,
            1 => SeekOrigin.Current,
            2 => SeekOrigin.End,
            _ => null
        };
        if (seekOrigin == null)
            return Constants.STG_E_INVALIDFUNCTION;

        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        long pos = stream.Seek(
            offset,
            seekOrigin.Value);

        if (newPosition != null)
            *newPosition = (ulong)pos;

        return HRESULT.S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Stat(
        IStreamAdapter* self,
        STATSTG* stat,
        uint flags)
    {
        if (stat == null)
            return Constants.E_POINTER;

        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        *stat = default;

        stat->type = (uint)STGTY.STGTY_STREAM;
        stat->cbSize =
            (ulong)stream.Length;

        return HRESULT.S_OK;
    }

    private static HRESULT NotSupported()
        => Constants.STG_E_INVALIDFUNCTION;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Write(
        IStreamAdapter* self,
        void* pv,
        uint cb,
        uint* pcbWritten)
    {
        if (pv == null)
            return Constants.E_POINTER;

        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        if (!stream.CanWrite)
            return Constants.STG_E_INVALIDFUNCTION;

        ReadOnlySpan<byte> span = new(
            pv,
            checked((int)cb));

        stream.Write(span);

        if (pcbWritten != null)
            *pcbWritten = cb;

        return HRESULT.S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT SetSize(
        IStreamAdapter* self,
        ulong size)
    {
        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        if (!stream.CanWrite)
            return Constants.STG_E_INVALIDFUNCTION;

        stream.SetLength((long)size);

        return HRESULT.S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT CopyTo(
        IStreamAdapter* self,
        IStream* destination,
        ulong cb,
        ulong* pcbRead,
        ulong* pcbWritten)
    {
        if (destination == null)
            return Constants.E_POINTER;

        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        const int BufferSize = 65536;

        Span<byte> buffer = stackalloc byte[BufferSize];

        ulong totalRead = 0;
        ulong totalWritten = 0;

        while (totalRead < cb)
        {
            int request = (int)Math.Min(
                (ulong)buffer.Length,
                cb - totalRead);

            var buf = buffer.Slice(0, request);

            int read = stream.Read(buf);

            if (read == 0)
                break;

            fixed (byte* p = buffer)
            {
                uint written;

                destination->Write(
                    p,
                    (uint)read,
                    &written)
                    .ThrowIfFailed();

                totalWritten += written;
            }

            totalRead += (uint)read;
        }

        if (pcbRead != null)
            *pcbRead = totalRead;

        if (pcbWritten != null)
            *pcbWritten = totalWritten;

        return HRESULT.S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Commit(
        IStreamAdapter* self,
        uint flags)
    {
        var stream = self->CSStream;
        if (stream == null)
            return Constants.E_FAIL;

        stream.Flush();

        return HRESULT.S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Revert(
        IStreamAdapter* self)
        => Constants.STG_E_INVALIDFUNCTION;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT LockRegion(
        IStreamAdapter* self,
        ulong offset,
        ulong cb,
        uint type)
        => Constants.STG_E_INVALIDFUNCTION;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT UnlockRegion(
        IStreamAdapter* self,
        ulong offset,
        ulong cb,
        uint type)
        => Constants.STG_E_INVALIDFUNCTION;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static HRESULT Clone(
        IStreamAdapter* self,
        IStream** result)
        => Constants.STG_E_INVALIDFUNCTION;

    public unsafe static implicit operator IStream*(IStreamAdapter adapter)
        => adapter.IStreamPtr;
}