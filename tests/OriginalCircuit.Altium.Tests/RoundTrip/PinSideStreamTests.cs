using System.IO.Compression;
using System.Text;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// The pin data a schematic library keeps beside a component's records, in its pin side streams (PinFrac, PinDesc,
/// PinMiscData, PinTextData, PinWideText, PinSymbolLineWidth, PinPackageLength, PinPropagationDelay, PinFunctionData,
/// PinVerticalMarginData): each holds an entry for each pin that needs one, named by the pin's index. The expected
/// content follows Altium Designer's own library exporter, and <c>TestData/Pin Side Streams.SchLib</c> is Altium
/// Designer's save of <see cref="PinSideStreamSymbol.Build"/>.
/// </summary>
public sealed class PinSideStreamTests
{
    private static string TestDataPath(string name)
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData", name);
    }

    private static string AltiumSavePath => TestDataPath("Pin Side Streams.SchLib");

    private static SchLibrary Read(byte[] file) => new SchLibReader().Read(new MemoryStream(file));

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    // A side stream's header text, then each entry's name and inflated content; null when the stream is not there.
    private static (string Header, List<(string Name, byte[] Content)> Entries)? SideStream(byte[] file, string storage, string stream)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        if (!root.OpenStorage(storage).TryReadStreamData(stream, out var data))
            return null;

        var headerLength = BitConverter.ToInt32(data, 0);
        var header = Encoding.ASCII.GetString(data, 4, headerLength).TrimEnd('\0');
        var entries = new List<(string, byte[])>();
        for (var pos = 4 + headerLength; pos < data.Length;)
        {
            var length = BitConverter.ToInt32(data, pos) & 0xFFFFFF;
            Assert.Equal(0x01, data[pos + 3]);
            var entry = data.AsSpan(pos + 4, length);
            Assert.Equal(0xD0, entry[0]);
            var name = Encoding.ASCII.GetString(entry.Slice(2, entry[1]));
            var compressedLength = BitConverter.ToInt32(entry[(2 + entry[1])..]);
            using var inflated = new MemoryStream();
            using (var zlib = new ZLibStream(new MemoryStream(entry.Slice(6 + entry[1], compressedLength).ToArray()),
                       CompressionMode.Decompress))
                zlib.CopyTo(inflated);
            entries.Add((name, inflated.ToArray()));
            pos += 4 + length;
        }
        return (header, entries);
    }

    private static byte[] Unicode(string text) => [.. BitConverter.GetBytes(text.Length * 2), .. Encoding.Unicode.GetBytes(text)];

    private static void AssertEntries(byte[] file, string stream, params (string Name, byte[] Content)[] expected)
    {
        var (header, entries) = SideStream(file, PinSideStreamSymbol.Name, stream)
            ?? throw new Xunit.Sdk.XunitException($"{stream} is missing");
        Assert.Equal($"|HEADER={stream}|Weight={expected.Length}", header);
        Assert.Equal(expected.Select(e => e.Name), entries.Select(e => e.Name));
        for (var i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i].Content, entries[i].Content);
    }

    [Fact]
    public void SideStreams_OfASymbolBuiltInCode_AreWrittenAsAltiumWritesThem()
    {
        var saved = Write(PinSideStreamSymbol.Build());

        // Pin 1's location and length below one DXP unit (10 mil); a negative coordinate has a negative fraction.
        AssertEntries(saved, "PinFrac", ("1", [.. BitConverter.GetBytes(5000), .. BitConverter.GetBytes(-5000), .. BitConverter.GetBytes(2500)]));
        // What the binary record cannot hold of a description longer than 254 characters, in ASCII.
        AssertEntries(saved, "PinDesc", ("2", [.. BitConverter.GetBytes(46), .. Encoding.ASCII.GetBytes(PinSideStreamSymbol.LongDescription[254..])]));
        // The pair swap id, with '|' written as '¦'.
        AssertEntries(saved, "PinMiscData", ("3", Unicode("|PAIRSWAPID=PAIR¦A")));
        // Custom text settings, the name's then the designator's: a settings byte (custom position 1, turns with the
        // component 2, quarter turns << 2, custom font 0x10), the horizontal margin when the position is custom, the
        // font id and colour when the font is. A font id past the font table is saved as 1.
        AssertEntries(saved, "PinTextData",
            ("4", [0x17, .. BitConverter.GetBytes(500000), .. BitConverter.GetBytes((short)2), .. BitConverter.GetBytes(255), 0x00]),
            ("5", [0x00, 0x1D, .. BitConverter.GetBytes(300000), .. BitConverter.GetBytes((short)1), .. BitConverter.GetBytes(0x00FF00)]),
            ("8", [0x10, .. BitConverter.GetBytes((short)1), .. BitConverter.GetBytes(0), 0x00]));
        // Texts a binary record cannot hold: 254 characters or more, or not plain ASCII.
        AssertEntries(saved, "PinWideText",
            ("2", Unicode("|DESC=" + PinSideStreamSymbol.LongDescription)),
            ("6", Unicode("|NAME=IN–|DESIG=Ω1|SWAPID=SWAP–A|DEFVALUE=µA")),
            ("9", Unicode("|NAME=" + PinSideStreamSymbol.LongName)));
        AssertEntries(saved, "PinSymbolLineWidth", ("7", Unicode("|SYMBOL_LINEWIDTH=1")));
        // In internal units (10000 to the mil).
        AssertEntries(saved, "PinPackageLength", ("7", Unicode("|PINPACKAGELENGTH=1234000")));
        // In seconds, in .NET's "E" format.
        AssertEntries(saved, "PinPropagationDelay", ("7", Unicode("|PINPROPAGATIONDELAY=1.500000E-009")));
        // The selected functions, then the defined ones.
        AssertEntries(saved, "PinFunctionData", ("8", Unicode(
            "|PINSELECTEDFUNCTIONSCOUNT=1|PINSELECTEDFUNCTION1=SPI_MOSI" +
            "|PINDEFINEDFUNCTIONSCOUNT=2|PINDEFINEDFUNCTION1=UART_TX|PINDEFINEDFUNCTION2=SPI_MOSI")));
        // Each text with a custom position, even with a zero margin, in internal units.
        AssertEntries(saved, "PinVerticalMarginData",
            ("4", Unicode("|PINNAMEVERTICALMARGIN=200000")),
            ("5", Unicode("|PINDESIGNATORVERTICALMARGIN=0")));
    }

    [Fact]
    public void BinaryPinRecord_HoldsTheFirst254Characters_AndTheSwapIds()
    {
        var saved = Write(PinSideStreamSymbol.Build());
        var read = Pins(saved);

        Assert.Equal(PinSideStreamSymbol.LongDescription, read[2].Description);
        Assert.Equal(PinSideStreamSymbol.LongName, read[9].Name);
        Assert.Equal("GRP1", read[3].SwapIdPin);
        Assert.Equal("2", read[3].SwapIdPart);
        Assert.Equal("5", read[3].SwapIdSequence);

        // Without its side streams, a pin keeps what the binary record holds.
        var data = AltiumResaveComparison.Streams(saved)[PinSideStreamSymbol.Name + "/Data"];
        var record = Encoding.Latin1.GetString(data);
        Assert.Contains("þ" + PinSideStreamSymbol.LongDescription[..254], record); // Pascal string, 254 characters
        Assert.DoesNotContain(PinSideStreamSymbol.LongDescription[..255], record);
        Assert.Contains("\u0004GRP1\u00052|&|5", record);
    }

    [Fact]
    public void SideStreams_AreReadBack()
    {
        var pins = Pins(Write(PinSideStreamSymbol.Build()));
        AssertPins(pins, designatorFontOfPin5: 1);
    }

    [Fact]
    public void AltiumDesignersSave_HoldsEverySideStreamValue()
    {
        var pins = Pins(File.ReadAllBytes(AltiumSavePath));
        AssertPins(pins, designatorFontOfPin5: 1);
    }

    [Fact]
    public void SymbolBuiltInCode_IsSavedAsAltiumDesignerSavesIt()
    {
        var saved = Write(PinSideStreamSymbol.Build());

        Assert.Empty(AltiumResaveComparison.Differences(File.ReadAllBytes(AltiumSavePath), saved));
    }

    [Fact]
    public void ComponentReadWithoutVerticalMargins_KeepsLeavingThemOut_UntilOneIsSet()
    {
        // A library saved before Altium kept vertical margins: custom positions in PinTextData, no
        // PinVerticalMarginData stream.
        var file = WithoutStream(Write(PinSideStreamSymbol.Build()), "PinVerticalMarginData");

        var library = Read(file);
        var saved = Write(library);
        Assert.Null(SideStream(saved, PinSideStreamSymbol.Name, "PinVerticalMarginData"));
        Assert.Equal(file.Length, saved.Length);

        var pin = (SchPin)library.Components.Single().Pins[5];
        pin.DesignatorCustomPositionVerticalMargin = Coord.FromMils(10);
        AssertEntries(Write(library), "PinVerticalMarginData",
            ("4", Unicode("|PINNAMEVERTICALMARGIN=0")),
            ("5", Unicode("|PINDESIGNATORVERTICALMARGIN=100000")));
    }

    [Fact]
    public void OlderFormatLibrary_PinTextSettings_AreRead_AndGetVerticalMargins()
    {
        var original = File.ReadAllBytes(OlderFormatFixtures.OriginalOf("SCH - COMPARATOR - TI LMx93.SchLib"));

        // Its PinTextData gives six pins a custom name position (30 or 50 mil from the pin) and font; the other two
        // pins have none.
        var pins = Read(original).Components.Single().Pins.Cast<SchPin>().ToList();
        var names = pins.Select(p => (p.NamePositionMode, p.NameCustomPositionMargin, p.NameFontMode, p.NameCustomFontId,
            p.DesignatorPositionMode, p.DesignatorFontMode)).ToList();
        var mil30 = Coord.FromMils(30);
        var mil50 = Coord.FromMils(50);
        Assert.Equal(
        [
            (1, mil30, 1, 3, 0, 0), (1, mil30, 1, 3, 0, 0), (0, Coord.Zero, 0, 0, 0, 0), (1, mil50, 1, 1, 0, 0),
            (1, mil30, 1, 3, 0, 0), (1, mil30, 1, 3, 0, 0), (1, mil50, 1, 2, 0, 0), (0, Coord.Zero, 0, 0, 0, 0),
        ], names);

        // Altium Designer gives each of them a vertical margin when it saves the library.
        var (header, entries) = SideStream(Write(Read(original)), "TI LMx93", "PinVerticalMarginData")!.Value;
        Assert.Equal("|HEADER=PinVerticalMarginData|Weight=6", header);
        Assert.All(entries, e => Assert.Equal(Unicode("|PINNAMEVERTICALMARGIN=0"), e.Content));
    }

    [Fact]
    public void OlderFormatLibrary_WideText_IsRead()
    {
        var original = File.ReadAllBytes(OlderFormatFixtures.OriginalOf("SCH - ADC - TI ADS1240.SchLib"));

        var names = Read(original).Components.Single().Pins.Select(p => p.Name).ToList();
        Assert.Contains(names, n => n!.Contains('–'));
    }

    [Fact]
    public void PlacedPinTextSettings_AreRead()
    {
        // A schematic keeps a placed pin's custom text settings in its record: PinName_PositionConglomerate=17 (custom
        // position and font), Name_CustomPosition_Margin in DXP units, Name_CustomFontID.
        var document = new SchDocReader().Read(new MemoryStream(File.ReadAllBytes(TestDataPath("DAC.SchDoc"))));

        var pin = document.Components.Cast<SchComponent>().SelectMany(c => c.Pins.Cast<SchPin>())
            .First(p => p.Name == "V+" && p.Designator == "5");
        Assert.Equal(1, pin.NamePositionMode);
        Assert.Equal(0, pin.NameCustomPositionRotationAnchor);
        Assert.Equal(0, pin.NameCustomPositionRotationRelative);
        Assert.Equal(Coord.FromMils(50), pin.NameCustomPositionMargin);
        Assert.Equal(1, pin.NameFontMode);
        Assert.Equal(1, pin.NameCustomFontId);
        Assert.Equal(0, pin.DesignatorPositionMode);
        Assert.Equal(0, pin.DesignatorFontMode);
        // Its swap part field is "|&|": no part, no part-pin.
        Assert.Equal("|&|", SchPinSideStreams.SwapIdPartAndPartPin(pin));
    }

    [Fact]
    public void PlacedPinTextSettings_OnASchematicBuiltInCode_AreWrittenAndReadBack()
    {
        var component = new SchComponent { Name = "AMP" };
        component.AddParameter(new SchParameter { Name = "Designator", Value = "U1" });
        foreach (var pin in PinSideStreamSymbol.Build().Components.Single().Pins.Cast<SchPin>())
            component.AddPin(pin);
        var document = new SchDocument();
        document.AddComponent(component);

        using var ms = new MemoryStream();
        new SchDocWriter().Write(document, ms);
        var pins = ((SchComponent)new SchDocReader().Read(new MemoryStream(ms.ToArray())).Components.Single())
            .Pins.Cast<SchPin>().ToList();

        var name = pins[4];
        Assert.Equal((1, 1, 1, 1), (name.NamePositionMode, name.NameCustomPositionRotationAnchor,
            name.NameCustomPositionRotationRelative, name.NameFontMode));
        Assert.Equal((Coord.FromMils(50), Coord.FromMils(20)), (name.NameCustomPositionMargin, name.NameCustomPositionVerticalMargin));
        Assert.Equal((2, 255), (name.NameCustomFontId, name.NameCustomColor));
        var designator = pins[5];
        Assert.Equal((1, 0, 3, 1), (designator.DesignatorPositionMode, designator.DesignatorCustomPositionRotationAnchor,
            designator.DesignatorCustomPositionRotationRelative, designator.DesignatorFontMode));
        Assert.Equal((7, 0x00FF00), (designator.DesignatorCustomFontId, designator.DesignatorCustomColor));
        Assert.Equal(("GRP1", "2", "5"), (pins[3].SwapIdPin, pins[3].SwapIdPart, pins[3].SwapIdSequence));
        Assert.Equal("|&|", SchPinSideStreams.SwapIdPartAndPartPin(pins[0]));
        Assert.Equal((Coord.FromMils(123.4), 1.5e-9), (pins[7].PinPackageLength, pins[7].PinPropagationDelay));
        Assert.Equal((0, 0, 0, 0), (pins[0].NamePositionMode, pins[0].NameFontMode, pins[0].DesignatorPositionMode,
            pins[0].DesignatorFontMode));
    }

    private static List<SchPin> Pins(byte[] file) => Read(file).Components.Single().Pins.Cast<SchPin>().ToList();

    private static void AssertPins(List<SchPin> pins, int designatorFontOfPin5)
    {
        Assert.Equal(10, pins.Count);

        Assert.Equal(Coord.FromMils(100.5), pins[1].Location.X);
        Assert.Equal(Coord.FromMils(-200.5), pins[1].Location.Y);
        Assert.Equal(Coord.FromMils(30.25), pins[1].Length);

        Assert.Equal(PinSideStreamSymbol.LongDescription, pins[2].Description);

        // Altium writes the '|' as '¦' and, reading this stream, leaves it so.
        Assert.Equal("PAIR¦A", pins[3].SwapIdPair);
        Assert.Equal("GRP1", pins[3].SwapIdPin);
        Assert.Equal("2", pins[3].SwapIdPart);
        Assert.Equal("5", pins[3].SwapIdSequence);

        var name = pins[4];
        Assert.Equal((1, 1, 1, 1), (name.NamePositionMode, name.NameCustomPositionRotationAnchor,
            name.NameCustomPositionRotationRelative, name.NameFontMode));
        Assert.Equal(Coord.FromMils(50), name.NameCustomPositionMargin);
        Assert.Equal(Coord.FromMils(20), name.NameCustomPositionVerticalMargin);
        Assert.Equal((2, 255), (name.NameCustomFontId, name.NameCustomColor));
        Assert.Equal((0, 0), (name.DesignatorPositionMode, name.DesignatorFontMode));

        var designator = pins[5];
        Assert.Equal((0, 0), (designator.NamePositionMode, designator.NameFontMode));
        Assert.Equal((1, 0, 3, 1), (designator.DesignatorPositionMode, designator.DesignatorCustomPositionRotationAnchor,
            designator.DesignatorCustomPositionRotationRelative, designator.DesignatorFontMode));
        Assert.Equal(Coord.FromMils(30), designator.DesignatorCustomPositionMargin);
        Assert.Equal(Coord.Zero, designator.DesignatorCustomPositionVerticalMargin);
        Assert.Equal((designatorFontOfPin5, 0x00FF00), (designator.DesignatorCustomFontId, designator.DesignatorCustomColor));

        Assert.Equal(("IN–", "Ω1", "SWAP–A", "µA"), (pins[6].Name, pins[6].Designator, pins[6].SwapIdPin, pins[6].DefaultValue));

        Assert.Equal(1, pins[7].SymbolLineWidth);
        Assert.Equal(Coord.FromMils(123.4), pins[7].PinPackageLength);
        Assert.Equal(1.5e-9, pins[7].PinPropagationDelay);

        Assert.Equal(["UART_TX", "SPI_MOSI"], pins[8].Functions);
        Assert.Equal(["SPI_MOSI"], pins[8].SelectedFunctions);
        Assert.Equal((0, 1, 1), (pins[8].NamePositionMode, pins[8].NameFontMode, pins[8].NameCustomFontId));

        Assert.Equal(PinSideStreamSymbol.LongName, pins[9].Name);

        // The plain pin has none of it.
        Assert.Equal((0, 0, 0, 0), (pins[0].NamePositionMode, pins[0].NameFontMode, pins[0].DesignatorPositionMode,
            pins[0].DesignatorFontMode));
        Assert.Empty(pins[0].Functions);
        Assert.Equal(0, pins[0].PinPropagationDelay);
    }

    private static byte[] WithoutStream(byte[] file, string stream)
    {
        var copy = new MemoryStream();
        copy.Write(file);
        using (var root = RootStorage.Open(copy, StorageModeFlags.LeaveOpen))
        {
            root.OpenStorage(PinSideStreamSymbol.Name).Delete(stream);
            root.Flush();
        }
        // Re-save through the writer so the file is laid out as the writer lays out any library.
        return Write(Read(copy.ToArray()));
    }
}

