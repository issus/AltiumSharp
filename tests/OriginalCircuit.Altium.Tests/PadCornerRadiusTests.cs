using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering.Gltf.Geometry;
using OriginalCircuit.Altium.Rendering.Svg;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// A rounded-rectangle pad's <see cref="PcbPad.CornerRadiusPercentage"/> is a percentage of HALF its
/// shorter side, so 100% is fully round: Altium draws a 1 x 1 mm pad at 50% with a 0.25 mm radius.
/// The standard 2D view, the photorealistic 2D view and the glTF export must all agree.
/// </summary>
public sealed class PadCornerRadiusTests
{
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";

    // A square of side s with corner radius s/4 fills 1 - (4 - pi)/16 of its bounding box; a circle
    // (the radius the whole-side reading gives at 50%) fills pi/4 = 0.785.
    private static readonly double QuarterSideFill = 1 - ((4 - Math.PI) / 16);

    private static PcbPad SquarePadAt50Percent() =>
        PcbPad.Create("1").At(Coord.FromMm(10), Coord.FromMm(10)).Size(Coord.FromMm(1), Coord.FromMm(1))
            .Shape(PadShape.RoundedRectangle).CornerRadius(50).Smd(1).Build();

    [Fact]
    public async Task Standard_view_draws_a_square_pad_at_50_percent_with_a_quarter_side_radius()
    {
        var footprint = new PcbComponent { Name = "PAD" };
        footprint.AddPad(SquarePadAt50Percent());

        using var ms = new MemoryStream();
        await new SvgRenderer().RenderAsync(footprint, ms, new RenderOptions { Width = 400, Height = 400 });
        ms.Position = 0;
        var rects = XDocument.Load(ms).Descendants(SvgNs + "rect")
            .Where(r => r.Attribute("rx") != null && Num(r, "rx") > 0 && Math.Abs(Num(r, "width") - Num(r, "height")) < 0.01)
            .ToList();

        // Copper, mask and paste are all drawn the same way: each radius is a quarter of its side.
        Assert.NotEmpty(rects);
        Assert.All(rects, r => Assert.Equal(0.25, Num(r, "rx") / Num(r, "width"), 3));
    }

    [Fact]
    public async Task Realistic_view_draws_a_square_pad_at_50_percent_with_a_quarter_side_radius()
    {
        var board = new PcbDocument
        {
            BoardParameters = new Dictionary<string, string>
            {
                ["KIND0"] = "0", ["VX0"] = "0mil",      ["VY0"] = "0mil",
                ["KIND1"] = "0", ["VX1"] = "787.4mil", ["VY1"] = "0mil",
                ["KIND2"] = "0", ["VX2"] = "787.4mil", ["VY2"] = "787.4mil",
                ["KIND3"] = "0", ["VX3"] = "0mil",      ["VY3"] = "787.4mil",
                ["KIND4"] = "0", ["VX4"] = "0mil",      ["VY4"] = "0mil",
            },
        };
        var pad = SquarePadAt50Percent();
        pad.IsTentingTop = true; // copper only, so every pad contour drawn is the unexpanded pad
        board.AddPad(pad);

        using var ms = new MemoryStream();
        await new SvgRenderer().RenderRealisticAsync(board, ms, new RenderOptions { Width = 800, Height = 800 });
        ms.Position = 0;
        var doc = XDocument.Load(ms);
        var contours = doc.Descendants(SvgNs + "polygon").Select(p => Points((string)p.Attribute("points")!))
            .Concat(doc.Descendants(SvgNs + "path").SelectMany(p => SubPaths((string?)p.Attribute("d") ?? "")))
            .Where(c => c.Count >= 8)
            .ToList();

        // The pad is the only small square-bounded contour that is not itself a rectangle.
        var padContours = contours.Where(c =>
        {
            var (w, h) = Extent(c);
            return w > 1 && w < 100 && Math.Abs(w - h) < 0.02 * w && FillRatio(c) < 0.99;
        }).ToList();
        Assert.NotEmpty(padContours);
        Assert.All(padContours, c => Assert.Equal(QuarterSideFill, FillRatio(c), 2));
    }

    [Fact]
    public void Gltf_export_draws_a_square_pad_at_50_percent_with_a_quarter_side_radius()
    {
        var contour = Shapes.RoundedRectangle(new Vec2(0, 0), 1.0, 1.0, 0, 50, 16)
            .Select(v => (v.X, v.Y)).ToList();
        Assert.Equal(QuarterSideFill, FillRatio(contour), 2);
    }

    private static double Num(XElement e, string name) =>
        double.Parse((string)e.Attribute(name)!, CultureInfo.InvariantCulture);

    private static List<(double X, double Y)> Points(string s)
    {
        var n = Regex.Matches(s, @"-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?")
            .Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        return Enumerable.Range(0, n.Count / 2).Select(i => (n[2 * i], n[(2 * i) + 1])).ToList();
    }

    private static IEnumerable<List<(double X, double Y)>> SubPaths(string d) =>
        d.Split('M', StringSplitOptions.RemoveEmptyEntries)
            .Where(sub => !Regex.IsMatch(sub, "[AaCcQqSsTtHhVv]")) // straight-segment contours only
            .Select(Points);

    private static (double W, double H) Extent(List<(double X, double Y)> c) =>
        (c.Max(p => p.X) - c.Min(p => p.X), c.Max(p => p.Y) - c.Min(p => p.Y));

    // The contour's area over its bounding box's area (scale-invariant).
    private static double FillRatio(List<(double X, double Y)> c)
    {
        double area = 0;
        for (int i = 0; i < c.Count; i++)
        {
            var (x0, y0) = c[i];
            var (x1, y1) = c[(i + 1) % c.Count];
            area += (x0 * y1) - (x1 * y0);
        }

        var (w, h) = Extent(c);
        return Math.Abs(area) / 2 / (w * h);
    }
}
