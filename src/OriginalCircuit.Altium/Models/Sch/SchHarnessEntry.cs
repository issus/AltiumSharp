using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic harness entry (record type 216): a named entry into a harness connector, held
/// in its connector's <see cref="SchHarnessConnector.Entries"/>.
/// </summary>
public sealed class SchHarnessEntry
{
    /// <summary>
    /// Creates a harness entry with the properties Altium Designer gives one placed on a connector: blue outline and
    /// name on a light yellow fill, the name in the document's first font, with a fresh UniqueID, owned by no part
    /// (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchHarnessEntry()
    {
        Color = 7354880;
        AreaColor = 8454143;
        TextColor = 7354880;
        TextFontId = 1;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a harness entry with no defaults, for a reader to fill in from a file.</summary>
    internal SchHarnessEntry(Loaded _)
    {
    }

    /// <summary>The entry's name (stored by Altium as <c>Name</c>).</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Which side of the connector the entry is on: 0=Left, 1=Right.</summary>
    public int Side { get; set; }

    /// <summary>Distance of the entry from the top of the connector.</summary>
    public Coord DistanceFromTop { get; set; }

    /// <summary>The harness type of the entry, when it carries a harness of its own.</summary>
    public string? HarnessType { get; set; }

    /// <summary>How the name is shown (0=Full, 1=Prefix), stored by Altium as the style's name.</summary>
    public int TextStyle { get; set; }

    /// <summary>Border color (BGR integer).</summary>
    public int Color { get; set; }

    /// <summary>Fill (area) color.</summary>
    public int AreaColor { get; set; }

    /// <summary>Text color.</summary>
    public int TextColor { get; set; }

    /// <summary>Font identifier for the entry text.</summary>
    public int TextFontId { get; set; }

    /// <summary>Owner index of the harness connector this entry belongs to.</summary>
    public int OwnerIndex { get; set; } = -1;

    /// <summary>Owner part ID (-1 for sheet-level).</summary>
    public int OwnerPartId { get; set; } = -1;

    /// <summary>Index of this entry among its connector's entries.</summary>
    public int IndexInSheet { get; set; }

    /// <summary>Whether the record is locked from selection.</summary>
    public bool IsNotAccessible { get; set; }

    /// <summary>Unique identifier.</summary>
    public string? UniqueId { get; set; }
}
