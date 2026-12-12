namespace VailITTopUsage.UI;

/// <summary>Colours and fonts used by the window. The chart colours are the same as in the reports.</summary>
internal static class Theme
{
    public static readonly Color[] Series = SvgCharts.Palette.Select(ColorTranslator.FromHtml).ToArray();
    public static readonly Color Grey = ColorTranslator.FromHtml(SvgCharts.Grey);
    public static readonly Color Text1 = ColorTranslator.FromHtml(SvgCharts.TextPrimary);
    public static readonly Color Text2 = ColorTranslator.FromHtml(SvgCharts.TextSecondary);
    public static readonly Color Grid = ColorTranslator.FromHtml(SvgCharts.GridColor);
    public static readonly Color Surface = Color.White;
    public static readonly Color Page = ColorTranslator.FromHtml("#f6f6f4");
    public static readonly Color Border = ColorTranslator.FromHtml("#e6e6e6");

    public static Color SeriesColor(int slot) => slot is >= 0 and < 8 ? Series[slot] : Grey;

    public static readonly Font Small = new("Segoe UI", 8.25f);
    public static readonly Font Normal = new("Segoe UI", 9f);
    public static readonly Font Bold = new("Segoe UI Semibold", 9f);
    public static readonly Font Big = new("Segoe UI Semibold", 16f);
}

/// <summary>Assigns each app a fixed chart colour for as long as it is on screen (colour follows the app, not its rank).</summary>
internal sealed class ColorSlots
{
    private readonly Dictionary<string, int> _slots = [];

    /// <summary>Gives every key in <paramref name="keys"/> a slot, reusing free slots; keys not listed lose theirs.</summary>
    public void Assign(IReadOnlyList<string> keys)
    {
        foreach (var k in _slots.Keys.Where(k => !keys.Contains(k)).ToList()) _slots.Remove(k);
        foreach (var k in keys)
        {
            if (_slots.ContainsKey(k)) continue;
            int free = Enumerable.Range(0, 8).FirstOrDefault(i => !_slots.ContainsValue(i), -1);
            if (free >= 0) _slots[k] = free;
        }
    }

    public int this[string key] => _slots.TryGetValue(key, out int s) ? s : -1;
}
