using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    private readonly List<PcbConnection> _connections = new();

    // Each net's copper as it was when the connections were last right: read from the file, or last laid out.
    // Null for a board not read from a file, whose nets all want laying out.
    private Dictionary<string, ulong>? _connectionBaseline;

    /// <summary>
    /// The board's ratsnest: the connection lines between copper of a net that its copper does not yet join, as
    /// Altium Designer draws them. Altium shows the lines a board holds as they are, so when a net's copper changes
    /// (a part is moved, turned or flipped, placed or removed, a pad changes net) its lines are laid out again here
    /// and when the board is saved, nearest pads first as Altium lays them; the lines of nets left alone stay as read.
    /// </summary>
    public IReadOnlyList<PcbConnection> Connections
    {
        get
        {
            RefreshConnections();
            return _connections;
        }
    }

    /// <summary>
    /// Lays out every net's connection lines again from the board's copper, as Altium Designer does: the pads of a
    /// net that its copper (tracks, arcs, vias, fills, poured polygons and planes) does not join are linked nearest
    /// first. Lines saved with the board are only laid out again when their net changes; this repairs a board whose
    /// lines were saved stale, such as one whose parts were moved by a tool that left the lines behind.
    /// </summary>
    public void RebuildConnections()
    {
        _connections.Clear();
        _connections.AddRange(PcbRatsnest.Build(this, null));
        _connectionBaseline = CopperFingerprints();
    }

    internal void AddConnectionAsRead(PcbConnection connection) => _connections.Add(connection);

    // A board just read: its connections are as Altium left them for its copper as it is now.
    internal void RecordConnectionBaseline() => _connectionBaseline = CopperFingerprints();

    // Lays out again the connections of each net whose copper changed since they were last right.
    internal void RefreshConnections()
    {
        var now = CopperFingerprints();
        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_connectionBaseline is { } before)
        {
            foreach (var (net, print) in now)
                if (!before.TryGetValue(net, out var was) || was != print) changed.Add(net);
            foreach (var net in before.Keys)
                if (!now.ContainsKey(net)) changed.Add(net);
        }
        else
        {
            changed.UnionWith(now.Keys);
            foreach (var c in _connections)
                if (c.Net is { } net) changed.Add(net);
        }
        if (changed.Count > 0)
        {
            _connections.RemoveAll(c => c.Net is { } net && changed.Contains(net));
            _connections.AddRange(PcbRatsnest.Build(this, changed));
        }
        _connectionBaseline = now;
    }

    // A fingerprint of each net's copper: where its pads, vias, tracks, arcs, fills and regions are and how big.
    // The same copper in any order gives the same print.
    private Dictionary<string, ulong> CopperFingerprints()
    {
        var prints = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        void Add(string? net, ulong print)
        {
            if (string.IsNullOrEmpty(net)) return;
            prints[net] = unchecked((prints.TryGetValue(net, out var sum) ? sum : 0) + Finish(print));
        }
        string? NetOf(string? name, ushort index) => name ?? GetNetName(index);

        foreach (var p in _pads)
            Add(NetOf(p.Net, p.NetIndex), Mix(1, p.Location.X.ToRaw(), p.Location.Y.ToRaw(), p.Layer, p.SizeTop.X.ToRaw(), p.SizeTop.Y.ToRaw(),
                (long)Math.Round(p.Rotation * 1000), p.HoleSize.ToRaw(), (long)p.ShapeTop, p.IsKeepout ? 1 : 0));
        foreach (var v in _vias)
            Add(NetOf(v.Net, v.NetIndex), Mix(2, v.Location.X.ToRaw(), v.Location.Y.ToRaw(), v.Diameter.ToRaw(), v.StartLayer, v.EndLayer, v.IsKeepout ? 1 : 0));
        foreach (var t in _tracks)
            Add(NetOf(t.Net, t.NetIndex), Mix(3, t.Start.X.ToRaw(), t.Start.Y.ToRaw(), t.End.X.ToRaw(), t.End.Y.ToRaw(), t.Width.ToRaw(), t.Layer, t.IsKeepout ? 1 : 0));
        foreach (var a in _arcs)
            Add(NetOf(a.Net, a.NetIndex), Mix(4, a.Center.X.ToRaw(), a.Center.Y.ToRaw(), a.Radius.ToRaw(), (long)Math.Round(a.StartAngle * 1000),
                (long)Math.Round(a.EndAngle * 1000), a.Width.ToRaw(), a.Layer, a.IsKeepout ? 1 : 0));
        foreach (var f in _fills)
            Add(NetOf(f.Net, f.NetIndex), Mix(5, f.Corner1.X.ToRaw(), f.Corner1.Y.ToRaw(), f.Corner2.X.ToRaw(), f.Corner2.Y.ToRaw(),
                (long)Math.Round(f.Rotation * 1000), f.Layer, f.IsKeepout ? 1 : 0));
        foreach (var r in _regions)
        {
            var net = r.PolygonIndex != 0xFFFF && r.PolygonIndex < _polygons.Count ? _polygons[r.PolygonIndex].Net : NetOf(r.Net, r.NetIndex);
            var print = Mix(6, r.Layer, r.Outline.Count, r.Holes.Count, r.Kind, r.IsKeepout ? 1 : 0);
            foreach (var point in r.Outline) print = Mix(print, point.X.ToRaw(), point.Y.ToRaw());
            Add(net, print);
        }
        return prints;
    }

    private static ulong Mix(ulong seed, params long[] values)
    {
        var h = seed * 0x9E3779B97F4A7C15UL;
        foreach (var v in values)
            h = unchecked((h ^ (ulong)v) * 0x100000001B3UL + 0x9E3779B97F4A7C15UL);
        return h;
    }

    // splitmix64's finish, so the sum of many prints keeps their differences.
    private static ulong Finish(ulong h)
    {
        h = unchecked((h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL);
        h = unchecked((h ^ (h >> 27)) * 0x94D049BB133111EBUL);
        return h ^ (h >> 31);
    }
}

