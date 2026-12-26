using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;

namespace IMV.Config;

/// <summary>
/// 設定ファイルの読み書きに使う型情報（ソース生成）
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(IMVConfig))]
internal partial class IMVConfigJsonContext : JsonSerializerContext
{
    /// <summary>日本語をエスケープせずに書き込む設定にした型情報</summary>
    public static JsonTypeInfo<IMVConfig> ConfigTypeInfo
        => new IMVConfigJsonContext(new JsonSerializerOptions(Default.Options)
        {
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        }).IMVConfig;
}
