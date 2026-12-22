using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests;

/// <summary>A board's xSignal classes (its SignalClasses storage).</summary>
public sealed class PcbSignalClassTests
{
    [Fact]
    public void An_xSignal_class_keeps_its_members_when_saved()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var signals = Assert.Single(board.SignalClasses);   // a blank board's All xSignals
        signals.Members.AddRange(["LDO_2V5", "LDO_1V0", "DRV3"]);

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        var read = new PcbDocReader().Read(new MemoryStream(ms.ToArray()));

        var back = Assert.Single(read.SignalClasses);
        Assert.Equal(["LDO_2V5", "LDO_1V0", "DRV3"], back.Members);
        Assert.Equal(("All xSignals", signals.UniqueId), (back.Name, back.UniqueId));
    }
}
