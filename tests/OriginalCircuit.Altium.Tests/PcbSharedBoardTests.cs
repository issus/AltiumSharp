using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>A board through the format-neutral <see cref="IPcbDocument"/>: what a converter or router sees of it.</summary>
public sealed class PcbSharedBoardTests
{
    private static Coord Mm(double v) => Coord.FromMm(v);
    private static CoordPoint P(double x, double y) => new(Mm(x), Mm(y));

    private static PcbDocument RoundTrip(PcbDocument board)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        return new PcbDocReader().Read(new MemoryStream(ms.ToArray()));
    }

    [Fact]
    public void A_board_describes_its_layers_nets_and_shape()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        altium.SetBoardOutline([PcbOutlineEdge.Line(P(0, 0)), PcbOutlineEdge.Line(P(40, 0)), PcbOutlineEdge.Arc(P(40, 20), P(30, 20)), PcbOutlineEdge.Line(P(20, 20)), PcbOutlineEdge.Line(P(0, 20))]);
        altium.AddNet(new PcbNet { Name = "USB_P" });
        altium.AddNet(new PcbNet { Name = "USB_N" });
        altium.AddDifferentialPair(new PcbDifferentialPair { Name = "USB", PositiveNetName = "USB_P", NegativeNetName = "USB_N" });
        var fast = new PcbObjectClass { Name = "Fast", Kind = "0" };
        fast.Members.Add("USB_P");
        altium.AddClass(fast);
        altium.AddClass(new PcbObjectClass { Name = "Everything", Kind = "0", SuperClass = true });
        altium.AddClass(new PcbObjectClass { Name = "Parts", Kind = "1" });

        IPcbDocument board = altium;

        var copper = board.Layers.Where(l => l.IsCopper).ToList();
        Assert.Equal((1, PcbSide.Top), (copper[0].Id, copper[0].Side));
        Assert.Equal((32, PcbSide.Bottom), (copper[^1].Id, copper[^1].Side));
        Assert.Equal(74, board.Layers.Single(l => l.Kind == PcbLayerKind.AllCopper).Id);
        Assert.Equal(["USB_P", "USB_N"], board.Nets.Select(n => n.Name));
        Assert.Equal(("USB", "USB_P", "USB_N"), board.DifferentialPairs.Select(p => (p.Name, p.PositiveNetName, p.NegativeNetName)).Single());
        Assert.Equal(["USB_P"], board.Classes.Single(c => c.Name == "Fast").Members);
        Assert.Equal(["USB_P", "USB_N"], board.Classes.Single(c => c.Name == "Everything").Members);
        Assert.Equal(PcbClassKind.Component, board.Classes.Single(c => c.Name == "Parts").Kind);
        Assert.Equal(5, board.Outline!.Edges.Count);
        Assert.Equal((P(30, 20), false), (board.Outline.Edges[2].Center!.Value, board.Outline.Edges[2].Clockwise));
        Assert.Empty(board.Outline.Cutouts);
    }

    [Fact]
    public void Copper_made_through_the_shared_board_is_saved_on_its_net()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        IPcbDocument board = altium;
        board.CreateTrack(P(1, 1), P(5, 1), Mm(0.2), 1, "SIG");
        board.CreateVia(P(5, 1), Mm(0.5), Mm(0.25), 1, 32, "SIG");
        board.CreateArc(P(5, 3), Mm(2), 270, 0, Mm(0.2), 32, "SIG");
        board.CreateTrack(P(0, 9), P(5, 9), Mm(0.2), 1);

        IPcbDocument read = RoundTrip(altium);

        Assert.Equal(["SIG", null], read.Tracks.Select(t => t.NetName));
        Assert.Equal("SIG", read.Vias.Single().NetName);
        Assert.Equal("SIG", read.Arcs.Single().NetName);
        Assert.Equal("SIG", Assert.Single(read.Nets).Name);

        read.Tracks[1].NetName = "OTHER";
        Assert.Equal("OTHER", ((IPcbDocument)RoundTrip((PcbDocument)read)).Tracks[1].NetName);
    }

    [Fact]
    public void Pours_and_keepouts_are_areas_with_layers()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        var pour = new PcbPolygon { Name = "GND pour", Layer = 32, Net = "GND", PourIndex = 3 };
        pour.SetOutline([PcbOutlineEdge.Line(P(0, 0)), PcbOutlineEdge.Line(P(10, 0)), PcbOutlineEdge.Line(P(10, 10))]);
        altium.AddPolygon(pour);
        altium.AddTrack(new PcbTrack { Start = P(1, 1), End = P(4, 1), Width = Mm(0.5), Layer = 56 });                                  // every layer, everything
        altium.AddTrack(new PcbTrack { Start = P(1, 5), End = P(4, 5), Width = Mm(0.5), Layer = 1, IsKeepout = true, KeepoutRestrictions = 1 });   // vias, top
        altium.AddTrack(new PcbTrack { Start = P(1, 7), End = P(4, 7), Width = Mm(0.5), Layer = 1 });                                   // plain copper

        IPcbDocument board = altium;

        var zone = Assert.Single(board.Zones);
        Assert.Equal(("GND pour", "GND", 3), (zone.Name, zone.NetName, zone.PourOrder));
        Assert.Equal([32], zone.Layers);
        Assert.Equal([P(0, 0), P(10, 0), P(10, 10)], zone.Outline.Select(e => e.Start));

        Assert.Equal(2, board.Keepouts.Count);
        Assert.Equal((true, true, true), (board.Keepouts[0].BlocksTracks, board.Keepouts[0].BlocksVias, board.Keepouts[0].BlocksPours));
        Assert.Contains(32, board.Keepouts[0].Layers);
        Assert.Equal((false, true, false), (board.Keepouts[1].BlocksTracks, board.Keepouts[1].BlocksVias, board.Keepouts[1].BlocksPours));
        Assert.Equal([1], board.Keepouts[1].Layers);
        Assert.InRange(board.Keepouts[1].Outline.Max(p => p.Y).ToMm(), 5.24, 5.26);
    }

    [Fact]
    public void Copper_and_holes_are_plain_geometry()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        IPcbDocument board = altium;
        board.CreateTrack(P(0, 0), P(5, 0), Mm(0.2), 1, "A");
        board.CreateVia(P(5, 0), Mm(0.6), Mm(0.3), 1, 32, "A");
        altium.AddPad(new PcbPad
        {
            Location = P(10, 10), Layer = 74, SizeTop = P(3, 1.5), SizeMiddle = P(3, 1.5), SizeBottom = P(3, 1.5), HoleSize = Mm(0.8),
            HoleType = PadHoleType.Slot, HoleSlotLength = Mm(2).ToRaw(), Rotation = 90, IsPlated = true, Net = "B", NetIndex = altium.GetOrAddNet("B"),
        });
        altium.AddTrack(new PcbTrack { Start = P(1, 5), End = P(4, 5), Width = Mm(0.5), Layer = 1, IsKeepout = true });

        var copper = board.GetCopper();
        var holes = board.GetHoles();

        Assert.Equal([PcbScopeTest.Track], copper.Where(c => c.Source is PcbTrack).Select(c => c.Kind));
        Assert.Equal(board.Layers.Count(l => l.Kind == PcbLayerKind.Signal), copper.Count(c => c.Kind == PcbScopeTest.Via));
        Assert.All(copper.Where(c => c.Kind == PcbScopeTest.ThroughHolePad), c => Assert.Equal(("B", Mm(0.75)), (c.NetName, c.Radius)));
        var slot = Assert.Single(holes, h => h.Source is PcbPad);
        Assert.Equal((10.0, 9.4, 10.6), (Math.Round(slot.Start.X.ToMm(), 3), Math.Round(slot.Start.Y.ToMm(), 3), Math.Round(slot.End.Y.ToMm(), 3)));
        Assert.Equal(Mm(0.3), Assert.Single(holes, h => h.Source is PcbVia).Diameter);
    }

    [Fact]
    public void Rules_are_typed_with_their_scopes_as_trees()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        foreach (var r in altium.Rules.ToList()) altium.RemoveRule(r);
        var width = new PcbWidthRule { Name = "W", Priority = 2, Scope1Expression = "InNetClass('50R') And Not OnLayer('Top Layer')", MinLimit = Mm(0.09), PreferredWidth = Mm(0.2), MaxLimit = Mm(0.3), HasImpedanceProfile = true, ImpedanceProfileDriven = true, ImpedanceProfileValue = 50 };
        width.LayerWidths.Add(new("TOPLAYER_MINWIDTH", Mm(0.15)));
        width.LayerWidths.Add(new("TOPLAYER_MAXWIDTH", Mm(0.16)));
        width.LayerWidths.Add(new("TOPLAYER_PREFWIDTH", Mm(0.155)));
        altium.AddRule(width);
        altium.AddRule(new PcbClearanceRule { Name = "C", RuleKind = "Clearance", Gap = Mm(0.1), ObjectClearances = "ClearanceObj_Track-ClearanceObj_THPad:78740", Enabled = false });
        altium.AddRule(new PcbClearanceRule { Name = "E", RuleKind = "BoardOutlineClearance", Gap = Mm(0.2) });
        altium.AddRule(new PcbSilkToSilkClearanceRule { Name = "S", RuleKind = "SilkToSilkClearance", Scope1Expression = "IsBGA" });
        altium.AddRule(new PcbHeightRule { Name = "H", RuleKind = "Height", MaxHeight = Mm(5) });
        altium.AddRule(new PcbComponentClearanceRule { Name = "A", RuleKind = "ComponentClearance", Gap = Mm(0.3), VerticalGap = Mm(0.1) });
        altium.AddRule(new PcbSupplyNetsRule { Name = "V", RuleKind = "SupplyNets", Scope1Expression = "InNet('5V')", Voltage = 5 });

        var rules = ((IPcbDocument)altium).DesignRules;

        var w = Assert.IsType<PcbRuleConstraint.TrackWidth>(rules[0].Constraint);
        Assert.Equal(new PcbValueRange(Mm(0.09), Mm(0.2), Mm(0.3)), w.Width);
        Assert.Equal(new PcbValueRange(Mm(0.15), Mm(0.155), Mm(0.16)), w.ByLayer[1]);
        Assert.Equal((2, 50.0), (rules[0].Priority, w.Impedance));
        var and = Assert.IsType<PcbRuleScope.And>(rules[0].Scope);
        Assert.Equal(new PcbRuleScope.Test(PcbScopeTest.NetClass, "50R").Name, Assert.IsType<PcbRuleScope.Test>(and.Left).Name);
        Assert.Equal([1], Assert.IsType<PcbRuleScope.Test>(Assert.IsType<PcbRuleScope.Not>(and.Right).Inner).Layers);

        Assert.False(rules[1].Enabled);
        Assert.Equal(new PcbRuleConstraint.KindClearance(PcbScopeTest.Track, PcbScopeTest.ThroughHolePad, Coord.FromRaw(78740)),
            Assert.Single(Assert.IsType<PcbRuleConstraint.Clearance>(rules[1].Constraint).ByKind));
        Assert.Equal(Mm(0.2), Assert.IsType<PcbRuleConstraint.EdgeClearance>(rules[2].Constraint).Gap);

        // What is not modelled or understood is said, not dropped.
        Assert.Equal("SilkToSilkClearance", Assert.IsType<PcbRuleConstraint.Other>(rules[3].Constraint).Kind);
        Assert.IsType<PcbRuleScope.Unknown>(rules[3].Scope);
        Assert.Equal(new PcbRuleConstraint.ComponentHeight(Coord.Zero, Mm(5)), rules[4].Constraint);
        Assert.Equal(new PcbRuleConstraint.ComponentClearance(Mm(0.3)) { VerticalGap = Mm(0.1) }, rules[5].Constraint);
        Assert.Equal(new PcbRuleConstraint.Supply(5), rules[6].Constraint);
    }

    [Fact]
    public void Impedance_profiles_give_the_track_and_the_delay_on_each_layer()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        const string single = "{0F3BAB65-C2B0-41D4-9F05-CB8FC0031BA5}", pair = "{3756FF80-2F10-4774-8EC9-58997EFD6CFF}";
        altium.BoardParameters ??= [];
        void Profile(int i, string id, string name, string ohms, string isPair)
        {
            altium.BoardParameters[$"V9_IMPEDANCEPROFILE{i}_ID"] = id;
            altium.BoardParameters[$"V9_IMPEDANCEPROFILE{i}_NAME"] = name;
            altium.BoardParameters[$"V9_IMPEDANCEPROFILE{i}_IMPEDANCE"] = ohms;
            altium.BoardParameters[$"V9_IMPEDANCEPROFILE{i}_ISDIFFPAIR"] = isPair;
        }
        void Track(int i, string id, string layer, string enabled, string width, string gap, string speed)
        {
            altium.BoardParameters[$"V9_TRACEIMPEDANCE{i}_PROFILE_ID"] = id;
            altium.BoardParameters[$"V9_TRACEIMPEDANCE{i}_LAYER_V7ID"] = layer;
            altium.BoardParameters[$"V9_TRACEIMPEDANCE{i}_ENABLED"] = enabled;
            altium.BoardParameters[$"V9_TRACEIMPEDANCE{i}_TRACE_WIDTH"] = width;
            altium.BoardParameters[$"V9_TRACEIMPEDANCE{i}_DIFF_PAIR_GAP"] = gap;
            altium.BoardParameters[$"V9_TRACEIMPEDANCE{i}_PROPAGATION_SPEED"] = speed;
        }
        Profile(0, single, "SE-50R", "50.000000", "FALSE");
        Profile(1, pair, "D-90R", "90.000000", "TRUE");
        Track(0, single, "16777217", "TRUE", "5.9055mil", "5mil", "0.154060");
        Track(1, single, "16777218", "FALSE", "3.5164mil", "5mil", "0.000000");
        Track(2, pair, "16842751", "TRUE", "4.6545mil", "3.937mil", "0.144775");
        foreach (var r in altium.Rules.ToList()) altium.RemoveRule(r);
        altium.AddRule(new PcbWidthRule { Name = "W", MinLimit = Mm(0.1), PreferredWidth = Mm(0.1), MaxLimit = Mm(0.1), HasImpedanceProfile = true, ImpedanceProfileDriven = true, ImpedanceProfileId = single, ImpedanceProfileValue = 50 });

        IPcbDocument board = altium;

        Assert.Equal([("SE-50R", 50.0, false), ("D-90R", 90.0, true)], board.ImpedanceProfiles.Select(p => (p.Name, p.Impedance, p.IsDifferential)));
        var (layer, top) = Assert.Single(board.ImpedanceProfiles[0].ByLayer);
        Assert.Equal((1, Coord.FromMils(5.9055), null), (layer, top.Width, top.Gap));
        Assert.Equal(6.0654, top.Delay!.Value, 4);   // as Altium's own report of delays has it
        Assert.Equal(Coord.FromMils(3.937), board.ImpedanceProfiles[1].ByLayer[32].Gap);
        Assert.Equal("SE-50R", Assert.IsType<PcbRuleConstraint.TrackWidth>(Assert.Single(board.DesignRules).Constraint).Profile);
    }
}
