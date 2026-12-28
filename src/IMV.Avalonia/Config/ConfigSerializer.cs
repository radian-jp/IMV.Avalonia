using System.Reflection;

namespace IMV.Config;

/// <summary>
/// 設定情報シリアライザ基本クラス
/// </summary>
/// <typeparam name="T">設定情報クラス</typeparam>
public abstract class ConfigSerializer<T>
    where T : new()
{
    public string FilePath { get; }

    /// <summary>設定ファイルがあるかどうか。一度も保存していない場合は false</summary>
    public bool Exists => File.Exists(FilePath);

    /// <summary>壊れていて読み取れなかった設定ファイルの移動先</summary>
    public string BrokenFilePath => FilePath + ".broken";

    /// <summary>
    /// コンストラクタ
    /// </summary>
    /// <param name="filePath">設定ファイルのファイルパス</param>
    public ConfigSerializer(string filePath)
    {
        FilePath = filePath;
    }

    /// <summary>
    /// エントリポイントアセンブリのCompany, Productから保存先ファイル名を取得する。
    /// </summary>
    /// <returns>保存先ファイルのパス</returns>
    public static string GetPrivateDocumentFileName(string extention)
    {
        var asm = Assembly.GetEntryAssembly()!;
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            asm.Company(),
            asm.Product(),
            asm.Product() + extention
            );
    }

    /// <summary>
    /// 設定を読み込む。
    /// </summary>
    /// <returns>設定情報オブジェクト</returns>
    public abstract T Load();

    /// <summary>
    /// 設定を保存する。
    /// </summary>
    /// <param name="obj">設定情報オブジェクト</param>
    public abstract void Save(T obj);

    /// <summary>
    /// 設定ファイルを削除する。壊れていて別の名前で残したものも削除する。
    /// </summary>
    public void DeleteFile()
    {
        foreach (var filePath in new[] { FilePath, BrokenFilePath })
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
    }
}
