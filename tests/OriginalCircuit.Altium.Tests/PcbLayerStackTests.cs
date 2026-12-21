using System.Text.RegularExpressions;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="PcbDocument.SetLayerStack"/>, <see cref="PcbDocument.GetLayerStack"/> and <see cref="PcbLayerStackDefinition"/>.</summary>
public sealed partial class PcbLayerStackTests
{
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    private static PcbDocument SaveAndRead(PcbDocument board)
    {
        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        return new PcbDocReader().Read(stream);
    }

    [GeneratedRegex(@"\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?")]
    private static partial Regex Guid();

    // The board's layer tables, GUIDs blanked (each new layer gets a fresh one); the Layer Stack Manager's XML aside.
    // Altium keeps the entries of dielectrics a board once had (Dielectric 2 on, at 102 on), so a board cut down from
    // more layers has entries one made with fewer does not: leave those out when asked.
    private static List<string> LayerTables(PcbDocument board, bool spareDielectrics = true) => board.BoardParametersOrdered!
        .Where(kv => Regex.IsMatch(kv.Key, @"^(V9_STACK|V9_CACHE|LAYER_V8_|LAYER\d|LAYERSET|PLANE\d|V9_SUBSTACK)") && kv.Key != "V9_STACKCUSTOMDATA")
        .Where(kv => spareDielectrics || !Regex.IsMatch(kv.Key, @"^V9_CACHE_LAYER(1(0[2-9]|[1-9]\d))_"))
        .Select(kv => Guid().Replace($"{kv.Key}={kv.Value}", "{G}"))
        .ToList();

    [Theory]
    [InlineData(2, 4)]
    [InlineData(2, 6)]
    [InlineData(4, 6)]
    [InlineData(6, 4)]
    [InlineData(6, 2)]
    public void A_stack_set_on_a_board_gives_it_the_tables_Altium_gives_a_board_made_with_that_stack(int from, int to)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(from);
        var altium = AltiumLibrary.CreateBlankPcbDoc(to);

        board.SetLayerStack(altium.GetLayerStack()!);

        Assert.Equal(LayerTables(altium, spareDielectrics: from < to), LayerTables(board, spareDielectrics: from < to));
        Assert.Equal(altium.GetStackup()!.CopperLayers.Select(l => (l.Name, l.Layer)), board.GetStackup()!.CopperLayers.Select(l => (l.Name, l.Layer)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void A_board_s_own_stack_set_back_on_it_changes_nothing(int copper)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(copper);
        var before = board.BoardParametersOrdered!.Where(kv => kv.Key != "V9_STACKCUSTOMDATA").ToList();

        board.SetLayerStack(board.GetLayerStack()!);

        Assert.Equal(before, board.BoardParametersOrdered!.Where(kv => kv.Key != "V9_STACKCUSTOMDATA"));
    }

    [Fact]
    public void A_stack_read_from_a_board_describes_its_layers()
    {
        var stack = AltiumLibrary.CreateBlankPcbDoc(4).GetLayerStack()!;

        Assert.Equal(new[] { PcbStackLayerKind.Signal, PcbStackLayerKind.Prepreg, PcbStackLayerKind.Signal, PcbStackLayerKind.Dielectric,
            PcbStackLayerKind.Signal, PcbStackLayerKind.Prepreg, PcbStackLayerKind.Signal }, stack.Layers.Select(l => l.Kind));
        Assert.Equal(new int?[] { 1, 2, 3, 32 }, stack.CopperLayers.Select(l => l.Layer));
        Assert.Equal("Top Layer", stack.Layers[0].Name);
        Assert.All(stack.Layers.Where(l => l.IsDielectric), l => Assert.True(l.DielectricConstant > 1));
        Assert.Equal(1.4, stack.Layers[0].Thickness.ToMils(), 3);                       // Altium's 1 oz is 1.4 mil
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void A_standard_stack_of_any_number_of_layers_is_saved_and_read_back(int copper)
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var stack = PcbLayerStackDefinition.Standard(copper);

        board.SetLayerStack(stack);
        var read = SaveAndRead(board);

        var stackup = read.GetStackup()!;
        Assert.Equal(new[] { 1 }.Concat(Enumerable.Range(2, copper - 2)).Append(32), stackup.SignalLayers.Select(l => l.Layer!.Value));
        Assert.Equal(1.6, stackup.TotalThicknessMm, 2);
        Assert.Equal(1.6, stack.Thickness.ToMm(), 2);
        Assert.Equal(copper - 1, read.GetLayerStack()!.Layers.Count(l => l.IsDielectric));
        Assert.Equal(new[] { "Top Layer" }.Concat(Enumerable.Range(1, copper - 2).Select(n => $"Layer {n}")).Append("Bottom Layer"),
            stackup.SignalLayers.Select(l => l.Name));
        Assert.Equal(copper == 2 ? 0 : copper / 2, stack.Layers.Count(l => l.Kind == PcbStackLayerKind.Prepreg));
    }

    [Fact]
    public void Planes_carry_their_nets_and_take_the_internal_plane_layers()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var stack = new PcbLayerStackDefinition()
            .Signal("Top")
            .Prepreg(Coord.FromMm(0.2), "7628", 4.4)
            .Plane("GND", net: "GND")
            .Core(Coord.FromMm(1.0), "FR-4", 4.6)
            .Plane("PWR", net: "3V3", pullback: Coord.FromMils(30))
            .Prepreg(Coord.FromMm(0.2), "7628", 4.4)
            .Signal("Bottom");

        board.SetLayerStack(stack);
        var read = SaveAndRead(board);

        var stackup = read.GetStackup()!;
        Assert.Equal(new[] { (39, "GND"), (40, "3V3") }, stackup.Planes.Select(p => (p.Layer!.Value, p.Net!)));
        Assert.Equal(new[] { 1, 32 }, stackup.SignalLayers.Select(l => l.Layer!.Value));
        Assert.Equal(("GND", "3V3"), (read.BoardParameters!["PLANE1NETNAME"], read.BoardParameters["PLANE2NETNAME"]));
        Assert.Equal(("GND", "39", "40"), (read.BoardParameters["LAYER39NAME"], read.BoardParameters["LAYER1NEXT"], read.BoardParameters["LAYER39NEXT"]));
        Assert.Contains("InternalPlane1", read.BoardParameters.First(kv => kv.Value.StartsWith("InternalPlane", StringComparison.Ordinal)).Value);

        var back = read.GetLayerStack()!;
        var planes = back.Layers.Where(l => l.Kind == PcbStackLayerKind.Plane).ToList();
        Assert.Equal(new[] { ("GND", "GND"), ("PWR", "3V3") }, planes.Select(p => (p.Name!, p.Net!)));
        Assert.Equal(30, planes[1].Pullback.ToMils(), 3);
    }

