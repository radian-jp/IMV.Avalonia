using Microsoft.Data.Sqlite;

namespace RadianTools.UI.Imaging;

/// <summary>
/// キャッシュされているサムネイルの、フォルダごとの集計
/// </summary>
/// <param name="Path">元の画像があるフォルダ（ZIPファイルや、その中のフォルダ、PDFや複数ページのTIFFの場合もある）</param>
/// <param name="ImageCount">保存されている画像の数（保存が不要なことだけが記録されているものは含まない）</param>
/// <param name="Size">保存されている画像の合計サイズ（バイト）</param>
/// <param name="LastAccessUtc">最後に使った日時</param>
public sealed record ThumbnailCacheFolder(string Path, int ImageCount, long Size, DateTime LastAccessUtc);

/// <summary>
/// 保存されているサムネイルを、フォルダ単位で調べたり削除したりするクラス。
/// <see cref="ThumbnailFactory"/> で使用中のキャッシュも対象にできる。
/// </summary>
public static class ThumbnailCacheManager
{
    /// <summary>
    /// キャッシュされているフォルダの一覧を取得する。
    /// </summary>
    /// <param name="cacheFolder">キャッシュの保存先</param>
    /// <returns>フォルダの一覧（順不同）。キャッシュがない場合は空</returns>
    /// <exception cref="SqliteException">読み取れなかった場合</exception>
    public static Task<IReadOnlyList<ThumbnailCacheFolder>> GetFoldersAsync(string cacheFolder)
        => Task.Run<IReadOnlyList<ThumbnailCacheFolder>>(() =>
        {
            using var connection = ThumbnailFactory.OpenExisting(cacheFolder);
            if (connection == null)
                return [];

            var folders = new Dictionary<string, (int Count, long Size, long LastAccess)>(StringComparer.OrdinalIgnoreCase);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Path, length(Image), LastAccess FROM Thumbnails";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var folder = GetFolder(reader.GetString(0));
                var total = folders.GetValueOrDefault(folder);
                if (!reader.IsDBNull(1))
                {
                    total.Count++;
                    total.Size += reader.GetInt64(1);
                }
                total.LastAccess = Math.Max(total.LastAccess, reader.GetInt64(2));
                folders[folder] = total;
            }

            return folders
                .Select(x => new ThumbnailCacheFolder(
                    x.Key, x.Value.Count, x.Value.Size, new DateTime(x.Value.LastAccess, DateTimeKind.Utc)))
                .ToArray();
        });

    /// <summary>
    /// 指定したフォルダの直下にある画像のサムネイルを、キャッシュから削除する。元の画像は削除しない。
    /// </summary>
    /// <param name="cacheFolder">キャッシュの保存先</param>
    /// <param name="folders">削除するフォルダ（<see cref="ThumbnailCacheFolder.Path"/>）</param>
    /// <exception cref="SqliteException">削除できなかった場合。途中まで削除されることはない</exception>
    public static Task DeleteFoldersAsync(string cacheFolder, IEnumerable<string> folders)
    {
        var targets = folders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Task.Run(() =>
        {
            using var connection = ThumbnailFactory.OpenExisting(cacheFolder);
            if (connection == null)
                return;

            using (var transaction = connection.BeginTransaction())
            {
                using var delete = connection.CreateCommand();
                delete.CommandText = "DELETE FROM Thumbnails WHERE Path = $path";
                var parameter = delete.Parameters.Add("$path", SqliteType.Text);
                foreach (var path in GetPaths(connection).Where(x => targets.Contains(GetFolder(x))).ToArray())
                {
                    parameter.Value = path;
                    delete.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            // 空いた分だけ、ファイルを小さくする
            using var vacuum = connection.CreateCommand();
            vacuum.CommandText = "PRAGMA incremental_vacuum; PRAGMA wal_checkpoint(TRUNCATE);";
            vacuum.ExecuteNonQuery();
        });
    }

    private static IEnumerable<string> GetPaths(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT Path FROM Thumbnails";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return reader.GetString(0);
    }

    /// <summary>
    /// 元のファイルのパスから、フォルダのパスを求める。ZIP内やPDFなどの区切り文字（/）も \ に揃える。
    /// </summary>
    private static string GetFolder(string path)
    {
        path = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        return Path.GetDirectoryName(path) is { Length: > 0 } folder ? folder : path;
    }
}
