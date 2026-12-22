using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using Xunit;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// A PcbDoc stores every region twice — Regions6 (arcs flattened) and ShapeBasedRegions6 (arc-exact) —
/// as two parallel collections. These tests verify an edit to the Regions6 copy mirrors onto its
/// shape-based twin so the file cannot end up holding two different outlines for one region, and that a
/// component move (which already moves the twin as an owned primitive) does not move it twice.
/// </summary>
public sealed class PcbDocRegionTwinSyncTests
{
    [Fact]
    public void SetOutline_MirrorsStraightSegmentsOntoTwin_DroppingArcs()
    {
        var region = PcbRegion.Create()
            .AddPoint(Coord.Zero, Coord.Zero)
            .AddPoint(Coord.OneMm, Coord.Zero)
            .AddPoint(Coord.OneMm, Coord.OneMm)
            .Build();
        var twin = new PcbShapeBasedRegion();
        twin.Outline.Add(new PcbExtendedVertex { X = 999, Y = 999, IsRoundRaw = 1, CenterX = 5, CenterY = 6, Radius = 7 });
        region.ShapeBasedTwin = twin;

        var pts = new[]
        {
            new CoordPoint(Coord.FromMils(10), Coord.FromMils(10)),
            new CoordPoint(Coord.FromMils(20), Coord.FromMils(10)),
            new CoordPoint(Coord.FromMils(20), Coord.FromMils(20)),
            new CoordPoint(Coord.FromMils(10), Coord.FromMils(20)),
        };
        region.SetOutline(pts);

        Assert.Equal(pts.Length + 1, twin.Outline.Count);   // closed by repeating the first vertex, as Altium stores it
        Assert.Equal((twin.Outline[0].X, twin.Outline[0].Y), (twin.Outline[^1].X, twin.Outline[^1].Y));
        for (var i = 0; i < pts.Length; i++)
        {
            Assert.Equal(pts[i].X.ToRaw(), twin.Outline[i].X);
            Assert.Equal(pts[i].Y.ToRaw(), twin.Outline[i].Y);
            Assert.Equal(0, twin.Outline[i].IsRoundRaw); // arc data dropped — the new outline is a polygon
        }
    }

    [Fact]
    public void Translate_MovesTwin_PreservingArcCenters()
    {
        var region = PcbRegion.Create().AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.OneMm, Coord.OneMm).Build();
        var twin = new PcbShapeBasedRegion();
        twin.Outline.Add(new PcbExtendedVertex { X = 100, Y = 200, IsRoundRaw = 1, CenterX = 100, CenterY = 200, Radius = 50 });
        region.ShapeBasedTwin = twin;

        var dx = Coord.FromMils(5);
        var dy = Coord.FromMils(-3);
        region.Translate(dx, dy);

