using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering.Gltf;
using OriginalCircuit.Altium.Rendering.Gltf.Geometry;
using OriginalCircuit.Altium.Rendering.Svg;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// A pad's hole as the component renderer draws it: a slot as long as its slot length, and copper offset from the
/// hole (a pin-in-paste pad) drawn at its offset with the hole at the pad's location.
/// </summary>
public sealed partial class PadHoleRenderingTests
{
    private static readonly XNamespace Ns = "http://www.w3.org/2000/svg";
    private const string HoleFill = "rgb(0,145,144)";

    private static PcbPad Pad(double width, double height, double hole, double rotation = 0) => new()
    {
        Location = new CoordPoint(Coord.Zero, Coord.Zero),
        SizeTop = new CoordPoint(Coord.FromMm(width), Coord.FromMm(height)),
        SizeBottom = new CoordPoint(Coord.FromMm(width), Coord.FromMm(height)),
        SizeMiddle = new CoordPoint(Coord.FromMm(width), Coord.FromMm(height)),
        HoleSize = Coord.FromMm(hole),
        Layer = 74,
        Rotation = rotation,
    };

    private static async Task<XDocument> Render(PcbPad pad)
    {
        var component = new PcbComponent { Name = "T" };
        component.AddPad(pad);
        using var ms = new MemoryStream();
        await new SvgRenderer().RenderAsync(component, ms, new RenderOptions { Width = 256, Height = 256 });
        ms.Position = 0;
        return XDocument.Load(ms);
    }

    private static double Attr(XElement e, string name) => double.Parse(e.Attribute(name)!.Value, CultureInfo.InvariantCulture);

    private static XElement Hole(XDocument svg) =>
        Assert.Single(svg.Descendants(Ns + "rect"), r => (string?)r.Attribute("fill") == HoleFill);

    [Theory]
    [InlineData(0.70, 2.20)]   // E-Switch EG1206
    [InlineData(1.00, 1.10)]   // E-Switch EG1248
    public async Task A_slot_is_drawn_as_long_as_its_slot_length(double width, double length)
    {
        var pad = Pad(length + 0.6, width + 0.6, width);
        pad.HoleType = PadHoleType.Slot;
        pad.HoleSlotLength = Coord.FromMm(length).ToRaw();

        var hole = Hole(await Render(pad));

        Assert.Equal(length / width, Attr(hole, "width") / Attr(hole, "height"), 3);
    }

    [Fact]
    public async Task A_slot_with_no_length_is_drawn_one_and_a_half_hole_sizes_long()
    {
        var pad = Pad(2, 1, 0.5);
        pad.HoleType = PadHoleType.Slot;

        var hole = Hole(await Render(pad));

        Assert.Equal(1.5, Attr(hole, "width") / Attr(hole, "height"), 3);
    }

    [Fact]
    public async Task A_slot_turns_with_its_pad()
    {
        // A tall slotted pad, written turned 90 degrees: the slot is drawn in the pad's turned frame.
        var pad = Pad(2.9, 1.4, 0.7, rotation: 90);
        pad.HoleType = PadHoleType.Slot;
        pad.HoleSlotLength = Coord.FromMm(2.2).ToRaw();

        var svg = await Render(pad);
        var hole = Hole(svg);

        Assert.Contains("rotate(-90)", (string?)hole.Parent!.Attribute("transform"));
        Assert.True(Attr(hole, "width") > Attr(hole, "height"));
    }

