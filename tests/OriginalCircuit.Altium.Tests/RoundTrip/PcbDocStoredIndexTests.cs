using System.Text;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// The storages of a board that name its vias, pads, 3D bodies and DRC markers' objects by their position in a list
/// follow the board when parts, pads and vias are added and removed. Altium draws a board's vias from one of them
/// (ViaInstancing): left as read, it put one part's vias on another, which Altium then showed as a huge component.
/// </summary>
public sealed class PcbDocStoredIndexTests
{
    private static Coord Mm(double v) => Coord.FromMm(v);

    private static byte[] Write(PcbDocument board)
    {
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        return ms.ToArray();
    }

    private static PcbDocument Read(byte[] bytes) => new PcbDocReader().Read(new MemoryStream(bytes));

    // Three parts 20 mm apart, each with a pad, a body and a via under it, and a loose via; with the via storage of a
    // board Altium saved, here still without groups.
    private static PcbDocument Board(int parts = 3)
    {
        var board = new PcbDocument { AdditionalStreams = new() { ["ViaInstancing/Header"] = new byte[4], ["ViaInstancing/Data"] = new byte[4] } };
        for (var i = 0; i < parts; i++)
        {
            var part = PcbComponent.Create("P" + i).Build();
            part.Designator = "IC" + i;
            (part.X, part.Y) = (Mm(20 * i), Mm(0));
            board.AddComponent(part);
            var pad = PcbPad.Create("1").At(Mm(20 * i), Mm(0)).Smd(1).Build();
            pad.ComponentIndex = i;
            board.AddPad(pad);
            board.AddVia(Via(20 * i, 0, i));
            var body = Body(20 * i);
            body.ComponentIndex = i;
            board.AddComponentBody(body);
        }
        board.AddVia(Via(5, 30, -1, 0.6));
        return board;
    }

    private static PcbVia Via(double x, double y, int component, double diameter = 0.5)
    {
        var via = PcbVia.Create().At(Mm(x), Mm(y)).Diameter(Mm(diameter)).HoleSize(Mm(0.2)).Build();
        via.ComponentIndex = component;
        return via;
    }

    private static PcbComponentBody Body(double x) => PcbComponentBody.Create()
        .AddPoint(Mm(x - 1), Mm(-1)).AddPoint(Mm(x + 1), Mm(-1)).AddPoint(Mm(x + 1), Mm(1)).AddPoint(Mm(x - 1), Mm(1)).Build();

    private static PcbComponent Part(PcbDocument board, string designator) =>
        board.Components.Cast<PcbComponent>().Single(c => c.Designator == designator);

    // The vias of ViaInstancing by index, as [component, x, y] (raw units).
    private static SortedDictionary<int, (int Component, int X, int Y)> Instances(PcbDocument board)
    {
        var data = board.AdditionalStreams!["ViaInstancing/Data"];
        var groups = BitConverter.ToInt32(board.AdditionalStreams["ViaInstancing/Header"]);
        var vias = new SortedDictionary<int, (int, int, int)>();
        var at = 0;
        for (; groups > 0; groups--)
        {
            Assert.Equal(3, data[at]);
            Assert.Equal(321, BitConverter.ToInt32(data, at + 1));
            var count = BitConverter.ToInt32(data, at + 326);
            at += 330;
            for (; count > 0; count--, at += 93)
            {
                Assert.Equal(64, BitConverter.ToInt32(data, at + 4));
                vias.Add(BitConverter.ToInt32(data, at), ((short)BitConverter.ToUInt16(data, at + 8 + 7),
                    BitConverter.ToInt32(data, at + 8 + 13), BitConverter.ToInt32(data, at + 8 + 17)));
            }
        }
        Assert.Equal(data.Length - 4, at);
        return vias;
    }

    private static void AssertInstancesAreTheVias(PcbDocument board) =>
        Assert.Equal(board.Vias.Cast<PcbVia>().Select((v, i) => (i, ((int)v.ComponentIndex, (int)v.Location.X.ToRaw(), (int)v.Location.Y.ToRaw()))),
            Instances(board).Select(kv => (kv.Key, kv.Value)));

