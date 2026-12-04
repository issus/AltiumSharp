using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic port (sheet-level connection point).
/// Ports connect nets between sheets in a hierarchical design.
/// </summary>
public sealed class SchPort : ISchPort
{
    /// <summary>
    /// Creates a port with the properties Altium Designer gives one placed on a sheet: named "Port", 100 mil high,
    /// sized to fit its name, text aligned left, dark red outline and text on a light yellow fill, the name in the
    /// document's first font and shown, with a fresh UniqueID, owned by no part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchPort()
    {
        Name = "Port";
        Alignment = 1;
        Width = DefaultWidth;
        Height = Coord.FromMils(100);
        AutoSize = true;
        ShowNetName = true;
        FontId = 1;
        Color = 128;
        AreaColor = 0x80FFFF;
        TextColor = 128;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a port with no defaults, for a reader to fill in from a file.</summary>
    internal SchPort(Loaded _)
    {
    }

    /// <summary>The width Altium Designer gives a new port before it is sized to its name.</summary>
    internal static Coord DefaultWidth => Coord.FromMils(500);

    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <inheritdoc />
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// I/O type (0=Unspecified, 1=Output, 2=Input, 3=Bidirectional), which sets which ends of the port are drawn as
    /// arrows.
    /// </summary>
    public int IoType { get; set; }

    /// <summary>
    /// Arrow style (0=None, 1=Left, 2=Right, 3=Left &amp; Right, 4=None vertical, 5=Top, 6=Bottom, 7=Top &amp; Bottom).
    /// Altium Designer keeps only whether a port is horizontal (0) or vertical (4) when it opens a sheet: the arrows
    /// it draws come from <see cref="IoType"/>.
    /// </summary>
    public int Style { get; set; }

    /// <summary>
    /// Alignment of the name within the port (0=Center, 1=Left, 2=Right).
    /// </summary>
    public int Alignment { get; set; }

    /// <summary>
    /// Port width in internal units.
    /// </summary>
    public Coord Width { get; set; }

    /// <summary>
    /// Port height in internal units.
    /// </summary>
    public Coord Height { get; set; }

    /// <summary>
    /// Border width (0=Smallest, 1=Small, 2=Medium, 3=Large).
    /// </summary>
    public int BorderWidth { get; set; }

    /// <summary>
    /// Whether the port auto-sizes to fit text.
    /// </summary>
    public bool AutoSize { get; set; }

    /// <summary>
    /// Which end is connected (0=None, 1=Left, 2=Right). Not one Altium Designer stores: kept for a port read with it.
    /// </summary>
    public int ConnectedEnd { get; set; }

    /// <summary>
    /// Cross-reference string. Not one Altium Designer stores: kept for a port read with it.
    /// </summary>
    public string? CrossReference { get; set; }

    /// <summary>
    /// Whether the port's name is shown. Altium stores the opposite, as <c>PortNameIsHidden</c>.
    /// </summary>
    public bool ShowNetName { get; set; }

    /// <summary>
    /// Harness type string.
    /// </summary>
    public string? HarnessType { get; set; }

    /// <summary>
    /// Harness color (RGB). Not one Altium Designer stores for a port: kept for a port read with it.
    /// </summary>
    public int HarnessColor { get; set; }

    /// <summary>
    /// Whether the port uses a custom style. Not one Altium Designer stores for a port: kept for a port read with it.
    /// </summary>
    public bool IsCustomStyle { get; set; }

    /// <summary>
    /// Font ID reference.
    /// </summary>
    public int FontId { get; set; }

    /// <summary>
    /// Port border/line color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <summary>
    /// Fill/area color (RGB).
    /// </summary>
    public int AreaColor { get; set; }

    /// <summary>
    /// Text color (RGB).
    /// </summary>
    public int TextColor { get; set; }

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
            return new CoordRect(
                Location,
                new CoordPoint(Location.X + Width, Location.Y + Height));
        }
    }
}
