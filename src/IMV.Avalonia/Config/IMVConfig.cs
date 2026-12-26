namespace IMV.Config;

using IMV.Views;

public class IMVConfig
{
    public static JsonConfigSerializer<IMVConfig> Shared = new(IMVConfigJsonContext.ConfigTypeInfo);

    // MainWindow設定
    public WindowInfo MainWindowInfo { get; set; } = new WindowInfo();
    public double TreeColumnWidth { get; set; } = 250;
    public string SelectedTreePath { get; set; } = "";

    /// <summary>終了時に開いていたフォルダ。「PC」などの仮想フォルダの場合は空</summary>
    public string LastFolder { get; set; } = "";

    /// <summary>アドレス欄のフォルダ履歴の最大件数</summary>
    public int MaxHistory { get; set; } = 20;

    /// <summary>フォルダのサムネイルに使う画像を探す最大の階層数（1 はフォルダの直下だけ）</summary>
    public int MaxThumbnailSearchDepth { get; set; } = 3;

    /// <summary>ZIP内の圧縮された動画などを、サムネイル作成のためにメモリへ読み込む上限（MB）</summary>
    public int MaxThumbnailBufferMB { get; set; } = 256;

    // ImageWindow設定
    public WindowInfo ImageWindowInfo { get; set; } = new WindowInfo();
    public ImageWindowPageMode ImageWindowPageMode { get; set; } = ImageWindowPageMode.DoubleRL;
}
