using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>Board and polygon outlines with arc edges (<see cref="PcbOutlineEdge"/>).</summary>
public sealed class PcbOutlineEdgeTests
{
    private static string Root => Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    // 40 x 20 mm with a half-round tab on top from (40, 20) over to (20, 20), centred on (30, 20).
    private static PcbOutlineEdge[] Tab() =>
    [
        PcbOutlineEdge.Line(Mm(0, 0)), PcbOutlineEdge.Line(Mm(40, 0)),
        PcbOutlineEdge.Arc(Mm(40, 20), Mm(30, 20)),
        PcbOutlineEdge.Line(Mm(20, 20)), PcbOutlineEdge.Line(Mm(0, 20)),
    ];

    private static void Same(IReadOnlyList<PcbOutlineEdge> expected, IReadOnlyList<PcbOutlineEdge> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        static void Near(CoordPoint a, CoordPoint b) => Assert.True(Math.Abs((a.X - b.X).ToRaw()) <= 1 && Math.Abs((a.Y - b.Y).ToRaw()) <= 1, $"{a} != {b}");
        for (var i = 0; i < expected.Count; i++)
        {
            Near(expected[i].Start, actual[i].Start);
            Assert.Equal(expected[i].IsArc, actual[i].IsArc);
            if (expected[i].Center is { } c) { Near(c, actual[i].Center!.Value); Assert.Equal(expected[i].Clockwise, actual[i].Clockwise); }
        }
    }

    [Fact]
    public void A_board_outline_with_an_arc_reads_back_as_set_and_its_shape_follows_the_arc()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        board.SetBoardOutline(Tab());

        Same(Tab(), board.GetBoardOutlineEdges());
        Assert.True(board.IsOnBoard(Mm(30, 29.5)));      // under the top of the tab
        Assert.False(board.IsOnBoard(Mm(22, 29)));       // outside its curve
        Assert.Equal("1", board.BoardParameters!["KIND2"]);
        Assert.StartsWith("393.70", board.BoardParameters["R2"]);   // 10 mm, in mils
    }

    [Fact]
    public void A_clockwise_arc_bulges_the_other_way()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var notch = Tab();
        notch[2] = PcbOutlineEdge.Arc(Mm(40, 20), Mm(30, 20), clockwise: true);   // a half-round notch into the board

        board.SetBoardOutline(notch);

        Same(notch, board.GetBoardOutlineEdges());
        Assert.False(board.IsOnBoard(Mm(30, 15)));
        Assert.True(board.IsOnBoard(Mm(30, 5)));
    }

    [Fact]
    public void Edges_read_from_a_rounded_board_set_it_again_unchanged_and_survive_saving()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(50), Coord.FromMm(30)), Coord.FromMm(3));
        var points = board.GetBoardOutline();
        var edges = board.GetBoardOutlineEdges();
        Assert.Equal(4, edges.Count(e => e.IsArc && e.Clockwise));   // Altium draws the board clockwise

        board.SetBoardOutline(edges);
        Assert.Equal(points, board.GetBoardOutline());

        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        Same(edges, new PcbDocReader().Read(stream).GetBoardOutlineEdges());
    }

    [Theory]
    [InlineData("VCOCXO Breakout.PcbDoc")]
    [InlineData("MAX5719 Breakout.PcbDoc")]
    [InlineData("USB Power Adapter.PcbDoc")]
    public async Task An_Altium_board_s_edges_give_back_its_outline(string file)
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(Root, "TestData", file));
        var points = board.GetBoardOutline();

        board.SetBoardOutline(board.GetBoardOutlineEdges());

        var again = board.GetBoardOutline();
        Assert.Equal(points.Count, again.Count);
        for (var i = 0; i < points.Count; i++)
            Assert.True(Math.Abs((points[i].X - again[i].X).ToRaw()) <= 2 && Math.Abs((points[i].Y - again[i].Y).ToRaw()) <= 2, $"{points[i]} != {again[i]}");
    }

    [Fact]
    public void An_arc_must_end_as_far_from_its_centre_as_it_starts()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var wrong = Tab();
        wrong[2] = PcbOutlineEdge.Arc(Mm(40, 20), Mm(31, 20));

        Assert.Throws<ArgumentException>(() => board.SetBoardOutline(wrong));
        Assert.Throws<ArgumentException>(() => new PcbPolygon().SetOutline([PcbOutlineEdge.Line(Mm(0, 0)), PcbOutlineEdge.Line(Mm(1, 0))]));
    }

    [Fact]
    public void A_polygon_with_an_arc_edge_pours_to_the_arc()
    {
        var board = PcbRouteTests.Board();                    // C1 and J1 at y 5
        board.SetBoardOutline(Tab());
        var gnd = new PcbPolygon { Layer = 32, Net = "GND", Name = "GND" };
        gnd.SetOutline(Tab());
        board.AddPolygon(gnd);

        Assert.Equal(6, gnd.Vertices.Count);                  // closed
        Assert.Equal(1, gnd.OutlineVertices.Count(v => v.Kind == 1));
        board.Pour(gnd);

        var region = Assert.Single(board.Regions.Cast<PcbRegion>());
        Assert.True(PcbGeometry.IsInside(region.Outline, Mm(30, 29.5)));
        Assert.False(PcbGeometry.IsInside(region.Outline, Mm(22, 29)));
    }
}
