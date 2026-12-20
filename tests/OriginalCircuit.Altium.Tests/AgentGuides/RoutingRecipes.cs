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
}
