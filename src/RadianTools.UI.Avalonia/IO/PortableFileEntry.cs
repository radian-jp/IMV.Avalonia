namespace RadianTools.UI.IO;

/// <summary>
/// スマートフォンなどの機器の中にあるファイル。途中の位置から読めないため、開くときに全体をメモリに読み込む
/// </summary>
public sealed class PortableFileEntry : IFileEntry
{
    private readonly PortableItem _item;

    /// <summary>ヘッダーを調べた後に展開する場合など、続けて開いたときに、機器から読み込み直さないようにする</summary>
    private readonly WeakReference<byte[]> _data = new([]);

    internal PortableFileEntry(string path, PortableItem item)
    {
        _item = item;
        LogicalPath = path;
        DisplayName = Path.GetFileName(path);
    }

    public string DisplayName { get; }

    /// <summary>「PC\機器の名前\…」の形のパス。<see cref="PortableDevices"/> を参照</summary>
    public string LogicalPath { get; }

    public long Length => _item.Length;

    public DateTime LastWriteTimeUtc => _item.LastWriteTimeUtc;

    public async Task<Stream> OpenReadAsync(CancellationToken token = default)
    {
        if (!_data.TryGetTarget(out var data) || data.Length == 0)
        {
            data = await PortableDevices.ReadAsync(_item, token).ConfigureAwait(false);
            _data.SetTarget(data);
        }
        return new MemoryStream(data, writable: false);
    }
}
