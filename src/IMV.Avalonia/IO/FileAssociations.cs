using System.Security;
using IMV.Media;
using Microsoft.Win32;
using RadianTools.UI.Imaging;
using RadianTools.UI.Windows.Interop;

namespace IMV.IO;

/// <summary>
/// ファイルを開くアプリの候補として、IMV を Windows に登録する。今の利用者の分だけを書き、管理者の権限は使わない
/// </summary>
/// <remarks>
/// 既定のアプリは、利用者が Windows の画面で選ぶ。アプリから変えることは、Windows が防いでいる。
/// 登録の状態は設定ファイルには書かず、レジストリから読み取る
/// </remarks>
/// <param name="root">HKEY_CURRENT_USER。テストでは別のキーにする</param>
/// <param name="exePath">登録する IMV.exe のパス</param>
public sealed class FileAssociations(RegistryKey root, string exePath)
{
    /// <summary>拡張子の前に付けて、IMV で開くファイルの種類の名前（ProgID）にする</summary>
    private const string ProgIdPrefix = "RadianTools.IMV";

    private const string AppName = "RadianTools.IMV";
    private const string ClassesPath = @"Software\Classes";
    private const string CapabilitiesPath = @"Software\RadianTools\IMV\Capabilities";
    private const string RegisteredApplicationsPath = @"Software\RegisteredApplications";

    /// <summary>shlwapi.h の ASSOCF_INIT_IGNOREUNKNOWN。既定のアプリがない場合に、「アプリを選択」の画面の名前を返さないようにする</summary>
    private const uint IgnoreUnknown = 0x400;

    public static FileAssociations Shared { get; } = new(Registry.CurrentUser, Environment.ProcessPath!);

    /// <summary>既定のアプリを選ぶ、Windows の設定の画面</summary>
    public const string SettingsUrl = $"ms-settings:defaultapps?registeredAppUser={AppName}";

    /// <summary>
    /// 登録できる拡張子と種類（拡張子の順）。ZIP は、画像以外のファイルをまとめるためにも広く使われるため、対象にしない
    /// </summary>
    public static IReadOnlyList<(string Extension, string Kind)> Extensions { get; } =
    [
        .. RsImageFactory.Extensions.Select(x => (x, "画像"))
            .Concat(VideoImageFactory.Extensions.Select(x => (x, "動画")))
            .Append((".pdf", "PDF"))
            .OrderBy(x => x.Item1, StringComparer.Ordinal)
    ];

    /// <summary>登録してある IMV.exe のパス。登録していない場合は null</summary>
    public string? RegisteredExePath
    {
        get
        {
            using var key = GetProgIds() is [var progId, ..] ? root.OpenSubKey($@"{ClassesPath}\{progId}\shell\open\command") : null;
            return (key?.GetValue(null) as string)?.Split('"') is [_, var path, ..] ? path : null;
        }
    }

    /// <summary>登録してある拡張子</summary>
    public IReadOnlyCollection<string> GetRegistered()
        => [.. GetProgIds().Select(x => x[ProgIdPrefix.Length..])];

