using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>Routing tracks and vias pad to pad: <see cref="PcbDocument.Route(PcbPad, int?)"/>.</summary>
public sealed class PcbRouteTests
{
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    // A board with C1 (SMD, pads 1 and 2 on VIN and GND) at (5, 5) and J1 (through-hole, pads 1 and 2 on VIN and GND)
    // at (20, 5), both 1.6 mm pad to pad.
    // A two-pad SMD footprint, pads 1.6 mm apart.
    internal static PcbComponent Chip()
    {
        var smd = new PcbComponent { Pattern = "0603" };
        smd.AddPad(PcbPad.Create("1").At(Coord.FromMm(-0.8), Coord.Zero).Size(Coord.FromMm(0.9), Coord.FromMm(1)).Shape(PadShape.Rectangular).Smd().Build());
        smd.AddPad(PcbPad.Create("2").At(Coord.FromMm(0.8), Coord.Zero).Size(Coord.FromMm(0.9), Coord.FromMm(1)).Shape(PadShape.Rectangular).Smd().Build());
        return smd;
    }

    internal static PcbDocument Board()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var smd = Chip();
        var header = new PcbComponent { Pattern = "HDR" };
        header.AddPad(PcbPad.Create("1").At(Coord.FromMm(-1.27), Coord.Zero).Size(Coord.FromMm(1.7)).ThroughHole(Coord.FromMm(1)).Build());
        header.AddPad(PcbPad.Create("2").At(Coord.FromMm(1.27), Coord.Zero).Size(Coord.FromMm(1.7)).ThroughHole(Coord.FromMm(1)).Build());
        board.PlaceFootprint(smd, "C1", Mm(5, 5));
        board.PlaceFootprint(header, "J1", Mm(20, 5));
        foreach (var (part, pad, net) in new[] { ("C1", "1", "VIN"), ("C1", "2", "GND"), ("J1", "1", "VIN"), ("J1", "2", "GND") })
            board.FindPad(part, pad)!.NetIndex = board.GetOrAddNet(net);
        return board;
    }

    [Fact]
    public void A_route_starts_at_a_pad_on_its_net_and_takes_the_width_rules_width()
    {
        var board = Board();

        var route = board.Route(board.FindPad("C1", "1")!).To(Mm(4.2, 8)).To(board.FindPad("J1", "1")!, PcbBend.HorizontalFirst);

        Assert.Equal(("VIN", 1), (route.Net, route.Layer));
        Assert.All(route.Tracks, t => Assert.Equal((Coord.FromMils(10), 1, "VIN"), (t.Width, t.Layer, board.Nets[t.NetIndex].Name)));
        Assert.Equal(new[] { Mm(4.2, 5), Mm(4.2, 8), Mm(18.73, 8) }, route.Tracks.Select(t => t.Start));
        Assert.Equal(board.FindPad("J1", "1")!.Location, route.Tracks[^1].End);
        Assert.Equal(3, board.Tracks.Count(t => ((PcbTrack)t).IsFreePrimitive));
    }

    [Fact]
    public void A_width_rule_for_the_net_sets_the_tracks_width()
    {
        var board = Board();
        board.AddRuleFirst(new PcbWidthRule { Scope1Expression = "InNet('VIN')", MinLimit = Coord.FromMm(0.2), PreferredWidth = Coord.FromMm(0.6), MaxLimit = Coord.FromMm(2) });

        var route = board.Route(board.FindPad("C1", "1")!).To(Mm(4.2, 8));
        var gnd = board.Route(board.FindPad("C1", "2")!).To(Mm(5.8, 8));

        Assert.Equal(0.6, route.Tracks[0].Width.ToMm(), 4);
        Assert.Equal(10, gnd.Tracks[0].Width.ToMils(), 6);
    }

    [Theory]
    [InlineData(PcbBend.DiagonalFirst, 3.0, 3.0)]   // 45 degrees for the shorter distance, then straight
    [InlineData(PcbBend.DiagonalLast, 7.0, 0.0)]    // straight first, the corner at the end
    [InlineData(PcbBend.VerticalFirst, 0.0, 3.0)]
    public void A_bend_turns_where_it_says(PcbBend bend, double cornerX, double cornerY)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        var route = board.Route(Mm(0, 0), "X").To(Mm(10, 3), bend);

        Assert.Equal(2, route.Tracks.Count);
        Assert.Equal(Mm(cornerX, cornerY), route.Tracks[0].End);
        Assert.Equal(Mm(10, 3), route.Tracks[1].End);
    }

    [Fact]
    public void A_via_takes_the_via_rules_size_and_the_route_goes_on_on_the_other_layer()
    {
        var board = Board();

        var route = board.Route(board.FindPad("C1", "2")!).To(Mm(5.8, 3)).Via(32).To(board.FindPad("J1", "2")!);

        var via = Assert.Single(route.Vias);
        Assert.Equal((50.0, 28.0, 1, 32, "GND"), (via.Diameter.ToMils(), via.HoleSize.ToMils(), via.StartLayer, via.EndLayer, board.Nets[via.NetIndex].Name));
        Assert.Equal(Mm(5.8, 3), via.Location);
        Assert.Equal(32, route.Tracks[^1].Layer);
    }

    [Fact]
    public void A_route_will_not_join_another_net_or_a_pad_its_layer_does_not_reach()
    {
        var board = Board();

        var wrongNet = Assert.Throws<InvalidOperationException>(() => board.Route(board.FindPad("C1", "1")!).To(board.FindPad("J1", "2")!));
        var wrongLayer = Assert.Throws<InvalidOperationException>(() => board.Route(board.FindPad("J1", "2")!, layer: 32).To(board.FindPad("C1", "2")!));

        Assert.Contains("J1.2 is on GND, not VIN", wrongNet.Message);
        Assert.Contains("C1.2 is on the Top Layer", wrongLayer.Message);
        Assert.Null(board.FindPad("C1", "9"));
    }
}
