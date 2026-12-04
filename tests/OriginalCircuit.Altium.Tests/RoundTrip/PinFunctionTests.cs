using System.IO.Compression;
using System.Text;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// A pin's "Functions" property (the roles a multi-function pin can take) is stored beside the component's records,
/// in its PinFunctionData stream: a header, then per pin (named by its index) a compressed UTF-16 parameter block
/// <c>|PINDEFINEDFUNCTIONSCOUNT=n|PINDEFINEDFUNCTION1=..|..</c>. The fixture was saved by Altium Designer.
/// </summary>
public sealed class PinFunctionTests
{
    private const string Component = "MICROCHIP ATTINY4-MAHR UDFN8";

    private static string FixturePath(string suffix = " _ FUNCTIONS")
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData", $"SCH - MCU - ATTINY - MICROCHIP ATTINY4-MAHR UDFN8{suffix}.SchLib");
    }

    private static SchLibrary Read(byte[] file) => new SchLibReader().Read(new MemoryStream(file));

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    // The stream's header text, then each entry's name and inflated content.
    private static (string Header, List<(string Name, byte[] Content)> Entries)? PinFunctionData(byte[] file, string storage)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        if (!root.OpenStorage(storage).TryReadStreamData("PinFunctionData", out var data))
            return null;

        var headerLength = BitConverter.ToInt32(data, 0);
        var header = Encoding.ASCII.GetString(data, 4, headerLength).TrimEnd('\0');
        var entries = new List<(string, byte[])>();
        for (var pos = 4 + headerLength; pos < data.Length;)
        {
            var length = BitConverter.ToInt32(data, pos) & 0xFFFFFF;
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

    [Fact]
    public void PinFunctions_AreRead()
    {
        var component = (SchComponent)Read(File.ReadAllBytes(FixturePath())).Components.Single();

        var functions = component.Pins.Cast<SchPin>().ToDictionary(p => p.Name!, p => p.Functions);
        Assert.Equal(["TC0_OCA", "EXINT_PCINT0", "AC_AIN0"], functions["PB0"]);
        Assert.Equal(["TC0_OCB", "EXINT_PCINT1", "AC_AIN1"], functions["PB1"]);
        Assert.Equal(["TC0_T", "EXINT_INT0", "EXINT_PCINT2"], functions["PB2"]);
        Assert.Equal(["EXINT_PCINT3"], functions["PB3"]);
        Assert.Empty(functions["GND"]);
        Assert.Empty(functions["VCC"]);
    }

    [Fact]
    public void PinFunctions_SurviveSaving_AsAltiumWroteThem()
    {
        var original = File.ReadAllBytes(FixturePath());

        var saved = Write(Read(original));

        // The same header and the same entries, inflating to the same bytes (only the zlib encoding may differ).
        var expected = PinFunctionData(original, Component)!.Value;
        var actual = PinFunctionData(saved, Component)!.Value;
        Assert.Equal("|HEADER=PinFunctionData|Weight=4", expected.Header);
        Assert.Equal(expected.Header, actual.Header);
        Assert.Equal(expected.Entries.Select(e => e.Name), actual.Entries.Select(e => e.Name));
        for (var i = 0; i < expected.Entries.Count; i++)
            Assert.Equal(expected.Entries[i].Content, actual.Entries[i].Content);
    }

    [Fact]
    public void PinWithoutFunctions_WritesNoPinFunctionData()
    {
        var saved = Write(Read(File.ReadAllBytes(FixturePath(suffix: ""))));

        Assert.Null(PinFunctionData(saved, Component));
    }

    [Fact]
    public void PinFunctions_OnASymbolBuiltInCode_AreWrittenAsAltiumWritesThem()
    {
        var component = new SchComponent { Name = "MCU" };
        component.AddPin(new SchPin { Designator = "1", Name = "PA0" });
        component.AddPin(new SchPin { Designator = "2", Name = "PA1", Functions = ["UART_TX", "SPI_MOSI"] });
        var library = new SchLibrary();
        library.Add(component);

        var saved = Write(library);

        var (header, entries) = PinFunctionData(saved, "MCU")!.Value;
        Assert.Equal("|HEADER=PinFunctionData|Weight=1", header);
        var (name, content) = Assert.Single(entries);
        Assert.Equal("1", name); // the pin's index among the component's pins
        var text = "|PINDEFINEDFUNCTIONSCOUNT=2|PINDEFINEDFUNCTION1=UART_TX|PINDEFINEDFUNCTION2=SPI_MOSI";
        Assert.Equal([.. BitConverter.GetBytes(text.Length * 2), .. Encoding.Unicode.GetBytes(text)], content);

        var read = (SchComponent)Read(saved).Components.Single();
        Assert.Equal(["UART_TX", "SPI_MOSI"], ((SchPin)read.Pins[1]).Functions);
        Assert.Empty(((SchPin)read.Pins[0]).Functions);
    }

    // A schematic Altium Designer saved with a symbol placed on it: a placed pin keeps its functions in its own
    // record (|PinDefinedFunctionsCount=n|PinDefinedFunction1=..), a non-ANSI one also as %UTF8%.
    private static string PlacedFixturePath() =>
        Path.Combine(Path.GetDirectoryName(FixturePath())!, "Pin Functions Placed.SchDoc");

    [Fact]
    public void PlacedPinFunctions_AreRead()
    {
        var document = new SchDocReader().Read(new MemoryStream(File.ReadAllBytes(PlacedFixturePath())));

        var pins = ((SchComponent)document.Components.Single()).Pins.Cast<SchPin>().ToDictionary(p => p.Name!);
        Assert.Equal(["UART1_TX", "SPI1_MOSI", "TIM2_CH1"], pins["PA0"].Functions);
        Assert.Empty(pins["PA1"].Functions);
        Assert.Equal(["ADC1_IN2"], pins["PA2"].Functions);
        Assert.Equal(["I2C1_SDA", "Résumé_Ω"], pins["PA3"].Functions);
    }

    [Fact]
    public void PlacedPinFunctions_OnASchematicBuiltInCode_AreWrittenAndReadBack()
    {
        var component = new SchComponent { Name = "MCU" };
        component.AddParameter(new SchParameter { Name = "Designator", Value = "U1" });
        component.AddPin(new SchPin { Designator = "1", Name = "PA0", Functions = ["UART_TX", "Résumé_Ω"] });
        component.AddPin(new SchPin { Designator = "2", Name = "PA1" });
        var document = new SchDocument();
        document.AddComponent(component);

        using var ms = new MemoryStream();
        new SchDocWriter().Write(document, ms);
        var read = new SchDocReader().Read(new MemoryStream(ms.ToArray()));

        var pins = ((SchComponent)read.Components.Single()).Pins.Cast<SchPin>().ToList();
        Assert.Equal(["UART_TX", "Résumé_Ω"], pins[0].Functions);
        Assert.Empty(pins[1].Functions);
    }
}
