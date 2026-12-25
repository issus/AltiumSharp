using System.Globalization;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;
using SkiaSharp;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/pcb-documents.md.</summary>
public sealed class PcbDocumentRecipes : AgentGuideTest
{
    private async Task<PcbDocument> SaveAndRead(PcbDocument board)
    {
        var path = Output(Guid.NewGuid().ToString("N") + ".PcbDoc");
        await board.SaveAsync(path);
        var read = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);
        Assert.DoesNotContain(read.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return read;
    }

    private static ushort IndexOfNet(PcbDocument board, string name) =>
        (ushort)board.Nets.Select(n => n.Name).ToList().IndexOf(name);

    // A library holding the QFN-24 footprint (and its STEP model) under the name the guide uses.
    private async Task WriteFootprintLibrary()
    {
        var source = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        var footprint = (PcbComponent)source.Components[0];
        footprint.Name = "QFN-24";
        var library = new PcbLibrary();
        library.Models.AddRange(source.Models);
        library.Add(footprint);
        await library.SaveAsync(Output("Footprints.PcbLib"));
    }

    [Fact]
    public async Task Start_a_board()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(copperLayers: 4);
        board.SetLayerName(2, "L2-GND");          // the inner layers start as "Layer 1" and "Layer 2"
        board.SetLayerName(3, "L3-PWR");
        board.MechanicalLayers[13].Name = "Fab Notes";
        board.MechanicalLayers[13].Enabled = true;

