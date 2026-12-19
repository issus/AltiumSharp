# OriginalCircuit.Altium.Database

Reads parts from the database behind an Altium Designer database library (`.DbLib`) and
places them on schematic sheets, as Altium Designer places a part from a DbLib: the symbol
from its schematic library, the DbLib as its source library, the table and key as its
database link, the database's columns as parameters (shown or hidden as the DbLib's field
maps say), and its footprints.

```csharp
using OriginalCircuit.Altium.Database;
using OriginalCircuit.Altium.Models.Database;
using OriginalCircuit.Altium.Models.Sch;

var library = DbLibFile.Read(@"C:\Libraries\Parts.DbLib");
await using var database = DbLibDatabase.OpenSqlServer(library);   // from the DbLib's own connection string

var sheet = new SchDocument();
await database.PlaceAsync(sheet, "RC0402FR-0710KL", new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
    new SchPlacementOptions { Designator = "R1" });
await sheet.SaveAsync("Sheet1.SchDoc");
```

- `DbLibDatabase.OpenSqlServer` translates the DbLib's OLE DB connection string
  (`SQLOLEDB`, `SQLNCLI*`, `MSOLEDBSQL*`) to Microsoft.Data.SqlClient, so it runs on any
  platform. For any other database, pass your own `DbConnection` to the constructor.
- `FindAsync(key)` / `FindAsync(table, key)` look a part up by its table's key column;
  `GetKeysAsync` and `ReadTableAsync` list a table.
- `PlaceAsync` reads the part's symbol (each schematic library once) and places it with
  `SchDocument.PlaceComponent`.

The DbLib parsing and placement themselves are in the core `OriginalCircuit.Altium`
package (`DbLibFile`, `DbLibComponent`, `SchDocument.PlaceComponent`), with no database
dependency.
