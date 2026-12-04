using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic harness type label (record type 217): the harness type name shown on a
/// harness connector, held as its connector's <see cref="SchHarnessConnector.TypeLabel"/>.
/// </summary>
public sealed class SchHarnessType
{
    /// <summary>
    /// Creates a harness type label with the properties Altium Designer gives a connector's: no harness type set ("*"),
    /// in dark blue text in the document's first font, placed where it is put rather than kept beside the connector,
    /// with a fresh UniqueID, owned by no part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchHarnessType()
    {
        Text = "*";
        Color = 8388608;
        FontId = 1;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a harness type label with no defaults, for a reader to fill in from a file.</summary>
    internal SchHarnessType(Loaded _)
    {
    }

    /// <summary>The harness type name; "*" when no harness type is set.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The label location.</summary>
    public CoordPoint Location { get; set; }

    /// <summary>Orientation (0-3, in 90° steps).</summary>
    public int Orientation { get; set; }

    /// <summary>Text justification (0=Bottom-Left … 8=Top-Right).</summary>
    public int Justification { get; set; }

    /// <summary>Text color (BGR integer).</summary>
    public int Color { get; set; }

    /// <summary>Text color. Not stored by Altium Designer, which draws the label in <see cref="Color"/>.</summary>
    public int TextColor { get; set; }

    /// <summary>Font identifier for the label text.</summary>
    public int FontId { get; set; }

    /// <summary>Whether the label is hidden.</summary>
    public bool IsHidden { get; set; }

    /// <summary>Whether the text is mirrored.</summary>
    public bool IsMirrored { get; set; }

    /// <summary>Whether Altium Designer keeps the label beside its connector, placing it itself.</summary>
    public bool AutoPosition { get; set; }

    /// <summary>Horizontal anchor of the text (0=None).</summary>
    public int TextHorzAnchor { get; set; }

    /// <summary>Vertical anchor of the text (0=None).</summary>
    public int TextVertAnchor { get; set; }

    /// <summary>Owner index of the harness connector this label belongs to.</summary>
    public int OwnerIndex { get; set; } = -1;

    /// <summary>Owner part ID (-1 for sheet-level).</summary>
    public int OwnerPartId { get; set; } = -1;

    /// <summary>Index of this record within the sheet; -1 for a connector's label.</summary>
    public int IndexInSheet { get; set; }

    /// <summary>Whether the record is locked from selection.</summary>
    public bool IsNotAccessible { get; set; }

    /// <summary>Unique identifier.</summary>
    public string? UniqueId { get; set; }
}
