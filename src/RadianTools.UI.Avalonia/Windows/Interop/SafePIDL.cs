namespace RadianTools.UI.Windows.Interop;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public struct PIDL
{
    public static readonly PIDL Null = new PIDL(IntPtr.Zero);

    public PIDL(IntPtr value) => _value = value;
    public unsafe PIDL(ITEMIDLIST* value) => _value = (IntPtr)value;

    public unsafe ITEMIDLIST* Value => (ITEMIDLIST*)_value;
    private IntPtr _value;

    public unsafe ITEMIDLIST** Address => (ITEMIDLIST**)Unsafe.AsPointer(ref _value);

    public static unsafe implicit operator ITEMIDLIST*(PIDL pidl) => pidl.Value;
    public static unsafe implicit operator IntPtr(PIDL pidl) => (IntPtr)pidl.Value;
    public static implicit operator PIDL(IntPtr pidl) => new PIDL(pidl);
    public static unsafe implicit operator PIDL(ITEMIDLIST* pidl) => new PIDL(pidl);
}

public class SafePIDL : IDisposable, IEquatable<SafePIDL>
{
    private IntPtr _Value;
    private bool _mustNotFree;
    private Guid? _KnownFolderId;
    private int? _cachedHashCode;
    private static readonly STAThreadPool _staPool = new STAThreadPool(threadCount: 2);

    public string FilePath { get; }
    public string DisplayName { get; }
    public bool IsFolder { get; }
    public bool HasSubFolder { get; }
    public int IconIndex { get; }

    public Guid KnownFolderId
    {
        get
        {
            if (_KnownFolderId.HasValue)
                return _KnownFolderId.Value;

            _KnownFolderId = Guid.Empty;
            if (IsNull)
            {
                return _KnownFolderId.Value;
            }

            unsafe
            {
                using var pFolderManager = ComFactory.Create<IKnownFolderManager>(in Guids.CLSID_KnownFolderManager);
                ComPtr<IKnownFolder> pKnownFolder = new ();
                if (pFolderManager.Value->FindFolderFromIDList((ITEMIDLIST*)_Value, pKnownFolder.Address).IsNotOK)
                    return _KnownFolderId.Value;

                using(pKnownFolder)
                {
                    Guid folderId;
                    pKnownFolder.Value->GetId(&folderId);
                    _KnownFolderId = folderId;
                    return _KnownFolderId.Value;
                }
            }
        }
    }

    public bool IsKnownFolder
        => KnownFolderId != Guid.Empty;

    private SafePIDL(PIDL pidl, bool mustNotFree)
    {
        _Value = pidl;
        _mustNotFree = mustNotFree;
        FilePath = GetFilePath();
        DisplayName = string.Empty;

        if (IsNull)
        {
            return;
        }

        var fileInfo = GetFileInfo(
            Constants.SFGAO_FOLDER | Constants.SFGAO_FILESYSTEM | Constants.SFGAO_STREAM,
            Constants.SHGFI_DISPLAYNAME |
            Constants.SHGFI_SMALLICON |
            Constants.SHGFI_SYSICONINDEX |
            Constants.SHGFI_ATTR_SPECIFIED |
            Constants.SHGFI_ATTRIBUTES |
            Constants.SHGFI_PIDL
            );
        if (!fileInfo.HasValue)
        {
            return;
        }

        var info = fileInfo.Value;
        DisplayName = ((ReadOnlySpan<char>)info.szDisplayName).NativeString();
        IconIndex = fileInfo.Value.iIcon;
        IsFolder = (fileInfo.Value.dwAttributes & Constants.SFGAO_FOLDER) != 0;
        HasSubFolder = IsFolder && GetHasSubFolder(fileInfo.Value.dwAttributes);
    }

