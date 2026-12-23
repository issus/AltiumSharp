using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Nets;

namespace OriginalCircuit.Altium.Connectivity;

/// <summary>How a net acquired its identity / scope.</summary>
public enum NetScope
{
    /// <summary>A net confined to one sheet, named by a local net label or auto-named.</summary>
    LocalSheet,

    /// <summary>A net that crosses a sheet boundary via a port ↔ sheet-entry match.</summary>
    CrossSheetPort,

    /// <summary>A net named by a net label that is global in the active scope.</summary>
    GlobalLabel,

    /// <summary>A power net (named by a power object / hidden power pin), global by name.</summary>
    Power,

    /// <summary>A net carried inside a harness bundle.</summary>
    Harness,

    /// <summary>A net with an automatically-generated name (no explicit identifier).</summary>
    Auto,
}

/// <summary>
/// One reconstructed net: a set of electrically-common pins, the primitives that joined them, the
/// directives that apply to it, and its name / scope.
/// </summary>
public sealed class SchematicNet : INet
{
    private readonly List<NetPin> _pins;
    private readonly List<object> _sourcePrimitives;
    private readonly List<NetIntent> _intents;

    internal SchematicNet(
        string name,
        NetScope scope,
        bool isNamedExplicitly,
        List<NetPin> pins,
        List<object> sourcePrimitives,
        List<NetIntent> intents,
        IReadOnlyList<int>? sheetInstanceIds = null)
    {
        Name = name;
        PhysicalName = name;
        SheetInstanceIds = sheetInstanceIds ?? Array.Empty<int>();
        Scope = scope;
        IsNamedExplicitly = isNamedExplicitly;
        _pins = pins;
        _sourcePrimitives = sourcePrimitives;
        _intents = intents;
        BoardNaming = scope switch
        {
            NetScope.Auto => NetNaming.None,
            NetScope.Power => NetNaming.PowerSymbol,
            NetScope.CrossSheetPort => NetNaming.Port,
            NetScope.Harness => NetNaming.Bundle,
            _ => NetNaming.Label,
        };
    }

    /// <summary>The net name (explicit identifier, or a stable auto-generated name).</summary>
    public string Name { get; internal set; }

    /// <summary>
    /// The net's name on the board, as Altium names it when it compiles the project, following the project's
    /// net-naming options (Project Options » Options):
    /// <list type="bullet">
    /// <item>The name comes from a net label or harness member (<c>Bundle.Member</c>), then a power port, then a
    /// port or sheet entry when those may name nets; power ports come first when they take priority, and the
    /// highest sheet's name wins when higher-level names take priority.</item>
    /// <item>A name from a repeated sheet takes the channel's room name (<c>MISO_3V3</c> in the <c>SPI_SHIFT</c>
    /// channel is <c>MISO_3V3_SPI_SHIFT</c>). With sheet numbers appended to local nets, a name from a sheet the
    /// net does not leave takes the sheet's <c>SheetNumber</c> (<c>FB_11</c>). Either goes before a pair's
    /// <c>_P</c> or <c>_N</c> (<c>ADC0_26_N</c>).</item>
    /// <item>A net nothing names is named after the physical designator of its lowest pin
    /// (<c>NetC14_SPI_SHIFT_2</c>), on the highest sheet when higher-level names take priority.</item>
    /// </list>
    /// So it can differ from <see cref="Name"/>, the name used to find nets in the schematic. Filled by
    /// <see cref="ProjectNetlistBuilder"/>; a single-sheet netlist keeps the name.
    /// </summary>
    public string PhysicalName { get; internal set; }

    /// <summary>
    /// The sheet instances the net's wires, labels, ports and pins are on (a sheet entry with nothing
    /// wired to it on the parent sheet does not count): indexes into
    /// <see cref="ProjectNetlist.Sheets"/> (and <c>ProjectHierarchy.Sheets</c>); one sheet for a sheet's own netlist.
    /// </summary>
    public IReadOnlyList<int> SheetInstanceIds { get; }

    // What gives PhysicalName: it can differ from Scope, which is about Name.
    internal NetNaming BoardNaming { get; set; }

    string INet.Name => PhysicalName;

    string INet.SchematicName => Name;

    NetNaming INet.Naming => BoardNaming;

    bool INet.HasPowerSymbol =>
        _sourcePrimitives.Any(p => p is SchPowerObject or SchPin { IsHidden: true, HiddenNetName.Length: > 0 });

    IReadOnlyList<INetPin> INet.Pins => _pins;

    IReadOnlyList<int> INet.Sheets => SheetInstanceIds;

    IReadOnlyList<INetDirective> INet.Directives => _intents;

    /// <summary>How the net acquired its identity / scope.</summary>
    public NetScope Scope { get; internal set; }

    /// <summary>Whether the name came from an explicit identifier (net label / power / port) vs auto-naming.</summary>
    public bool IsNamedExplicitly { get; }

    /// <summary>
    /// The active No ERC markers placed on the net: on a pin tip, a port, a sheet entry or a wire. A net
    /// with one is meant to be as drawn (a single-pin or undriven net, say); leave it out of such findings.
    /// </summary>
    public IReadOnlyList<SchNoErc> NoErcs { get; internal init; } = Array.Empty<SchNoErc>();

    /// <summary>The pins on this net.</summary>
    public IReadOnlyList<NetPin> Pins => _pins;

    /// <summary>
    /// The primitives that contributed to this net (wires, net labels, power objects, ports, junctions,
    /// buses, bus entries, harness elements), for traceability and debugging.
    /// </summary>
    public IReadOnlyList<object> SourcePrimitives => _sourcePrimitives;

    /// <summary>The design directives bound to this net.</summary>
    public IReadOnlyList<NetIntent> Intents => _intents;

    internal void AddPin(NetPin pin) => _pins.Add(pin);
    internal void AddSource(object primitive) => _sourcePrimitives.Add(primitive);

    internal void AddIntent(NetIntent intent)
    {
        // The same directive can reach a net from several merged sheets/instances; keep one copy.
        foreach (var existing in _intents)
            if (existing.Source == intent.Source
                && string.Equals(existing.RawName, intent.RawName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(existing.RawValue, intent.RawValue, StringComparison.Ordinal))
                return;
        _intents.Add(intent);
    }
    internal List<NetPin> PinsMutable => _pins;
    internal List<object> SourcesMutable => _sourcePrimitives;

    /// <inheritdoc />
    public override string ToString() => $"{Name} [{Scope}] ({_pins.Count} pin(s))";
}
