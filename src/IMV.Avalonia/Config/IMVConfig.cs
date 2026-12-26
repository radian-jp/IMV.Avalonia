namespace IMV.Config;

using IMV.Views;

public class IMVConfig
{
    public static JsonConfigSerializer<IMVConfig> Shared = new();

    // MainWindow設定
    public WindowInfo MainWindowInfo { get; set; } = new WindowInfo();
    public double TreeColumnWidth { get; set; } = 250;
    public string SelectedTreePath { get; set; } = "";

    /// <summary>アドレス欄のフォルダ履歴の最大件数</summary>
    public int MaxHistory { get; set; } = 20;

    // ImageWindow設定
    public WindowInfo ImageWindowInfo { get; set; } = new WindowInfo();
    public ImageWindowPageMode ImageWindowPageMode { get; set; } = ImageWindowPageMode.DoubleRL;
}
