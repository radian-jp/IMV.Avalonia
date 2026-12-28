namespace IMV.IO;

using RadianTools.UI.IO;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;

public sealed class TempFileManager
{
    private const string TempFolderName = "IMV_TempFiles";

    private readonly string _root;
    private readonly ConcurrentBag<string> _files = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<string>>> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static TempFileManager Shared { get; } = new TempFileManager();

    public TempFileManager()
        : this(Path.Combine(Path.GetTempPath(), TempFolderName, Environment.ProcessId.ToString()))
    {
    }

    /// <param name="root">展開先のフォルダ</param>
    internal TempFileManager(string root)
    {
        _root = root;
        Directory.CreateDirectory(_root);
    }

    /// <summary>
    /// ファイルを展開する。展開済みの場合はそのパスを返す。失敗した場合やキャンセルした場合は、次に呼び出したときに展開し直す。
    /// </summary>
    public async Task<string> CreateFromEntryAsync(
        IFileEntry entry,
        CancellationToken token = default)
    {
        var key = entry.LogicalPath;

        while (true)
        {
            var created = new Lazy<Task<string>>(() => CreateFileFromEntryAsync(entry, token));
            var lazy = _cache.GetOrAdd(key, created);

            try
            {
                var path = await lazy.Value;
                if (File.Exists(path))
                    return path;
            }
            catch (OperationCanceledException) when (lazy != created && !token.IsCancellationRequested)
            {
                // 同じファイルを先に展開していた側がキャンセルした場合は、展開し直す
            }
            catch
            {
                Forget();
                throw;
            }

            // 展開したファイルが消えていた場合も、展開し直す
            Forget();

            void Forget() => _cache.TryRemove(KeyValuePair.Create(key, lazy));
        }
    }

    private async Task<string> CreateFileFromEntryAsync(
        IFileEntry entry,
        CancellationToken token)
    {
        var fileName = $"{DateTime.Now.Ticks}_{entry.DisplayName}";
        var path = Path.Combine(_root, fileName);

        await using var source = await entry.OpenReadAsync(token);

        // 途中で失敗したファイルも、終了時に削除できるようにする
        _files.Add(path);
        try
        {
            await using var fs = File.Create(path);
            await source.CopyToAsync(fs, token);
        }
        catch
        {
            // 途中までのファイルを残さない。削除できなくても、元のエラーを伝える
            try { File.Delete(path); } catch { }
            throw;
        }

        return path;
    }

    public void Cleanup()
    {
        _cache.Clear();

        if (!Directory.Exists(_root))
            return;

        // まずフォルダ削除トライ
        try
        {
            Directory.Delete(_root, recursive: true);
            return;
        }
        catch
        {
        }

        // 個別削除
        foreach (var file in _files)
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch
            {
            }
        }

        // もう一度フォルダ削除
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
        }
    }
}