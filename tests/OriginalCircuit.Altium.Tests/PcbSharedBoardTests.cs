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
    public void A_new_via_or_zone_can_take_the_settings_of_another()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        altium.AddVia(new PcbVia { Location = P(1, 1), Diameter = Mm(0.6), HoleSize = Mm(0.3), Net = "A", IsTentingTop = true, IsTentingBottom = true, SolderMaskExpansion = Mm(0.04) });
        var pour = new PcbPolygon { Name = "First", Layer = 1, Net = "A", RemoveDead = false, NeckWidthThreshold = Mm(0.3), Poured = true };
        pour.SetOutline([PcbOutlineEdge.Line(P(0, 0)), PcbOutlineEdge.Line(P(10, 0)), PcbOutlineEdge.Line(P(10, 10))]);
        altium.AddPolygon(pour);
        IPcbDocument board = altium;

        board.CreateVia(P(4, 1), Mm(0.5), Mm(0.25), 1, 32, "B", board.Vias[0]);
        board.CreateZone([PcbOutlineEdge.Line(P(20, 0)), PcbOutlineEdge.Line(P(30, 0)), PcbOutlineEdge.Line(P(30, 10)), PcbOutlineEdge.Line(P(20, 10))], 32, "B", "Second", 1, board.Zones[0]);

        var read = RoundTrip(altium);
        var (first, second) = ((PcbVia)read.Vias[0], (PcbVia)read.Vias[1]);
        Assert.Equal((P(4, 1), Mm(0.5), Mm(0.25), "B"), (second.Location, second.Diameter, second.HoleSize, second.Net));
        Assert.Equal((true, true, Mm(0.04)), (second.IsTentingTop, second.IsTentingBottom, second.SolderMaskExpansion));
        Assert.Equal((P(1, 1), Mm(0.6), "A"), (first.Location, first.Diameter, first.Net));
        Assert.NotEqual(first.IdentityGuid, second.IdentityGuid);
        var zones = read.Polygons;
        Assert.Equal(("Second", 32, "B", false, Mm(0.3)), (zones[1].Name, zones[1].Layer, zones[1].Net, zones[1].RemoveDead, zones[1].NeckWidthThreshold));
        Assert.Equal((3, 4), (((IPcbZone)zones[0]).Outline.Count, ((IPcbZone)zones[1]).Outline.Count));

        board = read;
        Assert.True(board.RemoveZone(board.Zones[0]));
        Assert.Equal("Second", Assert.Single(board.Zones).Name);
    }

    [Fact]
    public void Changing_a_rules_limit_leaves_the_rest_of_it()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        altium.AddRuleFirst(new PcbClearanceRule { Name = "Tight", Scope1Expression = "InNet('A')", Gap = Mm(0.2), GenericClearance = Mm(0.2), Comment = "by hand", NetScope = "DifferentNets" });
        IPcbDocument board = altium;
        var before = altium.Rules.Single(r => r.Name == "Tight");
        var (id, count) = (before.UniqueId, altium.Rules.Count);

        board.ChangeDesignRule("tight", new PcbRuleConstraint.Clearance(Mm(0.1)));

        var after = Assert.IsType<PcbClearanceRule>(RoundTrip(altium).Rules.Single(r => r.Name == "Tight"));
        Assert.Equal((Mm(0.1), "InNet('A')", "by hand", 1, id), (after.Gap, after.Scope1Expression, after.Comment, after.Priority, after.UniqueId));
        Assert.Equal(count, altium.Rules.Count);
        Assert.Throws<ArgumentException>(() => board.ChangeDesignRule("Tight", new PcbRuleConstraint.HoleToHole(Mm(0.2))));

        // The gap for holes comes through the shared rule, and goes back.
        after = altium.Rules.OfType<PcbClearanceRule>().Single(r => r.Name == "Tight");
        after.ObjectClearances = "ClearanceObj_Track-ClearanceObj_Hole:100000;ClearanceObj_Track-ClearanceObj_Via:50000";
        var shared = Assert.IsType<PcbRuleConstraint.Clearance>(board.DesignRules.Single(r => r.Name == "Tight").Constraint);
        Assert.Contains(new PcbRuleConstraint.KindClearance(PcbScopeTest.Track, PcbScopeTest.Hole, Coord.FromRaw(100000)), shared.ByKind);
        board.ChangeDesignRule("Tight", shared with { ByKind = [.. shared.ByKind, new PcbRuleConstraint.KindClearance(PcbScopeTest.Zone, PcbScopeTest.Hole, Mm(0.3))] });
        after = RoundTrip(altium).Rules.OfType<PcbClearanceRule>().Single(r => r.Name == "Tight");
        Assert.Equal((Mm(0.3), Coord.FromRaw(100000), Coord.FromRaw(50000)), (after.HoleToCopper, after.HoleGap("Track"), after.GapBetween(new PcbTrack(), new PcbVia())));
        Assert.Throws<ArgumentException>(() => board.ChangeDesignRule("None", new PcbRuleConstraint.Clearance(Mm(0.2))));
    }

    [Fact]
    public void A_part_gives_its_way_through_the_schematic()
    {
        IPcbComponent part = new PcbComponent { SourceUniqueId = @"\2AJGDNMSC\ZJXGWSJC" };
        Assert.Equal(["2AJGDNMSC", "ZJXGWSJC"], part.SchematicPath);
        Assert.Empty(((IPcbComponent)new PcbComponent()).SchematicPath);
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
    public void The_copper_of_a_custom_pad_is_of_its_pads_component()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        altium.AddComponent(new PcbComponent { Name = "Q", Designator = "Q1" });
        var pad = new PcbPad { Designator = "1", Location = P(10, 10), Layer = 1, SizeTop = P(0.0254, 0.0254), HoleSize = Coord.Zero, ComponentIndex = 0, Net = "A", NetIndex = altium.GetOrAddNet("A") };
        altium.AddPad(pad);
        // As boards from Altium have it: the region says which pad it shapes, and nothing of the component.
        var shape = new PcbRegion { Layer = 1, CustomShapeOf = pad };
        shape.SetOutline([P(9, 9), P(12, 9), P(12, 11), P(9, 11)]);
        altium.AddRegion(shape);

        var copper = Assert.Single(((IPcbDocument)altium).GetCopper());

        Assert.Same(pad, copper.Source);
        Assert.Equal((PcbScopeTest.SmdPad, "A", "Q1"), (copper.Kind, copper.NetName, copper.Component?.Designator));
    }

    [Fact]
    public async Task The_copper_of_a_custom_pad_goes_where_its_component_goes()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        altium.AddComponent(new PcbComponent { Name = "Q", Designator = "Q1", X = Mm(10), Y = Mm(10), Layer = 1 });
        altium.AddComponent(new PcbComponent { Name = "Q", Designator = "Q2", X = Mm(30), Y = Mm(10), Layer = 1 });
        for (var i = 0; i < 2; i++)
        {
            var pad = new PcbPad { Designator = "1", Location = P(10 + 20 * i, 10), Layer = 1, SizeTop = P(0.0254, 0.0254), HoleSize = Coord.Zero, ComponentIndex = i };
            altium.AddPad(pad);
            var shape = new PcbRegion { Layer = 1, CustomShapeOf = pad };
            shape.SetOutline([P(9 + 20 * i, 9), P(12 + 20 * i, 9), P(12 + 20 * i, 11), P(9 + 20 * i, 11)]);
            altium.AddRegion(shape);
        }
        // Written and read again, each region has its second form as well, which has to follow.
        using var stream = new MemoryStream();
        await altium.SaveAsync(stream);
        stream.Position = 0;
        var read = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(stream);
        Assert.All(read.Regions, r => Assert.Equal(-1, ((PcbRegion)r).ComponentIndex));
        var part = (PcbComponent)read.Components[0];

        part.MoveTo(P(20, 20));
        part.RotateBy(90);

        // 3 mm by 2 mm, now standing up, with its long end above the pad.
        static (double, double, double, double) Box(IEnumerable<CoordPoint> o) => (Math.Round(o.Min(p => p.X.ToMm()), 3), Math.Round(o.Min(p => p.Y.ToMm()), 3), Math.Round(o.Max(p => p.X.ToMm()), 3), Math.Round(o.Max(p => p.Y.ToMm()), 3));
        Assert.Equal((19, 19, 21, 22), Box(read.Regions[0].Outline));
        Assert.Equal((29, 9, 32, 11), Box(read.Regions[1].Outline));
        using var second = new MemoryStream();
        await read.SaveAsync(second);
        second.Position = 0;
        var again = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(second);
        Assert.Equal((19, 19, 21, 22), Box(again.Regions[0].Outline));
        Assert.Equal((19, 19, 21, 22), Box(again.ShapeBasedRegions[0].Outline.Select(v => new CoordPoint(Coord.FromRaw(v.X), Coord.FromRaw(v.Y)))));

        Assert.True(read.RemoveComponent(part));
        Assert.Equal((29, 9, 32, 11), Box(Assert.Single(read.Regions).Outline));
        Assert.Single(read.ShapeBasedRegions);
        Assert.Same(read.Pads[0], ((PcbRegion)read.Regions[0]).CustomShapeOf);
    }

    [Fact]
    public void A_cutout_in_the_polygons_keeps_out_poured_copper_only()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        var cutout = new PcbRegion { Layer = 1, Kind = 1 };
        cutout.SetOutline([P(1, 1), P(3, 1), P(3, 3), P(1, 3)]);
        altium.AddRegion(cutout);
        var hole = new PcbRegion { Layer = 74, Kind = 1, IsBoardCutout = true };
        hole.SetOutline([P(5, 5), P(6, 5), P(6, 6), P(5, 6)]);
        altium.AddRegion(hole);

        var keepout = Assert.Single(((IPcbDocument)altium).Keepouts);

        Assert.Equal((false, false, true), (keepout.BlocksTracks, keepout.BlocksVias, keepout.BlocksPours));
        Assert.Equal([1], keepout.Layers);
        Assert.Equal(4, keepout.Outline.Count);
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
        (altium.BoardParameters["V9_TRACEIMPEDANCE0_REF_TOP_V7ID"], altium.BoardParameters["V9_TRACEIMPEDANCE0_REF_BOT_V7ID"]) = ("16973824", "16777218");
        foreach (var r in altium.Rules.ToList()) altium.RemoveRule(r);
        altium.AddRule(new PcbWidthRule { Name = "W", MinLimit = Mm(0.1), PreferredWidth = Mm(0.1), MaxLimit = Mm(0.1), HasImpedanceProfile = true, ImpedanceProfileDriven = true, ImpedanceProfileId = single, ImpedanceProfileValue = 50 });

        IPcbDocument board = altium;

        Assert.Equal([("SE-50R", 50.0, false), ("D-90R", 90.0, true)], board.ImpedanceProfiles.Select(p => (p.Name, p.Impedance, p.IsDifferential)));
        var (layer, top) = Assert.Single(board.ImpedanceProfiles[0].ByLayer);
        Assert.Equal((1, Coord.FromMils(5.9055), null), (layer, top.Width, top.Gap));
        Assert.Equal(6.0654, top.Delay!.Value, 4);   // as Altium's own report of delays has it
        Assert.Equal([2], top.References);          // nothing above it, and the next layer below
        Assert.Equal(Coord.FromMils(3.937), board.ImpedanceProfiles[1].ByLayer[32].Gap);
        Assert.Equal("SE-50R", Assert.IsType<PcbRuleConstraint.TrackWidth>(Assert.Single(board.DesignRules).Constraint).Profile);
    }

    private static string Text(PcbRuleConstraint c) => c switch
    {
        PcbRuleConstraint.Other o => o.Kind + string.Join("|", o.Values.Where(v => v.Key is not ("UNIQUEID" or "PRIORITY" or "SCOPE1EXPRESSION" or "SCOPE2EXPRESSION")).OrderBy(v => v.Key).Select(v => v.Key + "=" + v.Value)),
        PcbRuleConstraint.TrackWidth w => $"{w.Width} {Layers(w.ByLayer)}",
        PcbRuleConstraint.PairGap g => $"{g.Gap} {Layers(g.ByLayer)} {Layers(g.WidthByLayer)} {g.MaxUncoupledLength}",
        PcbRuleConstraint.RoutingLayers l => string.Join(",", l.Layers),
        PcbRuleConstraint.Clearance k => $"{k.Gap} {k.IgnoresPadsInOneComponent} {string.Join(",", k.ByKind)}",
        _ => c.ToString()!,
    };

    private static string Layers(IReadOnlyDictionary<int, PcbValueRange> byLayer) => string.Join(";", byLayer.OrderBy(e => e.Key).Select(e => $"{e.Key}:{e.Value}"));

    [Fact]
    public void Rules_can_be_given_through_the_shared_board()
    {
        var altium = AltiumLibrary.CreateBlankPcbDoc();
        foreach (var r in altium.Rules.ToList()) altium.RemoveRule(r);
        IPcbDocument board = altium;
        board.AddClass(new PcbClass(PcbClassKind.Net, "50R", ["A", "B"]));
        PcbRuleScope Is(PcbScopeTest kind, string? name = null) => new PcbRuleScope.Test(kind, name);
        var signals = new PcbRuleScope.And(Is(PcbScopeTest.NetClass, "50R"), new PcbRuleScope.Not(new PcbRuleScope.Or(new PcbRuleScope.Test(PcbScopeTest.Layer, "F.Cu") { Layers = [1] }, Is(PcbScopeTest.Via))));
        board.AddDesignRule(new PcbDesignRule("All", new PcbRuleConstraint.TrackWidth(new PcbValueRange(Mm(0.1), Mm(0.2), Mm(1))), new PcbRuleScope.All()));
        board.AddDesignRule(new PcbDesignRule("50R", new PcbRuleConstraint.TrackWidth(new PcbValueRange(Coord.Zero, Mm(0.15), Coord.Zero)) { ByLayer = new Dictionary<int, PcbValueRange> { [32] = new(Mm(0.12), Mm(0.13), Mm(0.14)) } }, signals));
        board.AddDesignRule(new PcbDesignRule("All", new PcbRuleConstraint.Clearance(Mm(0.1)) { ByKind = [new(PcbScopeTest.Track, PcbScopeTest.Pad, Mm(0.3))] }, new PcbRuleScope.All()) { SecondScope = Is(PcbScopeTest.ThroughHolePad) });
        board.AddDesignRule(new PcbDesignRule("Layers", new PcbRuleConstraint.RoutingLayers([1]), new PcbRuleScope.All()) { Enabled = false });

        // What Altium cannot state is refused, and nothing is added.
        Assert.Throws<NotSupportedException>(() => board.AddDesignRule(new PcbDesignRule("X", new PcbRuleConstraint.FullyRouted(), new PcbRuleScope.Unknown("A.NetClass == 'x'"))));
        Assert.Throws<NotSupportedException>(() => board.AddDesignRule(new PcbDesignRule("X", new PcbRuleConstraint.Other("courtyard", new Dictionary<string, string>()), new PcbRuleScope.All())));
        Assert.Throws<NotSupportedException>(() => board.AddDesignRule(new PcbDesignRule("X", new PcbRuleConstraint.FullyRouted(), Is(PcbScopeTest.Net, "A'B"))));

        var read = RoundTrip(altium);

        // The later of two at the first place takes it; the name in use gets a number.
        Assert.Equal([("All", "Width", 2), ("50R", "Width", 1), ("All_1", "Clearance", 1), ("Layers", "RoutingLayers", 1)], read.Rules.Select(r => (r.Name, r.RuleKind, r.Priority)));
        Assert.Equal("InNetClass('50R') And (Not (OnLayer('Top Layer') Or IsVia))", read.Rules[1].Scope1Expression);
        var narrow = Assert.IsType<PcbWidthRule>(read.FindRule<PcbWidthRule>(new PcbTrack { Net = "A", Layer = 32 }));
        Assert.Equal(("50R", Mm(0.15), Mm(0.15)), (narrow.Name, narrow.MinLimit, narrow.MaxLimit));
        Assert.Equal("All", read.FindRule<PcbWidthRule>(new PcbTrack { Net = "A", Layer = 1 })!.Name);
        var pad = new PcbPad { Layer = 74, HoleSize = Mm(1) };
        Assert.Equal(Mm(0.3), read.FindClearanceRule(new PcbTrack { Net = "A", Layer = 1 }, pad)!.GapBetween(new PcbTrack(), pad));
        var layers = Assert.IsType<PcbRuleConstraint.RoutingLayers>(((IPcbDocument)read).DesignRules[3].Constraint);
        Assert.Equal([1], layers.Layers);
        Assert.False(read.Rules[3].Enabled);
    }

    [Theory]
    [MemberData(nameof(Boards))]
    public void A_boards_rules_come_through_the_shared_model_as_they_were(string path)
    {
        using var file = File.OpenRead(path);
        var altium = (PcbDocument)new PcbDocReader().Read(file);
        IPcbDocument board = altium;
        var before = board.DesignRules;
        foreach (var r in before) board.RemoveDesignRule(r.Name);
        Assert.Empty(board.DesignRules);
        foreach (var r in before) board.AddDesignRule(r);

        var after = ((IPcbDocument)RoundTrip(altium)).DesignRules;

        Assert.Equal(before.Select(r => (r.Name, r.Priority, r.Enabled)), after.Select(r => (r.Name, r.Priority, r.Enabled)));
        Assert.Equal(before.Select(r => Text(r.Constraint)), after.Select(r => Text(r.Constraint)));
        Assert.Equal(before.Select(r => PcbScope.QueryOf(r.Scope, new PcbRuleIndex(altium))), after.Select(r => PcbScope.QueryOf(r.Scope, new PcbRuleIndex(altium))));
    }

    private static string Root
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !Directory.Exists(Path.Combine(dir, "TestData"))) dir = Path.GetDirectoryName(dir);
            return dir ?? throw new DirectoryNotFoundException("TestData");
        }
    }

    public static TheoryData<string> Boards()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(Root, "TestData"), "*.PcbDoc")) data.Add(path);
        return data;
    }

    [Fact]
    public void A_board_can_be_made_through_the_shared_model()
    {
        IPcbDocument board = AltiumLibrary.CreateBlankPcbDoc();
        board.SetOutline(new PcbOutline([PcbOutlineEdge.Line(P(0, 0)), PcbOutlineEdge.Line(P(40, 0)), PcbOutlineEdge.Line(P(40, 20)), PcbOutlineEdge.Line(P(0, 20))],
            [[PcbOutlineEdge.Arc(P(12, 10), P(10, 10)), PcbOutlineEdge.Arc(P(8, 10), P(10, 10))]]));
        Assert.Same(board.AddNet("GND"), board.AddNet("GND"));
        board.CreateDifferentialPair("USB", "USB_P", "USB_N");
        board.AddClass(new PcbClass(PcbClassKind.Net, "Power", ["GND"]));
        board.AddClass(new PcbClass(PcbClassKind.Net, "Power", ["GND", "5V"]));
        board.AddClass(new PcbClass(PcbClassKind.DifferentialPair, "Fast", ["USB"]));
        board.CreateZone([PcbOutlineEdge.Line(P(1, 1)), PcbOutlineEdge.Line(P(39, 1)), PcbOutlineEdge.Line(P(39, 19)), PcbOutlineEdge.Line(P(1, 19))], 1, "GND", "Ground", 3);
        board.CreateKeepout([P(20, 5), P(25, 5), P(25, 8)], [1, 32]);
        board.CreateKeepout([P(30, 5), P(35, 5), P(35, 8)], [32], blocksTracks: false, blocksPours: false);
        Assert.Throws<ArgumentException>(() => board.CreateKeepout([P(30, 5), P(35, 5), P(35, 8)], [21]));

        IPcbDocument read = RoundTrip((PcbDocument)board);

        Assert.Equal(["GND", "USB_P", "USB_N"], read.Nets.Select(n => n.Name));
        Assert.Equal(("USB", "USB_P", "USB_N"), read.DifferentialPairs.Select(p => (p.Name, p.PositiveNetName, p.NegativeNetName)).Single());
        Assert.Equal(["GND", "5V"], read.Classes.Single(c => c.Name == "Power").Members);
        Assert.Equal(PcbClassKind.DifferentialPair, read.Classes.Single(c => c.Name == "Fast").Kind);
        Assert.Equal(4, read.Outline!.Edges.Count);
        var cutout = Assert.Single(read.Outline.Cutouts);
        Assert.All(cutout, e => Assert.Equal(2, double.Hypot(e.Start.X.ToMm() - 10, e.Start.Y.ToMm() - 10), 3));
        Assert.Contains(cutout, e => Math.Abs(e.Start.Y.ToMm() - 12) < 0.05);
        Assert.Contains(cutout, e => Math.Abs(e.Start.Y.ToMm() - 8) < 0.05);
        var zone = Assert.Single(read.Zones);
        Assert.Equal(("Ground", "GND", 1, 3), (zone.Name, zone.NetName, zone.Layers.Single(), zone.PourOrder));
        Assert.Equal([(2, true, true, true), (1, false, true, false)], read.Keepouts.Select(k => (k.Layers.Count, k.BlocksTracks, k.BlocksVias, k.BlocksPours)));
    }
}
