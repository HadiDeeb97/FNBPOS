using UniPos.Core.Text;

namespace UniPos.Tests;

/// <summary>The number keys on the screen of a touch till.</summary>
public class NumberKeysTests
{
    /// <summary>Presses keys one after the other in a box; "|" in the texts is the caret, "[...]" what is selected.</summary>
    private static string Press(string box, params string[] keys)
    {
        var start = box.IndexOfAny(['|', '[']);
        var end = box.IndexOf(']');
        var text = box.Replace("|", "").Replace("[", "").Replace("]", "");
        var length = end < 0 ? 0 : end - start - 1;
        foreach (var key in keys)
        {
            (text, var fromEnd) = NumberKeys.Press(text, start, length, key, ",", ".");
            (start, length) = (text.Length - fromEnd, 0);
        }
        return text.Insert(start, "|");
    }

    [Theory]
    [InlineData("|", "5|", "5")]
    [InlineData("[25.00]", "7|", "7")] // a box opens with its amount selected: the first key replaces it
    [InlineData("1|2", "15|2", "5")]
    [InlineData("0|", "5|", "5")]
    [InlineData("0|", "0|", "0")]
    [InlineData("|", "0|", "000")]
    [InlineData("5|", "5000|", "000")]
    [InlineData("0.|", "0.05|", "0", "5")]
    public void Digits(string box, string after, params string[] keys) => Assert.Equal(after, Press(box, keys));

    [Theory]
    [InlineData("|", "0.|", ".")]
    [InlineData("[25]", "0.5|", ".", "5")]
    [InlineData("12|", "12.5|", ".", "5")]
    [InlineData("12.5|", "12.5|", ".")] // one is enough
    [InlineData("[12.5]", "0.|", ".")]
    public void DecimalPoint(string box, string after, params string[] keys) => Assert.Equal(after, Press(box, keys));

    [Theory]
    [InlineData("125|", "12|", "back")]
    [InlineData("1|", "|", "back")]
    [InlineData("|", "|", "back")]
    [InlineData("[125]", "|", "back")]
    [InlineData("1[2]5", "1|5", "back")]
    [InlineData("1,250|", "|", "clear")]
    public void Deleting(string box, string after, params string[] keys) => Assert.Equal(after, Press(box, keys));

    [Theory]
    [InlineData("1,250|", "12,500|", "0")]
    [InlineData("1,250|", "125|", "back")]
    [InlineData("1,|250", "|250", "back")] // the mark alone would come back: the 1 before it goes
    [InlineData("12,|500", "1,|500", "back")] // still grouped once its own mark went with the 2
    [InlineData("1,250,000|", "1,250,000,000|", "000")]
    public void PoundsStayGrouped(string box, string after, params string[] keys) => Assert.Equal(after, Press(box, keys));

    [Fact]
    public void AnotherDecimalMarkIsTyped()
    {
        Assert.Equal(("12,", 0), NumberKeys.Press("12", 2, 0, NumberKeys.Point, ".", ","));
        Assert.Equal(("1.250,5", 0), NumberKeys.Press("1.250,", 6, 0, "5", ".", ","));
    }
}
