using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Net names on board primitives: read from the net index, and saved by resolving a set or changed name
/// to its net (adding the net when the board has none).
/// </summary>
public sealed class PcbNetNameTests
{
    private static PcbDocument RoundTrip(PcbDocument doc)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        return new PcbDocReader().Read(ms);
    }

    [Fact]
    public void NetNamesSetInCode_AreSaved_AsNetsAndIndexes()
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc();
        var pad = PcbPad.Create("1").At(Coord.Zero, Coord.Zero).Size(Coord.FromMm(1), Coord.FromMm(1)).Smd().Net("VCC").Build();
        var track = PcbTrack.Create().From(Coord.Zero, Coord.Zero).To(Coord.FromMm(5), Coord.Zero).Width(Coord.FromMm(0.2)).Net("VCC").Build();
        var via = PcbVia.Create().At(Coord.FromMm(5), Coord.Zero).Diameter(Coord.FromMm(0.6)).HoleSize(Coord.FromMm(0.3)).Net("GND").Build();
        doc.AddPad(pad);
        doc.AddTrack(track);
        doc.AddVia(via);
        var pour = new PcbPolygon { Layer = 32, Name = "GND_Bottom", Net = "GND" };
        doc.AddPolygon(pour);

        var reread = RoundTrip(doc);

        Assert.Equal(new[] { "VCC", "GND" }, reread.Nets.Select(n => n.Name));
        Assert.All(reread.Nets, n => Assert.Matches("^[A-Z]{8}$", n.UniqueId));
        Assert.Equal("VCC", ((PcbPad)reread.Pads[0]).Net);
        Assert.Equal(0, ((PcbPad)reread.Pads[0]).NetIndex);
        Assert.Equal("VCC", ((PcbTrack)reread.Tracks[0]).Net);
        Assert.Equal("GND", ((PcbVia)reread.Vias[0]).Net);
        Assert.Equal(1, ((PcbVia)reread.Vias[0]).NetIndex);
        Assert.Equal("GND", reread.Polygons[0].Net);
    }

    [SkippableFact]
    public void ReadBoard_NamesNets_AndAChangedNameOrIndexIsSaved()
    {
        var path = Path.Combine(TestDataPath(), "SPI Isolator.PcbDoc");
        if (!File.Exists(path)) { Skip.If(true, "Test data not available"); return; }

        var doc = new PcbDocReader().Read(File.OpenRead(path));
        Assert.All(doc.Pads.Cast<PcbPad>().Where(p => p.NetIndex != 0xFFFF), p => Assert.Equal(doc.Nets[p.NetIndex].Name, p.Net));
        Assert.All(doc.Polygons, p => Assert.Contains(doc.Nets, n => n.Name == p.Net));

        var byName = doc.Pads.Cast<PcbPad>().First(p => p.NetIndex != 0xFFFF);
        var byIndex = doc.Pads.Cast<PcbPad>().First(p => p.NetIndex != 0xFFFF && p.NetIndex != byName.NetIndex);
        var target = doc.Nets.First(n => n.Name != byName.Net && n.Name != byIndex.Net);
        byName.Net = target.Name;                                   // moved by name
        byIndex.NetIndex = (ushort)doc.Nets.ToList().IndexOf(target);  // moved by index; its old name is stale
        var nameOnly = doc.Tracks.Cast<PcbTrack>().First(t => t.NetIndex != 0xFFFF);
        nameOnly.Net = "NEW_NET";                                   // a net the board lacks
        var netsBefore = doc.Nets.Count;

        var reread = RoundTrip(doc);
        Assert.Equal(netsBefore + 1, reread.Nets.Count);
        Assert.Equal("NEW_NET", reread.Nets[^1].Name);
        var pads = reread.Pads.Cast<PcbPad>().ToList();
        var originalPads = doc.Pads.Cast<PcbPad>().ToList();
        Assert.Equal(target.Name, pads[originalPads.IndexOf(byName)].Net);
        Assert.Equal(target.Name, pads[originalPads.IndexOf(byIndex)].Net);
        Assert.Equal("NEW_NET", reread.Tracks.Cast<PcbTrack>().ToList()[doc.Tracks.ToList().IndexOf(nameOnly)].Net);

        // The document saved is in step too.
        Assert.Equal(target.Name, byIndex.Net);
    }

    [Fact]
    public void GetOrAddNet_FindsOrAdds()
    {
        var doc = new PcbDocument();
        Assert.Equal(0, doc.GetOrAddNet("A"));
        Assert.Equal(1, doc.GetOrAddNet("B"));
        Assert.Equal(0, doc.GetOrAddNet("A"));
        Assert.Equal("B", doc.GetNetName(1));
        Assert.Null(doc.GetNetName(0xFFFF));
        Assert.NotEqual(doc.Nets[0].UniqueId, doc.Nets[1].UniqueId);
    }

    private static string TestDataPath() =>
        Path.Combine(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..")), "TestData");
}
