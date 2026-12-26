namespace RadianTools.UI.IO;

using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public sealed class ZipFileEntry : IFileEntry
{
    private readonly string _zipPath;
    private readonly string _entryFullName;
    private readonly Encoding _encoding;

    public string DisplayName { get; }
    public string LogicalPath => $"{_zipPath}/{_entryFullName}";
    public long Length { get; }
    public DateTime LastWriteTimeUtc => File.GetLastWriteTimeUtc(_zipPath);

    public ZipFileEntry(string zipPath, long length, string entryFullName, Encoding encoding)
    {
        _zipPath = zipPath;
        _entryFullName = entryFullName;
        _encoding = encoding;
        Length = length;
        DisplayName = Path.GetFileName(entryFullName);
    }

    /// <summary>
    /// エントリを開く。無圧縮で格納されている場合は、ZIPファイルから直接読み取るシーク可能な Stream を返す。
    /// </summary>
    public Task<Stream> OpenReadAsync(CancellationToken token = default)
    {
        var archive = new ZipArchive(File.OpenRead(_zipPath), ZipArchiveMode.Read, leaveOpen: false, _encoding);
        var entry = archive.GetEntry(_entryFullName)
            ?? throw new FileNotFoundException(_entryFullName);

        if (ZipStoredEntryStream.TryOpen(_zipPath, archive, entry) is { } stored)
        {
            archive.Dispose();
            return Task.FromResult<Stream>(stored);
        }

        Stream baseStream = entry.Open();
        return Task.FromResult<Stream>(new ZipEntryStreamWrapper(baseStream, archive));
    }
}