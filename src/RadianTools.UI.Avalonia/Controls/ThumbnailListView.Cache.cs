using Avalonia;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;
using RadianTools.UI.Logging;
using RadianTools.UI.ViewModels;
using System.Diagnostics;

namespace RadianTools.UI.Controls;

/// <summary>
/// まだ表示していない項目の、サムネイルのキャッシュの作成
/// </summary>
/// <remarks>
/// 見えている範囲を作り終えてから始め、スクロールやフォルダの移動で中断する。
/// 作成したものは保存だけして、メモリを使わないよう、項目には設定しない
/// </remarks>
public partial class ThumbnailListView
{
    /// <summary>書き込みを待っているサムネイルがこの数になったら、減るまで次を作らない</summary>
    private const int MaxPendingCount = 32;

    /// <summary>SSD にあるフォルダかどうかを調べる処理。テストで置き換える</summary>
    internal Func<string, bool> IsSsd { get; set; } = DriveSpeed.IsSsd;

    /// <summary>最後に始めた作成。中断しても、作成中のものが終わるまでは完了しない</summary>
    private Task _fillTask = Task.CompletedTask;

    /// <summary>
    /// キャッシュを作る項目を取得する。見えている範囲の後ろを先にし、その後に前を加える。
    /// </summary>
    private ThumbnailItemViewModel[] GetFillTargets(int startIndex, int endIndex)
    {
        // 検索の結果は、多くのフォルダにまたがるため対象にしない。機器の中は、やり取りに時間がかかり、写真の表示が待たされる
        if (IsSearchResult || CacheInfo is not { FillMode: not ThumbnailFillMode.None } || PortableDevices.IsPortablePath(Folder))
            return [];

        return [.. _entries.Skip(endIndex + 1).Concat(_entries.Take(startIndex))
            .Where(x => x.Thumbnail == null && !x.HasNoThumbnail && !x.IsCacheChecked)];
    }

    /// <summary>
    /// キャッシュの作成を始める。前の作成が残っている場合は、終わるのを待つため、同時に作る数は増えない。
    /// </summary>
    /// <param name="ssdOnlyFolder">SSD の場合だけ作るときは、開いているフォルダ。それ以外は null</param>
    private void StartFilling(
        ThumbnailItemViewModel[] items, string? ssdOnlyFolder, Size size, ThumbnailFactory cache, int threads, CancellationToken token)
    {
        if (items.Length == 0 || token.IsCancellationRequested)
            return;

        // ドライブの応答を待つことがあるため、別スレッドで調べる
        var previous = _fillTask;
        _fillTask = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            if (ssdOnlyFolder != null && !IsSsd(ssdOnlyFolder))
                return;

            try
            {
                await Parallel.ForEachAsync(
                    items,
                    new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = token },
                    async (item, _) => await FillCacheAsync(item, size, cache, token).ConfigureAwait(false)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private async Task FillCacheAsync(ThumbnailItemViewModel item, Size size, ThumbnailFactory cache, CancellationToken token)
    {
        try
        {
            while (cache.PendingCount >= MaxPendingCount)
                await Task.Delay(20, token).ConfigureAwait(false);

            // 保存先に書き込めない場合など
            if (cache.IsClosed)
                return;

            // 見ていないファイルを、勝手にダウンロードしないようにする
            var entry = item.FolderPath is { } folder
                ? FindFirstImage(folder, token, skipOnlineOnly: true)
                : item.FileEntry;
            if (entry != null && !OnlineOnlyFile.Check(entry.LogicalPath))
            {
                var key = ThumbnailKey.Create(entry, size);
                if (!await cache.ContainsAsync(key, token).ConfigureAwait(false))
                {
                    var startTime = Stopwatch.GetTimestamp();
                    if (await CreateThumbnailAsync(entry, size, token).ConfigureAwait(false) is { } thumbnail)
                        cache.Add(key, thumbnail, Stopwatch.GetElapsedTime(startTime), isSkipped: false, dispose: true);
                }
            }

            // 中断した場合は、次に作り直す
            token.ThrowIfCancellationRequested();
            item.IsCacheChecked = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 削除されたファイルや、壊れた ZIP など。表示するときにもう一度読み込むため、ここでは記録だけにする
            Logger.Shared.Debug($"{item.FullPath}: {ex.Message}");
            item.IsCacheChecked = true;
        }
    }
}