/// <summary>
/// A symbol whose pins need every pin side stream: pin 0 needs none; 1 has fractional coordinates; 2 a 300-character
/// description; 3 a pair swap id with a '|' and the other swap ids; 4 a custom name position and font; 5 a custom
/// designator position, and a custom designator font past the font table; 6 texts that are not plain ASCII; 7 a symbol
/// line width, package length and propagation delay; 8 functions, selected functions and a custom name font; 9 a
/// 260-character name.
/// </summary>
internal static class PinSideStreamSymbol
{
    public const string Name = "PIN SIDE STREAMS";

    public static readonly string LongDescription = string.Concat(Enumerable.Repeat("ABCDEFGHIJ", 30));

    public static readonly string LongName = string.Concat(Enumerable.Range(0, 26).Select(i => $"LONGNAME{i:D2}"));

    public static SchLibrary Build()
    {
        var library = new SchLibrary();
        var arial = library.AddFont("Arial", 8);
        var component = new SchComponent { Name = Name, Description = "Pin side streams", DesignatorPrefix = "U", Comment = "SIDE" };
        component.AddRectangle(new SchRectangle
        {
            Corner1 = new CoordPoint(Coord.FromMils(0), Coord.FromMils(-1000)),
            Corner2 = new CoordPoint(Coord.FromMils(400), Coord.FromMils(100)),
        });

        SchPin Pin(int index, string name) => new()
        {
            Designator = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Name = name,
            Location = new CoordPoint(Coord.FromMils(0), Coord.FromMils(-100 * index)),
            Length = Coord.FromMils(100),
            Orientation = PinOrientation.Left,
            ShowName = true,
            ShowDesignator = true,
        };

        component.AddPin(Pin(0, "PLAIN"));

        var fractional = Pin(1, "FRAC");
        fractional.Location = new CoordPoint(Coord.FromMils(100.5), Coord.FromMils(-200.5));
        fractional.Length = Coord.FromMils(30.25);
        component.AddPin(fractional);

        var described = Pin(2, "DESC");
        described.Description = LongDescription;
        component.AddPin(described);

        var swapped = Pin(3, "SWAP");
        swapped.SwapIdPair = "PAIR|A";
        swapped.SwapIdPin = "GRP1";
        swapped.SwapIdPart = "2";
        swapped.SwapIdSequence = "5";
        component.AddPin(swapped);

        var name = Pin(4, "NAMETEXT");
        name.NamePositionMode = 1;
        name.NameCustomPositionMargin = Coord.FromMils(50);
        name.NameCustomPositionVerticalMargin = Coord.FromMils(20);
        name.NameCustomPositionRotationRelative = 1;
        name.NameCustomPositionRotationAnchor = 1;
        name.NameFontMode = 1;
        name.NameCustomFontId = arial;
        name.NameCustomColor = 255;
        component.AddPin(name);

        var designator = Pin(5, "DESIGTEXT");
        designator.DesignatorPositionMode = 1;
        designator.DesignatorCustomPositionMargin = Coord.FromMils(30);
        designator.DesignatorCustomPositionRotationRelative = 3;
        designator.DesignatorFontMode = 1;
        designator.DesignatorCustomFontId = 7;
        designator.DesignatorCustomColor = 0x00FF00;
        component.AddPin(designator);

        var wide = Pin(6, "IN–");
        wide.Designator = "Ω1";
        wide.SwapIdPin = "SWAP–A";
        wide.DefaultValue = "µA";
        component.AddPin(wide);

        var electrical = Pin(7, "ELEC");
        electrical.SymbolLineWidth = 1;
        electrical.PinPackageLength = Coord.FromMils(123.4);
        electrical.PinPropagationDelay = 1.5e-9;
        component.AddPin(electrical);

        var functions = Pin(8, "FUNC");
        functions.Functions = ["UART_TX", "SPI_MOSI"];
        functions.SelectedFunctions = ["SPI_MOSI"];
        functions.NameFontMode = 1;
        functions.NameCustomFontId = 1;
        component.AddPin(functions);

        component.AddPin(Pin(9, LongName));

        library.Add(component);
        return library;
    }
}
