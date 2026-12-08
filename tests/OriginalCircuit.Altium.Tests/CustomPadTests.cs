using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Custom-shape pads: Altium stores one as a 1 x 1 mil round pad at the pad's anchor plus a copper region on its
/// layer whose <c>PADINDEX</c> is the pad's 1-based position among the footprint's primitives.
/// </summary>
public sealed class CustomPadTests
{
    private static Coord Mm(double mm) => Coord.FromMm(mm);

    // An L-shaped land, the arm along X and the foot down from its left end.
    private static PcbRegion LShape(double x, double y) => PcbRegion.Create().OnLayer(1)
        .AddPoint(Mm(x - 0.2), Mm(y + 0.15)).AddPoint(Mm(x + 0.6), Mm(y + 0.15))
        .AddPoint(Mm(x + 0.6), Mm(y - 0.15)).AddPoint(Mm(x + 0.1), Mm(y - 0.15))
        .AddPoint(Mm(x + 0.1), Mm(y - 0.6)).AddPoint(Mm(x - 0.2), Mm(y - 0.6))
        .Build();

    private static PcbPad Smd(string designator, double x, double y) =>
        PcbPad.Create(designator).At(Mm(x), Mm(y)).Size(Mm(0.3), Mm(0.8)).Shape(PadShape.Rectangular).Smd(1).Build();

    private static PcbComponent Footprint()
    {
        var footprint = new PcbComponent { Name = "FTDFN L" };
        footprint.AddTrack(PcbTrack.Create().From(Mm(-1), Mm(1)).To(Mm(1), Mm(1)).Width(Mm(0.15)).Layer(33).Build());
        footprint.AddPad(Smd("1", -1, 0));
        footprint.AddCustomPad(PcbPad.Create("2").At(Mm(0), Mm(0)).Smd(1).Build(), LShape(0, 0));
        footprint.AddPad(Smd("3", 1, 0));
        footprint.AddCustomPad(PcbPad.Create("4").At(Mm(0), Mm(1.5)).Smd(1).Build(), LShape(0, 1.5));
        return footprint;
    }

    private static byte[] Write(PcbComponent footprint)
    {
        var library = new PcbLibrary();
        library.Add(footprint);
        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static Dictionary<string, byte[]> Streams(byte[] bytes)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var cf = OpenMcdf.RootStorage.Open(new MemoryStream(bytes), OpenMcdf.StorageModeFlags.LeaveOpen);
        RoundTrip.McdfTestExtensions.CollectStreams(cf, "", result);
        return result;
    }

    private static PcbLibrary Read(byte[] bytes) => new PcbLibReader().Read(new MemoryStream(bytes));

    private static PcbComponent Only(PcbLibrary library) => library.Components.Cast<PcbComponent>().Single();

    [Fact]
    public void AddCustomPad_makes_the_pad_Altiums_anchor_pad_and_links_the_shape()
    {
        var footprint = Footprint();
        var pad = footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == "2");

