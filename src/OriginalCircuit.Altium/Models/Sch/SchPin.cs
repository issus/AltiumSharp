using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Pin electrical types.
/// </summary>
public enum PinElectricalType
{
    Input = 0,
    InputOutput = 1,
    Output = 2,
    OpenCollector = 3,
    Passive = 4,
    HiZ = 5,
    OpenEmitter = 6,
    Power = 7
}

/// <summary>
/// Represents a schematic pin.
/// </summary>
public sealed class SchPin : ISchPin, ISchComponentChild
{
    /// <summary>
    /// A copy of the pin, with its own function lists and copies of its own parameters, owned by no component. The
    /// copy gets its own <c>PinUniqueId</c> parameter id when it is written.
    /// </summary>
    internal SchPin Clone()
    {
        var copy = (SchPin)MemberwiseClone();
        copy.Functions = new List<string>(Functions);
        copy.SelectedFunctions = new List<string>(SelectedFunctions);
        copy.OwnedParameters = OwnedParameters.ConvertAll(p => p.Clone());
        copy._pinUniqueIdParameterId = null;
        copy.HiddenNetNameParameter = null;
        return copy;
    }

    /// <summary>
    /// Creates a pin with the properties Altium Designer gives a new one: a 300 mil passive pin showing its name and designator, owned by no part
    /// (<see cref="OwnerPartId"/> -1) until it is added to a component.
    /// </summary>
    public SchPin()
    {
        Length = Coord.FromMils(300);
        FormalType = 1;
        OwnerPartId = -1;
    }

    /// <summary>Creates a pin with no defaults, for a reader to fill in from a file.</summary>
    internal SchPin(Loaded _)
    {
    }

    /// <inheritdoc />
    public string? Name { get; set; }

    /// <inheritdoc />
    public string? Designator { get; set; }

    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <inheritdoc />
    public Coord Length { get; set; }

    /// <summary>
    /// Electrical type of the pin.
    /// </summary>
    public PinElectricalType ElectricalType { get; set; } = PinElectricalType.Passive;

    /// <summary>
    /// Orientation of the pin.
    /// </summary>
    public PinOrientation Orientation { get; set; } = PinOrientation.Right;

    /// <summary>
    /// Whether the pin name is visible.
    /// </summary>
    public bool ShowName { get; set; } = true;

    /// <summary>
    /// Whether the pin designator is visible.
    /// </summary>
    public bool ShowDesignator { get; set; } = true;

    /// <summary>
    /// Description of the pin.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Formal type of the pin.
    /// </summary>
    public int FormalType { get; set; }

    /// <summary>
    /// Symbol for the inner edge of the pin.
    /// </summary>
    public int SymbolInnerEdge { get; set; }

    /// <summary>
    /// Symbol for the outer edge of the pin.
    /// </summary>
    public int SymbolOuterEdge { get; set; }

    /// <summary>
    /// Symbol displayed inside the pin.
    /// </summary>
    public int SymbolInside { get; set; }

    /// <summary>
    /// Symbol displayed outside the pin.
    /// </summary>
    public int SymbolOutside { get; set; }

    /// <summary>
    /// Line width of pin symbols.
    /// </summary>
    public int SymbolLineWidth { get; set; }

    /// <summary>
    /// The pin's part swap id. Altium keeps it with <see cref="SwapIdSequence"/> in one field,
    /// <c>part|&amp;|partpin</c>.
    /// </summary>
    public string? SwapIdPart { get; set; }

    /// <summary>
    /// The pin's part-pin swap id: the text after the <c>|&amp;|</c> delimiter in Altium's swap part field. Empty for
    /// most pins. <see cref="SwapIdPartPin"/> is the same value.
    /// </summary>
    public string? SwapIdSequence { get; set; }

    /// <summary>
    /// Whether Altium's swap part field holds the <c>|&amp;|</c> delimiter even with no part-pin after it, as Altium
    /// writes it for a new pin (<c>|&amp;|</c>). False for a pin read without it: an empty field, or a part alone.
    /// </summary>
    internal bool HasSwapIdSeparator { get; set; } = true;

    /// <summary>
    /// The pin's propagation delay, in seconds (0 for none). A library keeps a nonzero delay beside the symbol's
    /// records, in its PinPropagationDelay stream.
    /// </summary>
    public double PinPropagationDelay { get; set; }

    /// <summary>
    /// The font of the designator text when <see cref="DesignatorFontMode"/> is custom: the 1-based id of a font in the
    /// library's or document's font table.
    /// </summary>
    public int DesignatorCustomFontId { get; set; }

    /// <summary>
    /// The font of the name text when <see cref="NameFontMode"/> is custom: the 1-based id of a font in the library's
    /// or document's font table.
    /// </summary>
    public int NameCustomFontId { get; set; }

    /// <summary>
    /// Pin width.
    /// </summary>
    public int Width { get; set; }

