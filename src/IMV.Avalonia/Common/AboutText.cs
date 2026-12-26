using Avalonia.Platform;
using System.Reflection;
using System.Text;

namespace IMV.Common;

/// <summary>
/// 作者とライセンスの情報を、exe に埋め込んだ文書から作成する
/// </summary>
public static class AboutText
{
    private const string RepositoryUrl = "https://github.com/radian-jp/IMV.Avalonia";
    private const string LicenseFolder = "avares://IMV/third-party-licenses/";

    public static string Create()
    {
        var assembly = typeof(AboutText).Assembly;
        var author = assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;

        var text = new StringBuilder();
        text.AppendLine($"IMV {assembly.GetName().Version?.ToString(3)}");
        text.AppendLine($"作者: radian ({author})");
        text.AppendLine(RepositoryUrl);

        AppendHeader(text, "IMV のライセンス（Unlicense）");
        text.AppendLine(Read("avares://IMV/LICENSE"));

        AppendMarkdown(text, Read(LicenseFolder + "README.md"));

        var files = AssetLoader.GetAssets(new Uri(LicenseFolder), null)
            .Select(x => Path.GetFileName(x.AbsolutePath))
            .Where(x => x != "README.md")
            .Order(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            AppendHeader(text, file);
            text.AppendLine(Read(LicenseFolder + file));
        }

        return text.ToString();
    }

    private static string Read(string uri)
    {
        using var reader = new StreamReader(AssetLoader.Open(new Uri(uri)));
        return reader.ReadToEnd().Trim('\r', '\n');
    }

    private static void AppendHeader(StringBuilder text, string title)
    {
        text.AppendLine();
        text.AppendLine(new string('=', 60));
        text.AppendLine(title);
        text.AppendLine(new string('=', 60));
        text.AppendLine();
    }

    /// <summary>
    /// 見出しと表を、記号のない読みやすい形にして追加する
    /// </summary>
    private static void AppendMarkdown(StringBuilder text, string markdown)
    {
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("# "))
            {
                AppendHeader(text, line[2..]);
            }
            else if (line.StartsWith("## "))
            {
                text.AppendLine("■ " + line[3..]);
            }
            else if (line.StartsWith('|'))
            {
                // 名称、バージョン、ライセンス、文書
                var cells = line.Trim('|').Split('|', StringSplitOptions.TrimEntries);
                if (cells is not [var name, var version, var license, var documents] || name == "名称" || name.StartsWith("---"))
                    continue;

                text.AppendLine(version == "-" ? name : $"{name} {version}");
                text.AppendLine($"    ライセンス: {license}");
                text.AppendLine($"    文書: {documents}");
            }
            else
            {
                text.AppendLine(line.Replace("`", ""));
            }
        }
    }
}
