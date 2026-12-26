using System.Globalization;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Connectivity.Internal;

/// <summary>What the project's buses say of the names of their members, for the names on the board.</summary>
/// <param name="Names">The names the ranged labels of buses give their members, each with the sheet of the label.</param>
/// <param name="Hierarchical">The members that go through a sheet entry, each with the sheets on both sides of it: their names there are not local.</param>
internal sealed record BusMembers(IReadOnlyList<(int Net, string Name, int SheetId)> Names, IReadOnlyList<(int Net, int SheetId)> Hierarchical)
{
    public static BusMembers None { get; } = new([], []);
}

/// <summary>
/// Joins the members of buses. On a sheet a member is the net labelled with its name. A bus is followed from its
/// ranged net label (<c>D[0..7]</c>) along the drawn bus to the ports and sheet entries it meets, and through those to
/// the sheets above and below. Two ends of a bus that name its members differently (label <c>ADDR0A[0..3]</c>, sheet
/// entry <c>ADDR[0..3]</c>) are joined member by member in order; ends that share member names, by name. A
/// <c>Repeat(CS)</c> entry of a repeated sheet symbol gives each channel's port <c>CS</c> the member at the channel's
/// place in the bus its wire meets, or in the bus named as its wire is labelled (wire <c>CS</c>, bus <c>CS[1..20]</c>).
/// The wire is what connects it: a bus drawn onto the entry itself is not joined to it, nor is a bus of its name
/// elsewhere on the sheet. Altium reports the first ("Mismatched bus/wire object") and leaves the channels open.
/// Member nets are ids of the main union-find: a member no label names gets one of its own.
/// </summary>
internal sealed class BusResolver
{
    // Members are expanded one by one, so a file with absurd ranges is cut off here.
    private const int MaxMembers = 1_000_000;

    private readonly IReadOnlyList<SheetGraph> _sheets;
    private readonly IReadOnlyList<HierarchySheetInstance> _instances;
    private readonly UnionFind _uf;
    private readonly long _tolRaw;
    private readonly List<AltiumDiagnostic> _diagnostics;
    private readonly Dictionary<(int Sheet, string Name), int> _members = new(SheetNameComparer.Instance);
    private readonly Dictionary<int, Members> _terminals = new();
    private readonly Dictionary<SchSheetSymbol, int> _channels = new(ReferenceEqualityComparer.Instance);
    private readonly List<(int Net, string Name, int SheetId)> _names = new();
    private readonly List<(int Net, int SheetId)> _hierarchical = new();
    private readonly HashSet<SchSheetEntry> _reported = new(ReferenceEqualityComparer.Instance);
    private int _expanded;

    /// <summary>A bus's members in order: their nets, and their names on the sheet when the end that lists them names them.</summary>
    private sealed record Members(int[] Nets, IReadOnlyList<string>? Names, string? Base);

    private sealed record Terminal(Element Element, string Name, string? Repeated, SchSheetSymbol? Symbol);

    private BusResolver(IReadOnlyList<SheetGraph> sheets, IReadOnlyList<HierarchySheetInstance> instances, UnionFind uf, long tolRaw, List<AltiumDiagnostic> diagnostics)
    {
        _sheets = sheets;
        _instances = instances;
        _uf = uf;
        _tolRaw = tolRaw;
        _diagnostics = diagnostics;
    }

    /// <summary>Joins the bus members of all sheets. A sheet's id is its place in <paramref name="instances"/>.</summary>
    public static BusMembers Resolve(
        IReadOnlyList<SheetGraph> sheets,
        IReadOnlyList<HierarchySheetInstance> instances,
        IReadOnlyList<Boundary> boundaries,
        IReadOnlyList<(SchNetLabel Label, int Rep, int SheetId)> labelReps,
        UnionFind uf, long tolRaw, bool portsGlobal, List<AltiumDiagnostic> diagnostics)
    {
        var resolver = new BusResolver(sheets, instances, uf, tolRaw, diagnostics);
        foreach (var (label, rep, sheetId) in labelReps)
        {
            if (resolver._members.TryGetValue((sheetId, label.Text), out var first))
                uf.Union(first, rep);
            else
                resolver._members[(sheetId, label.Text)] = rep;
        }
        foreach (var boundary in boundaries)
        {
            var position = ChannelPosition(boundary);
            if (position >= resolver._channels.GetValueOrDefault(boundary.Symbol))
                resolver._channels[boundary.Symbol] = position + 1;
        }
        var labelsBySheet = labelReps.ToLookup(l => l.SheetId, l => (l.Label, l.Rep));
        foreach (var sheet in sheets)
            resolver.ResolveSheet(sheet, labelsBySheet[sheet.SheetId]);
        resolver.JoinPortsByName(portsGlobal);
        resolver.JoinBoundaries(boundaries);
        return new BusMembers(resolver._names, resolver._hierarchical);
    }

