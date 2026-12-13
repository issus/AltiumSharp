using OpenMcdf;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// A library with a <c>DeterministicSeed</c> writes the same bytes every time: every id the writer makes is derived
/// from the seed, and every time stamp is fixed.
/// </summary>
public sealed class DeterministicWriteTests
{
    private static readonly DateTime Zero = DateTime.FromFileTimeUtc(0);

    private static Coord Mm(double mm) => Coord.FromMm(mm);

    // A SOT-23-5 land pattern with its 3D model. No ids are set: the writer makes every one.
    private static PcbLibrary BuildPcbLib(string? seed)
    {
        var library = new PcbLibrary { DeterministicSeed = seed };
        var footprint = new PcbComponent { Name = "SOT-23-5", Description = "SOT-23-5 package" };
        double[] xs = [-0.95, 0, 0.95];
        for (var i = 0; i < 3; i++)
            footprint.AddPad(PcbPad.Create((i + 1).ToString()).At(Mm(xs[i]), Mm(-1.3)).Size(Mm(0.6), Mm(1.1)).Shape(PadShape.RoundedRectangle).Smd(1).Build());
        for (var i = 0; i < 2; i++)
            footprint.AddPad(PcbPad.Create((i + 4).ToString()).At(Mm(i == 0 ? 0.95 : -0.95), Mm(1.3)).Size(Mm(0.6), Mm(1.1)).Shape(PadShape.RoundedRectangle).Smd(1).Build());
        footprint.AddTrack(PcbTrack.Create().From(Mm(-1.5), Mm(0.8)).To(Mm(1.5), Mm(0.8)).Width(Mm(0.15)).Layer(33).Build());
        footprint.AddArc(PcbArc.Create().At(Mm(-1.6), Mm(-1.3)).Radius(Mm(0.1)).Angles(0, 360).Width(Mm(0.2)).Layer(33).Build());

        // An embedded STEP model on a body outlining the package.
        var model = new PcbModel
        {
            Id = "{4A1F0C2B-6E3D-4B8A-9C71-2D5E8F0A3B64}", Name = "SOT-23-5.step", IsEmbedded = true, ModelSource = "FromFile",
            StepData = "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('SOT-23-5'),'2;1');\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;",
        };
        model.RecomputeChecksum();
        library.Models.Add(model);
        footprint.AddComponentBody(PcbComponentBody.Create().OnLayer("MECHANICAL1").ModelId(model.Id)
            .AddPoint(Mm(-1.45), Mm(-0.8)).AddPoint(Mm(1.45), Mm(-0.8)).AddPoint(Mm(1.45), Mm(0.8)).AddPoint(Mm(-1.45), Mm(0.8))
            .OverallHeight(Mm(1.1)).Build());
        library.Add(footprint);
        return library;
    }

    // A five-pin symbol linked to the footprint. The UniqueIDs a schematic primitive is given when it is built are
    // random, so the caller sets them; the writer makes the rest.
    private static SchLibrary BuildSchLib(string? seed)
    {
        var library = new SchLibrary { DeterministicSeed = seed };
        var component = new SchComponent { Name = "LDO", Description = "LDO regulator", UniqueId = "CMPAAAAA" };
        for (var i = 0; i < 5; i++)
        {
            var pin = SchPin.Create((i + 1).ToString()).WithName("P" + i).At(Coord.FromMils(-300), Coord.FromMils(100 * i))
                .Length(Coord.FromMils(200)).Orient(PinOrientation.Left).Electrical(PinElectricalType.Passive).Build();
            pin.UniqueId = "PIN" + (char)('A' + i) + "AAAA";
            component.AddPin(pin);
        }
        component.AddRectangle(new SchRectangle
        {
            Corner1 = new CoordPoint(Coord.FromMils(-100), Coord.FromMils(-100)),
            Corner2 = new CoordPoint(Coord.FromMils(100), Coord.FromMils(500)),
            UniqueId = "RECAAAAA",
        });
        component.AddImplementation(new SchImplementation
        {
            ModelName = "SOT-23-5", ModelType = "PCBLIB", IsCurrent = true, DataFileKinds = { "PCBLib" }, UniqueId = "IMPAAAAA",
        });
        library.Add(component);
        return library;
    }

