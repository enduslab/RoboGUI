using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RoboGUI.App.Converters;

public sealed class DepthToThicknessConverter : IValueConverter
{
    public double Step { get; set; } = 14;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int depth && depth > 0 ? new Thickness(depth * Step, 0, 0, 0) : new Thickness(0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
