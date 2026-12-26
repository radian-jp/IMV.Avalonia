using Avalonia.Threading;
using RadianTools.UI.Common;
using RadianTools.UI.Interop;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Windows;

/// <summary>
/// ドライブを表すフォルダアイテムクラス。ドライブの情報は .NET の <see cref="DriveInfo"/> から、アイコンはシェルから取得する。
/// </summary>
internal sealed class WindowsDriveItem : IFolderItem, INotifyPropertyChanged
{
    // 応答しないネットワークドライブがあっても、フォルダの列挙を妨げないよう、専用のスレッドで取得する
    private static readonly Lazy<STAThreadPool> _iconThread = new(() => new STAThreadPool(threadCount: 1));
    private static readonly Lazy<AvaloniaShellIconCache> _iconFactory = new(() => new AvaloniaShellIconCache(Constants.SHIL_SMALL));

    /// <summary>配下のフォルダを列挙するための PIDL。ドライブへのアクセスを伴うため、必要になるまで作成しない</summary>
    private readonly Lazy<SafePIDL> _pidl;

    private object? _icon;
    private bool _iconRequested;

    /// <param name="drive">ドライブ情報</param>
    public WindowsDriveItem(DriveInfo drive)
    {
        FilePath = drive.Name;
        DisplayName = GetDisplayName(drive);
        _pidl = new(() => SafePIDL.FromFilePath(FilePath));
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc/>
    public IFolderItem? Parent => null;

    /// <inheritdoc/>
    public string FilePath { get; }

    /// <inheritdoc/>
    public string TreePath => DisplayName;

    /// <inheritdoc/>
    public string DisplayName { get; }

    /// <inheritdoc/>
    public bool IsFolder => true;

    /// <inheritdoc/>
    /// <remarks>ドライブへのアクセスを避けるため、中身は展開するときに調べる</remarks>
    public bool HasSubFolder => true;

    /// <inheritdoc/>
    public bool IsDummy => false;

    /// <inheritdoc/>
    /// <remarks>取得が終わるまでは null を返し、終わると <see cref="PropertyChanged"/> で通知する</remarks>
    public object? Icon
    {
        get
        {
            if (!_iconRequested)
            {
                _iconRequested = true;
                _ = LoadIconAsync();
            }
            return _icon;
        }
    }

    /// <inheritdoc/>
    public IEnumerable<IFolderItem> EnumFolders() => Enumerate(p => p.EnumFolders());

    /// <inheritdoc/>
    public Task<IReadOnlyList<IFolderItem>> EnumFoldersAsync(CancellationToken token)
        => SafePIDL.RunSTA<IReadOnlyList<IFolderItem>>(ct => Enumerate(p => p.EnumFolders(ct)).ToArray(), token);

    /// <inheritdoc/>
    public IEnumerable<IFolderItem> EnumFiles() => Enumerate(p => p.EnumFiles());

    /// <inheritdoc/>
    public IEnumerable<IFolderItem> EnumAllChilds() => Enumerate(p => p.EnumAllChilds());

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_pidl.IsValueCreated)
            _pidl.Value.Dispose();
    }

    private IEnumerable<IFolderItem> Enumerate(Func<SafePIDL, IEnumerable<SafePIDL>> enumerate)
        // 取り外されたドライブの場合は、PIDL を作成できない
        => _pidl.Value.IsNull ? [] : enumerate(_pidl.Value).Select(p => new WindowsFolderItem(this, p));

    private async Task LoadIconAsync()
    {
        var index = await _iconThread.Value.RunAsync(_ => GetIconIndex(FilePath), CancellationToken.None).ConfigureAwait(false);
        if (index is not { } iconIndex)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            _icon = _iconFactory.Value.GetIcon(iconIndex);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        });
    }

    private static unsafe int? GetIconIndex(string path)
    {
        var info = new SHFILEINFOW();
        fixed (char* pPath = path)
        {
            var result = Shell32.SHGetFileInfoW(
                pPath, 0, &info, (uint)Marshal.SizeOf(info), Constants.SHGFI_SMALLICON | Constants.SHGFI_SYSICONINDEX);
            return result == 0 ? null : info.iIcon;
        }
    }

    private static string GetDisplayName(DriveInfo drive)
    {
        var label = GetVolumeLabel(drive);
        if (string.IsNullOrEmpty(label))
        {
            label = drive.DriveType switch
            {
                DriveType.Removable => "リムーバブル ディスク",
                DriveType.Network => "ネットワーク ドライブ",
                DriveType.CDRom => "CD/DVD ドライブ",
                _ => "ローカル ディスク"
            };
        }

        return $"{label} ({drive.Name.TrimEnd(Path.DirectorySeparatorChar)})";
    }

    private static string? GetVolumeLabel(DriveInfo drive)
    {
        // 切断中のネットワークや、回転が止まっているディスクは、応答を長く待つことがあるため調べない
        if (drive.DriveType is DriveType.Network or DriveType.CDRom)
            return null;

        try
        {
            return drive.VolumeLabel;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // メディアが入っていない場合など
            return null;
        }
    }
}
