using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Which parts of a schematic parameter cannot be edited, as Altium Designer's <c>ReadOnlyState</c> holds it: one bit
/// for the name, one for the value.
/// </summary>
public enum SchParameterReadOnlyState
{
    /// <summary>Both can be edited (value 0).</summary>
    None = 0,
    /// <summary>The name is read-only (value 1), as for a component's designator.</summary>
    Name = 1,
    /// <summary>The value is read-only (value 2).</summary>
    Value = 2,
    /// <summary>The name and the value are read-only (value 3).</summary>
    NameAndValue = 3
}

/// <summary>
/// Represents a schematic parameter (key-value annotation).
/// </summary>
public sealed class SchParameter : ISchParameter, ISchComponentChild
{
    /// <summary>A copy of the parameter with the same values, owned by no component.</summary>
    internal SchParameter Clone() => (SchParameter)MemberwiseClone();

    /// <summary>
    /// Creates a parameter with the properties Altium Designer gives a new one: a hidden navy parameter in font 1, as Altium adds one to a component, owned by no part
    /// (<see cref="OwnerPartId"/> -1) until it is added to a component.
    /// </summary>
    public SchParameter()
    {
        Color = 8388608;
        FontId = 1;
        IsVisible = false;
        OwnerPartId = -1;
        AutoPosition = true;
        AllowDatabaseSynchronize = true;
        AllowLibrarySynchronize = true;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a parameter with no defaults, for a reader to fill in from a file.</summary>
    internal SchParameter(Loaded _)
    {
    }

    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <inheritdoc />
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// Text orientation (0=horizontal, 1=90 degrees, 2=180, 3=270).
    /// </summary>
    public int Orientation { get; set; }

    /// <summary>
    /// Text justification.
    /// </summary>
    public TextJustification Justification { get; set; } = TextJustification.BottomLeft;

    /// <summary>
    /// Font ID reference.
    /// </summary>
    public int FontId { get; set; }

    /// <summary>
    /// Parameter color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <inheritdoc />
    EdaColor ISchParameter.Color => AltiumColorHelper.BgrToEdaColor(Color);

    /// <summary>
    /// Whether the parameter is visible.
    /// </summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>
    /// Whether the parameter name is hidden (only value shown).
    /// </summary>
    public bool HideName { get; set; }

    /// <summary>
    /// Parameter type (0=String, 1=Boolean, 2=Integer, 3=Float).
    /// </summary>
    public int ParamType { get; set; }

    /// <summary>
    /// Whether the parameter name is shown along with the value.
    /// </summary>
    public bool ShowName { get; set; }

    /// <summary>
    /// Whether the parameter text is mirrored.
    /// </summary>
    public bool IsMirrored { get; set; }

    /// <summary>
    /// Which parts of the parameter cannot be edited.
    /// </summary>
    public SchParameterReadOnlyState ReadOnlyState { get; set; }

    /// <summary>
    /// Whether any part of the parameter is read-only (<see cref="ReadOnlyState"/> is not
    /// <see cref="SchParameterReadOnlyState.None"/>). Setting it makes the name read-only, or clears both.
    /// </summary>
    public bool IsReadOnly
    {
        get => ReadOnlyState != SchParameterReadOnlyState.None;
        set => ReadOnlyState = value ? SchParameterReadOnlyState.Name : SchParameterReadOnlyState.None;
    }

    /// <summary>
    /// Parameter description text.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Area/background color (RGB).
    /// </summary>
    public int AreaColor { get; set; }

    /// <summary>
    /// Whether Altium Designer places the parameter's text itself when its component is moved or rotated: true unless
    /// set. Altium stores false as <c>NotAutoPosition</c> (<c>OverrideNotAutoPosition</c> for a designator).
    /// </summary>
    public bool AutoPosition { get; set; }

    /// <summary>
    /// Whether the parameter holds an image.
    /// </summary>
    public bool IsImageParameter { get; set; }

    /// <summary>
    /// Whether this parameter is configurable in variants.
    /// </summary>
    public bool IsConfigurable { get; set; }

    /// <summary>
    /// Whether this parameter is a design rule.
    /// </summary>
    public bool IsRule { get; set; }

    /// <summary>
    /// Whether this is a system parameter.
    /// </summary>
    public bool IsSystemParameter { get; set; }

    /// <summary>
    /// Horizontal text anchor position.
    /// </summary>
    public int TextHorzAnchor { get; set; }

    /// <summary>
    /// Vertical text anchor position.
    /// </summary>
    public int TextVertAnchor { get; set; }

    /// <summary>
    /// Index of the owning record in the schematic hierarchy.
    /// </summary>
    public int OwnerIndex { get; set; }

    /// <summary>
    /// In a library component, the child record (such as a pin) that owns this parameter, linked when read so the
    /// writer can give <see cref="OwnerIndex"/> the owner's record number as written.
    /// </summary>
    internal object? OwnerRecord { get; set; }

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

    /// <summary>
    /// Whether the Text value was stored with the %UTF8% prefix in the original file.
    /// When true, the writer emits "%UTF8%Text" instead of "Text" as the parameter key.
    /// </summary>
    public bool TextIsUtf8 { get; set; }

    /// <summary>
    /// Whether the parameter is updated from a database: true unless set. Altium stores false as
    /// <c>NotAllowDatabaseSynchronize</c>.
    /// </summary>
    public bool AllowDatabaseSynchronize { get; set; }

    /// <summary>
    /// Whether the parameter is updated from its library: true unless set. Altium stores false as
    /// <c>NotAllowLibrarySynchronize</c>.
    /// </summary>
    public bool AllowLibrarySynchronize { get; set; }

    /// <summary>
    /// Whether the parameter's name is read-only: the name bit of <see cref="ReadOnlyState"/>.
    /// </summary>
    public bool NameIsReadOnly
    {
        get => (ReadOnlyState & SchParameterReadOnlyState.Name) != 0;
        set => ReadOnlyState = value ? ReadOnlyState | SchParameterReadOnlyState.Name : ReadOnlyState & ~SchParameterReadOnlyState.Name;
    }

    /// <summary>
    /// Physical designator string (Designator specific).
    /// </summary>
    public string? PhysicalDesignator { get; set; }

    /// <summary>
    /// Whether the parameter's value is read-only: the value bit of <see cref="ReadOnlyState"/>.
    /// </summary>
    public bool ValueIsReadOnly
    {
        get => (ReadOnlyState & SchParameterReadOnlyState.Value) != 0;
        set => ReadOnlyState = value ? ReadOnlyState | SchParameterReadOnlyState.Value : ReadOnlyState & ~SchParameterReadOnlyState.Value;
    }

    /// <summary>
    /// Variant option (Designator specific).
    /// </summary>
    public string? VariantOption { get; set; }

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            // Approximate bounds based on text length
            var text = HideName ? Value : $"{Name}={Value}";
            var approxWidth = Coord.FromMils(text.Length * 50);
            var approxHeight = Coord.FromMils(80);
            return new CoordRect(Location, new CoordPoint(Location.X + approxWidth, Location.Y + approxHeight));
        }
    }

    /// <summary>
    /// Creates a fluent builder for a new parameter.
    /// </summary>
    public static ParameterBuilder Create(string name) => new(name);
}

