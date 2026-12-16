using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic arc primitive.
/// </summary>
public sealed class SchArc : ISchArc, ISchComponentChild
{
    /// <summary>A copy of the arc with the same values, owned by no component.</summary>
    internal SchArc Clone() => (SchArc)MemberwiseClone();

    /// <summary>
    /// Creates an arc with the properties Altium Designer gives a new one: a small blue arc from 30° to 330°, owned by no part
    /// (<see cref="OwnerPartId"/> -1) until it is added to a component.
    /// </summary>
    public SchArc()
    {
        LineWidth = 1;
        StartAngle = 30;
        EndAngle = 330;
        Color = 0xFF0000;
        OwnerPartId = -1;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates an arc with no defaults, for a reader to fill in from a file.</summary>
    internal SchArc(Loaded _)
    {
    }

    /// <inheritdoc />
    public CoordPoint Center { get; set; }

    /// <inheritdoc />
    public Coord Radius { get; set; }

    /// <summary>
    /// Starting angle in degrees (0-360).
    /// </summary>
    public double StartAngle { get; set; }

    /// <summary>
    /// Ending angle in degrees (0-360).
    /// </summary>
    public double EndAngle { get; set; }

    /// <summary>
    /// Line width (0=Smallest, 1=Small, 2=Medium, 3=Large; see <see cref="SchLineWidth"/>).
    /// </summary>
    public int LineWidth { get; set; }

    /// <summary>
    /// Arc color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <inheritdoc />
    EdaColor ISchArc.Color => AltiumColorHelper.BgrToEdaColor(Color);

    /// <inheritdoc />
    Coord ISchArc.LineWidth => AltiumLineWidthHelper.IndexToCoord(LineWidth);

    /// <summary>
    /// Fill/area color value.
    /// </summary>
    public int AreaColor { get; set; }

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
    /// Part ID of the owning component (for multi-part components).
    /// </summary>
    public int OwnerPartId { get; set; }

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
    public CoordRect Bounds =>
        ArcGeometry.Bounds(Center, Radius, StartAngle, EndAngle, AltiumLineWidthHelper.IndexToCoord(LineWidth) / 2);

    /// <summary>
    /// Creates a fluent builder for a new arc.
    /// </summary>
    public static ArcBuilder Create() => new();
}

/// <summary>
/// Fluent builder for creating schematic arcs.
/// </summary>
public sealed class ArcBuilder
{
    private readonly SchArc _arc = new();

    internal ArcBuilder() { }

    /// <summary>
    /// Sets the arc center point.
    /// </summary>
    public ArcBuilder At(Coord x, Coord y)
    {
        _arc.Center = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the arc radius.
    /// </summary>
    public ArcBuilder Radius(Coord radius)
    {
        _arc.Radius = radius;
        return this;
    }

    /// <summary>
    /// Sets the starting angle in degrees.
    /// </summary>
    public ArcBuilder StartAngle(double degrees)
    {
        _arc.StartAngle = degrees;
        return this;
    }

    /// <summary>
    /// Sets the ending angle in degrees.
    /// </summary>
    public ArcBuilder EndAngle(double degrees)
    {
        _arc.EndAngle = degrees;
        return this;
    }

    /// <summary>
    /// Sets the angle range (convenience method for start and end).
    /// </summary>
    public ArcBuilder Angles(double startDegrees, double endDegrees)
    {
        _arc.StartAngle = startDegrees;
        _arc.EndAngle = endDegrees;
        return this;
    }

    /// <summary>
    /// Sets the line width.
    /// </summary>
    public ArcBuilder LineWidth(int width)
    {
        _arc.LineWidth = width;
        return this;
    }

    /// <summary>
    /// Sets the arc color.
    /// </summary>
    public ArcBuilder Color(int color)
    {
        _arc.Color = color;
        return this;
    }

    /// <summary>
    /// Builds the arc.
    /// </summary>
    public SchArc Build() => _arc;

    /// <summary>Implicitly converts a <see cref="ArcBuilder"/> to a <see cref="SchArc"/>.</summary>
    /// <param name="builder">The builder to convert.</param>
    public static implicit operator SchArc(ArcBuilder builder) => builder.Build();
}
