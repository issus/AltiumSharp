using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// A schematic library built entirely in code must be written the way Altium Designer writes a library it created:
/// the same file header, the same records with the same default properties in the same order, and the same
/// storage layout. The expected record text below was taken from libraries Altium Designer (Develop 26.8) created
/// and saved; only the random 8-letter UniqueIDs are masked when comparing.
/// </summary>
public sealed partial class SchLibAuthoringTests
{
    [GeneratedRegex("UniqueID=[A-Z]{8}")]
    private static partial Regex UniqueIdPattern();

    private static byte[] Write(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        return ms.ToArray();
    }

    private static SchLibrary Read(byte[] file) => new SchLibReader().Read(new MemoryStream(file));

    // The records of one stream, text records as their parameter string (UniqueIDs masked) and binary records
    // (pins) as "BINARY".
    private static List<string> Records(byte[] file, string storage, string stream = "Data")
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        var data = string.IsNullOrEmpty(storage)
            ? root.ReadStreamData(stream)
            : root.OpenStorage(storage).ReadStreamData(stream);
        var records = new List<string>();
        for (var pos = 0; pos + 4 <= data.Length;)
        {
            var header = BitConverter.ToInt32(data, pos);
            var length = header & 0xFFFFFF;
            var binary = (header >> 24) != 0;
            records.Add(binary
                ? "BINARY"
                : UniqueIdPattern().Replace(Encoding.Latin1.GetString(data, pos + 4, length).TrimEnd('\0'), "UniqueID=X"));
            pos += 4 + length;
        }
        return records;
    }

    private static List<EntryInfo> Entries(byte[] file)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        return root.EnumerateEntries().ToList();
    }

    private static CoordPoint P(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

    private const string DesignatorRecord =
        "|RECORD=34|IndexInSheet=-1|OwnerPartId=-1|Location.X=-5|Location.Y=5|Color=8388608|FontID=1|Text=*|Name=Designator|ReadOnlyState=1|UniqueID=X";

    private const string CommentRecord =
        "|RECORD=41|IndexInSheet=-1|OwnerPartId=-1|Location.X=-5|Location.Y=-15|Color=8388608|FontID=1|Text=*|Name=Comment|UniqueID=X";

    [Fact]
    public void NewLibrary_IsWrittenAsAltiumWritesANewLibrary()
    {
        var library = (SchLibrary)AltiumLibrary.CreateSchLib();
        library.Add(new SchComponent { Name = "Component_1" });

        var file = Write(library);

        Assert.Equal(
            ["|HEADER=Protel for Windows - Schematic Library Editor Binary File Version 5.0|Weight=5|MinorVersion=9" +
             "|UniqueID=X|FontIdCount=1|Size1=10|FontName1=Times New Roman|UseMBCS=T|IsBOC=T|SheetStyle=9|BorderOn=T" +
             "|SheetNumberSpaceSize=12|AreaColor=16317695|SnapGridOn=T|SnapGridSize=10|VisibleGridOn=T|VisibleGridSize=10" +
             "|CustomX=18000|CustomY=18000|UseCustomSheet=T|ReferenceZonesOn=T|Display_Unit=0|CompCount=1" +
             "|LibRef0=Component_1|PartCount0=2"],
            Records(file, "", "FileHeader"));
        Assert.Equal(["|HEADER=Icon storage"], Records(file, "", "Storage"));
        Assert.Equal(
            ["|RECORD=1|LibReference=Component_1|PartCount=2|DisplayModeCount=1|IndexInSheet=-1|OwnerPartId=-1" +
             "|CurrentPartId=1|LibraryPath=*|SourceLibraryName=*|SheetPartFileName=*|TargetFileName=*|UniqueID=X" +
             "|AreaColor=11599871|Color=128|PartIDLocked=T",
             DesignatorRecord, CommentRecord, "|RECORD=44"],
            Records(file, "Component_1"));

        var entries = Entries(file);
        Assert.Equal(["Component_1", "FileHeader", "Storage"], entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        // Altium gives each component storage its own random class id and no modification time.
        var storage = Assert.Single(entries, e => e.Type == EntryType.Storage);
        Assert.NotEqual(Guid.Empty, storage.CLSID);
        Assert.Equal(DateTime.FromFileTimeUtc(0), storage.ModifiedTime);
    }

    [Fact]
    public void NewObjects_GetAltiumDesignerDefaults()
    {
        var library = new SchLibrary();
        SchComponent Component(string name)
        {
            var c = new SchComponent { Name = name };
            library.Add(c);
            return c;
        }

        Component("LINE").AddLine(new SchLine { End = P(100, 100) });
        Component("RECT").AddRectangle(new SchRectangle { Corner2 = P(200, 100) });
        Component("ARC").AddArc(new SchArc { Radius = Coord.FromMils(100) });
        Component("ELLIPSE").AddEllipse(new SchEllipse { RadiusX = Coord.FromMils(100), RadiusY = Coord.FromMils(50) });
        Component("POLYLINE").AddPolyline(SchPolyline.Create().AddVertex(Coord.Zero, Coord.Zero)
            .AddVertex(Coord.FromMils(100), Coord.Zero).AddVertex(Coord.FromMils(100), Coord.FromMils(100)).Build());
        Component("POLYGON").AddPolygon(SchPolygon.Create().AddVertex(Coord.Zero, Coord.Zero)
            .AddVertex(Coord.FromMils(100), Coord.Zero).AddVertex(Coord.FromMils(100), Coord.FromMils(100)).Build());
        Component("BEZIER").AddBezier(SchBezier.Create().AddPoint(Coord.Zero, Coord.Zero)
            .AddPoint(Coord.FromMils(100), Coord.FromMils(100)).AddPoint(Coord.FromMils(200), Coord.FromMils(100))
            .AddPoint(Coord.FromMils(300), Coord.Zero).Build());
        Component("LABEL").AddLabel(new SchLabel { Text = "Text" });
        Component("TEXTFRAME").AddTextFrame(new SchTextFrame { Corner2 = P(300, 100), Text = "Text" });
        Component("ROUNDRECT").AddRoundedRectangle(new SchRoundedRectangle { Corner2 = P(200, 100) });
        Component("PIE").AddPie(new SchPie { Radius = Coord.FromMils(100) });
        Component("ELLIPTICALARC").AddEllipticalArc(new SchEllipticalArc
            { PrimaryRadius = Coord.FromMils(100), SecondaryRadius = Coord.FromMils(50) });
        Component("PARAMETER").AddParameter(new SchParameter { Name = "P1", Value = "V1" });

        var file = Write(library);
        string Primitive(string component) => Records(file, component)[1];

        // A graphic drawn in Altium's symbol editor belongs to the part it is drawn on and is not accessible on its own.
        const string Drawn = "IsNotAccesible=T|OwnerPartId=1";
        Assert.Equal($"|RECORD=13|{Drawn}|Corner.X=10|Corner.Y=10|LineWidth=1|Color=16711680|UniqueID=X", Primitive("LINE"));
        Assert.Equal($"|RECORD=14|{Drawn}|Corner.X=20|Corner.Y=10|Color=128|AreaColor=11599871|IsSolid=T|UniqueID=X",
            Primitive("RECT"));
        Assert.Equal($"|RECORD=12|{Drawn}|Radius=10|LineWidth=1|StartAngle=30.000|EndAngle=330.000|Color=16711680|UniqueID=X",
            Primitive("ARC"));
        Assert.Equal($"|RECORD=8|{Drawn}|Radius=10|SecondaryRadius=5|Color=16711680|AreaColor=12632256|IsSolid=T|UniqueID=X",
            Primitive("ELLIPSE"));
        Assert.Equal($"|RECORD=6|{Drawn}|LineWidth=1|Color=16711680|LocationCount=3|X2=10|X3=10|Y3=10|UniqueID=X",
            Primitive("POLYLINE"));
        Assert.Equal(
            $"|RECORD=7|{Drawn}|LineWidth=3|Color=16711680|AreaColor=12632256|IsSolid=T|LocationCount=3|X2=10|X3=10|Y3=10|UniqueID=X",
            Primitive("POLYGON"));
        Assert.Equal($"|RECORD=5|{Drawn}|LineWidth=1|Color=255|LocationCount=4|X2=10|Y2=10|X3=20|Y3=10|X4=30|UniqueID=X",
            Primitive("BEZIER"));
        Assert.Equal($"|RECORD=4|{Drawn}|Color=8388608|FontID=1|Text=Text|UniqueID=X", Primitive("LABEL"));
        Assert.Equal(
            $"|RECORD=28|{Drawn}|Corner.X=30|Corner.Y=10|AreaColor=16777215|FontID=1|IsSolid=T|Alignment=1|WordWrap=T" +
            "|ClipToRect=T|Text=Text|TextMargin_Frac=5|UniqueID=X",
            Primitive("TEXTFRAME"));
        Assert.Equal(
            $"|RECORD=10|{Drawn}|Corner.X=20|Corner.Y=10|CornerXRadius=20|CornerYRadius=20|Color=16711680|AreaColor=12632256" +
            "|IsSolid=T|UniqueID=X",
            Primitive("ROUNDRECT"));
        // Altium gives a pie no UniqueID.
        Assert.Equal(
            $"|RECORD=9|{Drawn}|Radius=10|LineWidth=1|StartAngle=30.000|EndAngle=330.000|Color=16711680|AreaColor=12632256|IsSolid=T",
            Primitive("PIE"));
        Assert.Equal(
            $"|RECORD=11|{Drawn}|Radius=10|SecondaryRadius=5|LineWidth=1|StartAngle=30.000|EndAngle=330.000|Color=16711680|UniqueID=X",
            Primitive("ELLIPTICALARC"));
        // A parameter added to a component belongs to the whole component and starts hidden.
        Assert.Equal("|RECORD=41|OwnerPartId=-1|Color=8388608|FontID=1|IsHidden=T|Text=V1|Name=P1|UniqueID=X",
            Primitive("PARAMETER"));
    }

    [Fact]
    public void NewPin_GetsAltiumDesignerDefaults()
    {
        var pin = new SchPin();

        Assert.Equal(Coord.FromMils(300), pin.Length);
        Assert.Equal(OriginalCircuit.Altium.Models.Sch.PinElectricalType.Passive, pin.ElectricalType);
        Assert.Equal(-1, pin.OwnerPartId);

        var component = new SchComponent { Name = "PIN" };
        component.AddPin(pin);
        Assert.Equal(1, pin.OwnerPartId);
        Assert.True(pin.IsNotAccessible);
    }

    [Fact]
    public void Component_ChildrenAreNumberedInOrder_ThenDesignatorAndComment_ThenModels()
    {
        var component = new SchComponent
        {
            Name = "LM358", Description = "Dual op-amp", DesignatorPrefix = "U", Comment = "LM358", PartCount = 2,
        };
        component.AddRectangle(new SchRectangle { Corner2 = P(600, 400) });
        component.AddPin(new SchPin { Designator = "3", Name = "+IN", Location = P(0, 300), Orientation = PinOrientation.Left });
        component.AddRectangle(new SchRectangle { OwnerPartId = 2, Corner2 = P(600, 400) });
        component.AddPin(new SchPin { OwnerPartId = 2, Designator = "5", Name = "+IN", Location = P(0, 300) });
        component.AddParameter(new SchParameter { Name = "Manufacturer", Value = "Texas Instruments" });
        component.AddFootprint("SOIC127P600X175-8N", description: "SOIC-8");
        var library = new SchLibrary();
        library.Add(component);

        var file = Write(library);
        var records = Records(file, "LM358");

        Assert.Equal(
            "|RECORD=1|LibReference=LM358|ComponentDescription=Dual op-amp|PartCount=3|DisplayModeCount=1|IndexInSheet=-1" +
            "|OwnerPartId=-1|CurrentPartId=1|LibraryPath=*|SourceLibraryName=*|SheetPartFileName=*|TargetFileName=*" +
            "|UniqueID=X|AreaColor=11599871|Color=128|PartIDLocked=T|AllPinCount=2",
            records[0]);
        // IndexInSheet is the child's position among the component's children (0 is not written).
        Assert.Equal("|RECORD=14|IsNotAccesible=T|OwnerPartId=1|Corner.X=60|Corner.Y=40|Color=128|AreaColor=11599871|IsSolid=T|UniqueID=X",
            records[1]);
        Assert.Equal("BINARY", records[2]);
        Assert.StartsWith("|RECORD=14|IsNotAccesible=T|IndexInSheet=2|OwnerPartId=2|", records[3], StringComparison.Ordinal);
        Assert.Equal("BINARY", records[4]);
        Assert.Equal(
            "|RECORD=41|IndexInSheet=4|OwnerPartId=-1|Color=8388608|FontID=1|IsHidden=T|Text=Texas Instruments" +
            "|Name=Manufacturer|UniqueID=X",
            records[5]);
        // The designator prefix is written unannotated, the comment as given.
        Assert.Equal(DesignatorRecord.Replace("Text=*", "Text=U?", StringComparison.Ordinal), records[6]);
        Assert.Equal(CommentRecord.Replace("Text=*", "Text=LM358", StringComparison.Ordinal), records[7]);
        Assert.Equal("|RECORD=44", records[8]);
        Assert.Equal(
            "|RECORD=45|OwnerIndex=8|IndexInSheet=-1|Description=SOIC-8|ModelName=SOIC127P600X175-8N|ModelType=PCBLIB" +
            "|DatafileCount=1|ModelDatafileEntity0=SOIC127P600X175-8N|ModelDatafileKind0=PCBLib|IsCurrent=T|UniqueID=X",
            records[9]);
        Assert.Equal(["|RECORD=46|OwnerIndex=9", "|RECORD=48|OwnerIndex=9"], records[10..]);

        // The header lists the component, and its weight counts every component record plus one.
        var header = Assert.Single(Records(file, "", "FileHeader"));
        Assert.Contains("|Weight=13|", header, StringComparison.Ordinal);
        Assert.EndsWith("|CompCount=1|LibRef0=LM358|CompDescr0=Dual op-amp|PartCount0=3", header, StringComparison.Ordinal);

        var read = (SchComponent)Read(file).Components.Single();
        Assert.Equal("U?", read.DesignatorPrefix);
        Assert.Equal("LM358", read.Comment);
        var footprint = (SchImplementation)Assert.Single(read.Implementations);
        Assert.Equal("SOIC127P600X175-8N", footprint.ModelName);
        Assert.Equal(["SOIC127P600X175-8N"], footprint.DataFileEntities);
        Assert.True(footprint.IsCurrent);
        Assert.Equal(["Manufacturer", "Designator", "Comment"], read.Parameters.Select(p => p.Name));
    }

    [Fact]
    public void ComponentWithLongName_IsStoredUnderASectionKey()
    {
        var library = new SchLibrary();
        library.Add(new SchComponent { Name = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_LONG" });
        library.Add(new SchComponent { Name = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_LONG2" });
        library.Add(new SchComponent { Name = "SHORT" });

        var file = Write(library);

        // Names of 31 characters or more are cut to 31; a clash is cut to 30 and numbered.
        Assert.Equal(
            ["|KeyCount=2|LibRef0=ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_LONG|SectionKey0=ABCDEFGHIJKLMNOPQRSTUVWXYZ01234" +
             "|LibRef1=ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_LONG2|SectionKey1=ABCDEFGHIJKLMNOPQRSTUVWXYZ01231"],
            Records(file, "", "SectionKeys"));
        Assert.Equal(
            ["ABCDEFGHIJKLMNOPQRSTUVWXYZ01231", "ABCDEFGHIJKLMNOPQRSTUVWXYZ01234", "SHORT"],
            Entries(file).Where(e => e.Type == EntryType.Storage).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_LONG", "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_LONG2", "SHORT"],
            Read(file).Components.Select(c => c.Name));
    }

    [Fact]
    public void AddFont_IsListedInTheHeaderFontTable()
    {
        var library = new SchLibrary();
        var fontId = library.AddFont("Arial", 8, bold: true);
        Assert.Equal(fontId, library.AddFont("Arial", 8, bold: true));
        var component = new SchComponent { Name = "C" };
        component.AddLabel(new SchLabel { Text = "Bold", FontId = fontId });
        library.Add(component);

        var file = Write(library);

        Assert.Equal(2, fontId);
        Assert.Contains("|FontIdCount=2|Size1=10|FontName1=Times New Roman|Size2=8|Bold2=T|FontName2=Arial|",
            Records(file, "", "FileHeader")[0], StringComparison.Ordinal);
        Assert.Contains("|FontID=2|", Records(file, "C")[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Vertices_AreStoredInDxpUnits_WithAFractionalRemainder()
    {
        var component = new SchComponent { Name = "C" };
        component.AddPolyline(SchPolyline.Create()
            .AddVertex(Coord.FromMils(200), Coord.FromMils(150))
            .AddVertex(Coord.FromMils(152.5), Coord.FromMils(-50))
            .Build());
        var library = new SchLibrary();
        library.Add(component);

        var file = Write(library);

        // 1 DXP unit = 10 mil: 200 mil is X1=20, 152.5 mil is 15 units plus 2.5 mil (25000 raw).
        Assert.Contains("|LocationCount=2|X1=20|Y1=15|X2=15|X2_Frac=25000|Y2=-5|", Records(file, "C")[1],
            StringComparison.Ordinal);
        var polyline = (SchPolyline)((SchComponent)Read(file).Components.Single()).Polylines.Single();
        Assert.Equal([P(200, 150), P(152.5, -50)], polyline.Vertices);
    }

    [Fact]
    public void LoadedLibrary_EditsSurviveSaving()
    {
        var original = new SchLibrary();
        var first = new SchComponent { Name = "FIRST" };
        first.AddRectangle(new SchRectangle { Corner2 = P(100, 100) });
        first.AddLine(new SchLine { End = P(100, 0) });
        original.Add(first);
        var loaded = Read(Write(original));

        // remove a child from a loaded component, add a child and a whole new component
        var loadedFirst = (SchComponent)loaded.Components.Single();
        Assert.True(((ISchComponent)loadedFirst).RemoveLine(loadedFirst.Lines.Single()));
        loadedFirst.AddLabel(new SchLabel { Text = "Added" });
        loaded.Add(new SchComponent { Name = "SECOND" });
        var file = Write(loaded);

        var records = Records(file, "FIRST");
        Assert.DoesNotContain(records, r => r.StartsWith("|RECORD=13|", StringComparison.Ordinal));
        Assert.Contains("|RECORD=4|IsNotAccesible=T|IndexInSheet=1|OwnerPartId=1|", records[2], StringComparison.Ordinal);
        Assert.EndsWith("|CompCount=2|LibRef0=FIRST|PartCount0=2|LibRef1=SECOND|PartCount1=2",
            Records(file, "", "FileHeader")[0], StringComparison.Ordinal);
        var reread = Read(file);
        Assert.Equal(["FIRST", "SECOND"], reread.Components.Select(c => c.Name));
        Assert.Empty(((SchComponent)reread.Components[0]).Lines);
    }

    // The part and display mode of each binary pin record of a component: a pin record stores its part as an
    // Int16 at offset 5 and its display mode as the byte at offset 7.
    private static List<(int Part, int Mode)> PinParts(byte[] file, string storage)
    {
        using var root = RootStorage.Open(new MemoryStream(file));
        var data = root.OpenStorage(storage).ReadStreamData("Data");
        var pins = new List<(int, int)>();
        for (var pos = 0; pos + 4 <= data.Length;)
        {
            var header = BitConverter.ToInt32(data, pos);
            var length = header & 0xFFFFFF;
            if ((header >> 24) != 0)
                pins.Add((BitConverter.ToInt16(data, pos + 4 + 5), data[pos + 4 + 7]));
            pos += 4 + length;
        }
        return pins;
    }

    [Fact]
    public void PinsAndGraphics_InPartZeroAndAlternateViews_AreWrittenAsAltiumWritesThem()
    {
        // As Altium Designer writes a 3-part component with an alternate view: a pin keeps its part (part 0 = shared
        // by every part) and its view, and a graphic in part 0 is written without an OwnerPartId.
        var component = new SchComponent { Name = "ALTMODE", PartCount = 3, DisplayModeCount = 2 };
        component.AddPin(new SchPin { Designator = "1", Name = "1", OwnerPartId = 1 });
        component.AddPin(new SchPin { Designator = "1", Name = "1", OwnerPartId = 1, OwnerPartDisplayMode = 1, Location = P(0, 100) });
        component.AddPin(new SchPin { Designator = "2", Name = "2", OwnerPartId = 2 });
        component.AddPin(new SchPin { Designator = "8", Name = "8", OwnerPartId = 0, Location = P(0, 200) });
        component.AddRectangle(new SchRectangle { OwnerPartId = 0, Corner2 = P(100, 100) });
        var library = new SchLibrary();
        library.Add(component);

        var file = Write(library);

        Assert.StartsWith("|RECORD=1|LibReference=ALTMODE|PartCount=4|DisplayModeCount=2|", Records(file, "ALTMODE")[0],
            StringComparison.Ordinal);
        Assert.Equal([(1, 0), (1, 1), (2, 0), (0, 0)], PinParts(file, "ALTMODE"));
        Assert.StartsWith("|RECORD=14|IsNotAccesible=T|IndexInSheet=4|Corner.X=10|", Records(file, "ALTMODE")[5],
            StringComparison.Ordinal);

        var read = (SchComponent)Read(file).Components.Single();
        Assert.Equal([(1, 0), (1, 1), (2, 0), (0, 0)],
            read.Pins.Cast<SchPin>().Select(p => (p.OwnerPartId, p.OwnerPartDisplayMode)));
        Assert.Equal(0, ((SchRectangle)read.Rectangles.Single()).OwnerPartId);
        Assert.Equal(2, read.DisplayModeCount);
        // Read and saved again, the component's records are unchanged.
        static byte[] Data(byte[] f)
        {
            using var root = RootStorage.Open(new MemoryStream(f));
            return root.OpenStorage("ALTMODE").ReadStreamData("Data");
        }
        Assert.Equal(Data(file), Data(Write(Read(file))));
    }

    [Fact]
    public void ChildAddedWithoutAPart_GoesInPartOne_ButPartZeroIsKept()
    {
        var component = new SchComponent { Name = "PARTS", PartCount = 2 };
        var unplaced = new SchPin();
        var shared = new SchPin { OwnerPartId = 0 };
        var wire = new SchWire();
        component.AddPin(unplaced);
        component.AddPin(shared);
        component.AddWire(wire);

        Assert.Equal(1, unplaced.OwnerPartId);
        Assert.Equal(0, shared.OwnerPartId);
        // A wire starts at part 0 rather than -1, so 0 still means "no part yet" for it.
        Assert.Equal(1, wire.OwnerPartId);
    }
}
