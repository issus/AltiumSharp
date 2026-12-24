using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="PcbRuleSet"/>, <see cref="PcbDocument.ApplyRules"/> and the rules they make.</summary>
public sealed class PcbRuleSetTests
{
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    private static PcbDocument SaveAndRead(PcbDocument board)
    {
        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        return new PcbDocReader().Read(stream);
    }

    private static List<PcbRule> Of(PcbDocument board, string kind) =>
        board.Rules.Where(r => r.RuleKind == kind).OrderBy(r => r.Priority).ToList();

    [Fact]
    public void A_rule_for_All_replaces_the_board_s_own_keeping_its_name_id_and_priority()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var before = (PcbClearanceRule)Assert.Single(Of(board, "Clearance"));

        board.ApplyRules(new PcbRuleSet().Clearance(Coord.FromMm(0.127)));

        var after = (PcbClearanceRule)Assert.Single(Of(board, "Clearance"));
        Assert.Equal((before.Name, before.UniqueId, 1, "DifferentNets"), (after.Name, after.UniqueId, after.Priority, after.NetScope));
        Assert.Equal(0.127, after.Gap.ToMm(), 4);
        Assert.Equal(board.Rules.Count, SaveAndRead(board).Rules.Count);
    }

    [Fact]
    public void Scoped_rules_go_above_the_board_s_in_the_order_given_and_rules_for_All_below()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddRuleFirst(new PcbWidthRule { Name = "Mine", Scope1Expression = "InNet('VIN')", MinLimit = Coord.FromMils(20), PreferredWidth = Coord.FromMils(20), MaxLimit = Coord.FromMils(20) });

        board.ApplyRules(new PcbRuleSet()
            .Width(Coord.FromMm(0.5), scope: "InNetClass('Power')", name: "Power")
            .Width(Coord.FromMm(0.3), scope: "InNetClass('Signal')")
            .Width(Coord.FromMm(0.15), Coord.FromMm(0.2), Coord.FromMm(3)));

        Assert.Equal(new[] { ("Power", 1), ("Width_1", 2), ("Mine", 3), ("Width", 4) }, Of(board, "Width").Select(r => (r.Name, r.Priority)));
        var all = (PcbWidthRule)Of(board, "Width")[^1];
        Assert.Equal((0.15, 0.2, 3.0), (Math.Round(all.MinLimit.ToMm(), 3), Math.Round(all.PreferredWidth.ToMm(), 3), Math.Round(all.MaxLimit.ToMm(), 3)));

        board.ApplyRules(new PcbRuleSet().Width(Coord.FromMm(0.6), scope: "InNetClass ( 'Power' )"));   // the same scope, spaced otherwise
        Assert.Equal(4, Of(board, "Width").Count);
        Assert.Equal(0.6, ((PcbWidthRule)Of(board, "Width")[0]).MinLimit.ToMm(), 3);
        Assert.Equal("Power", Of(board, "Width")[0].Name);
    }

    [Fact]
    public void A_set_is_reused_board_after_board_and_each_gets_its_own_rules()
    {
        var house = new PcbRuleSet().Clearance(Coord.FromMm(0.2)).AnnularRing(Coord.FromMm(0.125)).DirectConnectVias();
        var one = AltiumLibrary.CreateBlankPcbDoc();
        var two = AltiumLibrary.CreateBlankPcbDoc(4);

        one.ApplyRules(house);
        two.ApplyRules(house);

        var ring1 = (PcbMinimumAnnularRingRule)Assert.Single(Of(one, "MinimumAnnularRing"));
        var ring2 = (PcbMinimumAnnularRingRule)Assert.Single(Of(two, "MinimumAnnularRing"));
        Assert.NotSame(ring1, ring2);
        Assert.NotEqual(ring1.UniqueId, ring2.UniqueId);
        Assert.Equal(0.125, ring2.MinimumRing.ToMm(), 4);
        Assert.DoesNotContain(house.Rules, r => one.Rules.Contains(r));
        Assert.Equal(new[] { "IsVia", "All" }, Of(one, "PolygonConnect").Select(r => r.Scope1Expression));
        Assert.Equal(new[] { "Direct", "Relief" }, Of(one, "PlaneConnect").Cast<PcbPlaneConnectRule>().Select(r => r.PlaneConnectStyle));
    }

    [Fact]
    public void Rules_made_by_a_set_are_saved_with_their_kind_s_leader_and_read_back()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.ApplyRules(PcbRuleSet.ForFab(new PcbFabCapabilities
        {
            MinTrackWidth = Coord.FromMm(0.127), MinClearance = Coord.FromMm(0.127), MinViaHole = Coord.FromMm(0.3),
            MinAnnularRing = Coord.FromMm(0.13), MinHoleToHole = Coord.FromMm(0.5), MinBoardEdgeClearance = Coord.FromMm(0.3),
            SolderMaskExpansion = Coord.FromMm(0.05), MinSolderMaskSliver = Coord.FromMm(0.1), MinSilkToSolderMask = Coord.FromMm(0.15),
            MinSilkToSilk = Coord.FromMm(0.15), MaxHole = Coord.FromMm(6.3), MinHoleToCopper = Coord.FromMm(0.2),
        }).TentVias());

        var read = SaveAndRead(board);

        Assert.Equal(board.Rules.Count, read.Rules.Count);
        var ring = Assert.IsType<PcbMinimumAnnularRingRule>(Assert.Single(Of(read, "MinimumAnnularRing")));
        Assert.Equal(0.13, ring.MinimumRing.ToMm(), 3);
        var vias = (PcbRoutingViasRule)Assert.Single(Of(read, "RoutingVias"));
        Assert.Equal((0.56, 0.3), (Math.Round(vias.MinWidth.ToMm(), 3), Math.Round(vias.MinHoleWidth.ToMm(), 3)));
        var clearance = (PcbClearanceRule)Assert.Single(Of(read, "Clearance"));
        Assert.Equal((0.127, 0.2), (Math.Round(clearance.Gap.ToMm(), 3), Math.Round(clearance.HoleToCopper!.Value.ToMm(), 3)));
        var edge = (PcbClearanceRule)Assert.Single(Of(read, "BoardOutlineClearance"));
        Assert.Equal(0.3, edge.Gap.ToMm(), 3);
        var holes = (PcbHoleSizeRule)Assert.Single(Of(read, "HoleSize"));
        Assert.Equal((0.3, 6.3), (Math.Round(holes.MinLimit.ToMm(), 3), Math.Round(holes.MaxLimit.ToMm(), 3)));
        var width = (PcbWidthRule)Assert.Single(Of(read, "Width"));
        Assert.Equal((0.127, 10.0, 3.0), (Math.Round(width.MinLimit.ToMm(), 3), Math.Round(width.PreferredWidth.ToMils(), 3), Math.Round(width.MaxLimit.ToMm(), 3)));
        var tent = (PcbSolderMaskExpansionRule)Of(read, "SolderMaskExpansion")[0];
        Assert.Equal(("SolderMaskExpansion_Via", "IsVia", true), (tent.Name, tent.Scope1Expression, tent.IsTentingTop));
    }

    [Fact]
    public void A_pour_joins_vias_directly_when_vias_connect_directly_and_pads_by_relief()
    {
        var board = PcbRouteTests.Board();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));
        board.ApplyRules(new PcbRuleSet().PolygonConnect(PcbConnectStyle.Relief).DirectConnectVias());
        board.Route(board.FindPad("C1", "2")!).To(Mm(5.8, 2)).Via(32);
        var gnd = new PcbPolygon { Layer = 32, Net = "GND", Name = "GND" };
        foreach (var (x, y) in new[] { (1.0, 1.0), (29.0, 1.0), (29.0, 14.0), (1.0, 14.0) }) gnd.AddVertex(Mm(x, y));
        board.AddPolygon(gnd);

        board.Pour(gnd);

        var via = board.Vias.Cast<PcbVia>().Single();
        var r = via.Diameter.ToMm() / 2 + 0.1;                              // 0.1 mm out from the via: where an air gap would be
        bool Covered(CoordPoint p) => board.Regions.Cast<PcbRegion>().Any(g => g.PolygonIndex == 0 && PcbGeometry.IsInside(g.Outline, p) && !g.Holes.Any(h => PcbGeometry.IsInside(h, p)));
        var at = new CoordPoint(via.Location.X + Coord.FromMm(r * 0.7071), via.Location.Y + Coord.FromMm(r * 0.7071));
        Assert.True(Covered(at));                                           // solid round the via
        var pad = board.FindPad("J1", "2")!;                                // a through-hole pad: thermal relief
        var gap = new CoordPoint(pad.Location.X + Coord.FromMm(0.85 + 0.12), pad.Location.Y + Coord.FromMm(0.5));
        Assert.False(Covered(gap));
    }

    [Fact]
    public void A_PolygonConnect_rule_in_Altium_s_per_object_form_keeps_each_object_s_style()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var rule = new PcbPolygonConnectRule
        {
            Scope1Expression = "InNet('GND')",
            ThroughHolePads = new PcbPolygonConnection { ConnectStyle = "Direct" },
            SmdPads = new PcbPolygonConnection { ConnectStyle = "Relief", ReliefEntries = 2 },
            Vias = new PcbPolygonConnection { ConnectStyle = "Direct" },
        };
        board.AddRuleFirst(rule);

        var read = (PcbPolygonConnectRule)Of(SaveAndRead(board), "PolygonConnect")[0];

        Assert.True(read.IsPerObject);
        Assert.Equal(("Direct", "Relief", 2, "Direct"), (read.ThroughHolePads!.ConnectStyle, read.SmdPads!.ConnectStyle, read.SmdPads.ReliefEntries, read.Vias!.ConnectStyle));
        Assert.False(read.Parameters.ContainsKey("CONNECTSTYLE"));
        Assert.Equal("Relief", read.Parameters["SMDPAD.CONNECTSTYLE"]);
        Assert.Equal("Relief", read.ConnectionFor(new PcbPad { HoleSize = Coord.Zero }).ConnectStyle);
        Assert.Equal("Direct", read.ConnectionFor(new PcbVia()).ConnectStyle);
    }

    [Fact]
    public void Keys_a_rule_kind_does_not_model_are_saved_where_they_were()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var rule = (PcbClearanceRule)Of(board, "Clearance")[0];
        rule.SourceParametersOrdered = rule.ParametersToWrite()
            .Append(new KeyValuePair<string, string>("SOLDERMASKEXPANSIONMODE", "None")).ToList();
        rule.Gap = Coord.FromMils(8);

        var read = (PcbClearanceRule)Of(SaveAndRead(board), "Clearance")[0];

        Assert.Equal("None", read.Parameters["SOLDERMASKEXPANSIONMODE"]);
        Assert.Equal(8, read.Gap.ToMils(), 3);
        Assert.Equal("SOLDERMASKEXPANSIONMODE", read.ParametersToWrite()[^1].Key);
        var copy = (PcbClearanceRule)read.Copy();
        Assert.Equal("None", copy.ParametersToWrite().Single(kv => kv.Key == "SOLDERMASKEXPANSIONMODE").Value);
    }

    [Fact]
    public void A_board_s_rules_make_a_set_for_other_boards()
    {
        var template = AltiumLibrary.CreateBlankPcbDoc();
        template.ApplyRules(new PcbRuleSet().Clearance(Coord.FromMils(6)).Width(Coord.FromMils(12), scope: "InNetClass('Power')", name: "Power"));

        var set = PcbRuleSet.From(template, r => r.RuleKind is "Clearance" or "Width");
        var board = AltiumLibrary.CreateBlankPcbDoc(4);
        board.ApplyRules(set);

        Assert.Equal(new[] { "Power", "Width" }, Of(board, "Width").Select(r => r.Name));
        Assert.Equal(6, ((PcbClearanceRule)Assert.Single(Of(board, "Clearance"))).Gap.ToMils(), 3);
    }

    [Fact]
    public void Holes_are_held_to_their_size_annular_ring_and_hole_to_hole_rules()
    {
        var board = PcbRouteTests.Board();                                   // J1: 1 mm holes in 1.7 mm pads, 2.54 mm apart
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));
        board.ApplyRules(new PcbRuleSet().HoleSize(Coord.FromMm(0.3), Coord.FromMm(0.9)).AnnularRing(Coord.FromMm(0.4)).HoleToHoleClearance(Coord.FromMm(1.5)));
        board.AddVia(new PcbVia { Location = Mm(10, 10), Diameter = Coord.FromMm(0.6), HoleSize = Coord.FromMm(0.3) });
        board.AddVia(new PcbVia { Location = Mm(10.8, 10), Diameter = Coord.FromMm(0.6), HoleSize = Coord.FromMm(0.3) });

        var check = board.CheckCopper();

        Assert.Equal(2, check.Of(PcbCheckKind.HoleSize).Count());          // J1's 1 mm holes are over 0.9 mm
        Assert.All(check.Of(PcbCheckKind.HoleSize), f => Assert.StartsWith("Hole 1.000 mm is over 0.900 mm (HoleSize): ", f.Message));
        Assert.Equal(4, check.Of(PcbCheckKind.AnnularRing).Count());       // J1's 0.35 mm rings and the vias' 0.15 mm
        var close = Assert.Single(check.Of(PcbCheckKind.HoleToHole));      // the vias: 0.5 mm; J1's holes: 1.54 mm
        Assert.Equal(0.5, close.Actual!.Value.ToMm(), 3);
        Assert.IsType<PcbHoleToHoleClearanceRule>(close.Rule);
    }

    [Fact]
    public void Limits_that_cannot_be_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new PcbRuleSet().Width(Coord.FromMm(0.3), Coord.FromMm(0.2)));
        Assert.Throws<ArgumentException>(() => new PcbRuleSet().Vias(Coord.FromMm(0.3), Coord.FromMm(0.3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PcbRuleSet().PolygonConnect(PcbConnectStyle.Relief, entries: 3));
        Assert.Throws<ArgumentException>(() => new PcbRuleSet().Add(new PcbRule()));
    }
}
