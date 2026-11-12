using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Assistent;

public sealed class TreeContentWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double width || !double.IsFinite(width))
        {
            return DependencyProperty.UnsetValue;
        }

        var inset = parameter is string parameterText &&
                    double.TryParse(parameterText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedInset)
            ? parsedInset
            : 0;

        return Math.Max(0, width - inset);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
