using System.Globalization;
using OriginalCircuit.Altium.Models.Database;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Placing a library symbol on a sheet, as Altium Designer places one: the symbol's graphics are copied and turned,
/// its fonts merged into the sheet's, its visible parameters positioned, and a database part's link, parameters and
/// footprints added.
/// </summary>
public sealed class ComponentPlacementTests
{
    private static CoordPoint Mils(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

    // A two-pin symbol like a resistor: a 40 x 10 mil body with a pin each side, and an arc and a label to turn.
    internal static SchComponent Symbol()
    {
        var symbol = new SchComponent
        {
            Name = "RESISTOR",
            Description = "Resistor",
            DesignatorPrefix = "R",
            PartCount = 1,
            Fonts = [new SchFontDefinition(1, "Times New Roman", 10, false, false, false), new SchFontDefinition(2, "Arial", 12, true, false, false)],
        };
        symbol.AddRectangle(new SchRectangle { Corner1 = Mils(-20, -5), Corner2 = Mils(20, 5), OwnerPartId = 1 });
        symbol.AddPin(new SchPin { Name = "1", Designator = "1", Location = Mils(-20, 0), Length = Coord.FromMils(10), Orientation = PinOrientation.Left, OwnerPartId = 1 });
        symbol.AddPin(new SchPin { Name = "2", Designator = "2", Location = Mils(20, 0), Length = Coord.FromMils(10), Orientation = PinOrientation.Right, OwnerPartId = 1 });
        symbol.AddArc(new SchArc { Center = Mils(0, 10), Radius = Coord.FromMils(5), StartAngle = 0, EndAngle = 90, OwnerPartId = 1 });
        symbol.AddLabel(new SchLabel { Text = "R", Location = Mils(0, -10), FontId = 2, OwnerPartId = 1 });
        symbol.AddParameter(new SchParameter { Name = "Designator", Value = "R?", IsVisible = true, Location = Mils(-5, 5) });
        symbol.AddParameter(new SchParameter { Name = "Comment", Value = "=Value", IsVisible = true, Location = Mils(-5, -15) });
        return symbol;
    }

    private static SchDocument RoundTrip(SchDocument document)
    {
        using var ms = new MemoryStream();
        new SchDocWriter().Write(document, ms);
        ms.Position = 0;
        return new SchDocReader().Read(ms);
    }

    [Fact]
    public void Placing_copies_the_symbol_and_links_it_to_its_library()
    {
        var document = new SchDocument();
        var symbol = Symbol();

        var placed = document.PlaceComponent(symbol, Mils(1000, 2000),
            new SchPlacementOptions { Designator = "R7", SourceLibraryName = "Passives.SchLib" });

        Assert.Same(placed, Assert.Single(document.Components));
        Assert.Equal("RESISTOR", placed.LibReference);
        Assert.Equal("*", placed.LibraryPath);
        Assert.Equal("Passives.SchLib", placed.SourceLibraryName);
        Assert.Equal("R7", placed.Designator);
        Assert.Equal(Mils(1000, 2000), placed.Location);
        Assert.Equal(2, placed.Pins.Count);
        Assert.Equal(Mils(980, 2000), placed.Pins[0].Location);
        Assert.NotSame(symbol.Pins[0], placed.Pins[0]);

        // The symbol itself is unchanged.
        Assert.Equal(Mils(-20, 0), symbol.Pins[0].Location);
        Assert.Equal("R?", symbol.Designator);
    }

    [Fact]
    public void A_symbol_built_in_code_takes_its_designator_and_comment()
    {
        // No Designator or Comment parameter: only the prefix and comment a writer would turn into them.
        var symbol = new SchComponent { Name = "Capacitor", DesignatorPrefix = "C", Comment = "100nF" };
        symbol.AddPin(SchPin.Create("1").At(Coord.Zero, Coord.FromMils(20)).Length(Coord.FromMils(80)).Orient(PinOrientation.Up).Build());
        var document = new SchDocument();

        var c21 = document.PlaceComponent(symbol, Mils(1000, 1000), new SchPlacementOptions { Designator = "C21" });
        var c22 = document.PlaceComponent(symbol, Mils(2000, 1000));
        var read = RoundTrip(document);

        Assert.Equal(("C21", "100nF"), (c21.Designator, c21.FindParameter("Comment")!.Value));
        Assert.Equal("C?", c22.Designator);
        Assert.Null(symbol.FindParameter("Designator"));
        Assert.Equal(new[] { "C21", "C?" }, read.Components.Cast<SchComponent>().Select(c => c.Designator));
        Assert.All(read.Components.Cast<SchComponent>(), c =>
            Assert.Single(c.Parameters.OfType<SchParameter>(), p => p.Name == "Designator"));
    }

    [Fact]
    public void Turning_and_mirroring_rotate_first_then_mirror_across_the_vertical()
    {
        var placed = new SchDocument().PlaceComponent(Symbol(), Mils(1000, 1000),
            new SchPlacementOptions { Orientation = 1, IsMirrored = true });

        // (-20, 0) turned a quarter left is (0, -20); mirroring keeps x = 0. Left turned up is Down, which mirroring keeps.
        var pin = (SchPin)placed.Pins[0];
        Assert.Equal(Mils(1000, 980), pin.Location);
        Assert.Equal(PinOrientation.Down, pin.Orientation);
        var pin2 = (SchPin)placed.Pins[1];
        Assert.Equal(Mils(1000, 1020), pin2.Location);
        Assert.Equal(PinOrientation.Up, pin2.Orientation);

        // The body is stored with its lower-left corner first.
        var body = (SchRectangle)Assert.Single(placed.Rectangles);
        Assert.Equal(Mils(995, 980), body.Corner1);
        Assert.Equal(Mils(1005, 1020), body.Corner2);

        // Centre (0, 10) turns to (-10, 0) and mirrors to (10, 0); the sweep 0..90 turns to 90..180 and mirrors to 0..90.
        var arc = (SchArc)Assert.Single(placed.Arcs);
        Assert.Equal(Mils(1010, 1000), arc.Center);
        Assert.Equal(0, arc.StartAngle);
        Assert.Equal(90, arc.EndAngle);

        var label = (SchLabel)Assert.Single(placed.Labels);
        // (0, -10) turns to (10, 0) and mirrors to (-10, 0).
        Assert.Equal(Mils(990, 1000), label.Location);
        Assert.Equal(90, label.Rotation);
        Assert.True(label.IsMirrored);
    }

    [Theory]
    [InlineData(0, PinOrientation.Left)]
    [InlineData(1, PinOrientation.Down)]
    [InlineData(2, PinOrientation.Right)]
    [InlineData(3, PinOrientation.Up)]
    public void Each_quarter_turn_turns_pins_counter_clockwise(int orientation, PinOrientation expected)
    {
        var placed = new SchDocument().PlaceComponent(Symbol(), Mils(0, 0), new SchPlacementOptions { Orientation = orientation });
        Assert.Equal(expected, ((SchPin)placed.Pins[0]).Orientation);
    }

    [Fact]
    public void A_symbols_fonts_join_the_sheets_font_table()
    {
        var document = new SchDocument();
        var first = document.PlaceComponent(Symbol(), Mils(0, 0));
        var second = document.PlaceComponent(Symbol(), Mils(500, 0));

        var arial = Assert.Single(document.Fonts, f => f.Name == "Arial");
        Assert.Equal(12, arial.Size);
        Assert.True(arial.Bold);
        Assert.Equal(arial.FontId, ((SchLabel)Assert.Single(first.Labels)).FontId);
        Assert.Equal(arial.FontId, ((SchLabel)Assert.Single(second.Labels)).FontId);
        Assert.Single(document.Fonts, f => f.Name == "Times New Roman" && f.Size == 10);

        var back = RoundTrip(document);
        Assert.Contains(back.Fonts, f => f.Name == "Arial" && f.Size == 12 && f.Bold && f.FontId == arial.FontId);
    }

    [Fact]
    public void Visible_parameters_are_placed_beside_the_body_as_Altium_places_them()
    {
        var placed = new SchDocument().PlaceComponent(Symbol(), Mils(1000, 1000), new SchPlacementOptions { Designator = "R1" });

        // Pins point left and right: the designator goes at the body's top left, raised clear of the pins, and the
        // comment one text line below the body's bottom.
        Assert.Equal(Mils(980, 1030), placed.FindParameter("Designator")!.Location);
        Assert.Equal(Mils(980, 1000 - 30 - 100), placed.FindParameter("Comment")!.Location);
    }

    [Fact]
    public void Visible_parameters_stay_upright_when_the_part_is_turned()
    {
        var placed = new SchDocument().PlaceComponent(Symbol(), Mils(0, 0), new SchPlacementOptions { Orientation = 1 });
        Assert.Equal(0, placed.FindParameter("Designator")!.Orientation);
    }

    [Fact]
    public void A_placed_part_round_trips_with_a_PinUniqueId_for_each_pin()
    {
        var document = new SchDocument();
        var placed = document.PlaceComponent(Symbol(), Mils(1000, 1000), new SchPlacementOptions { Designator = "R1", Orientation = 2 });

        var component = (SchComponent)Assert.Single(RoundTrip(document).Components);

        Assert.Equal("R1", component.Designator);
        Assert.Equal(2, component.Orientation);
        Assert.Equal(placed.Pins.Select(p => p.Location), component.Pins.Select(p => p.Location));
        foreach (SchPin pin in component.Pins)
        {
            Assert.False(string.IsNullOrEmpty(pin.UniqueId));
            var id = Assert.Single(pin.OwnedParameters, p => p.Name == "PinUniqueId");
            Assert.Equal(pin.UniqueId, id.Value);
        }
    }

    [Fact]
    public void Placing_rejects_an_orientation_or_part_the_symbol_does_not_have()
    {
        var document = new SchDocument();
        Assert.Throws<ArgumentOutOfRangeException>(() => document.PlaceComponent(Symbol(), Mils(0, 0), new SchPlacementOptions { Orientation = 4 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.PlaceComponent(Symbol(), Mils(0, 0), new SchPlacementOptions { PartId = 2 }));
    }

    internal const string DbLibText = """
        [OutputDatabaseLinkFile]
        Version=1.1

        [DatabaseLinks]
        ConnectionString=Provider=MSOLEDBSQL19;Data Source=example;Initial Catalog=Parts
        AddMode=3
        RemoveMode=1
        UpdateMode=2
        ViewMode=0
        LeftQuote=[
        RightQuote=]
        QuoteTableNames=1
        UseTableSchemaName=0
        LibrarySearchPath=
        SearchSubDirectories=0

        [Table1]
        SchemaName=dbo
        TableName=Resistors
        Enabled=True
        UserWhere=0
        UserWhereText=

        [Table2]
        TableName=Old Parts
        Enabled=False

        [FieldMap1]
        Options=FieldName=Resistors.Part Number|TableNameOnly=Resistors|FieldNameOnly=Part Number|FieldType=0|ParameterName=Part Number|VisibleOnAdd=False|AddMode=0|RemoveMode=0|UpdateMode=0
        [FieldMap2]
        Options=FieldName=Resistors.Library Ref|TableNameOnly=Resistors|FieldNameOnly=Library Ref|FieldType=1|ParameterName=[Library Ref]|VisibleOnAdd=False|AddMode=0|RemoveMode=0|UpdateMode=0
        [FieldMap3]
        Options=FieldName=Resistors.Library Path|TableNameOnly=Resistors|FieldNameOnly=Library Path|FieldType=1|ParameterName=[Library Path]|VisibleOnAdd=False|AddMode=0|RemoveMode=0|UpdateMode=0
        [FieldMap4]
        Options=FieldName=Resistors.Footprint Ref|TableNameOnly=Resistors|FieldNameOnly=Footprint Ref|FieldType=1|ParameterName=[Footprint Ref]|VisibleOnAdd=False|AddMode=0|RemoveMode=0|UpdateMode=0
        [FieldMap5]
        Options=FieldName=Resistors.Footprint Ref 2|TableNameOnly=Resistors|FieldNameOnly=Footprint Ref 2|FieldType=1|ParameterName=[Footprint Ref 2]|VisibleOnAdd=False|AddMode=0|RemoveMode=0|UpdateMode=0
        [FieldMap6]
        Options=FieldName=Resistors.Description|TableNameOnly=Resistors|FieldNameOnly=Description|FieldType=1|ParameterName=[Description]|VisibleOnAdd=False|AddMode=0|RemoveMode=0|UpdateMode=0
        [FieldMap7]
        Options=FieldName=Resistors.Value|TableNameOnly=Resistors|FieldNameOnly=Value|FieldType=1|ParameterName=Value|VisibleOnAdd=True|AddMode=0|RemoveMode=0|UpdateMode=0
        """;

    [Fact]
    public void A_DbLib_reads_its_links_tables_and_field_maps()
    {
        var library = DbLibFile.Parse(DbLibText, "/libraries/Parts.DbLib");

        Assert.Equal("Parts.DbLib", library.FileName);
        Assert.StartsWith("Provider=MSOLEDBSQL19;", library.ConnectionString);
        Assert.Equal(3, library.AddMode);
        Assert.Equal(1, library.RemoveMode);
        Assert.Equal(2, library.UpdateMode);
        Assert.Null(library.LibrarySearchPath);

        Assert.Equal(2, library.Tables.Count);
        Assert.Equal(new DbLibTable("Resistors", "dbo", true, false, null), library.Tables[0]);
        Assert.False(library.FindTable("old parts")!.Enabled);
        Assert.Equal("[Resistors]", library.QuotedTableName(library.Tables[0]));

        Assert.Equal(7, library.FieldMaps.Count);
        Assert.Equal("Part Number", library.KeyField("Resistors"));
        var value = library.FieldMapsFor("Resistors").Single(m => m.FieldName == "Value");
        Assert.True(value.VisibleOnAdd);
        Assert.Null(value.PropertyName);
        Assert.Equal("Footprint Ref 2", library.FieldMapsFor("Resistors").Single(m => m.FieldName == "Footprint Ref 2").PropertyName);
        Assert.Empty(library.FieldMapsFor("Old Parts"));
    }

    [Fact]
    public void A_DbLib_finds_libraries_beside_it_and_on_its_search_path()
    {
        var root = Directory.CreateTempSubdirectory("dblib");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "Symbols", "Passives"));
            Directory.CreateDirectory(Path.Combine(root.FullName, "Libraries", "Deep"));
            File.WriteAllText(Path.Combine(root.FullName, "Symbols", "Passives", "Resistors.SchLib"), "");
            File.WriteAllText(Path.Combine(root.FullName, "Libraries", "Deep", "Footprints.PcbLib"), "");
            var text = DbLibText.Replace("LibrarySearchPath=", "LibrarySearchPath=Libraries").Replace("SearchSubDirectories=0", "SearchSubDirectories=1");
            var library = DbLibFile.Parse(text, Path.Combine(root.FullName, "Parts.DbLib"));

            Assert.Equal(Path.Combine(root.FullName, "Symbols", "Passives", "Resistors.SchLib"), library.ResolveLibraryPath(@"Symbols\Passives\Resistors.SchLib"));
            Assert.Equal(Path.Combine(root.FullName, "Libraries", "Deep", "Footprints.PcbLib"), library.ResolveLibraryPath("Footprints.PcbLib"));
            Assert.Null(library.ResolveLibraryPath("Missing.SchLib"));
            Assert.Null(library.ResolveLibraryPath(""));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static List<KeyValuePair<string, object?>> Row() =>
    [
        new("Part Number", "RC0402FR-0710KL"),
        new("Description", "RES 10K OHM 1% 1/16W 0402"),
        new("Footprint Ref", "RESC1005X40N"),
        new("Footprint Ref 2", "RESC1005X35N"),
        new("Library Path", @"Symbols\Resistors.SchLib"),
        new("Library Ref", "RESISTOR"),
        new("Manufacturer", "YAGEO"),
        new("Minimum Order", 10),
        new("Notes", null),
        new("Tolerance", "  "),
        new("Value", "10k"),
    ];

    [Fact]
    public void A_database_row_maps_onto_a_part()
    {
        var part = DbLibComponent.FromRow(DbLibFile.Parse(DbLibText, "/libraries/Parts.DbLib"), "Resistors", Row());

        Assert.Equal("RC0402FR-0710KL", part.Key);
        Assert.Equal("RESISTOR", part.LibraryRef);
        Assert.Equal(@"Symbols\Resistors.SchLib", part.LibraryPath);
        Assert.Equal("RES 10K OHM 1% 1/16W 0402", part.Description);
        Assert.Equal([new DbLibFootprint("RESC1005X40N", null), new DbLibFootprint("RESC1005X35N", null)], part.Footprints);

        // Mapped columns in the library's order, then the table's other columns; blank values are left out.
        Assert.Equal(["Part Number", "Value", "Manufacturer", "Minimum Order"], part.Parameters.Select(p => p.Name));
        Assert.True(part.Parameters.Single(p => p.Name == "Value").Visible);
        Assert.False(part.Parameters.Single(p => p.Name == "Manufacturer").Visible);
        Assert.Equal("10", part.Parameters.Single(p => p.Name == "Minimum Order").Value);
    }

    [Fact]
    public void A_database_part_makes_a_variants_alternate_part()
    {
        var part = DbLibComponent.FromRow(DbLibFile.Parse(DbLibText, "/libraries/Parts.DbLib"), "Resistors", Row());
        var alternate = Models.Project.ProjectAlternatePart.FromDatabase(part);

        Assert.Equal("/libraries/Parts.DbLib/Resistors", alternate.LibraryIdentifier);
        Assert.Equal(("Parts.DbLib", "Resistors", "RC0402FR-0710KL"), (alternate.SourceLibraryName, alternate.DatabaseTableName, alternate.DesignItemId));
        Assert.Equal(("RESC1005X40N", "=Value"), (alternate.Footprint, alternate.Comment));
        Assert.Equal(["Part Number", "Value", "Manufacturer", "Minimum Order", "Description"], alternate.Parameters.Select(p => p.Key));
    }

    [Fact]
    public void A_part_takes_its_key_from_the_first_of_several_key_columns()
    {
        // Many libraries mark parameter columns as keys too; the part is still keyed by the first one.
        var text = DbLibText
            .Replace("FieldNameOnly=Value|FieldType=1", "FieldNameOnly=Value|FieldType=0");
        var library = DbLibFile.Parse(text, "/libraries/Parts.DbLib");
        var part = DbLibComponent.FromRow(library, "Resistors", Row());

        Assert.Equal("Part Number", library.KeyField("Resistors"));
        Assert.Equal("RC0402FR-0710KL", part.Key);
        Assert.Equal("RC0402FR-0710KL", new SchDocument().PlaceComponent(part, Symbol(), Mils(0, 0)).DesignItemId);
    }

    [Fact]
    public void Database_values_are_formatted_as_Altium_shows_them()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-GB");
            Assert.Equal("16/03/2024 20:53:27", DbLibComponent.FormatValue(new DateTime(2024, 3, 16, 20, 53, 26, 600)));
            Assert.Equal("0.25", DbLibComponent.FormatValue(0.25m));
            Assert.Equal("True", DbLibComponent.FormatValue(true));
            Assert.Null(DbLibComponent.FormatValue(DBNull.Value));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_database_part_is_placed_with_its_link_parameters_and_footprints()
    {
        var library = DbLibFile.Parse(DbLibText, "/libraries/Parts.DbLib");
        var part = DbLibComponent.FromRow(library, "Resistors", Row());
        var symbol = Symbol();
        symbol.AddImplementation(SchImplementation.Footprint("OLD-FOOTPRINT"));
        var document = new SchDocument();

        var placed = document.PlaceComponent(part, symbol, Mils(1000, 1000), new SchPlacementOptions { Designator = "R3" });

        Assert.Equal("Parts.DbLib", placed.SourceLibraryName);
        Assert.Equal("Resistors", placed.DatabaseTableName);
        Assert.Equal("RC0402FR-0710KL", placed.DesignItemId);
        Assert.Equal("RESISTOR", placed.LibReference);
        Assert.Equal("RES 10K OHM 1% 1/16W 0402", placed.Description);
        Assert.Equal("R3", placed.Designator);
        Assert.Equal("10k", placed.GetParameterValue("Value"));
        Assert.True(placed.FindParameter("Value")!.IsVisible);
        Assert.False(placed.FindParameter("Manufacturer")!.IsVisible);

        var footprints = placed.Implementations.Cast<SchImplementation>().ToList();
        Assert.Equal(["RESC1005X40N", "RESC1005X35N"], footprints.Select(f => f.ModelName));
        Assert.Equal([true, false], footprints.Select(f => f.IsCurrent));
        Assert.All(footprints, f =>
        {
            Assert.Equal("PCBLIB", f.ModelType);
            Assert.True(f.UseComponentLibrary);
            Assert.True(f.DatabaseDatalinksLocked);
            Assert.Equal(f.ModelName, Assert.Single(f.DataFileEntities));
        });

        var back = (SchComponent)Assert.Single(RoundTrip(document).Components);
        Assert.Equal("Resistors", back.DatabaseTableName);
        Assert.Equal("RC0402FR-0710KL", back.DesignItemId);
        Assert.Equal("YAGEO", back.GetParameterValue("Manufacturer"));
        Assert.Equal(["RESC1005X40N", "RESC1005X35N"], back.Implementations.Cast<SchImplementation>().Select(f => f.ModelName));
    }

    // Parts Altium Designer placed, checked against the same symbols placed here: PrivateTestData/Placement holds the
    // sheets and, under Symbols, the libraries their symbols came from. A name several libraries share matches when
    // any of their symbols gives the part Altium placed.
    [SkippableFact]
    public async Task Placements_match_parts_Altium_placed()
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        var dir = Path.Combine(root, "PrivateTestData", "Placement");
        var sheets = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.SchDoc") : [];
        Skip.If(sheets.Length == 0, "Placement test data not available");

        var symbols = new Dictionary<string, List<SchComponent>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(Path.Combine(dir, "Symbols"), "*.SchLib", SearchOption.AllDirectories))
        {
            foreach (SchComponent symbol in (await new SchLibReader().ReadAsync(file)).Components)
            {
                if (!symbols.TryGetValue(symbol.Name, out var named))
                    symbols[symbol.Name] = named = [];
                named.Add(symbol);
            }
        }

        var compared = 0;
        foreach (var sheet in sheets)
        {
            var document = await new SchDocReader().ReadAsync(sheet);
            foreach (var altium in document.Components.Cast<SchComponent>())
            {
                if (altium.LibReference is not { } name || !symbols.TryGetValue(name, out var candidates))
                    continue;
                var options = new SchPlacementOptions
                {
                    Orientation = altium.Orientation,
                    IsMirrored = altium.IsMirrored,
                    PartId = altium.CurrentPartId,
                };
                var expected = Geometry(altium);
                Assert.True(candidates.Exists(symbol => Geometry(new SchDocument().PlaceComponent(symbol, altium.Location, options)).SequenceEqual(expected)),
                    $"{Path.GetFileName(sheet)} {altium.Designator} ({name}, orientation {altium.Orientation}, mirrored {altium.IsMirrored})");
                compared++;
            }
        }
        Assert.True(compared > 0, "No placed part's symbol was found");
    }