        Assert.Equal(Coord.FromMils(1), pad.SizeTop.X);
        Assert.Equal(Coord.FromMils(1), pad.SizeTop.Y);
        Assert.Equal(PadShape.Round, pad.ShapeTop);
        var shape = Assert.Single(footprint.GetCustomPadShapes(pad));
        Assert.Same(pad, shape.CustomShapeOf);
        Assert.Equal(3, shape.PadIndex); // track, pad 1, pad 2
        Assert.Empty(footprint.GetCustomPadShapes(footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == "1")));
    }

    [Fact]
    public void A_written_custom_pad_reads_back_linked_with_no_diagnostics()
    {
        var bytes = Write(Footprint());
        var library = Read(bytes);
        Assert.Empty(library.Diagnostics);

        var footprint = Only(library);
        foreach (var (designator, padIndex) in new[] { ("2", 3), ("4", 6) })
        {
            var pad = footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == designator);
            var shape = Assert.Single(footprint.GetCustomPadShapes(pad));
            Assert.Equal(padIndex, shape.PadIndex);
            Assert.Equal(1, shape.Layer);
            Assert.Equal(6, shape.Outline.Count);
            Assert.Equal(Coord.FromMils(1), pad.SizeTop.X);
        }

        // Reading and writing again changes none of the footprint's streams (the library-level header streams
        // of a library built from scratch are regenerated).
        var first = Streams(bytes).Where(kv => kv.Key.StartsWith("FTDFN L/", StringComparison.Ordinal)).ToDictionary();
        var second = Streams(Write(footprint)).Where(kv => kv.Key.StartsWith("FTDFN L/", StringComparison.Ordinal)).ToDictionary();
        Assert.Contains("FTDFN L/Data", first.Keys);
        Assert.Equal(first.Keys.Order(), second.Keys.Order());
        Assert.All(first, kv => Assert.True(kv.Value.AsSpan().SequenceEqual(second[kv.Key]), $"{kv.Key} differs"));
    }

    [Fact]
    public void PADINDEX_follows_the_pad_when_earlier_primitives_are_removed()
    {
        var footprint = Footprint();
        IPcbComponent asInterface = footprint;
        asInterface.RemoveTrack(footprint.Tracks.Single());
        asInterface.RemovePad(footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == "1"));

        var read = Only(Read(Write(footprint)));
        var pad2 = read.Pads.Cast<PcbPad>().Single(p => p.Designator == "2");
        var pad4 = read.Pads.Cast<PcbPad>().Single(p => p.Designator == "4");
        Assert.Equal(1, Assert.Single(read.GetCustomPadShapes(pad2)).PadIndex);
        Assert.Equal(4, Assert.Single(read.GetCustomPadShapes(pad4)).PadIndex);
    }

    [Fact]
    public void Removing_a_custom_pad_leaves_its_shape_as_plain_copper()
    {
        var footprint = Footprint();
        var pad = footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == "2");
        var shape = footprint.GetCustomPadShapes(pad).Single();
        ((IPcbComponent)footprint).RemovePad(pad);

        Assert.Null(shape.CustomShapeOf);
        Assert.Null(shape.PadIndex);
        var library = Read(Write(footprint));
        Assert.Empty(library.Diagnostics);
        Assert.Equal(1, Only(library).Regions.Cast<PcbRegion>().Count(r => r.PadIndex is null));
    }

    [Fact]
    public void A_shape_off_the_pads_layer_is_refused()
    {
        var footprint = new PcbComponent { Name = "X" };
        var bottomShape = LShape(0, 0);
        bottomShape.Layer = 32;
        Assert.Throws<ArgumentException>(() => footprint.AddCustomPad(PcbPad.Create("1").Smd(1).Build(), bottomShape));

        var keepout = LShape(0, 0);
        keepout.Kind = 1;
        Assert.Throws<ArgumentException>(() => footprint.AddCustomPad(PcbPad.Create("1").Smd(1).Build(), keepout));
        Assert.Empty(footprint.Pads);
        Assert.Empty(footprint.Regions);

        // A multi-layer pad may take its shape on any signal layer.
        footprint.AddCustomPad(PcbPad.Create("1").ThroughHole(Mm(0.3)).Build(), bottomShape);
        Assert.Single(footprint.Regions);
    }

    [Fact]
    public void A_shape_linked_to_a_pad_outside_the_footprint_is_not_written()
    {
        var footprint = new PcbComponent { Name = "X" };
        var shape = LShape(0, 0);
        footprint.AddRegion(shape);
        shape.CustomShapeOf = PcbPad.Create("9").Smd(1).Build();
        Assert.Throws<InvalidOperationException>(() => Write(footprint));
    }

    /// <summary>
    /// An onsemi DFN whose drain pad D is a custom pad: a 108-point copper shape whose PADINDEX (3) names the
    /// 1 x 1 mil pad D after the two pads ahead of it. It reads linked and writes back unchanged.
    /// </summary>
    [Fact]
    public void An_Altium_custom_pad_reads_linked_and_writes_back_unchanged()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "TestData",
            "PCB - LEADLESS - DFN - onsemi DFNW 5x6 CASE-507BD.PcbLib");
        var bytes = File.ReadAllBytes(file);
        var library = Read(bytes);
        Assert.Empty(library.Diagnostics);

        var footprint = Only(library);
        var drain = footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == "D");
        var shape = Assert.Single(footprint.GetCustomPadShapes(drain));
        Assert.Equal(3, shape.PadIndex);
        Assert.Equal(1, shape.Layer);
        Assert.Equal(108, shape.Outline.Count);
        Assert.Equal(Coord.FromMils(1), drain.SizeTop.X);
        Assert.All(footprint.Pads.Cast<PcbPad>().Where(p => p != drain), p => Assert.Empty(footprint.GetCustomPadShapes(p)));

        var original = Streams(bytes);
        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        var rewritten = Streams(ms.ToArray());
        Assert.Equal(original.Keys.Order(), rewritten.Keys.Order());
        Assert.All(original, kv => Assert.True(Content(kv.Key, kv.Value).AsSpan().SequenceEqual(Content(kv.Key, rewritten[kv.Key])),
            $"{kv.Key} differs"));

        // The numbered 3D model streams are zlib, whose bytes .NET does not write as Altium does: compare them inflated.
        static byte[] Content(string key, byte[] data)
        {
            if (!key.Contains("/Models/", StringComparison.Ordinal) || !int.TryParse(key.Split('/')[^1], out _)) return data;
            using var inflated = new MemoryStream();
            new System.IO.Compression.ZLibStream(new MemoryStream(data), System.IO.Compression.CompressionMode.Decompress).CopyTo(inflated);
            return inflated.ToArray();
        }
    }

    /// <summary>
    /// Footprints Altium Designer saved with custom pads (kept in the private test data): every PADINDEX names a
    /// 1 x 1 mil pad, and the link survives earlier primitives being removed.
    /// </summary>
    [SkippableFact]
    public void Altium_custom_pads_read_linked_and_keep_their_link_through_edits()
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        var dir = Path.Combine(root, "PrivateTestData", "CustomPads");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.PcbLib") : [];
        Skip.If(files.Length == 0, "Custom pad test data not available");

        foreach (var file in files)
        {
            var library = Read(File.ReadAllBytes(file));
            Assert.Empty(library.Diagnostics);
            foreach (var footprint in library.Components.Cast<PcbComponent>())
            {
                var shapes = footprint.Regions.Cast<PcbRegion>().Where(r => r.PadIndex is not null).ToList();
                Assert.NotEmpty(shapes);
                Assert.All(shapes, s =>
                {
                    Assert.NotNull(s.CustomShapeOf);
                    Assert.Equal(Coord.FromMils(1), s.CustomShapeOf!.SizeTop.X);
                    Assert.Equal(s.CustomShapeOf.Layer == 74 ? s.Layer : s.CustomShapeOf.Layer, s.Layer);
                });

                // Remove the first non-pad primitive ahead of the first custom pad; each shape must still name its pad.
                var expected = shapes.Select(s => (s.CustomShapeOf!.Designator, s.CustomShapeOf.Location)).ToList();
                IPcbComponent edit = footprint;
                if (footprint.Tracks.FirstOrDefault() is { } track) edit.RemoveTrack(track);
                else if (footprint.Arcs.FirstOrDefault() is { } arc) edit.RemoveArc(arc);

                var reread = Read(Write(footprint)).Components.Cast<PcbComponent>().Single(c => c.Name == footprint.Name);
                var actual = reread.Regions.Cast<PcbRegion>().Where(r => r.PadIndex is not null)
                    .Select(s => (s.CustomShapeOf!.Designator, s.CustomShapeOf.Location)).ToList();
                Assert.Equal(expected, actual);
            }
        }
    }
}