    /// <summary>The port name in a <c>Repeat(name)</c> sheet entry, or null.</summary>
    public static string? RepeatedEntryName(string? entryName)
    {
        var name = (entryName ?? string.Empty).Trim();
        if (name.Length < 9 || !name.StartsWith("Repeat(", StringComparison.OrdinalIgnoreCase) || name[^1] != ')')
            return null;
        var inner = name[7..^1].Trim();
        return inner.Length == 0 || inner.Contains(',') ? null : inner;
    }

    // ---- one sheet ------------------------------------------------------------------------------

    private void ResolveSheet(SheetGraph sheet, IEnumerable<(SchNetLabel Label, int Rep)> labels)
    {
        var terminals = new List<Terminal>();
        foreach (var (port, element) in sheet.Ports)
            if (BusRange.IsRanged(port.Name))
                terminals.Add(new Terminal(element, port.Name.Trim(), null, null));
        foreach (var (symbol, entry, element) in sheet.SheetEntries)
        {
            if (RepeatedEntryName(entry.Name) is { } repeated)
            {
                if (IsWired(sheet, element))
                    terminals.Add(new Terminal(element, repeated, repeated, symbol));
                else
                    ReportUnwired(sheet, symbol, entry, element.Points[0]);
            }
            else if (BusRange.IsRanged(entry.Name))
                terminals.Add(new Terminal(element, entry.Name!.Trim(), null, null));
        }
        if (terminals.Count == 0)
            return;     // members on one sheet are joined by their labels

        // Nodes: the sheet's buses, then the terminals. A terminal is on a bus its wire touches (a ranged one also on
        // a bus it touches itself), and with the terminals it touches or shares a wire with.
        var busCount = sheet.Buses.Count;
        var nodes = new UnionFind(busCount + terminals.Count);
        var buses = new SegmentIndex(_tolRaw);
        for (var i = 0; i < busCount; i++)
            foreach (var (a, b) in sheet.Buses[i].Elem.Segments)
                buses.Add(a, b, i);
        for (var i = 0; i < busCount; i++)
            foreach (var point in sheet.Buses[i].Elem.Points)
                foreach (var other in buses.ElementsAt(point, interiorOnly: false))
                    nodes.Union(i, other);
        var nodeOfNet = new Dictionary<int, int>();
        for (var t = 0; t < terminals.Count; t++)
        {
            var node = busCount + t;
            if (terminals[t].Repeated is null)
                foreach (var point in terminals[t].Element.Points)
                    foreach (var bus in buses.ElementsAt(point, interiorOnly: false))
                        nodes.Union(node, bus);
            if (!nodeOfNet.TryAdd(_uf.Find(terminals[t].Element.Id), node))
                nodes.Union(node, nodeOfNet[_uf.Find(terminals[t].Element.Id)]);
        }
        foreach (var wire in sheet.Elements)
            if (wire.IsConductor && nodeOfNet.TryGetValue(_uf.Find(wire.Id), out var node))
                foreach (var point in wire.Points)
                    foreach (var bus in buses.ElementsAt(point, interiorOnly: false))
                        nodes.Union(node, bus);

        // The ranged labels of the sheet, and of each group of nodes.
        var ranged = new Dictionary<string, Members>(StringComparer.OrdinalIgnoreCase);
        var labelled = new Dictionary<int, List<Members>>();
        foreach (var label in sheet.NetLabels)
        {
            if (!BusRange.IsRanged(label.Text))
                continue;
            var text = label.Text.Trim();
            if (!ranged.TryGetValue(text, out var members))
            {
                if (Named(sheet.SheetId, text) is not { } named)
                    continue;
                ranged[text] = members = named;
            }
            int? at = null;
            foreach (var bus in buses.ElementsAt(label.Location, interiorOnly: false)) { at = bus; break; }
            if (at is null)
                foreach (var wire in sheet.Segments.ElementsAt(label.Location, interiorOnly: false))
                    if (nodeOfNet.TryGetValue(_uf.Find(wire), out var node)) { at = node; break; }
            if (at is { } on && AddTo(labelled, nodes.Find(on), members))
                for (var i = 0; i < members.Nets.Length; i++)
                    _names.Add((members.Nets[i], members.Names![i], sheet.SheetId));
        }

        // The plain labels on a Repeat entry's wire name the bus without its range.
        var plain = new Dictionary<int, List<string>>();
        foreach (var (label, rep) in labels)
            if (nodeOfNet.TryGetValue(_uf.Find(rep), out var node))
                AddTo(plain, nodes.Find(node), label.Text.Trim());

        foreach (var group in terminals.Select((terminal, t) => (terminal, Node: nodes.Find(busCount + t))).GroupBy(x => x.Node, x => x.terminal))
        {
            var ends = group.ToList();
            if (!labelled.TryGetValue(group.Key, out var named))
            {
                named = new List<Members>();
                if (plain.TryGetValue(group.Key, out var names) && ends.Find(e => e.Repeated is not null) is { Symbol: { } symbol })
                    foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
                        named.Add(BusNamed(ranged.Values, name) ?? Numbered(sheet.SheetId, name, symbol));
            }
            if (named.Count > 0)
            {
                foreach (var end in ends)
                {
                    var members = Unnamed(end);
                    if (members is not null)
                        Join(members, Best(members, named));
                }
            }
            else
            {
                ResolveUnlabelled(sheet, ends, ranged.Values, buses, nodes, group.Key, labels);
            }
        }
    }

