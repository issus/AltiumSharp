using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic hyperlink (record type 226): a text label that carries a clickable URL.
/// </summary>
public sealed class SchHyperlink
{
    /// <summary>
    /// Creates a hyperlink with the properties Altium Designer gives one placed on a sheet: dark blue text in the
    /// document's first font, with a fresh UniqueID, owned by no part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchHyperlink()
    {
        Color = 8388608;
        FontId = 1;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a hyperlink with no defaults, for a reader to fill in from a file.</summary>
    internal SchHyperlink(Loaded _)
    {
    }

    /// <summary>The displayed text.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The hyperlink target URL.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>The label location.</summary>
    public CoordPoint Location { get; set; }

    /// <summary>Text color (BGR integer).</summary>
    public int Color { get; set; }

    /// <summary>Font identifier into the sheet font table.</summary>
    public int FontId { get; set; }

    /// <summary>Orientation (0-3, in 90° steps).</summary>
    public int Orientation { get; set; }

    /// <summary>Text justification (0=Bottom-Left … 8=Top-Right).</summary>
    public int Justification { get; set; }

    /// <summary>Whether the text is mirrored.</summary>
    public bool IsMirrored { get; set; }

    /// <summary>Area (fill) color. Not stored by Altium Designer, which gives a hyperlink no fill.</summary>
    public int AreaColor { get; set; }

    /// <summary>Owner index linking to a parent record (-1 for sheet-level).</summary>
    public int OwnerIndex { get; set; } = -1;

    /// <summary>Owner part ID (-1 for sheet-level).</summary>
    public int OwnerPartId { get; set; } = -1;

    /// <summary>Index of this record within the sheet.</summary>
    public int IndexInSheet { get; set; }

    /// <summary>Whether the record is locked from selection.</summary>
    public bool IsNotAccessible { get; set; }

    /// <summary>Unique identifier.</summary>
    public string? UniqueId { get; set; }
}
