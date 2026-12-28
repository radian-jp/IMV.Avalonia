using RadianTools.UI.Logging;
using System.Net.Http;
using System.Text.Json;

namespace IMV.Common;

/// <summary>
/// GitHub のリリースを調べ、新しいバージョンがあるかどうかを確認する。ダウンロードや更新は行わない。
/// </summary>
public static class UpdateChecker
{
    /// <summary>最新のリリースの情報（下書きと試験版は含まれない）</summary>
    internal const string ApiUrl = "https://api.github.com/repos/radian-jp/IMV.Avalonia/releases/latest";

    /// <summary>最新のリリースのページ</summary>
    public const string ReleaseUrl = "https://github.com/radian-jp/IMV.Avalonia/releases/latest";

    /// <summary>
    /// 使用中のものより新しいバージョンを調べる。
    /// </summary>
    /// <returns>新しいバージョン。最新の場合と、確認できなかった場合は null</returns>
    public static Task<Version?> FindNewVersionAsync()
        // 通信の準備で画面の表示を遅らせないよう、別スレッドで行う
        => Task.Run(() => FindNewVersionAsync(typeof(UpdateChecker).Assembly.GetName().Version!, new HttpClientHandler()));

    /// <param name="current">使用中のバージョン</param>
    /// <param name="handler">通信の処理（終わると破棄する）</param>
    internal static async Task<Version?> FindNewVersionAsync(Version current, HttpMessageHandler handler)
    {
        try
        {
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1024 * 1024 };

            // GitHub の API では、User-Agent が必須
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IMV");
            var json = await client.GetByteArrayAsync(ApiUrl).ConfigureAwait(false);

            using var document = JsonDocument.Parse(json);
            var tag = document.RootElement.GetProperty("tag_name").GetString();
            if (!Version.TryParse(tag, out var latest))
                throw new FormatException($"バージョンを読み取れません: {tag}");

            // アセンブリのバージョンは4桁、タグは3桁のため、3桁にそろえて比べる
            return Normalize(latest) > Normalize(current) ? latest : null;
        }
        catch (Exception ex)
        {
            // オフラインの場合など。使うのに支障はないため、記録だけ残す
            Logger.Shared.Info($"新しいバージョンを確認できませんでした。{ex.GetType().Name}: {ex.Message}");
            return null;
        }

        static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));
    }
}
