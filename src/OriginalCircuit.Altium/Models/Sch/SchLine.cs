using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic line.
/// </summary>
public sealed class SchLine : ISchLine, ISchComponentChild
{
    /// <summary>A copy of the line with the same values, owned by no component.</summary>
    internal SchLine Clone() => (SchLine)MemberwiseClone();

    /// <summary>
    /// Creates a line with the properties Altium Designer gives a new one: a <see cref="SchLineWidth.Small"/> blue line,
    /// owned by no part (<see cref="OwnerPartId"/> -1) until it is added to a component.
    /// </summary>
    public SchLine()
    {
        Width = SchLineWidth.Small;
        Color = 0xFF0000;
        OwnerPartId = -1;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a line with no defaults, for a reader to fill in from a file.</summary>
    internal SchLine(Loaded _)
    {
    }

    /// <inheritdoc />
    public CoordPoint Start { get; set; }

    /// <inheritdoc />
    public CoordPoint End { get; set; }

    /// <summary>
    /// Line width, as Altium Designer offers it: Smallest, Small, Medium or Large.
    /// </summary>
    public SchLineWidth Width { get; set; }

    /// <summary>The width the line is drawn at (see <see cref="SchLineWidth"/>).</summary>
    Coord ISchLine.Width => AltiumLineWidthHelper.ToCoord(Width);

    /// <summary>
    /// Line color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <summary>
    /// Line style (0=Solid, 1=Dashed, 2=Dotted, 3=DashDot).
    /// </summary>
    public int LineStyle { get; set; }

    /// <inheritdoc />
    EdaColor ISchLine.Color => AltiumColorHelper.BgrToEdaColor(Color);

    /// <inheritdoc />
    LineStyle ISchLine.LineStyle => AltiumEnumHelper.ToEdaLineStyle(LineStyle);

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
    public CoordRect Bounds => new(Start, End);

    /// <summary>
    /// Creates a fluent builder for a new line.
    /// </summary>
    public static LineBuilder Create() => new();
}

/// <summary>
/// Fluent builder for creating schematic lines.
/// </summary>
public sealed class LineBuilder
{
    private readonly SchLine _line = new();

    internal LineBuilder() { }

    /// <summary>
    /// Sets the starting point.
    /// </summary>
    public LineBuilder From(Coord x, Coord y)
    {
        _line.Start = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the ending point.
    /// </summary>
    public LineBuilder To(Coord x, Coord y)
    {
        _line.End = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the line width.
    /// </summary>
    public LineBuilder Width(SchLineWidth width)
    {
        _line.Width = width;
        return this;
    }

    /// <summary>
    /// Sets the line color.
    /// </summary>
    public LineBuilder Color(int color)
    {
        _line.Color = color;
        return this;
    }

    /// <summary>
    /// Builds the line.
    /// </summary>
    public SchLine Build() => _line;

    /// <summary>Implicitly converts a <see cref="LineBuilder"/> to a <see cref="SchLine"/>.</summary>
    /// <param name="builder">The builder to convert.</param>
    public static implicit operator SchLine(LineBuilder builder) => builder.Build();
}
