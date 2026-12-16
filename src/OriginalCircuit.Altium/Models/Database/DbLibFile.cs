using System.Globalization;

namespace OriginalCircuit.Altium.Models.Database;

/// <summary>
/// An Altium database library (<c>.DbLib</c>): the link from Altium Designer to a database of components. It holds
/// the database's connection string, the tables Altium lists, and how each table's columns map onto a placed
/// component (<see cref="FieldMaps"/>): which column is the key, which give the symbol and footprints, and which
/// become parameters. The database itself is not read here; a row read from it is turned into a placed component by
/// <see cref="DbLibComponent"/>.
/// </summary>
public sealed class DbLibFile
{
    private readonly List<DbLibTable> _tables = new();
    private readonly List<DbLibFieldMap> _fieldMaps = new();

    /// <summary>The file the library was read from; null for one parsed from text.</summary>
    public string? FilePath { get; private init; }

    /// <summary>The library's file name (<c>Parts.DbLib</c>), recorded as the source library of each part placed from it.</summary>
    public string? FileName => FilePath is null ? null : Path.GetFileName(FilePath);

    /// <summary>
    /// The OLE DB connection string Altium opens the database with, as stored (it may hold a user name and password).
    /// </summary>
    public string? ConnectionString { get; private init; }

    /// <summary>
    /// The default for adding a column's value to a placed part as a parameter (<c>AddMode</c>), used by a field map
    /// that does not set its own. Altium writes 3 for a new library, adding only values that are not blank.
    /// </summary>
    public int AddMode { get; private init; }

    /// <summary>The default for removing a parameter whose column is blank (<c>RemoveMode</c>).</summary>
    public int RemoveMode { get; private init; }

    /// <summary>The default for updating a placed part's parameters from the database (<c>UpdateMode</c>).</summary>
    public int UpdateMode { get; private init; }

    /// <summary>The character put before a table or column name in SQL (<c>[</c> for SQL Server and Access).</summary>
    public string LeftQuote { get; private init; } = "[";

    /// <summary>The character put after a table or column name in SQL (<c>]</c> for SQL Server and Access).</summary>
    public string RightQuote { get; private init; } = "]";

    /// <summary>Whether table names are quoted in SQL.</summary>
    public bool QuoteTableNames { get; private init; } = true;

    /// <summary>Whether a table is named with its schema in SQL (<c>schema.table</c>).</summary>
    public bool UseTableSchemaName { get; private init; }

    /// <summary>
    /// Where the symbol and footprint libraries named by the database are looked for when they are not found
    /// relative to the DbLib's folder; empty for none. Relative to the DbLib's folder unless rooted.
    /// </summary>
    public string? LibrarySearchPath { get; private init; }

    /// <summary>Whether <see cref="LibrarySearchPath"/> is searched with its subfolders.</summary>
    public bool SearchSubDirectories { get; private init; }

    /// <summary>
    /// The kind of a file-based database (an Access or Excel file named by <see cref="LibraryDatabasePath"/>); empty
    /// when the database is reached through <see cref="ConnectionString"/>.
    /// </summary>
    public string? LibraryDatabaseType { get; private init; }

    /// <summary>The file of a file-based database.</summary>
    public string? LibraryDatabasePath { get; private init; }

    /// <summary>Whether <see cref="LibraryDatabasePath"/> is relative to the DbLib's folder.</summary>
    public bool DatabasePathRelative { get; private init; }

    /// <summary>The tables Altium lists, in the library's order.</summary>
    public IReadOnlyList<DbLibTable> Tables => _tables;

    /// <summary>How the tables' columns map onto a placed part, in the library's order.</summary>
    public IReadOnlyList<DbLibFieldMap> FieldMaps => _fieldMaps;

    /// <summary>Reads a DbLib file.</summary>
    public static DbLibFile Read(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Parse(File.ReadAllText(path), Path.GetFullPath(path));
    }

