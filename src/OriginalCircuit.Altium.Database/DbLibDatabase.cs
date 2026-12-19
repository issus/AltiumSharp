using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using OriginalCircuit.Altium.Models.Database;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Eda.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Database;

/// <summary>
/// The database behind a database library (<c>.DbLib</c>): looks parts up by their key, as Altium Designer does,
/// maps each row onto a part with the library's field maps (<see cref="DbLibComponent"/>), and places parts on
/// schematic sheets with their symbols, database parameters and footprints.
/// </summary>
/// <remarks>
/// <para>
/// Open a SQL Server database from the DbLib's own connection string with <see cref="OpenSqlServer"/>, or give the
/// constructor a connection of your own for any other database (an <c>OleDbConnection</c> for an Access file on
/// Windows, a SQLite connection, ...). The connection is opened on first use.
/// </para>
/// <para>
/// Parts are always looked up by the table's key column; a table's custom <c>UserWhere</c> condition is not applied.
/// Values are turned into parameter text in the current culture, as Altium uses Windows' regional settings
/// (see <see cref="DbLibComponent.FormatValue"/>). Symbol libraries read for placing are kept for the database's
/// lifetime, so placing many parts reads each library once.
/// </para>
/// </remarks>
public sealed class DbLibDatabase : IAsyncDisposable, IDisposable
{
    private readonly bool _ownsConnection;
    private readonly Dictionary<string, SchLibrary> _symbolLibraries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Uses a connection of your own to the library's database.</summary>
    /// <param name="library">The database library.</param>
    /// <param name="connection">A connection to its database; opened on first use if it is closed.</param>
    /// <param name="ownsConnection">Whether disposing the database disposes the connection.</param>
    public DbLibDatabase(DbLibFile library, DbConnection connection, bool ownsConnection = false)
    {
        Library = library ?? throw new ArgumentNullException(nameof(library));
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _ownsConnection = ownsConnection;
    }

    /// <summary>
    /// Opens a library's SQL Server database through Microsoft.Data.SqlClient, from the library's OLE DB connection
    /// string (see <see cref="DbLibConnectionString.ToSqlClient"/>) or from a SqlClient connection string you give.
    /// </summary>
    /// <param name="library">The database library.</param>
    /// <param name="connectionString">A SqlClient connection string to use instead of the library's.</param>
    /// <exception cref="InvalidOperationException">The library has no connection string and none was given.</exception>
    /// <exception cref="NotSupportedException">The library's database is not SQL Server.</exception>
    public static DbLibDatabase OpenSqlServer(DbLibFile library, string? connectionString = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        connectionString ??= library.ConnectionString is { Length: > 0 } ole
            ? DbLibConnectionString.ToSqlClient(ole)
            : throw new InvalidOperationException($"{library.FileName ?? "The DbLib"} has no connection string.");
        return new DbLibDatabase(library, new SqlConnection(connectionString), ownsConnection: true);
    }

    /// <summary>The database library.</summary>
    public DbLibFile Library { get; }

    /// <summary>The connection to its database.</summary>
    public DbConnection Connection { get; }

