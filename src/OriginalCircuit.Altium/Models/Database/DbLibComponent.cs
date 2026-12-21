using System.Globalization;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;

namespace OriginalCircuit.Altium.Models.Database;

/// <summary>
/// A part of a database library: one row of one of its tables, mapped by the library's field maps onto what Altium
/// Designer gives the part when it is placed. The key column becomes the part's design item id, the bracketed
/// properties (<c>[Library Ref]</c>, <c>[Library Path]</c>, <c>[Footprint Ref]</c>...) choose its symbol, footprints and
/// description, and every other column that is not blank becomes a parameter, hidden unless its field map shows it.
/// Place it on a sheet with <see cref="SchDocument.PlaceComponent(DbLibComponent, ISchComponent, Eda.Primitives.CoordPoint, SchPlacementOptions?)"/>.
/// </summary>
public sealed class DbLibComponent
{
    // Columns Altium maps onto the part's properties by name when the library has no field map for them.
    private static readonly string[] StandardProperties = ["Library Ref", "Library Path", "Description"];

    private DbLibComponent(DbLibFile library, string tableName)
    {
        Library = library;
        TableName = tableName;
    }

    /// <summary>The database library the part comes from.</summary>
    public DbLibFile Library { get; }

    /// <summary>The table the part comes from.</summary>
    public string TableName { get; }

    /// <summary>The part's key (the value of the table's key column), its design item id once placed.</summary>
    public string? Key { get; private set; }

    /// <summary>The name of the part's symbol in its schematic library (<c>[Library Ref]</c>).</summary>
    public string? LibraryRef { get; private set; }

    /// <summary>The schematic library the symbol is in, as the database names it (<c>[Library Path]</c>).</summary>
    public string? LibraryPath { get; private set; }

    /// <summary>The part's description (<c>[Description]</c>).</summary>
    public string? Description { get; private set; }

    /// <summary>The part's footprints in order (<c>[Footprint Ref]</c>, <c>[Footprint Ref 2]</c>...), the first the current one.</summary>
    public IReadOnlyList<DbLibFootprint> Footprints { get; private set; } = [];

    /// <summary>The parameters the part is placed with, in the order Altium adds them.</summary>
    public IReadOnlyList<DbLibParameter> Parameters { get; private set; } = [];

    /// <summary>
    /// Maps a row of <paramref name="tableName"/> onto a part. <paramref name="row"/> holds the row's columns in the
    /// table's order, each value as the database returned it (see <see cref="FormatValue"/>).
    /// </summary>
    public static DbLibComponent FromRow(DbLibFile library, string tableName, IEnumerable<KeyValuePair<string, object?>> row)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentException.ThrowIfNullOrEmpty(tableName);
        ArgumentNullException.ThrowIfNull(row);

        var columns = row.Select(c => (c.Key, Value: FormatValue(c.Value))).ToList();
        string? ValueOf(string field) =>
            columns.Find(c => string.Equals(c.Key, field, StringComparison.OrdinalIgnoreCase)).Value;

        var part = new DbLibComponent(library, tableName);
        var maps = library.FieldMapsFor(tableName);
        var footprintRefs = new SortedDictionary<int, string>();
        var footprintPaths = new Dictionary<int, string>();
        var parameters = new List<DbLibParameter>();
        var mapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Apply(string field, string target, bool isProperty, bool visible)
        {
            var value = ValueOf(field);
            if (isProperty)
            {
                SetProperty(target, value);
                return;
            }
            if (string.IsNullOrWhiteSpace(value))
                return;
            if (!parameters.Exists(p => string.Equals(p.Name, target, StringComparison.OrdinalIgnoreCase)))
                parameters.Add(new DbLibParameter(target, value, visible));
        }

        void SetProperty(string property, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            if (Is(property, "Library Ref")) part.LibraryRef = value;
            else if (Is(property, "Library Path")) part.LibraryPath = value;
            else if (Is(property, "Description")) part.Description = value;
            else if (Numbered(property, "Footprint Ref") is { } r) footprintRefs[r] = value;
            else if (Numbered(property, "Footprint Path") is { } p) footprintPaths[p] = value;
        }

