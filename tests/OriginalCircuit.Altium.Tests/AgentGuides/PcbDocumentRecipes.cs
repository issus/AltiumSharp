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

        Assert.Empty(board.Components);
        Assert.Empty(board.Nets);
        Assert.NotEmpty(board.Rules);
        Assert.Equal(4, board.GetBoardOutline().Count);
        var read = await SaveAndRead(board);
        Assert.Equal(board.Rules.Count, read.Rules.Count);
    }

    [Fact]
    public async Task Board_outline()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        double width = 2000, height = 1200;                // mils; the board's bottom-left corner at (0, 0)
        var corners = new[] { (0.0, 0.0), (width, 0.0), (width, height), (0.0, height), (0.0, 0.0) };   // closed: last = first
        var parameters = board.BoardParametersOrdered!;
        for (var i = 0; i < corners.Length; i++)
        {
            foreach (var (key, mils) in new[] { ($"VX{i}", corners[i].Item1), ($"VY{i}", corners[i].Item2) })
            {
                var value = mils.ToString(CultureInfo.InvariantCulture) + "mil";
                parameters[parameters.FindIndex(p => p.Key == key)] = new(key, value);
                board.BoardParameters![key] = value;
            }
        }
        board.BoardRegions[0].SetOutline(corners.Take(4).Select(c => new CoordPoint(Coord.FromMils(c.Item1), Coord.FromMils(c.Item2))));

        var read = await SaveAndRead(board);
        var outline = read.GetBoardOutline();
        Assert.Equal(4, outline.Count);
        Assert.Equal(2000, outline.Max(p => p.X.ToMils()), 3);
        Assert.Equal(1200, outline.Max(p => p.Y.ToMils()), 3);
        Assert.Equal(0, outline.Min(p => p.X.ToMils()), 3);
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
        var part = (PcbComponent)footprints["QFN-24"]!;    // this object, and its primitives, become the board's
        board.AddComponent(part);
        var index = board.Components.Count - 1;            // the placed primitives name their component by this index
        part.Layer = 1;                                    // top side
        part.SourceDesignator = "U1";
        part.NameOn = true;
        foreach (var pad in part.Pads.Cast<PcbPad>()) { pad.ComponentIndex = index; board.AddPad(pad); }
        foreach (var track in part.Tracks.Cast<PcbTrack>()) { track.ComponentIndex = index; board.AddTrack(track); }
        foreach (var arc in part.Arcs.Cast<PcbArc>()) { arc.ComponentIndex = index; board.AddArc(arc); }
        foreach (var via in part.Vias.Cast<PcbVia>()) { via.ComponentIndex = index; board.AddVia(via); }
        foreach (var text in part.Texts.Cast<PcbText>()) { text.ComponentIndex = index; board.AddText(text); }
        foreach (var fill in part.Fills.Cast<PcbFill>()) { fill.ComponentIndex = index; board.AddFill(fill); }
        foreach (var region in part.Regions.Cast<PcbRegion>()) { region.ComponentIndex = index; board.AddRegion(region); }
        foreach (var body in part.ComponentBodies.Cast<PcbComponentBody>()) { body.ComponentIndex = index; board.AddComponentBody(body); }
        board.Models.AddRange(footprints.Models.Where(m => part.ComponentBodies.Any(b => ((PcbComponentBody)b).ModelId == m.Id)));
        board.AddText(new PcbText
        {
            Text = "U1",
            IsDesignator = true,                           // the text Altium shows as the designator
            ComponentIndex = index,
            Location = new CoordPoint(Coord.FromMm(-2), Coord.FromMm(2.6)),
            Height = Coord.FromMm(1),
            StrokeWidth = Coord.FromMm(0.15),
            Layer = 33,
        });
        part.MoveTo(new CoordPoint(Coord.FromMm(25), Coord.FromMm(15)));   // moves the part and everything it owns

        foreach (var pad in part.Pads.Cast<PcbPad>().Where(p => p.Designator is "25"))
            pad.NetIndex = NetIndex("GND");                // the exposed pad

        var read = await SaveAndRead(board);
        var placed = (PcbComponent)Assert.Single(read.Components);
        Assert.Equal("QFN-24", placed.Name);
        Assert.Equal("U1", placed.SourceDesignator);
        Assert.Equal(25, placed.X.ToMm(), 3);
        Assert.Equal(25, placed.Pads.Count);
        Assert.Equal(25, read.Pads.Count);
        Assert.All(read.Pads.Cast<PcbPad>(), p => Assert.Equal(0, p.ComponentIndex));
        var exposed = read.Pads.Cast<PcbPad>().Single(p => p.Designator == "25");
        Assert.Equal("GND", read.Nets[exposed.NetIndex].Name);
        Assert.Equal(25, exposed.Location.X.ToMm(), 2);
        Assert.Equal(15, exposed.Location.Y.ToMm(), 2);
        var designator = read.Texts.Cast<PcbText>().Single(t => t.IsDesignator);
        Assert.Equal("U1", designator.Text);
        Assert.Equal(23, designator.Location.X.ToMm(), 3);
        Assert.Single(read.ComponentBodies);
        Assert.Single(read.Models);
        Assert.Equal(54, placed.Children.Count());              // 25 pads, 20 tracks, 4 vias, 2 arcs, a fill, a body, the designator
    }

    [Fact]
    public async Task Move_and_rotate_what_is_on_a_board()
    {
        var original = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        var before = original.Tracks.Cast<PcbTrack>().Where(t => t.IsFreePrimitive && t.Layer == 32).Select(t => t.Start.X).ToList();

        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        var r12 = board.Components.Cast<PcbComponent>().First(c => c.SourceDesignator == "R12");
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
