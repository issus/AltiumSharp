using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>New vias get the solder mask the board's rules ask for, as Altium saves it.</summary>
public class PcbViaMaskTests
{
    private static Coord Mm(double v) => Coord.FromMm(v);
    private static CoordPoint P(double x, double y) => new(Mm(x), Mm(y));

    private static PcbDocument Board(params PcbSolderMaskExpansionRule[] rules)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        foreach (var r in rules.Reverse()) board.AddRuleFirst(r);
        return board;
    }

    private static PcbSolderMaskExpansionRule Rule(string scope, bool tented, double expansion) =>
        new() { Name = "Mask " + scope, Scope1Expression = scope, Scope2Expression = "All", IsTentingTop = tented, Expansion = Mm(expansion) };

    private static PcbVia New(IPcbDocument board, string net, double x) => (PcbVia)board.CreateVia(P(x, 1), Mm(0.6), Mm(0.3), 1, 32, net);

    private static PcbDocument RoundTrip(PcbDocument board)
    {
        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        return new PcbDocReader().Read(stream);
    }

    [Fact]
    public void A_new_via_is_covered_where_its_rule_is_tented_and_open_by_the_rule_where_not()
    {
        var board = Board(Rule("InNet('GND')", false, 0.02), Rule("IsVia", true, 0.1));
        New(board, "SIG", 1);
        New(board, "GND", 2);
        board.Route(P(5, 5), "SIG").Via(32);

        var vias = RoundTrip(board).Vias.Cast<PcbVia>().ToList();

        Assert.Equal((true, true, Mm(-0.6), 1), (vias[0].IsTentingTop, vias[0].IsTentingBottom, vias[0].SolderMaskExpansion, vias[0].SolderMaskExpansionMode));
        Assert.Equal((false, false, Mm(0.02), 1), (vias[1].IsTentingTop, vias[1].IsTentingBottom, vias[1].SolderMaskExpansion, vias[1].SolderMaskExpansionMode));
        Assert.Equal((true, true), (vias[2].IsTentingTop, vias[2].IsTentingBottom));
    }

    [Fact]
    public void Where_most_vias_are_covered_by_hand_a_new_one_is_too()
    {
        var board = Board(Rule("All", false, 0.05));
        var three = Enumerable.Range(0, 3).Select(i => (IPcbVia)New(board, "SIG", i)).ToList();
        Assert.All(three, v => Assert.False(v.IsTentedTop || v.IsTentedBottom));
        foreach (var via in three.Take(2)) (via.IsTentedTop, via.IsTentedBottom) = (true, true);

        var fourth = New(board, "SIG", 4);

        Assert.Equal((true, true, 2, true), (fourth.IsTentingTop, fourth.IsTentingBottom, fourth.SolderMaskExpansionMode, fourth.SolderMaskExpansionManual));
    }

    [Fact]
    public void Covering_or_opening_one_via_by_hand_outlasts_the_rules()
    {
        var board = Board(Rule("IsVia", true, 0.1));
        IPcbVia open = New(board, "SIG", 1), half = New(board, "SIG", 2), same = New(board, "SIG", 3);
        (open.IsTentedTop, open.IsTentedBottom) = (false, false);
        half.IsTentedBottom = false;
        same.IsTentedTop = true;     // as it was

        Assert.Equal(0, board.ApplyMaskRules());
        var vias = RoundTrip(board).Vias.Cast<PcbVia>().ToList();

        Assert.Equal((false, false, 2, Coord.Zero), (vias[0].IsTentingTop, vias[0].IsTentingBottom, vias[0].SolderMaskExpansionMode, vias[0].SolderMaskExpansion));
        Assert.Equal((true, false, 2), (vias[1].IsTentingTop, vias[1].IsTentingBottom, vias[1].SolderMaskExpansionMode));
        Assert.Equal((true, true, 1), (vias[2].IsTentingTop, vias[2].IsTentingBottom, vias[2].SolderMaskExpansionMode));
    }

    [Fact]
    public void Vias_made_without_a_mask_can_be_brought_in_line_with_the_rules()
    {
        var board = Board(Rule("IsVia", true, 0.1));
        New(board, "SIG", 1);
        board.AddVia(new PcbVia { Location = P(2, 1), Diameter = Mm(0.5), HoleSize = Mm(0.25), Net = "SIG" });

        Assert.Equal(1, board.ApplyMaskRules());
        Assert.Equal(0, board.ApplyMaskRules());
        Assert.All(board.Vias.Cast<PcbVia>(), v => Assert.True(v.IsTentingTop && v.IsTentingBottom));
    }

    [Fact]
    public void A_via_built_as_tented_is_saved_so()
    {
        var board = Board(Rule("All", false, 0.05));
        board.AddVia(PcbVia.Create().At(Mm(1), Mm(1)).Tented().Build());

        var via = (PcbVia)Assert.Single(RoundTrip(board).Vias);

        Assert.Equal((true, true, 2), (via.IsTentingTop, via.IsTentingBottom, via.SolderMaskExpansionMode));
    }

    [SkippableTheory]
    [InlineData("MAX5719 Breakout.PcbDoc")]
    [InlineData("SPI Isolator.PcbDoc")]
    [InlineData("USB Power Adapter.PcbDoc")]
    [InlineData("VCOCXO Breakout.PcbDoc")]
    public void The_rules_give_the_vias_of_boards_altium_saved_the_mask_they_have(string name)
    {
        var path = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..", "TestData", name));
        Skip.IfNot(File.Exists(path), $"{name} is not there");
        using var file = File.OpenRead(path);
        var board = new PcbDocReader().Read(file);

        Assert.NotEmpty(board.Vias);
        Assert.Equal(0, board.ApplyMaskRules());
    }
}
