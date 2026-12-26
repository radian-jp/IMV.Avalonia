using Avalonia.Data.Converters;
using Avalonia.Media;
using RadianTools.UI.ViewModels;
using System.Globalization;

namespace RadianTools.UI.Controls;

/// <summary>
/// アイテムの種類から、左上に表示するアイコンを選ぶコンバーター
/// </summary>
public sealed class ThumbnailItemIconConverter : IValueConverter
{
    public IImage? Folder { get; set; }
    public IImage? Zip { get; set; }
    public IImage? Pdf { get; set; }
    public IImage? MultiPageImage { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            ThumbnailItemKind.Folder => Folder,
            ThumbnailItemKind.Zip => Zip,
            ThumbnailItemKind.Pdf => Pdf,
            ThumbnailItemKind.MultiPageImage => MultiPageImage,
            _ => null
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
