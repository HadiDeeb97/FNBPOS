using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using UniPos.Core.Entities;
using UniPos.Core.Menu;
using UniPos.Desktop.Converters;

namespace UniPos.Desktop.Infrastructure;

/// <summary>The colour of a category on the touch register (its own or a steady one), and the text colour to read on it.</summary>
public static class CategoryBrush
{
    private static readonly SolidColorBrush Dark = HexBrushConverter.For("#0F172A")!;

    public static SolidColorBrush For(int categoryId, Category? category) =>
        HexBrushConverter.For(CategoryColors.For(category?.Color, categoryId))!;

    public static SolidColorBrush TextFor(int categoryId, Category? category) =>
        CategoryColors.NeedsWhiteText(CategoryColors.For(category?.Color, categoryId)) ? Brushes.White : Dark;
}

/// <summary>A category → its colour; "text" as parameter gives the text colour on it. "All" (no id) has the app's own.</summary>
public sealed class CategoryBrushConverter : IValueConverter
{
    /// <summary>The app's main colour, for "All".</summary>
    private static readonly SolidColorBrush All = HexBrushConverter.For("#0F766E")!;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not Category category ? null
        : parameter is "text" ? (category.Id == 0 ? Brushes.White : CategoryBrush.TextFor(category.Id, category))
        : category.Id == 0 ? All : CategoryBrush.For(category.Id, category);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
