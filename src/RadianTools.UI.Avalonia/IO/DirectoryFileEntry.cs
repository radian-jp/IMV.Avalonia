namespace RadianTools.UI.IO;

using System.IO;

public sealed class DirectoryFileEntry : IFileEntry
{
    private readonly string _filePath;

    /// <summary>列挙したときに得た情報。並べ替えのために、1件ずつディスクを読み直さないようにする</summary>
    private readonly FileInfo? _listed;

    public string DisplayName { get; }
    public string LogicalPath => _filePath;
    public long Length => new FileInfo(_filePath).Length;
    public DateTime LastWriteTimeUtc => File.GetLastWriteTimeUtc(_filePath);
    public DateTime ListedTimeUtc => _listed?.LastWriteTimeUtc ?? LastWriteTimeUtc;
    public long ListedLength => _listed?.Length ?? Length;

    internal DirectoryFileEntry(FileInfo listed) : this(listed.FullName)
    {
        _listed = listed;
    }

    public DirectoryFileEntry(string filePath)
    {
        _filePath = filePath;
        DisplayName = Path.GetFileName(filePath);
    }

    public Task<Stream> OpenReadAsync(CancellationToken token = default)
    {
        Stream stream = File.OpenRead(_filePath);
        return Task.FromResult(stream);
    }

    /// <summary>ほかのアプリによる書き込みや移動を妨げずに開く。</summary>
    internal Stream OpenShared(int bufferSize)
        => new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize);
}