using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Models.Nets;

namespace OriginalCircuit.Altium.Connectivity.Internal;

/// <summary>A component of a netlist, for the shared <see cref="INetlist"/>.</summary>
internal sealed class NetlistPart(
    string designator, string? boardPath, SchComponent component, Func<string?> comment, Func<string, string?> parameter, IReadOnlyList<NetPin> pins) : INetlistPart
{
    public string Designator => designator;

    public IReadOnlyList<string> SchematicPath { get; } = boardPath?.Split('\\', StringSplitOptions.RemoveEmptyEntries) ?? [];

    public string? Comment => comment() is { Length: > 0 } text ? text : null;

    public string? Description => component.Description is { Length: > 0 } text ? text : null;

    public IReadOnlyList<INetPin> Pins => pins;

    public IReadOnlyList<string> ParameterNames { get; } = component.Parameters.Select(p => p.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public string? Parameter(string name) => parameter(name);

    /// <summary>The components of a hierarchy.</summary>
    public static IReadOnlyList<INetlistPart> Of(ProjectHierarchy hierarchy, IReadOnlyList<SchematicNet> nets, IReadOnlyList<NetPin> unconnected)
    {
        var pins = nets.SelectMany(n => n.Pins).Concat(unconnected).ToLookup(p => (p.SheetInstanceId, (object)p.Component), new ByReference());
        return hierarchy.Components.Select(c => new NetlistPart(c.Designator, c.BoardUniqueIdPath, c.Component, () => c.Comment, c.GetParameterValue,
            c.Parts.SelectMany(p => pins[(p.Sheet.Index, p.Component)]).ToList())).ToList();
    }

    /// <summary>The components of a sheet on its own.</summary>
    public static IReadOnlyList<INetlistPart> Of(IReadOnlyList<SchematicNet> nets, IReadOnlyList<NetPin> unconnected) =>
        nets.SelectMany(n => n.Pins).Concat(unconnected).GroupBy(p => p.ComponentDesignator, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, First: g.MinBy(p => p.OwnerPartId)!.Component, Pins: g.ToList()))
            .Select(g => new NetlistPart(g.Key, null, g.First, () => g.First.GetResolvedComment(), name => g.First.GetResolvedParameterValue(name), g.Pins))
            .ToList();

    private sealed class ByReference : IEqualityComparer<(int Sheet, object Component)>
    {
        public bool Equals((int Sheet, object Component) a, (int Sheet, object Component) b) => a.Sheet == b.Sheet && ReferenceEquals(a.Component, b.Component);

        public int GetHashCode((int Sheet, object Component) x) => HashCode.Combine(x.Sheet, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Component));
    }
}
