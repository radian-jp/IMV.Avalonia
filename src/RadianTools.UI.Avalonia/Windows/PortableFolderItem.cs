using RadianTools.UI.Common;
using RadianTools.UI.IO;
using RadianTools.UI.Windows.Interop;

namespace RadianTools.UI.Windows;

/// <summary>
/// スマートフォンなどの機器と、その中のフォルダを表すフォルダアイテムクラス。
/// </summary>
internal sealed class PortableFolderItem : IFolderItem
{
    private static readonly Lazy<AvaloniaShellIconCache> _iconFactory = new(() => new AvaloniaShellIconCache(Constants.SHIL_SMALL));

    private readonly PortableItem _item;

    public PortableFolderItem(IFolderItem? parent, string path, PortableItem item)
    {
        _item = item;
        Parent = parent;
        FilePath = path;
        TreePath = this.MakeTreePath(parent);
    }

    /// <inheritdoc/>
    public IFolderItem? Parent { get; }

    /// <inheritdoc/>
    /// <remarks>「PC\機器の名前\…」の形のパス。<see cref="PortableDevices"/> を参照</remarks>
    public string FilePath { get; }

    /// <inheritdoc/>
    public string TreePath { get; }

    /// <inheritdoc/>
    public string DisplayName => _item.Name;

    /// <inheritdoc/>
    public bool IsFolder => true;

    /// <inheritdoc/>
    /// <remarks>機器とのやり取りを減らすため、中身は展開するときに調べる</remarks>
    public bool HasSubFolder => true;

    /// <inheritdoc/>
    public bool IsDummy => false;

    /// <inheritdoc/>
    public object? Icon => _icon ??= _iconFactory.Value.GetIcon(_item.IconIndex);
    private object? _icon;

    /// <inheritdoc/>
    public IEnumerable<IFolderItem> EnumFolders() => EnumFoldersAsync(default).GetAwaiter().GetResult();

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IFolderItem>> EnumFoldersAsync(CancellationToken token)
    {
        var folders = await PortableDevices.GetFoldersAsync(FilePath, _item, token).ConfigureAwait(false);
        return folders.Select(x => new PortableFolderItem(this, x.Path, x.Item)).ToArray();
    }

    /// <inheritdoc/>
    /// <remarks>ツリーでは使わないため、ファイルは列挙しない</remarks>
    public IEnumerable<IFolderItem> EnumFiles() => [];

    /// <inheritdoc/>
    public IEnumerable<IFolderItem> EnumAllChilds() => EnumFolders();

    /// <inheritdoc/>
    public void Dispose()
    {
    }
}
