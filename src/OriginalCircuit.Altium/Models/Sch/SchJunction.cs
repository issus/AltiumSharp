using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic junction (connection point for wires).
/// </summary>
public sealed class SchJunction : ISchJunction, ISchComponentChild
{
    /// <summary>A copy of the junction with the same values, owned by no component.</summary>
    internal SchJunction Clone() => (SchJunction)MemberwiseClone();

    /// <summary>
    /// Creates a junction with the colour Altium Designer gives one on a sheet (dark red), owned by no part
    /// (<see cref="OwnerPartId"/> -1). Altium gives a junction no UniqueID.
    /// </summary>
    public SchJunction()
    {
        Color = 128;
    }

    /// <summary>Creates a junction with no defaults, for a reader to fill in from a file.</summary>
    internal SchJunction(Loaded _)
    {
    }

    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <summary>
    /// Junction size (radius or diameter depending on style).
    /// </summary>
    public Coord Size { get; set; } = Coord.FromMils(25);

    /// <summary>
    /// Junction color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <inheritdoc />
    EdaColor ISchJunction.Color => AltiumColorHelper.BgrToEdaColor(Color);

    /// <summary>
    /// Whether the junction is locked.
    /// </summary>
    public bool Locked { get; set; }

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
            var halfSize = Size / 2;
            return new CoordRect(
                new CoordPoint(Location.X - halfSize, Location.Y - halfSize),
                new CoordPoint(Location.X + halfSize, Location.Y + halfSize));
        }
    }

    /// <summary>
    /// Creates a fluent builder for a new junction.
    /// </summary>
    public static JunctionBuilder Create() => new();
}

/// <summary>
/// Fluent builder for creating schematic junctions.
/// </summary>
public sealed class JunctionBuilder
{
    private readonly SchJunction _junction = new();

    internal JunctionBuilder() { }

    /// <summary>
    /// Sets the junction location.
    /// </summary>
    public JunctionBuilder At(Coord x, Coord y)
    {
        _junction.Location = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the junction size.
    /// </summary>
    public JunctionBuilder Size(Coord size)
    {
        _junction.Size = size;
        return this;
    }

    /// <summary>
    /// Sets the junction color.
    /// </summary>
    public JunctionBuilder Color(int color)
    {
        _junction.Color = color;
        return this;
    }

    /// <summary>
    /// Builds the junction.
    /// </summary>
    public SchJunction Build() => _junction;

    /// <summary>Implicitly converts a <see cref="JunctionBuilder"/> to a <see cref="SchJunction"/>.</summary>
    /// <param name="builder">The builder to convert.</param>
    public static implicit operator SchJunction(JunctionBuilder builder) => builder.Build();
}
