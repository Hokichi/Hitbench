using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Hitbench.Core.Entities;

namespace Hitbench.Resources.Converters;

public sealed class OHsMidiTrackColorBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (!RgbColor.TryParse(value as string, out var color)) return Binding.DoNothing;
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
