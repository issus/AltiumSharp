using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// <see cref="AltiumLibrary.CreateBlankPcbDoc"/>: a blank PcbDoc with Altium Designer's defaults, from the blanks Altium
/// saved for File &gt; New &gt; PCB.
/// </summary>
public sealed class BlankPcbDocTests
{
    // A board record's value by key, from its ordered list (Altium writes some keys, such as SELECTION, twice).
    private static string Value(PcbDocument doc, string key) => doc.BoardParametersOrdered!.First(k => k.Key == key).Value;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void CreateBlankPcbDoc_HasAltiumsDefaults(int copperLayers)
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc(copperLayers);

        Assert.Empty(doc.Diagnostics);
        var stackup = doc.GetStackup();
        Assert.NotNull(stackup);
        Assert.Equal(copperLayers, stackup!.CopperLayers.Count());
        // Altium's default design rules, each with its kind's record leader
        Assert.Equal(35, doc.Rules.Count);
        foreach (var rule in doc.Rules)
        {
            Assert.True(PcbRuleLeaders.TryGet(rule.RuleKind, out var leader), $"no leader known for {rule.RuleKind}");
            Assert.Equal(leader, rule.RawLeader);
        }
        // the board record, with its layer sets; Altium saved the Layer Stack Manager's stack document with the 4- and
        // 6-layer blanks (whose stacks were set up in it) and none with the 2-layer one
        Assert.Equal(copperLayers != 2, doc.BoardParametersOrdered!.Any(k => k.Key == "V9_STACKCUSTOMDATA"));
        Assert.Contains("TopOverlay", Value(doc, "LAYERSET1LAYERS"), StringComparison.Ordinal);
        // no nets or primitives, and Altium's default outline
        Assert.Empty(doc.Nets);
        Assert.Empty(doc.Components);
        Assert.Empty(doc.Pads);
        Assert.Empty(doc.Tracks);
        Assert.Equal(4, doc.GetBoardOutline().Count);
    }

    // The blanks' machine values were replaced: no file path or user profile path is left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void CreateBlankPcbDoc_CarriesNoMachineValues(int copperLayers)
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc(copperLayers);

        Assert.Equal("", Value(doc, "FILENAME"));
        Assert.StartsWith("(Not Saved)", Value(doc, "2DCONFIGFULLFILENAME"), StringComparison.Ordinal);
        Assert.DoesNotContain(doc.BoardParametersOrdered!, k => k.Value.Contains("AppData", StringComparison.OrdinalIgnoreCase) || k.Value.Contains(@"\Users\", StringComparison.OrdinalIgnoreCase));
    }

    // A blank's default rule can be replaced: removed, and another of its kind added in its place.
    [Fact]
    public void CreateBlankPcbDoc_DefaultRuleCanBeReplaced()
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc(2);
        var clearance = doc.Rules.Single(r => r.RuleKind == "Clearance");

        Assert.True(doc.RemoveRule(clearance));
        Assert.False(doc.RemoveRule(clearance));
        doc.AddRule(new PcbRule { RuleKind = "Clearance", Name = "Clearance", UniqueId = "REPLACED" });

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        var back = new PcbDocReader().Read(ms);
        var rule = Assert.Single(back.Rules, r => r.RuleKind == "Clearance");
        Assert.Equal("REPLACED", rule.UniqueId);
        Assert.Equal(35, back.Rules.Count);
    }

    [Fact]
    public void CreateBlankPcbDoc_ReturnsANewDocumentEachCall()
    {
        var a = AltiumLibrary.CreateBlankPcbDoc(2);
        var b = AltiumLibrary.CreateBlankPcbDoc(2);

        a.AddNet(new PcbNet { Name = "GND" });

        Assert.Single(a.Nets);
        Assert.Empty(b.Nets);
        // Each a document of its own, with its own UniqueID in its board record.
        Assert.Matches("^[A-Z]{8}$", a.UniqueId);
        Assert.NotEqual(a.UniqueId, b.UniqueId);
        Assert.Equal(a.UniqueId, a.BoardParameters!["UNIQUEID"]);
    }

    // Saved and read back, the blank keeps its board record, rules and leaders.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void CreateBlankPcbDoc_RoundTrips(int copperLayers)
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc(copperLayers);

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        var back = new PcbDocReader().Read(ms);

        Assert.Equal(doc.BoardParametersOrdered, back.BoardParametersOrdered);
        Assert.Equal(doc.Rules.Select(r => (r.RuleKind, r.Name, r.RawLeader)), back.Rules.Select(r => (r.RuleKind, r.Name, r.RawLeader)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public void CreateBlankPcbDoc_RefusesALayerCountWithNoBlank(int copperLayers)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => AltiumLibrary.CreateBlankPcbDoc(copperLayers));
        Assert.Contains("2, 4 or 6", e.Message, StringComparison.Ordinal);
    }
}