        Assert.Empty(board.Components);
        Assert.Empty(board.Nets);
        Assert.NotEmpty(board.Rules);
        Assert.Equal(4, board.GetBoardOutline().Count);
        var read = await SaveAndRead(board);
        Assert.Equal(board.Rules.Count, read.Rules.Count);
        Assert.Equal("L3-PWR", read.GetStackup()!.ForLayer(3)!.Name);
        Assert.Equal("Fab Notes", read.MechanicalLayers[13].Name);
    }

    [Fact]
    public async Task Layer_stack()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var stack = new PcbLayerStackDefinition()
            .Signal("L1-TOP", Coord.FromMm(0.035))
            .Prepreg(Coord.FromMm(0.21), "2116", dielectricConstant: 4.3, lossTangent: 0.02)
            .Plane("L2-GND", net: "GND")
            .Core(Coord.FromMm(0.2), "FR-4", 4.6)
            .Signal("L3-SIG")
            .Prepreg(Coord.FromMm(0.55), "7628", 4.4)
            .Signal("L4-SIG")
            .Core(Coord.FromMm(0.2), "FR-4", 4.6)
            .Plane("L5-PWR", net: "3V3", pullback: Coord.FromMils(30))
            .Prepreg(Coord.FromMm(0.21), "2116", 4.3, 0.02)
            .Signal("L6-BOT", Coord.FromMm(0.035));
        board.SetLayerStack(stack);
        Console.WriteLine($"{stack.Thickness.ToMm():0.00} mm");

        var eightLayers = PcbLayerStackDefinition.Standard(8, boardThickness: Coord.FromMm(1.6));
        var read = board.GetLayerStack()!;               // the stack a board has, to change and set back
        read.Layers[2].Net = "GND";
        board.SetLayerStack(read);

        Assert.Equal(1.60, Math.Round(stack.Thickness.ToMm(), 2));
        Assert.Equal(8, eightLayers.CopperLayers.Count());
        var saved = (await SaveAndRead(board)).GetStackup()!;
        Assert.Equal(new[] { (1, "L1-TOP"), (39, "L2-GND"), (2, "L3-SIG"), (3, "L4-SIG"), (40, "L5-PWR"), (32, "L6-BOT") },
            saved.CopperLayers.Select(l => (l.Layer!.Value, l.Name)));
        Assert.Equal(new[] { "GND", "3V3" }, saved.Planes.Select(p => p.Net));
    }

    [Fact]
    public void Board_outline_with_arcs()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));
        board.SetBoardOutline(new[]
        {
            PcbOutlineEdge.Line(Mm(0, 0)),
            PcbOutlineEdge.Line(Mm(40, 0)),
            PcbOutlineEdge.Arc(Mm(40, 20), center: Mm(30, 20)),             // a half-round tab, anticlockwise to (20, 20)
            PcbOutlineEdge.Line(Mm(20, 20)),
            PcbOutlineEdge.Line(Mm(0, 20)),
        });
        foreach (var edge in board.GetBoardOutlineEdges())
            Console.WriteLine(edge.IsArc ? $"arc from {edge.Start} about {edge.Center}" : $"line from {edge.Start}");

        Assert.Single(board.GetBoardOutlineEdges(), e => e.IsArc);
        Assert.True(board.IsOnBoard(Mm(30, 29)));
    }

    [Fact]
    public async Task Board_outline()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMils(2000), Coord.FromMils(1200)),
            cornerRadius: Coord.FromMils(100));

        var notch = new[] { (0, 0), (2000, 0), (2000, 1200), (1200, 1200), (1200, 900), (0, 900) };   // mils
        board.SetBoardOutline(notch.Select(c => new CoordPoint(Coord.FromMils(c.Item1), Coord.FromMils(c.Item2))));

        bool onBoard = board.IsOnBoard(new CoordPoint(Coord.FromMils(500), Coord.FromMils(500)));

        Assert.True(onBoard);
        Assert.False(board.IsOnBoard(new CoordPoint(Coord.FromMils(500), Coord.FromMils(1000))));   // in the notch
        var read = await SaveAndRead(board);
        var outline = read.GetBoardOutline();
        Assert.Equal(6, outline.Count);
        Assert.Equal(2000, outline.Max(p => p.X.ToMils()), 3);
        Assert.Equal(1200, outline.Max(p => p.Y.ToMils()), 3);
        Assert.Equal(0, outline.Min(p => p.X.ToMils()), 3);
        Assert.Equal(6, read.BoardRegions[0].Outline.Count);
        Assert.Equal(1200, read.BoardRegions[0].Outline.Max(p => p.Y.ToMils()), 3);
    }

    [Fact]
    public async Task Nets()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        board.AddNet(new PcbNet { Name = "GND" });
        board.AddNet(new PcbNet { Name = "VCC" });
        ushort NetIndex(string name) => board.GetOrAddNet(name);   // the net's index, adding the net if the board lacks it

        Assert.Equal(1, NetIndex("VCC"));
        var read = await SaveAndRead(board);
        Assert.Equal(new[] { "GND", "VCC" }, read.Nets.Select(n => n.Name));
    }

    [Fact]
    public async Task Tracks_arcs_and_vias()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddNet(new PcbNet { Name = "GND" });
        board.AddNet(new PcbNet { Name = "VCC" });
        ushort NetIndex(string name) => board.GetOrAddNet(name);   // the net's index, adding the net if the board lacks it

        var vcc = NetIndex("VCC");
        board.AddTrack(new PcbTrack
        {
            Start = new CoordPoint(Coord.FromMm(5), Coord.FromMm(10)),
            End = new CoordPoint(Coord.FromMm(20), Coord.FromMm(10)),
            Width = Coord.FromMm(0.3),
            Layer = 1,                                     // top copper
            NetIndex = vcc,
        });
        board.AddArc(new PcbArc
        {
            Center = new CoordPoint(Coord.FromMm(20), Coord.FromMm(12)),
            Radius = Coord.FromMm(2),
            StartAngle = 270,                              // from (20, 10) round to (22, 12)
            EndAngle = 360,
            Width = Coord.FromMm(0.3),
            Layer = 1,
            NetIndex = vcc,
        });
        board.AddVia(new PcbVia
        {
            Location = new CoordPoint(Coord.FromMm(22), Coord.FromMm(12)),
            Diameter = Coord.FromMm(0.6),
            HoleSize = Coord.FromMm(0.3),                  // top (1) to bottom (32) unless StartLayer/EndLayer say otherwise
            NetIndex = vcc,
        });
        board.ApplyMaskRules();                            // solder mask on new vias, by the board's rules

        var read = await SaveAndRead(board);
        var track = (PcbTrack)Assert.Single(read.Tracks);
        Assert.Equal("VCC", read.Nets[track.NetIndex].Name);
        Assert.Equal(0.3, track.Width.ToMm(), 3);
        Assert.Equal(20, track.End.X.ToMm(), 3);
        var arc = (PcbArc)Assert.Single(read.Arcs);
        Assert.Equal(270, arc.StartAngle, 3);
        Assert.Equal(1, arc.NetIndex);
        var via = (PcbVia)Assert.Single(read.Vias);
        Assert.Equal(0.3, via.HoleSize.ToMm(), 3);
        Assert.Equal(1, via.StartLayer);
        Assert.Equal(32, via.EndLayer);
        Assert.Equal("VCC", read.Nets[via.NetIndex].Name);
    }

    [Fact]
    public async Task Text_fills_and_copper_regions()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddNet(new PcbNet { Name = "GND" });
        board.AddNet(new PcbNet { Name = "VCC" });
        ushort NetIndex(string name) => board.GetOrAddNet(name);   // the net's index, adding the net if the board lacks it

        board.AddText(new PcbText
        {
            Text = "REV A",
            Location = new CoordPoint(Coord.FromMm(2), Coord.FromMm(2)),   // the text's bottom-left corner
            Height = Coord.FromMm(1.5),
            StrokeWidth = Coord.FromMm(0.2),
            Layer = 33,                                    // top overlay
        });
        board.AddFill(new PcbFill
        {
            Corner1 = new CoordPoint(Coord.FromMm(30), Coord.FromMm(2)),
            Corner2 = new CoordPoint(Coord.FromMm(35), Coord.FromMm(6)),
            Layer = 32,                                    // bottom copper
            NetIndex = NetIndex("GND"),
        });
        var copper = PcbRegion.Create().OnLayer(1)
            .AddPoint(Coord.FromMm(40), Coord.FromMm(2)).AddPoint(Coord.FromMm(48), Coord.FromMm(2))
            .AddPoint(Coord.FromMm(48), Coord.FromMm(8))
            .Build();
        copper.NetIndex = NetIndex("GND");
        board.AddRegion(copper);

        var read = await SaveAndRead(board);
        var text = (PcbText)Assert.Single(read.Texts);
        Assert.Equal("REV A", text.Text);
        Assert.Equal(33, text.Layer);
        var fill = (PcbFill)Assert.Single(read.Fills);
        Assert.Equal("GND", read.Nets[fill.NetIndex].Name);
        Assert.Equal(32, fill.Layer);
        var region = (PcbRegion)Assert.Single(read.Regions);
        Assert.Equal(3, region.Outline.Count);
        Assert.Equal("GND", read.Nets[region.NetIndex].Name);
    }

    [Fact]
    public async Task Polygon_pours()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddNet(new PcbNet { Name = "GND" });
        ushort NetIndex(string name) => board.GetOrAddNet(name);   // the net's index, adding the net if the board lacks it

        var pour = new PcbPolygon { Layer = 32, Name = "GND_Bottom", Net = "GND" };
        foreach (var (x, y) in new[] { (1.0, 1.0), (49.0, 1.0), (49.0, 29.0), (1.0, 29.0), (1.0, 1.0) })   // closed: last = first
            pour.AddVertex(new CoordPoint(Coord.FromMm(x), Coord.FromMm(y)));
        board.AddPolygon(pour);

        var read = await SaveAndRead(board);
        var readPour = Assert.Single(read.Polygons);
        Assert.Equal("GND_Bottom", readPour.Name);
        Assert.Equal("GND", readPour.Net);
        Assert.Equal(32, readPour.Layer);
        Assert.Equal(5, readPour.OutlineVertices.Count);
        Assert.Equal(49, readPour.OutlineVertices.Max(v => v.X.ToMm()), 3);
    }

    [Fact]
    public async Task Place_a_footprint_from_a_library()
    {
        await WriteFootprintLibrary();
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddNet(new PcbNet { Name = "GND" });
        ushort NetIndex(string name) => board.GetOrAddNet(name);   // the net's index, adding the net if the board lacks it

        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        var qfn = (PcbComponent)footprints["QFN-24"]!;
        var part = board.PlaceFootprint(qfn, "U1", new CoordPoint(Coord.FromMm(25), Coord.FromMm(15)),
            rotation: 90, comment: "MAX5719");
        var second = board.PlaceFootprint(qfn, "U2", new CoordPoint(Coord.FromMm(40), Coord.FromMm(15)),
            bottomSide: true);                             // the same footprint again, on the bottom
        board.FlipComponent(second);                       // and back to the top

        foreach (var pad in part.Pads.Cast<PcbPad>().Where(p => p.Designator is "25"))
            pad.NetIndex = NetIndex("GND");                // the exposed pad

        var read = await SaveAndRead(board);
        Assert.Equal(25, qfn.Pads.Count);                       // the library footprint is unchanged
        Assert.Equal(2, read.Components.Count);
        var placed = (PcbComponent)read.Components[0];
        Assert.Equal(("QFN-24", "U1", "MAX5719", 90.0), (placed.Name, placed.Designator, placed.Comment, placed.Rotation));
        Assert.Equal(25, placed.X.ToMm(), 3);
        Assert.Equal(25, placed.Children.OfType<PcbPad>().Count());
        Assert.Equal(50, read.Pads.Count);
        var exposed = read.Pads.Cast<PcbPad>().First(p => p.Designator == "25");
        Assert.Equal("GND", read.Nets[exposed.NetIndex].Name);
        Assert.Equal(25, exposed.Location.X.ToMm(), 2);
        Assert.Equal(15, exposed.Location.Y.ToMm(), 2);
        var u2 = (PcbComponent)read.Components[1];
        Assert.Equal(("U2", 1, 180.0), (u2.Designator, u2.Layer, u2.Rotation));  // flipped back: 180° − 0°
        Assert.Equal(2, read.ComponentBodies.Count);
        Assert.Single(read.Models);
    }

    [Fact]
    public async Task Move_and_rotate_what_is_on_a_board()
    {
        var original = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        var before = original.Tracks.Cast<PcbTrack>().Where(t => t.IsFreePrimitive && t.Layer == 32).Select(t => t.Start.X).ToList();

        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        var r12 = board.Components.Cast<PcbComponent>().First(c => c.Designator == "R12");
        board.MoveComponentTo(r12, new CoordPoint(Coord.FromMm(50), Coord.FromMm(30)));   // its reference point goes there
        board.RotateComponent(r12, 90);                    // counter-clockwise about its reference point
        foreach (var track in board.Tracks.Cast<PcbTrack>().Where(t => t.IsFreePrimitive && t.Layer == 32))
            track.Translate(Coord.FromMm(1), Coord.Zero);  // free primitives move on their own

        var read = await SaveAndRead(board);
        var moved = read.Components.Cast<PcbComponent>().First(c => c.SourceDesignator == "R12");
        Assert.Equal(50, moved.X.ToMm(), 3);
        Assert.Equal(30, moved.Y.ToMm(), 3);
        Assert.Equal(270, moved.Rotation, 3);              // it was at 180
        var index = read.Components.ToList().IndexOf(moved);
        Assert.All(read.Pads.Cast<PcbPad>().Where(p => p.ComponentIndex == index),
            p => Assert.InRange(Math.Abs(p.Location.X.ToMm() - 50), 0, 1.5));
        var after = read.Tracks.Cast<PcbTrack>().Where(t => t.IsFreePrimitive && t.Layer == 32).Select(t => t.Start.X).ToList();
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before[0].ToMm() + 1, after[0].ToMm(), 3);
    }

    [Fact]
    public async Task Remove_primitives()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        var count = board.Tracks.Count;

        var gnd = (ushort)board.Nets.Select(n => n.Name).ToList().IndexOf("UGND");
        var removed = board.RemoveAll<PcbTrack>(t => t.IsFreePrimitive && t.NetIndex == gnd);   // unroute UGND
        Console.WriteLine($"Removed {removed} tracks");

        Assert.Equal(70, removed);
        var read = await SaveAndRead(board);
        Assert.Equal(count - 70, read.Tracks.Count);
        Assert.DoesNotContain(read.Tracks.Cast<PcbTrack>(), t => t.IsFreePrimitive && t.NetIndex == gnd);
    }

    [Fact]
    public async Task Save_and_check()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddNet(new PcbNet { Name = "VCC" });
        board.AddTrack(new PcbTrack
        {
            Start = new CoordPoint(Coord.FromMils(1500), Coord.FromMils(2000)),
            End = new CoordPoint(Coord.FromMils(4000), Coord.FromMils(2000)),
            Width = Coord.FromMils(20),
            NetIndex = 0,
        });

        await board.SaveAsync(Output("Board.PcbDoc"));
        var reread = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("Board.PcbDoc"));
        Console.WriteLine($"{reread.Components.Count} components, {reread.Pads.Count} pads, {reread.Tracks.Count} tracks, {reread.Nets.Count} nets");
        foreach (var diagnostic in reread.Diagnostics)
            Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");
        await new RasterRenderer().RenderAsync(reread, Output("Board.png"), new RenderOptions { Width = 1600, Height = 1000 });

        Assert.Single(reread.Tracks);
        Assert.Empty(reread.Diagnostics);
        using var image = SKBitmap.Decode(Output("Board.png"));
        Assert.Equal(1600, image.Width);
        Assert.True(image.Pixels.Distinct().Count() > 2);
    }
}
