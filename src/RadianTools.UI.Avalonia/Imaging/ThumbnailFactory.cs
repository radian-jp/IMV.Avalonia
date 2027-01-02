using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Data.Sqlite;
using RadianTools.UI.Logging;
using SkiaSharp;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace RadianTools.UI.Imaging;

/// <summary>
/// キャッシュから取り出した結果
/// </summary>
/// <param name="Bitmap">保存されていたサムネイル。ない場合は null</param>
/// <param name="IsSkipped">元の画像からすぐに作成できるため、保存していないことが記録されているかどうか</param>
public readonly record struct CachedThumbnail(Bitmap? Bitmap, bool IsSkipped);

/// <summary>
/// サムネイルをディスクに保存し、取り出すクラス。書き込みはバックグラウンドで行う。
/// キャッシュを使えない場合も例外は発生させず、保存されていないものとして動作する。
/// </summary>
public sealed class ThumbnailFactory
{
    private const string FileName = "thumbnails.sqlite";

    /// <summary>テーブルの構成や、サムネイルの作り方を変えたら増やす。異なる版のキャッシュは作り直す</summary>
    private const int SchemaVersion = 5;

    /// <summary>1回のトランザクションで書き込む件数</summary>
    private const int BatchSize = 32;

    /// <summary>最大サイズを超えていないかを確認する間隔（書き込んだ件数）</summary>
    private const int TrimInterval = 1000;

    private enum EntryKind
    {
        /// <summary>画像を保存する</summary>
        Image,

        /// <summary>保存が不要なことだけを記録する</summary>
        Skipped,

        /// <summary>最終使用日時だけを更新する</summary>
        Touch
    }

    /// <param name="Bitmap">保存する画像。<see cref="EntryKind.Image"/> 以外の場合は null</param>
    private sealed record Entry(ThumbnailKey Key, EntryKind Kind, Bitmap? Bitmap = null);

    /// <summary>書き込みを待っている画像</summary>
    /// <param name="bitmap">画像</param>
    /// <param name="dispose">書き込んだ後に破棄するかどうか。その前に取り出された場合は破棄しない</param>
    private sealed class PendingImage(Bitmap bitmap, bool dispose)
    {
        private readonly Lock _lock = new();
        private bool _dispose = dispose;
        private bool _disposed;

        /// <returns>破棄済みの場合は null</returns>
        public Bitmap? Take()
        {
            lock (_lock)
            {
                _dispose = false;
                return _disposed ? null : bitmap;
            }
        }

        public void Release()
        {
            lock (_lock)
            {
                if (!_dispose)
                    return;

                _disposed = true;
                bitmap.Dispose();
            }
        }
    }

    private readonly ThumbnailCacheInfo _info;
    private readonly long _maxSize;
    private readonly string _connectionString;

    /// <summary>読み取り用。削除された後に、空のファイルを作り直さないようにする</summary>
    private readonly string _readConnectionString;
    private readonly Channel<Entry> _queue = Channel.CreateUnbounded<Entry>(new() { SingleReader = true });
    private readonly ConcurrentDictionary<ThumbnailKey, PendingImage> _pending = new();
    private readonly CancellationTokenSource _discardCts = new();
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _worker;

    /// <summary>登録が終わっていないサムネイルの数</summary>
    public int PendingCount => _pending.Count;

    /// <summary>終了したか、保存先を使えないため、登録できないかどうか</summary>
    public bool IsClosed => _worker.IsCompleted;

    static ThumbnailFactory() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    /// <param name="info">キャッシュの設定。後から変更しても反映されない</param>
    public ThumbnailFactory(ThumbnailCacheInfo info)
    {
        // バックグラウンドで使うため、呼び出し元で書き換えられないように複製しておく
        _info = info with { };
        _maxSize = info.MaxSizeMB * 1024L * 1024;
        _connectionString = GetConnectionString(_info.Folder, SqliteOpenMode.ReadWriteCreate);
        _readConnectionString = GetConnectionString(_info.Folder, SqliteOpenMode.ReadWrite);
        _worker = Task.Run(RunAsync);
    }

