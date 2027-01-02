namespace RadianTools.UI.IO;

using System.IO;
using System.Threading;
using System.Threading.Tasks;

public sealed class ZipFileEntry : IFileEntry
{
    private readonly string _zipPath;
    private readonly string _entryFullName;

    /// <summary>この項目が入っている ZIP のパス</summary>
    internal string ZipPath => _zipPath;

    public string DisplayName { get; }
    public string LogicalPath => $"{_zipPath}/{_entryFullName}";
    public long Length { get; }
    public DateTime LastWriteTimeUtc => File.GetLastWriteTimeUtc(_zipPath);

    public DateTime ListedTimeUtc { get; }

    /// <param name="entryTime">ZIP に記録されている、中のファイルの更新日時。省略した場合は、ZIP の更新日時を使う</param>
    public ZipFileEntry(string zipPath, long length, string entryFullName, DateTimeOffset? entryTime = null)
    {
        ListedTimeUtc = entryTime?.UtcDateTime ?? File.GetLastWriteTimeUtc(zipPath);
        _zipPath = zipPath;
        _entryFullName = entryFullName;
        Length = length;
        DisplayName = Path.GetFileName(entryFullName);
    }

    /// <summary>
    /// エントリを開く。無圧縮で格納されている場合は、シーク可能な Stream を返す。
    /// </summary>
    public Task<Stream> OpenReadAsync(CancellationToken token = default)
    {
        var archive = ZipArchiveOpener.Open(_zipPath);
        var entry = archive.GetEntry(_entryFullName)
            ?? throw new FileNotFoundException(_entryFullName);

        if (ZipEntryDataStream.TryOpen(_zipPath, archive, entry) is { } data)
        {
            archive.Dispose();
            return Task.FromResult(data);
        }

        // 特殊な方式で圧縮されている場合など
        Stream baseStream = entry.Open();
        return Task.FromResult<Stream>(new ZipEntryStreamWrapper(baseStream, archive));
    }
}