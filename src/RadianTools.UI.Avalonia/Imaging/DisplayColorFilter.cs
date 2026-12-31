using SkiaSharp;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace RadianTools.UI.Imaging;

/// <summary>
/// sRGB の色を、モニターのプロファイル（ICC）に合わせて変換する <see cref="SKColorFilter"/> を作る。
/// </summary>
/// <remarks>
/// モニターで一般的な、原色（行列）と階調（曲線）で表すプロファイルだけに対応する。
/// 計算は GPU で行うため、画素を先に変換するのと違い、画像の大きさに左右されにくい。
/// </remarks>
public static class DisplayColorFilter
{
    private const int TableSize = 1024;

    /// <summary>これより違いが小さければ、変換を省く（8 ビットの1段階の半分）</summary>
    private const double Tolerance = 0.5 / 255;

    /// <summary>sRGB の原色（D50）</summary>
    private static readonly double[] _srgb =
    [
        0.4360747, 0.3850649, 0.1430804,
        0.2225045, 0.7168786, 0.0606169,
        0.0139322, 0.0971045, 0.7141733
    ];

    // 階調の表は、sRGB の階調にした値で引く。モニターの階調は sRGB に近いことが多く、暗い色でも精度が落ちにくい
    private const string Source = """
        uniform float3x3 matrix;
        uniform shader table;

        half4 main(half4 color) {
            if (color.a <= 0.0)
                return color;

            float3 c = float3(color.rgb) / float(color.a);
            float3 linear = mix(c / 12.92, pow((c + 0.055) / 1.055, float3(2.4)), step(float3(0.04045), c));
            float3 o = clamp(matrix * linear, 0.0, 1.0);
            float3 x = mix(o * 12.92, 1.055 * pow(max(o, float3(0.000001)), float3(1.0 / 2.4)) - 0.055, step(float3(0.0031308), o));
            x = x * 1023.0 + 0.5;
            half3 result = half3(
                table.eval(float2(x.r, 0.5)).r, table.eval(float2(x.g, 0.5)).g, table.eval(float2(x.b, 0.5)).b);
            return half4(result * color.a, color.a);
        }
        """;

    /// <param name="profile">モニターのプロファイルの中身</param>
    /// <returns>変換が要らない場合（sRGB とほぼ同じ）は null</returns>
    /// <exception cref="NotSupportedException">対応していない種類のプロファイルの場合</exception>
    /// <exception cref="InvalidDataException">壊れている場合</exception>
    public static SKColorFilter? Create(byte[] profile)
    {
        double[] matrix;
        float[] table;
        try
        {
            var tags = ReadTags(profile);
            matrix = GetMatrix(profile, tags);
            table = CreateTable(
                [ReadCurve(profile, GetTag(tags, "rTRC")), ReadCurve(profile, GetTag(tags, "gTRC")), ReadCurve(profile, GetTag(tags, "bTRC"))]);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("色のプロファイルが壊れています。", ex);
        }

        return IsIdentity(matrix, table) ? null : CreateFilter(matrix, table);
    }

