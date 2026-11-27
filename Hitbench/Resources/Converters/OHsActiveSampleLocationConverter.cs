using System.Globalization;
using System.Windows.Data;
using Hitbench.Resources.DataModels;

namespace Hitbench.Resources.Converters;

public sealed class OHsActiveSampleLocationConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is SampleBrowserLocation && ReferenceEquals(values[0], values[1]);

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        targetTypes.Select(_ => Binding.DoNothing).ToArray();
}
