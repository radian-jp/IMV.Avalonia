using RadianTools.UI.IO;
using System.Collections.Concurrent;
using System.Text;

namespace RadianTools.UI.Tests;

/// <summary>機器の代わりに、メモリ上のファイルを返す。識別子には、パスを使う</summary>
internal sealed class FakePortableShell : IPortableShell
{
    private readonly Dictionary<string, (PortableItem Item, byte[] Data)> _items = [];

    /// <summary>行われた読み込み（「一覧 パス」「読込 パス」など）</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>取り外した状態にする</summary>
    public bool Disconnected { get; set; }

    /// <summary>つなぎ直すと変わる識別子。古い識別子では読めない</summary>
    public int Connection { get; set; }

    public int MaxConcurrency;
    private int _concurrency;

    public void Add(string path, byte[]? data = null)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } parent && !_items.ContainsKey(parent))
            Add(parent);
        _items[path] = (new PortableItem(
            Path.GetFileName(path), data == null, data?.Length ?? 0, new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc), []), data ?? []);
    }

    private PortableItem ToItem(string path) => _items[path].Item with { Id = Encoding.UTF8.GetBytes($"{Connection}|{path}") };

    private string ToPath(PortableItem item)
    {
        var id = Encoding.UTF8.GetString(item.Id).Split('|');
        if (Disconnected || id[0] != Connection.ToString())
            throw new IOException("取り外されました");
        return id[1];
    }

    private T Run<T>(string call, Func<T> func)
    {
        Calls.Enqueue(call);
        MaxConcurrency = Math.Max(MaxConcurrency, Interlocked.Increment(ref _concurrency));
        try
        {
            Thread.Sleep(1);
            return func();
        }
        finally
        {
            Interlocked.Decrement(ref _concurrency);
        }
    }

    public IReadOnlyList<PortableItem> GetDevices(CancellationToken token)
        => Run("機器", () => Disconnected ? [] : _items.Keys.Where(x => !x.Contains('\\')).Select(ToItem).ToArray());

    public IReadOnlyList<PortableItem> GetChildren(PortableItem folder, bool foldersOnly, CancellationToken token)
        => Run($"一覧 {folder.Name}", () =>
        {
            var path = ToPath(folder);
            return _items.Keys
                .Where(x => Path.GetDirectoryName(x) == path && (!foldersOnly || _items[x].Item.IsFolder))
                .Select(ToItem)
                .ToArray();
        });

    /// <summary><see cref="FindFile"/> の途中で行う処理</summary>
    public Action<CancellationToken>? Finding { get; set; }

    public PortableItem? FindFile(PortableItem folder, Func<string, bool> isMatch, int maxCount, CancellationToken token)
        => Run($"検索 {folder.Name}", () =>
        {
            var path = ToPath(folder);
            Finding?.Invoke(token);
            return _items.Keys
                .Where(x => Path.GetDirectoryName(x) == path)
                .Take(maxCount)
                .Where(x => !_items[x].Item.IsFolder && isMatch(Path.GetFileName(x)))
                .Select(ToItem)
                .FirstOrDefault();
        });

    public byte[] Read(PortableItem file, CancellationToken token)
        => Run($"読込 {file.Name}", () => _items[ToPath(file)].Data);
}
