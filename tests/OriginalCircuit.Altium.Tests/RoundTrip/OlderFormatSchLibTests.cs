using System.Text;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;
using Xunit;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// The test data's schematic libraries in the format earlier Altium Designer versions wrote (upper-case keys,
/// <c>MINORVERSION=2</c>), each beside the copy Altium Designer Develop wrote when it opened and saved it.
/// </summary>
internal static class OlderFormatFixtures
{
    public static string RepositoryRoot =>
        Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));

    public static string Folder => Path.Combine(RepositoryRoot, "TestData", "Older Format SchLib");

    /// <summary>The copies Altium Designer saved, named as the libraries they were saved from.</summary>
    public static string SavedFolder => Path.Combine(Folder, "Saved by Altium Designer");

    /// <summary>The copy Altium Designer saved of an older-format library in the test data, if there is one.</summary>
    public static string? AltiumResaveOf(string file)
    {
        var saved = Path.Combine(SavedFolder, Path.GetFileName(file));
        return File.Exists(saved) && !string.Equals(Path.GetFullPath(file), saved, StringComparison.OrdinalIgnoreCase)
            ? saved : null;
    }

    /// <summary>The older-format library a saved copy was made from: beside the copies' folder, or in TestData.</summary>
    public static string OriginalOf(string name) =>
        new[] { Path.Combine(Folder, name), Path.Combine(RepositoryRoot, "TestData", name) }.First(File.Exists);

    public static IEnumerable<object[]> Names() =>
        Directory.Exists(SavedFolder)
            ? Directory.GetFiles(SavedFolder, "*.SchLib").Select(f => new object[] { Path.GetFileName(f) }).OrderBy(n => (string)n[0])
            : [];
}

/// <summary>
/// Altium Designer saves a schematic library it read from the older format in the current format: the header it
/// writes for any library, mixed-case keys, a UniqueID on every record but the pins, the shown part's children drawn
/// last with IndexInSheet renumbered, and its own SectionKeys. Saving such a library here must write what Altium
/// Designer writes, apart from the identifiers it makes afresh each time.
/// </summary>
public sealed class OlderFormatSchLibTests
{
    public static IEnumerable<object[]> Fixtures() => OlderFormatFixtures.Names();