    /// <summary>
    /// 保存されているサムネイルを取り出す。
    /// </summary>
    /// <returns>保存されていないか、元のファイルが更新されている場合、Bitmap は null</returns>
    public async Task<CachedThumbnail> GetAsync(ThumbnailKey key, CancellationToken token)
    {
        if (_pending.TryGetValue(key, out var pending) && pending.Take() is { } bitmap)
            return new CachedThumbnail(bitmap, false);

        if (!await _ready.Task.WaitAsync(token).ConfigureAwait(false))
            return default;

        return await Task.Run(() => Read(key), token).ConfigureAwait(false);
    }

    /// <summary>
    /// 登録されているかどうかを、画像を取り出さずに調べる。保存が不要なことだけが記録されている場合も含む。
    /// </summary>
    public async Task<bool> ContainsAsync(ThumbnailKey key, CancellationToken token)
    {
        if (_pending.ContainsKey(key))
            return true;

        if (!await _ready.Task.WaitAsync(token).ConfigureAwait(false))
            return false;

        try
        {
            using var connection = new SqliteConnection(_readConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT 1 {FromKey}";
            AddKey(command, key);
            return command.ExecuteScalar() != null;
        }
        catch (SqliteException ex)
        {
            Logger.Shared.Debug(ex.ToString());
            return false;
        }
    }

    /// <summary>
    /// サムネイルを登録する。書き込みはバックグラウンドで行う。
    /// すぐに作成できた場合は、画像を保存せずに、保存が不要なことだけを記録する。
    /// </summary>
    /// <param name="creationTime">元の画像の読み込みと、サムネイルの作成にかかった時間</param>
    /// <param name="isSkipped">保存が不要なことを記録済みかどうか（<see cref="GetAsync"/> の結果）</param>
    /// <param name="dispose">表示には使わないため、書き込んだ後に画像を破棄するかどうか</param>
    public void Add(ThumbnailKey key, Bitmap bitmap, TimeSpan creationTime, bool isSkipped, bool dispose = false)
    {
        var pending = new PendingImage(bitmap, dispose);
        // 記録した後に、読み込みが遅くなった場合（OS のファイルキャッシュから消えた場合など）は、画像を保存する
        var skip = creationTime.TotalMilliseconds < _info.SkipThresholdMs;
        if ((skip && isSkipped) || !_pending.TryAdd(key, pending))
        {
            pending.Release();
            return;
        }

        // 終了処理が始まった後は登録しない
        if (!_queue.Writer.TryWrite(skip ? new Entry(key, EntryKind.Skipped) : new Entry(key, EntryKind.Image, bitmap)))
        {
            _pending.TryRemove(key, out _);
            pending.Release();
        }
    }

    /// <summary>
    /// 新しい登録の受け付けを終了する。
    /// </summary>
    /// <returns>登録済みのサムネイルをすべて書き込むと完了するタスク</returns>
    public Task CompleteAsync()
    {
        _queue.Writer.TryComplete();
        return _worker;
    }

    /// <summary>
    /// 書き込みが終わっていないサムネイルを破棄して終了する。
    /// </summary>
    public void Discard()
    {
        _queue.Writer.TryComplete();
        _discardCts.Cancel();
    }

    /// <summary>
    /// 保存先のキャッシュファイルを削除する。使用中の場合は、しばらく待ってから再試行する。
    /// </summary>
    /// <param name="folder">保存先のフォルダ。使用していたファクトリは、先に終了しておくこと</param>
    /// <exception cref="IOException">削除できなかった場合</exception>
    /// <exception cref="UnauthorizedAccessException">削除できなかった場合</exception>
    public static async Task DeleteFilesAsync(string folder)
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                SqliteConnection.ClearAllPools();
                foreach (var path in GetFiles(folder))
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && retry < 20)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 保存先にある既存のキャッシュを開く。
    /// </summary>
    /// <returns>キャッシュがないか、異なる版の場合は null</returns>
    /// <exception cref="SqliteException">開けなかった場合</exception>
    internal static SqliteConnection? OpenExisting(string folder)
    {
        if (!File.Exists(Path.Combine(folder, FileName)))
            return null;

        var connection = new SqliteConnection(GetConnectionString(folder, SqliteOpenMode.ReadWrite));
        try
        {
            connection.Open();
            if (GetInt64(connection, "PRAGMA user_version") == SchemaVersion)
                return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }

        connection.Dispose();
        return null;
    }

