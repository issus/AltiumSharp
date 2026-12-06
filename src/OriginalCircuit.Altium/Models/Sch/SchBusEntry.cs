using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic bus entry (connection point between a wire and a bus).
/// </summary>
public sealed class SchBusEntry : ISchBusEntry
{
    /// <summary>
    /// Creates a bus entry with the properties Altium Designer gives one placed on a sheet: a small
    /// (<see cref="LineWidth"/> 1) navy line with a fresh UniqueID, owned by no part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchBusEntry()
    {
        LineWidth = 1;
        Color = 0x800000;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a bus entry with no defaults, for a reader to fill in from a file.</summary>
    internal SchBusEntry(Loaded _)
    {
    }

    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <inheritdoc />
    public CoordPoint Corner { get; set; }

    /// <summary>
    /// Line width index (0=Smallest, 1=Small, 2=Medium, 3=Large; see <see cref="SchLineWidth"/>).
    /// </summary>
    public int LineWidth { get; set; }

    /// <summary>
    /// Line color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <inheritdoc />
    EdaColor ISchBusEntry.Color => AltiumColorHelper.BgrToEdaColor(Color);

    /// <inheritdoc />
    Coord ISchBusEntry.LineWidth => AltiumLineWidthHelper.IndexToCoord(LineWidth);

    /// <summary>
    /// Index of the owning record in the schematic hierarchy.
    /// </summary>
    public int OwnerIndex { get; set; }

    /// <summary>
    /// Whether this primitive is not accessible for selection.
    /// </summary>
    public bool IsNotAccessible { get; set; }

    /// <summary>
    /// Index of this primitive within its parent sheet.
    /// </summary>
    public int IndexInSheet { get; set; }

    /// <summary>
    /// Part ID of the owning component (for multi-part components). -1, the default, means no part: the value Altium
    /// Designer gives an object placed on a sheet rather than drawn into a component.
    /// </summary>
    public int OwnerPartId { get; set; } = -1;

    /// <summary>
    /// Display mode of the owning part.
    /// </summary>
    public int OwnerPartDisplayMode { get; set; }

    /// <summary>
    /// Whether this primitive is graphically locked.
    /// </summary>
    public bool GraphicallyLocked { get; set; }

    /// <summary>
    /// Whether this primitive is disabled.
    /// </summary>
    public bool Disabled { get; set; }

    /// <summary>
    /// Whether this primitive is dimmed in display.
    /// </summary>
    public bool Dimmed { get; set; }

    /// <summary>
    /// Unique identifier for this primitive.
    /// </summary>
    public string? UniqueId { get; set; }

    /// <inheritdoc />
    public CoordRect Bounds => new(Location, Corner);
}