    [Fact]
    public async Task Copper_offset_from_its_hole_is_drawn_at_its_offset_with_the_hole_at_the_location()
    {
        // C&K PTS840 pins 3 and 4: a 1.6 x 0.8 pad with its hole 0.4 from the copper's centre.
        var pad = Pad(1.6, 0.8, 0.4);
        Array.Fill(pad.OffsetXFromHoleCenter, Coord.FromMm(0.4).ToRaw());
        Array.Fill(pad.OffsetYFromHoleCenter, Coord.FromMm(0.1).ToRaw());
        Assert.True(pad.PadHasOffsetOnAny);

        var svg = await Render(pad);
        var hole = Assert.Single(svg.Descendants(Ns + "ellipse"), e => (string?)e.Attribute("fill") == HoleFill);
        var pixelsPerMm = Attr(hole, "rx") / 0.2;

        // The hole is centred where the pad's frame is (its location), not moved with the copper.
        Assert.Equal(0, Attr(hole, "cx"), 3);
        Assert.Equal(0, Attr(hole, "cy"), 3);

        // Every copper and mask layer is moved by the offset (screen Y runs down).
        var shapes = svg.Descendants(Ns + "rect").Where(r => r.Parent!.Name == Ns + "g" && (string?)r.Attribute("fill") != HoleFill).ToList();
        Assert.Equal(4, shapes.Count);
        Assert.All(shapes, shape => Assert.Same(hole.Parent, shape.Parent!.Parent));
        foreach (var shape in shapes)
        {
            var match = Translate().Match((string?)shape.Parent!.Attribute("transform") ?? "");
            Assert.True(match.Success, "copper not offset");
            Assert.Equal(0.4 * pixelsPerMm, double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 1);
            Assert.Equal(-0.1 * pixelsPerMm, double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), 1);
        }
    }

    [Theory]
    [InlineData(0, 0.4, 0.1)]
    [InlineData(90, -0.1, 0.4)]
    public void A_pads_bounds_are_around_its_offset_copper(double rotation, double centerX, double centerY)
    {
        var pad = Pad(1.6, 0.8, 0.4, rotation);
        pad.OffsetXFromHoleCenter[0] = Coord.FromMm(0.4).ToRaw();
        pad.OffsetYFromHoleCenter[0] = Coord.FromMm(0.1).ToRaw();

        var bounds = pad.Bounds;

        Assert.Equal(centerX, bounds.Center.X.ToMm(), 3);
        Assert.Equal(centerY, bounds.Center.Y.ToMm(), 3);
    }

    [Theory]
    [InlineData(0, 1, 0.4, 0.1)]
    [InlineData(90, 1, -0.1, 0.4)]
    [InlineData(0, 32, -0.3, 0)]
    [InlineData(0, 74, 0, 0)]
    public void Copper_centre_is_the_location_moved_by_the_layers_offset_turned_with_the_pad(double rotation, int layer, double x, double y)
    {
        var pad = Pad(1.6, 0.8, 0.4, rotation);
        pad.Location = new CoordPoint(Coord.FromMm(5), Coord.FromMm(5));
        pad.OffsetXFromHoleCenter[0] = Coord.FromMm(0.4).ToRaw();
        pad.OffsetYFromHoleCenter[0] = Coord.FromMm(0.1).ToRaw();
        pad.OffsetXFromHoleCenter[31] = Coord.FromMm(-0.3).ToRaw();

        var center = pad.CopperCenter(layer);

        Assert.Equal(5 + x, center.X.ToMm(), 3);
        Assert.Equal(5 + y, center.Y.ToMm(), 3);
    }

    private static PcbDocument Board(PcbPad pad)
    {
        var board = new PcbDocument();
        board.AddPad(pad);
        return board;
    }

    private static PcbPad OffsetThroughHolePad(double rotation = 0)
    {
        var pad = PcbPad.Create("1").At(Coord.FromMm(10), Coord.FromMm(10)).Size(Coord.FromMm(1.6), Coord.FromMm(0.8))
            .ThroughHole(Coord.FromMm(0.4)).Build();
        pad.Rotation = rotation;
        pad.OffsetXFromHoleCenter[0] = Coord.FromMm(0.4).ToRaw();
        pad.OffsetXFromHoleCenter[31] = Coord.FromMm(0.4).ToRaw();
        Assert.True(pad.PadHasOffsetOnAny);
        return pad;
    }

    [Fact]
    public async Task The_board_view_draws_offset_copper_at_its_offset_and_the_hole_at_the_location()
    {
        using var ms = new MemoryStream();
        await new SvgRenderer().RenderRealisticAsync(Board(OffsetThroughHolePad()), ms, new RenderOptions { Width = 200, Height = 200 });
        ms.Position = 0;
        var svg = XDocument.Load(ms);

        var hole = svg.Descendants(Ns + "g").Single(g => (string?)g.Attribute("id") == "drills").Descendants(Ns + "ellipse").Single();
        var holeAt = Translate().Match((string?)hole.Parent!.Attribute("transform") ?? "");
        var pixelsPerMm = Attr(hole, "rx") / 0.2;
        var copper = svg.Descendants(Ns + "g").Single(g => (string?)g.Attribute("id") == "copper").Descendants(Ns + "polygon").Single();
        var xs = ((string)copper.Attribute("points")!).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => double.Parse(p.Split(',')[0], CultureInfo.InvariantCulture)).ToList();

        var copperCentreX = (xs.Min() + xs.Max()) / 2;
        Assert.Equal(0.4 * pixelsPerMm, copperCentreX - double.Parse(holeAt.Groups[1].Value, CultureInfo.InvariantCulture), 1);
    }

    [Theory]
    [InlineData(0, 0.4, 0)]
    [InlineData(90, 0, 0.4)]
    public void The_3D_model_puts_offset_copper_at_its_offset_and_the_hole_at_the_location(double rotation, double dx, double dy)
    {
        var pad = OffsetThroughHolePad(rotation);
        var builder = new GltfSceneBuilder(Board(pad), new GltfRenderSettings());

        var copper = builder.PadContourForLayer(pad, 1)!;
        var hole = Assert.Single(builder.PadHole(pad)!);

        static Vec2 Centre(IReadOnlyList<Vec2> ring) =>
            new((ring.Min(v => v.X) + ring.Max(v => v.X)) / 2, (ring.Min(v => v.Y) + ring.Max(v => v.Y)) / 2);
        var offset = Centre(copper) - Centre(hole);
        Assert.Equal(dx, offset.X, 3);
        Assert.Equal(dy, offset.Y, 3);
    }

    [Fact]
    public void The_3D_model_turns_a_slot_with_its_pad()
    {
        var pad = PcbPad.Create("1").At(Coord.FromMm(10), Coord.FromMm(10)).Size(Coord.FromMm(2.9), Coord.FromMm(1.4))
            .ThroughHole(Coord.FromMm(0.7)).Build();
        pad.Rotation = 90;
        pad.HoleType = PadHoleType.Slot;
        pad.HoleSlotLength = Coord.FromMm(2.2).ToRaw();
        var builder = new GltfSceneBuilder(Board(pad), new GltfRenderSettings());

        var slot = Assert.Single(builder.PadHole(pad)!);

        // Turned with the pad, the slot runs along the board's Y.
        Assert.Equal(0.7, slot.Max(v => v.X) - slot.Min(v => v.X), 2);
        Assert.Equal(2.2, slot.Max(v => v.Y) - slot.Min(v => v.Y), 2);
    }

    [GeneratedRegex(@"^translate\(([-\d.eE]+),([-\d.eE]+)\)$")]
    private static partial Regex Translate();
}
