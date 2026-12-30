using RadianTools.UI.IO;
using RadianTools.UI.Windows.Interop;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Windows;

/// <summary>
/// エクスプローラーと同じシェルの機能で、スマートフォンなどの機器（MTP）の中身を読む。STA のスレッドから呼び出すこと
/// </summary>
internal sealed unsafe class PortableShell : IPortableShell
{
    /// <summary>機器のパスに含まれる、ポータブルデバイスを表す識別子</summary>
    private static readonly string DeviceInterface = Guids.GUID_DEVINTERFACE_WPD.ToString("B");

    /// <summary>一度に読み込む大きさ。この間隔でキャンセルを確認する</summary>
    private const int ReadSize = 1024 * 1024;

    public IReadOnlyList<PortableItem> GetDevices(CancellationToken token)
    {
        using var computer = WindowsFolderItemFactory.GetKnownFolderPIDL(ref Guids.FOLDERID_ComputerFolder);
        if (computer.IsNull)
            return [];

        var devices = new List<PortableItem>();
        Enumerate(computer.Value, SHCONTF.SHCONTF_FOLDERS, token, (_, _, pidl) =>
        {
            // ドライブを調べると時間がかかることがあるため、パスだけで見分ける
            if (GetParsingName(pidl)?.Contains(DeviceInterface, StringComparison.OrdinalIgnoreCase) == true
                && GetDisplayName(pidl) is { Length: > 0 } name)
                devices.Add(new PortableItem(name, true, 0, default, ToBytes(pidl), GetIconIndex(pidl)));
            return true;
        });
        return devices;
    }

    public IReadOnlyList<PortableItem> GetChildren(PortableItem folder, bool foldersOnly, CancellationToken token)
    {
        var items = new List<PortableItem>();
        var flags = SHCONTF.SHCONTF_FOLDERS | (foldersOnly ? 0 : SHCONTF.SHCONTF_NONFOLDERS);
        fixed (byte* pFolder = folder.Id)
        {
            Enumerate((ITEMIDLIST*)pFolder, flags, token, (shellFolder, child, pidl) =>
            {
                if (Create((IShellFolder*)shellFolder, child, pidl) is { } item)
                    items.Add(item);
                return true;
            });
        }
        return items;
    }

    public PortableItem? FindFile(PortableItem folder, Func<string, bool> isMatch, int maxCount, CancellationToken token)
    {
        PortableItem? found = null;
        var count = 0;
        fixed (byte* pFolder = folder.Id)
        {
            Enumerate((ITEMIDLIST*)pFolder, SHCONTF.SHCONTF_FOLDERS | SHCONTF.SHCONTF_NONFOLDERS, token, (shellFolder, child, pidl) =>
            {
                if (Create((IShellFolder*)shellFolder, child, pidl, filesOnly: true) is { } item && isMatch(item.Name))
                    found = item;
                return found == null && ++count < maxCount;
            });
        }
        return found;
    }

    public byte[] Read(PortableItem file, CancellationToken token)
    {
        using var item = new ComPtr<IShellItem2>();
        using var stream = new ComPtr<IStream>();
        var itemId = IShellItem2.IID;
        var streamId = IStream.IID;
        var handler = Guids.BHID_Stream;
        fixed (byte* pidl = file.Id)
            ThrowIfFailed(Shell32.SHCreateItemFromIDList((ITEMIDLIST*)pidl, &itemId, (void**)item.Address), file.Name);
        ThrowIfFailed(item.Value->BindToHandler(null, &handler, &streamId, (void**)stream.Address), file.Name);

        // 途中で切れたファイルを表示しないよう、大きさが違う場合は失敗とする
        var data = GC.AllocateUninitializedArray<byte>(checked((int)file.Length));
        fixed (byte* pData = data)
        {
            for (var position = 0; position < data.Length;)
            {
                token.ThrowIfCancellationRequested();
                uint read;
                ThrowIfFailed(stream.Value->Read(pData + position, (uint)Math.Min(ReadSize, data.Length - position), &read), file.Name);
                if (read == 0)
                    throw new EndOfStreamException($"最後まで読み込めませんでした: {file.Name}");
                position += (int)read;
            }
        }
        return data;
    }

    /// <returns>続きを列挙する場合は true</returns>
    private delegate bool ChildAction(IntPtr shellFolder, PIDL child, PIDL absolute);

