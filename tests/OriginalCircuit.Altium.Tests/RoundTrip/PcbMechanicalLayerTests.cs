using System.Text.RegularExpressions;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// Mechanical layer names, layer types and (component) layer pairs. The reference is
/// <c>TestData/Component Layer Pairs.PcbLib</c>: a library Altium Designer (Develop 26.8) created, in which the
/// Layer Stack Manager added one component layer pair of every type.
/// </summary>
public sealed partial class PcbMechanicalLayerTests
{
    private const string ReferenceFile = "Component Layer Pairs.PcbLib";

    // The pairs of the reference file, in the order they were added.
    private static readonly (PcbComponentLayerType Type, int Top, int Bottom)[] ReferencePairs =
    [
        (PcbComponentLayerType.Body3D, 1, 2),
        (PcbComponentLayerType.Assembly, 13, 14),
        (PcbComponentLayerType.Courtyard, 15, 16),
        (PcbComponentLayerType.ComponentCenter, 3, 4),
        (PcbComponentLayerType.ComponentOutline, 5, 6),
        (PcbComponentLayerType.Coating, 7, 8),
        (PcbComponentLayerType.Designator, 9, 10),
        (PcbComponentLayerType.Dimensions, 11, 12),
        (PcbComponentLayerType.GluePoints, 17, 18),
        (PcbComponentLayerType.GoldPlating, 19, 20),
        (PcbComponentLayerType.Value, 21, 22),
        (PcbComponentLayerType.DiePads, 23, 24),
        (PcbComponentLayerType.WireBonding, 25, 26),
    ];

    [GeneratedRegex(@"\{[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\}")]
    private static partial Regex GuidPattern();

    // Values of the user's session (path, save time, view position, grid display units), not of the layers.
    private static readonly HashSet<string> SessionKeys = new(StringComparer.OrdinalIgnoreCase)
        { "FILENAME", "DATE", "TIME", "VP.LX", "VP.HX", "VP.LY", "VP.HY", "LIBGRIDSNGUIDE", "2DCONFIGFULLFILENAME" };