/// <summary>
/// Fluent builder for creating schematic parameters.
/// </summary>
public sealed class ParameterBuilder
{
    private readonly SchParameter _param = new();

    internal ParameterBuilder(string name)
    {
        _param.Name = name;
    }

    /// <summary>
    /// Sets the parameter location.
    /// </summary>
    public ParameterBuilder At(Coord x, Coord y)
    {
        _param.Location = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the parameter value.
    /// </summary>
    public ParameterBuilder WithValue(string value)
    {
        _param.Value = value;
        return this;
    }

    /// <summary>
    /// Sets the text orientation.
    /// </summary>
    public ParameterBuilder Orientation(int orientation)
    {
        _param.Orientation = orientation;
        return this;
    }

    /// <summary>
    /// Sets the text justification.
    /// </summary>
    public ParameterBuilder Justify(TextJustification justification)
    {
        _param.Justification = justification;
        return this;
    }

    /// <summary>
    /// Sets the font ID.
    /// </summary>
    public ParameterBuilder Font(int fontId)
    {
        _param.FontId = fontId;
        return this;
    }

    /// <summary>
    /// Sets the parameter color.
    /// </summary>
    public ParameterBuilder Color(int color)
    {
        _param.Color = color;
        return this;
    }

    /// <summary>
    /// Sets whether the parameter is visible.
    /// </summary>
    public ParameterBuilder Visible(bool visible = true)
    {
        _param.IsVisible = visible;
        return this;
    }

    /// <summary>
    /// Sets whether to hide the parameter name.
    /// </summary>
    public ParameterBuilder HideName(bool hide = true)
    {
        _param.HideName = hide;
        return this;
    }

    /// <summary>
    /// Sets whether the parameter is read-only.
    /// </summary>
    public ParameterBuilder ReadOnly(bool readOnly = true)
    {
        _param.IsReadOnly = readOnly;
        return this;
    }

    /// <summary>
    /// Builds the parameter.
    /// </summary>
    public SchParameter Build() => _param;

    /// <summary>Implicitly converts a <see cref="ParameterBuilder"/> to a <see cref="SchParameter"/>.</summary>
    /// <param name="builder">The builder to convert.</param>
    public static implicit operator SchParameter(ParameterBuilder builder) => builder.Build();
}
