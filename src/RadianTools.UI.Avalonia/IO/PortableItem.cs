namespace RadianTools.UI.IO;

/// <summary>
/// スマートフォンなど、ドライブとして見えない機器の中の、ファイルまたはフォルダ
/// </summary>
/// <param name="Name">名前。最上位の場合は機器の名前</param>
/// <param name="Length">ファイルの大きさ。フォルダの場合は 0</param>
/// <param name="Id">項目を開くための識別子（<see cref="IPortableShell"/> の実装ごとに異なる）</param>
/// <param name="IconIndex">シェルのアイコンの番号。ファイルの場合は使わない</param>
internal sealed record PortableItem(
    string Name, bool IsFolder, long Length, DateTime LastWriteTimeUtc, byte[] Id, int IconIndex = 0);

/// <summary>
/// 機器の中身を読む処理。呼び出しは <see cref="PortableDevices"/> が1つのスレッドにまとめる
/// </summary>
internal interface IPortableShell
{
    /// <summary>接続中の機器を取得する</summary>
    IReadOnlyList<PortableItem> GetDevices(CancellationToken token);

    /// <summary>直下の項目を取得する</summary>
    /// <param name="foldersOnly">フォルダだけを取得する場合は true</param>
    /// <exception cref="IOException">取り外された場合など</exception>
    IReadOnlyList<PortableItem> GetChildren(PortableItem folder, bool foldersOnly, CancellationToken token);

    /// <summary>直下のファイルを調べ、最初に見つかったものを返す。すべてを調べると時間がかかるため、見つかったところで止める</summary>
    /// <param name="isMatch">名前から、対象のファイルかどうかを判定する処理</param>
    /// <param name="maxCount">調べる項目の数の上限。フォルダも数える</param>
    /// <returns>見つからない場合は null</returns>
    /// <exception cref="IOException">取り外された場合など</exception>
    PortableItem? FindFile(PortableItem folder, Func<string, bool> isMatch, int maxCount, CancellationToken token);

    /// <summary>ファイルの全体を読み込む</summary>
    /// <exception cref="IOException">取り外された場合など</exception>
    byte[] Read(PortableItem file, CancellationToken token);
}
