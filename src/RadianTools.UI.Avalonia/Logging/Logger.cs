namespace RadianTools.UI.Logging;

using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

public enum ErrorLevel
{
    Debug,
    Info,
    Warn,
    Error
}

public class Logger
{
    public static Logger Shared = new Logger();

    public ErrorLevel MinErrorLevel { get; set; } = ErrorLevel.Info;

    /// <summary>これより大きくなったら、古い記録として <see cref="OldFilePath"/> に移す</summary>
    private const long MaxFileSize = 1024 * 1024;

    private readonly Lock _fileLock = new();

    /// <summary>記録するファイルのパス。null の場合は、ファイルに記録しない</summary>
    public string? FilePath { get; set; }

    /// <summary>古い記録のファイルのパス</summary>
    public string? OldFilePath => FilePath is { } path ? Path.ChangeExtension(path, ".old" + Path.GetExtension(path)) : null;

    public void Debug(
        string message,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
        => Write(ErrorLevel.Debug, message, memberName, filePath, lineNumber);

    public void Info(
        string message,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
        => Write(ErrorLevel.Info, message, memberName, filePath, lineNumber);

    public void Warn(
        string message,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
        => Write(ErrorLevel.Warn, message, memberName, filePath, lineNumber);

    public void Error(
        string message,
        [CallerMemberName] string memberName = "",
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0)
        => Write(ErrorLevel.Error, message, memberName, filePath, lineNumber);

    private void Write(
        ErrorLevel level,
        string message,
        string memberName,
        string filePath,
        int lineNumber)
    {
        if (level < MinErrorLevel)
            return;

        var time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        var className = Path.GetFileNameWithoutExtension(filePath);
        var output = $"[{time} {level, -5} {className}.{memberName}({lineNumber})] {message}";
        System.Diagnostics.Debug.WriteLine(output);
        WriteFile(output);
    }

    /// <summary>記録に失敗しても、アプリの動作には影響させない。</summary>
    private void WriteFile(string output)
    {
        if (FilePath is not { } path)
            return;

        try
        {
            lock (_fileLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (new FileInfo(path) is { Exists: true, Length: > MaxFileSize })
                    File.Move(path, OldFilePath!, overwrite: true);

                // 複数起動していても、それぞれが書き込めるようにする
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(Encoding.UTF8.GetBytes(output + Environment.NewLine));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
        }
    }

    /// <summary>
    /// 記録したファイルを削除する。
    /// </summary>
    /// <exception cref="IOException">削除できなかった場合</exception>
    /// <exception cref="UnauthorizedAccessException">削除できなかった場合</exception>
    public void DeleteFiles()
    {
        lock (_fileLock)
        {
            foreach (var path in new[] { FilePath, OldFilePath }.OfType<string>().Where(File.Exists))
                File.Delete(path);
        }
    }
}