    private static void Enumerate(PIDL folder, SHCONTF flags, CancellationToken token, ChildAction action)
    {
        using var shellFolder = new ComPtr<IShellFolder>();
        using var enumerator = new ComPtr<IEnumIDList>();
        var id = IShellFolder.IID;
        ThrowIfFailed(Shell32.SHBindToObject(null, folder, null, &id, (void**)shellFolder.Address), "フォルダ");
        ThrowIfFailed(shellFolder.Value->EnumObjects(HWND.Null, flags, enumerator.Address), "フォルダ");
        if (enumerator.IsNull)
            return;

        while (true)
        {
            token.ThrowIfCancellationRequested();
            PIDL child;
            var result = enumerator.Value->Next(1, (ITEMIDLIST**)&child, null);
            ThrowIfFailed(result, "フォルダ");
            if (result.IsNotOK)
                return;

            PIDL absolute = Shell32.ILCombine(folder, child);
            try
            {
                if (!action((IntPtr)shellFolder.Value, child, absolute))
                    return;
            }
            finally
            {
                Marshal.FreeCoTaskMem((IntPtr)absolute);
                Marshal.FreeCoTaskMem((IntPtr)child);
            }
        }
    }

    private static PortableItem? Create(IShellFolder* folder, PIDL child, PIDL absolute, bool filesOnly = false)
    {
        using var item = new ComPtr<IShellItem2>();
        var id = IShellItem2.IID;
        if (Shell32.SHCreateItemWithParent(null, folder, child, &id, (void**)item.Address).Failed)
            return null;

        uint attributes;
        if (item.Value->GetAttributes(Constants.SFGAO_FOLDER | Constants.SFGAO_STREAM, &attributes).Failed)
            return null;

        // STREAM が付いているのは、ZIP のようにファイルをフォルダとして扱うもの
        var isFolder = (attributes & (Constants.SFGAO_FOLDER | Constants.SFGAO_STREAM)) == Constants.SFGAO_FOLDER;
        if (isFolder && filesOnly)
            return null;

        var name = GetFileName(item.Value) ?? GetDisplayName(absolute);
        if (string.IsNullOrEmpty(name))
            return null;
        if (isFolder)
            return new PortableItem(name, true, 0, default, ToBytes(absolute), GetIconIndex(absolute));

        ulong size = 0;
        long time = 0;
        var (sizeKey, timeKey) = (PropertyKeys.PKEY_Size, PropertyKeys.PKEY_DateModified);
        item.Value->GetUInt64(&sizeKey, &size);
        item.Value->GetFileTime(&timeKey, (FILETIME*)&time);
        return new PortableItem(name, false, (long)size, time > 0 ? DateTime.FromFileTimeUtc(time) : default, ToBytes(absolute));
    }

    /// <summary>ファイルの名前。エクスプローラーで拡張子を隠していても、拡張子を含む</summary>
    private static string? GetFileName(IShellItem2* item)
    {
        var key = PropertyKeys.PKEY_FileName;
        char* value;
        return item->GetString(&key, &value).IsOK ? TakeString(value) : null;
    }

    private static string? GetParsingName(PIDL pidl) => GetName(pidl, SIGDN.SIGDN_DESKTOPABSOLUTEPARSING);

    private static string? GetDisplayName(PIDL pidl) => GetName(pidl, SIGDN.SIGDN_NORMALDISPLAY);

    private static string? GetName(PIDL pidl, SIGDN kind)
    {
        char* value;
        return Shell32.SHGetNameFromIDList(pidl, kind, &value).IsOK ? TakeString(value) : null;
    }

    /// <summary>シェルが確保した文字列を取り出し、メモリを解放する</summary>
    private static string? TakeString(char* value)
    {
        var text = Marshal.PtrToStringUni((IntPtr)value);
        Marshal.FreeCoTaskMem((IntPtr)value);
        return text;
    }

    private static int GetIconIndex(PIDL pidl)
    {
        var info = new SHFILEINFOW();
        Shell32.SHGetFileInfoW(
            (char*)(ITEMIDLIST*)pidl, 0, &info, (uint)Marshal.SizeOf(info),
            Constants.SHGFI_PIDL | Constants.SHGFI_SMALLICON | Constants.SHGFI_SYSICONINDEX);
        return info.iIcon;
    }

    private static byte[] ToBytes(PIDL pidl)
        => new ReadOnlySpan<byte>((ITEMIDLIST*)pidl, (int)Shell32.ILGetSize(pidl)).ToArray();

    private static void ThrowIfFailed(HRESULT result, string name)
    {
        if (result.Failed)
            throw new IOException($"機器から読み込めませんでした: {name}（{result}）");
    }
}
