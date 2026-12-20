using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests;

/// <summary>A board's copper layer names and mechanical layers, changed in code and saved.</summary>
public sealed class PcbBoardLayerTests
{
    private static PcbDocument SaveAndRead(PcbDocument board)
    {
        using var stream = new MemoryStream();
        new PcbDocWriter().Write(board, stream);
        stream.Position = 0;
        return new PcbDocReader().Read(stream);
    }

    [Fact]
    public void Inner_layers_take_new_names_in_every_table_and_keep_them_when_saved()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc(4);

        board.SetLayerName(2, "L2-GND");
        board.SetLayerName(3, "L3-PWR");

        Assert.Equal(new[] { "Top Layer", "L2-GND", "L3-PWR", "Bottom Layer" }, board.GetStackup()!.CopperLayers.Select(l => l.Name));
        var read = SaveAndRead(board);
        Assert.Equal(new[] { 1, 2, 3, 32 }, read.GetStackup()!.CopperLayers.Select(l => l.Layer!.Value));
        Assert.Equal("L2-GND", read.GetStackup()!.ForLayer(2)!.Name);
        Assert.Equal("L2-GND", read.BoardParameters!["LAYER2NAME"]);
        var tables = read.BoardParametersOrdered!.Where(kv => kv.Key.EndsWith("LAYERID") && kv.Value == "16777218")
            .Select(kv => read.BoardParameters[kv.Key[..^"LAYERID".Length] + "NAME"]).ToList();
        Assert.Equal(3, tables.Count);
        Assert.All(tables, name => Assert.Equal("L2-GND", name));
    }

    [Fact]
    public void Only_a_layer_of_the_stack_can_be_named()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();

        Assert.Throws<ArgumentException>(() => board.SetLayerName(2, "L2"));
        Assert.Throws<ArgumentOutOfRangeException>(() => board.SetLayerName(33, "Overlay"));
        board.SetLayerName(32, "Bottom");
        Assert.Equal("Bottom", board.GetStackup()!.ForLayer(32)!.Name);
    }

    [Fact]
    public void A_board_s_mechanical_layer_changes_are_saved()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var layer = board.MechanicalLayers[13];

        layer.Name = "Fab Notes";
        layer.Enabled = true;
        layer.Kind = PcbMechanicalLayerKind.AssemblyNotes;

        var read = SaveAndRead(board).MechanicalLayers[13];
        Assert.Equal("Fab Notes", read.Name);
        Assert.True(read.Enabled);
        Assert.Equal(PcbMechanicalLayerKind.AssemblyNotes, read.Kind);
    }

    [Fact]
    public void An_unchanged_board_saves_its_layer_tables_as_read()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        _ = board.MechanicalLayers[1].Name;

        Assert.Equal(board.BoardParametersOrdered, SaveAndRead(board).BoardParametersOrdered);
    }
}
