using OriginalCircuit.Altium.Models.Database;

namespace OriginalCircuit.Altium.Models.Project;

/// <summary>
/// The part a variant fits in place of a component's own (<see cref="ProjectVariant.SetAlternate(PhysicalComponent, ProjectAlternatePart)"/>):
/// where Altium finds it, its footprint, and the parameter values it brings.
/// </summary>
public sealed class ProjectAlternatePart
{
    /// <summary>
    /// The alternate part's comment, as text or as a reference to one of its parameters (<c>=Value</c>, the default).
    /// It is also the value of its <c>Comment</c> parameter, unless <see cref="Parameters"/> has one.
    /// </summary>
    public string Comment { get; set; } = "=Value";

    /// <summary>How <see cref="LibraryIdentifier"/> names the library: <c>Library Full Path</c> by default.</summary>
    public string LibraryIdentifierKind { get; set; } = "Library Full Path";

    /// <summary>
    /// The library: its full path, followed for a database library by <c>/</c> and the table
    /// (<c>C:\Libraries\Parts.DbLib/Resistors</c>).
    /// </summary>
    public string LibraryIdentifier { get; set; } = string.Empty;

    /// <summary>The symbol's name in the library; empty for a part of a database library, as Altium leaves it.</summary>
    public string SymbolReference { get; set; } = string.Empty;

    /// <summary>The part's id in the library: the key of a database library's part (<c>RC0603JR-070RL</c>).</summary>
    public string DesignItemId { get; set; } = string.Empty;

    /// <summary>The library's file name (<c>Parts.DbLib</c>).</summary>
    public string SourceLibraryName { get; set; } = string.Empty;

    /// <summary>The database library's table; empty for another kind of library.</summary>
    public string DatabaseTableName { get; set; } = string.Empty;

    /// <summary>The Workspace (vault) GUID of a managed part; otherwise empty.</summary>
    public string VaultGuid { get; set; } = string.Empty;

    /// <summary>The item GUID of a managed part; otherwise empty.</summary>
    public string ItemGuid { get; set; } = string.Empty;

    /// <summary>The revision GUID of a managed part; otherwise empty.</summary>
    public string RevisionGuid { get; set; } = string.Empty;

    /// <summary>The name of the alternate part's footprint.</summary>
    public string Footprint { get; set; } = string.Empty;

    /// <summary>
    /// Whether the alternate part has the footprint of the component it replaces; null, the default, to compare
    /// <see cref="Footprint"/> with the component's current footprint.
    /// </summary>
    public bool? IsSameFootprint { get; set; }

    /// <summary>
    /// The alternate part's parameters, in order. Altium lists them all in the project, as the values the variant gives
    /// the component.
    /// </summary>
    public List<KeyValuePair<string, string>> Parameters { get; } = new();

    /// <summary>The alternate part a database library's part makes: its library, table, key, first footprint and parameters.</summary>
    /// <param name="part">The part, from <see cref="DbLibComponent.FromRow"/> or a database lookup.</param>
    public static ProjectAlternatePart FromDatabase(DbLibComponent part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var alternate = new ProjectAlternatePart
        {
            LibraryIdentifier = $"{part.Library.FilePath}/{part.TableName}",
            DesignItemId = part.Key ?? string.Empty,
            SourceLibraryName = part.Library.FileName ?? string.Empty,
            DatabaseTableName = part.TableName,
            Footprint = part.Footprints.Count > 0 ? part.Footprints[0].Name : string.Empty,
        };
        foreach (var parameter in part.Parameters)
            alternate.Parameters.Add(new(parameter.Name, parameter.Value));
        if (part.Description is { Length: > 0 } description
            && !alternate.Parameters.Exists(p => string.Equals(p.Key, "Description", StringComparison.OrdinalIgnoreCase)))
            alternate.Parameters.Add(new("Description", description));
        if (alternate.Parameters.Find(p => string.Equals(p.Key, "Comment", StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } comment)
            alternate.Comment = comment;
        return alternate;
    }

    // The fields of the variation after its Kind, in Altium's order.
    internal IEnumerable<KeyValuePair<string, string>> Fields(bool sameFootprint) =>
    [
        new("AlternatePart", Comment),
        new("AltLibLink_LibIdentifierKind", LibraryIdentifierKind),
        new("AltLibLink_LibraryIdentifier", LibraryIdentifier),
        new("AltLibLink_SymbolReference", SymbolReference),
        new("AltLibLink_DesignItemID", DesignItemId),
        new("AltLibLink_UseLibraryName", Flag(SourceLibraryName.Length > 0)),
        new("AltLibLink_SourceLibraryName", SourceLibraryName),
        new("AltLibLink_UseDBTableName", Flag(DatabaseTableName.Length > 0)),
        new("AltLibLink_DatabaseTableName", DatabaseTableName),
        new("AltLibLink_VaultGUID", VaultGuid),
        new("AltLibLink_ItemGUID", ItemGuid),
        new("AltLibLink_RevisionGUID", RevisionGuid),
        new("AltLibLink_Footprint", Footprint),
        new("AltLibLink_IsSameFootprint", Flag(IsSameFootprint ?? sameFootprint)),
    ];

    private static string Flag(bool value) => value ? "True" : "False";
}
