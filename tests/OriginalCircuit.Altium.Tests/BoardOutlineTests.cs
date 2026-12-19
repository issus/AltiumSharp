using System.Globalization;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Setting a board's outline (<see cref="PcbDocument.SetBoardOutline(IEnumerable{CoordPoint})"/>),
/// reading it back without a stale cache, and testing points against it.
/// </summary>
public sealed class BoardOutlineTests
{
    private static string TestData(string name) =>
        Path.Combine(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..")), "TestData", name);

    private static bool IsOutlineKey(string key) =>
        System.Text.RegularExpressions.Regex.IsMatch(key, @"^(KIND|VX|VY|CX|CY|SA|EA|R)\d+$");

    private static CoordPoint P(double xMm, double yMm) => new(Coord.FromMm(xMm), Coord.FromMm(yMm));

    private static PcbDocument RoundTrip(PcbDocument doc)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        return new PcbDocReader().Read(ms);
    }

    [SkippableFact]
    public void A_rounded_rectangle_is_written_as_Altium_writes_it()
    {
        var path = TestData("MAX5719 Breakout.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");
        var doc = new PcbDocReader().Read(File.OpenRead(path));
        var original = doc.BoardParametersOrdered!.Where(kv => IsOutlineKey(kv.Key)).ToList();

        // The board is a rounded rectangle with 143 mil corners; its extent comes from the vertex keys.
        double V(string key) => double.Parse(doc.BoardParameters![key].Replace("mil", ""), CultureInfo.InvariantCulture);
        var xs = Enumerable.Range(0, 9).Select(i => V($"VX{i}")).ToList();
        var ys = Enumerable.Range(0, 9).Select(i => V($"VY{i}")).ToList();
        static Coord Mils(double v) => Coord.FromRaw((int)Math.Round(v * 10000));   // exact, where FromMils truncates
        var rect = new CoordRect(Mils(xs.Min()), Mils(ys.Min()), Mils(xs.Max()), Mils(ys.Max()));

        doc.SetBoardOutline(rect, Coord.FromMils(143));

        Assert.Equal(original, doc.BoardParametersOrdered!.Where(kv => IsOutlineKey(kv.Key)).ToList());
        Assert.Equal(original.Select(kv => kv.Value), original.Select(kv => doc.BoardParameters![kv.Key]));
    }

    [Fact]
    public void A_new_board_takes_its_outline_and_keeps_it_through_a_save()
    {
        var doc = new PcbDocument();
        var rect = new CoordRect(Coord.FromMm(10), Coord.FromMm(20), Coord.FromMm(60), Coord.FromMm(50));
        doc.SetBoardOutline(rect, Coord.FromMm(3));

        var reread = RoundTrip(doc);
        var outline = reread.GetBoardOutline();
        var box = CoordRect.Union(outline.Select(p => new CoordRect(p, p)));
        Assert.Equal(50, box.Width.ToMm(), 3);
        Assert.Equal(30, box.Height.ToMm(), 3);

        Assert.True(reread.IsOnBoard(new CoordPoint(Coord.FromMm(35), Coord.FromMm(35))));
        Assert.True(reread.IsOnBoard(new CoordPoint(Coord.FromMm(10), Coord.FromMm(35))));      // on the edge
        Assert.False(reread.IsOnBoard(new CoordPoint(Coord.FromMm(10.5), Coord.FromMm(20.5)))); // the rounded corner
        Assert.False(reread.IsOnBoard(new CoordPoint(Coord.FromMm(70), Coord.FromMm(35))));
    }

    [Fact]
    public void The_outline_follows_each_change()
    {
        var doc = new PcbDocument();
        Assert.Empty(doc.GetBoardOutline());
        Assert.False(doc.IsOnBoard(CoordPoint.Zero));

        doc.SetBoardOutline(new[] { P(0, 0), P(10, 0), P(0, 10) });
        Assert.Equal(3, doc.GetBoardOutline().Count);

        doc.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(20), Coord.FromMm(20)));
        Assert.Equal(4, doc.GetBoardOutline().Count);
        Assert.Equal(40, doc.BoardParameters!.Keys.Count(IsOutlineKey));                          // no keys left from the triangle
        Assert.Equal(5, doc.BoardParameters!.Keys.Count(k => k.StartsWith("KIND")));              // four corners and the closing vertex
    }

    [Fact]
    public void A_board_cutout_is_off_the_board()
    {
        var doc = new PcbDocument();
        doc.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(40), Coord.FromMm(40)));
        var cutout = new PcbRegion { Layer = 74, Kind = 1, IsBoardCutout = true };
        cutout.SetOutline(new[]
        {
            new CoordPoint(Coord.FromMm(10), Coord.FromMm(10)), new CoordPoint(Coord.FromMm(20), Coord.FromMm(10)),
            new CoordPoint(Coord.FromMm(20), Coord.FromMm(20)), new CoordPoint(Coord.FromMm(10), Coord.FromMm(20)),
        });
        doc.AddRegion(cutout);

        Assert.False(doc.IsOnBoard(new CoordPoint(Coord.FromMm(15), Coord.FromMm(15))));
        Assert.True(doc.IsOnBoard(new CoordPoint(Coord.FromMm(25), Coord.FromMm(15))));
        Assert.True(doc.IsOnBoard(new CoordPoint(Coord.FromMm(10), Coord.FromMm(15))));    // the cut-out's edge is board edge
    }

    [Fact]
    public void Too_few_corners_or_too_large_a_radius_is_refused()
    {
        var doc = new PcbDocument();
        Assert.Throws<ArgumentException>(() => doc.SetBoardOutline(new[] { CoordPoint.Zero, P(1, 0) }));
        Assert.Throws<ArgumentException>(() => doc.SetBoardOutline(
            new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(10), Coord.FromMm(4)), Coord.FromMm(2.5)));
    }

    [Fact]
    public void PcbGeometry_tests_points_against_a_polygon()
    {
        var square = new[] { P(0, 0), P(100, 0), P(100, 100), P(0, 100) };
        Assert.True(PcbGeometry.IsInside(square, P(50, 50)));
        Assert.True(PcbGeometry.IsInside(square, P(0, 50)));
        Assert.True(PcbGeometry.IsOnEdge(square, P(0, 50)));
        Assert.False(PcbGeometry.IsOnEdge(square, P(50, 50)));
        Assert.False(PcbGeometry.IsInside(square, P(150, 50)));
    }
}