    private static string GetConnectionString(string folder, SqliteOpenMode mode)
        => new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, FileName), Mode = mode }.ToString();

    private static IEnumerable<string> GetFiles(string folder)
        => new[] { "", "-wal", "-shm" }.Select(x => Path.Combine(folder, FileName + x));

    /// <summary>キーに一致する行を選ぶ条件。値は <see cref="AddKey"/> で加える</summary>
    private const string FromKey = """
        FROM Thumbnails
        WHERE Path = $path AND Width = $width AND Height = $height
            AND LastWriteTime = $time AND Length = $length
        """;

    private CachedThumbnail Read(ThumbnailKey key)
    {
        try
        {
            using var connection = new SqliteConnection(_readConnectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT Image, LastAccess {FromKey}";
            AddKey(command, key);

            using var reader = command.ExecuteReader();
            if (!reader.Read())
                return default;

            var isSkipped = reader.IsDBNull(0);
            Bitmap? bitmap = null;
            if (!isSkipped)
            {
                using var stream = new MemoryStream(reader.GetFieldValue<byte[]>(0));
                bitmap = new Bitmap(stream);
            }

            // 読むたびに書き込みが発生しないよう、使用日時は1日単位で更新する
            if (reader.GetInt64(1) < DateTime.UtcNow.AddDays(-1).Ticks)
                _queue.Writer.TryWrite(new Entry(key, EntryKind.Touch));

            return new CachedThumbnail(bitmap, isSkipped);
        }
        catch (Exception ex)
        {
            // 画像の破損なども含め、読めない場合は作り直す
            Logger.Shared.Debug(ex.ToString());
            return default;
        }
    }

    #region 書き込み（バックグラウンド）

    private async Task RunAsync()
    {
        var token = _discardCts.Token;
        try
        {
            using var connection = OpenDatabase();
            _ready.TrySetResult(true);

            DeleteExpired(connection);
            Trim(connection, token);

            var batch = new List<Entry>(BatchSize);
            var written = 0;
            while (await _queue.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (batch.Count < BatchSize && _queue.Reader.TryRead(out var entry))
                    batch.Add(entry);

                TryWrite(connection, batch, token);
                written += batch.Count;

                foreach (var entry in batch.Where(x => x.Kind != EntryKind.Touch))
                {
                    if (_pending.TryRemove(entry.Key, out var pending))
                        pending.Release();
                }
                batch.Clear();

                if (written >= TrimInterval)
                {
                    Trim(connection, token);
                    written = 0;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 破棄して終了する場合
        }
        catch (Exception ex)
        {
            // 保存先に書き込めない場合など。以後はキャッシュを使わずに動作する
            Logger.Shared.Error(ex.ToString());
        }
        finally
        {
            _ready.TrySetResult(false);
            _queue.Writer.TryComplete();
            _pending.Clear();
        }
    }

    private SqliteConnection OpenDatabase()
    {
        Directory.CreateDirectory(_info.Folder);
        try
        {
            return Open();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // SQLITE_CORRUPT, SQLITE_NOTADB
        {
            Logger.Shared.Error(ex.ToString());
            SqliteConnection.ClearAllPools();
            foreach (var path in GetFiles(_info.Folder))
                File.Delete(path);
            return Open();
        }

        SqliteConnection Open()
        {
            var connection = new SqliteConnection(_connectionString);
            try
            {
                connection.Open();

                // auto_vacuum は、テーブルを作る前に設定する必要がある
                Execute(connection, "PRAGMA auto_vacuum = INCREMENTAL; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");

                using var transaction = connection.BeginTransaction();
                if (GetInt64(connection, "PRAGMA user_version") != SchemaVersion)
                {
                    Execute(connection, $"""
                        DROP TABLE IF EXISTS Thumbnails;
                        CREATE TABLE Thumbnails (
                            Path TEXT NOT NULL,
                            Width INTEGER NOT NULL,
                            Height INTEGER NOT NULL,
                            LastWriteTime INTEGER NOT NULL,
                            Length INTEGER NOT NULL,
                            LastAccess INTEGER NOT NULL,
                            Image BLOB, -- 保存が不要な場合は NULL
                            PRIMARY KEY (Path, Width, Height)
                        );
                        CREATE INDEX IX_Thumbnails_LastAccess ON Thumbnails (LastAccess);
                        PRAGMA user_version = {SchemaVersion};
                        """);
                }
                transaction.Commit();
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }

    private void TryWrite(SqliteConnection connection, List<Entry> batch, CancellationToken token)
    {
        try
        {
            // 書き込みのロック時間を短くするため、先に圧縮しておく
            var images = new List<(Entry Entry, byte[]? Image)>(batch.Count);
            foreach (var entry in batch)
            {
                token.ThrowIfCancellationRequested();
                images.Add((entry, entry.Bitmap is { } bitmap ? Encode(bitmap) : null));
            }

            using var transaction = connection.BeginTransaction();
            foreach (var (entry, image) in images)
            {
                using var command = connection.CreateCommand();
                command.CommandText = entry.Kind != EntryKind.Touch
                    ? """
                      INSERT OR REPLACE INTO Thumbnails (Path, Width, Height, LastWriteTime, Length, LastAccess, Image)
                      VALUES ($path, $width, $height, $time, $length, $access, $image)
                      """
                    : """
                      UPDATE Thumbnails SET LastAccess = $access
                      WHERE Path = $path AND Width = $width AND Height = $height
                          AND LastWriteTime = $time AND Length = $length
                      """;
                AddKey(command, entry.Key);
                command.Parameters.AddWithValue("$access", DateTime.UtcNow.Ticks);
                if (entry.Kind != EntryKind.Touch)
                    command.Parameters.AddWithValue("$image", (object?)image ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // ディスクの空き不足など。この分は保存せず、次回表示するときに作り直す
            Logger.Shared.Error(ex.ToString());
        }
    }

    private unsafe byte[] Encode(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var pixels = new SKBitmap(info);
        using (var buffer = new LockedFramebuffer(
            pixels.GetPixels(), size, pixels.RowBytes, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul, null))
            bitmap.CopyPixels(buffer);

        // WebP は、透明部分も含めて小さく保存できる
        using var data = pixels.Encode(SKEncodedImageFormat.Webp, Math.Clamp(_info.Quality, 1, 100))
            ?? throw new InvalidOperationException("Failed to encode thumbnail.");
        return data.ToArray();
    }

    /// <summary>
    /// 保存期間を過ぎたサムネイルを削除する。
    /// </summary>
    private void DeleteExpired(SqliteConnection connection)
    {
        if (_info.RetentionDays <= 0)
            return;

        var limit = DateTime.UtcNow - TimeSpan.FromDays(Math.Min(_info.RetentionDays, 36500));
        if (Execute(connection, $"DELETE FROM Thumbnails WHERE LastAccess < {limit.Ticks}") > 0)
            Execute(connection, "PRAGMA incremental_vacuum");
    }

    /// <summary>
    /// 最大サイズを超えている場合は、最後に使った日時が古いものから、最大サイズの9割になるまで削除する。
    /// </summary>
    private void Trim(SqliteConnection connection, CancellationToken token)
    {
        if (_maxSize <= 0 || GetUsedSize() <= _maxSize)
            return;

        do
        {
            token.ThrowIfCancellationRequested();
            var deleted = Execute(connection, """
                DELETE FROM Thumbnails WHERE rowid IN (
                    SELECT rowid FROM Thumbnails ORDER BY LastAccess LIMIT 500)
                """);
            if (deleted == 0)
                break;
        }
        while (GetUsedSize() > _maxSize / 10 * 9);

        Execute(connection, "PRAGMA incremental_vacuum");

        long GetUsedSize()
            => (GetInt64(connection, "PRAGMA page_count") - GetInt64(connection, "PRAGMA freelist_count"))
                * GetInt64(connection, "PRAGMA page_size");
    }

    #endregion

    private static void AddKey(SqliteCommand command, ThumbnailKey key)
    {
        command.Parameters.AddWithValue("$path", key.Path);
        command.Parameters.AddWithValue("$width", key.Width);
        command.Parameters.AddWithValue("$height", key.Height);
        command.Parameters.AddWithValue("$time", key.LastWriteTime);
        command.Parameters.AddWithValue("$length", key.Length);
    }

    private static int Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    private static long GetInt64(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }
}
