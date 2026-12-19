using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// <see cref="PcbText.Bounds"/> covers what the renderers draw: stroke glyphs measured with the stroke
/// font's own metrics, inverted text's rectangle, rotation and <see cref="PcbText.IsMirrored"/>.
/// </summary>
public sealed class PcbTextBoundsTests
{
    private static PcbText Stroke(string text, PcbStrokeFont font = PcbStrokeFont.Default) => new()
    {
        Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
        Text = text,
        Height = Coord.FromMils(60),
        StrokeWidth = Coord.FromMils(10),
        StrokeFont = font,
    };

    [Theory]
    [InlineData("R12", PcbStrokeFont.Default)]
    [InlineData("gjpqy", PcbStrokeFont.Default)]
    [InlineData("C100\nX7R", PcbStrokeFont.SansSerif)]
    [InlineData("WWiiW", PcbStrokeFont.Serif)]
    public void Stroke_text_bounds_are_the_drawn_strokes_plus_half_the_pen(string value, PcbStrokeFont font)
    {
        var text = Stroke(value, font);
        var segments = AltiumStrokeFont.Layout(value, AltiumStrokeFont.FromStrokeFont(font), out _);
        double h = text.Height.ToMils(), pen = text.StrokeWidth.ToMils() / 2;
        double minX = segments.Min(s => Math.Min(s.X1, s.X2)) * h - pen, maxX = segments.Max(s => Math.Max(s.X1, s.X2)) * h + pen;
        double minY = segments.Min(s => Math.Min(s.Y1, s.Y2)) * h - pen, maxY = segments.Max(s => Math.Max(s.Y1, s.Y2)) * h + pen;

        var b = text.Bounds;
        Assert.Equal(1000 + minX, b.Min.X.ToMils(), 2);
        Assert.Equal(1000 + maxX, b.Max.X.ToMils(), 2);
        Assert.Equal(2000 + minY, b.Min.Y.ToMils(), 2);
        Assert.Equal(2000 + maxY, b.Max.Y.ToMils(), 2);
    }

    [Fact]
    public void Wide_letters_measure_wider_than_narrow_ones()
    {
        Assert.True(Stroke("WWWW").Bounds.Width > Stroke("iiii").Bounds.Width);
        Assert.True(Stroke("gy").Bounds.Min.Y < Stroke("ab").Bounds.Min.Y);   // descenders
    }

    [Fact]
    public void Mirrored_text_extends_left_of_its_location()
    {
        var text = Stroke("U1");
        text.IsMirrored = true;
        var b = text.Bounds;
        Assert.True(b.Max.X.ToMils() <= 1000 + 5.01);
        Assert.True(b.Min.X.ToMils() < 1000 - 50);
    }

    [Fact]
    public void Inverted_text_covers_its_rectangle()
    {
        var text = Stroke("TOP");
        text.UseInvertedRectangle = true;
        text.InvertedRectWidth = Coord.FromMils(300);
        text.InvertedRectHeight = Coord.FromMils(80);
        text.Rotation = 90;

        var b = text.Bounds;
        Assert.Equal(1000 - 80, b.Min.X.ToMils(), 2);
        Assert.Equal(1000, b.Max.X.ToMils(), 2);
        Assert.Equal(2000, b.Min.Y.ToMils(), 2);
        Assert.Equal(2300, b.Max.Y.ToMils(), 2);
    }

    [Fact]
    public void Metrics_advance_matches_the_layout_advance()
    {
        foreach (var font in new[] { PcbStrokeFont.Default, PcbStrokeFont.SansSerif, PcbStrokeFont.Serif })
        {
            AltiumStrokeFont.Layout("Hello, World 123", AltiumStrokeFont.FromStrokeFont(font), out var advance);
            Assert.Equal(advance, PcbStrokeFontMetrics.MeasureWidth("Hello, World 123", font), 4);
        }
    }
}