    /// <summary>
    /// The part with this key in a table, or null when the table has no such row.
    /// </summary>
    /// <exception cref="ArgumentException">The library has no such table, or the table has no key column.</exception>
    public async Task<DbLibComponent?> FindAsync(string tableName, string key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var (table, keyField) = Table(tableName);
        await using var command = await CommandAsync(
            $"SELECT * FROM {Library.QuotedTableName(table)} WHERE {Library.Quote(keyField)} = {ParameterMarker}", cancellationToken)
            .ConfigureAwait(false);
        AddParameter(command, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? DbLibComponent.FromRow(Library, table.TableName, Row(reader))
            : null;
    }

    /// <summary>
    /// The part with this key in the first of the library's enabled tables that has it, or null when none does.
    /// </summary>
    public async Task<DbLibComponent?> FindAsync(string key, CancellationToken cancellationToken = default)
    {
        foreach (var table in Library.Tables)
        {
            if (!table.Enabled || Library.KeyField(table.TableName) is null)
                continue;
            if (await FindAsync(table.TableName, key, cancellationToken).ConfigureAwait(false) is { } part)
                return part;
        }
        return null;
    }

    /// <summary>The keys of every part in a table, in the database's order.</summary>
    public async Task<IReadOnlyList<string>> GetKeysAsync(string tableName, CancellationToken cancellationToken = default)
    {
        var (table, keyField) = Table(tableName);
        await using var command = await CommandAsync(
            $"SELECT {Library.Quote(keyField)} FROM {Library.QuotedTableName(table)}", cancellationToken).ConfigureAwait(false);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var keys = new List<string>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!reader.IsDBNull(0) && DbLibComponent.FormatValue(reader.GetValue(0)) is { } key)
                keys.Add(key);
        }
        return keys;
    }

    /// <summary>Every part in a table, mapped onto parts, in the database's order.</summary>
    public async IAsyncEnumerable<DbLibComponent> ReadTableAsync(string tableName,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (table, _) = Table(tableName);
        await using var command = await CommandAsync($"SELECT * FROM {Library.QuotedTableName(table)}", cancellationToken)
            .ConfigureAwait(false);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            yield return DbLibComponent.FromRow(Library, table.TableName, Row(reader));
    }

    /// <summary>
    /// Reads a part's symbol from its schematic library (found as <see cref="DbLibFile.ResolveLibraryPath"/> finds
    /// it), reading each library once for the database's lifetime.
    /// </summary>
    /// <exception cref="FileNotFoundException">The part's schematic library cannot be found.</exception>
    /// <exception cref="KeyNotFoundException">The library has no symbol of the part's <c>Library Ref</c>.</exception>
    public async Task<SchComponent> ReadSymbolAsync(DbLibComponent part, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(part);
        var path = part.ResolveSymbolLibrary()
            ?? throw new FileNotFoundException($"The schematic library of {part.Key} ({part.LibraryPath}) cannot be found.", part.LibraryPath);
        if (!_symbolLibraries.TryGetValue(path, out var library))
            _symbolLibraries[path] = library = await new SchLibReader().ReadAsync(path, cancellationToken).ConfigureAwait(false);
        return library[part.LibraryRef ?? string.Empty] as SchComponent
            ?? throw new KeyNotFoundException($"{Path.GetFileName(path)} has no symbol named {part.LibraryRef}.");
    }

    /// <summary>
    /// Places a part on a sheet as Altium Designer places one from a DbLib: its symbol with the part's database link,
    /// description, parameters and footprints (see
    /// <see cref="SchDocument.PlaceComponent(DbLibComponent, ISchComponent, CoordPoint, SchPlacementOptions?)"/>).
    /// </summary>
    public async Task<SchComponent> PlaceAsync(SchDocument document, DbLibComponent part, CoordPoint location,
        SchPlacementOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var symbol = await ReadSymbolAsync(part, cancellationToken).ConfigureAwait(false);
        return document.PlaceComponent(part, symbol, location, options);
    }

    /// <summary>
    /// Looks a part up by its key in the library's enabled tables and places it on a sheet (see
    /// <see cref="PlaceAsync(SchDocument, DbLibComponent, CoordPoint, SchPlacementOptions?, CancellationToken)"/>).
    /// </summary>
    /// <exception cref="KeyNotFoundException">No enabled table has a part with this key.</exception>
    public async Task<SchComponent> PlaceAsync(SchDocument document, string key, CoordPoint location,
        SchPlacementOptions? options = null, CancellationToken cancellationToken = default)
    {
        var part = await FindAsync(key, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"No table of {Library.FileName ?? "the DbLib"} has a part {key}.");
        return await PlaceAsync(document, part, location, options, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsConnection)
            Connection.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_ownsConnection)
            await Connection.DisposeAsync().ConfigureAwait(false);
    }

    private (DbLibTable Table, string KeyField) Table(string tableName)
    {
        ArgumentException.ThrowIfNullOrEmpty(tableName);
        var table = Library.FindTable(tableName)
            ?? throw new ArgumentException($"{Library.FileName ?? "The DbLib"} has no table {tableName}.", nameof(tableName));
        var keyField = Library.KeyField(table.TableName)
            ?? throw new ArgumentException($"Table {tableName} has no key column.", nameof(tableName));
        return (table, keyField);
    }

    // OLE DB and ODBC take positional parameters; the other providers take named ones.
    private string ParameterMarker => Connection.GetType().Name is "OleDbConnection" or "OdbcConnection" ? "?" : "@key";

    private async Task<DbCommand> CommandAsync(string sql, CancellationToken cancellationToken)
    {
        if (Connection.State != ConnectionState.Open)
            await Connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var command = Connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    private static void AddParameter(DbCommand command, string key)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@key";
        parameter.Value = key;
        command.Parameters.Add(parameter);
    }

    private static List<KeyValuePair<string, object?>> Row(DbDataReader reader)
    {
        var row = new List<KeyValuePair<string, object?>>(reader.FieldCount);
        for (var i = 0; i < reader.FieldCount; i++)
            row.Add(new(reader.GetName(i), reader.IsDBNull(i) ? null : reader.GetValue(i)));
        return row;
    }
}
