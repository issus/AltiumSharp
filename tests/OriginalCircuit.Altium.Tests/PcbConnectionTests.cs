using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="PcbDocument.Connections"/>: the ratsnest a board keeps in its Connections6 storage.</summary>
public sealed class PcbConnectionTests
{
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    private static PcbDocument RoundTrip(PcbDocument board)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        return new PcbDocReader().Read(new MemoryStream(ms.ToArray()));
    }

    private static List<(string? Net, CoordPoint Start, CoordPoint End)> Lines(PcbDocument board) =>
        board.Connections.Select(c => (c.Net, c.Start, c.End)).OrderBy(c => c.Net).ToList();

    [Fact]
    public void The_ratsnest_joins_the_pads_of_a_net_its_copper_does_not()
    {
        var board = PcbRouteTests.Board();
        var (c1, j1) = (board.FindPad("C1", "1")!, board.FindPad("J1", "1")!);
        var (c2, j2) = (board.FindPad("C1", "2")!, board.FindPad("J1", "2")!);

        Assert.Equal([("GND", c2.Location, j2.Location), ("VIN", c1.Location, j1.Location)], Lines(board));
        Assert.Equal([1, 74], board.Connections.Single(c => c.Net == "VIN") is var vin ? new[] { vin.StartLayer, vin.EndLayer } : []);

        board.Route(c1).To(Mm(4.2, 8)).To(j1, PcbBend.HorizontalFirst);
        Assert.Equal("GND", Assert.Single(board.Connections).Net);
    }

    [Fact]
    public void A_saved_ratsnest_reads_back_and_saves_again_unchanged()
    {
        var board = PcbRouteTests.Board();
        var read = RoundTrip(board);

        Assert.Equal(Lines(board), Lines(read));
        Assert.All(read.Connections, c => Assert.Equal(43, c.Record!.Length));
        Assert.Equal(read.Connections.Select(c => Convert.ToHexString(c.Record!)), RoundTrip(read).Connections.Select(c => Convert.ToHexString(c.Record!)));
    }

    [Fact]
    public void Moving_turning_or_flipping_a_part_lays_its_nets_lines_out_again()
    {
        var board = RoundTrip(PcbRouteTests.Board());
        var header = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "J1");

        header.MoveTo(Mm(25, 10));
        var moved = RoundTrip(board);
        Assert.Equal([("GND", moved.FindPad("C1", "2")!.Location, moved.FindPad("J1", "2")!.Location),
                      ("VIN", moved.FindPad("C1", "1")!.Location, moved.FindPad("J1", "1")!.Location)], Lines(moved));
        Assert.Contains(moved.Connections, c => c.End == Mm(25 - 1.27, 10));

        var part = moved.Components.Cast<PcbComponent>().Single(c => c.Designator == "J1");
        part.RotateBy(90);
        moved.FlipComponent(moved.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1"));
        var turned = RoundTrip(moved);
        Assert.Equal([("GND", turned.FindPad("C1", "2")!.Location, turned.FindPad("J1", "2")!.Location),
                      ("VIN", turned.FindPad("C1", "1")!.Location, turned.FindPad("J1", "1")!.Location)], Lines(turned));
        Assert.All(turned.Connections.Where(c => c.Net == "VIN"), c => Assert.Equal(32, c.StartLayer));
    }

    [Fact]
    public void Lines_of_nets_left_alone_stay_as_read_and_a_stale_ratsnest_is_rebuilt_on_request()
    {
        var board = RoundTrip(PcbRouteTests.Board());
        // Lines a tool left behind when it moved the parts: Altium shows them as they are.
        var vin = board.Connections.Single(c => c.Net == "VIN");
        board.RebuildConnections();
        var stale = new PcbConnection("VIN", board.NetIndexOf("VIN"), Mm(100, 100), 1, Mm(120, 100), 74);
        var index = board.Connections.ToList().FindIndex(c => c.Net == "VIN");
        board.AddConnectionAsRead(stale);
        board.RecordConnectionBaseline();

        var saved = RoundTrip(board);
        Assert.Contains(saved.Connections, c => c.Net == "VIN" && c.Start == Mm(100, 100));

        saved.RebuildConnections();
        Assert.Equal([("GND", saved.FindPad("C1", "2")!.Location, saved.FindPad("J1", "2")!.Location),
                      ("VIN", vin.Start, vin.End)], Lines(saved));
        Assert.True(index >= 0);
    }
}
