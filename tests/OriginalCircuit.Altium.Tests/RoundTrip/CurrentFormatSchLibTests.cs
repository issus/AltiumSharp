using System.Text;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;
using Xunit;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// Schematic libraries Altium Designer saved in the current format are written back as they were stored. Each library
/// in <c>TestData/Current Format SchLib</c> holds records the writer once changed: IEEE symbols and parameters with
/// keys in Altium's order, a fractional symbol scale, parameters that are not auto-positioned or whose name and value
/// are both read-only, elliptical arcs that end at 0°, a component with no sheet part file name, and pins whose swap
/// part has no part-pin delimiter. A record built in code gets its keys in the order Altium Designer writes them.
/// </summary>
public sealed class CurrentFormatSchLibTests
{
    private static string Folder => Path.Combine(OlderFormatFixtures.RepositoryRoot, "TestData", "Current Format SchLib");

    private static string Fixture(string name) => Path.Combine(Folder, name);

    private static SchLibrary Read(byte[] file) => new SchLibReader().Read(new MemoryStream(file));

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static SchComponent ReadComponent(string name) =>
        (SchComponent)Assert.Single(Read(File.ReadAllBytes(Fixture(name))).Components);

    public static TheoryData<string> Libraries()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Folder).OrderBy(f => f, StringComparer.Ordinal))
            data.Add(Path.GetFileName(file));
        return data;
    }

    [Theory]
    [MemberData(nameof(Libraries))]
    public void Library_IsWrittenBackAsItWasStored(string name)
    {
        var original = File.ReadAllBytes(Fixture(name));

        var saved = Write(Read(original));

        Assert.Empty(AltiumResaveComparison.Differences(original, saved));
    }

    [Fact]
    public void SymbolScaleFactor_IsALengthWithItsFraction()
    {
        var component = ReadComponent("SCH - BUFFERS - ON SEMI NC7WZ17P6X.SCHLIB");

        var symbol = (SchSymbol)component.Symbols[0];

        // ScaleFactor=7, ScaleFactor_Frac=50000: 7.5 DXP units.
        Assert.Equal(Coord.FromMils(75), symbol.ScaleFactor);
    }

    [Fact]
    public void Parameters_KeepTheirAutoPositionAndReadOnlyState()
    {
        var stm32 = ReadComponent("SCH - ARM CORTEX - ST STM32F405RGT6 64PIN.SchLib");
        Assert.False(Parameter(stm32, "Designator").AutoPosition);
        Assert.False(Parameter(stm32, "Comment").AutoPosition);

        var encoder = ReadComponent("SCH - ENCODER - BOURNS PEC11R-4315F-S0012.SchLib");
        var supplier = Parameter(encoder, "Supplier 1");
        Assert.Equal(SchParameterReadOnlyState.NameAndValue, supplier.ReadOnlyState);
        Assert.True(supplier.NameIsReadOnly);
        Assert.True(supplier.ValueIsReadOnly);
        Assert.True(supplier.AutoPosition);
        Assert.True(supplier.AllowDatabaseSynchronize);
        Assert.True(supplier.AllowLibrarySynchronize);
    }

    [Fact]
    public void Component_WithNoSheetPartFileName_KeepsNone()
    {
        var component = ReadComponent("SCH - POWER - SWITCHMODE - TI LM3481.SCHLIB");

        Assert.Null(component.SheetPartFileName);
        Assert.Equal("*", component.TargetFileName);
    }

    [Fact]
    public void Pin_WithASwapPartAlone_IsWrittenWithoutTheDelimiter()
    {
        var component = ReadComponent("SCH - CONNECTOR - HDMI - WURTH HDMI 685119134923.SchLib");
        var pin = (SchPin)component.Pins[0];
        Assert.Equal("1", pin.SwapIdPart);
        Assert.Equal(string.Empty, pin.SwapIdSequence);

        // A new pin's swap part field is the bare delimiter; a part-pin added to a pin read without one brings it back.
        Assert.Equal("|&|", SwapField(new SchPin()));
        Assert.Equal("1", SwapField(pin));
        pin.SwapIdSequence = "2";
        Assert.Equal("1|&|2", SwapField(pin));
    }

    [Fact]
    public void RecordsBuiltInCode_HaveTheirKeysInAltiumOrder()
    {
        var component = new SchComponent { Name = "C" };
        component.AddSymbol(new SchSymbol
        {
            SymbolType = 13,
            Location = new CoordPoint(Coord.FromMils(-110), Coord.FromMils(60)),
            ScaleFactor = Coord.FromMils(75),
            Orientation = 1,
            LineWidth = 1,
            Color = 0xFF0000,
            IsMirrored = true,
            OwnerPartId = 1
        });
        component.AddParameter(new SchParameter
        {
            Name = "Value",
            Value = "10k",
            Location = new CoordPoint(Coord.FromMils(10), Coord.FromMils(20)),
            Orientation = 1,
            Justification = SchTextJustification.MiddleCenter,
            IsMirrored = true,
            ReadOnlyState = SchParameterReadOnlyState.NameAndValue,
            AutoPosition = false,
            AllowLibrarySynchronize = false,
            UniqueId = "PARAMID1"
        });
        var library = new SchLibrary();
        library.Add(component);

        var records = Records(Write(library), "C");

        Assert.Contains("|RECORD=3|IsNotAccesible=T|OwnerPartId=1|Symbol=13|Location.X=-11|Location.Y=6|ScaleFactor=7" +
            "|ScaleFactor_Frac=50000|Orientation=1|LineWidth=1|Color=16711680|Mirror=T", records);
        Assert.Contains("|RECORD=41|IndexInSheet=1|OwnerPartId=-1|Location.X=1|Location.Y=2|Orientation=1|Justification=4" +
            "|Color=8388608|FontID=1|IsHidden=T|Text=10k|Name=Value|ReadOnlyState=3|UniqueID=PARAMID1" +
            "|NotAllowLibrarySynchronize=T|NotAutoPosition=T|IsMirrored=T", records);
    }

    private static SchParameter Parameter(SchComponent component, string name) =>
        component.Parameters.Cast<SchParameter>().Single(p => p.Name == name);

    private static string SwapField(SchPin pin) =>
        OriginalCircuit.Altium.Serialization.SchPinSideStreams.SwapIdPartAndPartPin(pin);

    // The text records of a component's Data stream.
    private static List<string> Records(byte[] file, string storage)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        var data = root.OpenStorage(storage).ReadStreamData("Data");
        var records = new List<string>();
        for (var pos = 0; pos + 4 <= data.Length;)
        {
            var header = BitConverter.ToInt32(data, pos);
            var length = header & 0xFFFFFF;
            if (header >> 24 == 0)
                records.Add(Encoding.Latin1.GetString(data, pos + 4, length).TrimEnd('\0'));
            pos += 4 + length;
        }
        return records;
    }
}
