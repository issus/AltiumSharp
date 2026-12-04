using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// A footprint library built entirely in code must be written the way Altium Designer writes a library it
/// created: the same storages, the same library header, the same primitive records with the same default
/// properties, and the same identity tables. The expected bytes below come from libraries Altium Designer
/// (Develop 26.8) created and saved; only random GUIDs and short ids (and the text bounding-box cache, which
/// Altium recomputes on load) are masked when comparing.
/// </summary>
public sealed partial class PcbLibAuthoringTests
{
    [GeneratedRegex("^[A-Z]{8}$")]
    private static partial Regex ShortIdPattern();

    private static byte[] Write(PcbLibrary library)
    {
        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static PcbLibrary Read(byte[] file) => (PcbLibrary)new PcbLibReader().Read(new MemoryStream(file));

    private static Dictionary<string, byte[]> Streams(byte[] file)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        var streams = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        McdfTestExtensions.CollectStreams(root, string.Empty, streams);
        return streams;
    }

    // A length-prefixed C-string parameter stream as text.
    private static string ParamText(byte[] data) =>
        Encoding.Latin1.GetString(data, 4, BitConverter.ToInt32(data, 0)).TrimEnd('\0');

    private static CoordPoint P(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

    // The file with one stream's content replaced ("SectionKeys", or "<storage>/<stream>").
    private static byte[] WithStream(byte[] file, string path, byte[] data)
    {
        var ms = new MemoryStream();
        ms.Write(file);
        using (var root = RootStorage.Open(ms, StorageModeFlags.LeaveOpen))
        {
            var parts = path.Split('/');
            Storage storage = root;
            foreach (var part in parts[..^1]) storage = storage.OpenStorage(part);
            using var stream = storage.OpenStream(parts[^1]);
            stream.SetLength(0);
            stream.Write(data);
            stream.Flush();
            root.Flush();
        }
        return ms.ToArray();
    }

    // A length-prefixed, NUL-terminated parameter stream.
    private static byte[] ParamBlock(byte[] text) => [.. BitConverter.GetBytes(text.Length + 1), .. text, 0];

    private static PcbLibrary Library(params PcbComponent[] components)
    {
        var library = (PcbLibrary)AltiumLibrary.CreatePcbLib();
        foreach (var component in components) library.Add(component);
        return library;
    }

    private static PcbComponent Footprint(string name, Action<PcbComponent>? build = null)
    {
        var component = new PcbComponent { Name = name };
        build?.Invoke(component);
        return component;
    }

    [Fact]
    public void NewLibrary_HasTheStoragesAltiumWrites()
    {
        var file = Write(Library(Footprint("D_PAD", c => c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" }))));

        var streams = Streams(file);

        Assert.Equal(
            [
                "D_PAD/Data", "D_PAD/Header", "D_PAD/Parameters", "D_PAD/PrimitiveGuids/Data", "D_PAD/PrimitiveGuids/Header",
                "D_PAD/UniqueIDPrimitiveInformation/Data", "D_PAD/UniqueIDPrimitiveInformation/Header", "D_PAD/WideStrings",
                "FileHeader", "FileVersionInfo/Data", "FileVersionInfo/Header",
                "Library/ComponentParamsTOC/Data", "Library/ComponentParamsTOC/Header", "Library/Data", "Library/EmbeddedFonts",
                "Library/Header", "Library/LayerKindMapping/Data", "Library/LayerKindMapping/Header", "Library/Models/Data",
                "Library/Models/Header", "Library/ModelsNoEmbed/Data", "Library/ModelsNoEmbed/Header",
                "Library/PadViaLibrary/Data", "Library/PadViaLibrary/Header", "Library/Textures/Data", "Library/Textures/Header",
            ],
            streams.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new byte[4], streams["Library/EmbeddedFonts"]);
        using var blank = typeof(PcbLibrary).Assembly.GetManifestResourceStream("OriginalCircuit.Altium.Templates.Blank.PcbLib")!;
        using var blankCopy = new MemoryStream();
        blank.CopyTo(blankCopy);
        var blankStreams = Streams(blankCopy.ToArray());
        foreach (var name in new[] { "FileVersionInfo/Data", "FileVersionInfo/Header", "Library/LayerKindMapping/Data", "Library/Textures/Data", "Library/ModelsNoEmbed/Data" })
            Assert.Equal(blankStreams[name], streams[name]);
    }

    // Footprints built as Altium Designer's own script built them, and the footprint's Data stream it saved.
    // Region and body outlines carry the five placeholder vertices Altium's object factory starts a contour with.
    public static TheoryData<string> DefaultFootprints =>
        ["D_PAD", "D_SMDPAD", "D_TRACK", "D_ARC", "D_FILL", "D_TEXT", "D_VIA", "D_REGION", "D_BODY", "D_EMPTY"];

    private static readonly CoordPoint[] FactoryOutline =
        [P(0, 0), P(0, 0), P(10, 0), P(10, 10), P(0, 10), P(0, 0), P(100, 0), P(100, 50), P(0, 50)];

    private static PcbComponent DefaultFootprint(string name) => Footprint(name, c =>
    {
        switch (name)
        {
            case "D_PAD": c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" }); break;
            case "D_SMDPAD": c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1", Layer = 1, HoleSize = Coord.FromMils(0) }); break;
            case "D_TRACK": c.AddTrack(new PcbTrack { Start = P(0, 0), End = P(100, 0), Layer = 33 }); break;
            case "D_ARC": c.AddArc(new PcbArc { Center = P(0, 0), Radius = Coord.FromMils(50), Layer = 33 }); break;
            case "D_FILL": c.AddFill(new PcbFill { Corner1 = P(0, 0), Corner2 = P(100, 50), Layer = 1 }); break;
            case "D_TEXT": c.AddText(new PcbText { Location = P(0, 0), Text = "Text", Layer = 33 }); break;
            case "D_VIA": c.AddVia(new PcbVia { Location = P(0, 0) }); break;
            case "D_REGION":
                var region = new PcbRegion { Layer = 1 };
                region.SetOutline(FactoryOutline);
                c.AddRegion(region);
                break;
            case "D_BODY":
                var body = new PcbComponentBody();
                body.SetOutline(FactoryOutline);
                c.AddComponentBody(body);
                break;
        }
    });

    // Altium's bytes, with the masked ranges (GUIDs; the text bounding-box cache) zeroed.
    private static readonly Dictionary<string, (string Hex, (int Start, int Length)[] Masks)> AltiumFootprintData = new()
    {
        ["D_PAD"] = ("0600000005445f50414402020000000131010000000005000000047c267c300100000000ca0000004a0c00ffffffffffffffffffff0000000000000000c0270900c0270900c0270900c0270900c0270900c0270900e093040001010100000000000000000100000000000000a08601000400a0860100400d0300400d0300000000000000000000000000000000010100000000000000000000000f0003010000000000000000000000000000000000000000000000000000000000000000000000000000000000000000ffffff7fffffff7f00011a000000000000000000000001010000000000000000000000000000000000000000", [(166, 32)]),
        ["D_SMDPAD"] = ("0900000008445f534d4450414402020000000131010000000005000000047c267c300100000000ca000000010c00ffffffffffffffffffff0000000000000000c0270900c0270900c0270900c0270900c0270900c02709000000000001010100000000000000000100000000000000a08601000400a0860100400d0300400d030000000000000000000000000000000001010000000000000000000000010000010000000000000000000000000000000000000000000000000000000000000000000000000000000000000000ffffff7fffffff7f00011a000000000000000000000001030000000000000000000000000000000000000000", [(169, 32)]),
        ["D_TRACK"] = ("0800000007445f545241434b0431000000210c00ffffffffffffffffffff000000000000000040420f0000000000a086010000000000000000000600030100000000", []),
        ["D_ARC"] = ("0600000005445f415243013c000000210c00ffffffffffffffffffff000000000000000020a1070000000000000000000000000000e07040a0860100000000000000000600030100000000", []),
        ["D_FILL"] = ("0700000006445f46494c4c0632000000010c00ffffffffffffffffffff000000000000000040420f0020a10700000000000000000000000000000100000100000000", []),
        ["D_TEXT"] = ("0700000006445f5445585405fc000000210c00ffffffffffffffffffff0000000000000000c02709000100000000000000000000a086010000000000000041007200690061006c00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000300000000a037a000200b2000400d0300400d0300000000000001010041007200690061006c00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000010600030100000000008000000080000000000000000000000000050000000454657874", [(140, 8)]),
        ["D_VIA"] = ("0600000005445f56494103410100004a0c00ffffffffffffffffffff000000000000000020a10700c0450400012000a08601000400a0860100400d0300400d03000000000000000000000000000000000001000000000000000020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a1070020a107000f00030100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000002a000000000000000000000000000000000000000000000000000000000000000000000000ffffff7fffffff7f00000000001e00000009000000000000000000000001", [(274, 32)]),
        ["D_REGION"] = ("0900000008445f524547494f4e0b1c010000010c00ffffffffffffffffffff00000000007200000056375f4c415945523d544f507c4e414d453d207c4b494e443d307c535542504f4c59494e4445583d2d317c554e494f4e494e4445583d307c4152435245534f4c5554494f4e3d302e356d696c7c4953534841504542415345443d46414c53457c4341564954594845494748543d306d696c0009000000000000000000000000000000000000000000000000000000000000000000000000000000006af840000000000000000000000000006af84000000000006af840000000000000000000000000006af840000000000000000000000000000000000000000080842e4100000000000000000000000080842e410000000080841e4100000000000000000000000080841e41", []),
        ["D_BODY"] = ("0700000006445f424f44590c23020000390c00ffffffffffffffffffff00000000007901000056375f4c415945523d4d454348414e4943414c317c4e414d453d207c4b494e443d307c535542504f4c59494e4445583d2d317c554e494f4e494e4445583d307c4152435245534f4c5554494f4e3d302e356d696c7c4953534841504542415345443d46414c53457c4341564954594845494748543d306d696c7c5354414e444f46464845494748543d306d696c7c4f564552414c4c4845494748543d31306d696c7c424f445950524f4a454354494f4e3d307c4152435245534f4c5554494f4e3d302e356d696c7c424f4459434f4c4f5233443d383432313530347c424f44594f50414349545933443d312e3030307c4944454e5449464945523d7c544558545552453d7c5445585455524543454e544552583d306d696c7c5445585455524543454e544552593d306d696c7c5445585455524553495a45583d306d696c7c5445585455524553495a45593d306d696c7c54455854555245524f544154494f4e3d20302e3030303030303030303030303030452b303030300009000000000000000000000000000000000000000000000000000000000000000000000000000000006af840000000000000000000000000006af84000000000006af840000000000000000000000000006af840000000000000000000000000000000000000000080842e4100000000000000000000000080842e410000000080841e4100000000000000000000000080841e41", []),
        ["D_EMPTY"] = ("0800000007445f454d505459", []),
    };

    [Theory]
    [MemberData(nameof(DefaultFootprints))]
    public void DefaultPrimitive_IsWrittenAsAltiumWritesIt(string name)
    {
        var streams = Streams(Write(Library(DefaultFootprint(name))));

        var (hex, masks) = AltiumFootprintData[name];
        var data = streams[name + "/Data"];
        foreach (var (start, length) in masks) Array.Clear(data, start, length);
        Assert.Equal(hex, Convert.ToHexStringLower(data));

        Assert.Equal($"|PATTERN={name}|HEIGHT=0mil|DESCRIPTION=|ITEMGUID=|REVISIONGUID=", ParamText(streams[name + "/Parameters"]));
        Assert.Equal(name == "D_EMPTY" ? 0 : 1, BitConverter.ToInt32(streams[name + "/Header"]));
        Assert.Equal(name == "D_TEXT" ? "|ENCODEDTEXT0=84,101,120,116" : string.Empty, ParamText(streams[name + "/WideStrings"]));
    }

    [Fact]
    public async Task LibraryHeader_IsAltiumsBlankLibraryHeaderFilledInOnSave()
    {
        var library = Library(Footprint("TH", c => c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" })));
        var path = Path.Combine(Path.GetTempPath(), $"PcbLibAuthoring_{Guid.NewGuid():N}.PcbLib");
        try
        {
            await library.SaveAsync(path);
            var header = Read(File.ReadAllBytes(path)).LibraryParametersOrdered!;
            var template = BlankTemplateHeader();

            Assert.Equal(template.Select(kv => kv.Key), header.Select(kv => kv.Key));
            string Value(string key) => header.First(kv => kv.Key == key).Value.TrimEnd('\r');
            Assert.Equal(path, Value("FILENAME"));
            Assert.Equal(DateTime.Now.ToString("d", CultureInfo.CurrentCulture), Value("DATE"));

            // A multi-layer pad uses the multi-layer and both outer copper layers; nothing else is flagged.
            var used = new List<string>();
            foreach (var (key, value) in header)
            {
                if (!key.StartsWith("V9_STACK_LAYER", StringComparison.Ordinal) || !key.EndsWith("_USEDBYPRIMS", StringComparison.Ordinal)) continue;
                if (value.TrimEnd('\r') == "TRUE") used.Add(Value(key[..^"USEDBYPRIMS".Length] + "NAME"));
            }
            Assert.Equal(["Top Layer", "Bottom Layer"], used);
            Assert.Equal("TRUE", header.Where(kv => kv.Key.StartsWith("V9_CACHE_LAYER", StringComparison.Ordinal) && kv.Key.EndsWith("_NAME", StringComparison.Ordinal))
                .Where(kv => kv.Value.TrimEnd('\r') == "Multi-Layer")
                .Select(kv => Value(kv.Key[..^"NAME".Length] + "USEDBYPRIMS")).Single());

            // Every GUID in the header is the library's own, and stays the same when the library is saved again.
            var guid = new Regex(@"\{[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\}");
            var templateGuids = template.SelectMany(kv => guid.Matches(kv.Value).Select(m => m.Value)).ToHashSet();
            var guids = header.SelectMany(kv => guid.Matches(kv.Value).Select(m => m.Value)).ToList();
            Assert.True(templateGuids.Count > 50);
            Assert.Equal(templateGuids.Count, guids.Distinct().Count());
            Assert.DoesNotContain(guids, templateGuids.Contains);
            var again = Read(Write(library)).LibraryParametersOrdered!;
            Assert.Equal(guids, again.SelectMany(kv => guid.Matches(kv.Value).Select(m => m.Value)));
            Assert.Equal(string.Empty, again.First(kv => kv.Key == "FILENAME").Value);   // a stream has no path
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<KeyValuePair<string, string>> BlankTemplateHeader()
    {
        using var stream = typeof(PcbLibrary).Assembly.GetManifestResourceStream("OriginalCircuit.Altium.Templates.Blank.PcbLib")!;
        return ((PcbLibrary)new PcbLibReader().Read(stream)).LibraryParametersOrdered!;
    }

    [Fact]
    public void IdentityTables_AreCreatedForAFootprintBuiltInCode()
    {
        var footprint = Footprint("F", c =>
        {
            c.AddTrack(new PcbTrack { Start = P(0, 0), End = P(100, 0), Layer = 33 });
            c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" });
            c.AddArc(new PcbArc { Center = P(0, 0), Radius = Coord.FromMils(50), Layer = 33 });
            c.AddPad(new PcbPad { Location = P(100, 0), Designator = "2" });
        });

        var read = (PcbComponent)Read(Write(Library(footprint))).Components[0];

        Assert.Equal([(85u, 0u), (4u, 0u), (2u, 1u), (1u, 2u), (2u, 3u)], read.PrimitiveGuids.Select(g => (g.TypeId, g.Index)));
        Assert.Equal(5, read.PrimitiveGuids.Select(g => g.Guid).Where(g => g != Guid.Empty).Distinct().Count());
        Assert.Equal([1, 3], read.PrimitiveUniqueIds.Select(u => u.PrimitiveIndex));
        Assert.All(read.PrimitiveUniqueIds, u => Assert.Equal("Pad", u.ObjectId));
        Assert.All(read.Pads, p => Assert.Matches(ShortIdPattern(), ((PcbPad)p).UniqueId));
        Assert.Equal(read.Pads.Select(p => ((PcbPad)p).UniqueId), read.PrimitiveUniqueIds.Select(u => u.UniqueId));
    }

    [Fact]
    public void IdentityTables_FollowEditsToAReadFootprint()
    {
        var first = Read(Write(Library(Footprint("F", c =>
        {
            c.AddTrack(new PcbTrack { Start = P(0, 0), End = P(100, 0), Layer = 33 });
            c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" });
            c.AddArc(new PcbArc { Center = P(0, 0), Radius = Coord.FromMils(50), Layer = 33 });
            c.AddPad(new PcbPad { Location = P(100, 0), Designator = "2" });
        }))));
        var footprint = (PcbComponent)first.Components[0];
        var padGuids = footprint.PrimitiveGuids.Where(g => g.TypeId == 2).Select(g => g.Guid).ToList();
        var padIds = footprint.Pads.Select(p => ((PcbPad)p).UniqueId).ToList();

        ((IPcbComponent)footprint).RemoveTrack(footprint.Tracks[0]);
        footprint.AddVia(new PcbVia { Location = P(50, 50) });
        var read = (PcbComponent)Read(Write(first)).Components[0];

        Assert.Equal([(85u, 0u), (2u, 0u), (1u, 1u), (2u, 2u), (3u, 3u)], read.PrimitiveGuids.Select(g => (g.TypeId, g.Index)));
        Assert.Equal(padGuids, read.PrimitiveGuids.Where(g => g.TypeId == 2).Select(g => g.Guid));
        Assert.Equal([0, 2], read.PrimitiveUniqueIds.Select(u => u.PrimitiveIndex));
        Assert.Equal(padIds, read.PrimitiveUniqueIds.Select(u => u.UniqueId));
    }

    [Fact]
    public void Primitives_KeepTheOrderTheyWereAddedIn()
    {
        var footprint = Footprint("F", c =>
        {
            c.AddTrack(new PcbTrack { Start = P(0, 0), End = P(100, 0), Layer = 33 });
            c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" });
            c.AddText(new PcbText { Location = P(0, 100), Text = ".Designator", Layer = 33 });
            c.AddTrack(new PcbTrack { Start = P(0, 0), End = P(0, 100), Layer = 33 });
            c.AddPad(new PcbPad { Location = P(100, 0), Designator = "2" });
        });

        var file = Write(Library(footprint));
        var read = (PcbComponent)Read(file).Components[0];

        Assert.Equal(
            [typeof(PcbTrack), typeof(PcbPad), typeof(PcbText), typeof(PcbTrack), typeof(PcbPad)],
            read.PrimitivesInOrder.Select(p => p.GetType()));
        Assert.Equal(Streams(file)["F/Data"], Streams(Write(Read(file)))["F/Data"]);
    }

    [Fact]
    public void PadsAndVias_ShareTheirLibrarysIdentityGuid()
    {
        PcbLibrary Make() => Library(
            Footprint("A", c => { c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" }); c.AddVia(new PcbVia { Location = P(50, 0) }); }),
            Footprint("B", c => c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1", Layer = 1, HoleSize = Coord.FromMils(0) })));

        var first = Read(Write(Make())).Components.Cast<PcbComponent>().ToList();
        var guids = first.SelectMany(c => c.Pads.Select(p => ((PcbPad)p).IdentityGuidB).Concat(c.Vias.Select(v => ((PcbVia)v).IdentityGuidB))).ToList();
        var other = ((PcbPad)Read(Write(Make())).Components[0].Pads[0]).IdentityGuidB;

        Assert.Equal(3, guids.Count);
        Assert.Single(guids.Distinct());
        Assert.NotEqual(Guid.Empty, guids[0]);
        Assert.NotEqual(guids[0], other);
    }

    [Fact]
    public void PadsAndVias_WithTheSameStack_ShareOneIdentityGuidAcrossTheLibrary()
    {
        // As Altium Designer writes them: same-stack through-hole pads in both footprints (one rotated) share a
        // GUID, a larger pad has its own, the SMD pads share another, and the vias another.
        PcbPad Th(double x, string designator, double size = 60) => new()
        {
            Location = P(x, 0), Designator = designator, HoleSize = Coord.FromMils(30),
            SizeTop = new CoordPoint(Coord.FromMils(size), Coord.FromMils(size)),
        };
        PcbPad Smd(double x, string designator) => new()
        {
            Location = P(x, 200), Designator = designator, Layer = 1, HoleSize = Coord.FromMils(0),
            SizeTop = new CoordPoint(Coord.FromMils(40), Coord.FromMils(20)), ShapeTop = PadShape.Rectangular,
        };
        var preset = Guid.NewGuid();
        var library = Library(
            Footprint("F1", c =>
            {
                c.AddPad(Th(0, "1"));
                c.AddPad(Th(100, "2"));
                var rotated = Th(200, "3");
                rotated.Rotation = 90;
                c.AddPad(rotated);
                c.AddPad(Th(300, "4", size: 70));
                c.AddPad(Smd(0, "5"));
                c.AddVia(new PcbVia { Location = P(0, 400) });
            }),
            Footprint("F2", c =>
            {
                c.AddPad(Th(0, "1"));
                c.AddPad(Smd(0, "2"));
                c.AddVia(new PcbVia { Location = P(100, 400) });
                c.AddPad(new PcbPad { Location = P(500, 0), Designator = "3", IdentityGuid = preset });
            }));

        List<Guid> Guids(PcbLibrary lib) => lib.Components.Cast<PcbComponent>()
            .SelectMany(c => c.Pads.Cast<PcbPad>().Select(p => p.IdentityGuid).Concat(c.Vias.Cast<PcbVia>().Select(v => v.IdentityGuid)))
            .ToList();
        var guids = Guids(Read(Write(library)));

        // F1: pads 1-5, via; F2: pads 1, 2, 3, via.
        var (th, big, smd, via) = (guids[0], guids[3], guids[4], guids[5]);
        Assert.Equal([th, th, th, big, smd, via, th, smd, preset, via], guids);
        Assert.Equal(5, guids.Distinct().Count());
        Assert.Equal(guids, Guids(Read(Write(library))));
    }

    [Fact]
    public void RoundedRectanglePad_IsWrittenAsAltiumWritesIt()
    {
        var footprint = Footprint("SOIC", c =>
        {
            c.AddPad(PcbPad.Create("1").At(Coord.FromMils(-105), Coord.FromMils(75)).Size(Coord.FromMils(65), Coord.FromMils(24))
                .Shape(PadShape.Rectangular).Smd().Build());
            c.AddPad(PcbPad.Create("2").At(Coord.FromMils(-105), Coord.FromMils(25)).Size(Coord.FromMils(65), Coord.FromMils(24))
                .Shape(PadShape.RoundedRectangle).CornerRadius(25).Smd().Build());
        });

        var pads = Read(Write(Library(footprint))).Components[0].Pads.Cast<PcbPad>().ToList();

        Assert.False(pads[0].HasSizeShapeBlock);
        var pad = pads[1];
        Assert.True(pad.HasSizeShapeBlock);
        Assert.Equal(PadShape.RoundedRectangle, pad.ShapeTop);
        Assert.Equal(25, pad.CornerRadiusPercentage);
        Assert.Equal(((byte)1, (byte)1, (byte)1), pad.MainBlockBaseShapes);
        Assert.Equal(1, pad.HasRoundedRectByte);
        Assert.All(pad.PerLayerShapes, s => Assert.Equal(9, s));
        Assert.All(pad.PerLayerCornerRadii, r => Assert.Equal(25, r));
        Assert.All(pad.InternalLayerShapes, s => Assert.Equal(1, s));
        Assert.All(pad.LayerXSizes, x => Assert.Equal(650000, x));
        Assert.All(pad.LayerYSizes, y => Assert.Equal(240000, y));
        var entry = Assert.Single(pad.FullStackEntries);
        Assert.Equal((4, 0, 128, 1, 9, 650000, 240000, 25, 0),
            (entry.LayerCode, entry.Flag1, entry.Flag2, entry.Flag3, entry.Flag4, entry.SizeX, entry.SizeY, entry.CornerPercent, entry.Trailing));
    }

    [Fact]
    public void SlottedPad_IsWrittenAsAltiumWritesIt()
    {
        var footprint = Footprint("SLOT", c => c.AddPad(new PcbPad
        {
            Designator = "1",
            Location = P(0, 0),
            SizeTop = new CoordPoint(Coord.FromMils(120), Coord.FromMils(60)),
            HoleType = PadHoleType.Slot,
            HoleSize = Coord.FromMils(30),
            HoleSlotLength = Coord.FromMils(90).ToRaw(),
        }));

        var pad = (PcbPad)Read(Write(Library(footprint))).Components[0].Pads[0];

        Assert.True(pad.HasSizeShapeBlock);
        Assert.Equal(PadHoleType.Slot, pad.HoleType);
        Assert.Equal(900000, pad.HoleSlotLength);
        Assert.Equal(PadShape.Round, pad.ShapeTop);
        Assert.Equal(0, pad.HasRoundedRectByte);
        Assert.All(pad.PerLayerShapes, s => Assert.Equal(1, s));
        Assert.All(pad.PerLayerCornerRadii, r => Assert.Equal(0, r));
        var entry = Assert.Single(pad.FullStackEntries);
        Assert.Equal((4, 0, 128, 1, 1, 1200000, 600000, 50, 0),
            (entry.LayerCode, entry.Flag1, entry.Flag2, entry.Flag3, entry.Flag4, entry.SizeX, entry.SizeY, entry.CornerPercent, entry.Trailing));
    }

    [Fact]
    public void Toc_ListsEachFootprintWithItsHeightInMils()
    {
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var file = Write(Library(
                Footprint("SOIC", c => { c.Description = "SOIC, 8 pins"; c.Height = Coord.FromMils(68.9); c.AddPad(new PcbPad { Designator = "1" }); }),
                Footprint("HDR", c => c.Description = "Header")));

            Assert.Equal(
                "Name=SOIC|Pad Count=1|Height=68.9|Description=SOIC, 8 pins\r\nName=HDR|Pad Count=0|Height=0|Description=Header\r\n",
                ParamText(Streams(file)["Library/ComponentParamsTOC/Data"]));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void Toc_NonAsciiText_IsWrappedAsAltiumWrapsIt()
    {
        // As Altium Designer writes it: only the LAST footprint's values are checked for non-ASCII text.
        var wrapped = Write(Library(Footprint("A", c => c.Description = "5Ω"), Footprint("BB", c => c.Description = "40°C")));
        var plainLast = Write(Library(Footprint("A", c => c.Description = "5Ω"), Footprint("BB", c => c.Description = "plain")));

        Assert.Equal(
            "|UNICODE=EXISTSName=A|Pad Count=0|Height=0|Description=5O\r\nName=BB|Pad Count=0|Height=0|Description=40°C\r\n" +
            "|UNICODE__DESCRIPTION=52,48,176,67|UNICODE=EXISTS",
            ParamText(Streams(wrapped)["Library/ComponentParamsTOC/Data"]));
        Assert.Equal(
            "Name=A|Pad Count=0|Height=0|Description=5O\r\nName=BB|Pad Count=0|Height=0|Description=plain\r\n",
            ParamText(Streams(plainLast)["Library/ComponentParamsTOC/Data"]));
        Assert.Equal(["5O", "40°C"], Read(wrapped).ComponentParamsToc.Select(e => e.Description));
        Assert.Equal(Streams(wrapped)["Library/ComponentParamsTOC/Data"], Streams(Write(Read(wrapped)))["Library/ComponentParamsTOC/Data"]);
    }

    [Fact]
    public void FootprintDescription_NonAscii_IsWrittenAsAltiumWritesItAndReadBack()
    {
        var file = Write(Library(Footprint("OHM", c => c.Description = "10kΩ resistor ±5%")));

        Assert.Equal(
            "|UNICODE=EXISTS|PATTERN=OHM|HEIGHT=0mil|DESCRIPTION=10kO resistor ±5%|ITEMGUID=|REVISIONGUID=" +
            "|UNICODE__DESCRIPTION=49,48,107,937,32,114,101,115,105,115,116,111,114,32,177,53,37|UNICODE=EXISTS",
            ParamText(Streams(file)["OHM/Parameters"]));
        var read = Read(file).Components[0];
        Assert.Equal("10kΩ resistor ±5%", read.Description);
        Assert.Null(((PcbComponent)read).AdditionalParameters);
    }

    [Fact]
    public void FootprintHeight_ReadsBackToTheSameUnit()
    {
        // "80.7087mil" is 807086.9999… units in floating point; it must not be read one unit short.
        var file = Write(Library(Footprint("H", c => c.Height = Coord.FromRaw(807087))));

        Assert.Contains("|HEIGHT=80.7087mil|", ParamText(Streams(file)["H/Parameters"]), StringComparison.Ordinal);
        Assert.Equal(807087, Read(file).Components[0].Height.ToRaw());
    }

    [Fact]
    public void ModelName_NonAscii_IsWrittenAsAltiumWritesItAndReadBack()
    {
        var library = Library(Footprint("M"));
        library.Models.Add(new PcbModel { Id = "{4DDF7640-EA39-4097-AED8-1BAA9910C481}", Name = "Würth 691322110002.step", StepData = "ISO-10303-21;" });

        var file = Write(library);
        var text = ParamText(Streams(file)["Library/Models/Data"]);

        Assert.StartsWith("|UNICODE=EXISTSEMBED=TRUE|MODELSOURCE=Undefined|", text, StringComparison.Ordinal);
        Assert.EndsWith("|NAME=Würth 691322110002.step|UNICODE__NAME=87,252,114,116,104,32,54,57,49,51,50,50,49,49,48,48,48,50,46,115,116,101,112|UNICODE=EXISTS", text, StringComparison.Ordinal);
        var model = Assert.Single(Read(file).Models);
        Assert.True(model.IsEmbedded);
        Assert.Equal("Würth 691322110002.step", model.Name);
    }

    [Fact]
    public void PadRecordLengthByte_FollowsTheRecordLength()
    {
        // Offset 172 of a pad's main record holds the record length past offset 176 (202 → 26, 185 → 9).
        var pad = new PcbPad { Location = P(0, 0), Designator = "1", Sr5Length = 185 };
        var file = Write(Library(Footprint("P", c => c.AddPad(pad))));

        var read = (PcbPad)Read(file).Components[0].Pads[0];
        Assert.Equal(185, read.Sr5Length);
        var data = Streams(file)["P/Data"];
        var mainBlock = Encoding.Latin1.GetString(data).IndexOf("¹\u0000\u0000\u0000", StringComparison.Ordinal) + 4;
        Assert.Equal(9, data[mainBlock + 172]);
    }

    [Fact]
    public void ViaReservedBytes_RoundTrip()
    {
        var via = new PcbVia { Location = P(0, 0), ReservedByte241 = 1, ReservedByte304 = 0x17 };

        var read = (PcbVia)Read(Write(Library(Footprint("V", c => c.AddVia(via))))).Components[0].Vias[0];

        Assert.Equal(1, read.ReservedByte241);
        Assert.Equal(0x17, read.ReservedByte304);
    }

    [Fact]
    public void SectionKeys_InTheOlderNulTerminatedForm_AreReadAndKept()
    {
        // A name too long for a storage gets a SectionKeys entry. Some older libraries store its lib-ref
        // uppercased, as NUL-terminated characters with no length byte.
        const string name = "CAP ALSMD ELEC 8.3MM H6.5MM LeadSpanMax10MM";
        var file = Write(Library(Footprint(name, c => c.AddPad(new PcbPad { Location = P(0, 0), Designator = "1" }))));
        var current = Streams(file)["SectionKeys"];
        var sectionKey = current[(8 + BitConverter.ToInt32(current, 4))..];
        var libRef = Encoding.Latin1.GetBytes(name.ToUpperInvariant());
        byte[] older = [.. BitConverter.GetBytes(1), .. BitConverter.GetBytes(libRef.Length + 1), .. libRef, 0, .. sectionKey];

        var read = Read(WithStream(file, "SectionKeys", older));

        var footprint = Assert.Single(read.Components);
        Assert.Equal(name, footprint.Name);
        Assert.Single(footprint.Pads);
        Assert.Equal(older, Streams(Write(read))["SectionKeys"]);
    }

    [Fact]
    public void FootprintName_InTheOlderUtf8Form_IsReadAndKept()
    {
        // Older libraries give a name with non-ANSI characters as a %UTF8%PATTERN key holding its UTF-8 bytes,
        // then (after empty segments) the ANSI PATTERN, with no UNICODE=EXISTS wrapping.
        const string name = "TDK ICS‐40740";
        var file = Write(Library(Footprint(name, c => c.Description = "Microphone")));
        var older = ParamBlock([
            .. Encoding.Latin1.GetBytes("|%UTF8%PATTERN="), .. Encoding.UTF8.GetBytes(name),
            .. Encoding.Latin1.GetBytes("|||PATTERN=TDK ICS-40740|HEIGHT=0mil|DESCRIPTION=Microphone|ITEMGUID=|REVISIONGUID="),
        ]);

        var read = Read(WithStream(file, name + "/Parameters", older));

        var footprint = Assert.Single(read.Components);
        Assert.Equal(name, footprint.Name);
        Assert.Equal("Microphone", footprint.Description);
        Assert.Equal(older, Streams(Write(read))[name + "/Parameters"]);
    }
}
