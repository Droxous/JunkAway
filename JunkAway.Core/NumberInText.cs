namespace JunkAway.Core;

/// <summary>Reads what the player typed into a field that shows its number as part of a phrase.</summary>
public static class NumberInText
{
    /// <returns>The digits of the text as one number of at most the given size. Null without any digits, as the player may not be done yet.</returns>
    public static int? Read(string text, int max)
    {
        long? number = null;
        foreach (var digit in text.Where(char.IsAsciiDigit))
            number = Math.Min(((number ?? 0) * 10) + (digit - '0'), max);
        return (int?)number;
    }
}