    // Whether a wire, or anything else but a bus, is on a sheet entry.
    private static bool IsWired(SheetGraph sheet, Element entry) =>
        entry.Points.Any(point => sheet.Points.Query(point).Any(id => id != entry.Id)
            || sheet.Segments.ElementsAt(point, interiorOnly: false).Any());

    // Reports a Repeat entry that no wire connects, once however many times its sheet is placed: an error when a bus
    // lies on it, a warning when nothing does (none where a No ERC marker says that is meant), as Altium has them.
    private void ReportUnwired(SheetGraph sheet, SchSheetSymbol symbol, SchSheetEntry entry, CoordPoint at)
    {
        var onBus = sheet.Buses.Any(bus => bus.Elem.Segments.Any(s => ConnectivityGeometry.PointOnSegment(at, s.A, s.B, _tolRaw)));
        if ((!onBus && sheet.NoErcAt(at) is not null) || !_reported.Add(entry))
            return;
        var instance = sheet.SheetId >= 0 && sheet.SheetId < _instances.Count ? _instances[sheet.SheetId] : null;
        var where = string.Create(CultureInfo.InvariantCulture,
            $"Sheet entry '{entry.Name}' of sheet symbol '{symbol.SheetName}' on '{sheet.FileName}' at ({at.X.ToMils():0.###}, {at.Y.ToMils():0.###}) mil");
        _diagnostics.Add(new AltiumDiagnostic(onBus ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning, where + (onBus
            ? " lies directly on a bus, which does not connect it, so its channels are not connected. Join it to the bus with a wire labelled with the bus's name without its range (CS for the bus CS[0..3])."
            : " has no wire on it, so its channels are not connected."))
        {
            Code = onBus ? AltiumDiagnosticCode.BusOnRepeatSheetEntry : AltiumDiagnosticCode.UnconnectedRepeatSheetEntry,
            DocumentName = sheet.FileName,
            DocumentKey = instance?.DocumentKey,
            SheetInstance = instance,
            SheetSymbol = symbol,
        });
    }

