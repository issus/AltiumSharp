using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="PcbDocument.CheckCopper"/>: unrouted connections, shorts, clearances and the other rules.</summary>
public sealed class PcbCopperCheckTests
{
    private static string Root => Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    // C1 at (5, 5) and J1 at (20, 5) on VIN and GND (see PcbRouteTests), on a 30 x 15 mm board.
    private static PcbDocument Board()
    {
        var board = PcbRouteTests.Board();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));
        return board;
    }

    [Fact]
    public void Pads_of_a_net_not_yet_joined_are_unrouted_until_routed()
    {
        var board = Board();
        Assert.Equal(new[] { "Unrouted GND: C1.2 to J1.2 (15.470 mm apart)", "Unrouted VIN: C1.1 to J1.1 (14.530 mm apart)" },
            board.CheckCopper().Findings.Select(f => f.Message).Order());

        board.Route(board.FindPad("C1", "1")!).To(Mm(4.2, 8)).To(board.FindPad("J1", "1")!, PcbBend.HorizontalFirst);
        board.Route(board.FindPad("C1", "2")!).To(Mm(5.8, 3)).Via(32).To(Mm(21.27, 3)).To(board.FindPad("J1", "2")!);

        var result = board.CheckCopper();
        Assert.True(result.IsClean, result.ToString());
        Assert.Empty(result.Findings);
    }

    // C1.2 (GND) spans x 5.35 to 6.25 mm; a 10 mil track has its edge 0.127 mm from its centre line.
    [Fact]
    public void A_track_across_a_pad_of_another_net_is_a_short()
    {
        var board = Board();
        board.Route(Mm(5.8, 8), "VIN").To(Mm(5.8, 2));                     // straight over C1.2

        var shorted = Assert.Single(board.CheckCopper().Of(PcbCheckKind.Short));

        Assert.Equal(("VIN", "GND", 1), (shorted.Net, shorted.OtherNet, shorted.Layer));
        Assert.StartsWith("Short between VIN and GND on the Top Layer: track touches pad C1.2", shorted.Message);
    }

    [Fact]
    public void A_track_nearer_a_pad_of_another_net_than_the_clearance_rule_allows_is_reported()
    {
        var board = Board();
        board.Route(Mm(6.6, 8), "VIN").To(Mm(6.6, 2));                     // its edge at 6.473: 0.223 mm from the pad
        board.Route(Mm(7.0, 8), "VIN").To(Mm(7.0, 2));                     // 0.623 mm from it

        var close = Assert.Single(board.CheckCopper().Of(PcbCheckKind.Clearance));

        Assert.Equal(("Clearance", 10.0, 0.223), (close.Rule!.Name, close.Required!.Value.ToMils(), Math.Round(close.Actual!.Value.ToMm(), 3)));
        Assert.Equal(("VIN", "GND"), (close.Net, close.OtherNet));
        Assert.False(board.CheckCopper().IsClean);
    }

    [Fact]
    public void A_clearance_rule_s_gap_for_two_kinds_of_object_overrides_its_own()
    {
        var board = Board();
        board.Route(Mm(6.7, 8), "VIN").To(Mm(6.7, 2));                     // 0.323 mm from C1.2: clear of 10 mil
        board.Route(Mm(18, 8), "GND").To(Mm(22, 8));                      // the tracks are 3 mm from each other
        var rule = (PcbClearanceRule)board.Rules.Single(r => r.RuleKind == "Clearance");
        Assert.Empty(board.CheckCopper().Of(PcbCheckKind.Clearance));

        rule.ObjectClearances = "ClearanceObj_Track-ClearanceObj_SMDPad:157480";   // 0.4 mm between tracks and SMD pads

        var close = Assert.Single(board.CheckCopper().Of(PcbCheckKind.Clearance));
        Assert.Equal(0.4, Math.Round(close.Required!.Value.ToMm(), 3));
        Assert.Equal(Coord.FromRaw(157480), rule.GapBetween(new PcbTrack(), board.FindPad("C1", "2")!));
        Assert.Equal(rule.Gap, rule.GapBetween(new PcbTrack(), new PcbTrack()));
    }

    [Fact]
    public void Tracks_and_vias_are_held_to_their_width_and_via_rules()
    {
        var board = Board();
        board.AddTrack(new PcbTrack { Start = Mm(10, 10), End = Mm(15, 10), Width = Coord.FromMm(0.5), Layer = 1, NetIndex = board.GetOrAddNet("VIN") });
        board.AddVia(new PcbVia { Location = Mm(12, 12), Diameter = Coord.FromMm(0.6), HoleSize = Coord.FromMm(0.3), NetIndex = board.GetOrAddNet("VIN") });

        var result = board.CheckCopper();

        var width = Assert.Single(result.Of(PcbCheckKind.Width));
        Assert.Equal((0.5, 10.0), (Math.Round(width.Actual!.Value.ToMm(), 3), width.Required!.Value.ToMils()));
        Assert.StartsWith("Width 0.500 mm is over 0.254 mm (Width): VIN track", width.Message);
        var via = Assert.Single(result.Of(PcbCheckKind.Via));
        Assert.StartsWith("Via diameter 0.600 mm under 1.270 mm (RoutingVias)", via.Message);

        board.AddRuleFirst(new PcbWidthRule { Scope1Expression = "InNet('VIN')", MinLimit = Coord.FromMm(0.2), PreferredWidth = Coord.FromMm(0.5), MaxLimit = Coord.FromMm(1) });
        Assert.Empty(board.CheckCopper().Of(PcbCheckKind.Width));
    }

    [Fact]
    public void Copper_must_be_on_the_board_and_clear_of_its_edge_by_any_rule()
    {
        var board = Board();
        board.AddTrack(new PcbTrack { Start = Mm(25, 14.9), End = Mm(28, 14.9), Width = Coord.FromMm(0.25), Layer = 1, NetIndex = board.GetOrAddNet("VIN") });
        board.AddTrack(new PcbTrack { Start = Mm(25, 18), End = Mm(28, 18), Width = Coord.FromMm(0.25), Layer = 1, NetIndex = board.GetOrAddNet("VIN") });
        board.AddTrack(new PcbTrack { Start = Mm(25, 13), End = Mm(28, 13), Width = Coord.FromMm(0.25), Layer = 1, NetIndex = board.GetOrAddNet("VIN") });

        var edge = board.CheckCopper().Of(PcbCheckKind.BoardEdge).Select(f => f.Message).ToList();
        Assert.Equal(2, edge.Count);
        Assert.Contains(edge, m => m.Contains("crosses the board edge"));
        Assert.Contains(edge, m => m.Contains("is off the board"));

        board.AddRuleFirst(new PcbClearanceRule { RuleKind = "BoardOutlineClearance", Scope1Expression = "All", Scope2Expression = "All", Gap = Coord.FromMm(2.5) });
        Assert.Contains(board.CheckCopper().Of(PcbCheckKind.BoardEdge), f => f.Message.Contains("from the board edge, under 2.500 mm"));
    }

    [Fact]
    public void A_pour_joins_the_pads_its_copper_reaches_and_an_unpoured_one_is_a_warning()
    {
        var board = Board();
        board.Route(board.FindPad("C1", "1")!).To(Mm(4.2, 8)).To(board.FindPad("J1", "1")!, PcbBend.HorizontalFirst);
        var pour = new PcbPolygon { Layer = 1, Name = "GND_Top", Net = "GND" };
        foreach (var (x, y) in new[] { (5.0, 1.0), (22.0, 1.0), (22.0, 4.0), (5.0, 4.0), (5.0, 1.0) })
            pour.AddVertex(Mm(x, y));
        board.AddPolygon(pour);
        Assert.Contains(board.CheckCopper().Findings, f => f.Kind == PcbCheckKind.UnpouredPolygon && f.IsWarning);

        // Its copper, as Altium pours it: reaching both GND pads, kept clear of J1.1 (VIN) and the VIN track.
        var copper = PcbRegion.Create().OnLayer(1);
        foreach (var (x, y) in new[] { (5.5, 1.0), (22.0, 1.0), (22.0, 4.6), (20.2, 4.6), (20.2, 3.5), (6.5, 3.5), (6.5, 4.6), (5.5, 4.6) })
            copper.AddPoint(Coord.FromMm(x), Coord.FromMm(y));
        var region = copper.Build();
        region.PolygonIndex = 0;
        board.AddRegion(region);

        var result = board.CheckCopper();
        Assert.Empty(result.Of(PcbCheckKind.Unrouted));
        Assert.Empty(result.Of(PcbCheckKind.UnpouredPolygon));
        Assert.Empty(result.Of(PcbCheckKind.Short));
    }

    [Fact]
    public void Copper_of_a_net_reaching_none_of_its_pads_is_isolated()
    {
        var board = Board();
        board.AddTrack(new PcbTrack { Start = Mm(10, 10), End = Mm(12, 10), Width = Coord.FromMils(10), Layer = 1, NetIndex = board.GetOrAddNet("GND") });

        var isolated = Assert.Single(board.CheckCopper().Of(PcbCheckKind.Isolated));
        Assert.True(isolated.IsWarning);
        Assert.Equal("Track of GND reaches none of the net's pads", isolated.Message);
    }

    // A 2 mm hole at (12, 10) in a pad with no copper larger than it: no copper at all.
    private static PcbPad AddBareHole(PcbDocument board)
    {
        var hole = PcbPad.Create("M").At(Coord.FromMm(12), Coord.FromMm(10)).Size(Coord.FromMm(2)).ThroughHole(Coord.FromMm(2)).Build();
        board.AddPad(hole);
        return hole;
    }

    [Fact]
    public void A_track_through_a_hole_with_no_copper_is_a_short_and_one_beside_it_too_close()
    {
        var board = Board();
        var hole = AddBareHole(board);
        board.Route(Mm(9, 10), "VIN").To(Mm(15, 10));                      // straight through it
        board.Route(Mm(9, 11.2), "GND").To(Mm(15, 11.2));                  // its edge 0.073 mm from it

        var result = board.CheckCopper();

        var cut = Assert.Single(result.Of(PcbCheckKind.Short));
        Assert.Equal((hole, "VIN", 1), (cut.First, cut.OtherNet, cut.Layer));
        var close = Assert.Single(result.Of(PcbCheckKind.Clearance), f => f.OtherNet == "GND");
        Assert.Equal(0.073, close.Actual!.Value.ToMm(), 3);
        Assert.Contains("the hole of pad", close.Message);
    }

    [Fact]
    public void Copper_keeps_the_clearance_rule_s_gap_for_holes_from_every_drilled_hole()
    {
        var board = Board();
        var hole = AddBareHole(board);
        board.AddVia(new PcbVia { Location = Mm(20, 10), Diameter = Coord.FromMm(0.6), HoleSize = Coord.FromMm(0.3), Net = "GND", NetIndex = board.GetOrAddNet("GND") });
        board.Route(Mm(9, 11.427), "VIN").To(Mm(15, 11.427));              // its edge 0.3 mm from the bare hole
        board.Route(Mm(18, 10.727), "VIN").To(Mm(22, 10.727));            // 0.3 mm from the via's copper, 0.45 mm from its hole
        var rule = (PcbClearanceRule)board.Rules.Single(r => r.RuleKind == "Clearance");
        Assert.Empty(board.CheckCopper().Of(PcbCheckKind.Clearance));

        rule.HoleToCopper = Coord.FromMm(0.4);
        var close = Assert.Single(board.CheckCopper().Of(PcbCheckKind.Clearance));
        Assert.Equal((hole, 0.3), (close.First, Math.Round(close.Actual!.Value.ToMm(), 3)));

        rule.HoleToCopper = Coord.FromMm(0.5);
        var found = board.CheckCopper().Of(PcbCheckKind.Clearance).ToList();
        Assert.Equal(2, found.Count);
        var via = Assert.Single(found, f => f.First is PcbVia);
        Assert.Equal((0.45, 0.5), (Math.Round(via.Actual!.Value.ToMm(), 3), Math.Round(via.Required!.Value.ToMm(), 3)));
        Assert.Contains("the hole of GND via", via.Message);

        // A pour makes room for both.
        foreach (var track in board.Tracks.ToList()) board.RemoveTrack(track);
        var pour = new PcbPolygon { Layer = 1, Name = "VIN_Top", Net = "VIN" };
        foreach (var (x, y) in new[] { (1.0, 1.0), (29.0, 1.0), (29.0, 14.0), (1.0, 14.0), (1.0, 1.0) }) pour.AddVertex(Mm(x, y));
        board.AddPolygon(pour);
        board.Pour(pour);
        Assert.NotEmpty(board.Regions);
        Assert.Empty(board.CheckCopper().Findings.Where(f => f.Kind is PcbCheckKind.Short or PcbCheckKind.Clearance));

        rule.HoleToCopper = null;
        Assert.Equal("", rule.ObjectClearances);
    }

    [Fact]
    public void A_pour_keeps_clear_of_a_hole_with_no_copper()
    {
        var board = Board();
        AddBareHole(board);
        var pour = new PcbPolygon { Layer = 1, Name = "GND_Top", Net = "GND" };
        foreach (var (x, y) in new[] { (1.0, 1.0), (29.0, 1.0), (29.0, 14.0), (1.0, 14.0), (1.0, 1.0) })
            pour.AddVertex(Mm(x, y));
        board.AddPolygon(pour);

        board.Pour(pour);

        Assert.NotEmpty(board.Regions);
        Assert.Empty(board.CheckCopper().Findings.Where(f => f.Kind is PcbCheckKind.Short or PcbCheckKind.Clearance));
    }

    [Fact]
    public void A_width_rule_s_limits_for_a_layer_override_its_own()
    {
        var board = Board();
        var rule = new PcbWidthRule { Name = "Impedance", Scope1Expression = "InNet('VIN')", MinLimit = Coord.FromMm(0.1), PreferredWidth = Coord.FromMm(0.2), MaxLimit = Coord.FromMm(1) };
        rule.LayerWidths.Add(new("TOPLAYER_MINWIDTH", Coord.FromMm(0.3)));
        board.AddRuleFirst(rule);
        foreach (var layer in new[] { 1, 32 })
            board.AddTrack(new PcbTrack { Start = Mm(4.2, 5), End = Mm(4.2, 8), Width = Coord.FromMm(0.2), Layer = layer, NetIndex = board.GetOrAddNet("VIN") });

        var narrow = Assert.Single(board.CheckCopper().Of(PcbCheckKind.Width));

        Assert.Equal((1, 0.3), (narrow.Layer, Math.Round(narrow.Required!.Value.ToMm(), 3)));
    }

    [Fact]
    public void A_track_that_ends_nowhere_is_an_antenna()
    {
        var board = Board();
        if (!board.Rules.Any(r => r.RuleKind == "NetAntennae")) board.AddRuleFirst(new PcbNetAntennaeRule { Name = "NetAntennae", Scope1Expression = "All" });
        board.Route(board.FindPad("C1", "1")!).To(Mm(4.2, 8)).To(board.FindPad("J1", "1")!, PcbBend.HorizontalFirst);
        Assert.Empty(board.CheckCopper().Of(PcbCheckKind.Antenna));

        board.AddTrack(new PcbTrack { Start = Mm(4.2, 8), End = Mm(4.2, 11), Width = Coord.FromMils(10), Layer = 1, NetIndex = board.GetOrAddNet("VIN") });

        Assert.Equal(Mm(4.2, 11), Assert.Single(board.CheckCopper().Of(PcbCheckKind.Antenna)).Location);
    }

    [Fact]
    public void Rules_that_are_not_checked_are_named()
    {
        var board = Board();
        board.AddRuleFirst(new PcbComponentClearanceRule { Name = "Apart", Scope1Expression = "All", Scope2Expression = "All" });

        Assert.Contains(board.CheckCopper().Notes, n => n.StartsWith("ComponentClearance rules are not checked: ") && n.Contains("Apart"));
    }

    [Theory]
    [InlineData("MAX5719 Breakout.PcbDoc")]
    [InlineData("VCOCXO Breakout.PcbDoc")]
    [InlineData("USB Power Adapter.PcbDoc")]   // its SMD pads are held to 0.15 mm by the rule's matrix, not 0.3 mm
    public async Task A_finished_board_has_nothing_unrouted_shorted_or_too_close(string file)
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(Root, "TestData", file));

        var result = board.CheckCopper();

        Assert.Empty(result.Of(PcbCheckKind.Unrouted));
        Assert.Empty(result.Of(PcbCheckKind.Short));
        Assert.Empty(result.Of(PcbCheckKind.Clearance));
        Assert.Empty(result.Of(PcbCheckKind.Width));
        Assert.All(result.Of(PcbCheckKind.BoardEdge), f => Assert.Contains("crosses the board edge", f.Message));   // edge-launch connectors
    }

    [Fact]
    public async Task A_blind_via_reaches_only_the_layers_it_spans_in_the_stack()
    {
        var path = Path.Combine(Root, "PrivateTestData", "ESC01", "ESC01.PcbDoc");
        if (!File.Exists(path)) return;   // private board
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);

        var result = board.CheckCopper();

        Assert.Empty(result.Of(PcbCheckKind.Short));
        Assert.Empty(result.Of(PcbCheckKind.Unrouted));
        Assert.Empty(result.Of(PcbCheckKind.Clearance));
    }
}
