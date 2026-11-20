using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace DeejControl.Converters;

/// <summary>bool → inverted bool (handy for IsVisible="{Binding X, Converter=InvBool}").</summary>
public class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
}

/// <summary>
/// Two-way value == parameter ↔ bool, used by segmented RadioButtons (nav tabs, input type,
/// LED mode, OSD duration…). Checking a radio writes the parameter back into the bound
/// property — as an int when the target is an int (OSD timeout, baud).
/// </summary>
public class StringEqBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true) return BindingOperations.DoNothing;
        var str = parameter?.ToString() ?? "";
        if ((targetType == typeof(int) || targetType == typeof(int?)) && int.TryParse(str, out var n))
            return n;
        return str;
    }
}

/// <summary>bool → one of two strings passed as "TrueText|FalseText".</summary>
public class BoolSelectConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (parameter?.ToString() ?? "|").Split('|');
        var t = parts.Length > 0 ? parts[0] : "";
        var f = parts.Length > 1 ? parts[1] : "";
        return value is true ? t : f;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
