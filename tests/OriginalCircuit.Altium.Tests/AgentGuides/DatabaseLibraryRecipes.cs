using Microsoft.Data.Sqlite;
using OriginalCircuit.Altium.Database;
using OriginalCircuit.Altium.Models.Database;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>
/// Recipes of guides/agents/database-libraries.md, run against a DbLib whose database is a SQLite file standing in
/// for SQL Server (which the SQL Server recipe only opens, as the connection opens on first use).
/// </summary>
public sealed class DatabaseLibraryRecipes : AgentGuideTest
{
    // Parts.DbLib, its Symbols\Resistors.SchLib and parts.db, in the test's folder.
    private async Task WriteLibrary()
    {
        var symbols = new SchLibrary();
        symbols.Add(ComponentPlacementTests.Symbol());
        Directory.CreateDirectory(Output("Symbols"));
        await symbols.SaveAsync(Path.Combine(Output("Symbols"), "Resistors.SchLib"));
        await File.WriteAllTextAsync(Output("Parts.DbLib"), ComponentPlacementTests.DbLibText);

        using var connection = new SqliteConnection($"Data Source={Output("parts.db")};Pooling=False");
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE [Resistors] ([Part Number] TEXT, [Description] TEXT, [Footprint Ref] TEXT, [Footprint Ref 2] TEXT,
                [Library Path] TEXT, [Library Ref] TEXT, [Manufacturer] TEXT, [Minimum Order] INTEGER, [Value] TEXT);
            INSERT INTO [Resistors] VALUES
                ('RC0402FR-0710KL', 'RES 10K OHM 1% 1/16W 0402', 'RESC1005X40N', NULL, 'Symbols\Resistors.SchLib', 'RESISTOR', 'YAGEO', 10, '10k'),
                ('RC0402FR-071KL', 'RES 1K OHM 1% 1/16W 0402', 'RESC1005X40N', 'RESC1005X35N', 'Symbols\Resistors.SchLib', 'RESISTOR', 'YAGEO', 10, '1k');
            """;
        create.ExecuteNonQuery();
    }

    [Fact]
    public async Task Read_the_DbLib_and_open_its_SQL_Server_database()
    {
        await WriteLibrary();

        var library = DbLibFile.Read(Output("Parts.DbLib"));
        foreach (var table in library.Tables.Where(t => t.Enabled))
            Console.WriteLine($"{table.TableName}: key column {library.KeyField(table.TableName)}");

        Assert.Equal(["Resistors"], library.Tables.Where(t => t.Enabled).Select(t => t.TableName));
        Assert.Equal("Part Number", library.KeyField("Resistors"));

        await using var database = DbLibDatabase.OpenSqlServer(library);

        Assert.IsType<Microsoft.Data.SqlClient.SqlConnection>(database.Connection);
        Assert.Equal(System.Data.ConnectionState.Closed, database.Connection.State);
    }

    [Fact]
    public async Task Look_up_list_and_place_parts()
    {
        await WriteLibrary();
        var library = DbLibFile.Read(Output("Parts.DbLib"));

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Output("parts.db"), Pooling = false }.ToString());
        await using var database = new DbLibDatabase(library, connection, ownsConnection: true);

        var part = await database.FindAsync("RC0402FR-0710KL");
        if (part is null)
            throw new KeyNotFoundException("RC0402FR-0710KL is in none of the DbLib's tables");
        Console.WriteLine($"{part.Key} ({part.TableName}): {part.Description}");
        Console.WriteLine($"  symbol {part.LibraryRef} in {part.LibraryPath}");
        foreach (var footprint in part.Footprints)
            Console.WriteLine($"  footprint {footprint.Name}");
        foreach (var parameter in part.Parameters)
            Console.WriteLine($"  {parameter.Name} = {parameter.Value}{(parameter.Visible ? " (visible)" : "")}");

        Assert.Equal("RES 10K OHM 1% 1/16W 0402", part.Description);
        Assert.Equal("RESISTOR", part.LibraryRef);
        Assert.Equal(["RESC1005X40N"], part.Footprints.Select(f => f.Name));
        Assert.Contains(part.Parameters, p => p.Name == "Value" && p.Value == "10k");

        var keys = await database.GetKeysAsync("Resistors");
        await foreach (var row in database.ReadTableAsync("Resistors"))
            if (row.Parameters.Any(p => p.Name == "Value" && p.Value == "1k"))
                Console.WriteLine($"1k: {row.Key}");

        Assert.Equal(["RC0402FR-0710KL", "RC0402FR-071KL"], keys);

        var sheet = new SchDocument();
        var r1 = await database.PlaceAsync(sheet, part, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
            new SchPlacementOptions { Designator = "R1" });
        var r2 = await database.PlaceAsync(sheet, "RC0402FR-071KL", new CoordPoint(Coord.FromMils(2000), Coord.FromMils(1000)),
            new SchPlacementOptions { Designator = "R2" });
        await sheet.SaveAsync(Output("Sheet1.SchDoc"));

        Assert.Equal("RC0402FR-0710KL", r1.DesignItemId);
        Assert.Equal("Resistors", r2.DatabaseTableName);
        Assert.Equal("1k", r2.GetParameterValue("Value"));
        Assert.Equal("Parts.DbLib", r2.SourceLibraryName);
        var saved = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Sheet1.SchDoc"));
        Assert.Equal(["R1", "R2"], saved.Components.Cast<SchComponent>().Select(c => c.Designator));
    }

    [Fact]
    public async Task Place_a_row_without_the_database_package()
    {
        await WriteLibrary();
        var library = DbLibFile.Read(Output("Parts.DbLib"));
        var sheet = new SchDocument();

        var row = new Dictionary<string, object?>
        {
            ["Part Number"] = "RC0402FR-0710KL",
            ["Library Ref"] = "RESISTOR",
            ["Library Path"] = @"Symbols\Resistors.SchLib",
            ["Footprint Ref"] = "RESC1005X40N",
            ["Description"] = "RES 10K OHM 1% 1/16W 0402",
            ["Value"] = "10k",
        };
        var part = DbLibComponent.FromRow(library, "Resistors", row);
        var symbol = await part.ReadSymbolAsync();
        var r1 = sheet.PlaceComponent(part, symbol, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
            new SchPlacementOptions { Designator = "R1" });

        Assert.Equal("RC0402FR-0710KL", r1.DesignItemId);
        Assert.Equal("10k", r1.GetParameterValue("Value"));
        Assert.Equal("RESC1005X40N", r1.Implementations.Cast<SchImplementation>().Single().ModelName);
    }
}
