using OriginalCircuit.Altium.Models.Pcb;

namespace OriginalCircuit.Altium.Rendering;

/// <summary>
/// Lays out text using Altium's built-in stroke (vector) fonts, ported from altium_monkey's
/// <c>StrokeTextRenderer</c>. Produces line segments in a normalized coordinate space where the
/// text height is 1.0, the baseline is at y=0, and glyphs grow in +x (right) and +y (up).
/// Callers scale by the desired height and map into screen space.
/// </summary>
internal static class AltiumStrokeFont
{
    /// <summary>Altium stroke font styles (PCB TEXT <c>stroke_font_type</c>: 1=Default, 2=Sans, 3=Serif).</summary>
    internal enum Style
    {
        /// <summary>Default Altium stroke font.</summary>
        Default,
        /// <summary>Sans-serif stroke font.</summary>
        SansSerif,
        /// <summary>Serif stroke font.</summary>
        Serif,
    }

    // Native PCB stroke multiline text steps ~1.68x the glyph height between baselines.
    private const float MultilineSpacingFactor = (float)PcbStrokeFontMetrics.LineSpacing;

    /// <summary>A single stroke segment in normalized units (height = 1.0, baseline y=0, +y up).</summary>
    internal readonly record struct Segment(float X1, float Y1, float X2, float Y2);

    /// <summary>Maps a <see cref="PcbStrokeFont"/> to the corresponding stroke style.</summary>
    internal static Style FromStrokeFont(PcbStrokeFont font) => font switch
    {
        PcbStrokeFont.SansSerif => Style.SansSerif,
        PcbStrokeFont.Serif => Style.Serif,
        _ => Style.Default,
    };

    /// <summary>
    /// Lays out <paramref name="text"/> into normalized stroke segments. <paramref name="advanceWidth"/>
    /// receives the widest line's total advance (normalized units), for justification/measurement.
    /// </summary>
    internal static List<Segment> Layout(string text, Style style, out float advanceWidth)
    {
        var segments = new List<Segment>();
        advanceWidth = 0f;
        if (string.IsNullOrEmpty(text)) return segments;

        var glyphs = GlyphsFor(style);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int n = lines.Length;
        for (int li = 0; li < n; li++)
        {
            float yOffset = (n > 1) ? MultilineSpacingFactor * (n - 1 - li) : 0f;
            float lineWidth = LayoutLine(lines[li], style, glyphs, yOffset, segments);
            if (lineWidth > advanceWidth) advanceWidth = lineWidth;
        }
        return segments;
    }

    /// <summary>Total advance width (normalized units) of the widest line, without producing geometry.</summary>
    internal static float MeasureWidth(string text, Style style) =>
        (float)PcbStrokeFontMetrics.MeasureWidth(text, ToFont(style));

    private static PcbStrokeFont ToFont(Style style) => style switch
    {
        Style.SansSerif => PcbStrokeFont.SansSerif,
        Style.Serif => PcbStrokeFont.Serif,
        _ => PcbStrokeFont.Default,
    };

    private static float LayoutLine(string line, Style style,
        IReadOnlyDictionary<int, float[][]> glyphs, float yOffset, List<Segment> segments)
    {
        float cursor = 0f;
        foreach (var ch in line)
        {
            int code = ch;
            if (glyphs.TryGetValue(code, out var polylines))
            {
                foreach (var pl in polylines)
                {
                    for (int j = 0; j + 3 < pl.Length; j += 2)
                    {
                        segments.Add(new Segment(
                            pl[j] + cursor, pl[j + 1] + yOffset,
                            pl[j + 2] + cursor, pl[j + 3] + yOffset));
                    }
                }
            }
            cursor += Advance(ch, style);
        }
        return cursor;
    }

    // Advances come from the core library's metrics, so PcbText.Bounds and the drawing agree.
    private static float Advance(char ch, Style style) => (float)PcbStrokeFontMetrics.Advance(ch, ToFont(style));

    private static IReadOnlyDictionary<int, float[][]> GlyphsFor(Style s) => s switch
    {
        Style.SansSerif => AltiumStrokeFontData.SansSerifGlyphs,
        Style.Serif => AltiumStrokeFontData.SerifGlyphs,
        _ => AltiumStrokeFontData.DefaultGlyphs,
    };
}
