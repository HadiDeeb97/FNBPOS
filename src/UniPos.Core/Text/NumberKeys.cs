namespace UniPos.Core.Text;

/// <summary>What a key of the on-screen number pad does to the text of a number box, as typing it on a keyboard would.</summary>
public static class NumberKeys
{
    public const string Back = "back";
    public const string Clear = "clear";
    public const string Point = ".";

    /// <param name="text">The box's text, with <paramref name="start"/> and <paramref name="length"/> the part selected in it.</param>
    /// <param name="key">A digit, "000", <see cref="Point"/>, <see cref="Back"/> or <see cref="Clear"/>.</param>
    /// <param name="group">The thousands mark ("," in "1,000").</param>
    /// <param name="point">The decimal mark, typed whatever the key shows.</param>
    /// <returns>The new text, and the caret counted from its end: grouping the thousands again doesn't move that.</returns>
    public static (string Text, int CaretFromEnd) Press(string text, int start, int length, string key, string group, string point)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        var (before, after) = (text[..start], text[(start + length)..]);
        switch (key)
        {
            case Clear:
                return ("", 0);
            case Back when length == 0:
                // The thousands mark alone would come straight back: the digit before it goes.
                if (group.Length > 0 && before.EndsWith(group, StringComparison.Ordinal)) before = before[..^group.Length];
                if (before.Length > 0) before = before[..^1];
                break;
            case Back:
                break;
            case Point:
                if ((before + after).Contains(point, StringComparison.Ordinal)) return (text, after.Length);
                before = (before.Length == 0 ? "0" : before) + point;
                break;
            default:
                // A lone 0 is replaced, and zeros in front of nothing are one zero.
                if (before == "0") before = "";
                before += before.Length == 0 && key.All(c => c == '0') ? "0" : key;
                break;
        }
        var result = before + after;
        if (group.Length > 0 && text.Contains(group, StringComparison.Ordinal)) result = DigitGroups.Format(result, group, point) ?? result;
        return (result, Math.Min(after.Length, result.Length));
    }
}