    private static SKColorFilter CreateFilter(double[] matrix, float[] table)
    {
        using var values = new SKBitmap(new SKImageInfo(TableSize, 1, SKColorType.RgbaF32, SKAlphaType.Unpremul));
        Marshal.Copy(table, 0, values.GetPixels(), table.Length);
        // 32 ビットの小数は、間を補えない GPU があるため、16 ビットにする
        using var pixels = values.Copy(SKColorType.RgbaF16) ?? throw new InvalidOperationException("Failed to create color table.");
        using var image = SKImage.FromBitmap(pixels);
        using var shader = image.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));

        using var builder = SKRuntimeEffect.BuildColorFilter(Source);
        // シェーダーの行列は、列ごとに並べる
        builder.Uniforms["matrix"] = Enumerable.Range(0, 9).Select(i => (float)matrix[i % 3 * 3 + i / 3]).ToArray();
        builder.Children["table"] = shader;
        return builder.Build();
    }

    private static bool IsIdentity(double[] matrix, float[] table)
    {
        for (var i = 0; i < matrix.Length; i++)
        {
            if (Math.Abs(matrix[i] - (i % 4 == 0 ? 1 : 0)) > Tolerance)
                return false;
        }
        for (var i = 0; i < table.Length; i++)
        {
            if (i % 4 != 3 && Math.Abs(table[i] - i / 4 / (TableSize - 1.0)) > Tolerance)
                return false;
        }
        return true;
    }

    /// <summary>
    /// 光の強さに直した sRGB の色を、モニターの原色の強さに変換する行列を求める。
    /// </summary>
    private static double[] GetMatrix(byte[] profile, Dictionary<string, int> tags)
    {
        var m = new double[9];
        string[] names = ["rXYZ", "gXYZ", "bXYZ"];
        for (var column = 0; column < 3; column++)
        {
            var offset = GetTag(tags, names[column]);
            for (var row = 0; row < 3; row++)
                m[row * 3 + column] = ReadFixed(profile, offset + 8 + row * 4);
        }

        var determinant =
            m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
        if (Math.Abs(determinant) < 1e-6)
            throw new InvalidDataException("色のプロファイルの原色が正しくありません。");

        double[] inverse =
        [
            m[4] * m[8] - m[5] * m[7], m[2] * m[7] - m[1] * m[8], m[1] * m[5] - m[2] * m[4],
            m[5] * m[6] - m[3] * m[8], m[0] * m[8] - m[2] * m[6], m[2] * m[3] - m[0] * m[5],
            m[3] * m[7] - m[4] * m[6], m[1] * m[6] - m[0] * m[7], m[0] * m[4] - m[1] * m[3]
        ];

        var result = new double[9];
        for (var i = 0; i < 9; i++)
        {
            for (var k = 0; k < 3; k++)
                result[i] += inverse[i / 3 * 3 + k] * _srgb[k * 3 + i % 3] / determinant;
        }
        return result;
    }

    /// <summary>
    /// sRGB の階調の値から、同じ明るさになるモニターの値を求める表を作る。
    /// </summary>
    private static float[] CreateTable(Func<double, double>[] curves)
    {
        var table = new float[TableSize * 4];
        for (var i = 0; i < TableSize; i++)
        {
            var value = i / (TableSize - 1.0);
            var brightness = value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            for (var channel = 0; channel < 3; channel++)
            {
                // 曲線は必ず右上がりなので、半分ずつ絞り込む
                double low = 0, high = 1;
                for (var n = 0; n < 24; n++)
                {
                    var middle = (low + high) / 2;
                    if (curves[channel](middle) < brightness)
                        low = middle;
                    else
                        high = middle;
                }
                table[i * 4 + channel] = (float)high;
            }
            table[i * 4 + 3] = 1;
        }
        return table;
    }

    private static Dictionary<string, int> ReadTags(byte[] profile)
    {
        var count = ReadInt(profile, 128);
        if (count is < 0 or > 1000)
            throw new InvalidDataException("色のプロファイルが壊れています。");

        var tags = new Dictionary<string, int>();
        for (var i = 0; i < count; i++)
            tags[ReadName(profile, 132 + i * 12)] = ReadInt(profile, 136 + i * 12);
        return tags;
    }

    private static int GetTag(Dictionary<string, int> tags, string name)
        => tags.TryGetValue(name, out var offset)
            ? offset
            : throw new NotSupportedException($"対応していない種類の色のプロファイルです（{name} がありません）。");

    /// <summary>
    /// 階調の曲線を読み取る。モニターの値から、光の強さを求める関数にする。
    /// </summary>
    private static Func<double, double> ReadCurve(byte[] profile, int offset)
    {
        switch (ReadName(profile, offset))
        {
            case "curv":
                var count = ReadInt(profile, offset + 8);
                if (count == 0)
                    return x => x;
                if (count == 1)
                {
                    var gamma = ReadUShort(profile, offset + 12) / 256.0;
                    return x => Math.Pow(x, gamma);
                }

                var values = new double[count];
                for (var i = 0; i < count; i++)
                    values[i] = ReadUShort(profile, offset + 12 + i * 2) / 65535.0;
                return x =>
                {
                    var position = x * (count - 1);
                    var index = Math.Min((int)position, count - 2);
                    return values[index] + (values[index + 1] - values[index]) * (position - index);
                };

            case "para":
                var type = ReadUShort(profile, offset + 8);
                int[] lengths = [1, 3, 4, 5, 7];
                if (type >= lengths.Length)
                    break;
                var p = new double[7];
                for (var i = 0; i < lengths[type]; i++)
                    p[i] = ReadFixed(profile, offset + 12 + i * 4);

                var (g, a, b, c, d, e, f) = (p[0], p[1], p[2], p[3], p[4], p[5], p[6]);
                return type switch
                {
                    0 => x => Math.Pow(x, g),
                    1 => x => x >= -b / a ? Math.Pow(a * x + b, g) : 0,
                    2 => x => x >= -b / a ? Math.Pow(a * x + b, g) + c : c,
                    3 => x => x >= d ? Math.Pow(a * x + b, g) : c * x,
                    _ => x => x >= d ? Math.Pow(a * x + b, g) + e : c * x + f
                };
        }
        throw new NotSupportedException("対応していない種類の色のプロファイルです（階調の形式）。");
    }

    private static int ReadInt(byte[] data, int offset) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));

    private static ushort ReadUShort(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));

    private static double ReadFixed(byte[] data, int offset) => ReadInt(data, offset) / 65536.0;

    private static string ReadName(byte[] data, int offset) => System.Text.Encoding.ASCII.GetString(data, offset, 4);
}
