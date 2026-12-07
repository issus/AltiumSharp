using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Altium.Rendering.Svg;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// A custom pad is drawn from its shape: copper where the shape is, and a solder-mask opening of the shape
/// grown by the pad's mask expansion, not of its 1 x 1 mil anchor pad.
/// </summary>
public sealed class CustomPadRenderingTests
{
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";
    private const double Expansion = 0.1; // mm

    private static Coord Mm(double mm) => Coord.FromMm(mm);

    // An L-shaped land 0.8 mm wide and 0.75 mm tall around (x, y).
    private static PcbRegion LShape(double x, double y) => PcbRegion.Create().OnLayer(1)
        .AddPoint(Mm(x - 0.2), Mm(y + 0.15)).AddPoint(Mm(x + 0.6), Mm(y + 0.15))
        .AddPoint(Mm(x + 0.6), Mm(y - 0.15)).AddPoint(Mm(x + 0.1), Mm(y - 0.15))
        .AddPoint(Mm(x + 0.1), Mm(y - 0.6)).AddPoint(Mm(x - 0.2), Mm(y - 0.6))
        .Build();

    private static PcbPad AnchorPad(double x, double y)
    {
        var pad = PcbPad.Create("1").At(Mm(x), Mm(y)).Smd(1).Build();
        pad.SolderMaskExpansionMode = 2; // manual
        pad.SolderMaskExpansion = Mm(Expansion);
        return pad;
    }

    [Fact]
    public async Task Standard_view_draws_the_shape_and_its_grown_mask_not_the_anchor_pad()
    {
        var footprint = new PcbComponent { Name = "L" };
        footprint.AddCustomPad(AnchorPad(0, 0), LShape(0, 0));

        using var ms = new MemoryStream();
        await new SvgRenderer().RenderAsync(footprint, ms, new RenderOptions { Width = 600, Height = 600 });
        ms.Position = 0;
        var svg = XDocument.Load(ms);

        const string copper = "rgb(255,0,0)", mask = "rgb(128,0,128)";
        var copperShape = Assert.Single(svg.Descendants(SvgNs + "polygon"), p => Fill(p) == copper);
        var maskShape = Assert.Single(svg.Descendants(SvgNs + "polygon"), p => Fill(p) == mask);
        Assert.Equal(Points(copperShape), Points(maskShape));
        Assert.Equal(6, Points(copperShape).Count);

        // The mask is grown by a round-capped stroke of twice the expansion along each of the six edges.
        double scale = Width(Points(copperShape)) / 0.8; // screen units per mm
        var strokes = svg.Descendants(SvgNs + "line").Where(l => (string?)l.Attribute("stroke") == mask).ToList();
        Assert.Equal(6, strokes.Count);
        Assert.All(strokes, l => Assert.Equal(2 * Expansion * scale, Num(l, "stroke-width"), 3));

        // Nothing is drawn for the 1-mil anchor's own copper or mask.
        Assert.DoesNotContain(svg.Descendants(SvgNs + "ellipse"), e => Fill(e) is copper or mask);
        Assert.DoesNotContain(svg.Descendants(SvgNs + "rect"), e => Fill(e) is copper or mask);
    }

    [Fact]
    public async Task Realistic_view_opens_the_mask_over_the_grown_shape()
    {
        var board = new PcbDocument
        {
            BoardParameters = new Dictionary<string, string>
            {
                // 10 x 10 mm
                ["KIND0"] = "0", ["VX0"] = "0mil",      ["VY0"] = "0mil",
                ["KIND1"] = "0", ["VX1"] = "393.7mil", ["VY1"] = "0mil",
                ["KIND2"] = "0", ["VX2"] = "393.7mil", ["VY2"] = "393.7mil",
                ["KIND3"] = "0", ["VX3"] = "0mil",      ["VY3"] = "393.7mil",
                ["KIND4"] = "0", ["VX4"] = "0mil",      ["VY4"] = "0mil",
            },
        };
        var pad = AnchorPad(5, 5);
        var shape = LShape(5, 5);
        board.AddPad(pad);
        board.AddRegion(shape);
        shape.CustomShapeOf = pad;

        using var ms = new MemoryStream();
        await new SvgRenderer().RenderRealisticAsync(board, ms, new RenderOptions { Width = 800, Height = 800 },
            new PcbRealisticStyle { CropToBoardBounds = false });
        ms.Position = 0;
        var svg = XDocument.Load(ms);

        var substrate = svg.Descendants(SvgNs + "g").Single(g => (string?)g.Attribute("id") == "substrate")
            .Descendants(SvgNs + "polygon").First();
        double scale = Width(Points(substrate)) / 10.0; // screen units per mm

        // The only clip is the mask openings': the shape grown by the expansion on every side.
        var clip = Assert.Single(svg.Descendants(SvgNs + "clipPath"));
        var opening = Points((string)clip.Element(SvgNs + "path")!.Attribute("d")!);
        Assert.Equal((0.8 + 2 * Expansion) * scale, Width(opening), 0);
        Assert.Equal((0.75 + 2 * Expansion) * scale, opening.Max(p => p.Y) - opening.Min(p => p.Y), 0);
    }

    /// <summary>A board Altium Designer saved with custom pads: each region's PADINDEX names a 1 x 1 mil pad in Pads6.</summary>
    [SkippableFact]
    public void Board_custom_pad_shapes_are_linked_to_their_pads()
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        var file = Path.Combine(root, "PrivateTestData", "Coherent Digitiser.PcbDoc");
        Skip.IfNot(File.Exists(file), "Test data not available");

        var board = new PcbDocReader().Read(File.OpenRead(file));
        var shapes = board.Regions.Cast<PcbRegion>().Where(r => r.PadIndex is not null).ToList();
        Assert.Equal(16, shapes.Count);
        Assert.All(shapes, s =>
        {
            Assert.Same(board.Pads[s.PadIndex!.Value - 1], s.CustomShapeOf);
            Assert.Equal(Coord.FromMils(1), s.CustomShapeOf!.SizeTop.X);
        });
        Assert.DoesNotContain(board.Diagnostics, d => d.Message.Contains("custom shape", StringComparison.Ordinal));
    }

    private static string? Fill(XElement e) => (string?)e.Attribute("fill");

    private static double Num(XElement e, string name) =>
        double.Parse((string)e.Attribute(name)!, CultureInfo.InvariantCulture);

    private static List<(double X, double Y)> Points(XElement polygon) => Points((string)polygon.Attribute("points")!);

    private static List<(double X, double Y)> Points(string s)
    {
        var n = Regex.Matches(s, @"-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?")
            .Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        return Enumerable.Range(0, n.Count / 2).Select(i => (n[2 * i], n[(2 * i) + 1])).ToList();
    }

    private static double Width(List<(double X, double Y)> points) => points.Max(p => p.X) - points.Min(p => p.X);
}