    private static byte[] Write(PcbLibrary library)
    {
        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    [Fact]
    public void A_seeded_PcbLib_writes_the_same_bytes_every_time()
    {
        var first = Write(BuildPcbLib("SOT-23-5 v1"));
        Assert.Equal(first, Write(BuildPcbLib("SOT-23-5 v1")));

        // The ids come from the seed: another seed gives other ids, in the same places.
        var other = Write(BuildPcbLib("SOT-23-5 v2"));
        Assert.Equal(first.Length, other.Length);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void A_seeded_SchLib_writes_the_same_bytes_every_time()
    {
        var first = Write(BuildSchLib("LDO v1"));
        Assert.Equal(first, Write(BuildSchLib("LDO v1")));
        Assert.NotEqual(first, Write(BuildSchLib("LDO v2")));
    }

    [Fact]
    public void Unseeded_libraries_still_get_random_ids_and_the_time()
    {
        Assert.NotEqual(Write(BuildPcbLib(null)), Write(BuildPcbLib(null)));
        Assert.NotEqual(Write(BuildSchLib(null)), Write(BuildSchLib(null)));
        Assert.NotEqual(Zero, Entries(Write(BuildSchLib(null)))["/LDO"].Created);
    }

    [Fact]
    public async Task A_seeded_PcbLib_is_the_same_written_to_a_file_or_a_stream()
    {
        // Altium records the path a library is saved to; a seeded library leaves it out.
        var path = Path.Combine(Path.GetTempPath(), $"deterministic-{Guid.NewGuid():N}.PcbLib");
        try
        {
            await new PcbLibWriter().WriteAsync(BuildPcbLib("x"), path);
            Assert.Equal(Write(BuildPcbLib("x")), await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_seeded_PcbLib_has_zero_times_and_unique_ids_and_reads_back()
    {
        var bytes = Write(BuildPcbLib("s"));
        Assert.All(Entries(bytes), e =>
        {
            Assert.Equal(Zero, e.Value.Created);
            Assert.Equal(Zero, e.Value.Modified);
        });

        var library = (PcbLibrary)new PcbLibReader().Read(new MemoryStream(bytes));
        Assert.Empty(library.Diagnostics);
        var footprint = library.Components.Cast<PcbComponent>().Single();
        Assert.Equal(5, footprint.Pads.Count);
        var guids = footprint.PrimitiveGuids.Select(g => g.Guid).ToList();
        Assert.Equal(1 + footprint.PrimitivesInOrder.Count, guids.Count);
        Assert.Equal(guids.Count, guids.Distinct().Count());
        Assert.All(guids, g => Assert.Equal(5, g.Version));
        var padIds = footprint.Pads.Cast<PcbPad>().Select(p => p.UniqueId).ToList();
        Assert.All(padIds, id => Assert.Matches("^[A-Z]{8}$", id));
        Assert.Equal(padIds.Count, padIds.Distinct().Count());

        // Saved again with the same seed, what was read writes the same bytes.
        library.DeterministicSeed = "s";
        Assert.Equal(bytes, Write(library));
    }

    [Fact]
    public void A_seeded_SchLib_has_zero_times_and_reads_back()
    {
        var bytes = Write(BuildSchLib("s"));
        var entries = Entries(bytes);
        Assert.All(entries, e =>
        {
            Assert.Equal(Zero, e.Value.Created);
            Assert.Equal(Zero, e.Value.Modified);
        });
        Assert.Equal(5, entries["/LDO"].Clsid.Version);

        var library = (SchLibrary)new SchLibReader().Read(new MemoryStream(bytes));
        Assert.Empty(library.Diagnostics);
        Assert.Equal(5, library.Components.Cast<SchComponent>().Single().Pins.Count);

        // What was read writes the same bytes each time it is saved with a seed. (Not quite the bytes it was read
        // from: an implementation read back gains an empty ModelDatafileEntity0, seed or not.)
        library.DeterministicSeed = "s";
        var rewritten = Write(library);
        Assert.Equal(rewritten, Write(library));
        Assert.All(Entries(rewritten), e => Assert.Equal(Zero, e.Value.Created));
    }

    private sealed record Entry(Guid Clsid, DateTime Created, DateTime Modified);

    // Every storage of a compound file, the root ("/") included, with its class id and times.
    private static Dictionary<string, Entry> Entries(byte[] file)
    {
        var result = new Dictionary<string, Entry>();
        using var root = RootStorage.Open(new MemoryStream(file));
        result["/"] = new Entry(root.CLSID, root.CreationTime, root.ModifiedTime);
        Walk(root, "");
        return result;

        void Walk(Storage storage, string path)
        {
            foreach (var info in storage.EnumerateEntries().Where(e => e.Type == EntryType.Storage).ToList())
            {
                var child = storage.OpenStorage(info.Name);
                result[path + "/" + info.Name] = new Entry(child.CLSID, child.CreationTime, child.ModifiedTime);
                Walk(child, path + "/" + info.Name);
            }
        }
    }
}