    private bool GetHasSubFolder(uint attributes)
    {
        // STREAM が付いているのは、ZIP のようにファイルをフォルダとして扱うもの
        const uint mask = Constants.SFGAO_FILESYSTEM | Constants.SFGAO_STREAM;
        if ((attributes & mask) == Constants.SFGAO_FILESYSTEM && SubFolderChecker.HasSubFolder(FilePath) is { } result)
            return result;

        // 仮想フォルダなどは、時間がかかるがシェルで調べる
        var info = GetFileInfo(
            Constants.SFGAO_HASSUBFOLDER,
            Constants.SHGFI_ATTR_SPECIFIED | Constants.SHGFI_ATTRIBUTES | Constants.SHGFI_PIDL);
        return info is { } x && (x.dwAttributes & Constants.SFGAO_HASSUBFOLDER) != 0;
    }

    public static SafePIDL Create(PIDL pidl)
        => new SafePIDL(pidl, mustNotFree: false);

    public static SafePIDL FromStatic(PIDL pidl)
        => new SafePIDL(pidl, mustNotFree: true);

    protected virtual void Dispose(bool disposing)
    {
        var p = Interlocked.Exchange(ref _Value, IntPtr.Zero);

        if (!_mustNotFree && p != IntPtr.Zero)
            Marshal.FreeCoTaskMem(p);
    }

    ~SafePIDL()
        => Dispose(disposing: false);

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    public PIDL Value => (PIDL)_Value;

    public static implicit operator PIDL(SafePIDL p)
        => p.Value;

    public static SafePIDL Null { get; } = FromStatic(PIDL.Null);

    public bool IsNull
        => _Value == IntPtr.Zero;

    public SHFILEINFOW? GetFileInfo(uint attrFlags, uint getFlags)
    {
        var fileInfo = new SHFILEINFOW();
        fileInfo.dwAttributes = attrFlags;
        unsafe
        {
            var result = Shell32.SHGetFileInfoW((char*)_Value, 0, &fileInfo, (uint)Marshal.SizeOf(fileInfo), (uint)getFlags);
            return result == 0 ? null : fileInfo;
        }
    }

    /// <summary>
    /// 直下のフォルダを列挙する。シェルがフォルダとして扱う ZIP などと、PDF も含む。
    /// </summary>
    public IEnumerable<SafePIDL> EnumFolders(CancellationToken? token = null)
        => InternalEnumChildsAsync(SHCONTF.SHCONTF_FOLDERS, token).Concat(EnumPdfFiles(token));