/// <summary>
/// Lays out a board's ratsnest as Altium Designer does: each net's pads grouped by the copper joining them, and the
/// shortest pad-to-pad links that join the groups, nearest first.
/// </summary>
internal static class PcbRatsnest
{
    public static List<PcbConnection> Build(PcbDocument board, IReadOnlySet<string>? nets)
    {
        var index = new PcbRuleIndex(board);
        bool Wanted(string? net) => net is not null && (nets is null || nets.Contains(net));

        var node = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var sources = new List<object>();
        int Node(object source)
        {
            if (node.TryGetValue(source, out var id)) return id;
            node[source] = id = sources.Count;
            sources.Add(source);
            return id;
        }

        var pads = board.Pads.Cast<PcbPad>().Where(p => Wanted(NetOf(board, p))).ToList();
        foreach (var pad in pads) Node(pad);
        var shapes = PcbCopper.Shapes(board, index).Where(s => Wanted(s.Net)).ToList();
        foreach (var shape in shapes) Node(shape.Source);

        var parent = Enumerable.Range(0, sources.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        void Join(int a, int b) => parent[Find(a)] = Find(b);

        // Copper of a net touching copper of the same net on a layer joins it.
        foreach (var group in shapes.GroupBy(s => (s.Layer, Net: s.Net!.ToUpperInvariant())))
        {
            var sorted = group.OrderBy(s => s.MinX).ToArray();
            for (var i = 0; i < sorted.Length; i++)
            {
                var a = sorted[i];
                for (var j = i + 1; j < sorted.Length && sorted[j].MinX <= a.MaxX; j++)
                {
                    var b = sorted[j];
                    if (b.MinY > a.MaxY || a.MinY > b.MaxY || ReferenceEquals(a.Source, b.Source)) continue;
                    if (Find(node[a.Source]) == Find(node[b.Source])) continue;
                    if (CopperShape.Gap(a, b, 0).Gap <= 0) Join(node[a.Source], node[b.Source]);
                }
            }
        }
        foreach (var joined in PlaneJoins(board, index, sources, s => NetOf(board, s)))
            for (var i = 1; i < joined.Count; i++) Join(node[joined[i]], node[joined[0]]);

        var connections = new List<PcbConnection>();
        foreach (var net in pads.GroupBy(p => NetOf(board, p)!, StringComparer.OrdinalIgnoreCase))
        {
            var groups = net.GroupBy(p => Find(node[p])).Select(g => g.ToList()).ToList();
            var netIndex = board.NetIndexOf(net.Key);
            foreach (var (a, b, _) in Links(groups))
                connections.Add(new PcbConnection(NetOf(board, a), netIndex, a.Location, a.Layer, b.Location, b.Layer));
        }
        return connections;
    }

    // The links that join groups of pads, nearest first (Kruskal over the nearest pads of each two groups).
    public static List<(PcbPad A, PcbPad B, double Distance)> Links(IReadOnlyList<List<PcbPad>> groups)
    {
        var joined = Enumerable.Range(0, groups.Count).ToArray();
        int Root(int i) => joined[i] == i ? i : joined[i] = Root(joined[i]);
        var candidates = new List<(double D, int G1, int G2, PcbPad P1, PcbPad P2)>();
        for (var g1 = 0; g1 < groups.Count; g1++)
            for (var g2 = g1 + 1; g2 < groups.Count; g2++)
            {
                var best = (D: double.MaxValue, P1: groups[g1][0], P2: groups[g2][0]);
                foreach (var p1 in groups[g1])
                    foreach (var p2 in groups[g2])
                    {
                        var d = Distance(p1.Location, p2.Location);
                        if (d < best.D) best = (d, p1, p2);
                    }
                candidates.Add((best.D, g1, g2, best.P1, best.P2));
            }

        var links = new List<(PcbPad, PcbPad, double)>();
        foreach (var link in candidates.OrderBy(l => l.D))
        {
            if (Root(link.G1) == Root(link.G2)) continue;
            joined[Root(link.G1)] = Root(link.G2);
            links.Add((link.P1, link.P2, link.D));
        }
        return links;
    }

    // An internal plane joins the plated holes of its net that pass through it (vias whose span takes it in,
    // through-hole pads), unless their PlaneConnect rule says No Connect: one list of them for each plane.
    public static IEnumerable<List<object>> PlaneJoins(PcbDocument board, PcbRuleIndex index, IReadOnlyList<object> sources, Func<object, string?> netOf)
    {
        var planes = index.Planes.Where(p => p.Net is not null).ToArray();
        if (planes.Length == 0 || board.GetStackup() is not { } stackup) yield break;
        var order = stackup.CopperLayers.Select(l => l.Layer).OfType<int>().ToList();
        foreach (var (layer, net) in planes)
        {
            var at = order.IndexOf(layer);
            var joined = new List<object>();
            foreach (var source in sources)
            {
                var through = source switch
                {
                    PcbVia v => v.IsPlated && Spans(order, v.StartLayer, v.EndLayer, at),
                    PcbPad p => p.Layer == 74 && p.IsPlated && p.HoleSize.ToRaw() > 0,
                    _ => false,
                };
                if (!through || !string.Equals(netOf(source), net, StringComparison.OrdinalIgnoreCase) || netOf(source) is null) continue;
                if (PcbDocument.RuleIn<PcbPlaneConnectRule>(index, source) is { PlaneConnectStyle: var style }
                    && style.Replace(" ", "", StringComparison.Ordinal).Equals("NoConnect", StringComparison.OrdinalIgnoreCase))
                    continue;
                joined.Add(source);
            }
            yield return joined;
        }

        static bool Spans(List<int> order, int start, int end, int at)
        {
            var a = order.IndexOf(start);
            var b = order.IndexOf(end);
            if (a < 0 || b < 0) return true;
            return at > Math.Min(a, b) && at < Math.Max(a, b);
        }
    }

    public static string? NetOf(PcbDocument board, object source) => source switch
    {
        PcbPad p => p.Net ?? board.GetNetName(p.NetIndex),
        PcbTrack t => t.Net ?? board.GetNetName(t.NetIndex),
        PcbArc a => a.Net ?? board.GetNetName(a.NetIndex),
        PcbVia v => v.Net ?? board.GetNetName(v.NetIndex),
        PcbFill f => f.Net ?? board.GetNetName(f.NetIndex),
        PcbRegion r when r.PolygonIndex != 0xFFFF && r.PolygonIndex < board.Polygons.Count => board.Polygons[r.PolygonIndex].Net,
        PcbRegion r => r.Net ?? board.GetNetName(r.NetIndex),
        _ => null,
    };

    private static double Distance(CoordPoint a, CoordPoint b) =>
        Math.Sqrt(Math.Pow(a.X.ToRaw() - (double)b.X.ToRaw(), 2) + Math.Pow(a.Y.ToRaw() - (double)b.Y.ToRaw(), 2));
}