    // Everything drawn, in a stable order: points in raw units, angles to a hundredth of a degree.
    private static List<string> Geometry(SchComponent c)
    {
        static string P(CoordPoint p) => $"({p.X.ToRaw()},{p.Y.ToRaw()})";
        static string A(double a) => Math.Round(a, 2).ToString("0.##", CultureInfo.InvariantCulture);
        var g = new List<string>();
        foreach (SchPin p in c.Pins) g.Add($"pin {p.OwnerPartId} {p.Designator} {p.Name} {P(p.Location)} {p.Orientation} {p.Length.ToRaw()}");
        foreach (SchLine l in c.Lines)
        {
            var (a, b) = (P(l.Start), P(l.End));
            g.Add($"line {l.OwnerPartId} {(string.CompareOrdinal(a, b) < 0 ? a + b : b + a)}");
        }
        foreach (SchRectangle r in c.Rectangles) g.Add($"rect {r.OwnerPartId} {P(r.Corner1)}{P(r.Corner2)}");
        foreach (SchArc a in c.Arcs) g.Add($"arc {a.OwnerPartId} {P(a.Center)} {a.Radius.ToRaw()} {A(a.StartAngle)} {A(a.EndAngle)}");
        foreach (SchEllipticalArc a in c.EllipticalArcs) g.Add($"earc {a.OwnerPartId} {P(a.Center)} {a.PrimaryRadius.ToRaw()} {a.SecondaryRadius.ToRaw()} {A(a.StartAngle)} {A(a.EndAngle)}");
        foreach (SchEllipse e in c.Ellipses) g.Add($"ellipse {e.OwnerPartId} {P(e.Center)} {e.RadiusX.ToRaw()} {e.RadiusY.ToRaw()}");
        foreach (SchPolyline l in c.Polylines) g.Add($"polyline {l.OwnerPartId} {string.Concat(l.Vertices.Select(P))}");
        foreach (SchPolygon l in c.Polygons) g.Add($"polygon {l.OwnerPartId} {string.Concat(l.Vertices.Select(P))}");
        foreach (SchBezier l in c.Beziers) g.Add($"bezier {l.OwnerPartId} {string.Concat(l.ControlPoints.Select(P))}");
        foreach (SchLabel l in c.Labels) g.Add($"label {l.OwnerPartId} {P(l.Location)} {l.Text} {A(l.Rotation)} {l.IsMirrored}");
        g.Sort(StringComparer.Ordinal);
        return g;
    }
}
