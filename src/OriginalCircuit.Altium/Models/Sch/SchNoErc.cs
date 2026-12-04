using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic No-ERC (No Electrical Rule Check) marker.
/// Suppresses ERC violations at a specific location.
/// </summary>
public sealed class SchNoErc : ISchNoConnect
{
    /// <summary>
    /// Creates a No-ERC marker with the properties Altium Designer gives one placed on a sheet: a thin cross turned
    /// 90 degrees, in the directive colour (red), active and suppressing every violation, with a fresh UniqueID, owned by no
    /// part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchNoErc()
    {
        Orientation = 1;
        Color = 0x0000FF;
        SuppressAll = true;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a No-ERC marker with no defaults, for a reader to fill in from a file.</summary>
    internal SchNoErc(Loaded _)
    {
    }

    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <summary>
    /// Marker orientation (0=0, 1=90, 2=180, 3=270 degrees).
    /// </summary>
    public int Orientation { get; set; }

    /// <summary>
    /// Marker color as packed BGR integer.
    /// </summary>
    public int Color { get; set; }

    /// <inheritdoc />
    EdaColor ISchNoConnect.Color => AltiumColorHelper.BgrToEdaColor(Color);

    /// <summary>
    /// Whether the marker is active.
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The symbol drawn (0=Thin Cross, 1=Thick Cross, 2=Small Cross, 3=Checkbox, 4=Triangle). Altium stores it by
    /// name.
    /// </summary>
    public int Symbol { get; set; }

    /// <summary>
    /// Area/background color (RGB). Not one Altium Designer stores for a No-ERC marker: kept for one read with it.
    /// </summary>
    public int AreaColor { get; set; }

    /// <summary>
    /// Whether every violation is suppressed at this location. When false, only the kinds in
    /// <see cref="ErrorKindSetToSuppress"/> and the pairs in <see cref="ConnectionPairsToSuppress"/> are.
    /// </summary>
    public bool SuppressAll { get; set; }

    /// <summary>
    /// The violation kinds suppressed when <see cref="SuppressAll"/> is false: Altium's names for them, separated by
    /// commas.
    /// </summary>
    public string? ErrorKindSetToSuppress { get; set; }

    /// <summary>
    /// The connection-matrix pairs suppressed when <see cref="SuppressAll"/> is false, in the form Altium stores them.
    /// </summary>
    public string? ConnectionPairsToSuppress { get; set; }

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
    public CoordRect Bounds
    {
        get
        {
            var size = Coord.FromMils(20);
            return new CoordRect(
                new CoordPoint(Location.X - size, Location.Y - size),
                new CoordPoint(Location.X + size, Location.Y + size));
        }
    }
}
