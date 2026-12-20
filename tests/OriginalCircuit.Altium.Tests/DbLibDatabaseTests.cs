using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using OriginalCircuit.Altium.Database;
using OriginalCircuit.Altium.Models.Database;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Reading parts from a database library's database and placing them: the DbLib's OLE DB connection string turned
/// into a SqlClient one, and lookups and placement against an in-memory SQLite database standing in for the server.
/// </summary>
public sealed class DbLibDatabaseTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dblibdb");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void A_SQL_Native_Client_connection_string_becomes_a_SqlClient_one()
    {
        var sql = new SqlConnectionStringBuilder(DbLibConnectionString.ToSqlClient(
            "Provider=SQLNCLI11.1;Password=secret;User ID=reader;Initial Catalog=Parts;Data Source=db.example.com,1433;Initial File Name=;Server SPN="));

        Assert.Equal("db.example.com,1433", sql.DataSource);
        Assert.Equal("Parts", sql.InitialCatalog);
        Assert.Equal("reader", sql.UserID);
        Assert.Equal("secret", sql.Password);
        Assert.False(sql.IntegratedSecurity);
        Assert.Equal("", sql.AttachDBFilename);
    }

    [Fact]
    public void An_MSOLEDBSQL_connection_string_keeps_its_certificate_trust_and_encryption()
    {
        var sql = new SqlConnectionStringBuilder(DbLibConnectionString.ToSqlClient(
            "Provider=MSOLEDBSQL19;Integrated Security=SSPI;Persist Security Info=True;Initial Catalog=Parts;Data Source=SERVER\\SQL;Trust Server Certificate=True;Use Encryption for Data=Optional"));

        Assert.True(sql.IntegratedSecurity);
        Assert.True(sql.TrustServerCertificate);
        Assert.Equal(SqlConnectionEncryptOption.Optional, sql.Encrypt);
        Assert.Equal(@"SERVER\SQL", sql.DataSource);
    }

    [Theory]
    [InlineData("SQLOLEDB.1", "Optional")]
    [InlineData("SQLNCLI11.1", "Optional")]
    [InlineData("MSOLEDBSQL", "Optional")]
    [InlineData("MSOLEDBSQL19", "Mandatory")]
    [InlineData("MSOLEDBSQL20.1", "Mandatory")]
    public void Encryption_follows_the_providers_default_as_Altium_connects(string provider, string encrypt)
    {
        var sql = new SqlConnectionStringBuilder(DbLibConnectionString.ToSqlClient($"Provider={provider};Data Source=db;Initial Catalog=Parts"));
        Assert.Equal(encrypt == "Mandatory" ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional, sql.Encrypt);
    }

    [Fact]
    public void A_database_that_is_not_SQL_Server_needs_a_connection_of_your_own()
    {
        const string access = @"Provider=Microsoft.ACE.OLEDB.12.0;Data Source=C:\Libraries\Parts.accdb";
        Assert.False(DbLibConnectionString.IsSqlServer(access));
        Assert.Equal("Microsoft.ACE.OLEDB.12.0", DbLibConnectionString.Provider(access));
        Assert.Throws<NotSupportedException>(() => DbLibConnectionString.ToSqlClient(access));
    }

    [Fact]
    public void A_library_not_yet_set_up_says_its_connection_string_is_not_one()
    {
        // As a downloadable library ships: a note where the connection string goes.
        const string placeholder = "Download from https://example.com/";

        var ex = Assert.Throws<FormatException>(() => DbLibConnectionString.ToSqlClient(placeholder));
        Assert.Contains("not a list of Key=Value settings", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(placeholder, ex.Message, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => DbLibConnectionString.Provider(placeholder));
    }

    // The test DbLib's Resistors table in SQLite, with its symbol library beside the DbLib.
    private async Task<DbLibDatabase> OpenAsync()
    {
        var symbols = new SchLibrary();
        symbols.Add(ComponentPlacementTests.Symbol());
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "Symbols"));
        await symbols.SaveAsync(Path.Combine(_folder.FullName, "Symbols", "Resistors.SchLib"));
        var library = DbLibFile.Parse(ComponentPlacementTests.DbLibText, Path.Combine(_folder.FullName, "Parts.DbLib"));

        var connection = new SqliteConnection("Data Source=:memory:");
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
        return new DbLibDatabase(library, connection, ownsConnection: true);
    }

    [Fact]
    public async Task A_part_is_found_by_its_key()
    {
        await using var database = await OpenAsync();

        var part = await database.FindAsync("Resistors", "RC0402FR-071KL");

        Assert.NotNull(part);
        Assert.Equal("RES 1K OHM 1% 1/16W 0402", part.Description);
        Assert.Equal(["RESC1005X40N", "RESC1005X35N"], part.Footprints.Select(f => f.Name));
        Assert.Equal("1k", part.Parameters.Single(p => p.Name == "Value").Value);
        Assert.Equal("10", part.Parameters.Single(p => p.Name == "Minimum Order").Value);
        Assert.Null(await database.FindAsync("Resistors", "NO-SUCH-PART"));
        Assert.Equal("RC0402FR-0710KL", (await database.FindAsync("RC0402FR-0710KL"))?.Key);
    }

    [Fact]
    public async Task A_table_lists_its_keys_and_parts()
    {
        await using var database = await OpenAsync();

        Assert.Equal(["RC0402FR-0710KL", "RC0402FR-071KL"], await database.GetKeysAsync("Resistors"));
        var parts = new List<DbLibComponent>();
        await foreach (var part in database.ReadTableAsync("Resistors"))
            parts.Add(part);
        Assert.Equal(["10k", "1k"], parts.Select(p => p.Parameters.Single(q => q.Name == "Value").Value));
        await Assert.ThrowsAsync<ArgumentException>(() => database.GetKeysAsync("No Such Table"));
    }

    [Fact]
    public async Task A_part_is_placed_from_its_key_with_its_symbol_parameters_and_footprints()
    {
        await using var database = await OpenAsync();
        var sheet = new SchDocument();
        var at = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000));

        var placed = await database.PlaceAsync(sheet, "RC0402FR-071KL", at, new SchPlacementOptions { Designator = "R2" });

        Assert.Same(placed, Assert.Single(sheet.Components));
        Assert.Equal("Parts.DbLib", placed.SourceLibraryName);
        Assert.Equal("Resistors", placed.DatabaseTableName);
        Assert.Equal("RC0402FR-071KL", placed.DesignItemId);
        Assert.Equal("R2", placed.Designator);
        Assert.Equal("1k", placed.GetParameterValue("Value"));
        Assert.Equal(2, placed.Pins.Count);
        Assert.Equal(["RESC1005X40N", "RESC1005X35N"], placed.Implementations.Cast<SchImplementation>().Select(i => i.ModelName));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => database.PlaceAsync(sheet, "NO-SUCH-PART", at));
    }

    // Against a real DbLib and its SQL Server database, when ALTIUMSHARP_LIVE_DBLIB names one: each enabled table's
    // first part is looked up and placed.
    [SkippableFact]
    public async Task A_live_SQL_Server_DbLib_finds_and_places_parts()
    {
        var path = Environment.GetEnvironmentVariable("ALTIUMSHARP_LIVE_DBLIB");
        Skip.If(string.IsNullOrEmpty(path) || !File.Exists(path), "Set ALTIUMSHARP_LIVE_DBLIB to a SQL Server DbLib to run");

        await using var database = DbLibDatabase.OpenSqlServer(DbLibFile.Read(path));
        var sheet = new SchDocument();
        var placed = 0;
        foreach (var table in database.Library.Tables.Where(t => t.Enabled).Take(5))
        {
            var key = (await database.GetKeysAsync(table.TableName)).FirstOrDefault();
            if (key is null)
                continue;
            var part = await database.FindAsync(table.TableName, key);
            Assert.NotNull(part);
            if (part.ResolveSymbolLibrary() is null)
                continue;
            var component = await database.PlaceAsync(sheet, part, new CoordPoint(Coord.FromMils(1000 * ++placed), Coord.FromMils(1000)));
            Assert.Equal(table.TableName, component.DatabaseTableName);
            Assert.Equal(key, component.DesignItemId);
        }
        Assert.True(placed > 0, "No part's symbol library was found");
    }
}
