using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Placing a library footprint on a board in one call (<see cref="PcbDocument.PlaceFootprint"/>), copying
/// a footprint, and flipping a part to the other side as Altium does.
/// </summary>
public sealed class PcbPlacementTests
{
    private static string Root => Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
    private const string DfnLibrary = "PCB - LEADLESS - DFN - onsemi DFNW 5x6 CASE-507BD.PcbLib";

    private static PcbComponent Footprint(out PcbLibrary library)
    {
        var path = Path.Combine(Root, "TestData", DfnLibrary);
        Skip.IfNot(File.Exists(path), "Test data not available");
        library = new PcbLibReader().Read(File.OpenRead(path));
        return (PcbComponent)library.Components[0];
    }

    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    private static PcbDocument RoundTrip(PcbDocument doc)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        return new PcbDocReader().Read(ms);
    }

    // A pad's position in its component's own frame, as Altium stores parts: on the bottom the frame is
    // mirrored top-to-bottom before the component's rotation (measured on every bottom part of a real board).
    private static (double X, double Y) Local(PcbComponent part, CoordPoint world)
    {
        double dx = (world.X - part.X).ToMils(), dy = (world.Y - part.Y).ToMils();
        var r = -part.Rotation * Math.PI / 180;
        double x = dx * Math.Cos(r) - dy * Math.Sin(r), y = dx * Math.Sin(r) + dy * Math.Cos(r);
        return part.Layer == 32 ? (x, -y) : (x, y);
    }

    [SkippableFact]
    public void A_footprint_is_placed_twice_without_touching_the_library()
    {
        var footprint = Footprint(out var library);
        var libraryPads = footprint.Pads.Cast<PcbPad>().Select(p => (p.Designator, p.Location, p.Layer)).ToList();
        var board = AltiumLibrary.CreateBlankPcbDoc();

        var u1 = board.PlaceFootprint(footprint, "U1", Mm(25, 15), rotation: 90, comment: "NTMFS5C670");
        var u2 = board.PlaceFootprint(footprint, "U2", Mm(40, 15), bottomSide: true);

        Assert.Equal(libraryPads, footprint.Pads.Cast<PcbPad>().Select(p => (p.Designator, p.Location, p.Layer)).ToList());
        Assert.DoesNotContain(u1.Pads, p => footprint.Pads.Contains(p));
        Assert.Equal(2, board.Components.Count);
        Assert.Single(board.Models);                                   // the body's model, once

        Assert.Equal(("U1", "NTMFS5C670", 1, 90.0), (u1.Designator, u1.Comment, u1.Layer, u1.Rotation));
        Assert.Equal(("U2", 32, 0.0), (u2.Designator, u2.Layer, u2.Rotation));

        foreach (var part in new[] { u1, u2 })
            foreach (var pad in part.Pads.Cast<PcbPad>())
            {
                var source = libraryPads.Single(p => p.Designator == pad.Designator);
                var (x, y) = Local(part, pad.Location);
                Assert.Equal(source.Location.X.ToMils(), x, 2);
                Assert.Equal(source.Location.Y.ToMils(), y, 2);
                Assert.Equal(part.Layer == 32 ? 32 : source.Layer, pad.Layer);
            }

        var bottomLayers = u2.Children.OfType<PcbTrack>().Select(t => t.Layer).Distinct().Order().ToList();
        Assert.DoesNotContain(33, bottomLayers);
        Assert.Contains(34, bottomLayers);
        var designator = u2.Children.OfType<PcbText>().Single(t => t.IsDesignator);
        Assert.Equal((34, true), (designator.Layer, designator.IsMirrored));
        Assert.Equal(1, u2.Children.OfType<PcbComponentBody>().Single().BodyProjection);

        var read = RoundTrip(board);
        var parts = read.Components.Cast<PcbComponent>().ToList();
        Assert.Equal(new[] { "U1", "U2" }, parts.Select(p => p.Designator));
        Assert.Equal("NTMFS5C670", parts[0].Comment);
        Assert.Equal(new[] { 1, 32 }, parts.Select(p => p.Layer));
        Assert.Equal(u2.Pads.Cast<PcbPad>().Select(p => p.Location.ToString()).Order().ToList(),
            parts[1].Children.OfType<PcbPad>().Select(p => p.Location.ToString()).Order().ToList());
    }

    [Fact]
    public void A_part_gives_its_courtyard_and_its_solids_where_it_stands()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var layers = board.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Courtyard);
        Coord D(double v) => Coord.FromMm(v);
        var footprint = new PcbComponent { Name = "CHIP" };
        footprint.AddPad(new PcbPad { Designator = "1", Location = Mm(-1, 0), SizeTop = Mm(1, 1), SizeMiddle = Mm(1, 1), SizeBottom = Mm(1, 1), Layer = 1 });
        // Three lines and an arc, drawn in no order, and a line on another layer.
        footprint.AddTrack(new PcbTrack { Start = Mm(-2, -1), End = Mm(1, -1), Width = D(0.05), Layer = layers.TopLayer });
        footprint.AddTrack(new PcbTrack { Start = Mm(1, 1), End = Mm(-2, 1), Width = D(0.05), Layer = layers.TopLayer });
        footprint.AddArc(new PcbArc { Center = Mm(1, 0), Radius = D(1), StartAngle = 270, EndAngle = 90, Width = D(0.05), Layer = layers.TopLayer });
        footprint.AddTrack(new PcbTrack { Start = Mm(-2, 1), End = Mm(-2, -1), Width = D(0.05), Layer = layers.TopLayer });
        footprint.AddTrack(new PcbTrack { Start = Mm(-9, -9), End = Mm(9, 9), Width = D(0.05), Layer = 33 });
        var body = new PcbComponentBody { StandoffHeight = D(0.1), OverallHeight = D(1.5), Layer = layers.TopLayer };
        foreach (var p in new[] { Mm(-1.5, -0.5), Mm(1.5, -0.5), Mm(1.5, 0.5), Mm(-1.5, 0.5) }) body.AddPoint(p);
        footprint.AddComponentBody(body);
        board.PlaceFootprint(footprint, "C1", Mm(20, 10));

        IPcbComponent part = board.Components[0];
        void Reaches(double left, double bottom, double right, double top)
        {
            var loop = Assert.Single(part.Courtyard);
            Assert.Equal(left, loop.Min(p => p.X).ToMm(), 2);
            Assert.Equal(bottom, loop.Min(p => p.Y).ToMm(), 2);
            Assert.Equal(right, loop.Max(p => p.X).ToMm(), 2);
            Assert.Equal(top, loop.Max(p => p.Y).ToMm(), 2);
        }
        Reaches(18, 9, 22, 11);
        var solid = Assert.Single(part.Solids);
        Assert.Equal((PcbSide.Top, 0.1, 1.5), (solid.Side, Math.Round(solid.Bottom.ToMm(), 3), Math.Round(solid.Top.ToMm(), 3)));

        part.RotateBy(90);
        part.MoveTo(Mm(30, 10));
        Reaches(29, 8, 31, 12);
        part.Flip();
        Assert.Equal((32, 90.0), (part.Layer, part.Rotation));
        Assert.Equal(PcbSide.Bottom, Assert.Single(part.Solids).Side);
        part = RoundTrip(board).Components[0];
        Reaches(29, 8, 31, 12);
    }

    [SkippableFact]
    public void Flipping_twice_puts_everything_back()
    {
        var footprint = Footprint(out _);
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var part = board.PlaceFootprint(footprint, "Q1", Mm(30, 20), rotation: 30);
        string Snapshot() => string.Join(";", part.Children.Select(c => c switch
        {
            PcbPad p => $"pad {p.Location} {p.Layer} {p.Rotation:F3} {p.SizeTop}",
            PcbTrack t => $"track {t.Start} {t.End} {t.Layer}",
            PcbArc a => $"arc {a.Center} {a.StartAngle % 360:F3} {a.EndAngle % 360:F3} {a.EndAngle - a.StartAngle:F3} {a.Layer}",
            PcbText t => $"text {t.Location} {t.Rotation:F3} {t.IsMirrored} {t.Layer}",
            PcbComponentBody b => $"body {b.Model2DLocation} {b.Model3DRotZ:F3} {b.BodyProjection} {b.Layer} {string.Join(",", b.Outline)}",
            _ => c.GetType().Name,
        })) + $"|{part.Layer} {part.Rotation:F3}";

        var before = Snapshot();
        board.FlipComponent(part);
        Assert.NotEqual(before, Snapshot());
        board.FlipComponent(part);
        Assert.Equal(before, Snapshot());
    }

    [SkippableFact]
    public void A_flipped_top_part_lies_as_Altium_lays_the_same_part_on_the_bottom()
    {
        var path = Path.Combine(Root, "PrivateTestData", "Coherent Digitiser.PcbDoc");
        Skip.IfNot(File.Exists(path), "Coherent Digitiser board not available");
        var board = new PcbDocReader().Read(File.OpenRead(path));
        var parts = board.Components.Cast<PcbComponent>().ToList();
        var top = parts.Single(c => c.Designator == "R110");      // RES 0402_1005 at 0 degrees on the top
        var bottom = parts.Single(c => c.Designator == "R96");    // the same footprint on the bottom, at 180

        board.FlipComponent(top);

        Assert.Equal((32, 180.0), (top.Layer, top.Rotation));
        string Shape(PcbComponent c) => string.Join(";", c.Children.OfType<PcbTrack>()
            .Select(t => (t.Layer, A: Offset(c, t.Start), B: Offset(c, t.End)))
            .Select(t => string.CompareOrdinal(t.A, t.B) < 0 ? $"{t.Layer}:{t.A}-{t.B}" : $"{t.Layer}:{t.B}-{t.A}")
            .Order());
        static string Offset(PcbComponent c, CoordPoint p) => $"{(p.X - c.X).ToMils():F1},{(p.Y - c.Y).ToMils():F1}";

        Assert.Equal(Shape(bottom), Shape(top));
        Assert.Equal(bottom.Children.OfType<PcbPad>().ToDictionary(p => p.Designator!, p => Offset(bottom, p.Location)),
            top.Children.OfType<PcbPad>().ToDictionary(p => p.Designator!, p => Offset(top, p.Location)));
        var flippedBody = top.Children.OfType<PcbComponentBody>().Single();
        var altiumBody = bottom.Children.OfType<PcbComponentBody>().Single();
        Assert.Equal((altiumBody.Layer, altiumBody.BodyProjection, altiumBody.Model3DRotZ),
            (flippedBody.Layer, flippedBody.BodyProjection, flippedBody.Model3DRotZ));
    }

    // Altium saves one angle for a body's model, in its 3D rotation about Z. It runs the other way on the bottom, where
    // Altium takes the 2D rotation away from it.
    [SkippableTheory]
    [InlineData(90)]
    [InlineData(270)]
    public void A_turned_part_s_model_flips_as_Altium_flips_it(double turn)
    {
        var path = Path.Combine(Root, "PrivateTestData", "Coherent Digitiser.PcbDoc");
        Skip.IfNot(File.Exists(path), "Coherent Digitiser board not available");
        var board = new PcbDocReader().Read(File.OpenRead(path));
        var parts = board.Components.Cast<PcbComponent>().ToList();
        var top = parts.Single(c => c.Designator == "R110");

        top.RotateBy(turn);
        board.FlipComponent(top);
        top.RotateBy(180);

        // A part of the same footprint that Altium has at that angle on the bottom.
        var bottom = parts.First(c => c != top && c.Name == top.Name && c.Layer == 32 && c.Rotation == top.Rotation);
        static double Angle(PcbComponent c)
        {
            var body = c.Children.OfType<PcbComponentBody>().Single();
            return (((body.Model3DRotZ - body.Model2DRotation) % 360) + 360) % 360;
        }
        Assert.Equal(Angle(bottom), Angle(top), 3);
    }

    [Theory]
    [InlineData(0, 180)]
    [InlineData(90, 270)]
    [InlineData(225, 45)]
    public void A_flipped_body_s_model_is_half_a_turn_on(double before, double after)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var footprint = new PcbComponent { Name = "PART" };
        footprint.AddPad(new PcbPad { Designator = "1", Location = Mm(0, 0), SizeTop = Mm(1, 1), SizeMiddle = Mm(1, 1), SizeBottom = Mm(1, 1), Layer = 1 });
        var body = new PcbComponentBody { OverallHeight = Coord.FromMm(1), Layer = 57 };
        foreach (var p in new[] { Mm(-1, -1), Mm(1, -1), Mm(1, 1), Mm(-1, 1) }) body.AddPoint(p);
        footprint.AddComponentBody(body);
        var part = board.PlaceFootprint(footprint, "U1", Mm(10, 10));
        PcbComponentBody Placed() => part.Children.OfType<PcbComponentBody>().Single();
        Placed().Model3DRotZ = before;

        board.FlipComponent(part);
        Assert.Equal((after, 0.0, 1), (Placed().Model3DRotZ, Placed().Model2DRotation, Placed().BodyProjection));
        board.FlipComponent(part);
        Assert.Equal((before, 0.0, 0), (Placed().Model3DRotZ, Placed().Model2DRotation, Placed().BodyProjection));
    }

    [SkippableFact]
    public void A_board_lists_its_mechanical_layers_and_pairs()
    {
        var path = Path.Combine(Root, "TestData", "MAX5719 Breakout.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");
        var board = new PcbDocReader().Read(File.OpenRead(path));

        var layers = board.MechanicalLayers;
        Assert.Equal(new[] { (1, 2), (3, 4), (5, 6), (13, 14), (15, 16) },
            layers.Pairs.Select(p => (p.TopNumber, p.BottomNumber)));
        Assert.Contains(layers.Layers, l => l.Enabled && l.KindText is not null);
    }

    [SkippableFact]
    public void A_copy_is_a_new_footprint_and_a_placed_part_is_not_copied()
    {
        var footprint = Footprint(out var library);
        var copy = footprint.Copy();
        Assert.Equal(footprint.Name, copy.Name);
        Assert.Equal(footprint.Pads.Count, copy.Pads.Count);
        Assert.DoesNotContain(copy.Pads, p => footprint.Pads.Contains(p));
        Assert.Same(library, ((dynamic)footprint).GetType().GetProperty("OwnerLibrary", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(footprint));

        var target = new PcbLibrary();
        copy.Name = "DFN copy";
        target.Add(copy);
        Assert.Single(target.Models);                                  // the copy brings its model

        var board = AltiumLibrary.CreateBlankPcbDoc();
        var placed = board.PlaceFootprint(footprint, "Q1", Mm(10, 10));
        Assert.Throws<InvalidOperationException>(() => placed.Copy());
        Assert.Equal(1, new PcbComponent().Layer);
    }

    [Fact]
    public void The_designator_goes_just_above_the_part_as_its_special_strings_show()
    {
        // A small footprint whose assembly layer has a .Designator special string, turned to run up the part: as the
        // word it would reach 9 mm up, but it shows the designator, which fits on the part.
        var footprint = new PcbComponent { Pattern = "SOT" };
        footprint.AddPad(PcbPad.Create("1").At(Coord.Zero, Coord.Zero).Size(Coord.FromMm(1)).Build());
        footprint.AddText(new PcbText
        {
            Text = ".Designator", Layer = 63, Height = Coord.FromMm(1), StrokeWidth = Coord.FromMm(0.1), Rotation = 90,
            Location = new CoordPoint(Coord.FromMm(0.5), Coord.FromMm(-1)),
        });
        var board = new PcbDocument();

        var part = board.PlaceFootprint(footprint, "IC1", Mm(10, 10));

        var designator = part.Children.OfType<PcbText>().Single(t => t.IsDesignator);
        Assert.InRange(designator.Location.Y.ToMm(), 10.5, 12);
    }
}
