using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Windows.Interop;

/// <summary>
/// 展開すると表示される子フォルダがあるかどうかを調べるクラス。
/// </summary>
/// <remarks>シェルの SFGAO_HASSUBFOLDER は1件に約 1ms かかり、フォルダが多いと列挙の時間のほとんどを占めるため使わない</remarks>
internal static class SubFolderChecker
{
    /// <summary>
    /// ZIP のように、シェルがフォルダとして扱うファイルかどうか（拡張子ごと）。PDF はシェルでは扱われないが、ツリーに表示するため登録しておく
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> _folderExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = true,
    };

    private static readonly EnumerationOptions _options = new()
    {
        AttributesToSkip = FileAttributes.Hidden,
        IgnoreInaccessible = false,
    };

    /// <summary>
    /// 実在するフォルダの直下に、子フォルダ（ZIP なども含む）があるかどうかを調べる。シェルの列挙と同じく、隠しフォルダは数えない。
    /// </summary>
    /// <param name="folderPath">フォルダのパス</param>
    /// <returns>アクセスできない場合は false。中身を独自に表示する特殊なフォルダの可能性がある場合は null</returns>
    public static bool? HasSubFolder(string folderPath)
    {
        try
        {
            var entries = new FileSystemEnumerable<bool>(folderPath, static (ref FileSystemEntry _) => true, _options)
            {
                ShouldIncludePredicate = static (ref FileSystemEntry entry) => entry.IsDirectory || IsFolderFile(ref entry)
            };
            if (entries.Any())
                return true;

            // desktop.ini で中身の表示を変えているフォルダ（Fonts など）には、読み取り専用かシステムの属性が付いている
            return (File.GetAttributes(folderPath) & (FileAttributes.ReadOnly | FileAttributes.System)) != 0 ? null : false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsFolderFile(ref FileSystemEntry entry)
    {
        var extension = Path.GetExtension(entry.FileName);
        if (extension.IsEmpty)
            return false;

        var lookup = _folderExtensions.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(extension, out var isFolder))
            return isFolder;

        // 初めての拡張子の場合だけ、そのファイルの属性をシェルから取得する
        if (GetIsFolder(entry.ToFullPath()) is not { } result)
            return false;

        lookup[extension] = result;
        return result;
    }

    private static unsafe bool? GetIsFolder(string path)
    {
        var info = new SHFILEINFOW { dwAttributes = Constants.SFGAO_FOLDER };
        fixed (char* pPath = path)
        {
            var result = Shell32.SHGetFileInfoW(
                pPath, 0, &info, (uint)Marshal.SizeOf(info), Constants.SHGFI_ATTRIBUTES | Constants.SHGFI_ATTR_SPECIFIED);
            return result == 0 ? null : (info.dwAttributes & Constants.SFGAO_FOLDER) != 0;
        }
    }
}
