using System.Globalization;
using System.Text.RegularExpressions;

namespace LoadShedding.Core;

/// <summary>Shows and reads times of day, as 14:00 or 2:00 PM.</summary>
public static partial class Clock
{
    /// <summary>What Windows itself uses, until the user chooses.</summary>
    public static bool WindowsUses12 { get; } = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('h');
    public static bool Use12 { get; set; } = WindowsUses12;

    private static string Format => Use12 ? "h:mm tt" : "HH:mm";

    public static string Show(TimeOnly t) => t.ToString(Format, CultureInfo.InvariantCulture);
    public static string Show(DateTime t) => t.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads "14:00", "2:00 PM" or "2pm", whichever way times are shown. With the 12-hour clock, "2:00" alone is refused:
    /// guessing wrong would move the power-off by twelve hours.
    /// </summary>
    public static bool TryRead(string text, out TimeOnly time)
    {
        time = default;
        var m = Pattern().Match(text);
        if (!m.Success) return false;
        int h = int.Parse(m.Groups[1].Value), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        string half = m.Groups[3].Value.ToLowerInvariant();
        if (min > 59) return false;
        if (half != "")
        {
            if (h is < 1 or > 12) return false;
            h = h % 12 + (half == "p" ? 12 : 0);
        }
        else if (h > 23 || !m.Groups[2].Success || (Use12 && h is >= 1 and <= 12)) return false;
        time = new(h, min);
        return true;
    }

    [GeneratedRegex(@"^\s*([0-9]{1,2})(?:[:.]([0-9]{2}))?\s*(?:([ap])\.?\s?m\.?)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