    // A bus with no label is named by its ports and sheet entries, when they agree on a name. When they do not, their
    // names are those of the sheets they lead to, so only the labels of the wires on the bus tell which member is which.
    private void ResolveUnlabelled(SheetGraph sheet, List<Terminal> ends, IReadOnlyCollection<Members> ranged,
        SegmentIndex buses, UnionFind nodes, int group, IEnumerable<(SchNetLabel Label, int Rep)> labels)
    {
        var oneName = ends.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
        if (oneName && ends[0].Repeated is { } repeated)
        {
            var named = BusNamed(ranged, repeated) ?? Numbered(sheet.SheetId, repeated, ends[0].Symbol!);
            foreach (var end in ends)
                if (Unnamed(end) is { } members)
                    Join(members, named);
            return;
        }

        var all = ends.Select(end => oneName ? Keep(end, Named(sheet.SheetId, end.Name)) : Unnamed(end)).OfType<Members>().ToList();
        if (all.Count == 0)
            return;
        var reference = all.Where(m => m.Names is not null).DefaultIfEmpty(all[0]).MaxBy(m => m.Nets.Length)!;
        foreach (var members in all)
            if (!ReferenceEquals(members, reference))
                Join(members, reference);
        if (oneName)
            return;

        var onBus = new HashSet<int>();
        foreach (var (_, element) in sheet.BusEntries)
        {
            for (var end = 0; end < 2; end++)
            {
                if (!buses.ElementsAt(element.Points[end], interiorOnly: false).Any(bus => nodes.Find(bus) == group))
                    continue;
                foreach (var wire in sheet.Segments.ElementsAt(element.Points[1 - end], interiorOnly: false))
                    onBus.Add(_uf.Find(wire));
                foreach (var point in sheet.Points.Query(element.Points[1 - end]))
                    onBus.Add(_uf.Find(point));
            }
        }
        if (onBus.Count == 0)
            return;
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var members in all)
            for (var i = 0; i < (members.Names?.Count ?? 0); i++)
                byName.TryAdd(members.Names![i], members.Nets[i]);
        var joins = labels.Where(l => onBus.Contains(_uf.Find(l.Rep)) && byName.ContainsKey(l.Label.Text)).ToList();
        foreach (var (label, rep) in joins)
            _uf.Union(rep, byName[label.Text]);
    }

    // ---- between sheets -------------------------------------------------------------------------

    // Ports of one name are one bus: on their sheet, or everywhere when ports are global.
    private void JoinPortsByName(bool portsGlobal)
    {
        var first = new Dictionary<(int, string), Members>(SheetNameComparer.Instance);
        foreach (var sheet in _sheets)
        {
            foreach (var (port, element) in sheet.Ports)
            {
                if (!_terminals.TryGetValue(element.Id, out var members))
                    continue;
                var key = (portsGlobal ? -1 : sheet.SheetId, port.Name.Trim());
                if (!first.TryAdd(key, members))
                    Join(members, first[key]);
            }
        }
    }

    private void JoinBoundaries(IReadOnlyList<Boundary> boundaries)
    {
        foreach (var boundary in boundaries)
        {
            var child = boundary.Child.Graph!;
            foreach (var (symbol, entry, element) in boundary.Parent.Graph!.SheetEntries)
            {
                if (!ReferenceEquals(symbol, boundary.Symbol) || !_terminals.TryGetValue(element.Id, out var above))
                    continue;

                if (RepeatedEntryName(entry.Name) is { } repeated)
                {
                    var position = ChannelPosition(boundary);
                    if (position < 0 || position >= above.Nets.Length)
                        continue;
                    foreach (var (port, portElement) in child.Ports)
                    {
                        if (!SameName(port.Name, repeated))
                            continue;
                        _uf.Union(above.Nets[position], portElement.Id);
                        _hierarchical.Add((portElement.Id, child.SheetId));
                        _hierarchical.Add((portElement.Id, boundary.Parent.Id));
                    }
                    continue;
                }

                // Its port below, or else the labels there of the members' names.
                var below = child.Ports.Where(p => SameName(p.Port.Name, entry.Name))
                    .Select(p => _terminals.GetValueOrDefault(p.Elem.Id)).OfType<Members>().ToList();
                if (below.Count == 0 && Named(child.SheetId, entry.Name!.Trim()) is { } labelled)
                    below.Add(labelled);
                foreach (var members in below)
                {
                    Join(members, above);
                    _hierarchical.AddRange(members.Nets.Select(net => (net, child.SheetId)));
                    _hierarchical.AddRange(above.Nets.Select(net => (net, boundary.Parent.Id)));
                }
            }
        }
    }

    // The place of a boundary's channel among those of its Repeat(...) symbol, from 0.
    private static int ChannelPosition(Boundary boundary) =>
        (boundary.Child.ChannelIndex ?? boundary.Symbol.Repeat.FirstInstance) - boundary.Symbol.Repeat.FirstInstance;

    // ---- members --------------------------------------------------------------------------------

    // A port's or sheet entry's members, each a net of its own until it is joined to the bus it is on.
    private Members? Unnamed(Terminal terminal)
    {
        IReadOnlyList<string>? names = null;
        var count = terminal.Symbol is null ? 0 : _channels.GetValueOrDefault(terminal.Symbol);
        if (terminal.Repeated is null)
        {
            if (!BusRange.TryExpand(terminal.Name, out var expanded))
                return null;
            names = expanded;
            count = expanded.Count;
        }
        if (count == 0 || !Allow(count))
            return null;
        var nets = new int[count];
        for (var i = 0; i < count; i++)
            nets[i] = _uf.Add();
        return Keep(terminal, new Members(nets, names, terminal.Repeated ?? BusRange.BaseName(terminal.Name)));
    }

    private Members? Keep(Terminal terminal, Members? members)
    {
        if (members is not null)
            _terminals[terminal.Element.Id] = members;
        return members;
    }

    // The members of a ranged name on a sheet: the nets labelled with them there.
    private Members? Named(int sheetId, string name) =>
        BusRange.TryExpand(name, out var names) && Allow(names.Count)
            ? new Members(names.Select(n => Member(sheetId, n)).ToArray(), names, BusRange.BaseName(name))
            : null;

    // The members a Repeat entry makes of a name no bus of the sheet has: CS1, CS2... by channel index.
    private Members Numbered(int sheetId, string name, SchSheetSymbol symbol)
    {
        var names = Enumerable.Range(0, _channels.GetValueOrDefault(symbol))
            .Select(i => name + (symbol.Repeat.FirstInstance + i).ToString(CultureInfo.InvariantCulture)).ToList();
        return new Members(names.Select(n => Member(sheetId, n)).ToArray(), names, name);
    }

    private int Member(int sheetId, string name) =>
        _members.TryGetValue((sheetId, name), out var net) ? net : _members[(sheetId, name)] = _uf.Add();

    private static Members? BusNamed(IEnumerable<Members> ranged, string name) =>
        ranged.FirstOrDefault(m => string.Equals(m.Base, name, StringComparison.OrdinalIgnoreCase));

    // Which of a bus's labels an end belongs to: the one that shares its names, else its size, else the first.
    private static Members Best(Members end, List<Members> labels) =>
        labels.Find(l => end.Names is null ? string.Equals(l.Base, end.Base, StringComparison.OrdinalIgnoreCase) : SharesNames(end, l))
        ?? labels.Find(l => l.Nets.Length == end.Nets.Length)
        ?? labels[0];

    private static bool SharesNames(Members a, Members b) =>
        a.Names is not null && b.Names is not null && a.Names.Intersect(b.Names, StringComparer.OrdinalIgnoreCase).Any();

    // Joins two ends of one bus: by the member names they share, or else in order.
    private void Join(Members a, Members b)
    {
        if (SharesNames(a, b))
        {
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < b.Nets.Length; i++)
                byName.TryAdd(b.Names![i], b.Nets[i]);
            for (var i = 0; i < a.Nets.Length; i++)
                if (byName.TryGetValue(a.Names![i], out var net))
                    _uf.Union(a.Nets[i], net);
            return;
        }
        for (var i = 0; i < Math.Min(a.Nets.Length, b.Nets.Length); i++)
            _uf.Union(a.Nets[i], b.Nets[i]);
    }

    private bool Allow(int members)
    {
        if (_expanded > MaxMembers)
            return false;
        _expanded += members;
        if (_expanded <= MaxMembers)
            return true;
        _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning,
            $"The project's buses have more than {MaxMembers:N0} members; the rest are not joined."));
        return false;
    }

    private static bool AddTo<T>(Dictionary<int, List<T>> map, int key, T value)
    {
        if (!map.TryGetValue(key, out var list))
            map[key] = list = new List<T>();
        if (list.Contains(value))
            return false;
        list.Add(value);
        return true;
    }

    private static bool SameName(string? a, string? b) =>
        string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    private sealed class SheetNameComparer : IEqualityComparer<(int Sheet, string Name)>
    {
        public static readonly SheetNameComparer Instance = new();

        public bool Equals((int Sheet, string Name) a, (int Sheet, string Name) b) =>
            a.Sheet == b.Sheet && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((int Sheet, string Name) x) => HashCode.Combine(x.Sheet, StringComparer.OrdinalIgnoreCase.GetHashCode(x.Name));
    }
}
