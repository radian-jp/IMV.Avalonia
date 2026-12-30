namespace RadianTools.UI.Imaging;

/// <summary>
/// 表示していない項目のサムネイルを、バックグラウンドで作成するかどうか
/// </summary>
public enum ThumbnailFillMode
{
    /// <summary>作成しない</summary>
    None,

    /// <summary>SSD と確かめられたドライブの場合だけ作成する。読み取りの遅いドライブで、表示が待たされないようにする</summary>
    SsdOnly,

    /// <summary>すべてのドライブとネットワーク上のフォルダで作成する</summary>
    All,
}

/// <summary>
/// サムネイルのキャッシュ設定。設定ファイルにもこの形で保存する。
/// </summary>
/// <remarks>
/// 使用中の設定を変える場合は、値を直接書き換えずに、with 式などで作成した新しいインスタンスに差し替える。
/// </remarks>
public sealed record ThumbnailCacheInfo
{
    /// <summary>サムネイルをディスクに保存して再利用するかどうか</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>表示していない項目のサムネイルも、バックグラウンドで作成して保存するかどうか</summary>
    public ThumbnailFillMode FillMode { get; set; } = ThumbnailFillMode.SsdOnly;

    /// <summary>保存先のフォルダ。空の場合、キャッシュは使われない</summary>
    public string Folder { get; set; } = "";

    /// <summary>最後に使ってから保存しておく日数。0 以下は無期限</summary>
    public int RetentionDays { get; set; } = 30;

    /// <summary>最大サイズ（MB）。超えた場合は、最後に使った日時が古いものから削除する。0 以下は無制限</summary>
    public int MaxSizeMB { get; set; } = 1024;

    /// <summary>保存する画像の画質（1～100）</summary>
    public int Quality { get; set; } = 85;

    /// <summary>
    /// 元の画像からこの時間（ミリ秒）未満で作成できた場合は、画像を保存せずに、保存が不要なことだけを記録する。
    /// 0 以下の場合は、すべての画像を保存する
    /// </summary>
    public int SkipThresholdMs { get; set; } = 5;
}