    /// <summary>
    /// Color value for this primitive.
    /// </summary>
    public int Color { get; set; }

    /// <summary>
    /// Area/background color (RGB).
    /// </summary>
    public int AreaColor { get; set; }

    /// <summary>
    /// Default value of the pin.
    /// </summary>
    public string? DefaultValue { get; set; }

    /// <summary>
    /// Whether the pin is hidden.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <inheritdoc />
    OriginalCircuit.Eda.Enums.PinElectricalType ISchPin.ElectricalType => AltiumEnumHelper.ToEdaPinElectricalType(ElectricalType);

    /// <summary>
    /// The colour of the designator text when <see cref="DesignatorFontMode"/> is custom.
    /// </summary>
    public int DesignatorCustomColor { get; set; }

    /// <summary>
    /// The designator's distance from the pin along it when <see cref="DesignatorPositionMode"/> is custom (Altium's
    /// horizontal margin).
    /// </summary>
    public Coord DesignatorCustomPositionMargin { get; set; }

    /// <summary>
    /// The designator's distance across the pin when <see cref="DesignatorPositionMode"/> is custom (Altium's vertical
    /// margin).
    /// </summary>
    public Coord DesignatorCustomPositionVerticalMargin { get; set; }

    /// <summary>
    /// What a custom designator orientation turns with (<see cref="DesignatorPositionMode"/> custom): 0 for the pin, 1
    /// for the component.
    /// </summary>
    public int DesignatorCustomPositionRotationAnchor { get; set; }

    /// <summary>
    /// The custom designator orientation (<see cref="DesignatorPositionMode"/> custom), in quarter turns: 0 for 0°, 1 for
    /// 90°, 2 for 180°, 3 for 270°.
    /// </summary>
    public int DesignatorCustomPositionRotationRelative { get; set; }

    /// <summary>
    /// Whether the designator uses the default font (0) or <see cref="DesignatorCustomFontId"/> and
    /// <see cref="DesignatorCustomColor"/> (1).
    /// </summary>
    public int DesignatorFontMode { get; set; }

    /// <summary>
    /// Whether the designator is placed by default (0) or by its custom margins and orientation (1).
    /// </summary>
    public int DesignatorPositionMode { get; set; }

    /// <summary>
    /// The colour of the name text when <see cref="NameFontMode"/> is custom.
    /// </summary>
    public int NameCustomColor { get; set; }

    /// <summary>
    /// The name's distance from the pin along it when <see cref="NamePositionMode"/> is custom (Altium's horizontal
    /// margin).
    /// </summary>
    public Coord NameCustomPositionMargin { get; set; }

    /// <summary>
    /// The name's distance across the pin when <see cref="NamePositionMode"/> is custom (Altium's vertical margin).
    /// </summary>
    public Coord NameCustomPositionVerticalMargin { get; set; }

    /// <summary>
    /// What a custom name orientation turns with (<see cref="NamePositionMode"/> custom): 0 for the pin, 1 for the
    /// component.
    /// </summary>
    public int NameCustomPositionRotationAnchor { get; set; }

    /// <summary>
    /// The custom name orientation (<see cref="NamePositionMode"/> custom), in quarter turns: 0 for 0°, 1 for 90°, 2
    /// for 180°, 3 for 270°.
    /// </summary>
    public int NameCustomPositionRotationRelative { get; set; }

    /// <summary>
    /// Whether the name uses the default font (0) or <see cref="NameCustomFontId"/> and <see cref="NameCustomColor"/>
    /// (1).
    /// </summary>
    public int NameFontMode { get; set; }

    /// <summary>
    /// Whether the name is placed by default (0) or by its custom margins and orientation (1).
    /// </summary>
    public int NamePositionMode { get; set; }

    /// <summary>
    /// The pin's pair swap id. A library keeps it beside the symbol's records, in its PinMiscData stream.
    /// </summary>
    public string? SwapIdPair { get; set; }

    /// <summary>
    /// The pin's part-pin swap id: the same value as <see cref="SwapIdSequence"/>.
    /// </summary>
    public string? SwapIdPartPin
    {
        get => SwapIdSequence;
        set => SwapIdSequence = value;
    }

    /// <summary>
    /// The pin's swap id (its pin swap group).
    /// </summary>
    public string? SwapIdPin { get; set; }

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
    /// The part of a multi-part component this pin belongs to, counted from 1. Part 0 ("part zero") holds pins
    /// shared by every part, such as power pins; -1 means the pin is not in a component yet.
    /// </summary>
    public int OwnerPartId { get; set; }

    /// <summary>
    /// The component display mode (view) this pin is drawn in: 0 for the normal view, 1 and up for the alternate
    /// views of a component whose <see cref="SchComponent.DisplayModeCount"/> is above 1.
    /// </summary>
    public int OwnerPartDisplayMode { get; set; }

