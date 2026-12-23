using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// A schematic document built in code must be written as Altium Designer writes a new sheet with the same objects
/// placed on it, and the edits made to a document read from a file must be written while everything else in it is
/// kept as read. The reference is <c>Pin Functions Placed.SchDoc</c>, a sheet Altium Designer (Develop 26.8)
/// created with one symbol placed on it; Altium Designer re-saves the documents these tests write with the same
/// records (it gives each placed pin's PinUniqueId parameter a new UniqueID on every load, its own files included).
/// </summary>
public sealed partial class SchDocAuthoringTests
{
    [GeneratedRegex(@"UniqueID=[A-Z]{8}")]
    private static partial Regex UniqueIdPattern();

    [GeneratedRegex(@"Text=[A-Z]{8}\|Name=PinUniqueId")]
    private static partial Regex PinUniqueIdTextPattern();

    private static string FixturePath()
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData", "Pin Functions Placed.SchDoc");
    }

    private static byte[] Write(SchDocument document)
    {
        using var ms = new MemoryStream();
        new SchDocWriter().Write(document, ms);
        return ms.ToArray();
    }

    private static SchDocument Read(byte[] file) => new SchDocReader().Read(new MemoryStream(file));

    private static CoordPoint P(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

    // The records of a stream (the header first) as their parameter text, the random UniqueIDs masked when asked.
    private static List<string> Records(byte[] file, string stream = "FileHeader", bool maskIds = true)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        var data = root.ReadStreamData(stream);
        var records = new List<string>();
        for (var pos = 0; pos + 4 <= data.Length;)
        {
            var length = BitConverter.ToInt32(data, pos) & 0xFFFFFF;
            var text = Encoding.Latin1.GetString(data, pos + 4, length).TrimEnd('\0');
            if (maskIds)
                text = PinUniqueIdTextPattern().Replace(UniqueIdPattern().Replace(text, "UniqueID=X"), "Text=X|Name=PinUniqueId");
            records.Add(text);
            pos += 4 + length;
        }
        return records;
    }

    /// <summary>The symbol of the reference sheet, built in code: MCU_FUNCS placed at (2000, 2000) mil as U1.</summary>
    private static SchComponent PlacedSymbol()
    {
        var component = new SchComponent { Name = "MCU_FUNCS", Location = P(2000, 2000), Comment = "MCU_FUNCS" };
        component.AddParameter(new SchParameter
        {
            Name = "Designator", Value = "U1", Location = P(1950, 2050), IsVisible = true, IsReadOnly = true,
        });
        component.AddRectangle(new SchRectangle
        {
            Corner1 = P(2000, 1600), Corner2 = P(2800, 2100), Color = 128, FillColor = 11599871, IsFilled = true,
        });
        string[][] functions = [["UART1_TX", "SPI1_MOSI", "TIM2_CH1"], [], ["ADC1_IN2"], ["I2C1_SDA", "Résumé_Ω"]];
        for (var i = 0; i < functions.Length; i++)
        {
            component.AddPin(new SchPin
            {
                Designator = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Name = "PA" + i,
                Location = P(2000, 2000 - 100 * i),
                Length = Coord.FromMils(300),
                Orientation = PinOrientation.Left,
                ElectricalType = PinElectricalType.Passive,
                Functions = [.. functions[i]],
            });
        }
        return component;
    }

    [Fact]
    public void SheetWithAPlacedSymbol_BuiltInCode_IsWrittenAsAltiumWritesIt()
    {
        var document = new SchDocument();
        document.AddComponent(PlacedSymbol());

        var file = Write(document);

        // The header, the sheet's settings, its 27 standard parameters, then the component: its rectangle, each pin
        // followed by the parameter holding its UniqueID, its designator and comment, and its implementation list.
        var reference = File.ReadAllBytes(FixturePath());
        Assert.Equal(Records(reference), Records(file));
        Assert.Equal(Records(reference, "Additional"), Records(file, "Additional"));
        Assert.Equal(Records(reference, "Storage"), Records(file, "Storage"));

        // Each pin's PinUniqueId parameter holds the pin's UniqueID.
        var records = Records(file, maskIds: false);
        var pinIds = records.Select(r => Regex.Match(r, @"^\|RECORD=2\|.*\|UniqueID=([A-Z]{8})")).Where(m => m.Success)
            .Select(m => m.Groups[1].Value).ToList();
        var heldIds = records.Select(r => Regex.Match(r, @"\|Text=([A-Z]{8})\|Name=PinUniqueId")).Where(m => m.Success)
            .Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(4, pinIds.Count);
        Assert.Equal(pinIds, heldIds);
    }

    [Fact]
    public void SheetBuiltInCode_IsTheSameEachTimeItIsSaved()
    {
        var document = new SchDocument();
        document.AddComponent(PlacedSymbol());

        Assert.Equal(Records(Write(document), maskIds: false), Records(Write(document), maskIds: false));
    }

    [Fact]
    public void SheetBuiltInCode_IsReadBackWithItsComponent()
    {
        var document = new SchDocument();
        document.AddComponent(PlacedSymbol());

        var read = Read(Write(document));

        var component = (SchComponent)Assert.Single(read.Components);
        Assert.Equal("U1", component.Designator);
        Assert.Equal(["PA0", "PA1", "PA2", "PA3"], component.Pins.Select(p => p.Name));
        Assert.All(component.Pins.Cast<SchPin>(), pin => Assert.Equal(pin.UniqueId, Assert.Single(pin.OwnedParameters).Value));
        Assert.Equal(27, read.Parameters.Count);

        // Read back, it is saved as it was written.
        var again = Write(read);
        Assert.Equal(Records(Write(document), maskIds: false).Count, Records(again, maskIds: false).Count);
    }

    [Fact]
    public void ComponentBuiltInCode_WithoutDesignatorOrComment_GetsAltiumsDesignatorAndComment()
    {
        var component = new SchComponent { Name = "RES", Location = P(1000, 500), DesignatorPrefix = "R" };
        var document = new SchDocument();
        document.AddComponent(component);

        var records = Records(Write(document));

        // 50 mil left of the component, the designator 50 mil above it and the comment 150 mil below.
        Assert.Contains("|RECORD=34|OwnerIndex=28|IndexInSheet=-1|OwnerPartId=-1|Location.X=95|Location.Y=55" +
            "|Color=8388608|FontID=1|Text=R?|Name=Designator|ReadOnlyState=1|UniqueID=X", records);
        Assert.Contains("|RECORD=41|OwnerIndex=28|IndexInSheet=-1|OwnerPartId=-1|Location.X=95|Location.Y=35" +
            "|Color=8388608|FontID=1|Text=*|Name=Comment|UniqueID=X", records);
    }

    [Fact]
    public void SheetObjects_BuiltInCode_AreInNoPart()
    {
        Assert.All(new ISchComponentChild[]
            {
                new SchWire(), new SchJunction(), new SchNetLabel(), new SchPowerObject(), new SchImage(), new SchSymbol(),
            },
            o => Assert.Equal(-1, o.OwnerPartId));
        Assert.Equal(-1, new SchBus().OwnerPartId);
        Assert.Equal(-1, new SchBusEntry().OwnerPartId);
        Assert.Equal(-1, new SchNoErc().OwnerPartId);
        Assert.Equal(-1, new SchPort().OwnerPartId);
        Assert.NotEqual(new SchPort().UniqueId, new SchPort().UniqueId);
        Assert.NotEqual(new SchNoErc().UniqueId, new SchNoErc().UniqueId);
        Assert.Equal(-1, new SchSheetSymbol().OwnerPartId);
        Assert.Equal(-1, new SchSheetEntry().OwnerPartId);
        Assert.Equal(-1, new SchBlanket().OwnerPartId);
        Assert.Equal(-1, new SchParameterSet().OwnerPartId);

        // As Altium Designer writes them (from its re-save of this sheet): after the sheet's 27 standard parameters,
        // numbered by their place on the sheet; the junction it places itself at a wire's T has no number. Each gets the
        // colour, font and UniqueID Altium gives one placed on a sheet (a junction no UniqueID).
        var document = new SchDocument();
        document.AddPrimitive(SchWire.Create().From(Coord.FromMils(1000), Coord.FromMils(1000))
            .To(Coord.FromMils(2000), Coord.FromMils(1000)).Build());
        document.AddPrimitive(new SchNetLabel { Text = "NET_A", Location = P(1500, 1000) });
        document.AddPrimitive(new SchPowerObject
        {
            Text = "GND", Location = P(2000, 1000), Style = PowerPortStyle.PowerGround, Rotation = 270,
        });
        document.AddPrimitive(new SchJunction { Location = P(1500, 1000) });

        var records = Records(Write(document));

        Assert.Equal(
            [
                "|RECORD=27|IndexInSheet=27|OwnerPartId=-1|LineWidth=1|Color=8388608|UniqueID=X|LocationCount=2|X1=100|Y1=100" +
                "|X2=200|Y2=100",
                "|RECORD=25|IndexInSheet=28|OwnerPartId=-1|Location.X=150|Location.Y=100|Color=128|FontID=1|Text=NET_A|UniqueID=X",
                "|RECORD=17|IndexInSheet=29|OwnerPartId=-1|Style=4|ShowNetName=T|Location.X=200|Location.Y=100|Orientation=3" +
                "|Color=128|FontID=1|Text=GND|UniqueID=X",
                "|RECORD=29|IndexInSheet=-1|OwnerPartId=-1|Location.X=150|Location.Y=100|Color=128",
            ],
            records.Skip(29));

        var read = Read(Write(document));
        Assert.Equal(-1, ((SchWire)Assert.Single(read.Wires)).OwnerPartId);
        Assert.Equal(-1, ((SchNetLabel)Assert.Single(read.NetLabels)).OwnerPartId);
        Assert.Equal(-1, ((SchPowerObject)Assert.Single(read.PowerObjects)).OwnerPartId);
        Assert.Equal(-1, ((SchJunction)Assert.Single(read.Junctions)).OwnerPartId);
    }

    [Fact]
    public void SheetSymbolBuiltInCode_IsWrittenWithItsEntriesAndLabelsAsAltiumWritesThem()
    {
        // As Altium Designer writes a sheet symbol placed on a sheet (Overview.SchDoc, and its re-save of this one): its
        // entries, numbered within it, then the labels that show its name (100 mil above its top left corner) and the
        // file name of the sheet it stands for (at the corner), each with Altium's colours and its first font.
        var document = new SchDocument();
        var symbol = new SchSheetSymbol
        {
            Location = P(4000, 3900), XSize = Coord.FromMils(1500), YSize = Coord.FromMils(500),
            SheetName = "DAC", FileName = "DAC.SchDoc",
        };
        symbol.AddEntry(new SchSheetEntry { Name = "CS", DistanceFromTop = Coord.FromMils(100), IoType = 2 });
        symbol.AddEntry(new SchSheetEntry
        {
            Name = "BUFF_OUT", Side = 1, DistanceFromTop = Coord.FromMils(150), IoType = 1, TextStyle = 1, ArrowKind = 3,
        });
        document.AddPrimitive(symbol);

        var file = Write(document);

        Assert.Equal(
            [
                "|RECORD=15|IndexInSheet=27|OwnerPartId=-1|Location.X=400|Location.Y=390|XSize=150|YSize=50|Color=128" +
                "|AreaColor=8454016|IsSolid=T|UniqueID=X|SymbolType=Normal",
                "|RECORD=16|OwnerIndex=28|OwnerPartId=-1|DistanceFromTop=1|Color=128|AreaColor=8454143|TextColor=128" +
                "|TextFontID=1|TextStyle=Full|Name=CS|UniqueID=X|IOType=2|ArrowKind=Block & Triangle",
                "|RECORD=16|OwnerIndex=28|IndexInSheet=1|OwnerPartId=-1|Side=1|DistanceFromTop=1|DistanceFromTop_Frac1=500000" +
                "|Color=128|AreaColor=8454143|TextColor=128|TextFontID=1|TextStyle=Prefix|Name=BUFF_OUT|UniqueID=X|IOType=1" +
                "|ArrowKind=Arrow Tail",
                "|RECORD=32|OwnerIndex=28|IndexInSheet=-1|OwnerPartId=-1|Location.X=400|Location.Y=400|Color=8388608|FontID=1" +
                "|Text=DAC|UniqueID=X",
                "|RECORD=33|OwnerIndex=28|IndexInSheet=-1|OwnerPartId=-1|Location.X=400|Location.Y=390|Color=8388608|FontID=1" +
                "|Text=DAC.SchDoc|UniqueID=X",
            ],
            Records(file).Skip(29));

        var read = (SchSheetSymbol)Assert.Single(Read(file).SheetSymbols);
        Assert.Equal("DAC", read.SheetName);
        Assert.Equal("DAC.SchDoc", read.FileName);
        Assert.Equal(P(4000, 4000), read.NameLabel!.Location);
        Assert.Equal(P(4000, 3900), read.FileNameLabel!.Location);
        Assert.Equal(symbol.UniqueId, read.UniqueId);
        var entry = read.Entries[1];
        Assert.Equal(("BUFF_OUT", 1, 3, 1, 128), (entry.Name, entry.TextStyle, entry.ArrowKind, entry.FontId, entry.TextColor));
        Assert.Equal(150, entry.DistanceFromTop.ToMils(), 3);

        // Saved again, it is the same file.
        Assert.Equal(Records(file, maskIds: false), Records(Write(document), maskIds: false));
    }

    [Fact]
    public void BusBuiltInCode_IsWrittenAsAltiumWritesIt()
    {
        // As Altium Designer writes a bus and a bus entry placed on a sheet: small navy lines with a UniqueID.
        var document = new SchDocument();
        var bus = new SchBus();
        bus.AddVertex(P(1000, 2000));
        bus.AddVertex(P(1000, 1000));
        document.AddPrimitive(bus);
        document.AddPrimitive(new SchBusEntry { Location = P(1000, 1500), Corner = P(1100, 1400) });

        var file = Write(document);

        Assert.Equal(
            [
                "|RECORD=26|IndexInSheet=27|OwnerPartId=-1|LineWidth=1|Color=8388608|LocationCount=2|X1=100|Y1=200|X2=100" +
                "|Y2=100|UniqueID=X",
                "|RECORD=37|IndexInSheet=28|OwnerPartId=-1|UniqueID=X|Location.X=100|Location.Y=150|Corner.X=110|Corner.Y=140" +
                "|LineWidth=1|Color=8388608",
            ],
            Records(file).Skip(29));
        var read = Read(file);
        Assert.Equal(bus.UniqueId, Assert.Single(read.Buses).UniqueId);
        Assert.Equal(P(1100, 1400), Assert.Single(read.BusEntries).Corner);
    }

    [Fact]
    public void PortsAndNoErcMarkersBuiltInCode_AreWrittenAsAltiumWritesThem()
    {
        // As Altium Designer writes them: its re-save of this sheet has the same records, and the port and No-ERC marker
        // it places itself, left as they are, get the first port's and first marker's. A port is 100 mil high, 500 mil
        // wide and sized to its name, its name aligned left and shown unless hidden (PortNameIsHidden). A No-ERC marker
        // is a thin cross turned 90 degrees, in red, suppressing everything unless told what to suppress; its symbol is
        // stored by name, and whether it is active and suppresses everything are always written.
        Assert.Equal("Port", new SchPort().Name);
        var document = new SchDocument();
        document.AddPrimitive(new SchPort { Name = "DATA", Location = P(1000, 3000) });
        document.AddPrimitive(new SchPort
        {
            Name = "NRESET", Location = P(1000, 2700), IoType = 2, Alignment = 2, AutoSize = false,
            Width = Coord.FromMils(700), ShowNetName = false,
        });
        document.AddPrimitive(new SchPort
        {
            Name = "BIDIR", Location = P(1000, 2400), IoType = 3, AutoSize = false, Width = Coord.FromMils(625),
        });
        document.AddPrimitive(new SchPort { Name = "VERT", Location = P(2000, 2400), Style = 4, IoType = 1, AutoSize = false });
        document.AddPrimitive(new SchPort { Name = "µC_EN", Location = P(1000, 2100), IoType = 1 });
        document.AddPrimitive(new SchNoErc { Location = P(3000, 3000) });
        document.AddPrimitive(new SchNoErc
        {
            Location = P(3000, 2700), Symbol = 1, Orientation = 0, SuppressAll = false, ConnectionPairsToSuppress = "PNP_UNC",
        });
        document.AddPrimitive(new SchNoErc
        {
            Location = P(3000, 2400), Symbol = 4, SuppressAll = false,
            ErrorKindSetToSuppress = "Unconnected objects in net,Nets with no driving source",
        });
        document.AddPrimitive(new SchNoErc { Location = P(3000, 2100), Symbol = 3, IsActive = false });

        var file = Write(document);

        Assert.Equal(
            [
                "|RECORD=18|IndexInSheet=27|OwnerPartId=-1|Alignment=1|Width=50|Location.X=100|Location.Y=300|Color=128" +
                "|FontID=1|AreaColor=8454143|TextColor=128|Name=DATA|UniqueID=X|Height=10|AutoSize=T",
                "|RECORD=18|IndexInSheet=28|OwnerPartId=-1|IOType=2|Alignment=2|Width=70|Location.X=100|Location.Y=270" +
                "|Color=128|FontID=1|AreaColor=8454143|TextColor=128|Name=NRESET|UniqueID=X|Height=10|PortNameIsHidden=T",
                "|RECORD=18|IndexInSheet=29|OwnerPartId=-1|IOType=3|Alignment=1|Width=62|Width_Frac=50000|Location.X=100" +
                "|Location.Y=240|Color=128|FontID=1|AreaColor=8454143|TextColor=128|Name=BIDIR|UniqueID=X|Height=10",
                "|RECORD=18|IndexInSheet=30|OwnerPartId=-1|Style=4|IOType=1|Alignment=1|Width=50|Location.X=200" +
                "|Location.Y=240|Color=128|FontID=1|AreaColor=8454143|TextColor=128|Name=VERT|UniqueID=X|Height=10",
                // The name's UTF-8 form, then its Windows-1252 form (both shown here as Latin-1).
                "|RECORD=18|IndexInSheet=31|OwnerPartId=-1|IOType=1|Alignment=1|Width=50|Location.X=100|Location.Y=210" +
                "|Color=128|FontID=1|AreaColor=8454143|TextColor=128|%UTF8%Name=ÂµC_EN|||Name=µC_EN" +
                "|UniqueID=X|Height=10|AutoSize=T",
                "|RECORD=22|IndexInSheet=32|OwnerPartId=-1|Location.X=300|Location.Y=300|Color=255|Orientation=1" +
                "|Symbol=Thin Cross|IsActive=T|SuppressAll=T|UniqueID=X",
                "|RECORD=22|IndexInSheet=33|OwnerPartId=-1|Location.X=300|Location.Y=270|Color=255|Symbol=Thick Cross" +
                "|IsActive=T|SuppressAll=F|ConnectionPairsToSuppress=PNP_UNC|UniqueID=X",
                "|RECORD=22|IndexInSheet=34|OwnerPartId=-1|Location.X=300|Location.Y=240|Color=255|Orientation=1" +
                "|Symbol=Triangle|IsActive=T|SuppressAll=F" +
                "|ErrorKindSetToSuppress=Unconnected objects in net,Nets with no driving source|UniqueID=X",
                "|RECORD=22|IndexInSheet=35|OwnerPartId=-1|Location.X=300|Location.Y=210|Color=255|Orientation=1" +
                "|Symbol=Checkbox|IsActive=F|SuppressAll=T|UniqueID=X",
            ],
            Records(file).Skip(29));

        var read = Read(file);
        var ports = read.Ports;
        Assert.Equal([true, false, true, true, true], ports.Select(p => p.ShowNetName));
        Assert.Equal(625, ports[2].Width.ToMils(), 3);
        Assert.Equal(100, ports[2].Height.ToMils(), 3);
        Assert.Equal(4, ports[3].Style);
        Assert.Equal("µC_EN", ports[4].Name);
        Assert.Equal(document.Ports[0].UniqueId, ports[0].UniqueId);
        var markers = read.NoErcs;
        Assert.Equal([0, 1, 4, 3], markers.Select(m => m.Symbol));
        Assert.Equal([1, 0, 1, 1], markers.Select(m => m.Orientation));
        Assert.Equal([true, false, false, true], markers.Select(m => m.SuppressAll));
        Assert.Equal([true, true, true, false], markers.Select(m => m.IsActive));
        Assert.Equal("PNP_UNC", markers[1].ConnectionPairsToSuppress);
        Assert.Equal("Unconnected objects in net,Nets with no driving source", markers[2].ErrorKindSetToSuppress);

        // Saved again, and read and saved, it is the same file.
        Assert.Equal(Records(file, maskIds: false), Records(Write(document), maskIds: false));
        Assert.Equal(Records(file, maskIds: false), Records(Write(read), maskIds: false));
    }

    [Fact]
    public void NotesHyperlinksAndCompileMasksBuiltInCode_AreWrittenAsAltiumWritesThem()
    {
        // As Altium Designer writes them: its re-save of this sheet has the same records (it always draws a note filled
        // and bordered, and writes it so), and the note, hyperlink and compile mask it places itself get the first
        // one's values. A note is by "Author", its text wrapped and clipped 50 mil in from its edges on a light
        // yellow fill; a hyperlink is dark blue; a compile mask is dark red on light grey.
        var document = new SchDocument();
        document.AddPrimitive(new SchNote { Text = "Check this", Corner1 = P(1000, 1000), Corner2 = P(2000, 1500) });
        document.AddPrimitive(new SchNote
        {
            Text = "Odd note", Author = "Mark", Corner1 = P(1000, 2000), Corner2 = P(2000, 2500), Color = 255,
            TextColor = 0xFF0000, Alignment = 2, WordWrap = false, ClipToRect = false, TextMargin = Coord.FromMils(30),
            Collapsed = true,
        });
        document.AddPrimitive(new SchHyperlink { Text = "Altium", Url = "https://www.altium.com", Location = P(3000, 1000) });
        document.AddPrimitive(new SchHyperlink
        {
            Text = "Turned", Url = "https://example.com", Location = P(3000, 2000), Orientation = 1, Justification = 2,
            IsMirrored = true,
        });
        document.AddPrimitive(new SchCompileMask { Corner1 = P(4000, 1000), Corner2 = P(5000, 1500) });
        document.AddPrimitive(new SchCompileMask { Corner1 = P(4000, 2000), Corner2 = P(5000, 2500), Collapsed = true, LineWidth = 1 });

        var file = Write(document);

        Assert.Equal(
            [
                "|RECORD=209|IndexInSheet=27|OwnerPartId=-1|Location.X=100|Location.Y=100|Corner.X=200|Corner.Y=150" +
                "|AreaColor=9895935|FontID=1|IsSolid=T|ShowBorder=T|Alignment=1|WordWrap=T|ClipToRect=T|Text=Check this" +
                "|TextMargin=5|Author=Author|UniqueID=X",
                "|RECORD=209|IndexInSheet=28|OwnerPartId=-1|Location.X=100|Location.Y=200|Corner.X=200|Corner.Y=250" +
                "|Color=255|AreaColor=9895935|TextColor=16711680|FontID=1|IsSolid=T|ShowBorder=T|Alignment=2" +
                "|Text=Odd note|TextMargin=3|Collapsed=T|Author=Mark|UniqueID=X",
                "|RECORD=226|IndexInSheet=29|OwnerPartId=-1|Location.X=300|Location.Y=100|Color=8388608|FontID=1" +
                "|Text=Altium|URL=https://www.altium.com|UniqueID=X",
                "|RECORD=226|IndexInSheet=30|OwnerPartId=-1|Location.X=300|Location.Y=200|Orientation=1|Justification=2" +
                "|Color=8388608|FontID=1|Text=Turned|IsMirrored=T|URL=https://example.com|UniqueID=X",
                "|RECORD=211|IndexInSheet=31|OwnerPartId=-1|UniqueID=X|Location.X=400|Location.Y=100|Corner.X=500" +
                "|Corner.Y=150|Color=128|AreaColor=16448250",
                "|RECORD=211|IndexInSheet=32|OwnerPartId=-1|UniqueID=X|Location.X=400|Location.Y=200|Corner.X=500" +
                "|Corner.Y=250|Color=128|AreaColor=16448250|Collapsed=T|LineWidth=1",
            ],
            Records(file).Skip(29));

        var read = Read(file);
        var notes = read.Notes.Cast<SchNote>().ToList();
        Assert.Equal(["Author", "Mark"], notes.Select(n => n.Author));
        Assert.Equal([50.0, 30.0], notes.Select(n => Math.Round(n.TextMargin.ToMils(), 3)));
        Assert.Equal([true, false], notes.Select(n => n.WordWrap));
        Assert.True(notes[1].Collapsed);
        var links = read.Hyperlinks.Cast<SchHyperlink>().ToList();
        Assert.Equal([false, true], links.Select(l => l.IsMirrored));
        Assert.Equal("https://www.altium.com", links[0].Url);
        Assert.Equal([false, true], read.CompileMasks.Cast<SchCompileMask>().Select(m => m.Collapsed));

        // Saved again, and read and saved, it is the same file.
        Assert.Equal(Records(file, maskIds: false), Records(Write(document), maskIds: false));
        Assert.Equal(Records(file, maskIds: false), Records(Write(read), maskIds: false));

        // A note stored with no font or text margin is read as Altium reads it: in the first font, 50 mil in.
        var bare = new SchDocument();
        bare.AddPrimitive(new SchNote { FontId = 0, TextMargin = Coord.Zero, Corner1 = P(100, 100), Corner2 = P(200, 200) });
        var bareNote = (SchNote)Assert.Single(Read(Write(bare)).Notes);
        Assert.Equal((1, 50.0), (bareNote.FontId, Math.Round(bareNote.TextMargin.ToMils(), 3)));
    }

    [Fact]
    public void HarnessesBuiltInCode_AreWrittenAsAltiumWritesThem()
    {
        // As Altium Designer writes them: its re-save of this sheet has the same records. A sheet's harness objects are
        // kept apart from its other objects, in the Additional stream: each connector, then its entries (numbered
        // within it, owned by it) and its type label, then the signal harnesses, all numbered on with the sheet's
        // other objects. A connector is 800 by 200 mil with its bundle on the right; one is given a type label with no
        // harness type set ("*") at its top-left corner, as Altium Designer gives each connector it places.
        var document = new SchDocument();
        var spi = new SchHarnessConnector { Location = P(2000, 3000), YSize = Coord.FromMils(300) };
        spi.Entries.Add(new SchHarnessEntry { Text = "SCK", DistanceFromTop = Coord.FromMils(100) });
        spi.Entries.Add(new SchHarnessEntry { Text = "MOSI", DistanceFromTop = Coord.FromMils(200) });
        spi.TypeLabel = new SchHarnessType { Text = "SPI", Location = P(2000, 3000) };
        document.AddPrimitive(spi);
        var sub = new SchHarnessConnector
        {
            Location = P(4000, 3000), Side = 0, XSize = Coord.FromMils(600), YSize = Coord.FromMils(250),
            PrimaryConnectionPosition = Coord.FromMils(150),
        };
        sub.Entries.Add(new SchHarnessEntry
        {
            Text = "\u00B5A", Side = 1, DistanceFromTop = Coord.FromMils(150), HarnessType = "SUB", TextStyle = 1,
        });
        document.AddPrimitive(sub);
        var bundle = new SchSignalHarness();
        foreach (var (x, y) in new[] { (2800, 2900), (3500, 2900), (3500, 2850), (4000, 2850) })
            bundle.Vertices.Add(P(x, y));
        document.AddPrimitive(bundle);
        var red = new SchSignalHarness { LineWidth = 3, Color = 255 };
        red.Vertices.Add(P(1000, 1000));
        red.Vertices.Add(P(1500, 1000));
        document.AddPrimitive(red);
        document.AddPrimitive(new SchNetLabel { Text = "AFTER", Location = P(1000, 500) });

        var file = Write(document);

        const string entry = "|Color=7354880|AreaColor=8454143|TextColor=7354880|TextFontID=1";
        const string connector = "|LineWidth=1|Color=13213327|AreaColor=16511725";
        const string label = "|Color=8388608|FontID=1";
        Assert.Equal(
            [
                "|HEADER=Protel for Windows - Schematic Capture Binary File Version 5.0|Weight=9",
                "|RECORD=215|IndexInSheet=28|OwnerPartId=-1|Location.X=200|Location.Y=300|XSize=80|YSize=30" + connector +
                "|PrimaryConnectionPosition=10|HarnessConnectorSide=1|UniqueID=X",
                "|RECORD=216|OwnerIndexAdditionalList=T|OwnerPartId=-1|DistanceFromTop=1" + entry +
                "|TextStyle=Full|Name=SCK|UniqueID=X",
                "|RECORD=216|OwnerIndexAdditionalList=T|IndexInSheet=1|OwnerPartId=-1|DistanceFromTop=2" + entry +
                "|TextStyle=Full|Name=MOSI|UniqueID=X",
                "|RECORD=217|OwnerIndexAdditionalList=T|IndexInSheet=-1|OwnerPartId=-1|Location.X=200|Location.Y=300" + label +
                "|Text=SPI|NotAutoPosition=T|UniqueID=X",
                "|RECORD=215|IndexInSheet=29|OwnerPartId=-1|Location.X=400|Location.Y=300|XSize=60|YSize=25" + connector +
                "|PrimaryConnectionPosition=15|UniqueID=X",
                "|RECORD=216|OwnerIndex=4|OwnerIndexAdditionalList=T|OwnerPartId=-1|Side=1|DistanceFromTop=1" +
                "|DistanceFromTop_Frac1=500000" + entry + "|TextStyle=Prefix|%UTF8%Name=\u00C2\u00B5A|||Name=\u00B5A" +
                "|HarnessType=SUB|UniqueID=X",
                "|RECORD=217|OwnerIndex=4|OwnerIndexAdditionalList=T|IndexInSheet=-1|OwnerPartId=-1|Location.X=400" +
                "|Location.Y=300" + label + "|Text=*|NotAutoPosition=T|UniqueID=X",
                "|RECORD=218|IndexInSheet=30|OwnerPartId=-1|LineWidth=2|Color=15187117|LocationCount=4|X1=280|Y1=290" +
                "|X2=350|Y2=290|X3=350|Y3=285|X4=400|Y4=285|UniqueID=X",
                "|RECORD=218|IndexInSheet=31|OwnerPartId=-1|LineWidth=3|Color=255|LocationCount=2|X1=100|Y1=100|X2=150" +
                "|Y2=100|UniqueID=X",
            ],
            Records(file, "Additional"));
        Assert.StartsWith("|RECORD=25|IndexInSheet=27|", Assert.Single(Records(file).Skip(29)));

        var read = Read(file);
        Assert.Equal([1, 0], read.HarnessConnectors.Select(c => c.Side));
        Assert.Equal(["SPI", "*"], read.HarnessConnectors.Select(c => c.TypeLabel?.Text));
        Assert.Equal(["SCK", "MOSI"], read.HarnessConnectors[0].Entries.Select(e => e.Text));
        var subEntry = Assert.Single(read.HarnessConnectors[1].Entries);
        Assert.Equal(("\u00B5A", "SUB", 1, 150.0), (subEntry.Text, subEntry.HarnessType, subEntry.TextStyle,
            Math.Round(subEntry.DistanceFromTop.ToMils(), 3)));
        Assert.Equal([2, 3], read.SignalHarnesses.Select(h => h.LineWidth));

        // Saved again, and read and saved, it is the same file.
        Assert.Equal(Records(file, "Additional", maskIds: false), Records(Write(document), "Additional", maskIds: false));
        Assert.Equal(Records(file, "Additional", maskIds: false), Records(Write(read), "Additional", maskIds: false));
    }

    [Fact]
    public void LoadedSheet_HarnessEdits_AreWrittenOverTheirRecords()
    {
        var document = new SchDocument();
        var spi = new SchHarnessConnector { Location = P(2000, 3000), YSize = Coord.FromMils(300) };
        spi.Entries.Add(new SchHarnessEntry { Text = "SCK", DistanceFromTop = Coord.FromMils(100) });
        spi.Entries.Add(new SchHarnessEntry { Text = "MOSI", DistanceFromTop = Coord.FromMils(200) });
        document.AddPrimitive(spi);
        var sub = new SchHarnessConnector { Location = P(4000, 3000) };
        sub.Entries.Add(new SchHarnessEntry { Text = "IRQ", DistanceFromTop = Coord.FromMils(100) });
        document.AddPrimitive(sub);
        var bundle = new SchSignalHarness();
        bundle.Vertices.Add(P(2800, 2900));
        bundle.Vertices.Add(P(4000, 2900));
        document.AddPrimitive(bundle);
        var reference = Write(document);

        var loaded = Read(reference);
        loaded.HarnessConnectors[0].Entries[0].Text = "CLK";
        loaded.HarnessConnectors[0].Entries.Add(new SchHarnessEntry { Text = "MISO", DistanceFromTop = Coord.FromMils(300) });
        loaded.HarnessConnectors[1].Location = P(4100, 3000); // its type label goes with it
        var added = new SchSignalHarness();
        added.Vertices.Add(P(1000, 1000));
        added.Vertices.Add(P(1500, 1000));
        loaded.AddPrimitive(added);

        var before = Records(reference, "Additional", maskIds: false);
        var after = Records(Write(loaded), "Additional", maskIds: false);

        // Only the edited records change; the new entry is numbered after its connector's others, the new harness
        // after the sheet's other objects, and the records owned by the second connector point at where it is now.
        Assert.Equal(before[0].Replace("|Weight=8", "|Weight=10"), after[0]);
        Assert.Equal(before[1], after[1]);
        Assert.Equal(before[2].Replace("|Name=SCK|", "|Name=CLK|"), after[2]);
        Assert.Equal(before[3], after[3]);
        Assert.Matches(@"^\|RECORD=216\|OwnerIndexAdditionalList=T\|IndexInSheet=2\|OwnerPartId=-1\|DistanceFromTop=3\|.*\|Name=MISO\|", after[4]);
        Assert.Equal(before[4], after[5]);
        Assert.Equal(before[5].Replace("|Location.X=400|", "|Location.X=410|"), after[6]);
        Assert.Equal(before[6].Replace("|OwnerIndex=4|", "|OwnerIndex=5|"), after[7]);
        Assert.Equal(before[7].Replace("|OwnerIndex=4|", "|OwnerIndex=5|").Replace("|Location.X=400|", "|Location.X=410|"),
            after[8]);
        Assert.Equal(before[8], after[9]);
        Assert.Matches(@"^\|RECORD=218\|IndexInSheet=30\|OwnerPartId=-1\|LineWidth=2\|", after[10]);
        Assert.Equal(11, after.Count);

        var read = Read(Write(loaded));
        Assert.Equal(["CLK", "MOSI", "MISO"], read.HarnessConnectors[0].Entries.Select(e => e.Text));
        Assert.Equal("IRQ", Assert.Single(read.HarnessConnectors[1].Entries).Text);
        Assert.Equal(4100.0, Math.Round(read.HarnessConnectors[1].TypeLabel!.Location.X.ToMils(), 3));
        Assert.Equal(2, read.SignalHarnesses.Count);
    }

    [Fact]
    public void HarnessItems_CanBeRemovedFromALoadedSheet()
    {
        var document = new SchDocument();
        foreach (var (type, x, names) in new[] { ("SPI", 2000, new[] { "SCK", "MOSI" }), ("SUB", 4000, new[] { "IRQ", "RST" }) })
        {
            var connector = new SchHarnessConnector { Location = P(x, 3000), YSize = Coord.FromMils(300) };
            connector.TypeLabel = new SchHarnessType { Text = type, Location = P(x, 3000) };
            for (var i = 0; i < names.Length; i++)
                connector.Entries.Add(new SchHarnessEntry { Text = names[i], DistanceFromTop = Coord.FromMils(100 * (i + 1)) });
            document.AddPrimitive(connector);
            var bundle = new SchSignalHarness();
            bundle.Vertices.Add(P(x + 800, 2900));
            bundle.Vertices.Add(P(x + 1000, 2900));
            document.AddPrimitive(bundle);
        }
        var reference = Write(document);

        // A connector takes its entries and type label with it: none of them end up on the connector that is left.
        var loaded = Read(reference);
        var spi = loaded.HarnessConnectors[0];
        Assert.True(loaded.RemoveHarnessConnector(spi));
        Assert.True(loaded.RemoveSignalHarness(loaded.SignalHarnesses[0]));
        Assert.False(loaded.RemoveHarnessConnector(spi));
        Assert.Equal(["IRQ", "RST"], loaded.HarnessEntries.Select(e => e.Text));
        Assert.Equal("SUB", Assert.Single(loaded.HarnessTypes).Text);
        var read = Read(Write(loaded));
        var left = Assert.Single(read.HarnessConnectors);
        Assert.Equal("SUB", left.TypeLabel!.Text);
        Assert.Equal(["IRQ", "RST"], left.Entries.Select(e => e.Text));
        Assert.Equal(["IRQ", "RST"], read.HarnessEntries.Select(e => e.Text));
        Assert.Single(read.SignalHarnesses);

        // An entry leaves its connector, whether the document is asked or its list is edited.
        loaded = Read(reference);
        Assert.True(loaded.RemoveHarnessEntry(loaded.HarnessConnectors[1].Entries[0]));
        loaded.HarnessConnectors[1].Entries.RemoveAt(0);
        loaded.HarnessConnectors[1].TypeLabel = new SchHarnessType { Text = "OTHER", Location = P(4000, 3000) };
        read = Read(Write(loaded));
        Assert.Equal(["SCK", "MOSI"], read.HarnessConnectors[0].Entries.Select(e => e.Text));
        Assert.Equal("SPI", read.HarnessConnectors[0].TypeLabel!.Text);
        Assert.Empty(read.HarnessConnectors[1].Entries);
        Assert.Equal("OTHER", read.HarnessConnectors[1].TypeLabel!.Text);
    }

    [Fact]
    public void SheetSymbolsEntriesAndPorts_CanBeRemovedFromALoadedSheet()
    {
        var directory = Path.GetDirectoryName(FixturePath())!;
        var reference = File.ReadAllBytes(Path.Combine(directory, "Overview.SchDoc"));
        var document = Read(reference);
        var symbol = document.SheetSymbols.Single(s => s.UniqueId == "QTLUSBIY");
        var other = document.SheetSymbols.First(s => !ReferenceEquals(s, symbol) && s.Entries.Count > 1);
        var entry = other.Entries[0];
        var gone = symbol.Entries.Select(e => e.UniqueId)
            .Concat([symbol.UniqueId, symbol.NameLabel!.UniqueId, symbol.FileNameLabel!.UniqueId, entry.UniqueId]).ToList();

        Assert.True(document.RemoveSheetSymbol(symbol));
        Assert.True(document.RemoveSheetEntry(entry));
        Assert.False(document.RemoveSheetEntry(entry));
        Assert.False(document.RemoveSheetSymbol(symbol));

        // Exactly the records of the symbol, its entries and labels and of the other entry are gone.
        static string Body(string record) => Regex.Replace(record, @"\|OwnerIndex=\d+", "");
        var before = Records(reference, maskIds: false).Skip(1).Select(Body).ToList();
        var after = Records(Write(document), maskIds: false).Skip(1).Select(Body).ToList();
        Assert.Equal(before.Where(r => !gone.Exists(id => r.Contains($"|UniqueID={id}", StringComparison.Ordinal))), after);
        Assert.Equal(before.Count - gone.Count, after.Count);
        var read = Read(Write(document));
        Assert.DoesNotContain(read.SheetSymbols, s => s.UniqueId == symbol.UniqueId);
        Assert.Equal(document.SheetSymbols.Select(s => s.Entries.Count), read.SheetSymbols.Select(s => s.Entries.Count));

        reference = File.ReadAllBytes(Path.Combine(directory, "DAC.SchDoc"));
        document = Read(reference);
        var ports = document.Ports.Count;
        Assert.True(document.RemovePort(document.Ports.Single(p => p.UniqueId == "USWWMRNI")));
        read = Read(Write(document));
        Assert.Equal(ports - 1, read.Ports.Count);
        Assert.Equal(document.Wires.Count, read.Wires.Count);
    }

    [Fact]
    public void ARemovedPort_TakesItsParametersWithIt()
    {
        // Altium Designer owns a port's parameters by the port: they are read beside the sheet's own.
        var source = new SchDocument();
        source.AddPrimitive(new SchPort { Name = "CS", Location = P(1000, 1000) });
        source.AddPrimitive(new SchPort { Name = "SCK", Location = P(1000, 2000) });
        source.AddPrimitive(new SchParameter { Name = "OfPort", Value = "1", Location = P(1000, 1000) });
        source.AddPrimitive(new SchParameter { Name = "OfSheet", Value = "2", Location = P(1000, 1500) });
        var records = Records(Write(source), maskIds: false);
        var portAt = records.FindIndex(r => r.Contains("|Name=CS|", StringComparison.Ordinal)) - 1;
        var owned = records.FindIndex(r => r.Contains("|Name=OfPort", StringComparison.Ordinal));
        records[owned] = records[owned].Replace("|RECORD=41|", $"|RECORD=41|OwnerIndex={portAt}|");
        using var ms = new MemoryStream();
        using (var root = RootStorage.Create(ms, OpenMcdf.Version.V3, StorageModeFlags.LeaveOpen))
        {
            using var stream = root.CreateStream("FileHeader");
            foreach (var record in records)
            {
                var text = Encoding.Latin1.GetBytes(record + "\0");
                stream.Write(BitConverter.GetBytes(text.Length));
                stream.Write(text);
            }
        }

        var document = Read(ms.ToArray());
        Assert.Contains(document.Parameters, p => p.Name == "OfPort");
        Assert.True(document.RemovePort(document.Ports.Single(p => p.Name == "CS")));

        var read = Read(Write(document));
        Assert.Equal("SCK", Assert.Single(read.Ports).Name);
        Assert.DoesNotContain(read.Parameters, p => p.Name == "OfPort");
        Assert.Contains(read.Parameters, p => p.Name == "OfSheet");
    }

    [Fact]
    public void EveryKindAddPrimitiveTakes_RemovePrimitiveTakesAway()
    {
        var kinds = typeof(SchDocument).Assembly.GetTypes().Where(t => t.Namespace == typeof(SchDocument).Namespace
            && t is { IsClass: true, IsAbstract: false } && t.GetConstructor(Type.EmptyTypes) is not null).ToList();
        var taken = 0;
        foreach (var kind in kinds)
        {
            var document = new SchDocument();
            var empty = document.CountModeledPrimitives();
            var primitive = Activator.CreateInstance(kind)!;
            document.AddPrimitive(primitive);
            var added = document.CountModeledPrimitives() != empty;
            Assert.Equal(added, document.RemovePrimitive(primitive));
            Assert.Equal(empty, document.CountModeledPrimitives());
            taken += added ? 1 : 0;
        }
        Assert.Equal(36, taken);
    }

    [Fact]
    public void LoadedSheet_SheetSymbolEdits_AreWrittenOverTheirRecords()
    {
        var path = Path.Combine(Path.GetDirectoryName(FixturePath())!, "Overview.SchDoc");
        var reference = File.ReadAllBytes(path);
        var document = Read(reference);
        var symbol = document.SheetSymbols.Cast<SchSheetSymbol>().Single(s => s.UniqueId == "QTLUSBIY");

        // Read as Altium stores them: the entries' name font, style and arrow, the symbol's type, its labels.
        Assert.Equal("DAC", symbol.SheetName);
        Assert.Equal("DAC.SchDoc", symbol.FileName);
        Assert.Equal(0, symbol.SymbolType);
        Assert.All(symbol.Entries, e => Assert.Equal((1, 0, 0), (e.FontId, e.TextStyle, e.ArrowKind)));

        symbol.Color = 255;
        symbol.Entries[0].Name = "CS_N";
        symbol.Entries[0].ArrowKind = 2;
        // The sheet and file names are what its labels show: renaming the symbol renames them.
        symbol.SheetName = "DAC_B";
        symbol.FileName = "DAC_B.SchDoc";

        var before = Records(reference, maskIds: false);
        var after = Records(Write(document), maskIds: false);

        Assert.Equal(before[172].Replace("|Color=128|", "|Color=255|"), after[172]);
        Assert.Equal(before[173].Replace("|Name=CS|", "|Name=CS_N|").Replace("|ArrowKind=Block & Triangle", "|ArrowKind=Arrow"),
            after[173]);
        var nameAt = before.FindIndex(r => r.Contains($"|UniqueID={symbol.NameLabel!.UniqueId}"));
        var fileNameAt = before.FindIndex(r => r.Contains($"|UniqueID={symbol.FileNameLabel!.UniqueId}"));
        Assert.StartsWith("|RECORD=32|", before[nameAt]);
        Assert.Equal(before[nameAt].Replace("|Text=DAC|", "|Text=DAC_B|"), after[nameAt]);
        Assert.StartsWith("|RECORD=33|", before[fileNameAt]);
        Assert.Equal(before[fileNameAt].Replace("|Text=DAC.SchDoc|", "|Text=DAC_B.SchDoc|"), after[fileNameAt]);
        Assert.Equal(4, Enumerable.Range(0, before.Count).Count(i => before[i] != after[i]));

        var read = Read(Write(document)).SheetSymbols.Cast<SchSheetSymbol>().Single(s => s.UniqueId == "QTLUSBIY");
        Assert.Equal(("DAC_B", "DAC_B.SchDoc"), (read.SheetName, read.FileName));
    }

    [Fact]
    public void TextNotInAnsi_IsWrittenAlsoInUtf8AndReadBackFromIt()
    {
        // Altium Designer stores a value with characters beyond plain ASCII twice, whatever the field: as UTF-8 under a
        // %UTF8% key, then as ANSI (Windows-1252), which has no Ω (it writes "O" for it, as here). Every text of a
        // sheet is read back from its UTF-8 form.
        var document = new SchDocument();
        var component = new SchComponent { Name = "ΩPART", Description = "Ω desc", Location = P(1000, 1000) };
        component.AddPin(new SchPin
        {
            Name = "Ω_IN", Designator = "1", Description = "Ω pin", Location = P(1000, 1000), Length = Coord.FromMils(200),
        });
        document.AddComponent(component);
        document.AddPrimitive(new SchNetLabel { Text = "Ω_NET", Location = P(2000, 2000) });
        document.AddPrimitive(new SchPowerObject { Text = "Ω_PWR", Location = P(2500, 2000) });
        document.AddPrimitive(new SchLabel { Text = "Ω label", Location = P(3000, 2000) });
        document.AddPrimitive(new SchTextFrame { Text = "Ω frame", Corner1 = P(3000, 1000), Corner2 = P(3500, 1500) });
        document.AddPrimitive(new SchNote { Text = "Ω note", Author = "Ω author", Corner1 = P(4000, 1000), Corner2 = P(4500, 1500) });
        document.AddPrimitive(new SchHyperlink { Text = "Ω link", Location = P(4000, 2000) });
        document.AddPrimitive(new SchPort { Name = "Ω_SENSE", HarnessType = "µBUS", Location = P(1000, 3000) });
        var symbol = new SchSheetSymbol
        {
            Location = P(5000, 3000), XSize = Coord.FromMils(500), YSize = Coord.FromMils(300),
            SheetName = "Ω_SHEET", FileName = "Ω.SchDoc",
        };
        symbol.AddEntry(new SchSheetEntry { Name = "Ω_SENSE", HarnessType = "µBUS", DistanceFromTop = Coord.FromMils(100) });
        document.AddPrimitive(symbol);

        var file = Write(document);

        // The UTF-8 bytes and the ANSI form, both shown here as Latin-1.
        Assert.Contains(Records(file), r => r.StartsWith("|RECORD=25|", StringComparison.Ordinal) &&
            r.Contains("|%UTF8%Text=Î©_NET|||Text=O_NET|", StringComparison.Ordinal));
        Assert.Contains(Records(file), r => r.StartsWith("|RECORD=28|", StringComparison.Ordinal) &&
            r.Contains("|%UTF8%Text=Î© frame|||Text=O frame|", StringComparison.Ordinal));

        var read = Read(file);
        var placed = Assert.Single(read.Components);
        Assert.Equal(("ΩPART", "Ω desc"), (placed.Name, placed.Description));
        var pin = (SchPin)Assert.Single(placed.Pins);
        Assert.Equal(("Ω_IN", "Ω pin"), (pin.Name, pin.Description));
        Assert.Equal("Ω_NET", Assert.Single(read.NetLabels).Text);
        Assert.Equal("Ω_PWR", Assert.Single(read.PowerObjects).Text);
        Assert.Equal("Ω label", Assert.Single(read.Labels).Text);
        Assert.Equal("Ω frame", Assert.Single(read.TextFrames).Text);
        var note = (SchNote)Assert.Single(read.Notes);
        Assert.Equal(("Ω note", "Ω author"), (note.Text, note.Author));
        Assert.Equal("Ω link", ((SchHyperlink)Assert.Single(read.Hyperlinks)).Text);
        var port = Assert.Single(read.Ports);
        Assert.Equal(("Ω_SENSE", "µBUS"), (port.Name, port.HarnessType));
        var sheet = (SchSheetSymbol)Assert.Single(read.SheetSymbols);
        Assert.Equal(("Ω_SHEET", "Ω.SchDoc"), (sheet.SheetName, sheet.FileName));
        var entry = Assert.Single(sheet.Entries);
        Assert.Equal(("Ω_SENSE", "µBUS"), (entry.Name, entry.HarnessType));

        // Read and saved, it is the same file.
        Assert.Equal(Records(file, maskIds: false), Records(Write(read), maskIds: false));
    }

    [Fact]
    public void LoadedSheet_PortAndNoErcEdits_AreWrittenOverTheirRecords()
    {
        var directory = Path.GetDirectoryName(FixturePath())!;

        // DAC.SchDoc's ports are read with their names shown: Altium stores only a hidden one (PortNameIsHidden).
        var dac = File.ReadAllBytes(Path.Combine(directory, "DAC.SchDoc"));
        var sheet = Read(dac);
        Assert.All(sheet.Ports, p => Assert.True(p.ShowNetName));
        var port = sheet.Ports.Single(p => p.UniqueId == "USWWMRNI");
        port.Name = "CS_N";
        port.ShowNetName = false;
        port.IoType = 3;

        var before = Records(dac, maskIds: false);
        var after = Records(Write(sheet), maskIds: false);
        Assert.Equal(before[180].Replace("|IOType=2|", "|IOType=3|").Replace("|Name=CS|", "|Name=CS_N|") + "|PortNameIsHidden=T",
            after[180]);
        Assert.Equal(1, Enumerable.Range(0, before.Count).Count(i => before[i] != after[i]));

        // Overview.SchDoc's No-ERC markers are read as Altium stores them: thin crosses turned 90 degrees, active and
        // suppressing everything. What a marker suppresses goes after SuppressAll, as Altium writes it.
        var overview = File.ReadAllBytes(Path.Combine(directory, "Overview.SchDoc"));
        sheet = Read(overview);
        Assert.All(sheet.NoErcs, n => Assert.Equal((0, 1, true, true), (n.Symbol, n.Orientation, n.IsActive, n.SuppressAll)));
        var marker = sheet.NoErcs.Single(n => n.UniqueId == "ZWQXRJBM");
        marker.Symbol = 2;
        marker.SuppressAll = false;
        marker.ConnectionPairsToSuppress = "PNP_UNC";

        before = Records(overview, maskIds: false);
        after = Records(Write(sheet), maskIds: false);
        Assert.Equal(before[362].Replace("|Symbol=Thin Cross|", "|Symbol=Small Cross|")
                .Replace("|SuppressAll=T|", "|SuppressAll=F|ConnectionPairsToSuppress=PNP_UNC|"),
            after[362]);
        Assert.Equal(1, Enumerable.Range(0, before.Count).Count(i => before[i] != after[i]));
    }

    [Fact]
    public void LoadedSheet_WithObjectsAdded_PutsThemBeforeTheJunctionsAltiumPlaced()
    {
        // Overview.SchDoc ends with two junctions Altium Designer placed itself; it writes those after every other
        // object, so the objects added to the sheet go before them (as its re-save of this document has them).
        var path = Path.Combine(Path.GetDirectoryName(FixturePath())!, "Overview.SchDoc");
        var reference = File.ReadAllBytes(path);
        var document = Read(reference);
        document.AddPrimitive(new SchNetLabel { Text = "ADDED", Location = P(900, 6900) });
        document.AddPrimitive(new SchSheetSymbol
        {
            Location = P(1000, 7000), XSize = Coord.FromMils(1500), YSize = Coord.FromMils(500),
            SheetName = "NEW", FileName = "New.SchDoc",
        });

        var before = Records(reference, maskIds: false);
        var after = Records(Write(document), maskIds: false);

        Assert.Equal(before[0].Replace("|Weight=403|", "|Weight=407|"), after[0]);
        Assert.Equal(before.Take(402).Skip(1), after.Take(402).Skip(1));
        Assert.StartsWith("|RECORD=25|IndexInSheet=81|", after[402]);
        Assert.StartsWith("|RECORD=15|IndexInSheet=82|", after[403]);
        Assert.StartsWith("|RECORD=32|OwnerIndex=402|IndexInSheet=-1|OwnerPartId=-1|Location.X=100|Location.Y=710|", after[404]);
        Assert.StartsWith("|RECORD=33|OwnerIndex=402|IndexInSheet=-1|OwnerPartId=-1|Location.X=100|Location.Y=700|", after[405]);
        Assert.All(before.Skip(402), r => Assert.StartsWith("|RECORD=29|IndexInSheet=-1|", r));
        Assert.Equal(before.Skip(402), after.Skip(406));
    }

    [Fact]
    public void SheetObject_AddedToAComponent_IsPlacedInPartOne()
    {
        var component = new SchComponent { Name = "X" };
        var wire = new SchWire();
        component.AddWire(wire);

        Assert.Equal(1, wire.OwnerPartId);

        // Part zero (shared by every part) is kept.
        var shared = new SchNetLabel { OwnerPartId = 0 };
        component.AddNetLabel(shared);
        Assert.Equal(0, shared.OwnerPartId);
    }

    [Fact]
    public void LoadedSheet_IsWrittenAsRead()
    {
        var reference = File.ReadAllBytes(FixturePath());

        Assert.Equal(Records(reference, maskIds: false), Records(Write(Read(reference)), maskIds: false));
    }

    [Fact]
    public void LoadedSheet_PinEdits_AreWrittenOverTheirRecords()
    {
        var reference = File.ReadAllBytes(FixturePath());
        var document = Read(reference);
        var pins = ((SchComponent)document.Components.Single()).Pins.Cast<SchPin>().ToList();
        pins[0].Name = "TX";
        pins[1].Functions = ["NEW_FN"];
        pins[3].Functions = ["I2C1_SDA"];

        var before = Records(reference, maskIds: false);
        var after = Records(Write(document), maskIds: false);

        // Only the three edited pins' records change, each only in what was edited.
        Assert.Equal(before.Count, after.Count);
        var changed = Enumerable.Range(0, before.Count).Where(i => before[i] != after[i]).ToList();
        Assert.Equal([31, 33, 37], changed); // the header is record 0
        Assert.Equal(before[31].Replace("|Name=PA0|", "|Name=TX|"), after[31]);
        Assert.Equal(before[33] + "|PinDefinedFunctionsCount=1|PinDefinedFunction1=NEW_FN", after[33]);
        Assert.EndsWith("|UniqueID=MNWXLXLF|PinDefinedFunctionsCount=1|PinDefinedFunction1=I2C1_SDA", after[37]);
        Assert.StartsWith(before[37][..before[37].IndexOf("|PinDefinedFunctionsCount", StringComparison.Ordinal)], after[37]);

        var read = Read(Write(document));
        var readPins = ((SchComponent)read.Components.Single()).Pins.Cast<SchPin>().ToList();
        Assert.Equal("TX", readPins[0].Name);
        Assert.Equal(["NEW_FN"], readPins[1].Functions);
        Assert.Equal(["I2C1_SDA"], readPins[3].Functions);
    }

    [Fact]
    public void LoadedSheet_OtherEdits_AreWrittenOverTheirRecords()
    {
        var reference = File.ReadAllBytes(FixturePath());
        var document = Read(reference);
        var component = (SchComponent)document.Components.Single();
        ((SchParameter)component.Parameters.Single(p => p.Name == "Designator")).Value = "U7";
        ((SchRectangle)component.Rectangles.Single()).Color = 255;
        var title = (SchParameter)document.Parameters.Single(p => p.Name == "Title");
        title.Value = "Pin functions";

        var before = Records(reference, maskIds: false);
        var after = Records(Write(document), maskIds: false);

        Assert.Equal(before[20].Replace("|Text=*|", "|Text=Pin functions|"), after[20]);
        Assert.Equal(before[30].Replace("|Color=128|", "|Color=255|"), after[30]);
        Assert.Equal(before[39].Replace("|Text=U1|", "|Text=U7|"), after[39]);
        Assert.Equal(3, Enumerable.Range(0, before.Count).Count(i => before[i] != after[i]));
    }

    [Fact]
    public void LoadedSheet_WithObjectsAdded_KeepsItsRecordsAndPlacesTheNewOnes()
    {
        var reference = File.ReadAllBytes(FixturePath());
        var document = Read(reference);
        var component = (SchComponent)document.Components.Single();
        component.AddPin(new SchPin
        {
            Designator = "5", Name = "PA4", Location = P(2000, 1600), Length = Coord.FromMils(300),
            Orientation = PinOrientation.Left, UniqueId = "NEWPINID",
        });
        ((SchPin)component.Pins[1]).Name = "RENAMED";
        var wire = SchWire.Create().From(Coord.FromMils(1700), Coord.FromMils(2000))
            .To(Coord.FromMils(1500), Coord.FromMils(2000)).Build();
        document.AddPrimitive(wire);

        var before = Records(reference, maskIds: false);
        var after = Records(Write(document), maskIds: false);

        // The header counts the three records added; the records read come first, as read (but for the renamed pin);
        // the new pin and its PinUniqueId parameter go before the component's designator and comment, and the wire,
        // numbered after the sheet's last object, at the end.
        Assert.Equal(before[0].Replace("|Weight=41|", "|Weight=44|"), after[0]);
        Assert.Equal(before.Skip(1).Take(38).Select(r => r.Replace("|Name=PA1|", "|Name=RENAMED|")), after.Skip(1).Take(38));
        Assert.StartsWith("|RECORD=2|OwnerIndex=28|OwnerPartId=1|", after[39]);
        Assert.Contains("|Name=PA4|Designator=5|", after[39]);
        Assert.Matches(@"^\|RECORD=41\|OwnerIndex=38\|OwnerPartId=-1\|Location.X=200\|Location.Y=160\|Color=8388608" +
            @"\|FontID=1\|IsHidden=T\|Text=NEWPINID\|Name=PinUniqueId\|UniqueID=[A-Z]{8}$", after[40]);
        Assert.Equal(before.Skip(39), after.Skip(41).Take(3));
        Assert.Equal($"|RECORD=27|IndexInSheet=28|OwnerPartId=-1|LineWidth=1|Color=8388608|UniqueID={wire.UniqueId}" +
            "|LocationCount=2|X1=170|Y1=200|X2=150|Y2=200", after[44]);

        var read = Read(Write(document));
        Assert.Equal(["PA0", "RENAMED", "PA2", "PA3", "PA4"], ((SchComponent)read.Components.Single()).Pins.Select(p => p.Name));
        Assert.Single(read.Wires);
    }

    [Fact]
    public void LoadedSheet_WithAComponentRemoved_PointsOwnersAtTheirNewPlaces()
    {
        var document = new SchDocument();
        var first = PlacedSymbol();
        document.AddComponent(first);
        var second = new SchComponent { Name = "RES", Location = P(4000, 2000), DesignatorPrefix = "R" };
        second.AddPin(new SchPin { Designator = "1", Name = "A", Location = P(4000, 2000), Length = Coord.FromMils(100) });
        document.AddComponent(second);
        var loaded = Read(Write(document));
        ((ISchDocument)loaded).RemoveComponent(loaded.Components[0]);

        var records = Records(Write(loaded), maskIds: false);

        // The second component is now right after the sheet's parameters (record 28) and owns its children there.
        Assert.Contains("|Weight=34|", records[0]);
        Assert.StartsWith("|RECORD=1|LibReference=RES|", records[29]);
        Assert.Contains("|IndexInSheet=28|", records[29]); // as it was read: its number on the sheet is kept
        Assert.StartsWith("|RECORD=2|OwnerIndex=28|", records[30]);
        Assert.StartsWith("|RECORD=41|OwnerIndex=29|", records[31]);
        Assert.Contains("|Name=PinUniqueId|", records[31]);
        Assert.StartsWith("|RECORD=34|OwnerIndex=28|", records[32]);
        Assert.StartsWith("|RECORD=41|OwnerIndex=28|", records[33]);
        Assert.Equal("|RECORD=44|OwnerIndex=28", records[34]);

        var read = Read(Write(loaded));
        var component = (SchComponent)Assert.Single(read.Components);
        Assert.Equal("R?", component.Designator);
        Assert.Equal("A", Assert.Single(component.Pins).Name);
    }

    [Fact]
    public void LoadedSheet_StructurallyEdited_KeepsRecordsWithNoModelWithTheirOwners()
    {
        // A record of a kind with no model that belongs to a component is kept, after the component, owned by where it
        // is written now; it goes with a component that is removed.
        var document = new SchDocument();
        document.AddComponent(PlacedSymbol());
        var second = new SchComponent { Name = "RES", Location = P(4000, 2000), DesignatorPrefix = "R" };
        second.AddPin(new SchPin { Designator = "1", Name = "A", Location = P(4000, 2000), Length = Coord.FromMils(100) });
        document.AddComponent(second);
        var file = Write(document);
        var records = Records(file);
        var firstAt = records.FindIndex(r => r.StartsWith("|RECORD=1|LibReference=MCU_FUNCS|")) - 1;
        var secondAt = records.FindIndex(r => r.StartsWith("|RECORD=1|LibReference=RES|")) - 1;
        var loaded = Read(WithRecordsAppended(file,
            $"|RECORD=250|OwnerIndex={firstAt}|Note=first's", $"|RECORD=250|OwnerIndex={secondAt}|Note=second's"));
        ((ISchDocument)loaded).RemoveComponent(loaded.Components[0]);

        var after = Records(Write(loaded), maskIds: false);

        var kept = Assert.Single(after, r => r.StartsWith("|RECORD=250|"));
        var nowAt = after.FindIndex(r => r.StartsWith("|RECORD=1|LibReference=RES|")) - 1;
        Assert.Equal($"|RECORD=250|OwnerIndex={nowAt}|Note=second's", kept);
        Assert.True(after.IndexOf(kept) > nowAt + 1);
        Assert.Contains($"|Weight={after.Count - 1}|", after[0]);
    }

    // A file with records added at the end of its FileHeader stream.
    private static byte[] WithRecordsAppended(byte[] file, params string[] records)
    {
        var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        using (var root = RootStorage.Open(ms, StorageModeFlags.LeaveOpen))
        {
            var data = new MemoryStream();
            using (var read = root.OpenStream("FileHeader"))
                read.CopyTo(data);
            foreach (var record in records)
            {
                var text = Encoding.Latin1.GetBytes(record + "\0");
                data.Write(BitConverter.GetBytes(text.Length));
                data.Write(text);
            }
            using var write = root.OpenStream("FileHeader");
            write.SetLength(0);
            write.Write(data.ToArray());
        }
        return ms.ToArray();
    }
}