    private static SchLibrary Read(byte[] file) => new SchLibReader().Read(new MemoryStream(file));

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Saving_WritesWhatAltiumDesignerWrites(string name)
    {
        var original = File.ReadAllBytes(OlderFormatFixtures.OriginalOf(name));
        Assert.True(McdfTestExtensions.IsOlderUppercaseSchLib(original), $"{name} is not in the older format");
        var altium = File.ReadAllBytes(Path.Combine(OlderFormatFixtures.SavedFolder, name));

        var differences = AltiumResaveComparison.Differences(altium, Write(Read(original)));

        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Saved_IsCurrentFormat_AndSavesUnchanged(string name)
    {
        var library = Read(File.ReadAllBytes(OlderFormatFixtures.OriginalOf(name)));
        Assert.True(library.IsOlderFormat);

        // The identifiers Altium Designer gives on opening are given once, when the library is read, so the same
        // library saves the same way every time.
        var saved = Write(library);
        Assert.Equal(AltiumResaveComparison.Streams(saved), AltiumResaveComparison.Streams(Write(library)));

        var reread = Read(saved);
        Assert.False(reread.IsOlderFormat);
        Assert.Equal(library.UniqueId, reread.UniqueId);
        Assert.Equal(AltiumResaveComparison.Streams(saved), AltiumResaveComparison.Streams(Write(reread)));
    }

    [Fact]
    public void Reading_GivesTheLibraryAndItsRecordsTheIdentifiersAltiumGives()
    {
        var library = Read(File.ReadAllBytes(OlderFormatFixtures.OriginalOf("SCH - RF - FILTER - TDK DEA25 4 PAD FILTER.SchLib")));

        Assert.Matches("^[A-Z]{8}$", library.UniqueId);
        var component = (SchComponent)library.Components.Single();
        Assert.All(component.OrderedChildren.OfType<ISchComponentChild>().Where(c => c is not SchPin),
            child => Assert.Matches("^[A-Z]{8}$", child.UniqueId!));
    }

    [Fact]
    public void Reading_DrawsTheShownPartLast_AndNumbersTheChildren()
    {
        var library = Read(File.ReadAllBytes(OlderFormatFixtures.OriginalOf("SCH - MCU - ATMEGA - MICROCHIP AT90CAN128-16AI TQFP64.SchLib")));
        var component = (SchComponent)library.Components.Single();
        var children = component.OrderedChildren.Cast<ISchComponentChild>().ToList();

        // Designator and comment last (IndexInSheet -1), the part shown when the library was saved just before them,
        // every other child numbered by its place in drawing order (a pin's record does not hold the number).
        var designatorAndComment = children.TakeLast(2).Cast<SchParameter>().ToList();
        Assert.Equal(["Designator", "Comment"], designatorAndComment.Select(p => p.Name));
        Assert.All(designatorAndComment, p => Assert.Equal(-1, p.IndexInSheet));
        var drawn = children.SkipLast(2).ToList();
        var shown = drawn.SkipWhile(c => c.OwnerPartId != component.CurrentPartId).ToList();
        Assert.NotEmpty(shown);
        Assert.NotEqual(drawn.Count, shown.Count);
        Assert.All(shown, c => Assert.Equal(component.CurrentPartId, c.OwnerPartId));
        var numbered = drawn.Select((child, place) => (child, place)).Where(c => c.child is not SchPin).ToList();
        Assert.NotEmpty(numbered);
        Assert.All(numbered, c => Assert.Equal(c.place, c.child.IndexInSheet));
    }

    [Fact]
    public void Reading_DecodesUtf8LabelText()
    {
        var library = Read(File.ReadAllBytes(OlderFormatFixtures.OriginalOf("SCH - PASSIVES - LIGHT PIPE.SchLib")));

        var component = (SchComponent)library.Components.Single();
        Assert.Contains(component.Labels.Cast<SchLabel>(), label => label.Text == "光");
    }

    [Fact]
    public void Reading_KeepsComponentAliases()
    {
        var library = Read(File.ReadAllBytes(OlderFormatFixtures.OriginalOf("SCH - RF - FILTER - TDK DEA25 4 PAD FILTER.SchLib")));

        var alias = Assert.Single(library.Aliases!);
        Assert.Equal("DEA255375BT", alias.Name);
        Assert.Equal("TDK DEA25 4 Pad Filter", alias.ComponentName);
    }

    /// <summary>
    /// Text that is not plain ASCII, even a character ANSI has such as µ, is stored as Altium stores it: as UTF-8
    /// under a <c>%UTF8%</c> key, then its ANSI form after an empty field (<c>|%UTF8%Text=…|||Text=…</c>), in the
    /// records and in the header's component listing; and it reads back as written.
    /// </summary>
    [Fact]
    public void Text_ThatIsNotAscii_IsWrittenAsAltiumWritesIt()
    {
        // µ is U+00B5 (UTF-8 C2 B5), ° U+00B0 (C2 B0), and the CJK character U+5149 (E5 85 89) has no ANSI form.
        var component = new SchComponent { Name = "SENSOR", Description = "80\u00b5A sensor" };
        component.AddLabel(new SchLabel { Text = "\u5149", Location = new CoordPoint(Coord.FromMils(0), Coord.FromMils(0)) });
        component.AddParameter(new SchParameter { Name = "Range", Value = "-30\u00b0C" });
        var library = new SchLibrary();
        library.Add(component);

        var saved = Write(library);

        // Each byte read back as one character, so the UTF-8 forms show as their bytes.
        var latin1 = Encoding.Latin1;
        var streams = AltiumResaveComparison.Streams(saved);
        var header = latin1.GetString(streams["FileHeader"]);
        Assert.Contains("|%UTF8%CompDescr0=80\u00c2\u00b5A sensor|||CompDescr0=80\u00b5A sensor|", header);
        var data = latin1.GetString(streams["SENSOR/Data"]);
        Assert.Contains("|%UTF8%ComponentDescription=80\u00c2\u00b5A sensor|||ComponentDescription=80\u00b5A sensor|", data);
        Assert.Contains("|%UTF8%Text=\u00e5\u0085\u0089|||Text=?|", data);
        Assert.Contains("|%UTF8%Text=-30\u00c2\u00b0C|||Text=-30\u00b0C|", data);

        var reread = (SchComponent)Read(saved).Components.Single();
        Assert.Equal("80\u00b5A sensor", reread.Description);
        Assert.Equal("\u5149", reread.Labels.Cast<SchLabel>().Single().Text);
        Assert.Equal("-30\u00b0C", reread.Parameters.Cast<SchParameter>().Single(p => p.Name == "Range").Value);
    }
}