        // Mapped columns first, in the library's order, then the table's other columns in its order. A library can
        // mark several columns as keys (FieldType=0); Altium looks parts up by, and places them with, the first.
        var keyTaken = false;
        foreach (var map in maps)
        {
            if (!columns.Exists(c => Is(c.Key, map.FieldName)))
                continue;
            mapped.Add(map.FieldName);
            if (map.IsKey && !keyTaken)
            {
                part.Key = ValueOf(map.FieldName);
                keyTaken = true;
            }
            if (map.PropertyName is { } property)
                Apply(map.FieldName, property, isProperty: true, visible: false);
            else
                Apply(map.FieldName, map.ParameterName, isProperty: false, map.VisibleOnAdd);
        }
        foreach (var (name, _) in columns)
        {
            if (mapped.Contains(name))
                continue;
            var standard = Array.Exists(StandardProperties, s => Is(s, name))
                || Numbered(name, "Footprint Ref") is not null || Numbered(name, "Footprint Path") is not null;
            Apply(name, name, standard, visible: false);
        }

        part.Footprints = footprintRefs
            .Select(f => new DbLibFootprint(f.Value, footprintPaths.TryGetValue(f.Key, out var path) ? path : null))
            .ToList();
        part.Parameters = parameters;
        return part;

        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // "Footprint Ref" is 1, "Footprint Ref 2" is 2...; null for any other name.
        static int? Numbered(string name, string stem)
        {
            if (Is(name, stem))
                return 1;
            if (name.Length > stem.Length + 1 && name.StartsWith(stem + " ", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(name.AsSpan(stem.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                return n;
            return null;
        }
    }

    /// <summary>
    /// A database value as Altium Designer turns it into parameter text: text as it is, a date and time (to the nearest
    /// second) and a number in the current culture's format, as Altium formats them with Windows' regional settings;
    /// null for no value.
    /// </summary>
    public static string? FormatValue(object? value) => value switch
    {
        null or DBNull => null,
        string s => s,
        DateTime d => ToNearestSecond(d).ToString(CultureInfo.CurrentCulture),
        DateTimeOffset d => ToNearestSecond(d.DateTime).ToString(CultureInfo.CurrentCulture),
        bool b => b ? "True" : "False",
        byte[] => null,
        IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
        _ => value.ToString(),
    };

    // Altium shows a database time to the nearest second.
    private static DateTime ToNearestSecond(DateTime d) =>
        new((d.Ticks + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, d.Kind);

    /// <summary>The full path of the part's schematic library (see <see cref="DbLibFile.ResolveLibraryPath"/>), or null.</summary>
    public string? ResolveSymbolLibrary() => Library.ResolveLibraryPath(LibraryPath);

    /// <summary>
    /// Reads the part's symbol from its schematic library.
    /// </summary>
    /// <exception cref="FileNotFoundException">The library cannot be found.</exception>
    /// <exception cref="KeyNotFoundException">The library has no symbol named <see cref="LibraryRef"/>.</exception>
    public async ValueTask<SchComponent> ReadSymbolAsync(CancellationToken cancellationToken = default)
    {
        var path = ResolveSymbolLibrary()
            ?? throw new FileNotFoundException($"The schematic library of {Key} ({LibraryPath}) cannot be found.", LibraryPath);
        var library = await new SchLibReader().ReadAsync(path, cancellationToken).ConfigureAwait(false);
        return library[LibraryRef ?? string.Empty] as SchComponent
            ?? throw new KeyNotFoundException($"{Path.GetFileName(path)} has no symbol named {LibraryRef}.");
    }
}

/// <summary>A footprint of a database part.</summary>
/// <param name="Name">The footprint's name in its PCB library (<c>[Footprint Ref]</c>).</param>
/// <param name="LibraryPath">The PCB library it is in, as the database names it (<c>[Footprint Path]</c>).</param>
public sealed record DbLibFootprint(string Name, string? LibraryPath);

/// <summary>A parameter a database part is placed with.</summary>
/// <param name="Name">The parameter's name.</param>
/// <param name="Value">Its text.</param>
/// <param name="Visible">Whether it is shown on the sheet when the part is placed.</param>
public sealed record DbLibParameter(string Name, string Value, bool Visible);
