using System.Globalization;

namespace RadianTools.UI.IO;

/// <summary>
/// 名前の絞り込みの条件。空白で区切ると、すべての語を含むものに絞る。大文字と小文字、全角と半角、ひらがなとカタカナは区別しない
/// </summary>
public sealed class NameFilter(string? text)
{
    private static readonly CompareInfo _compare = CultureInfo.InvariantCulture.CompareInfo;

    private readonly string[] _terms = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>条件がなく、すべてに一致するかどうか</summary>
    public bool IsEmpty => _terms.Length == 0;

    public bool IsMatch(string name) => _terms.All(x => _compare.IndexOf(
        name, x, CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType) >= 0);
}