    [Fact]
    public void The_via_copy_follows_parts_and_vias_that_are_removed_added_and_moved()
    {
        var board = Read(Write(Board()));
        AssertInstancesAreTheVias(board);
        Assert.Equal(2, BitConverter.ToInt32(board.AdditionalStreams!["ViaInstancing/Header"]));   // two stacks

        board.RemoveComponent(Part(board, "IC0"));
        Part(board, "IC2").TranslateBy(Mm(3), Mm(4));
        board.AddVia(Via(7, 7, -1));
        var read = Read(Write(board));

        AssertInstancesAreTheVias(read);
        Assert.Equal(4, read.Vias.Count);
        var ic1 = Part(read, "IC1");
        var own = Assert.Single(ic1.Children.OfType<PcbVia>());
        Assert.Equal(ic1.X, own.Location.X);   // its own via, not the one of the part that had its number
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void A_via_copy_that_describes_the_board_is_written_back_byte_for_byte()
    {
        var first = Read(Write(Board()));
        // Altium does not order the groups by their first via.
        var data = first.AdditionalStreams!["ViaInstancing/Data"];
        var length = 330 + 93 * BitConverter.ToInt32(data, 326);
        byte[] swapped = [.. data[length..^4], .. data[..length], .. new byte[4]];
        first.AdditionalStreams["ViaInstancing/Data"] = swapped;

        Assert.Equal(swapped, Read(Write(first)).AdditionalStreams!["ViaInstancing/Data"]);
    }

    [Fact]
    public void A_board_without_vias_or_that_never_had_the_copy_gets_none()
    {
        var board = Board();
        foreach (var via in board.Vias.ToList()) board.RemoveVia(via);
        Assert.DoesNotContain("ViaInstancing/Data", Read(Write(board)).AdditionalStreams?.Keys.ToList() ?? []);

        board = Board();
        board.AdditionalStreams = null;
        Assert.DoesNotContain("ViaInstancing/Data", Read(Write(board)).AdditionalStreams?.Keys.ToList() ?? []);
    }

    private static readonly Guid PadTemplate = new("11111111-2222-3333-4444-555555555555"), ViaTemplate = new("AAAAAAAA-2222-3333-4444-555555555555");

    // [object][length][text], as in PadViaLibraryCache.
    private static byte[] Template(byte objectId, Guid id)
    {
        var text = Encoding.Latin1.GetBytes($"|TEMPLATE.LIBRARYID={{{Guid.Empty}}}|TEMPLATE.TEMPLATEID={{{id}}}|NAME=x");
        return [objectId, .. BitConverter.GetBytes(text.Length), .. text];
    }

    private static List<(int Index, int Object, int Template)> Links(PcbDocument board)
    {
        var data = board.AdditionalStreams!["PadViaCacheLibraryLinksSection/Data"];
        Assert.Equal(data.Length / 10, BitConverter.ToInt32(board.AdditionalStreams["PadViaCacheLibraryLinksSection/Header"]));
        return data.Chunk(10).Select(e => (BitConverter.ToInt32(e, 1), (int)e[5], BitConverter.ToInt32(e, 6))).ToList();
    }

    [Fact]
    public void Template_links_are_made_for_the_pads_and_vias_the_board_has()
    {
        var board = Board();
        board.PadViaLibraryCache = new PcbPadViaLibrary { TemplateCache = [.. Template(3, ViaTemplate), .. Template(2, PadTemplate)] };
        board.AdditionalStreams!["PadViaCacheLibraryLinksSection/Header"] = new byte[4];
        board.AdditionalStreams["PadViaCacheLibraryLinksSection/Data"] = [];
        ((PcbPad)board.Pads[0]).IdentityGuid = PadTemplate;
        ((PcbVia)board.Vias[0]).IdentityGuid = ViaTemplate;

        // Pads and vias with the same stack take its template; the loose via's stack is not in the cache.
        var read = Read(Write(board));
        Assert.Equal([(0, 2, 1), (1, 2, 1), (2, 2, 1), (0, 3, 0), (1, 3, 0), (2, 3, 0)], Links(read));
        Assert.Equal(ViaTemplate, ((PcbVia)read.Vias[2]).IdentityGuid);
        Assert.Empty(read.Diagnostics);

        read.RemoveComponent(Part(read, "IC1"));
        Assert.Equal([(0, 2, 1), (1, 2, 1), (0, 3, 0), (1, 3, 0)], Links(Read(Write(read))));
    }

    private static byte[] Markers(params string[] markers) =>
        markers.SelectMany(m => BitConverter.GetBytes(m.Length + 1).Concat(Encoding.Latin1.GetBytes(m + "\0"))).ToArray();

    private static string MarkerText(PcbDocument board, string storage) =>
        Encoding.Latin1.GetString(board.AdditionalStreams![storage + "/Data"]);

    [Fact]
    public void Drc_markers_keep_their_objects_and_go_with_them()
    {
        var board = Board();
        board.AdditionalStreams!["TClearanceViolation/Header"] = BitConverter.GetBytes(2);
        board.AdditionalStreams["TClearanceViolation/Data"] = Markers(
            "|NAME=a|PRIM1ID=Pad|PRIM1INDEX=0|PRIM2ID=Via|PRIM2INDEX=2", "|NAME=b|PRIM1ID=Component|PRIM1INDEX=1|PRIM2ID=Pad|PRIM2INDEX=2");
        board.AdditionalStreams["TComponentClearanceViolation/Header"] = BitConverter.GetBytes(1);
        board.AdditionalStreams["TComponentClearanceViolation/Data"] = Markers("|NAME=c|PRIM1ID=Component|PRIM1INDEX=0|PRIM2ID=Component|PRIM2INDEX=2");
        var read = Read(Write(Read(Write(board))));
        Assert.Equal(board.AdditionalStreams["TClearanceViolation/Data"], read.AdditionalStreams!["TClearanceViolation/Data"]);

        read.RemoveComponent(Part(read, "IC0"));
        var after = Read(Write(read));

        Assert.Equal(1, BitConverter.ToInt32(after.AdditionalStreams!["TClearanceViolation/Header"]));
        Assert.EndsWith("|NAME=b|PRIM1ID=Component|PRIM1INDEX=0|PRIM2ID=Pad|PRIM2INDEX=1\0", MarkerText(after, "TClearanceViolation"));
        Assert.DoesNotContain("TComponentClearanceViolation/Data", after.AdditionalStreams.Keys);
    }

    [Fact]
    public void A_board_saved_with_a_stale_via_copy_is_reported_and_put_right()
    {
        // What a save that copied the storage as read left behind: the entries of the board before a part was removed.
        var board = Board();
        board.AdditionalStreams!["TClearanceViolation/Header"] = BitConverter.GetBytes(1);
        board.AdditionalStreams["TClearanceViolation/Data"] = Markers("|PRIM1ID=Pad|PRIM1INDEX=0|PRIM2ID=Via|PRIM2INDEX=1");
        board = Read(Write(board));
        var (header, data) = (board.AdditionalStreams!["ViaInstancing/Header"], board.AdditionalStreams["ViaInstancing/Data"]);
        board.RemoveComponent(Part(board, "IC0"));
        var bytes = StreamEditor.Replace(Write(board), "ViaInstancing", header, data);

        var stale = Read(bytes);
        Assert.Contains(stale.Diagnostics, d => d.StreamName == "ViaInstancing");

        var saved = Read(Write(stale));
        AssertInstancesAreTheVias(saved);
        Assert.Empty(saved.Diagnostics);
        Assert.DoesNotContain("TClearanceViolation/Data", saved.AdditionalStreams!.Keys);
    }

    // The drill table's storage: a tool for each size of hole, with the vias it drills.
    private static byte[] DrillTable(params (string Size, int[] Pads, int[] Vias)[] tools)
    {
        var bytes = new List<byte>();
        void Add(int v) => bytes.AddRange(BitConverter.GetBytes(v));
        Add(-1);
        Add(tools.Length);
        foreach (var (size, pads, vias) in tools)
        {
            var text = Encoding.Latin1.GetBytes($"|HOLEMARK=20|OBJECTID={(pads.Length > 0 ? "Pad" : "Via")}|TOOLSIZE={size}\0");
            Add(text.Length);
            bytes.AddRange(text);
            Add(pads.Length);
            foreach (var i in pads) Add(i);
            Add(vias.Length);
            foreach (var i in vias) Add(i);
        }
        Add(0);
        return [.. bytes];
    }

    [Fact]
    public void The_drill_table_follows_the_holes()
    {
        var board = Board();   // vias 0 to 2 in the parts and 3 loose, all of 0.2 mm
        var bigger = Via(9, 30, -1, 0.8);
        bigger.HoleSize = Mm(0.4);
        board.AddVia(bigger);
        board.AdditionalStreams!["DrillManager/Header"] = BitConverter.GetBytes(1);
        board.AdditionalStreams["DrillManager/Data"] = DrillTable(("7.874mil", [], [3, 0, 1, 2]), ("15.748mil", [], [4]));

        // Unchanged, it is written back as it was, its order with it.
        var read = Read(Write(board));
        Assert.Equal(board.AdditionalStreams["DrillManager/Data"], read.AdditionalStreams!["DrillManager/Data"]);

        // A part goes with its via, and a via is added.
        read.RemoveComponent(Part(read, "IC0"));
        read.AddVia(Via(6, 30, -1, 0.6));
        Assert.Equal(DrillTable(("7.874mil", [], [2, 0, 1, 4]), ("15.748mil", [], [3])), Read(Write(read)).AdditionalStreams!["DrillManager/Data"]);

        // A hole no tool is for: the table is left for Altium to make.
        var odd = Via(7, 30, -1, 0.9);
        odd.HoleSize = Mm(0.5);
        read.AddVia(odd);
        Assert.DoesNotContain("DrillManager/Data", Read(Write(read)).AdditionalStreams!.Keys);
    }

    [Fact]
    public void A_board_tells_what_of_it_does_not_agree()
    {
        var board = Board();
        Assert.Empty(board.VerifyIntegrity());
        ((PcbPad)board.Pads[1]).NetIndex = 7;
        ((PcbVia)board.Vias[0]).ComponentIndex = 9;
        board.AddNet(new PcbNet { Name = "GND" });
        board.AddNet(new PcbNet { Name = "GND" });
        Assert.Equal(["Pads6", "Vias6", "Nets6"], board.VerifyIntegrity().Select(d => d.StreamName));

        // A drill table that lists the wrong vias, as a copy left as read does.
        board = Board();
        board.AdditionalStreams!["DrillManager/Header"] = BitConverter.GetBytes(1);
        board.AdditionalStreams["DrillManager/Data"] = DrillTable(("7.874mil", [], [0, 1, 2, 8]));
        var file = Write(board);
        Assert.Equal("DrillManager", Assert.Single(PcbDocument.VerifyFile(new MemoryStream(file))).StreamName);
        Assert.Empty(PcbDocument.VerifyFile(new MemoryStream(Write(Read(file)))));
    }

    [Fact]
    public void A_storage_nobody_knows_is_named_once_the_objects_have_moved()
    {
        var board = Board();
        board.AdditionalStreams!["NewStorage/Data"] = [1, 2, 3, 4];
        board.AdditionalStreams["LettersGeometry/Data"] = [1, 2, 3, 4];
        board = Read(Write(board));
        Assert.Empty(board.VerifyIntegrity());
        board.AddVia(Via(6, 30, -1));   // the others keep their numbers, but the storage lacks the new one
        Assert.Equal("NewStorage", Assert.Single(board.VerifyIntegrity()).StreamName);
    }

    [Fact]
    public void Two_files_are_compared_stream_by_stream()
    {
        var board = Board();
        var first = Write(board);
        board.Vias[3].Location = new CoordPoint(Mm(6), Mm(30));
        board.AdditionalStreams!["Extra/Data"] = [1, 2, 3];
        var differences = AltiumFileComparison.Compare(new MemoryStream(first), new MemoryStream(Write(board)));
        Assert.Contains(differences, d => d is { Path: "Vias6/Data", FirstDifference: > 0 } && d.FirstLength == d.SecondLength);
        Assert.Contains(differences, d => d is { Path: "Extra/Data", FirstLength: null, SecondLength: 3 });
        Assert.DoesNotContain(differences, d => d.Path.StartsWith("Pads6", StringComparison.Ordinal));
        Assert.Empty(AltiumFileComparison.Compare(new MemoryStream(first), new MemoryStream(first)));
    }

    [Fact]
    public void Custom_pads_are_listed_by_their_position()
    {
        var board = Board();
        var pad = (PcbPad)board.Pads[2];
        var shape = PcbRegion.Create().AddPoint(Mm(40), Mm(0)).AddPoint(Mm(41), Mm(0)).AddPoint(Mm(41), Mm(1)).Build();
        (shape.Layer, shape.ComponentIndex, shape.CustomShapeOf) = (1, 2, pad);
        board.AddRegion(shape);
        static string? Listed(PcbDocument b) => b.NamedParameterStorages.SingleOrDefault(s => s.Name == "CustomShapes")?.Records.Single().Parameters["PRIMITIVEINDEX"];

        var read = Read(Write(board));
        Assert.Equal("2", Listed(read));

        read.RemoveComponent(Part(read, "IC0"));
        read = Read(Write(read));
        Assert.Equal("1", Listed(read));
        Assert.Equal("2", Assert.Single(read.ShapeBasedRegions).GetProperty("PADINDEX"));
        Assert.Same(read.Pads[1], ((PcbRegion)read.Regions[0]).CustomShapeOf);

        read.RemoveComponent(Part(read, "IC2"));
        Assert.Null(Listed(Read(Write(read))));
    }

    [Fact]
    public void Each_3D_body_has_its_second_copy()
    {
        var board = Read(Write(Board()));
        Assert.Equal(3, board.ShapeBasedComponentBodies.Count);
        AssertCopiesAreTheBodies(board);

        board.RemoveComponent(Part(board, "IC0"));
        var loose = Body(100);
        board.AddComponentBody(loose);
        ((PcbComponentBody)board.ComponentBodies[0]).Translate(Mm(1), Mm(2));   // on its own
        Part(board, "IC2").TranslateBy(Mm(5), Mm(0));                           // with its part
        board = Read(Write(board));
        Assert.Equal(3, board.ComponentBodies.Count);
        AssertCopiesAreTheBodies(board);

        board.RemoveComponentBody(board.ComponentBodies[1]);
        board = Read(Write(board));
        Assert.Equal(2, board.ComponentBodies.Count);
        AssertCopiesAreTheBodies(board);
    }

    [Fact]
    public void Bodies_saved_without_a_copy_get_one_and_the_others_keep_theirs()
    {
        var board = Read(Write(Board()));
        board.ShapeBasedComponentBodies.RemoveAt(1);
        board.BodyTwinsAligned = false;   // write the lists as they are, as older versions did
        var bytes = Write(board);
        Assert.Equal(2, Read(bytes).ShapeBasedComponentBodies.Count);

        AssertCopiesAreTheBodies(Read(Write(Read(bytes))));
    }

    private static void AssertCopiesAreTheBodies(PcbDocument board)
    {
        Assert.Equal(board.ComponentBodies.Count, board.ShapeBasedComponentBodies.Count);
        foreach (var (body, copy) in board.ComponentBodies.Cast<PcbComponentBody>().Zip(board.ShapeBasedComponentBodies))
        {
            Assert.Equal(body.ComponentIndex < 0 ? 0xFFFF : body.ComponentIndex, copy.ComponentIndex);
            Assert.Equal(body.Layer, copy.Layer);
            Assert.Equal(body.Outline.Select(p => ((int)p.X.ToRaw(), (int)p.Y.ToRaw())), copy.Outline.SkipLast(1).Select(v => (v.X, v.Y)));
        }
    }

    [SkippableTheory]
    [InlineData("ESC01/ESC01.PcbDoc")]
    [InlineData("Coherent Digitiser.PcbDoc")]
    public void A_part_removed_from_an_Altium_board_leaves_every_copy_right(string file)
    {
        var path = Path.Combine(AgentGuides.AgentGuideTest.RepoRoot, "PrivateTestData", file);
        Skip.IfNot(File.Exists(path), "Private test data not available");
        var board = Read(File.ReadAllBytes(path));
        Assert.DoesNotContain(board.Diagnostics, d => d.StreamName == "ViaInstancing");
        var hasCopy = board.AdditionalStreams?.ContainsKey("ViaInstancing/Data") == true;
        var hasLinks = board.AdditionalStreams?.ContainsKey("PadViaCacheLibraryLinksSection/Data") == true;

        board.RemoveComponent(board.Components[0]);
        var read = Read(Write(board));

        Assert.DoesNotContain(read.Diagnostics, d => d.StreamName == "ViaInstancing");
        if (hasCopy) AssertInstancesAreTheVias(read);
        if (hasLinks) Assert.Equal(read.Pads.Count + read.Vias.Count, Links(read).Count);
        AssertCopiesAreTheBodies(read);
        Assert.DoesNotContain(read.VerifyIntegrity(), d => d.Severity != OriginalCircuit.Eda.Enums.DiagnosticSeverity.Info && !board.VerifyIntegrity().Contains(d));
        Assert.Equal(board.AdditionalStreams?.ContainsKey("DrillManager/Data"), read.AdditionalStreams?.ContainsKey("DrillManager/Data"));
    }

    private static class StreamEditor
    {
        public static byte[] Replace(byte[] file, string storage, byte[] header, byte[] data)
        {
            var ms = new MemoryStream();
            ms.Write(file);
            using (var root = OpenMcdf.RootStorage.Open(ms, OpenMcdf.StorageModeFlags.LeaveOpen))
            {
                var target = root.OpenStorage(storage);
                foreach (var (name, bytes) in new[] { ("Header", header), ("Data", data) })
                {
                    using var stream = target.OpenStream(name);
                    stream.SetLength(bytes.Length);
                    stream.Position = 0;
                    stream.Write(bytes);
                }
                root.Flush();
            }
            return ms.ToArray();
        }
    }
}
