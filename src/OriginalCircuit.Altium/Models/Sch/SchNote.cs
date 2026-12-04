using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic note (record type 209): a text frame annotation with an author, used for
/// design notes that are not part of the electrical design. Altium Designer always draws a note filled and with its
/// border, whatever its record says.
/// </summary>
public sealed class SchNote
{
    /// <summary>
    /// Creates a note with the properties Altium Designer gives one placed on a sheet: by "Author", its text in the
    /// document's first font, aligned left, wrapped and clipped to the note 50 mil in from its edges, black border and
    /// text on a light yellow fill, with a fresh UniqueID, owned by no part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchNote()
    {
        Author = "Author";
        AreaColor = 0x96FFFF;
        FontId = 1;
        Alignment = 1;
        WordWrap = true;
        ClipToRect = true;
        TextMargin = Coord.FromMils(50);
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a note with no defaults, for a reader to fill in from a file.</summary>
    internal SchNote(Loaded _)
    {
    }

    /// <summary>The note text, each line break stored as <c>~1</c> as in a text frame.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The note author.</summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>First corner (location) of the note rectangle.</summary>
    public CoordPoint Corner1 { get; set; }

    /// <summary>Second (opposite) corner of the note rectangle.</summary>
    public CoordPoint Corner2 { get; set; }

    /// <summary>Border color (BGR integer).</summary>
    public int Color { get; set; }

    /// <summary>Fill (area) color, which a note is always filled with.</summary>
    public int AreaColor { get; set; }

    /// <summary>Text color.</summary>
    public int TextColor { get; set; }

    /// <summary>Font identifier into the sheet font table.</summary>
    public int FontId { get; set; }

    /// <summary>Text alignment (0=Center, 1=Left, 2=Right).</summary>
    public int Alignment { get; set; }

    /// <summary>Whether text wraps within the rectangle.</summary>
    public bool WordWrap { get; set; }

    /// <summary>Whether text is clipped to the rectangle.</summary>
    public bool ClipToRect { get; set; }

    /// <summary>
    /// The gap between the text and the note's edges. Altium Designer reads a note with none stored as 50 mil.
    /// </summary>
    public Coord TextMargin { get; set; }

    /// <summary>Whether the note is collapsed to its icon.</summary>
    public bool Collapsed { get; set; }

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
