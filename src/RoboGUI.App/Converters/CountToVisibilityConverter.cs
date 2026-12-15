using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RoboGUI.App.Converters;

/// <summary>集合元素个数大于 0 时显示，否则折叠（用于 Tab 头徽标）。</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int count && count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
