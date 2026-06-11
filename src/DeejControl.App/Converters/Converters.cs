using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace DeejControl.Converters;

/// <summary>bool → inverted bool (handy for IsVisible="{Binding X, Converter=InvBool}").</summary>
public class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
}

/// <summary>value?.ToString() == parameter (case-insensitive) → bool. One-way (class toggling).</summary>
public class StringEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}

/// <summary>
/// Two-way string == parameter ↔ bool, used by segmented RadioButtons.
/// Checking a radio writes the parameter back into the bound string (or int for baud).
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

/// <summary>Log direction rx/tx/sys → arrow symbol color.</summary>
public class DirectionBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value?.ToString() switch
        {
            "rx" => new SolidColorBrush(Color.Parse("#3FB950")), // green
            "tx" => new SolidColorBrush(Color.Parse("#A78BFA")), // lavender accent
            _    => new SolidColorBrush(Color.Parse("#62656F")), // faint
        };
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}

/// <summary>Log direction rx/tx/sys → arrow symbol.</summary>
public class DirectionSymbolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value?.ToString() switch
        {
            "rx" => "←",
            "tx" => "→",
            _    => "·",
        };
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}

/// <summary>Log direction → data text color (tx orange, otherwise light).</summary>
public class DirectionDataBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value?.ToString() == "tx"
            ? new SolidColorBrush(Color.Parse("#C4B5FD"))
            : new SolidColorBrush(Color.Parse("#C5D0D8"));
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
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

/// <summary>Input type → short chip label (encoder → ENC, otherwise POT).</summary>
public class InputChipTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.Equals(value?.ToString(), "encoder", StringComparison.OrdinalIgnoreCase) ? "ENC" : "POT";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}

/// <summary>Mute flag → glyph (muted → ✕, otherwise ♪).</summary>
public class MuteGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "✕" : "♪";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
