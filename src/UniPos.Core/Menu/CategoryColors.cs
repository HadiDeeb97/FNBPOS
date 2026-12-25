using System.Globalization;

namespace UniPos.Core.Menu;

/// <summary>
/// The colours of the item cards on the touch register. A category without a colour of its own always gets the same one,
/// so the register looks finished before anybody sets anything up.
/// </summary>
public static class CategoryColors
{
    /// <summary>What can be picked: far enough apart to tell at a glance, and dark enough for white text.</summary>
    public static IReadOnlyList<string> Palette { get; } =
    [
        "#B45309", "#0F766E", "#BE123C", "#1D4ED8", "#6D28D9", "#15803D",
        "#C2410C", "#0E7490", "#A21CAF", "#4D7C0F", "#7C2D12", "#475569",
    ];

    /// <summary>The colour shown for a category: its own, or a steady one from the palette.</summary>
    public static string For(string? color, int categoryId) =>
        Normalize(color) ?? Palette[(int)((uint)categoryId % (uint)Palette.Count)];

    /// <summary>"#0f766e" → "#0F766E"; null when it isn't a colour written that way.</summary>
    public static string? Normalize(string? color)
    {
        var text = color?.Trim();
        return text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit) ? text.ToUpperInvariant() : null;
    }

    /// <summary>Whether white text on it is easy to read (WCAG contrast of 4.5 or more); dark text is used otherwise.</summary>
    public static bool NeedsWhiteText(string color)
    {
        if (Normalize(color) is not { } c) return true;
        double Channel(int at)
        {
            var v = int.Parse(c.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        var luminance = 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
        return 1.05 / (luminance + 0.05) >= 4.5;
    }
}
