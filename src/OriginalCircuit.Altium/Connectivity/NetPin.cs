using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Models.Nets;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Connectivity;

/// <summary>
/// One component pin participating in connectivity: the physical terminal identified by its component
/// reference designator and pin designator, together with its electrical type and absolute location.
/// </summary>
public sealed class NetPin : INetPin, IEquatable<NetPin>
{
    internal NetPin(
        string componentDesignator,
        string pinDesignator,
        string? pinName,
        Models.Sch.PinElectricalType electricalType,
        CoordPoint location,
        int ownerPartId,
        bool isHidden,
        SchPin pin,
        SchComponent component,
        int sheetInstanceId = 0)
    {
        ComponentDesignator = componentDesignator;
        PhysicalDesignator = componentDesignator;
        PinDesignator = pinDesignator;
        PinName = pinName;
        ElectricalType = electricalType;
        Location = location;
        OwnerPartId = ownerPartId;
        IsHidden = isHidden;
        Pin = pin;
        Component = component;
        SheetInstanceId = sheetInstanceId;
    }

    /// <summary>The owning component's reference designator (e.g. <c>"U1"</c>).</summary>
    public string ComponentDesignator { get; }

    /// <summary>
    /// The component's designator on the board: in a sheet used more than once (a multi-channel design)
    /// its physical designator, such as <c>IC5_SPI_SHIFT</c> (see <c>ProjectHierarchy.DesignatorFormat</c>);
    /// otherwise <see cref="ComponentDesignator"/>. Filled by <see cref="ProjectNetlistBuilder"/>.
    /// </summary>
    public string PhysicalDesignator { get; internal set; }

    /// <summary>
    /// The instance path of the pin's component, such as <c>\TUJYNILL\UJNMFYQH</c>: what a board
    /// component's <c>SourceUniqueId</c> holds, so it finds the part on the board even when the board shows
    /// logical designators. For a component drawn as several parts it is this part's own, where the board
    /// has <c>PhysicalComponent.BoardUniqueIdPath</c>. Filled by <see cref="ProjectNetlistBuilder"/>; <c>null</c> in a single-sheet netlist.
    /// </summary>
    public string? UniqueIdPath { get; internal set; }

    /// <summary><see cref="PhysicalDesignator"/>.<see cref="PinDesignator"/>, e.g. <c>"IC5_SPI_SHIFT.3"</c>: the pad on the board.</summary>
    public string PhysicalKey => $"{PhysicalDesignator}.{PinDesignator}";

    /// <summary>The pin designator / number within the component (e.g. <c>"3"</c>, <c>"A7"</c>).</summary>
    public string PinDesignator { get; }

    /// <summary>The pin name / function (e.g. <c>"VCC"</c>, <c>"GPIO0"</c>), when present.</summary>
    public string? PinName { get; }

    /// <summary>The pin's electrical type (input, output, power, passive, …).</summary>
    public Models.Sch.PinElectricalType ElectricalType { get; }

    /// <summary>The pin's absolute electrical connection point (the pin tip), in sheet coordinates.</summary>
    public CoordPoint Location { get; }

    /// <summary>The part id (unit) this pin belongs to within a multi-part component (1-based).</summary>
    public int OwnerPartId { get; }

    /// <summary>
    /// The sheet-instance id this pin belongs to. For a multi-channel design the same component
    /// designator appears on several channel instances; this distinguishes them. 0 for a single sheet.
    /// </summary>
    public int SheetInstanceId { get; }

    /// <summary>
    /// The drawn piece of its net the pin is on: pins with the same number are joined by wires on their sheet
    /// instance, or touch; pins of a net with different ones are joined by name alone (net labels, power ports,
    /// ports, sheet entries, harnesses or buses). Pins drawn together usually belong together on the board.
    /// </summary>
    public int WireGroup { get; internal set; }

    /// <summary>
    /// The active No ERC marker placed on the pin's tip, or <c>null</c>. A marked pin is meant to be left
    /// as it is: leave it out of unconnected-pin and single-pin-net findings.
    /// </summary>
    public SchNoErc? NoErc { get; internal init; }

    /// <summary>Whether an active No ERC marker sits on the pin's tip (<see cref="NoErc"/>).</summary>
    public bool HasNoErc => NoErc is not null;

    /// <summary>Whether the pin is hidden (e.g. an implicit power pin).</summary>
    public bool IsHidden { get; }

    /// <summary>The underlying schematic pin primitive, for traceability.</summary>
    public SchPin Pin { get; }

    /// <summary>The owning schematic component, for traceability.</summary>
    public SchComponent Component { get; }

    /// <summary>
    /// A stable identifier of the form <c>Designator.Pin</c> (e.g. <c>"U1.3"</c>). For multi-part
    /// components this is the package-level key (the part letter is not included).
    /// </summary>
    public string Key => $"{ComponentDesignator}.{PinDesignator}";

    string INetPin.Designator => PhysicalDesignator;

    OriginalCircuit.Eda.Enums.PinElectricalType INetPin.ElectricalType => ((OriginalCircuit.Eda.Models.Sch.ISchPin)Pin).ElectricalType;

    // The path the board has for the pin's component, which for one of several parts is not the part's own.
    internal string? BoardUniqueIdPath { get; set; }

    IReadOnlyList<string> INetPin.SchematicPath =>
        (BoardUniqueIdPath ?? UniqueIdPath)?.Split('\\', StringSplitOptions.RemoveEmptyEntries) ?? [];

    int INetPin.Sheet => SheetInstanceId;

    bool INetPin.IsMarkedNoConnect => HasNoErc;

    /// <inheritdoc />
    public override string ToString() => Key;

    /// <inheritdoc />
    public bool Equals(NetPin? other) =>
        other is not null
        && ReferenceEquals(Pin, other.Pin)
        && string.Equals(ComponentDesignator, other.ComponentDesignator, StringComparison.OrdinalIgnoreCase)
        && string.Equals(PinDesignator, other.PinDesignator, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as NetPin);

    /// <inheritdoc />
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Pin);
}