    [Fact]
    public void A_plane_joins_the_vias_and_through_hole_pads_of_its_net_unless_they_are_set_not_to_connect()
    {
        var board = PcbRouteTests.Board();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));
        board.SetLayerStack(new PcbLayerStackDefinition()
            .Signal().Prepreg(Coord.FromMm(0.2)).Plane("GND", net: "GND").Core(Coord.FromMm(1.1)).Signal("Layer 3").Prepreg(Coord.FromMm(0.2)).Signal());
        board.Route(board.FindPad("C1", "1")!).To(Mm(4.2, 8)).To(board.FindPad("J1", "1")!, PcbBend.HorizontalFirst);
        board.Route(board.FindPad("C1", "2")!).To(Mm(5.8, 3)).Via(32);   // C1.2's via drops into the GND plane, as J1.2 does

        Assert.Empty(board.CheckCopper().Findings);

        board.AddRuleFirst(new PcbPlaneConnectRule { PlaneConnectStyle = "NoConnect", Scope1Expression = "IsVia" });
        Assert.Equal("Unrouted GND: C1.2 to J1.2 (15.470 mm apart)", Assert.Single(board.CheckCopper().Findings).Message);
    }

    [Fact]
    public void A_layer_dropped_from_the_stack_must_hold_no_primitives()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(4);
        board.Route(Mm(1, 1), "GND", layer: 3).To(Mm(5, 1));

        var error = Assert.Throws<InvalidOperationException>(() => board.SetLayerStack(PcbLayerStackDefinition.Standard(2)));
        Assert.Contains("Layer 2 (layer 3)", error.Message);
        Assert.Equal(4, board.GetStackup()!.CopperLayers.Count());

        board.SetLayerStack(PcbLayerStackDefinition.Standard(6));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 32 }, board.GetStackup()!.CopperLayers.Select(l => l.Layer!.Value));
    }

    [Fact]
    public void A_layer_s_name_changes_in_the_Layer_Stack_Manager_s_copy_too()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(4);
        board.SetLayerName(2, "L2-GND");

        var xml = PcbStackupDocument.Decode(board.BoardParameters!["V9_STACKCUSTOMDATA"])!;
        Assert.Contains(xml.Descendants().Where(e => e.Name.LocalName == "Layer"), l => (string?)l.Attribute("Name") == "L2-GND");
        Assert.Equal("L2-GND", board.GetLayerStack()!.Layers[2].Name);
    }

    [Fact]
    public void The_Layer_Stack_Manager_s_copy_follows_the_stack()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(4);

        board.SetLayerStack(PcbLayerStackDefinition.Standard(6));

        var xml = PcbStackupDocument.Decode(board.BoardParameters!["V9_STACKCUSTOMDATA"])!;
        var layers = xml.Descendants().Where(e => e.Name.LocalName == "Layer").Select(l => (string?)l.Attribute("Name")).ToList();
        Assert.Equal(new[] { "Top Overlay", "Top Solder", "Top Layer" }, layers.Take(3));
        Assert.Equal(new[] { "Bottom Layer", "Bottom Solder", "Bottom Overlay" }, layers.TakeLast(3));
        Assert.Equal(6 + 5 + 4, layers.Count);
        var thru = Assert.Single(xml.Descendants().Where(e => e.Name.LocalName == "ViaSpan"));
        Assert.Equal("Thru 1:6", (string?)thru.Attribute("AutoName"));
    }

    [Fact]
    public void A_stack_Altium_cannot_hold_is_refused()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        Assert.Throws<InvalidOperationException>(() => board.SetLayerStack(new PcbLayerStackDefinition().Signal().Signal()));
        Assert.Throws<InvalidOperationException>(() => board.SetLayerStack(new PcbLayerStackDefinition().Plane().Core(Coord.FromMm(1)).Signal()));
        Assert.Throws<InvalidOperationException>(() => board.SetLayerStack(new PcbLayerStackDefinition().Signal().Core(Coord.Zero).Signal()));
        var stack = PcbLayerStackDefinition.Standard(4);
        stack.Layers[2].Layer = 40;
        Assert.Throws<InvalidOperationException>(() => board.SetLayerStack(stack));
        Assert.Throws<ArgumentOutOfRangeException>(() => PcbLayerStackDefinition.Standard(33));
        Assert.Throws<ArgumentOutOfRangeException>(() => PcbLayerStackDefinition.Standard(4, boardThickness: Coord.FromMm(0.1)));
        Assert.Equal(2, board.GetStackup()!.CopperLayers.Count());
    }
}
