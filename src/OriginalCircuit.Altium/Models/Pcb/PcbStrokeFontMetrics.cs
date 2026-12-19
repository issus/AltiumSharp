namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Measures text set in Altium's stroke fonts (<see cref="PcbStrokeFont"/>), as the renderers lay it
/// out: in text heights, with the first character's cell at x = 0 and the last line's baseline at
/// y = 0. Lines after the first step down by <see cref="LineSpacing"/>; they are laid out upwards from
/// the last, so the first line is the highest.
/// </summary>
public static partial class PcbStrokeFontMetrics
{
    /// <summary>The distance between the baselines of multi-line stroke text, in text heights.</summary>
    public const double LineSpacing = 1.68;

    // Width used for characters absent from the per-character width table.
    private const float DefaultStrokeWidth = 0.6665f;
    // Sans-serif derives its advance from width + a fixed spacing rather than the advance table.
    private const float SansSerifCharSpacing = 0.2060f;

    /// <summary>How far the cursor moves after <paramref name="ch"/>, in text heights.</summary>
    public static double Advance(char ch, PcbStrokeFont font)
    {
        int code = ch;
        var (widths, advances, _) = TablesFor(font);
        float width = widths.TryGetValue(code, out var w) ? w : DefaultStrokeWidth;
        float advance = font == PcbStrokeFont.SansSerif
            ? width + SansSerifCharSpacing
            : (advances.TryGetValue(code, out var a) ? a : width);
        return advance > 0f ? advance : 0f;
    }

    /// <summary>The advance of the widest line of <paramref name="text"/>, in text heights.</summary>
    public static double MeasureWidth(string? text, PcbStrokeFont font)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        double max = 0;
        foreach (var line in Lines(text))
        {
            double cursor = 0;
            foreach (var ch in line)
                cursor += Advance(ch, font);
            max = System.Math.Max(max, cursor);
        }
        return max;
    }

    /// <summary>
    /// The box around the strokes' centre lines of <paramref name="text"/>, in text heights (add half the
    /// stroke width all round for the ink), or <see langword="null"/> when nothing is drawn.
    /// </summary>
    public static (double MinX, double MinY, double MaxX, double MaxY)? MeasureInk(string? text, PcbStrokeFont font)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var (_, _, ink) = TablesFor(font);
        var lines = Lines(text);
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int li = 0; li < lines.Length; li++)
        {
            double y = LineSpacing * (lines.Length - 1 - li);
            double cursor = 0;
            foreach (var ch in lines[li])
            {
                if (ink.TryGetValue(ch, out var g))
                {
                    minX = System.Math.Min(minX, cursor + g.MinX); maxX = System.Math.Max(maxX, cursor + g.MaxX);
                    minY = System.Math.Min(minY, y + g.MinY); maxY = System.Math.Max(maxY, y + g.MaxY);
                }
                cursor += Advance(ch, font);
            }
        }
        return minX <= maxX ? (minX, minY, maxX, maxY) : null;
    }

    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static (IReadOnlyDictionary<int, float> Widths, IReadOnlyDictionary<int, float> Advances,
        IReadOnlyDictionary<int, (float MinX, float MaxX, float MinY, float MaxY)> Ink) TablesFor(PcbStrokeFont font) => font switch
    {
        PcbStrokeFont.SansSerif => (SansSerifWidths, SansSerifAdvances, SansSerifInk),
        PcbStrokeFont.Serif => (SerifWidths, SerifAdvances, SerifInk),
        _ => (DefaultWidths, DefaultAdvances, DefaultInk),
    };
}
