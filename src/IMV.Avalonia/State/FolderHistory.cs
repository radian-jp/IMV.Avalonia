using System.Collections.ObjectModel;

namespace IMV.State;

/// <summary>
/// 履歴に残すフォルダ
/// </summary>
/// <param name="Folder">フォルダのパス（ZIP、PDF、複数ページのTIFFも可）</param>
/// <param name="TreePath">「ごみ箱」などの仮想フォルダの場合はツリーパス。それ以外は null</param>
public sealed record FolderHistoryEntry(string Folder, string? TreePath = null);

/// <summary>
/// 移動してきたフォルダの履歴。
/// 「戻る」「進む」でたどる順番と、アドレス欄に一覧表示する最近のフォルダを管理する。
/// </summary>
public class FolderHistory
{
    /// <summary>移動した順のフォルダ</summary>
    private readonly List<FolderHistoryEntry> _entries = new();

    /// <summary><see cref="_entries"/> 内の現在位置</summary>
    private int _position = -1;

    private readonly ObservableCollection<string> _recent = new();

    private int _maxCount = 20;

    public FolderHistory()
    {
        Recent = new ReadOnlyObservableCollection<string>(_recent);
    }

    /// <summary>履歴の最大件数（1以上）</summary>
    public int MaxCount
    {
        get => _maxCount;
        set
        {
            _maxCount = Math.Max(1, value);
            Trim();
        }
    }

    /// <summary>最近開いたフォルダ。新しい順で重複なし。仮想フォルダは含まない</summary>
    public ReadOnlyObservableCollection<string> Recent { get; }

    /// <summary>「戻る」で移動するフォルダ。なければ null</summary>
    public FolderHistoryEntry? Previous => _entries.ElementAtOrDefault(_position - 1);

    /// <summary>「進む」で移動するフォルダ。なければ null</summary>
    public FolderHistoryEntry? Next => _entries.ElementAtOrDefault(_position + 1);

    /// <summary>
    /// 保存しておいた最近のフォルダを読み込む。「戻る」「進む」の履歴には影響しない。
    /// </summary>
    /// <param name="folders">新しい順のフォルダ</param>
    public void LoadRecent(IEnumerable<string> folders)
    {
        _recent.Clear();
        foreach (var folder in folders
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(_maxCount))
        {
            _recent.Add(folder);
        }
    }

    /// <summary>
    /// 新しく開いたフォルダを追加する。現在位置より先の履歴は破棄する。
    /// </summary>
    public void Visit(FolderHistoryEntry entry)
    {
        if (entry.TreePath == null)
            AddRecent(entry.Folder);

        if (_position >= 0 && IsSameFolder(_entries[_position].Folder, entry.Folder))
            return;

        _entries.RemoveRange(_position + 1, _entries.Count - _position - 1);
        _entries.Add(entry);
        _position = _entries.Count - 1;
        Trim();
    }

    /// <summary>
    /// 「戻る」「進む」で開いたフォルダを現在位置にする。
    /// </summary>
    /// <param name="entry"><see cref="Previous"/> または <see cref="Next"/> で得たもの</param>
    public void MoveTo(FolderHistoryEntry entry)
    {
        var index = IndexOf(entry);
        if (index >= 0)
            _position = index;
        else
            Visit(entry);
    }

    /// <summary>
    /// 見つからなくなったフォルダを取り除き、その先へ移動できるようにする。
    /// </summary>
    public void Remove(FolderHistoryEntry entry)
    {
        var index = IndexOf(entry);
        if (index < 0 || index == _position)
            return;

        _entries.RemoveAt(index);
        if (index < _position)
            _position--;

        // 取り除いた結果、現在のフォルダが隣り合って重複した場合はまとめる
        if (Previous is { } previous && IsSameFolder(previous.Folder, _entries[_position].Folder))
            _entries.RemoveAt(--_position);
        if (Next is { } next && IsSameFolder(next.Folder, _entries[_position].Folder))
            _entries.RemoveAt(_position + 1);
    }

    /// <summary>
    /// 履歴をすべて削除する。現在のフォルダは、次に移動したときの「戻る」先として残す。
    /// </summary>
    public void Clear()
    {
        _recent.Clear();
        if (_position < 0)
            return;

        var current = _entries[_position];
        _entries.Clear();
        _entries.Add(current);
        _position = 0;
    }

    private void AddRecent(string folder)
    {
        for (int i = _recent.Count - 1; i >= 0; i--)
        {
            if (IsSameFolder(_recent[i], folder))
                _recent.RemoveAt(i);
        }

        _recent.Insert(0, folder);
        Trim();
    }

    private void Trim()
    {
        while (_recent.Count > _maxCount)
            _recent.RemoveAt(_recent.Count - 1);

        // 現在位置は残し、古い方から取り除く
        while (_entries.Count > _maxCount)
        {
            if (_position > 0)
            {
                _entries.RemoveAt(0);
                _position--;
            }
            else
            {
                _entries.RemoveAt(_entries.Count - 1);
            }
        }
    }

    /// <summary>同じフォルダが複数回現れるため、値ではなく参照で探す</summary>
    private int IndexOf(FolderHistoryEntry entry)
        => _entries.FindIndex(x => ReferenceEquals(x, entry));

    private static bool IsSameFolder(string a, string b)
        => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
