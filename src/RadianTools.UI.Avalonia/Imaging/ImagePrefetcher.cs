using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using RadianTools.UI.Media;

namespace RadianTools.UI.Imaging;

/// <summary>
/// 次に表示しそうな画像を、先に読み込んでおく。画面のスレッドから使うこと
/// </summary>
/// <remarks>
/// 画像の展開は途中で止められないため、先読みは1枚ずつ行う。
/// 表示する画像も <see cref="GetAsync"/> で読み込み、表示し終えたら <see cref="Return"/> で返すと、隣のページとして使い回せる
/// </remarks>
/// <param name="factory">画像を作成するファクトリ</param>
/// <param name="maxBytes"><see cref="MaxBytes"/> の初期値</param>
public sealed class ImagePrefetcher(IImageFactory factory, long maxBytes) : IDisposable
{
    private readonly Dictionary<IFileEntry, LoadedImage> _images = [];

    /// <summary>残しておく項目。先にあるものほど優先する</summary>
    private IReadOnlyList<IFileEntry> _targets = [];

    /// <summary>先読み中の項目と、その処理。結果を <see cref="_images"/> に入れるまでを含む</summary>
    private (IFileEntry Entry, Task Task)? _loading;

    /// <summary>最後に読み込んだ画像の大きさ。次の画像の大きさの見込みに使う</summary>
    private long _lastByteCount;

    private int _version;
    private bool _disposed;

    /// <summary>先に読み込んでおく画像の、メモリ使用量の上限。0 の場合は先読みしない。下げた場合は、収まらない画像を破棄する</summary>
    public long MaxBytes
    {
        get => _maxBytes;
        set
        {
            _maxBytes = value;
            foreach (var entry in _targets.Reverse())
            {
                if (TotalBytes <= value)
                    break;
                Remove(entry);
            }
        }
    }
    private long _maxBytes = maxBytes;

    private long TotalBytes => _images.Values.Sum(x => x.ByteCount);

    /// <summary>先読みする項目かどうか。画像として表示しない動画などを除くために設定する</summary>
    public Func<IFileEntry, bool>? CanPrefetch { get; set; }

    /// <summary>
    /// 画像を取り出す。先読みしていない場合は読み込む。取り出した画像は、呼び出し元が破棄するか <see cref="Return"/> で返す。
    /// </summary>
    /// <returns>読み込めない場合と、キャンセルされた場合は null</returns>
    public async Task<LoadedImage?> GetAsync(IFileEntry entry, CancellationToken token)
    {
        // 先読み中のものは、二重に読み込まずに終わるのを待つ
        if (_loading is { } loading && loading.Entry == entry)
            await loading.Task.WaitAsync(token);

        if (_images.Remove(entry, out var image))
        {
            if (await image.IsCurrentAsync())
                return image;
            image.Dispose();
        }

        image = await LoadedImage.LoadAsync(factory, entry, token);
        _lastByteCount = image?.ByteCount ?? _lastByteCount;
        return image;
    }

    /// <summary>
    /// 表示し終えた画像を返す。残しておく項目でない場合は破棄する。
    /// </summary>
    public void Return(LoadedImage image) => Store(image);

    /// <summary>
    /// 先読みを止め、指定した項目以外の画像を破棄する。
    /// </summary>
    /// <param name="targets">残しておく項目。優先する順に並べる</param>
    public void Keep(IReadOnlyList<IFileEntry> targets)
    {
        Stop();
        if (_disposed)
            return;

        _targets = targets;
        foreach (var entry in _images.Keys.Except(targets).ToArray())
            Remove(entry);
    }

    /// <summary>
    /// 指定した項目を順に先読みし、それ以外の画像を破棄する。上限に達した場合は、残りを読み込まない。
    /// </summary>
    /// <param name="targets">先読みする項目。優先する順に並べる</param>
    public async Task StartAsync(IReadOnlyList<IFileEntry> targets)
    {
        Keep(targets);
        if (MaxBytes <= 0)
            return;

        var version = _version;

        // 前の先読みの1枚が残っている場合は、終わるのを待つ
        while (_loading is { } loading)
            await loading.Task;

        foreach (var entry in targets)
        {
            if (_disposed || version != _version)
                return;
            if (_images.ContainsKey(entry) || !factory.CanCreate(entry) || CanPrefetch?.Invoke(entry) == false)
                continue;

            // 入らない見込みのものを読み込むと、展開が無駄になる
            if (!MakeRoom(entry, _lastByteCount))
                return;

            var task = LoadAsync(entry);
            if (!task.IsCompleted)
                _loading = (entry, task);
            await task;
        }
    }

    /// <summary>
    /// 新しい先読みを始めないようにする。読み込み中の1枚は、使えるように最後まで読み込む。
    /// </summary>
    public void Stop() => _version++;

    private async Task LoadAsync(IFileEntry entry)
    {
        try
        {
            // アニメーションは、表示するときにファイルから直接再生する
            if (await AnimationPlayback.MayBeAnimationAsync(entry.DisplayName, entry, CancellationToken.None))
                return;

            if (await LoadedImage.LoadAsync(factory, entry, CancellationToken.None) is { } image)
            {
                _lastByteCount = image.ByteCount;
                Store(image);
            }
        }
        catch (Exception ex)
        {
            // 表示するときに改めて読み込む
            Logger.Shared.Debug(ex.ToString());
        }
        finally
        {
            _loading = null;
        }
    }

    private void Store(LoadedImage image)
    {
        if (_disposed
            || !_targets.Contains(image.Entry)
            || _images.ContainsKey(image.Entry)
            || !MakeRoom(image.Entry, image.ByteCount))
        {
            image.Dispose();
            return;
        }

        _images.Add(image.Entry, image);
    }

    /// <summary>
    /// 上限に収まるように、優先順位の低い画像を破棄する。
    /// </summary>
    /// <returns>優先順位の高い画像だけで上限に達していて、入らない場合は false</returns>
    private bool MakeRoom(IFileEntry entry, long byteCount)
    {
        var lower = _targets.SkipWhile(x => x != entry).Skip(1).Where(_images.ContainsKey).ToArray();
        var higher = TotalBytes - lower.Sum(x => _images[x].ByteCount);
        if (higher + byteCount > MaxBytes)
            return false;

        foreach (var x in lower.Reverse())
        {
            if (TotalBytes + byteCount <= MaxBytes)
                break;
            Remove(x);
        }
        return true;
    }

    private void Remove(IFileEntry entry)
    {
        if (_images.Remove(entry, out var image))
            image.Dispose();
    }

    public void Dispose()
    {
        Keep([]);
        _disposed = true;
    }
}
