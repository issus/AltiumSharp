using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>Rule scopes and which rule applies, as Altium picks them.</summary>
public sealed class PcbRuleScopeTests
{
    private static string Root => Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));

    private static PcbTrack Track(string net, int layer = 1) => new() { Net = net, Layer = layer, Width = Coord.FromMils(10) };

    [Fact]
    public async Task Every_scope_of_the_rules_this_library_uses_is_understood_on_the_sample_boards()
    {
        var unknown = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "TestData"), "*.PcbDoc"))
        {
            var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(file);
            var track = Track("GND");
            foreach (var rule in board.Rules.Where(r => r.RuleKind is "Clearance" or "BoardOutlineClearance" or "Width" or "RoutingVias"
                         or "PolygonConnect" or "PlaneConnect" or "PlaneClearance" or "ShortCircuit" or "UnRoutedNet"))
                foreach (var scope in new[] { rule.Scope1Expression, rule.Scope2Expression })
                    try { board.ScopeMatches(scope, track); }
                    catch (NotSupportedException) { unknown.Add($"{Path.GetFileName(file)} {rule.Name}: {scope}"); }
        }
        Assert.True(unknown.Count == 0, string.Join("\n", unknown));
    }

    [Theory]
    [InlineData("All", true)]
    [InlineData("InNet('VCC')", true)]
    [InlineData("innet('vcc')", true)]
    [InlineData("InNet('GND')", false)]
    [InlineData("IsTrack = True And InNet('VCC') = 'True'", true)]
    [InlineData("IsTrack = False", false)]
    [InlineData("IsVia <> True", true)]
    [InlineData("InNetClass('Power')", true)]
    [InlineData("InNetClass('All Nets')", true)]
    [InlineData("InNetClass('Signals')", false)]
    [InlineData("OnLayer('Top Layer')", true)]
    [InlineData("OnLayer('TopLayer')", true)]
    [InlineData("OnLayer('Bottom Layer')", false)]
    [InlineData("IsTrack AND NOT IsVia", true)]
    [InlineData("(IsArc OR IsPad) AND InNet('VCC')", false)]
    [InlineData("InNet('GND') OR (InNetClass('Power') AND (IsTrack OR IsArc))", true)]
    [InlineData("InPoly", false)]
    public void A_track_is_tested_against_each_kind_of_scope(string scope, bool expected)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var power = new PcbObjectClass { Name = "Power", Kind = "0" };
        power.Members.Add("VCC");
        board.AddClass(power);

        Assert.Equal(expected, board.ScopeMatches(scope, Track("VCC")));
    }

    [Fact]
    public void A_layer_is_named_by_its_stack_name_too()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(4);   // inner layers "Layer 1" and "Layer 2"

        Assert.True(board.ScopeMatches("OnLayer('Layer 1')", Track("X", layer: 2)));
        Assert.True(board.ScopeMatches("OnLayer('Mid-Layer 1')", Track("X", layer: 2)));
        Assert.True(board.ScopeMatches("ExistsOnLayer('Layer 2')", new PcbVia { Net = "X" }));
        Assert.False(board.ScopeMatches("OnLayer('Top Layer')", new PcbVia { Net = "X" }));   // a via is on the multi-layer
    }

    [Fact]
    public void Parts_footprints_pairs_and_unknown_terms()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.AddComponent(new PcbComponent { Designator = "U1", Pattern = "SOT-23" });
        var pad = new PcbPad { Designator = "1", Net = "USB_P", ComponentIndex = 0 };
        board.AddDifferentialPair(new PcbDifferentialPair { Name = "USB", PositiveNetName = "USB_P", NegativeNetName = "USB_N" });
        var pairs = new PcbObjectClass { Name = "USB pairs", Kind = "6" };
        pairs.Members.Add("USB");
        board.AddClass(pairs);

        Assert.True(board.ScopeMatches("InComponent('U1') AND HasFootprint('SOT-23') AND IsPad", pad));
        Assert.True(board.ScopeMatches("InDifferentialPairClass('USB pairs')", pad));
        Assert.True(board.ScopeMatches("IsSMDPad", new PcbPad { HoleSize = Coord.Zero }));
        Assert.Throws<NotSupportedException>(() => board.ScopeMatches("IsSimulated", pad));
        Assert.Throws<NotSupportedException>(() => board.ScopeMatches("InNet('A' AND", pad));
    }

    [Fact]
    public void The_highest_priority_rule_whose_scope_takes_the_primitive_applies()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var power = new PcbWidthRule { Scope1Expression = "InNet('VIN') OR InNet('3V3')", MinLimit = Coord.FromMm(0.2), PreferredWidth = Coord.FromMm(0.5), MaxLimit = Coord.FromMm(1) };
        board.AddRuleFirst(power);
        board.AddRuleFirst(new PcbWidthRule { Scope1Expression = "IsSimulated", PreferredWidth = Coord.FromMm(9) });   // passed over

        Assert.Same(power, board.FindRule<PcbWidthRule>(Track("3V3")));
        Assert.Equal(Coord.FromMils(10), board.FindRule<PcbWidthRule>(Track("GND"))!.PreferredWidth);   // the blank's own
        Assert.Equal(("Width", "Width_1", 2), (power.RuleKind, power.Name, power.Priority));
        Assert.Equal(3, board.Rules.Single(r => r.Name == "Width").Priority);
        Assert.NotEmpty(power.UniqueId);
    }

    [Fact]
    public void A_clearance_rule_needs_both_primitives_in_its_scopes_and_its_kind_of_nets()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();   // Clearance: All to All, different nets, 10 mil
        var top = new PcbClearanceRule { Scope1Expression = "OnLayer('Top Layer')", Scope2Expression = "OnLayer('Top Layer')", NetScope = "DifferentNets", Gap = Coord.FromMils(6) };
        board.AddRuleFirst(top);
        var sameNet = new PcbClearanceRule { Scope1Expression = "IsVia", Scope2Expression = "IsTrack", NetScope = "SameNet", Gap = Coord.FromMils(3) };
        board.AddRuleFirst(sameNet);

        Assert.Same(top, board.FindClearanceRule(Track("A"), Track("B")));
        Assert.Equal("Clearance", board.FindClearanceRule(Track("A"), new PcbVia { Net = "B" })!.Name);   // the via is not on the top layer
        Assert.Same(sameNet, board.FindClearanceRule(Track("A"), new PcbVia { Net = "A" }));            // either way round
        Assert.Null(board.FindClearanceRule(Track("A"), Track("A")));                                    // no same-net rule for two tracks
    }
}
