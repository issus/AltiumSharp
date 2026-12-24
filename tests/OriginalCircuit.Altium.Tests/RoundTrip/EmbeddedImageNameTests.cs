using System.IO.Compression;
using System.Text;
using OpenMcdf;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// Altium Designer finds an embedded image's data in the Storage stream by the FileName of the image's record, and
/// throws the data away on the next save when it finds none. These tests read the stream independently of the library.
/// </summary>
public sealed class EmbeddedImageNameTests
{
    private const string Logo = @"\\server\share\Logo\Company Logo.png";

    private static readonly byte[] A = [1, 2, 3, 4], B = [5, 6, 7], C = [8, 9];

    private static SchImage Image(string? fileName, byte[]? data, int orientation = 0) => new()
    {
        Corner1 = new CoordPoint(Coord.FromMils(100), Coord.FromMils(100)),
        Corner2 = new CoordPoint(Coord.FromMils(300), Coord.FromMils(300)),
        Filename = fileName,
        ImageData = data,
        Orientation = orientation,
    };

    private static SchDocument Sheet(params SchImage[] images)
    {
        var sheet = new SchDocument();
        foreach (var image in images) sheet.AddPrimitive(image);
        return sheet;
    }

    private static SchLibrary Library(params SchImage[] images)
    {
        var library = new SchLibrary();
        for (var i = 0; i < images.Length; i++)
        {
            var component = new SchComponent { Name = $"PART{i}" };
            component.AddImage(images[i]);
            library.Add(component);
        }
        return library;
    }

    private static byte[] Write(SchDocument sheet)
    {
        using var ms = new MemoryStream();
        new SchDocWriter().Write(sheet, ms);
        return ms.ToArray();
    }

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static SchDocument ReadSheet(byte[] file) => new SchDocReader().Read(new MemoryStream(file));

    private static SchLibrary ReadLibrary(byte[] file) => new SchLibReader().Read(new MemoryStream(file));

    private static List<SchImage> Images(SchLibrary library) =>
        library.Components.SelectMany(c => c.Images).Cast<SchImage>().ToList();