    private IEnumerable<SafePIDL> EnumPdfFiles(CancellationToken? token)
    {
        foreach (var path in GetPdfFiles(FilePath))
        {
            if (token?.IsCancellationRequested == true)
                yield break;

            var pidl = FromFilePath(path);
            if (!pidl.IsNull)
                yield return pidl;
        }

        static string[] GetPdfFiles(string folder)
        {
            try
            {
                // 仮想フォルダや ZIP の中の場合は、実在するフォルダではない
                return Path.IsPathFullyQualified(folder) && Directory.Exists(folder)
                    ? Directory.GetFiles(folder, "*.pdf", new EnumerationOptions())
                    : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    public IEnumerable<SafePIDL> EnumFiles(CancellationToken? token = null)
        => InternalEnumChildsAsync(SHCONTF.SHCONTF_NONFOLDERS, token);

    public IEnumerable<SafePIDL> EnumAllChilds(CancellationToken? token = null)
        => InternalEnumChildsAsync(SHCONTF.SHCONTF_FOLDERS | SHCONTF.SHCONTF_NONFOLDERS, token);

    public Task<IEnumerable<SafePIDL>> EnumFoldersAsync(CancellationToken token)
        => RunSTA<IEnumerable<SafePIDL>>(ct => EnumFolders(ct).ToArray(), token);

    public Task<IEnumerable<SafePIDL>> EnumFilesAsync(CancellationToken token)
        => RunSTA<IEnumerable<SafePIDL>>(ct => EnumFiles(ct).ToArray(), token);

    public Task<IEnumerable<SafePIDL>> EnumAllChildsAsync(CancellationToken token)
        => RunSTA<IEnumerable<SafePIDL>>(ct => EnumAllChilds(ct).ToArray(), token);

    private IEnumerable<SafePIDL> InternalEnumChildsAsync(SHCONTF flags, CancellationToken? token)
    {
        using var shellFolder = CreateShellFolder();
        if (shellFolder.IsNull)
            yield break;

        using var enumIDList = EnumShellObjects(shellFolder, flags);
        if (enumIDList.IsNull)
            yield break;

        while (token?.IsCancellationRequested != true && NextIDList(enumIDList, this, out var childPidl))
        {
            yield return childPidl;
        }
    }

    public static SafePIDL FromFilePath(string filePath)
    {
        unsafe
        {
            fixed(char* pFilePath = filePath)
            {
                return Create(Shell32.ILCreateFromPathW(pFilePath));
            }
        }
    }

    public bool Equals(SafePIDL? other)
    {
        if (other is null || IsNull || other.IsNull)
            return false;

        unsafe
        {
            return Shell32.ILIsEqual(Value, other.Value);
        }
    }

    public override int GetHashCode()
    {
        if (_cachedHashCode.HasValue)
            return _cachedHashCode.Value;

        if (IsNull)
        {
            _cachedHashCode = 0;
            return 0;
        }

        unsafe
        {
            var size = Shell32.ILGetSize(Value);
            if (size <= 0)
            {
                _cachedHashCode = 0;
                return 0;
            }

            byte* ptr = (byte*)_Value;
            int hash = 17;
            for (int i = 0; i < size; i++)
            {
                hash = hash * 31 ^ ptr[i];
            }

            _cachedHashCode = hash;
            return hash;
        }
    }

    private static ComPtr<IEnumIDList> EnumShellObjects(ComPtr<IShellFolder> pShellFolder, SHCONTF flags)
    {
        unsafe
        {
            ComPtr<IEnumIDList> pEnumIDList = new ();
            if (pShellFolder.Value->EnumObjects(HWND.Null, flags, pEnumIDList.Address).IsNotOK)
                return ComPtr<IEnumIDList>.Null;

            return pEnumIDList;
        }
    }

    private static bool NextIDList(ComPtr<IEnumIDList> pEnumIDList, SafePIDL parent, out SafePIDL pidl)
    {
        unsafe
        {
            PIDL childPidl;
            if (pEnumIDList.Value->Next(1, (ITEMIDLIST**)&childPidl, null).IsNotOK)
            {
                pidl = Null;
                return false;
            }

            pidl = Combine(parent, childPidl);
            Marshal.FreeCoTaskMem((IntPtr)childPidl);
            return true;
        }
    }

    private string GetFilePath()
    {
        unsafe
        {
            var pPath = stackalloc char[Constants.MAX_PATH];
            if (Shell32.SHGetPathFromIDListEx(
                Value,
                pPath,
                Constants.MAX_PATH,
                GPFIDL.GPFIDL_DEFAULT))
            {
                return new Span<char>(pPath, Constants.MAX_PATH).NativeString();
            }

            // ファイルシステムでない場合（ZIP内など）
            char* pName;
            if (Shell32.SHGetNameFromIDList(
                Value,
                SIGDN.SIGDN_DESKTOPABSOLUTEPARSING,
                &pName).IsOK)
            {
                try
                {
                    return Marshal.PtrToStringUni((IntPtr)pName) ?? "";
                }
                finally
                {
                    Marshal.FreeCoTaskMem((IntPtr)pName);
                }
            }

            return "";

        }
    }

    private ComPtr<IShellFolder> CreateShellFolder()
    {
        var iid = IShellFolder.IID;
        unsafe
        {
            ComPtr<IShellFolder> shell = new();
            if (Shell32.SHBindToObject(null, Value, null, &iid, (void**)shell.Address).IsNotOK)
                return ComPtr<IShellFolder>.Null;

            return shell;
        }
    }

    private static SafePIDL Combine(PIDL pidl1, PIDL pidl2)
    {
        unsafe
        {
            return Create(Shell32.ILCombine(pidl1, pidl2));
        }
    }

    public static Task<T> RunSTA<T>(Func<CancellationToken, T> func, CancellationToken token)
        => _staPool.RunAsync(func, token);
}