using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;

namespace UniPos.Desktop.Converters;

/// <summary>Currency symbol used by <see cref="MoneyConverter"/>; updated when settings load or change.</summary>
public static class CurrencyFormat
{
    public static string Symbol { get; set; } = "$";
    public static string Format(decimal value) => Money.Format(value, Symbol);

    /// <summary>"1,567,000 LBP" in the screen language.</summary>
    public static string Lbp(decimal value) => Core.Pricing.Lbp.Format(value);
}

/// <summary>Formats a number of Lebanese pounds ("1,567,000 LBP").</summary>
public sealed class LbpConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        decimal d => CurrencyFormat.Lbp(d),
        int i => CurrencyFormat.Lbp(i),
        null => "",
        _ => value.ToString() ?? "",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class MoneyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        decimal d => CurrencyFormat.Format(d),
        double d => CurrencyFormat.Format((decimal)d),
        int i => CurrencyFormat.Format(i),
        null => "",
        _ => value.ToString() ?? "",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Visible when every value is true.</summary>
public sealed class AllTrueToVisibilityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.All(v => v is true) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>true -> Visible. Pass "invert" as parameter to flip.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (parameter is "invert") flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility.Visible ^ parameter is "invert";
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Non-null (and non-empty string/collection) -> Visible. "invert" flips.</summary>
public sealed class HasValueToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value switch
        {
            null => false,
            string s => s.Length > 0,
            int i => i != 0,
            decimal d => d != 0,
            ICollection c => c.Count > 0,
            _ => true,
        };
        if (parameter is "invert") has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Compares an enum/value to the parameter; used for RadioButton groups bound to an enum.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && parameter is not null && value.ToString() == parameter.ToString();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string s ? Enum.Parse(targetType, s) : Binding.DoNothing;
}

/// <summary>Translated name of an enum value (see <see cref="Loc.EnumText"/>).</summary>
public sealed class EnumDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum e ? Loc.EnumText(e) : value?.ToString() ?? "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"Morgan Manager" -> "MM", for avatar circles.</summary>
public sealed class InitialsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var words = (value as string ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(words.Take(2).Select(w => char.ToUpper(w[0], culture)));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"D:\\Backups\\UniPOS_20261014-180000.bak" -> just the file name (the full path goes in a tooltip).</summary>
public sealed class FileNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string path && path.Length > 0 ? System.IO.Path.GetFileName(path) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Negative numbers -> red-ish brush key name used for variance display.</summary>
public sealed class SignToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var d = value switch { decimal m => m, int i => i, _ => 0m };
        var key = d < 0 ? "DangerBrush" : d > 0 ? "SuccessBrush" : "TextBrush";
        return Application.Current.TryFindResource(key) ?? DependencyProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>True when every bound value is equal (e.g. an item and the selected item, for a radio button in a list).</summary>
public sealed class AllEqualConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length > 0 && values.All(v => Equals(v, values[0]));

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        targetTypes.Select(_ => Binding.DoNothing).ToArray();
}

/// <summary>
/// A date the way this PC writes it (see <see cref="Core.Text.DateText"/>). Parameter: "date", "time", "day" (weekday and
/// date), "daytime" (weekday, date and time), "long", "month" (month and year); none gives date and time.
/// </summary>
public sealed class DateTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is DateTimeOffset offset) value = offset.LocalDateTime;
        if (value is not DateTime date) return "";
        return (parameter as string) switch
        {
            "date" => Core.Text.DateText.Date(date),
            "time" => Core.Text.DateText.Time(date),
            "day" => Core.Text.DateText.WithDay(date, Core.Text.DateText.Date(date)),
            "daytime" => Core.Text.DateText.WithDay(date, Core.Text.DateText.DateTime(date)),
            "long" => Core.Text.DateText.LongDate(date),
            "month" => date.ToString("Y", CultureInfo.CurrentCulture),
            _ => Core.Text.DateText.DateTime(date),
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A sale's payment methods on one line: "Card + Cash".</summary>
public sealed class PaymentMethodsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is IEnumerable<Payment> payments
            ? string.Join(" + ", payments.Where(p => p.Amount > 0).Select(p => p.Method).Distinct().Select(m => Loc.EnumText(m)))
            : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A note on one line for a table cell (its lines joined with " · "); the whole note goes in the tooltip.</summary>
public sealed class OneLineConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text
            ? string.Join(" · ", text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
