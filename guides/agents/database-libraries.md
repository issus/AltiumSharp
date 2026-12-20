# Database libraries (DbLib)

A `.DbLib` links Altium Designer to a database of parts. Each row of a table is one part: its
key, its symbol (`Library Ref` in `Library Path`), its footprints and its parameters. This guide
reads a DbLib, looks parts up in its database and places them on a sheet as Altium does.

Packages: the core `OriginalCircuit.Altium` reads the `.DbLib` file and maps a row onto a part.
`OriginalCircuit.Altium.Database` (namespace `OriginalCircuit.Altium.Database`) queries the
database.

## Read the DbLib file

```csharp
var library = DbLibFile.Read("Parts.DbLib");
foreach (var table in library.Tables.Where(t => t.Enabled))
    Console.WriteLine($"{table.TableName}: key column {library.KeyField(table.TableName)}");
```

- **Connection string.** `library.ConnectionString` is the OLE DB connection string as stored.
  It often holds a user name and password: don't print it, log it or copy it into output.
- **Field maps.** `library.FieldMapsFor(table)` gives each column's target. A bracketed
  `ParameterName` such as `[Footprint Ref]` is a part property; anything else is a parameter,
  shown on placement when `VisibleOnAdd` is set.

## Open the database

For a DbLib on SQL Server, `OpenSqlServer` turns the DbLib's own OLE DB connection string
(`SQLOLEDB`, `SQLNCLI*`, `MSOLEDBSQL*` providers) into a SqlClient one. It keeps the provider's
encryption default, as Altium connects.

```csharp
await using var database = DbLibDatabase.OpenSqlServer(library);
```

For any other database (Access, SQLite, ODBC), open an ADO.NET `DbConnection` yourself and pass
it in:

```csharp
var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = "parts.db", Pooling = false }.ToString());
await using var database = new DbLibDatabase(library, connection, ownsConnection: true);
```

- **Lazy connection.** The connection opens on the first query.
- **Access on Windows.** Use `System.Data.OleDb.OleDbConnection` with the DbLib's own string.
- **Other connection strings.** `OpenSqlServer(library, connectionString)` takes a SqlClient
  connection string of your own, for example to use different credentials.

## Look a part up by its key

`FindAsync(key)` searches the enabled tables in order. `FindAsync(table, key)` searches one
table. Both return null when no row has the key.

```csharp
var part = await database.FindAsync("RC0402FR-0710KL");
if (part is null)
    throw new KeyNotFoundException("RC0402FR-0710KL is in none of the DbLib's tables");
Console.WriteLine($"{part.Key} ({part.TableName}): {part.Description}");
Console.WriteLine($"  symbol {part.LibraryRef} in {part.LibraryPath}");
foreach (var footprint in part.Footprints)
    Console.WriteLine($"  footprint {footprint.Name}");
foreach (var parameter in part.Parameters)
    Console.WriteLine($"  {parameter.Name} = {parameter.Value}{(parameter.Visible ? " (visible)" : "")}");
```

Values are formatted as Altium shows them: numbers and dates in the current culture's format,
times to the nearest second. Empty and null columns give no parameter.

## List and search a table

```csharp
var keys = await database.GetKeysAsync("Resistors");
await foreach (var row in database.ReadTableAsync("Resistors"))
    if (row.Parameters.Any(p => p.Name == "Value" && p.Value == "1k"))
        Console.WriteLine($"1k: {row.Key}");
```

`ReadTableAsync` streams every row of a table as a part, which suits a parametric search
("every 0402 resistor of 1k") or a library audit (parts with no footprint, missing symbols).
Use `part.ResolveSymbolLibrary()` to find the `.SchLib` a part names; it returns null when the
file is not found.

## Place parts on a sheet

`PlaceAsync` reads the part's symbol (each library once) and places it as Altium does. The
placed component records:

- **Database link.** The table as `DatabaseTableName` and the key as `DesignItemId`.
- **Source library.** The DbLib file name as `SourceLibraryName`.
- **Properties and parameters.** The description and the parameters, hidden unless the field
  map shows them.
- **Footprints.** The footprint links, the first one current.

```csharp
var sheet = new SchDocument();
var r1 = await database.PlaceAsync(sheet, part, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
    new SchPlacementOptions { Designator = "R1" });
var r2 = await database.PlaceAsync(sheet, "RC0402FR-071KL", new CoordPoint(Coord.FromMils(2000), Coord.FromMils(1000)),
    new SchPlacementOptions { Designator = "R2" });
await sheet.SaveAsync("Sheet1.SchDoc");
```

`PlaceAsync` with a key throws `KeyNotFoundException` when no table has it. The placement
options are those of [schematics](schematics.md#place-symbols-from-a-library): designator,
orientation, mirroring and part.

## Place a row you already have

Without the database package, or with rows from another source (a CSV export, an API), map the
row yourself and place it with the core package:

```csharp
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
```

The row's keys are the database's column names, as the DbLib's field maps name them.

## Limits

- **Read-only database.** Nothing writes to the database, and there is no `.SchDbLib`/`.SvnDbLib`
  or `.IntLib` support.
- **Lookups by key.** Parts are found by key only. A table's `UserWhere` condition is not
  applied, and there is no query builder; for other searches, stream the table.
- **SQL Server only.** `OpenSqlServer` translates SQL Server OLE DB strings only. Other
  providers need a `DbConnection` of your own. A DbLib that hasn't been set up, holding other
  text where its connection string goes, throws a `FormatException`.
- **Symbols only.** Placement puts the symbol on the sheet and links its footprints. Putting the
  footprint on a board is a separate step (see [boards](pcb-documents.md)).

[Back to the index](README.md)