    /// <summary>Parses the text of a DbLib file; <paramref name="filePath"/> is where it lives, for resolving library paths.</summary>
    public static DbLibFile Parse(string text, string? filePath = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sections = new List<(string Name, Dictionary<string, string> Values)>();
        Dictionary<string, string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections.Add((line[1..^1], current));
                continue;
            }
            var equals = line.IndexOf('=');
            if (current != null && equals > 0)
                current[line[..equals]] = line[(equals + 1)..];
        }

        Dictionary<string, string> links = sections.Find(s => Is(s.Name, "DatabaseLinks")).Values ?? new(StringComparer.OrdinalIgnoreCase);
        var file = new DbLibFile
        {
            FilePath = filePath,
            ConnectionString = Get(links, "ConnectionString"),
            AddMode = Int(links, "AddMode"),
            RemoveMode = Int(links, "RemoveMode"),
            UpdateMode = Int(links, "UpdateMode"),
            LeftQuote = Get(links, "LeftQuote") ?? "[",
            RightQuote = Get(links, "RightQuote") ?? "]",
            QuoteTableNames = Get(links, "QuoteTableNames") is not { } quote || quote is "1" or "True",
            UseTableSchemaName = Get(links, "UseTableSchemaName") is "1" or "True",
            LibrarySearchPath = Get(links, "LibrarySearchPath"),
            SearchSubDirectories = Get(links, "SearchSubDirectories") is "1" or "True",
            LibraryDatabaseType = Get(links, "LibraryDatabaseType"),
            LibraryDatabasePath = Get(links, "LibraryDatabasePath"),
            DatabasePathRelative = Get(links, "DatabasePathRelative") is "1" or "True",
        };

        foreach (var (name, values) in sections)
        {
            if (Numbered(name, "Table"))
            {
                file._tables.Add(new DbLibTable(
                    Get(values, "TableName") ?? string.Empty,
                    Get(values, "SchemaName"),
                    !string.Equals(Get(values, "Enabled"), "False", StringComparison.OrdinalIgnoreCase),
                    Get(values, "UserWhere") is "1" or "True",
                    Get(values, "UserWhereText")));
            }
            else if (Numbered(name, "FieldMap") && Get(values, "Options") is { } options)
            {
                file._fieldMaps.Add(DbLibFieldMap.Parse(options));
            }
        }
        return file;

        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static bool Numbered(string name, string prefix) =>
            name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _);
        static string? Get(Dictionary<string, string> values, string key) =>
            values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
        static int Int(Dictionary<string, string> values, string key) =>
            int.TryParse(Get(values, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
    }

    /// <summary>The table of that name (compared case-insensitively), or null.</summary>
    public DbLibTable? FindTable(string tableName) =>
        _tables.Find(t => string.Equals(t.TableName, tableName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The field maps of a table, in the library's order.</summary>
    public IReadOnlyList<DbLibFieldMap> FieldMapsFor(string tableName) =>
        _fieldMaps.FindAll(m => string.Equals(m.TableName, tableName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The column a table's parts are looked up by (the field map Altium marks as the key), or null when the table
    /// has none.
    /// </summary>
    public string? KeyField(string tableName) =>
        _fieldMaps.Find(m => m.IsKey && string.Equals(m.TableName, tableName, StringComparison.OrdinalIgnoreCase))?.FieldName;

    /// <summary>A table's name as written in SQL: quoted and with its schema when the library says so.</summary>
    public string QuotedTableName(DbLibTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var name = QuoteTableNames ? Quote(table.TableName) : table.TableName;
        if (UseTableSchemaName && !string.IsNullOrEmpty(table.SchemaName))
            name = (QuoteTableNames ? Quote(table.SchemaName) : table.SchemaName) + "." + name;
        return name;
    }

    /// <summary>A column or table name in the library's quotes (<c>[Part Number]</c>).</summary>
    public string Quote(string name) => LeftQuote + name + RightQuote;

    /// <summary>
    /// The full path of a symbol or footprint library a part names (its <c>Library Path</c> or <c>Footprint Path</c>):
    /// as given when rooted, else relative to the DbLib's folder, else in <see cref="LibrarySearchPath"/> (and its
    /// subfolders when <see cref="SearchSubDirectories"/>). Null when no such file exists.
    /// </summary>
    public string? ResolveLibraryPath(string? libraryPath)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
            return null;
        var path = libraryPath.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        var folder = FilePath is null ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(FilePath)!;

        if (Path.IsPathRooted(path) && File.Exists(path))
            return path;
        var beside = Path.GetFullPath(Path.Combine(folder, path));
        if (File.Exists(beside))
            return beside;

        if (string.IsNullOrWhiteSpace(LibrarySearchPath))
            return null;
        var search = LibrarySearchPath.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        search = Path.GetFullPath(Path.Combine(folder, search));
        if (!Directory.Exists(search))
            return null;
        var inSearch = Path.Combine(search, path);
        if (File.Exists(inSearch))
            return inSearch;
        var fileName = Path.GetFileName(path);
        var direct = Path.Combine(search, fileName);
        if (File.Exists(direct))
            return direct;
        if (!SearchSubDirectories)
            return null;
        return Directory.EnumerateFiles(search, fileName, new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MatchCasing = MatchCasing.CaseInsensitive,
            IgnoreInaccessible = true,
        }).FirstOrDefault();
    }
}

/// <summary>A table of a database library, as its <c>[TableN]</c> section lists it.</summary>
/// <param name="TableName">The table's name.</param>
/// <param name="SchemaName">The table's schema, when the database has them.</param>
/// <param name="Enabled">Whether Altium shows the table's parts.</param>
/// <param name="UserWhere">Whether parts are looked up with <paramref name="UserWhereText"/> rather than the key.</param>
/// <param name="UserWhereText">The SQL condition a part is looked up with when <paramref name="UserWhere"/> is set.</param>
public sealed record DbLibTable(string TableName, string? SchemaName, bool Enabled, bool UserWhere, string? UserWhereText);

/// <summary>
/// How one column of a database table maps onto a placed part (a <c>[FieldMapN]</c> section): onto a parameter named
/// <see cref="ParameterName"/>, or, when that is in brackets (<c>[Library Ref]</c>), onto a property of the part.
/// </summary>
/// <param name="TableName">The table the column belongs to.</param>
/// <param name="FieldName">The column's name.</param>
/// <param name="IsKey">Whether the column is the key parts are looked up by (Altium's <c>FieldType=0</c>).</param>
/// <param name="ParameterName">The parameter or bracketed part property the column gives its value to.</param>
/// <param name="VisibleOnAdd">Whether the parameter is shown on the sheet when the part is placed.</param>
/// <param name="AddMode">How the value is added to a placed part; 0 uses the library's <see cref="DbLibFile.AddMode"/>.</param>
/// <param name="RemoveMode">How a blank value removes the parameter; 0 uses the library's default.</param>
/// <param name="UpdateMode">How the value updates a placed part; 0 uses the library's default.</param>
public sealed record DbLibFieldMap(string TableName, string FieldName, bool IsKey, string ParameterName, bool VisibleOnAdd,
    int AddMode, int RemoveMode, int UpdateMode)
{
    /// <summary>
    /// The part property the column sets when <see cref="ParameterName"/> is in brackets (<c>Library Ref</c>,
    /// <c>Footprint Path 2</c>, <c>Description</c>...), else null.
    /// </summary>
    public string? PropertyName =>
        ParameterName.Length > 2 && ParameterName[0] == '[' && ParameterName[^1] == ']' ? ParameterName[1..^1] : null;

    /// <summary>Parses a field map's <c>Options</c> value (<c>FieldName=Table.Column|TableNameOnly=...</c>).</summary>
    public static DbLibFieldMap Parse(string options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in options.Split('|'))
        {
            var equals = pair.IndexOf('=');
            if (equals > 0)
                values[pair[..equals]] = pair[(equals + 1)..];
        }
        string Get(string key) => values.TryGetValue(key, out var v) ? v : string.Empty;
        int Int(string key) => int.TryParse(Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;

        var table = Get("TableNameOnly");
        var field = Get("FieldNameOnly");
        if (field.Length == 0 && Get("FieldName") is { Length: > 0 } qualified)
        {
            // "Table.Column" when the short forms are missing.
            field = table.Length > 0 && qualified.StartsWith(table + ".", StringComparison.OrdinalIgnoreCase)
                ? qualified[(table.Length + 1)..]
                : qualified[(qualified.LastIndexOf('.') + 1)..];
        }
        var parameter = Get("ParameterName");
        return new DbLibFieldMap(table, field, Get("FieldType") == "0", parameter.Length > 0 ? parameter : field,
            string.Equals(Get("VisibleOnAdd"), "True", StringComparison.OrdinalIgnoreCase),
            Int("AddMode"), Int("RemoveMode"), Int("UpdateMode"));
    }
}