    /// <summary>
    /// The pin's functions (Altium's "Functions" pin property): the roles a multi-function pin can take, such as
    /// <c>TC0_OCA</c> or <c>AC_AIN0</c> on a microcontroller port pin, in the order they are listed. Empty for a
    /// pin with none. A library keeps them beside the symbol's records, in its PinFunctionData stream; a schematic
    /// keeps them in the placed pin's own record.
    /// </summary>
    public List<string> Functions { get; set; } = new();

    /// <summary>
    /// The functions selected for the pin from <see cref="Functions"/>, in order. Empty for a pin with none. A library
    /// keeps them beside the symbol's records, in its PinFunctionData stream.
    /// </summary>
    public List<string> SelectedFunctions { get; set; } = new();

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
    /// The net a hidden power pin joins (Altium's "Connect To"), such as <c>GND</c>. A library stores it as a
    /// <c>HiddenNetName</c> parameter owned by the pin, read into and written from this property.
    /// </summary>
    public string? HiddenNetName { get; set; }

    /// <summary>The <c>HiddenNetName</c> parameter record a library holds for this pin, when it has one.</summary>
    internal SchParameter? HiddenNetNameParameter { get; set; }

    internal const string HiddenNetNameParameterName = "HiddenNetName";

    internal static bool IsHiddenNetNameParameter(SchParameter parameter) =>
        string.Equals(parameter.Name, HiddenNetNameParameterName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The pin's package length (the length of the connection from the die to the pad, for length matching). A library
    /// keeps a nonzero length beside the symbol's records, in its PinPackageLength stream.
    /// </summary>
    public Coord PinPackageLength { get; set; }

    /// <summary>
    /// Unique identifier for this primitive.
    /// </summary>
    public string? UniqueId { get; set; }

    /// <summary>
    /// The parameters a schematic document stores as owned by this placed pin, in record order: Altium Designer
    /// follows each placed pin with a hidden <c>PinUniqueId</c> parameter holding the pin's UniqueID.
    /// </summary>
    internal List<SchParameter> OwnedParameters { get; private set; } = new();

    private string? _pinUniqueIdParameterId;

    /// <summary>
    /// The UniqueID of the <c>PinUniqueId</c> parameter the writer adds after a pin placed in code, kept so it stays
    /// the same each time the document is saved.
    /// </summary>
    internal string PinUniqueIdParameterId => _pinUniqueIdParameterId ??= AltiumUniqueId.New();

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            var endPoint = Orientation switch
            {
                PinOrientation.Right => new CoordPoint(Location.X + Length, Location.Y),
                PinOrientation.Left => new CoordPoint(Location.X - Length, Location.Y),
                PinOrientation.Up => new CoordPoint(Location.X, Location.Y + Length),
                PinOrientation.Down => new CoordPoint(Location.X, Location.Y - Length),
                _ => Location
            };
            return new CoordRect(Location, endPoint);
        }
    }

    /// <summary>
    /// Creates a fluent builder for a new pin.
    /// </summary>
    public static PinBuilder Create(string? designator = null) => new(designator);
}

/// <summary>
/// Fluent builder for creating schematic pins.
/// </summary>
public sealed class PinBuilder
{
    private readonly SchPin _pin = new();

    internal PinBuilder(string? designator)
    {
        _pin.Designator = designator;
    }

    /// <summary>
    /// Sets the pin name.
    /// </summary>
    public PinBuilder WithName(string name)
    {
        _pin.Name = name;
        return this;
    }

    /// <summary>
    /// Sets the pin location.
    /// </summary>
    public PinBuilder At(Coord x, Coord y)
    {
        _pin.Location = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the pin length.
    /// </summary>
    public PinBuilder Length(Coord length)
    {
        _pin.Length = length;
        return this;
    }

    /// <summary>
    /// Sets the electrical type.
    /// </summary>
    public PinBuilder Electrical(PinElectricalType type)
    {
        _pin.ElectricalType = type;
        return this;
    }

    /// <summary>
    /// Sets the orientation.
    /// </summary>
    public PinBuilder Orient(PinOrientation orientation)
    {
        _pin.Orientation = orientation;
        return this;
    }

    /// <summary>
    /// Hides the pin name.
    /// </summary>
    public PinBuilder HideName()
    {
        _pin.ShowName = false;
        return this;
    }

    /// <summary>
    /// Hides the pin designator.
    /// </summary>
    public PinBuilder HideDesignator()
    {
        _pin.ShowDesignator = false;
        return this;
    }

    /// <summary>
    /// Builds the pin.
    /// </summary>
    public SchPin Build() => _pin;

    /// <summary>Implicitly converts a <see cref="PinBuilder"/> to a <see cref="SchPin"/>.</summary>
    /// <param name="builder">The builder to convert.</param>
    public static implicit operator SchPin(PinBuilder builder) => builder.Build();
}
