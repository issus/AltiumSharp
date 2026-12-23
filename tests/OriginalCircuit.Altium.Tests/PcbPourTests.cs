using Clipper2Lib;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="PcbDocument.Pour"/> and <see cref="PcbDocument.PourAll"/>: polygons poured as Altium pours them.</summary>
public sealed class PcbPourTests
{
    private static string Root => Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    // C1 (SMD, VIN and GND) at (5, 5) and J1 (through-hole, VIN and GND) at (20, 5), on a 30 x 15 mm board with
    // the blank board's rules: 10 mil clearance, polygons joined by thermal reliefs with 10 mil spokes and air gap.
    private static PcbDocument Board()
    {
        var board = PcbRouteTests.Board();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));
        return board;
    }

    private static PcbPolygon Polygon(PcbDocument board, string net, int layer, double x0, double y0, double x1, double y1)
    {
        var polygon = new PcbPolygon { Layer = layer, Net = net, Name = $"{net}_L{layer}" };
        foreach (var (x, y) in new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) })
            polygon.AddVertex(Mm(x, y));
        board.AddPolygon(polygon);
        return polygon;
    }

    private static bool Covered(PcbDocument board, PcbPolygon polygon, CoordPoint point)
    {
        var index = board.Polygons.ToList().IndexOf(polygon);
        return board.Regions.Cast<PcbRegion>().Any(r => r.PolygonIndex == index
            && PcbGeometry.IsInside(r.Outline, point) && !r.Holes.Any(h => PcbGeometry.IsInside(h, point)));
    }

    [Fact]
    public void A_pour_fills_its_outline_clear_of_other_nets_and_joins_its_own()
    {
        var board = Board();
        var gnd = Polygon(board, "GND", 1, 1, 1, 29, 14);

        var pieces = board.Pour(gnd);

        var piece = Assert.Single(pieces);
        Assert.Equal((1, (ushort)0, 0, (ushort)0xFFFF), (piece.Layer, piece.PolygonIndex, piece.SubPolyIndex, piece.NetIndex));
        Assert.True(Covered(board, gnd, Mm(10, 10)));
        Assert.False(Covered(board, gnd, Mm(3.65, 5)));     // 0.1 mm from C1.1 (VIN): inside the 10 mil clearance
        Assert.True(Covered(board, gnd, Mm(3.35, 5)));      // 0.4 mm from it
        Assert.False(Covered(board, gnd, Mm(17.7, 5)));     // 0.18 mm from J1.1 (VIN)

        var check = board.CheckCopper();
        Assert.Empty(check.Of(PcbCheckKind.Short));
        Assert.Empty(check.Of(PcbCheckKind.Clearance));
        Assert.Equal("VIN", Assert.Single(check.Of(PcbCheckKind.Unrouted)).Net);   // GND is joined by the pour
    }

    [Fact]
    public void A_pour_keeps_clear_of_all_of_a_region_whose_outline_crosses_itself()
    {
        var board = Board();
        var gnd = Polygon(board, "GND", 1, 1, 1, 29, 14);
        // Two triangles that meet in the middle, one of them the wrong way round.
        var region = new PcbRegion { Layer = 1, Net = "VIN" };
        region.SetOutline([Mm(10, 9), Mm(14, 12), Mm(14, 9), Mm(10, 12)]);
        board.AddRegion(region);

        board.Pour(gnd);

        foreach (var x in new[] { 9.9, 10.5, 13.5, 14.1 }) Assert.False(Covered(board, gnd, Mm(x, 10.5)), $"copper at {x}");
        Assert.True(Covered(board, gnd, Mm(9, 10.5)));
        Assert.Empty(board.CheckCopper().Of(PcbCheckKind.Clearance));
        Assert.Empty(board.CheckCopper().Of(PcbCheckKind.Short));
    }

    [Fact]
    public void Pads_of_its_net_get_thermal_relief_spokes_or_direct_copper_as_the_PolygonConnect_rule_says()
    {
        var board = Board();
        var gnd = Polygon(board, "GND", 1, 1, 1, 29, 14);

        board.Pour(gnd);

        // C1.2 spans x 5.35 to 6.25, y 4.5 to 5.5; its air gap is 10 mil wide, its spokes 10 mil.
        Assert.True(Covered(board, gnd, Mm(6.37, 5)));      // on the spoke to the right
        Assert.False(Covered(board, gnd, Mm(6.37, 5.3)));   // in the air gap beside it
        Assert.False(Covered(board, gnd, Mm(6.37, 4.7)));
        Assert.True(Covered(board, gnd, Mm(5.8, 5.6)));     // on the spoke up

        board.AddRuleFirst(new PcbPolygonConnectRule { ConnectStyle = "Direct", Scope1Expression = "All", Scope2Expression = "All" });
        board.Pour(gnd);

        Assert.True(Covered(board, gnd, Mm(6.37, 5.3)));
        Assert.True(Covered(board, gnd, Mm(5.8, 5)));       // over the pad itself
    }

    [Fact]
    public void Copper_joined_to_none_of_its_net_and_small_islands_are_removed_unless_the_polygon_keeps_them()
    {
        var board = Board();
        var dead = Polygon(board, "GND", 1, 24, 8, 29, 14);       // nothing of GND there
        var island = Polygon(board, "GND", 32, 10, 10, 11, 11);   // 1 mm square: 1550 square mils

        Assert.Empty(board.Pour(dead));
        dead.RemoveDead = false;
        Assert.Single(board.Pour(dead));

        island.RemoveDead = false;
        Assert.Empty(board.Pour(island));
        island.RemoveIslandsByArea = false;
        Assert.Single(board.Pour(island));
    }

    [Fact]
    public void Pouring_all_pours_in_pour_order_each_clear_of_those_before()
    {
        var board = Board();
        var vin = Polygon(board, "VIN", 32, 8, 8, 14, 12);
        vin.RemoveDead = false;
        vin.PourIndex = 0;
        var gnd = Polygon(board, "GND", 32, 1, 1, 29, 14);
        gnd.PourIndex = 1;

        board.PourAll();

        Assert.True(Covered(board, vin, Mm(11, 10)));
        Assert.False(Covered(board, gnd, Mm(11, 10)));
        Assert.False(Covered(board, gnd, Mm(14.1, 10)));    // 0.1 mm from the VIN pour
        Assert.True(Covered(board, gnd, Mm(14.5, 10)));
        var check = board.CheckCopper();
        Assert.Empty(check.Of(PcbCheckKind.Short));
        Assert.Empty(check.Of(PcbCheckKind.Clearance));

        Assert.Equal(1, board.RemovePour(vin));
        Assert.Empty(board.Regions.Cast<PcbRegion>().Where(r => r.PolygonIndex == 0));
    }

    [Fact]
    public void Pouring_some_polygons_leaves_the_copper_of_the_others_and_keeps_clear_of_it()
    {
        var board = Board();
        var vin = Polygon(board, "VIN", 32, 8, 8, 14, 12);
        vin.RemoveDead = false;
        vin.PourIndex = 1;
        var gnd = Polygon(board, "GND", 32, 1, 1, 29, 14);
        gnd.PourIndex = 0;
        board.Pour(vin);
        var kept = Assert.Single(board.Regions);

        Assert.NotEmpty(board.Pour([gnd]));

        Assert.Contains(kept, board.Regions);
        Assert.False(Covered(board, gnd, Mm(11, 10)));
        Assert.False(Covered(board, gnd, Mm(14.1, 10)));
        Assert.True(Covered(board, gnd, Mm(14.5, 10)));

        var count = board.Regions.Count;
        Assert.Throws<ArgumentException>(() => board.Pour([gnd, new PcbPolygon()]));
        Assert.Equal(count, board.Regions.Count);
    }

    [Fact]
    public void A_poured_board_saves_each_piece_with_the_twin_Altium_writes()
    {
        var board = Board();
        board.Pour(Polygon(board, "GND", 1, 1, 1, 29, 14));

        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        var reread = new PcbDocReader().Read(stream);

        var region = Assert.Single(reread.Regions.Cast<PcbRegion>());
        Assert.Equal((ushort)0, region.PolygonIndex);
        var twin = Assert.Single(reread.ShapeBasedRegions);
        Assert.Equal((ushort)0, twin.PolygonIndex);
        Assert.Empty(reread.CheckCopper().Of(PcbCheckKind.UnpouredPolygon));
    }

    [Fact]
    public void A_hatched_polygon_is_not_poured()
    {
        var board = Board();
        var hatched = Polygon(board, "GND", 1, 1, 1, 29, 14);
        hatched.HatchStyle = "90Degree";

        Assert.Throws<NotSupportedException>(() => board.Pour(hatched));
        Assert.Throws<NotSupportedException>(() => board.PourAll());
        Assert.Empty(board.Regions);
    }

    [Theory]
    [InlineData("USB Power Adapter.PcbDoc")]
    [InlineData("MAX5719 Breakout.PcbDoc")]
    [InlineData("VCOCXO Breakout.PcbDoc")]
    public async Task Repouring_a_board_gives_the_copper_Altium_poured(string file)
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(Root, "TestData", file));
        var theirs = Copper(board.Regions.Cast<PcbRegion>().Where(r => r.PolygonIndex != 0xFFFF));
        var pieces = board.Regions.Cast<PcbRegion>().Count(r => r.PolygonIndex != 0xFFFF);

        board.PourAll();

        var mine = Copper(board.Regions.Cast<PcbRegion>().Where(r => r.PolygonIndex != 0xFFFF));
        var differ = Clipper.Area(Clipper.Xor(theirs, mine, FillRule.NonZero));
        Assert.True(differ < 0.005 * Clipper.Area(theirs), $"{differ / Clipper.Area(theirs):P2} differs");
        Assert.Equal(pieces, board.Regions.Cast<PcbRegion>().Count(r => r.PolygonIndex != 0xFFFF));
    }

    private static Paths64 Copper(IEnumerable<PcbRegion> regions)
    {
        var paths = new Paths64();
        Path64 Ring(IEnumerable<CoordPoint> points, bool positive)
        {
            var path = new Path64(points.Select(p => new Point64(p.X.ToRaw(), p.Y.ToRaw())));
            if (Clipper.IsPositive(path) != positive) path.Reverse();
            return path;
        }
        foreach (var region in regions)
        {
            paths.Add(Ring(region.Outline, true));
            paths.AddRange(region.Holes.Select(h => Ring(h, false)));
        }
        return Clipper.Union(paths, FillRule.NonZero);
    }
}
