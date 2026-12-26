using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.IO;

namespace IMV.Config;

public class JsonConfigSerializer<T> : ConfigSerializer<T>
    where T : new()
{
    private readonly JsonTypeInfo<T> _typeInfo;

    /// <summary>
    /// コンストラクタ
    /// </summary>
    /// <param name="typeInfo">ソース生成された型情報（NativeAOT ではリフレクションによる変換を使えないため）</param>
    public JsonConfigSerializer(JsonTypeInfo<T> typeInfo) : base(GetPrivateDocumentFileName(".config.json"))
    {
        _typeInfo = typeInfo;
    }

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public JsonConfigSerializer(JsonTypeInfo<T> typeInfo, string filePath) : base(filePath)
    {
        _typeInfo = typeInfo;
    }

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public JsonConfigSerializer(JsonTypeInfo<T> typeInfo, string filePath, Encoding encoding) : base(filePath, encoding)
    {
        _typeInfo = typeInfo;
    }

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    /// <returns></returns>
    public override T Load()
    {
        if (!File.Exists(FilePath))
        {
            return new T();
        }

        using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read))
        {
            var result = JsonSerializer.Deserialize(stream, _typeInfo);
            return  result ?? new T();
        }
    }

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    /// <param name="config"></param>
    public override void Save(T config)
    {
        var dirName = Path.GetDirectoryName(FilePath);
        if (dirName != null && !Directory.Exists(dirName))
        {
            Directory.CreateDirectory(dirName);
        }

        using (var stream = new FileStream(FilePath, FileMode.Create, FileAccess.Write))
        {
            JsonSerializer.Serialize(stream, config, _typeInfo);
        }
    }
}
