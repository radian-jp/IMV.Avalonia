namespace RadianTools.UI.Windows;

using RadianTools.UI.Common;
using RadianTools.UI.Windows.Interop;

/// <summary>
/// WindowsシェルのPIDL（項目識別子リスト）を保持し、フォルダ情報を抽象化するアイテムクラス。
/// </summary>
public class WindowsFolderItem : IFolderItem
{
    // <inheritdoc />
    public IFolderItem? Parent { get; }

    // <inheritdoc />
    public string TreePath { get; }

    /// <summary>
    /// フォルダのPIDL
    /// </summary>
    private readonly SafePIDL _pidl;

    // アイコンの重複生成を防ぐためのキャッシュ
    private static readonly Lazy<AvaloniaShellIconCache> _iconFactory = new(() => new AvaloniaShellIconCache(Constants.SHIL_SMALL));

    /// <summary>
    /// 遅延読み込み用などの「ダミーアイテム」を生成するためのプライベートコンストラクタ。
    /// </summary>
    internal WindowsFolderItem()
    {
        IsDummy = true;
        _pidl = SafePIDL.Null;
        TreePath = "";
    }

    /// <summary>
    /// 指定されたPIDLからフォルダアイテムを生成します。
    /// </summary>
    /// <param name="parent">親フォルダアイテム。</param>
    /// <param name="pidl">WindowsシェルのPIDL。</param>
    internal WindowsFolderItem(IFolderItem? parent, SafePIDL pidl)
    {
        IsDummy = false;
        _pidl = pidl;
        Parent = parent;
        TreePath = this.MakeTreePath(parent);
        _hasIcon = !pidl.IsNull;
    }

    // <inheritdoc />
    public string FilePath => IsDummy ? "" : _pidl.FilePath;

    // <inheritdoc />
    public string DisplayName => IsDummy ? "読み込み中…" : _pidl.DisplayName;

    // <inheritdoc />
    public bool IsFolder => IsDummy ? false : _pidl.IsFolder;

    // <inheritdoc />
    public bool HasSubFolder => IsDummy ? false : _pidl.HasSubFolder;

    // <inheritdoc />
    /// <remarks>別スレッドでもアイテムを生成できるよう、アイコンは表示するときに UI スレッドで取得する</remarks>
    public object? Icon => _hasIcon ? _icon ??= _iconFactory.Value.GetIcon(_pidl.IconIndex) : null;
    private object? _icon;
    private readonly bool _hasIcon;

    // <inheritdoc />
    public bool IsDummy { get; }

    // <inheritdoc />
    public IEnumerable<IFolderItem> EnumFolders()
        => _pidl.EnumFolders().Select(p => new WindowsFolderItem(this, p));

    // <inheritdoc />
    public async Task<IReadOnlyList<IFolderItem>> EnumFoldersAsync(CancellationToken token)
    {
        var pidls = await _pidl.EnumFoldersAsync(token).ConfigureAwait(false);
        return pidls.Select(p => new WindowsFolderItem(this, p)).ToArray();
    }

    // <inheritdoc />
    public IEnumerable<IFolderItem> EnumFiles()
        => _pidl.EnumFiles().Select(p => new WindowsFolderItem(this, p));

    // <inheritdoc />
    public IEnumerable<IFolderItem> EnumAllChilds()
        => _pidl.EnumAllChilds().Select(p => new WindowsFolderItem(this, p));

    // <inheritdoc />
    public void Dispose() => _pidl.Dispose();
}