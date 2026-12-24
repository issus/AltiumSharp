using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>The recipes of guides/agents/routing.md.</summary>
public sealed class RoutingRecipes : AgentGuideTest
{
    [Fact]
    public void Design_rules()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        var width = board.FindRule<PcbWidthRule>(new PcbTrack { Net = "3V3", Layer = 1 });   // the rule a 3V3 track on top gets
        var via = board.FindRule<PcbRoutingViasRule>(new PcbVia { Net = "GND" });
        var gap = board.FindClearanceRule(new PcbTrack { Net = "3V3" }, new PcbPad { Net = "GND" });
        Console.WriteLine($"{width!.PreferredWidth.ToMm()} mm tracks, {via!.Width.ToMm()} mm vias, {gap!.Gap.ToMm()} mm apart");

        board.AddRuleFirst(new PcbWidthRule
        {
            Name = "Power",
            Scope1Expression = "InNet('VIN') OR InNet('3V3') OR InNet('GND')",
            MinLimit = Coord.FromMm(0.25),
            PreferredWidth = Coord.FromMm(0.5),
            MaxLimit = Coord.FromMm(1.5),
        });

        Assert.Equal((10.0, 50.0, 10.0), (width.PreferredWidth.ToMils(), via.Width.ToMils(), gap.Gap.ToMils()));
        Assert.Equal("Power", board.FindRule<PcbWidthRule>(new PcbTrack { Net = "3V3", Layer = 1 })!.Name);
        Assert.Equal("Width", board.FindRule<PcbWidthRule>(new PcbTrack { Net = "LED_A", Layer = 1 })!.Name);
    }

    [Fact]
    public void Fab_and_house_rules()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(4);

        var fab = new PcbFabCapabilities
        {
            MinTrackWidth = Coord.FromMm(0.127), PreferredTrackWidth = Coord.FromMm(0.2),
            MinClearance = Coord.FromMm(0.127),
            MinViaHole = Coord.FromMm(0.3), MinAnnularRing = Coord.FromMm(0.15),
            PreferredViaDiameter = Coord.FromMm(0.6), PreferredViaHole = Coord.FromMm(0.3),
            MinHoleToHole = Coord.FromMm(0.5), MinHoleToCopper = Coord.FromMm(0.2), MinBoardEdgeClearance = Coord.FromMm(0.3),
            SolderMaskExpansion = Coord.FromMm(0.05), MinSolderMaskSliver = Coord.FromMm(0.1),
        };
        var house = PcbRuleSet.ForFab(fab)
            .DirectConnectVias()                                       // no thermals on vias (pours and planes)
            .TentVias()
            .PolygonConnect(PcbConnectStyle.Relief, airGap: Coord.FromMm(0.25))
            .Width(Coord.FromMm(0.3), Coord.FromMm(0.5), Coord.FromMm(3), scope: "InNetClass('Power')", name: "Power")
            .Clearance(Coord.FromMm(0.5), scope: "InNetClass('HV')", name: "HV");
        board.ApplyRules(house);

        Assert.Equal(0.2, board.FindRule<PcbWidthRule>(new PcbTrack { Net = "LED", Layer = 1 })!.PreferredWidth.ToMm(), 3);
        Assert.Equal("Direct", board.FindRule<PcbPolygonConnectRule>(new PcbVia())!.ConnectStyle);
        Assert.Equal("Relief", board.FindRule<PcbPolygonConnectRule>(new PcbPad())!.ConnectStyle);
        Assert.Equal(0.6, board.FindRule<PcbRoutingViasRule>(new PcbVia())!.Width.ToMm(), 3);
        Assert.Equal(new[] { "HV", "Clearance" }, board.Rules.Where(r => r.RuleKind == "Clearance").OrderBy(r => r.Priority).Select(r => r.Name));
        Assert.Single(board.Rules, r => r.RuleKind == "MinimumAnnularRing");
    }

    [Fact]
    public void Route_from_pad_to_pad()
    {
        var board = PcbRouteTests.Board();                     // C1 at (5, 5) on VIN and GND; J1 at (20, 5)
        board.PlaceFootprint(PcbRouteTests.Chip(), "IC1", new CoordPoint(Coord.FromMm(14), Coord.FromMm(9)));
        board.FindPad("IC1", "1")!.NetIndex = board.GetOrAddNet("VIN");
        board.FindPad("IC1", "2")!.NetIndex = board.GetOrAddNet("GND");

        var c1 = board.FindPad("C1", "1")!;                        // part designator, pad designator
        var ic1 = board.FindPad("IC1", "1")!;
        var route = board.Route(c1)                                 // on c1's net, on its layer
            .To(new CoordPoint(Coord.FromMm(11.5), Coord.FromMm(10.7)))
            .To(ic1, PcbBend.VerticalFirst);                        // up or down, then across, ending on the pad

        var gnd = board.Route(board.FindPad("C1", "2")!)
            .To(new CoordPoint(Coord.FromMm(9), Coord.FromMm(8.3)))
            .Via(32);                                               // a via to the bottom layer, where the GND pour is
        Console.WriteLine($"{route.Tracks.Count} tracks at {route.Width.ToMm()} mm; via {gnd.Vias[0].Diameter.ToMm()} mm");

        Assert.Equal(3, route.Tracks.Count);
        Assert.Equal(ic1.Location, route.Tracks[^1].End);
        Assert.Equal(new CoordPoint(Coord.FromMm(11.5), ic1.Location.Y), route.Tracks[1].End);
        Assert.Equal(32, gnd.Layer);
    }

    [Fact]
    public void Check_the_copper()
    {
        var board = PcbRouteTests.Board();                     // C1 and J1, nothing routed yet

        var result = board.CheckCopper();
        foreach (var finding in result.Findings)
            Console.WriteLine($"{finding.Kind}: {finding.Message}");
        if (!result.IsClean) Console.WriteLine(result);                 // e.g. "2 Unrouted, 1 Clearance"

        Assert.Equal(2, result.Of(PcbCheckKind.Unrouted).Count());
    }

    [Fact]
    public void Pour_polygons()
    {
        var board = PcbRouteTests.Board();                     // C1 and J1 on VIN and GND
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));

        var gnd = new PcbPolygon { Name = "GND_Bottom", Layer = 32, Net = "GND" };   // Altium's settings for a new polygon
        foreach (var corner in board.GetBoardOutline()) gnd.AddVertex(corner);
        board.AddPolygon(gnd);
        var pieces = board.Pour(gnd);                                // or board.PourAll()
        Console.WriteLine($"{pieces.Count} piece(s) of GND copper");

        Assert.Single(pieces);                                  // joined to J1.2, through-hole, by relief spokes
        var check = board.CheckCopper();
        Assert.Empty(check.Of(PcbCheckKind.Short));
        Assert.Empty(check.Of(PcbCheckKind.Clearance));
    }
}
