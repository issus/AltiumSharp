using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>Signal paths (xSignals): the way of a signal through the parts in series with it, and rules on the whole of it.</summary>
public sealed class PcbSignalPathTests
{
    // Two signals from U1 to U2, each through a resistor.
    private static PcbDocument Board()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        void Part(string name, params (string Pad, string Net)[] pads)
        {
            var part = new PcbComponent { Designator = name };
            board.AddComponent(part);
            foreach (var (pad, net) in pads)
                board.AddPad(new PcbPad { Designator = pad, Net = net, Layer = 1, ComponentIndex = board.Components.Count - 1 });
        }
        foreach (var net in new[] { "D0", "D0_R", "D1", "D1_R", "CLK" }) ((IPcbDocument)board).AddNet(net);
        Part("U1", ("1", "D0"), ("2", "D1"), ("3", "CLK"));
        Part("R1", ("1", "D0"), ("2", "D0_R"));
        Part("R2", ("1", "D1"), ("2", "D1_R"));
        Part("U2", ("1", "D0_R"), ("2", "D1_R"), ("3", "CLK"));
        return board;
    }

    private static PcbDocument RoundTrip(PcbDocument board)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        return new PcbDocReader().Read(new MemoryStream(ms.ToArray()));
    }

    private static readonly PcbSignalPath D0 = new("D0_PP1", ["U1-1", "R1-1", "R1-2", "U2-1"]), D1 = new("D1_PP1", ["U1-2", "R2-1", "R2-2", "U2-2"]);

    [Fact]
    public void Signal_paths_and_their_classes_are_kept_in_the_file()
    {
        var altium = Board();
        IPcbDocument board = altium;
        Assert.Empty(board.SignalPaths);
        board.AddSignalPath(D0);
        board.AddSignalPath(D1);
        board.AddClass(new PcbClass(PcbClassKind.SignalPath, "DATA", ["D0_PP1", "D1_PP1"]));

        var read = RoundTrip(altium);

        Assert.Equal([("D0_PP1", "U1-1,R1-1,R1-2,U2-1"), ("D1_PP1", "U1-2,R2-1,R2-2,U2-2")], read.SignalPaths.Select(p => (p.Name, string.Join(',', p.Pads))));
        var classes = ((IPcbDocument)read).Classes.Where(c => c.Kind == PcbClassKind.SignalPath).ToDictionary(c => c.Name, c => c.Members);
        Assert.Equal(["D0_PP1", "D1_PP1"], classes["DATA"]);
        Assert.Equal(["D0_PP1", "D1_PP1"], classes["All xSignals"]);
        // The pads are named by their own ids too, which the file has for them.
        var ids = read.BoardParameters!["PINPAIRPINUNIQUEIDS0"].Split(',');
        Assert.Equal(ids, read.SignalPaths[0].Pads.Select(p => read.PrimitiveUniqueIds.Single(u => u.BoundPrimitive is PcbPad pad
            && $"{read.Components[pad.ComponentIndex].Designator}-{pad.Designator}" == p).UniqueId));
        Assert.Equal("2", read.BoardParameters["PINPAIRCOUNT"]);
    }

    [Fact]
    public void A_path_of_the_same_name_takes_its_place_and_a_removed_one_leaves_its_classes()
    {
        var altium = Board();
        IPcbDocument board = altium;
        board.AddSignalPath(D0);
        board.AddSignalPath(D1);
        board.AddClass(new PcbClass(PcbClassKind.SignalPath, "DATA", ["D0_PP1", "D1_PP1"]));
        var guid = altium.BoardParameters!["PINPAIRGUID0"];
        board.AddSignalPath(new PcbSignalPath("D0_PP1", ["U1-1", "R1-1"]));

        Assert.Equal(["U1-1", "R1-1"], board.SignalPaths[0].Pads);
        Assert.Equal(guid, altium.BoardParameters["PINPAIRGUID0"]);
        Assert.True(board.RemoveSignalPath("d0_pp1"));
        Assert.False(board.RemoveSignalPath("D0_PP1"));
        Assert.Equal("D1_PP1", Assert.Single(RoundTrip(altium).SignalPaths).Name);
        Assert.Equal(["D1_PP1"], board.Classes.Single(c => c.Name == "DATA").Members);
        Assert.True(board.RemoveClass(PcbClassKind.SignalPath, "DATA"));
        Assert.False(board.RemoveClass(PcbClassKind.SignalPath, "All xSignals"));
    }

    [Fact]
    public void A_path_goes_by_pads_the_board_has()
    {
        IPcbDocument board = Board();
        Assert.Throws<ArgumentException>(() => board.AddSignalPath(new PcbSignalPath("X", ["U1-1"])));
        Assert.Throws<ArgumentException>(() => board.AddSignalPath(new PcbSignalPath("X", ["U1-1", "U9-1"])));
        Assert.Empty(board.SignalPaths);
    }

    [Theory]
    [InlineData("InxSignal('D0_PP1')", "D0", true)]
    [InlineData("InxSignal('D0_PP1')", "D0_R", true)]
    [InlineData("InxSignal('D0_PP1')", "D1", false)]
    [InlineData("InxSignalClass('DATA')", "D1_R", true)]
    [InlineData("InxSignalClass('DATA')", "CLK", false)]
    [InlineData("InxSignalClass('All xSignals')", "D0", true)]
    [InlineData("InAnyDifferentialPair", "CLK", true)]
    [InlineData("InAnyDifferentialPair", "D0", false)]
    [InlineData("OnOutside", "D0", true)]
    public void A_track_is_tested_against_scopes_of_signal_paths(string scope, string net, bool expected)
    {
        var altium = Board();
        IPcbDocument board = altium;
        board.AddSignalPath(D0);
        board.AddSignalPath(D1);
        board.AddClass(new PcbClass(PcbClassKind.SignalPath, "DATA", ["D0_PP1", "D1_PP1"]));
        board.AddNet("CLK_N");
        board.CreateDifferentialPair("CLK", "CLK", "CLK_N");

        Assert.Equal(expected, altium.ScopeMatches(scope, new PcbTrack { Net = net, Layer = 1 }));
    }

    [Fact]
    public void Rules_on_signal_paths_go_through_the_shared_board()
    {
        var altium = Board();
        foreach (var r in altium.Rules.ToList()) altium.RemoveRule(r);
        IPcbDocument board = altium;
        board.AddSignalPath(D0);
        board.AddClass(new PcbClass(PcbClassKind.SignalPath, "DATA", ["D0_PP1"]));
        var data = new PcbRuleScope.Test(PcbScopeTest.SignalPathClass, "DATA");
        board.AddDesignRule(new PcbDesignRule("Match", new PcbRuleConstraint.MatchedLength(Coord.FromMm(1)) { BetweenNets = true }, data) { Comment = "As its maker's guide says" });
        board.AddDesignRule(new PcbDesignRule("Order", new PcbRuleConstraint.Topology(PcbTopology.DaisyChain), new PcbRuleScope.Test(PcbScopeTest.SignalPath, "D0_PP1")));
        board.AddDesignRule(new PcbDesignRule("Pairs", new PcbRuleConstraint.TrackWidth(new PcbValueRange(Coord.FromMm(0.1), Coord.FromMm(0.1), Coord.FromMm(0.1))), new PcbRuleScope.Test(PcbScopeTest.DifferentialPair, null)));

        var read = RoundTrip(altium);

        Assert.Equal(["InxSignalClass('DATA')", "InxSignal('D0_PP1')", "InAnyDifferentialPair"], read.Rules.Select(r => r.Scope1Expression));
        Assert.True(((PcbMatchedLengthsRule)read.Rules[0]).CheckXSignals);
        var rules = ((IPcbDocument)read).DesignRules;
        Assert.Equal("As its maker's guide says", rules[0].Comment);
        Assert.Null(rules[1].Comment);
        Assert.Equal(data, rules[0].Scope);
        Assert.Equal(new PcbRuleConstraint.Topology(PcbTopology.DaisyChain), rules[1].Constraint);
        Assert.Equal(new PcbRuleScope.Test(PcbScopeTest.DifferentialPair, null), rules[2].Scope);
    }

    [Fact]
    public void A_return_path_rule_takes_its_layers_from_an_impedance_profile()
    {
        var altium = Board();
        IPcbDocument board = altium;
        altium.BoardParameters!["V9_IMPEDANCEPROFILE0_ID"] = "{11111111-2222-3333-4444-555555555555}";
        altium.BoardParameters["V9_IMPEDANCEPROFILE0_NAME"] = "Single 50";
        altium.BoardParameters["V9_IMPEDANCEPROFILE0_IMPEDANCE"] = "50";
        var under = new PcbRuleConstraint.ReturnPath(Coord.FromMm(0.3)) { Profile = "Single 50", IgnoresOwnOpenings = true };

        Assert.Throws<NotSupportedException>(() => board.AddDesignRule(new PcbDesignRule("R", new PcbRuleConstraint.ReturnPath(Coord.FromMm(0.3)), new PcbRuleScope.All())));
        Assert.Throws<NotSupportedException>(() => board.AddDesignRule(new PcbDesignRule("R", under with { Profile = "None" }, new PcbRuleScope.All())));
        board.AddDesignRule(new PcbDesignRule("R", under, new PcbRuleScope.All()));

        Assert.Equal(under, board.DesignRules.Single(r => r.Name == "R").Constraint);
        var rule = Assert.IsType<PcbReturnPathRule>(altium.Rules.Single(r => r.Name == "R"));
        Assert.Equal(("ReturnPath", "{11111111-2222-3333-4444-555555555555}"), (rule.RuleKind, rule.ImpedanceProfileId));
    }
}
