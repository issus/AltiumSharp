using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace OriginalCircuit.Altium.Database;

/// <summary>
/// Turns the OLE DB connection string Altium Designer stores in a DbLib into one ADO.NET can open. Altium connects
/// through Windows' OLE DB providers; for a SQL Server database (providers <c>SQLOLEDB</c>, <c>SQLNCLI*</c> and
/// <c>MSOLEDBSQL*</c>) the same settings open it through Microsoft.Data.SqlClient on any platform.
/// </summary>
public static class DbLibConnectionString
{
    /// <summary>The OLE DB provider a connection string names (<c>MSOLEDBSQL19</c>, <c>SQLNCLI11.1</c>...), or null.</summary>
    /// <exception cref="FormatException">The text is not a connection string.</exception>
    public static string? Provider(string oleDbConnectionString)
    {
        ArgumentNullException.ThrowIfNull(oleDbConnectionString);
        return Parse(oleDbConnectionString).TryGetValue("Provider", out var provider) ? provider?.ToString() : null;
    }

    // The connection string's settings. Its text is left out of the error, as it may hold a password.
    private static DbConnectionStringBuilder Parse(string connectionString)
    {
        try
        {
            return new DbConnectionStringBuilder { ConnectionString = connectionString };
        }
        catch (ArgumentException ex)
        {
            throw new FormatException(
                "The DbLib's connection string is not a list of Key=Value settings. A library that has not been set up may " +
                "hold other text there, such as where to download the database; set the connection in Altium Designer, " +
                "or open the database with a connection of your own.", ex);
        }
    }

    /// <summary>Whether a connection string's OLE DB provider is one of SQL Server's.</summary>
    public static bool IsSqlServer(string oleDbConnectionString) => Provider(oleDbConnectionString) is { } provider
        && (provider.StartsWith("SQLOLEDB", StringComparison.OrdinalIgnoreCase)
            || provider.StartsWith("SQLNCLI", StringComparison.OrdinalIgnoreCase)
            || provider.StartsWith("MSOLEDBSQL", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The Microsoft.Data.SqlClient connection string for a DbLib's SQL Server connection string: the server,
    /// database, credentials, integrated security, encryption, certificate trust, timeout, application name, server
    /// SPN and attached database file carry over; the provider and OLE DB-only settings (such as
    /// <c>Persist Security Info</c>) are dropped. Encryption follows the provider's default when the string does
    /// not set it, as Altium connects: required (with the server's certificate checked) for <c>MSOLEDBSQL19</c> and
    /// later, used only when the server asks for <c>SQLOLEDB</c>, <c>SQLNCLI*</c> and <c>MSOLEDBSQL</c> 18. The
    /// result holds the password the DbLib holds.
    /// </summary>
    /// <exception cref="NotSupportedException">The provider is not SQL Server's (an Access or Excel database, say);
    /// open such a database with a connection of your own (see <see cref="DbLibDatabase(Models.Database.DbLibFile, DbConnection, bool)"/>).</exception>
    /// <exception cref="FormatException">The text is not a connection string.</exception>
    public static string ToSqlClient(string oleDbConnectionString)
    {
        ArgumentNullException.ThrowIfNull(oleDbConnectionString);
        if (!IsSqlServer(oleDbConnectionString))
            throw new NotSupportedException(
                $"The DbLib connects through the OLE DB provider '{Provider(oleDbConnectionString)}', which is not SQL Server's; open its database with a connection of your own.");

        var ole = Parse(oleDbConnectionString);
        // Encryption as the provider does it unless the string says otherwise: MSOLEDBSQL 19 and later encrypt by
        // default and check the server's certificate; SQLOLEDB, SQL Native Client and MSOLEDBSQL 18 encrypt only
        // when the server asks, as SqlClient's Optional does.
        var sql = new SqlConnectionStringBuilder { Encrypt = EncryptsByDefault(Provider(oleDbConnectionString)!) };
        foreach (string key in ole.Keys)
        {
            var value = ole[key]?.ToString();
            if (string.IsNullOrEmpty(value))
                continue;
            switch (key.Trim().ToLowerInvariant())
            {
                case "data source" or "server" or "address" or "addr" or "network address":
                    sql.DataSource = value;
                    break;
                case "initial catalog" or "database":
                    sql.InitialCatalog = value;
                    break;
                case "user id" or "uid":
                    sql.UserID = value;
                    break;
                case "password" or "pwd":
                    sql.Password = value;
                    break;
                case "integrated security" or "trusted_connection":
                    sql.IntegratedSecurity = value.Equals("SSPI", StringComparison.OrdinalIgnoreCase) || IsTrue(value);
                    break;
                case "use encryption for data" or "encrypt":
                    sql.Encrypt = value.ToLowerInvariant() switch
                    {
                        "strict" => SqlConnectionEncryptOption.Strict,
                        "optional" or "no" or "false" => SqlConnectionEncryptOption.Optional,
                        _ => SqlConnectionEncryptOption.Mandatory,
                    };
                    break;
                case "trust server certificate" or "trustservercertificate":
                    sql.TrustServerCertificate = IsTrue(value);
                    break;
                case "connect timeout" or "connection timeout" or "timeout":
                    if (int.TryParse(value, out var seconds))
                        sql.ConnectTimeout = seconds;
                    break;
                case "application name" or "app":
                    sql.ApplicationName = value;
                    break;
                case "server spn" or "serverspn":
                    sql.ServerSPN = value;
                    break;
                case "initial file name" or "attachdbfilename":
                    sql.AttachDBFilename = value;
                    break;
                case "application intent" or "applicationintent":
                    sql.ApplicationIntent = value.Equals("ReadOnly", StringComparison.OrdinalIgnoreCase)
                        ? ApplicationIntent.ReadOnly : ApplicationIntent.ReadWrite;
                    break;
                case "multisubnetfailover" or "multi subnet failover":
                    sql.MultiSubnetFailover = IsTrue(value);
                    break;
            }
        }
        return sql.ConnectionString;

        // MSOLEDBSQL19 is version 19; a plain MSOLEDBSQL is version 18.
        static SqlConnectionEncryptOption EncryptsByDefault(string provider)
        {
            const string stem = "MSOLEDBSQL";
            if (!provider.StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                return SqlConnectionEncryptOption.Optional;
            var digits = new string(provider.Skip(stem.Length).TakeWhile(char.IsAsciiDigit).ToArray());
            var version = int.TryParse(digits, out var v) ? v : 18;
            return version >= 19 ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional;
        }

        static bool IsTrue(string value) => value.Equals("True", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Yes", StringComparison.OrdinalIgnoreCase) || value == "1";
    }
}
