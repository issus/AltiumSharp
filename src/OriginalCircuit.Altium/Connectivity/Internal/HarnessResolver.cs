using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Connectivity.Internal;

/// <summary>A harness connector reduced to its bundle connection point and per-member entry elements.</summary>
internal sealed class HarnessConnectorInfo
{
    public HarnessConnectorInfo(Models.Sch.SchHarnessConnector connector, CoordPoint bundlePoint, int sheetId)
    {
        Connector = connector;
        BundlePoint = bundlePoint;
        SheetId = sheetId;
    }

    public Models.Sch.SchHarnessConnector Connector { get; }
    public CoordPoint BundlePoint { get; }
    public int SheetId { get; }

    /// <summary>The bundle members: each member name and its connection-point element (which touches the member wire).</summary>
    public List<(string Text, Element Elem)> Entries { get; } = new();
}

/// <summary>
/// Joins the members of harnesses. On a sheet a harness is drawn from harness connectors, along signal harnesses, to
/// harness ports, harness sheet entries and net labels, and it is one harness however those are named. It goes on
/// through a port to the sheet entry of the port's name on the sheet above, whatever the harness is called there (port
/// <c>SPI1</c> of type <c>SPI</c>, sheet entry <c>SPI1</c>, connector <c>SPI</c>). Harnesses of one name on a sheet are one harness too, and on all
/// sheets when names are global. The connector entries of one harness with the same text are one net. A connector's type
/// names no harness: two harnesses of a type stay apart unless something joins them.
/// </summary>
internal static class HarnessResolver
{
    /// <summary>What can name a harness on a sheet, the first that does in this order.</summary>
    private enum NamedBy { Port, Label, SheetEntry }

    public static void Resolve(IReadOnlyList<SheetGraph> sheets, IReadOnlyList<Boundary> boundaries, UnionFind uf, long tolRaw, bool namesGlobal)
    {
        // Harnesses are sets of nodes: connectors, signal harness segments, and harness ports and sheet entries.
        var harnesses = new UnionFind(0);
        var connectors = new List<(HarnessConnectorInfo Info, int Node)>();
        var crossings = new Dictionary<int, int>();     // port or sheet entry element -> node
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            if (!namesGlobal)
                byName.Clear();
            ResolveSheet(sheet, harnesses, connectors, crossings, byName, tolRaw);
        }

        foreach (var boundary in boundaries)
            foreach (var (symbol, entry, above) in boundary.Parent.Graph!.SheetEntries)
                if (ReferenceEquals(symbol, boundary.Symbol) && crossings.TryGetValue(above.Id, out var node))
                    foreach (var (port, below) in boundary.Child.Graph!.Ports)
                        if (crossings.TryGetValue(below.Id, out var other)
                            && string.Equals(port.Name?.Trim(), entry.Name?.Trim(), StringComparison.OrdinalIgnoreCase))
                            harnesses.Union(node, other);

        var members = new Dictionary<(int Harness, string Text), int>();
        foreach (var (info, node) in connectors)
        {
            var harness = harnesses.Find(node);
            foreach (var (text, element) in info.Entries)
            {
                if (string.IsNullOrWhiteSpace(text))
                    continue;
                var key = (harness, text.Trim().ToUpperInvariant());
                if (!members.TryAdd(key, element.Id))
                    uf.Union(members[key], element.Id);
            }
        }
    }

    private static void ResolveSheet(SheetGraph sheet, UnionFind harnesses, List<(HarnessConnectorInfo, int)> connectors,
        Dictionary<int, int> crossings, Dictionary<string, int> byName, long tolRaw)
    {
        var points = new PointIndex(tolRaw);
        var segments = new SegmentIndex(tolRaw);
        var placed = new List<(CoordPoint Point, int Node)>();
        var names = new List<(string? Name, NamedBy By, int Node)>();

        int Place(IEnumerable<CoordPoint> at)
        {
            var node = harnesses.Add();
            foreach (var point in at)
            {
                points.Add(point, node);
                placed.Add((point, node));
            }
            return node;
        }

        var first = connectors.Count;
        foreach (var info in sheet.HarnessConnectors)
            connectors.Add((info, Place([info.BundlePoint])));
        foreach (var (port, element) in sheet.Ports)
            if (!string.IsNullOrEmpty(port.HarnessType))
                names.Add((port.Name, NamedBy.Port, crossings[element.Id] = Place(element.Points)));
        foreach (var (_, entry, element) in sheet.SheetEntries)
            if (!string.IsNullOrEmpty(entry.HarnessType))
                names.Add((entry.Name, NamedBy.SheetEntry, crossings[element.Id] = Place(element.Points)));
        foreach (var (a, b) in sheet.SignalHarnessSegments)
            segments.Add(a, b, Place([a, b]));

        points.UnionCoincident(harnesses);
        foreach (var (point, node) in placed)
            foreach (var other in segments.ElementsAt(point, interiorOnly: false))
                harnesses.Union(node, other);
        foreach (var label in sheet.NetLabels)
            foreach (var node in segments.ElementsAt(label.Location, interiorOnly: false))
            {
                names.Add((label.Text, NamedBy.Label, node));
                break;
            }

        // The name of each drawn harness, before those of one name are joined: its members are qualified with it.
        var nameOf = names.Where(n => !string.IsNullOrWhiteSpace(n.Name))
            .GroupBy(n => harnesses.Find(n.Node))
            .ToDictionary(g => g.Key, g => g.MinBy(n => n.By).Name!.Trim());
        foreach (var (info, node) in connectors.Skip(first))
        {
            // "*" is the label of a connector with no harness type set.
            var name = nameOf.GetValueOrDefault(harnesses.Find(node))
                ?? (info.Connector.TypeLabel?.Text is { Length: > 0 } type && type != "*" ? type : null);
            if (name is null)
                continue;
            foreach (var (text, element) in info.Entries)
                if (!string.IsNullOrEmpty(text))
                    element.HarnessName ??= $"{name}.{text}";
        }

        // Ports and net labels name the harness for their sheet; a sheet entry's name is the sheet below's.
        foreach (var (name, by, node) in names)
            if (by != NamedBy.SheetEntry && !string.IsNullOrWhiteSpace(name) && !byName.TryAdd(name.Trim(), node))
                harnesses.Union(byName[name.Trim()], node);
    }
}
