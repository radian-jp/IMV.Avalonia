namespace IMV.Config;

using IMV.Views;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;
using RadianTools.UI.IO;

public class IMVConfig
{
    public static JsonConfigSerializer<IMVConfig> Shared = new(IMVConfigJsonContext.ConfigTypeInfo);

    // MainWindow設定
    public WindowInfo MainWindowInfo { get; set; } = new WindowInfo();
    public double TreeColumnWidth { get; set; } = 250;

    /// <summary>全体のフォントの大きさの範囲</summary>
    public const int MinFontSize = 9, MaxFontSize = 24;

    /// <summary>サムネイルの大きさの範囲</summary>
    public const int MinThumbnailSize = 32, MaxThumbnailSize = 512;

    /// <summary>ファイル名の行数の上限</summary>
    public const int MaxThumbnailNameLines = 10;

    /// <summary>開ける画像の大きさの上限の範囲（MB）</summary>
    public const int MinMaxImageMB = 128, MaxMaxImageMB = 2048;

    /// <summary>先読みに使うメモリの設定の上限（MB）</summary>
    public const int MaxImagePrefetchMB = 16384;

    /// <summary>全体のフォント。空の場合は既定のフォント</summary>
    public string FontFamily { get; set; } = "";

    /// <summary>全体のフォントの大きさ。画面の拡大率に合わせて拡大される</summary>
    public int FontSize { get; set; } = 14;

    /// <summary>サムネイルの幅と高さ。画面の拡大率によらない、画面のピクセル単位</summary>
    public int ThumbnailSize { get; set; } = 120;

    /// <summary>サムネイルの下に表示するファイル名の行数。0 は表示しない</summary>
    public int ThumbnailNameLines { get; set; } = 2;

    /// <summary>起動時に、新しいバージョンがあるかどうかを確認する（GitHub に接続する）</summary>
    public bool CheckUpdateOnStartup { get; set; } = false;

    /// <summary>終了時に開いていたフォルダ。「ごみ箱」など、実際のフォルダがない場合は空</summary>
    public string LastFolder { get; set; } = "";

    /// <summary>アドレス欄のフォルダ履歴の最大件数</summary>
    public int MaxHistory { get; set; } = 20;

    /// <summary>アドレス欄のフォルダ履歴（新しい順）</summary>
    public string[] AddressHistory { get; set; } = [];

    /// <summary>開ける画像の大きさの上限（MB）。展開した後の大きさで、超える画像はサムネイルも表示しない</summary>
    public int MaxImageMB { get; set; } = 1024;

    /// <summary>サムネイルを同時に読み込むスレッド数。0 は自動（論理プロセッサ数の半分）</summary>
    public int ThumbnailLoadThreads { get; set; } = 0;

    /// <summary>フォルダのサムネイルに使う画像を探す最大の階層数（1 はフォルダの直下だけ）</summary>
    public int MaxThumbnailSearchDepth { get; set; } = 3;

    /// <summary>ZIP内の圧縮された動画などを、サムネイル作成のためにメモリへ読み込む上限（MB）</summary>
    public int MaxThumbnailBufferMB { get; set; } = 256;

    // サムネイルのキャッシュ設定
    /// <summary>保存先のフォルダは環境変数も可。空の場合は <see cref="DefaultThumbnailCacheFolder"/></summary>
    public ThumbnailCacheInfo ThumbnailCacheInfo { get; set; } = new ThumbnailCacheInfo();

    /// <summary>既定の保存先。ドキュメントは OneDrive で同期されることがあるため、LocalAppData にする</summary>
    public static string DefaultThumbnailCacheFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RadianTools", "IMV");

    /// <summary>エラーを記録するファイル</summary>
    public static string LogFilePath => Path.Combine(DefaultThumbnailCacheFolder, "IMV.log");

    /// <summary>保存先を実際のパスにしたキャッシュ設定を取得する。相対パスは、exe のあるフォルダを基準にする</summary>
    public ThumbnailCacheInfo GetResolvedThumbnailCacheInfo()
    {
        var folder = ThumbnailCacheInfo.Folder;
        return ThumbnailCacheInfo with
        {
            Folder = string.IsNullOrWhiteSpace(folder)
                ? DefaultThumbnailCacheFolder
                : Path.Combine(AppContext.BaseDirectory, Environment.ExpandEnvironmentVariables(folder.Trim()))
        };
    }

    // 一覧の並び順。フォルダごとではなく、全体で1つ
    public ThumbnailSortKey ThumbnailSortKey { get; set; } = ThumbnailSortKey.Name;
    public bool ThumbnailSortDescending { get; set; } = false;

    // ImageWindow設定
    public WindowInfo ImageWindowInfo { get; set; } = new WindowInfo();
    public ImageWindowPageMode ImageWindowPageMode { get; set; } = ImageWindowPageMode.DoubleRL;

    /// <summary>画像と動画の色を、モニターのプロファイルに合わせて表示する。多くのブラウザと同じ色になる</summary>
    public bool MatchDisplayColor { get; set; } = false;

    /// <summary>PDF の解像度（dpi）として選べる値。先頭が初期値</summary>
    public static readonly int[] PdfDpiChoices = [PagedDocument.DefaultViewDpi, 300, 400];

    /// <summary>画像ウィンドウで表示する PDF の解像度（dpi）。上げると、拡大してもぼやけにくくなる</summary>
    public int PdfDpi { get; set; } = PagedDocument.DefaultViewDpi;

    /// <summary>次と前のページの画像を先に読み込んでおくための、メモリの上限（MB）。0 は先に読み込まない</summary>
    public int ImagePrefetchMB { get; set; } = 512;

    /// <summary>「IMChgに送る」で起動する IMChg.exe のパス。まだ分からない場合は空</summary>
    public string IMChgPath { get; set; } = "";

    /// <summary>設定画面で編集するための写しを作る</summary>
    public IMVConfig Clone()
    {
        var config = (IMVConfig)MemberwiseClone();
        config.ThumbnailCacheInfo = ThumbnailCacheInfo with { };
        return config;
    }

    /// <summary>
    /// 設定画面にない項目（ウィンドウの位置や履歴など、アプリが自動で保存するもの）を、ほかの設定から写す。
    /// このような項目を増やしたら、ここにも加える
    /// </summary>
    public void CopyStateFrom(IMVConfig source)
    {
        MainWindowInfo = source.MainWindowInfo;
        ImageWindowInfo = source.ImageWindowInfo;
        TreeColumnWidth = source.TreeColumnWidth;
        LastFolder = source.LastFolder;
        AddressHistory = source.AddressHistory;
        ThumbnailSortKey = source.ThumbnailSortKey;
        ThumbnailSortDescending = source.ThumbnailSortDescending;
        IMChgPath = source.IMChgPath;
    }
}