    private static string TestDataPath(string name)
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData", name);
    }

    private static PcbLibrary ReadFile(string name)
    {
        using var stream = File.OpenRead(TestDataPath(name));
        return (PcbLibrary)new PcbLibReader().Read(stream);
    }

    private static byte[] Write(PcbLibrary library)
    {
        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static PcbLibrary Read(byte[] file) => (PcbLibrary)new PcbLibReader().Read(new MemoryStream(file));

    private static byte[] Stream(byte[] file, string path)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        var streams = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        McdfTestExtensions.CollectStreams(root, string.Empty, streams);
        return streams[path];
    }

    private static List<string> MaskedHeader(PcbLibrary library) =>
        library.LibraryParametersOrdered!
            .Where(kv => !SessionKeys.Contains(kv.Key))
            .Select(kv => kv.Key + "=" + GuidPattern().Replace(kv.Value, "{GUID}"))
            .ToList();

    private static PcbLibrary AuthoredReference()
    {
        var library = (PcbLibrary)AltiumLibrary.CreatePcbLib();
        library.Add(new PcbComponent { Name = "PCBComponent_1" });
        foreach (var (type, top, bottom) in ReferencePairs)
            library.MechanicalLayers.AddComponentLayerPair(type, top, bottom);
        return library;
    }

    [Fact]
    public void Read_ComponentLayerPairs()
    {
        var layers = ReadFile(ReferenceFile).MechanicalLayers;

        Assert.Equal(ReferencePairs.Select(p => new PcbMechanicalLayerPair(p.Top, p.Bottom)), layers.Pairs);
        foreach (var (type, top, bottom) in ReferencePairs)
        {
            Assert.Equal(new PcbMechanicalLayerPair(top, bottom), layers.GetComponentLayerPair(type));
            Assert.Equal(PcbMechanicalLayerKinds.TopKind(type), layers[top].Kind);
            Assert.Equal(PcbMechanicalLayerKinds.BottomKind(type), layers[bottom].Kind);
            Assert.Equal(PcbMechanicalLayerKinds.TopName(type), layers[top].Name);
            Assert.Equal(PcbMechanicalLayerKinds.BottomName(type), layers[bottom].Name);
            Assert.True(layers[top].Enabled);
            Assert.True(layers[bottom].Enabled);
        }
        Assert.Equal("Mechanical 27", layers[27].Name);
        Assert.False(layers[27].Enabled);
        Assert.Equal(PcbMechanicalLayerKind.NotSet, layers[27].Kind);
        Assert.Equal(69, layers.GetComponentLayerPair(PcbComponentLayerType.Assembly)!.Value.TopLayer);
        Assert.Equal(0x01020011, layers.GetComponentLayerPair(PcbComponentLayerType.GluePoints)!.Value.TopLayer);
    }

    [Fact]
    public void BlankLibrary_HasMechanical1EnabledAndNoPairs()
    {
        var layers = ((PcbLibrary)AltiumLibrary.CreatePcbLib()).MechanicalLayers;

        Assert.Empty(layers.Pairs);
        Assert.True(layers[1].Enabled);
        Assert.All(layers.Layers.Skip(1), l => Assert.False(l.Enabled));
        Assert.All(layers.Layers, l => Assert.Equal(PcbMechanicalLayerKind.NotSet, l.Kind));
        Assert.Equal("Mechanical 32", layers[32].Name);
    }

    [Fact]
    public void AuthoredPairs_WriteTheHeaderAltiumWrites()
    {
        var expected = MaskedHeader(ReadFile(ReferenceFile));
        var actual = MaskedHeader(Read(Write(AuthoredReference())));

        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
            Assert.True(expected[i] == actual[i], $"Header entry {i}:\nexpected {Truncate(expected[i])}\nactual   {Truncate(actual[i])}");
    }

    private static string Truncate(string s) => s.Length > 300 ? s[..300] + "…" : s;

    [Fact]
    public void AuthoredPairs_WriteTheLayerKindMappingAltiumWrites()
    {
        var expected = ReadFile(ReferenceFile).LayerKindMapping;
        var file = Write(AuthoredReference());
        var actual = Read(file).LayerKindMapping;

        // Altium writes the entries in its hash table's order; the set of (layer, kind) entries is what it reads.
        Assert.Equal(expected.Entries.OrderBy(e => e.LayerId), actual.Entries.OrderBy(e => e.LayerId));
        Assert.Equal(actual.ComputeSignature(), actual.Signature);
        Assert.Equal(expected.FormatVersion, actual.FormatVersion);
        Assert.Equal(Stream(File.ReadAllBytes(TestDataPath(ReferenceFile)), "Library/LayerKindMapping/Data").Length,
            Stream(file, "Library/LayerKindMapping/Data").Length);
    }

    [Fact]
    public void UnchangedLayers_LeaveTheFileAsRead()
    {
        var original = File.ReadAllBytes(TestDataPath(ReferenceFile));
        var library = Read(original);
        _ = library.MechanicalLayers[1].Name;

        var file = Write(library);

        Assert.Equal(Stream(original, "Library/Data"), Stream(file, "Library/Data"));
        Assert.Equal(Stream(original, "Library/LayerKindMapping/Data"), Stream(file, "Library/LayerKindMapping/Data"));
    }

    [Fact]
    public void RemovingAndReaddingAPair_RestoresTheHeader()
    {
        var expected = MaskedHeader(ReadFile(ReferenceFile));
        var library = ReadFile(ReferenceFile);

        Assert.True(library.MechanicalLayers.RemoveComponentLayerPair(PcbComponentLayerType.WireBonding));
        library.MechanicalLayers[25].Name = "Mechanical 25";
        library.MechanicalLayers[25].Enabled = false;
        library.MechanicalLayers[26].Name = "Mechanical 26";
        library.MechanicalLayers[26].Enabled = false;
        var removed = Read(Write(library));

        Assert.Equal(12, removed.MechanicalLayers.Pairs.Count);
        Assert.Null(removed.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.WireBonding));
        Assert.Equal(PcbMechanicalLayerKind.NotSet, removed.MechanicalLayers[25].Kind);
        Assert.False(removed.MechanicalLayers[26].Enabled);
        Assert.DoesNotContain(removed.LayerKindMapping.Entries, e => e.Kind is 47 or 48);
        Assert.DoesNotContain(removed.LibraryParametersOrdered!, kv => kv.Value == "WirebondingTop");

        removed.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.WireBonding, 25, 26);
        var readded = Read(Write(removed));

        Assert.Equal(expected, MaskedHeader(readded));
    }

    [Fact]
    public void AddComponentLayerPair_TakesTheFirstFreeLayers()
    {
        var library = (PcbLibrary)AltiumLibrary.CreatePcbLib();
        var assembly = library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Assembly);
        var courtyard = library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Courtyard);

        Assert.Equal(new PcbMechanicalLayerPair(1, 2), assembly);
        Assert.Equal(new PcbMechanicalLayerPair(3, 4), courtyard);
        Assert.Throws<InvalidOperationException>(() => library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Assembly));
        Assert.Throws<InvalidOperationException>(() => library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Value, 2, 5));
        Assert.Equal(assembly.BottomLayer, assembly.Opposite(assembly.TopLayer));
    }

    [Fact]
    public void PrimitivesOnPairedLayers_RoundTrip()
    {
        var library = (PcbLibrary)AltiumLibrary.CreatePcbLib();
        var assembly = library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Assembly, 13, 14);
        var glue = library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.GluePoints, 17, 18);
        var body = library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Body3D, 21, 22);
        var footprint = new PcbComponent { Name = "R0603" };
        var at = new CoordPoint(Coord.FromMils(0), Coord.FromMils(0));
        var to = new CoordPoint(Coord.FromMils(30), Coord.FromMils(0));
        var toTop = new CoordPoint(Coord.FromMils(30), Coord.FromMils(10));
        var atTop = new CoordPoint(Coord.FromMils(0), Coord.FromMils(10));
        footprint.AddTrack(new PcbTrack { Start = at, End = to, Width = Coord.FromMils(4), Layer = assembly.TopLayer });
        footprint.AddTrack(new PcbTrack { Start = at, End = to, Width = Coord.FromMils(4), Layer = glue.TopLayer });
        footprint.AddArc(new PcbArc { Center = at, Radius = Coord.FromMils(10), EndAngle = 360, Width = Coord.FromMils(4), Layer = glue.BottomLayer });
        footprint.AddFill(new PcbFill { Corner1 = at, Corner2 = toTop, Layer = glue.TopLayer });
        footprint.AddText(new PcbText { Location = at, Text = ".Designator", Height = Coord.FromMils(40), Layer = glue.TopLayer });
        var outline = new[] { at, to, toTop, atTop };
        var region = new PcbRegion { Layer = glue.TopLayer };
        region.SetOutline(outline);
        footprint.AddRegion(region);
        var componentBody = new PcbComponentBody { Layer = body.TopLayer };
        componentBody.SetOutline(outline);
        footprint.AddComponentBody(componentBody);
        library.Add(footprint);

        var read = (PcbComponent)Read(Write(library)).Components.Single();

        Assert.Equal([69, 0x01020011], read.Tracks.Select(t => t.Layer));
        Assert.Equal(0x01020012, read.Arcs.Single().Layer);
        Assert.Equal(0x01020011, read.Fills.Single().Layer);
        Assert.Equal(0x01020011, read.Texts.Single().Layer);
        Assert.Equal(0x01020011, read.Regions.Single().Layer);
        var readBody = (PcbComponentBody)read.ComponentBodies.Single();
        Assert.Equal(0x01020015, readBody.Layer);
        Assert.Equal("MECHANICAL21", readBody.LayerName);
    }

    [Fact]
    public void ComponentBodyLayer_KeepsItsLayerName()
    {
        var body = new PcbComponentBody { Layer = 69 };
        Assert.Equal("MECHANICAL13", body.LayerName);

        body.LayerName = "MECHANICAL20";
        Assert.Equal(PcbMechanicalLayer.LayerIdOf(20), body.Layer);
    }

    [Fact]
    public void LayerIds_MapToMechanicalNumbers()
    {
        Assert.Equal(57, PcbMechanicalLayer.LayerIdOf(1));
        Assert.Equal(72, PcbMechanicalLayer.LayerIdOf(16));
        Assert.Equal(0x01020011, PcbMechanicalLayer.LayerIdOf(17));
        Assert.Equal(0x01020020, PcbMechanicalLayer.LayerIdOf(32));
        Assert.Equal(13, PcbMechanicalLayer.NumberOf(69));
        Assert.Equal(32, PcbMechanicalLayer.NumberOf(0x01020020));
        Assert.Null(PcbMechanicalLayer.NumberOf(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PcbMechanicalLayer.LayerIdOf(33));
    }
}