    private static byte[] Storage(byte[] file)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        return root.ReadStreamData("Storage");
    }

    private static List<(string Name, byte[] Data)> Entries(byte[] file)
    {
        var data = Storage(file);
        var headerLength = BitConverter.ToInt32(data, 0);
        var header = Encoding.ASCII.GetString(data, 4, headerLength).TrimEnd('\0');
        var entries = new List<(string, byte[])>();
        for (var pos = 4 + headerLength; pos < data.Length;)
        {
            var length = BitConverter.ToInt32(data, pos) & 0xFFFFFF;
            var entry = data.AsSpan(pos + 4, length);
            Assert.Equal(0xD0, entry[0]);
            using var inflated = new MemoryStream();
            using (var zlib = new ZLibStream(new MemoryStream(entry[(6 + entry[1])..].ToArray()), CompressionMode.Decompress))
                zlib.CopyTo(inflated);
            entries.Add((AltiumEncoding.Windows1252.GetString(entry.Slice(2, entry[1])), inflated.ToArray()));
            pos += 4 + length;
        }
        Assert.Equal(entries.Count == 0 ? "|HEADER=Icon storage" : $"|HEADER=Icon storage|Weight={entries.Count}", header);
        return entries;
    }

    // The file with the entries of its Storage stream replaced.
    private static byte[] WithEntries(byte[] file, params (string Name, byte[] Data)[] entries) =>
        WithEntries(file, entries.Select(e => (AltiumEncoding.Windows1252.GetBytes(e.Name), e.Data)).ToArray());

    private static byte[] WithEntries(byte[] file, (byte[] Name, byte[] Data)[] entries)
    {
        using var content = new MemoryStream();
        using (var w = new BinaryWriter(content, Encoding.ASCII, leaveOpen: true))
        {
            var header = Encoding.ASCII.GetBytes((entries.Length == 0 ? "|HEADER=Icon storage" : $"|HEADER=Icon storage|Weight={entries.Length}") + "\0");
            w.Write(header.Length);
            w.Write(header);
            foreach (var (name, data) in entries)
            {
                using var packed = new MemoryStream();
                using (var zlib = new ZLibStream(packed, CompressionMode.Compress, leaveOpen: true)) zlib.Write(data);
                w.Write((6 + name.Length + (int)packed.Length) | 0x01000000);
                w.Write((byte)0xD0);
                w.Write((byte)name.Length);
                w.Write(name);
                w.Write((int)packed.Length);
                w.Write(packed.ToArray());
            }
        }

        var result = new MemoryStream();
        result.Write(file);
        result.Position = 0;
        using (var root = RootStorage.Open(result, StorageModeFlags.LeaveOpen))
        {
            root.Delete("Storage");
            using (var stream = root.CreateStream("Storage")) stream.Write(content.ToArray());
            root.Flush();
        }
        return result.ToArray();
    }

    private static void AssertEntries(byte[] file, params (string Name, byte[] Data)[] expected)
    {
        var actual = Entries(file);
        Assert.Equal(expected.Select(e => e.Name), actual.Select(e => e.Name));
        Assert.Equal(expected.Select(e => e.Data), actual.Select(e => e.Data));
    }

    private static IEnumerable<AltiumDiagnostic> NoData(IEnumerable<AltiumDiagnostic> diagnostics) =>
        diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("holds no data", StringComparison.Ordinal));

    [Theory]
    [InlineData("USB Power.SchDoc", "newAltmLogo.bmp")]
    [InlineData("SPI Isolator.SchDoc", @"\\TRUENASSCALE\Original Circuit\Logo\Original Circuit_linkedin.png")]
    public void AltiumsSheets_KeepTheirEntries(string fixture, string name)
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        var file = File.ReadAllBytes(Path.Combine(root, "TestData", fixture));
        var read = Entries(file);
        Assert.Equal(name, Assert.Single(read).Name);

        var sheet = ReadSheet(file);
        Assert.Empty(NoData(sheet.Diagnostics));
        AssertEntries(Write(sheet), read.ToArray());

        // Also when objects were added, and the records are built anew.
        sheet.AddPrimitive(new SchLabel { Text = "added" });
        AssertEntries(Write(sheet), read.ToArray());

        // As this library saved it before: the logo is found by position, and gets its name back.
        var older = ReadSheet(WithEntries(file, ("0", read[0].Data)));
        Assert.Empty(NoData(older.Diagnostics));
        AssertEntries(Write(older), read.ToArray());
    }

    [Fact]
    public void ImagesInTemplate_OnSheet_AndInComponent_AreNamed_InTheOrderOfTheirRecords()
    {
        var sheet = Sheet(Image("sheet.png", B));
        var template = new SchTemplate { FileName = "A4.SchDot" };
        template.AddPrimitive(Image(Logo, A));
        sheet.AddPrimitive(template);
        var component = new SchComponent { Name = "U" };
        component.AddImage(Image("part.png", C));
        sheet.AddPrimitive(component);

        var file = Write(sheet);

        AssertEntries(file, (Logo, A), ("part.png", C), ("sheet.png", B)); // a component's records come before the sheet's images
        var again = ReadSheet(file);
        Assert.Equal(A, again.Templates[0].OwnedPrimitives.OfType<SchImage>().Single().ImageData);
        Assert.Equal(B, again.Images[0].ImageData);
        Assert.Equal(C, ((SchImage)again.Components[0].Images[0]).ImageData);
        AssertEntries(Write(again), Entries(file).ToArray());
    }

    [Fact]
    public void Images_AreMatchedByName_WhateverTheOrder_AndEntriesOfNoImageAreIgnored()
    {
        var file = WithEntries(Write(Sheet(Image("a.png", A), Image("b.png", A))), ("gone.png", C), ("B.PNG", B), ("a.png", A));

        var sheet = ReadSheet(file);

        Assert.Equal(A, sheet.Images[0].ImageData);
        Assert.Equal(B, sheet.Images[1].ImageData);
        Assert.Empty(sheet.Diagnostics);
    }

    [Fact]
    public void ImagesOfTheSameName_ShareOneEntry()
    {
        var file = Write(Sheet(Image("a.png", A), Image("b.png", B), Image("a.png", A.ToArray())));

        AssertEntries(file, ("a.png", A), ("b.png", B));
        var again = ReadSheet(file);
        Assert.Equal([A, B, A], again.Images.Select(i => i.ImageData!));
        Assert.Empty(again.Diagnostics);
        AssertEntries(Write(again), ("a.png", A), ("b.png", B));
    }

    [Theory]
    [InlineData("logo.png", "logo (2).png")]
    [InlineData(@"C:\my.files\logo", @"C:\my.files\logo (2)")]
    [InlineData(null, "Image (2)")]
    public void DifferentPicturesOfTheSameName_AreBothKept(string? name, string second)
    {
        var again = ReadSheet(Write(Sheet(Image(name, A), Image(name, B))));

        Assert.Equal([A, B], again.Images.Select(i => i.ImageData!));
        Assert.Equal(name ?? "", again.Images[0].Filename ?? "");
        Assert.Equal(second, again.Images[1].Filename);
        Assert.Empty(again.Diagnostics);
    }

    [Fact]
    public void TurnedImages_HaveAnEntryForEachTurn()
    {
        var file = Write(Sheet(Image("a.png", B, orientation: 1), Image("a.png", A), Image("b.png", C, orientation: 3)));

        AssertEntries(file, ("a.png", A), ("FileName=a.png|Orientation=90 Degrees", B),
            ("b.png", C), ("FileName=b.png|Orientation=270 Degrees", C));
        var again = ReadSheet(file);
        Assert.Equal([B, A, C], again.Images.Select(i => i.ImageData!));
        Assert.Equal([1, 0, 3], again.Images.Select(i => i.Orientation));
        AssertEntries(Write(again), Entries(file).ToArray());

        var library = ReadLibrary(Write(Library(Image("a.png", B, orientation: 1), Image("a.png", A))));
        Assert.Equal([B, A], Images(library).Select(i => i.ImageData!));
        Assert.Equal([1, 0], Images(library).Select(i => i.Orientation));
    }

    [Fact]
    public void AnImageWithNoFileName_HasAnEntryWithNoName()
    {
        var file = Write(Sheet(Image(null, A), Image("b.png", B)));

        AssertEntries(file, ("", A), ("b.png", B));
        Assert.Equal([A, B], ReadSheet(file).Images.Select(i => i.ImageData!));
    }

    [Fact]
    public void ALongName_IsCutAsAltiumCutsIt()
    {
        var first = @"C:\" + new string('x', 300) + "1.png";
        var second = @"C:\" + new string('x', 300) + "2.png";

        var file = Write(Sheet(Image(first, A)));
        AssertEntries(file, (first[..254], A));
        var again = ReadSheet(file);
        Assert.Equal(first, again.Images[0].Filename);
        Assert.Equal(A, again.Images[0].ImageData);

        // Two that are cut to the same name: neither picture is lost.
        var both = ReadSheet(Write(Sheet(Image(first, A), Image(second, B))));
        Assert.Equal([A, B], both.Images.Select(i => i.ImageData!));
    }

    [Theory]
    [InlineData(@"C:\Größe\Logo µ.png", @"C:\Größe\Logo µ.png")]
    [InlineData("社标.png", "??.png")]
    public void NamesThatAreNotAscii_AreWrittenInAnsi_AndFound(string name, string entry)
    {
        var sheet = Write(Sheet(Image(name, A)));
        AssertEntries(sheet, (entry, A));
        Assert.Equal(name, ReadSheet(sheet).Images[0].Filename);
        Assert.Equal(A, ReadSheet(sheet).Images[0].ImageData);

        var library = Write(Library(Image(name, A)));
        AssertEntries(library, (entry, A));
        Assert.Equal(name, Images(ReadLibrary(library))[0].Filename);
        Assert.Equal(A, Images(ReadLibrary(library))[0].ImageData);
    }

    [Fact]
    public void NamesInAnotherCodePage_AreFound_AndWrittenAsRead()
    {
        byte[] name = [0xC9, 0xE7, 0xB1, 0xEA, (byte)'.', (byte)'p', (byte)'n', (byte)'g']; // 社标.png in GBK
        var file = WithEntries(Write(Sheet(Image("社标.png", B), Image("a.png", A))), [(name, B), ("a.png"u8.ToArray(), A)]);

        var sheet = ReadSheet(file);

        Assert.Equal([B, A], sheet.Images.Select(i => i.ImageData!));
        Assert.Empty(sheet.Diagnostics);
        AssertEntries(Write(sheet), Entries(file).ToArray());

        sheet.Images[0].Filename = "new.png";
        AssertEntries(Write(sheet), ("new.png", B), ("a.png", A));
    }

    [Fact]
    public void EntriesNamedByIndex_AreMatchedByPosition_AndSavedWithTheirNames()
    {
        var sheet = ReadSheet(WithEntries(Write(Sheet(Image(Logo, A), Image("b.png", A))), ("0", A), ("1", B)));
        Assert.Equal([A, B], sheet.Images.Select(i => i.ImageData!));
        Assert.Empty(sheet.Diagnostics);
        AssertEntries(Write(sheet), (Logo, A), ("b.png", B));

        var library = ReadLibrary(WithEntries(Write(Library(Image(Logo, A), Image("b.png", A))), ("0", A), ("1", B)));
        Assert.Equal([A, B], Images(library).Select(i => i.ImageData!));
        Assert.Empty(library.Diagnostics);
        AssertEntries(Write(library), (Logo, A), ("b.png", B));
    }

    [Fact]
    public void EntriesNamedByIndex_OneForEachName_GoToEveryImageOfTheName()
    {
        // Altium wrote one entry for the two images named a.png; this library then renamed the entries.
        var sheet = ReadSheet(WithEntries(Write(Sheet(Image("a.png", A), Image("a.png", A), Image("b.png", A))), ("0", A), ("1", B)));

        Assert.Equal([A, A, B], sheet.Images.Select(i => i.ImageData!));
        AssertEntries(Write(sheet), ("a.png", A), ("b.png", B));
    }

    [Fact]
    public void AnImageNamedLikeAnIndex_IsMatchedByName()
    {
        var sheet = ReadSheet(WithEntries(Write(Sheet(Image("1", A), Image("0", A))), ("0", A), ("1", B)));

        Assert.Equal([B, A], sheet.Images.Select(i => i.ImageData!));
    }

    [Fact]
    public void AnEmbeddedImageWithNoData_IsReported()
    {
        var sheet = ReadSheet(WithEntries(Write(Sheet(Image(Logo, A), Image("b.png", B))), ("b.png", B)));
        Assert.Null(sheet.Images[0].ImageData);
        Assert.Contains(Logo, Assert.Single(NoData(sheet.Diagnostics)).Message, StringComparison.Ordinal);

        // The state Altium leaves: an empty stream.
        Assert.Single(NoData(ReadSheet(WithEntries(Write(Sheet(Image(Logo, A))), Array.Empty<(string, byte[])>())).Diagnostics));
        Assert.Single(NoData(ReadLibrary(WithEntries(Write(Library(Image(Logo, A))), Array.Empty<(string, byte[])>())).Diagnostics));
    }

    [Fact]
    public void ALinkedImage_HasNoEntry_AndIsNotReported()
    {
        var linked = Image(Logo, null);
        linked.EmbedImage = false;

        var file = Write(Sheet(linked));

        AssertEntries(file);
        Assert.Empty(ReadSheet(file).Diagnostics);
    }

    [Fact]
    public void ALibrary_KeepsItsEntries()
    {
        var file = Write(Library(Image(Logo, A), Image("b.png", B), Image(Logo, A)));

        AssertEntries(file, (Logo, A), ("b.png", B));
        var library = ReadLibrary(file);
        Assert.Equal([A, B, A], Images(library).Select(i => i.ImageData!));
        Assert.Empty(library.Diagnostics);
        AssertEntries(Write(library), Entries(file).ToArray());
    }
}
