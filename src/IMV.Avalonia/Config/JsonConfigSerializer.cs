using RadianTools.UI.Logging;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace IMV.Config;

public class JsonConfigSerializer<T> : ConfigSerializer<T>
    where T : new()
{
    private readonly JsonTypeInfo<T> _typeInfo;

    /// <summary>
    /// コンストラクタ
    /// </summary>
    /// <param name="typeInfo">ソース生成された型情報（NativeAOT ではリフレクションによる変換を使えないため）</param>
    /// <param name="filePath">設定ファイルのファイルパス。null の場合は既定の保存先</param>
    public JsonConfigSerializer(JsonTypeInfo<T> typeInfo, string? filePath = null)
        : base(filePath ?? GetPrivateDocumentFileName(".config.json"))
    {
        _typeInfo = typeInfo;
    }

    /// <summary>
    /// <inheritdoc/>
    /// 壊れていて読み取れない場合は、<see cref="ConfigSerializer{T}.BrokenFilePath"/> に移し、初期設定を返す。
    /// </summary>
    /// <returns></returns>
    public override T Load()
    {
        if (!File.Exists(FilePath))
        {
            return new T();
        }

        try
        {
            using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read))
            {
                var result = JsonSerializer.Deserialize(stream, _typeInfo);
                return  result ?? new T();
            }
        }
        catch (JsonException ex)
        {
            Logger.Shared.Error($"設定ファイルを読み取れないため、初期設定を使用します。元のファイル: {BrokenFilePath}\n{ex}");
        }

        try
        {
            File.Move(FilePath, BrokenFilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Shared.Error(ex.ToString());
        }
        return new T();
    }

    /// <summary>
    /// <inheritdoc/>
    /// 書き込みの途中で終了しても元の設定が残るよう、別のファイルに書き込んでから置き換える。
    /// </summary>
    /// <param name="config"></param>
    public override void Save(T config)
    {
        var dirName = Path.GetDirectoryName(FilePath);
        if (dirName != null && !Directory.Exists(dirName))
        {
            Directory.CreateDirectory(dirName);
        }

        var tempPath = FilePath + ".tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, config, _typeInfo);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 残っても、次に保存するときに上書きされる
            }
            throw;
        }
    }
}
