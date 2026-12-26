using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Connectivity;

/// <summary>
/// Altium's "Net Identifier Scope" project option. It decides whether net labels are sheet-local
/// or global and how ports / sheet entries propagate connectivity across the hierarchy.
/// </summary>
/// <remarks>
/// The setting is the <c>HierarchyMode</c> key in the <c>[Design]</c> section of the <c>.PrjPcb</c>
/// file, Altium's <c>TFlattenMode</c>: 0 Automatic, 1 Flat, 2 Hierarchical, 3 Global, 4 Strict
/// Hierarchical. The values of this enum are the same. See
/// <see cref="OriginalCircuit.Altium.Connectivity.Internal.NetIdentifierScopeReader"/>.
/// </remarks>
public enum NetIdentifierScope
{
    /// <summary>
    /// Altium picks the behaviour automatically: if the design has sheet entries / ports the scope is
    /// hierarchical; otherwise net labels and ports behave globally. This is the Altium default.
    /// </summary>
    Automatic = 0,

    /// <summary>
    /// Flat: net labels are global across every sheet; ports are global too. Sheet symbols / sheet
    /// entries are ignored for connectivity. Suits single-tier flat multi-sheet designs.
    /// </summary>
    Flat = 1,

    /// <summary>
    /// Hierarchical: net labels are local to their sheet; connectivity crosses sheet boundaries only
    /// through matching ports ↔ sheet entries. Power ports are global by name, in every channel of a
    /// multi-channel design too.
    /// </summary>
    Hierarchical = 2,

    /// <summary>
    /// Global: net labels AND ports are global across the whole project, regardless of hierarchy.
    /// </summary>
    Global = 3,

    /// <summary>
    /// Strict Hierarchical: as <see cref="Hierarchical"/>, but power ports are local to their sheet (to
    /// each channel of a repeated sheet) and leave it only through ports ↔ sheet entries. Hidden pins'
    /// nets stay global, as in Altium.
    /// </summary>
    StrictHierarchical = 4,
}

/// <summary>
/// Tunables for the schematic connectivity solver (<see cref="SchematicNetlistBuilder"/> and
/// <see cref="ProjectNetlistBuilder"/>).
/// </summary>
public sealed class NetlistOptions
{
    /// <summary>
    /// The net-identifier scope governing cross-sheet naming and propagation. Defaults to
    /// <see cref="NetIdentifierScope.Automatic"/>. <see cref="ProjectNetlistBuilder"/> overrides this
    /// from the project's <c>[Design]</c> settings unless <see cref="ScopeIsExplicit"/> is set.
    /// </summary>
    public NetIdentifierScope Scope { get; set; } = NetIdentifierScope.Automatic;

    /// <summary>
    /// When <see langword="true"/>, <see cref="Scope"/> is honoured verbatim and the value read from the
    /// project file is ignored. Defaults to <see langword="false"/> (read from the project).
    /// </summary>
    public bool ScopeIsExplicit { get; set; }

    /// <summary>
    /// Coincidence tolerance. Two connection points are considered coincident when they are within this
    /// distance. <see cref="Coord.Zero"/> (the default) means exact integer equality, which matches
    /// real on-grid Altium files; raise it only to absorb off-grid imports.
    /// </summary>
    public Coord Tolerance { get; set; } = Coord.Zero;

    /// <summary>
    /// When <see langword="true"/> (the default), <see cref="ProjectNetlistBuilder"/> follows buses through ports
    /// and sheet entries and joins their members (<c>D0</c> to <c>D7</c> of <c>D[0..7]</c>): by name where both ends
    /// share the names, else in order. That includes the bus member each channel of a repeated sheet takes through a
    /// <c>Repeat(CS)</c> sheet entry, by the wire on that entry: a wire labelled <c>CS</c> for the bus <c>CS[0..3]</c>. As in
    /// Altium, a bus drawn onto the entry itself connects nothing, and is reported as
    /// <see cref="OriginalCircuit.Altium.Diagnostics.AltiumDiagnosticCode.BusOnRepeatSheetEntry"/>. Members on one sheet
    /// are joined by their net labels either way.
    /// </summary>
    public bool ExpandBuses { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/> (the default), harnesses are followed from their connectors along signal harnesses
    /// and, in a project, through ports and sheet entries, and the connector entries of one harness with the same text
    /// are joined.
    /// </summary>
    public bool ResolveHarnesses { get; set; } = true;

    /// <summary>
    /// When <see langword="true"/> (the default), directives (parameter sets / blankets) and per-net
    /// parameters are bound to the nets they apply to and surfaced as <see cref="NetIntent"/> objects.
    /// </summary>
    public bool ExtractIntents { get; set; } = true;

    /// <summary>A default options instance (all defaults).</summary>
    public static NetlistOptions Default { get; } = new();
}