    private string[] GetProgIds()
    {
        using var classes = root.OpenSubKey(ClassesPath);
        return classes?.GetSubKeyNames().Where(x => x.StartsWith(ProgIdPrefix + ".", StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
    }

    /// <summary>
    /// 指定した拡張子だけを登録し、それ以外の登録を消す。
    /// </summary>
    /// <param name="extensions">「.png」などの拡張子。空の場合は、登録をすべて消す</param>
    /// <exception cref="UnauthorizedAccessException">書き込めない場合</exception>
    public void Apply(IReadOnlyCollection<string> extensions)
    {
        try
        {
            foreach (var extension in GetRegistered().Except(extensions, StringComparer.OrdinalIgnoreCase))
                Remove(extension);

            if (extensions.Count == 0)
            {
                RemoveApp();
                return;
            }

            foreach (var extension in extensions)
                Add(extension);
            AddApp(extensions);
        }
        catch (SecurityException ex)
        {
            throw new UnauthorizedAccessException(ex.Message, ex);
        }
        finally
        {
            unsafe
            {
                Shell32.SHChangeNotify((int)Constants.SHCNE_ASSOCCHANGED, Constants.SHCNF_IDLIST, null, null);
            }
        }
    }

    /// <summary>
    /// IMV.exe が移されて、登録した場所になくなっている場合に、今の場所で登録し直す。別の場所にも残っている場合は変えない。
    /// </summary>
    public void Repair()
    {
        if (RegisteredExePath is { } path && !File.Exists(path))
            Apply(GetRegistered());
    }

    private void Add(string extension)
    {
        var progId = ProgIdPrefix + extension;
        using (var key = root.CreateSubKey($@"{ClassesPath}\{progId}"))
        {
            // 既定のアプリにした場合に、エクスプローラーの「種類」に表示される
            key.SetValue(null, $"{extension[1..].ToUpperInvariant()} ファイル");
            SetDefault(key, "DefaultIcon", $"\"{exePath}\",0");
            SetDefault(key, @"shell\open\command", $"\"{exePath}\" \"%1\"");
        }

        using var candidates = root.CreateSubKey($@"{ClassesPath}\{extension}\OpenWithProgids");
        candidates.SetValue(progId, "");
    }

    private void Remove(string extension)
    {
        var progId = ProgIdPrefix + extension;
        root.DeleteSubKeyTree($@"{ClassesPath}\{progId}", throwOnMissingSubKey: false);

        using (var candidates = root.OpenSubKey($@"{ClassesPath}\{extension}\OpenWithProgids", writable: true))
            candidates?.DeleteValue(progId, throwOnMissingValue: false);
        DeleteIfEmpty($@"{ClassesPath}\{extension}\OpenWithProgids");
        DeleteIfEmpty($@"{ClassesPath}\{extension}");
    }

    private void AddApp(IEnumerable<string> extensions)
    {
        using (var key = root.CreateSubKey(CapabilitiesPath))
        {
            key.SetValue("ApplicationName", "IMV");
            key.SetValue("ApplicationDescription", "画像・動画ビューアー");
            key.SetValue("ApplicationIcon", $"\"{exePath}\",0");
            key.DeleteSubKeyTree("FileAssociations", throwOnMissingSubKey: false);
            using var files = key.CreateSubKey("FileAssociations");
            foreach (var extension in extensions)
                files.SetValue(extension, ProgIdPrefix + extension);
        }

        using var apps = root.CreateSubKey(RegisteredApplicationsPath);
        apps.SetValue(AppName, CapabilitiesPath);
    }

    private void RemoveApp()
    {
        using (var apps = root.OpenSubKey(RegisteredApplicationsPath, writable: true))
            apps?.DeleteValue(AppName, throwOnMissingValue: false);

        root.DeleteSubKeyTree(CapabilitiesPath, throwOnMissingSubKey: false);
        DeleteIfEmpty(@"Software\RadianTools\IMV");
        DeleteIfEmpty(@"Software\RadianTools");
    }

    private static void SetDefault(RegistryKey parent, string path, string value)
    {
        using var key = parent.CreateSubKey(path);
        key.SetValue(null, value);
    }

    /// <summary>ほかのアプリなどが使っているキーは残す</summary>
    private void DeleteIfEmpty(string path)
    {
        using (var key = root.OpenSubKey(path))
        {
            if (key == null || key.SubKeyCount > 0 || key.ValueCount > 0)
                return;
        }
        root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    /// <summary>
    /// 今の既定のアプリの名前を取得する。
    /// </summary>
    /// <returns>決まっていない場合は空</returns>
    public static unsafe string GetDefaultApp(string extension)
    {
        const int Capacity = 512;
        var buffer = stackalloc char[Capacity];
        var length = (uint)Capacity;
        fixed (char* name = extension)
        {
            var result = Shlwapi.AssocQueryStringW(IgnoreUnknown, ASSOCSTR.ASSOCSTR_FRIENDLYAPPNAME, name, null, buffer, &length);
            return result == 0 ? new string(buffer) : "";
        }
    }
}