        Assert.Equal(100 + dx.ToRaw(), twin.Outline[0].X);
        Assert.Equal(200 + dy.ToRaw(), twin.Outline[0].Y);
        Assert.Equal(1, twin.Outline[0].IsRoundRaw);               // still an arc (preserved, not flattened)
        Assert.Equal(100 + dx.ToRaw(), twin.Outline[0].CenterX);   // arc centre moved with the vertex
        Assert.Equal(200 + dy.ToRaw(), twin.Outline[0].CenterY);
    }

    [Fact]
    public void ComponentMove_MovesLinkedTwinExactlyOnce_NotTwice()
    {
        var doc = new PcbDocument();
        var comp = PcbComponent.Create("U1").Build();
        doc.AddComponent(comp); // index 0

        var region = PcbRegion.Create().AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.OneMm, Coord.OneMm).Build();
        region.ComponentIndex = 0;
        doc.AddRegion(region);

        var twin = new PcbShapeBasedRegion { ComponentIndex = 0 };
        twin.Outline.Add(new PcbExtendedVertex { X = 0, Y = 0 });
        twin.Outline.Add(new PcbExtendedVertex { X = 1000, Y = 1000 });
        doc.ShapeBasedRegions.Add(twin);
        region.ShapeBasedTwin = twin; // as the reader links a loaded board

        var dx = Coord.FromMils(10);
        comp.TranslateBy(dx, Coord.Zero);

        // The twin is both an owned primitive (moved by the component move) and the region's linked twin.
        // It must move exactly once — the component path suppresses the region's propagation.
        Assert.Equal(0 + dx.ToRaw(), twin.Outline[0].X);
        Assert.Equal(1000 + dx.ToRaw(), twin.Outline[1].X);
    }

    [SkippableFact]
    public void SetOutline_OnRealBoard_KeepsBothStoredCopiesConsistent()
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        var path = Path.Combine(root, "TestData", "SPI Isolator.PcbDoc");
        Skip.If(!File.Exists(path), "Test data not available");

        var doc = new PcbDocReader().Read(File.OpenRead(path));
        Skip.If(doc.Regions.Count == 0 || doc.Regions.Count != doc.ShapeBasedRegions.Count,
            "Board has no 1:1 region/shape-based-region pairing");

        var region = (PcbRegion)doc.Regions[0];
        var newPts = new[]
        {
            new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
            new CoordPoint(Coord.FromMils(1100), Coord.FromMils(1000)),
            new CoordPoint(Coord.FromMils(1100), Coord.FromMils(1100)),
            new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1100)),
        };
        region.SetOutline(newPts);

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        var rt = new PcbDocReader().Read(ms);

        // After the round-trip the two stored copies of region 0 describe the same new square — the twin
        // followed the edit instead of keeping the old outline.
        var rtRegion = (PcbRegion)rt.Regions[0];
        var rtTwin = rt.ShapeBasedRegions[0];
        Assert.Equal(Bbox(newPts), BboxRegion(rtRegion));
        Assert.Equal(Bbox(newPts), BboxShape(rtTwin));
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(512)]
    public void An_outline_whose_count_starts_with_a_zero_byte_reads_back(int points)
    {
        // 256 and 512 points put a zero byte where a null may end the properties.
        var circle = Enumerable.Range(0, points).Select(i => new CoordPoint(
            Coord.FromMm(20 + 10 * Math.Cos(2 * Math.PI * i / points)), Coord.FromMm(20 + 10 * Math.Sin(2 * Math.PI * i / points)))).ToList();
        var region = PcbRegion.Create().AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.OneMm, Coord.OneMm).Build();
        region.Layer = 1;
        region.SetOutline(circle);
        region.Holes.Add([new CoordPoint(Coord.FromMm(19), Coord.FromMm(19)), new CoordPoint(Coord.FromMm(21), Coord.FromMm(19)), new CoordPoint(Coord.FromMm(20), Coord.FromMm(21))]);
        var after = PcbRegion.Create().AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.OneMm, Coord.Zero).AddPoint(Coord.OneMm, Coord.OneMm).Build();
        after.Layer = 1;
        var board = new PcbDocument();
        board.AddRegion(region);
        board.AddRegion(after);

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        ms.Position = 0;
        var read = new PcbDocReader().Read(ms);

        Assert.Empty(read.Diagnostics);
        Assert.Equal(2, read.ShapeBasedRegions.Count);
        Assert.Equal(points + 1, read.ShapeBasedRegions[0].Outline.Count);
        Assert.Single(read.ShapeBasedRegions[0].Holes);
        Assert.Equal(4, read.ShapeBasedRegions[1].Outline.Count);
    }

    private static (long, long, long, long) Bbox(IReadOnlyList<CoordPoint> pts)
    {
        long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
        foreach (var p in pts)
        {
            minX = Math.Min(minX, p.X.ToRaw()); maxX = Math.Max(maxX, p.X.ToRaw());
            minY = Math.Min(minY, p.Y.ToRaw()); maxY = Math.Max(maxY, p.Y.ToRaw());
        }
        return (minX, minY, maxX, maxY);
    }

    private static (long, long, long, long) BboxRegion(PcbRegion r) => Bbox(r.Outline);

    private static (long, long, long, long) BboxShape(PcbShapeBasedRegion r)
    {
        long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
        foreach (var v in r.Outline)
        {
            minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
            minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
        }
        return (minX, minY, maxX, maxY);
    }

    private static PcbDocument Reread(PcbDocument board)
    {
        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        return new PcbDocReader().Read(stream);
    }

    [Fact]
    public void A_region_added_in_code_is_saved_with_the_twin_Altium_writes()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var copper = PcbRegion.Create().OnLayer(1)
            .AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.FromMm(4), Coord.Zero).AddPoint(Coord.FromMm(4), Coord.FromMm(3))
            .Build();
        copper.Holes.Add(new List<CoordPoint> { new(Coord.FromMm(2), Coord.FromMm(0.5)), new(Coord.FromMm(3), Coord.FromMm(0.5)), new(Coord.FromMm(3), Coord.FromMm(1)) });
        copper.NetIndex = board.GetOrAddNet("GND");
        board.AddRegion(copper);

        var reread = Reread(board);

        var twin = Assert.Single(reread.ShapeBasedRegions);
        Assert.Equal((1, reread.Nets.ToList().FindIndex(n => n.Name == "GND")), (twin.Layer, twin.NetIndex));
        Assert.Equal(4, twin.Outline.Count);                                    // three corners, closed
        Assert.Equal((twin.Outline[0].X, twin.Outline[0].Y), (twin.Outline[3].X, twin.Outline[3].Y));
        Assert.Single(twin.Holes);
        Assert.Equal("TOP", twin.GetProperty("V7_LAYER"));
        Assert.Same(reread.ShapeBasedRegions[0], ((PcbRegion)reread.Regions[0]).ShapeBasedTwin);   // aligned again
    }

    [Fact]
    public void A_removed_region_takes_its_twin_with_it()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        foreach (var layer in new[] { 1, 32 })
            board.AddRegion(PcbRegion.Create().OnLayer(layer)
                .AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.OneMm, Coord.Zero).AddPoint(Coord.OneMm, Coord.OneMm).Build());
        var reread = Reread(board);

        reread.RemoveRegion(reread.Regions[0]);
        var again = Reread(reread);

        Assert.Equal(32, Assert.Single(again.ShapeBasedRegions).Layer);
    }

    [Fact]
    public void A_removed_polygon_takes_its_poured_copper_and_renumbers_the_rest()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        PcbRegion Pour(ushort polygon)
        {
            var region = PcbRegion.Create().OnLayer(1)
                .AddPoint(Coord.Zero, Coord.Zero).AddPoint(Coord.OneMm, Coord.Zero).AddPoint(Coord.OneMm, Coord.OneMm).Build();
            region.PolygonIndex = polygon;
            return region;
        }
        var first = new PcbPolygon { Layer = 1, Net = "GND" };
        var second = new PcbPolygon { Layer = 1, Net = "VCC" };
        board.AddPolygon(first);
        board.AddPolygon(second);
        board.AddRegion(Pour(0));
        board.AddRegion(Pour(1));
        var reread = Reread(board);

        reread.RemovePolygon(reread.Polygons.Cast<PcbPolygon>().First());
        var again = Reread(reread);

        Assert.Equal(0, ((PcbRegion)Assert.Single(again.Regions)).PolygonIndex);
        Assert.Equal(0, Assert.Single(again.ShapeBasedRegions).PolygonIndex);
    }
}
