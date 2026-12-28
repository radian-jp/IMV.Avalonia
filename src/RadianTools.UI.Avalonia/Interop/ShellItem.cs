using System.Runtime.InteropServices;

namespace RadianTools.UI.Interop;

/// <summary>シェルの項目（<see cref="IShellItem2"/>）を扱うための関数と定数</summary>
internal static unsafe class ShellItem
{
    /// <summary>ファイルの名前。エクスプローラーで拡張子を隠していても、拡張子を含む</summary>
    public static readonly PropertyKey FileName = new("41CF5AE0-F75A-4806-BD87-59C7D9248EB9", 100);
    public static readonly PropertyKey Size = new("B725F130-47EF-101A-A5F1-02608C9EEBAC", 12);
    public static readonly PropertyKey DateModified = new("B725F130-47EF-101A-A5F1-02608C9EEBAC", 14);

    public static readonly Guid BHID_Stream = new("1CEBB3AB-7C10-499A-A417-92CA16C4CB83");

    [DllImport("shell32.dll")]
    public static extern HRESULT SHCreateItemFromIDList(ITEMIDLIST* pidl, Guid* riid, void** item);

    [DllImport("shell32.dll")]
    public static extern HRESULT SHCreateItemWithParent(
        ITEMIDLIST* parentPidl, IShellFolder* parent, ITEMIDLIST* pidl, Guid* riid, void** item);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct PropertyKey(string formatId, uint id)
{
    public readonly Guid FormatId = new(formatId);
    public readonly uint Id = id;
}

/// <summary>シェルの項目の名前や大きさなどを取得するインターフェース。使う関数だけを定義している</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct IShellItem2 : IComObj<IShellItem2>
{
    private readonly void** _pVTable;

    private void* ThisPtr => System.Runtime.CompilerServices.Unsafe.AsPointer(ref this);

    public static Guid IID => new("7E9FB0D3-919F-4307-AB2E-9B1860310C93");

    public HRESULT QueryInterface(Guid* riid, void** ppvObject)
        => ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, HRESULT>)_pVTable[0])(ThisPtr, riid, ppvObject);

    public uint AddRef()
        => ((delegate* unmanaged[Stdcall]<void*, uint>)_pVTable[1])(ThisPtr);

    public uint Release()
        => ((delegate* unmanaged[Stdcall]<void*, uint>)_pVTable[2])(ThisPtr);

    public HRESULT BindToHandler(IBindCtx* pbc, Guid* handlerId, Guid* riid, void** ppv)
        => ((delegate* unmanaged[Stdcall]<void*, IBindCtx*, Guid*, Guid*, void**, HRESULT>)_pVTable[3])(ThisPtr, pbc, handlerId, riid, ppv);

    public HRESULT GetAttributes(uint mask, uint* attributes)
        => ((delegate* unmanaged[Stdcall]<void*, uint, uint*, HRESULT>)_pVTable[6])(ThisPtr, mask, attributes);

    public HRESULT GetFileTime(PropertyKey* key, long* value)
        => ((delegate* unmanaged[Stdcall]<void*, PropertyKey*, long*, HRESULT>)_pVTable[15])(ThisPtr, key, value);

    public HRESULT GetString(PropertyKey* key, char** value)
        => ((delegate* unmanaged[Stdcall]<void*, PropertyKey*, char**, HRESULT>)_pVTable[17])(ThisPtr, key, value);

    public HRESULT GetUInt64(PropertyKey* key, ulong* value)
        => ((delegate* unmanaged[Stdcall]<void*, PropertyKey*, ulong*, HRESULT>)_pVTable[19])(ThisPtr, key, value);
}
