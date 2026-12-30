using System.Globalization;
using System.Text;

namespace IMV.State;

/// <summary>
/// 表示倍率と、入力欄の文字（63.5% など）の変換。画像の1ピクセルが画面の1ピクセルになる大きさを 1 とする
/// </summary>
public static class ZoomText
{
    public static string Format(double scale)
    {
        var percent = scale * 100;
        var format = percent < 10 ? "0.##" : percent < 100 ? "0.#" : "0";
        return percent.ToString(format, CultureInfo.InvariantCulture) + "%";
    }

    /// <returns>倍率。数字として読めない場合と、0 以下の場合は null</returns>
    public static double? Parse(string? text)
    {
        // 日本語入力のままの、全角の数字と「％」も受け付ける
        var number = (text ?? "").Normalize(NormalizationForm.FormKC).Trim().TrimEnd('%');
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
            && double.IsFinite(percent) && percent > 0
                ? percent / 100
                : null;
    }
}
