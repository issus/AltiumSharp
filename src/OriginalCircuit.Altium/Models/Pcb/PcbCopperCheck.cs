using System.Globalization;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>What a <see cref="PcbCheckFinding"/> is about.</summary>
public enum PcbCheckKind
{
    /// <summary>Two pads of a net whose copper does not join: a connection still to route.</summary>
    Unrouted,

    /// <summary>Copper of two nets touching.</summary>
    Short,

    /// <summary>Copper of two nets (or as a rule says) closer than the Clearance rule allows.</summary>
    Clearance,

    /// <summary>A track or arc narrower or wider than its Width rule allows.</summary>
    Width,

    /// <summary>A via outside the sizes its RoutingVias rule allows.</summary>
    Via,

    /// <summary>A pad's or via's hole smaller or larger than its HoleSize rule allows.</summary>
    HoleSize,

    /// <summary>A plated hole with less copper round it than its MinimumAnnularRing rule allows.</summary>
    AnnularRing,

    /// <summary>Two holes nearer each other than their HoleToHoleClearance rule allows.</summary>
    HoleToHole,

    /// <summary>Copper off the board, or nearer its edge than the BoardOutlineClearance rule allows.</summary>
    BoardEdge,

    /// <summary>Copper on no net, not part of a footprint, touching copper of a net.</summary>
    NoNet,

    /// <summary>A warning: copper of a net that reaches none of the net's pads (a dangling track, a dead piece of pour).</summary>
    Isolated,

    /// <summary>A warning: a polygon with no copper poured, so not counted as copper.</summary>
    UnpouredPolygon,

    /// <summary>A track or arc with an end that joins nothing, or a via that joins only one thing, against a NetAntennae rule.</summary>
    Antenna,

    /// <summary>Nets whose lengths or delays differ by more than a MatchedLengths rule allows (from a report of Altium's; not checked here).</summary>
    MatchedLength,

    /// <summary>A net longer or shorter than a Length rule allows (from a report of Altium's; not checked here).</summary>
    Length,

    /// <summary>A track of a differential pair outside the widths its DiffPairsRouting rule allows on the layer; in a report of Altium's, also the pair's gap or uncoupled length.</summary>
    DifferentialPair,

    /// <summary>Components nearer each other than their ComponentClearance rule allows (from a report of Altium's; not checked here).</summary>
    ComponentClearance,

    /// <summary>Something else a report of Altium's lists, such as a solder mask sliver.</summary>
    Other,
}

/// <summary>One thing <see cref="PcbDocument.CheckCopper"/> found.</summary>
public sealed class PcbCheckFinding
{
    internal PcbCheckFinding(PcbCheckKind kind, string message, object first, object? second, CoordPoint location)
    {
        Kind = kind;
        Message = message;
        First = first;
        Second = second;
        Location = location;
    }

    /// <summary>What it is about.</summary>
    public PcbCheckKind Kind { get; }

    /// <summary>Whether it is only a warning (<see cref="PcbCheckKind.Isolated"/>, <see cref="PcbCheckKind.UnpouredPolygon"/>).</summary>
    public bool IsWarning => Kind is PcbCheckKind.Isolated or PcbCheckKind.UnpouredPolygon;

    /// <summary>A sentence saying what and where, such as <c>Unrouted VIN: C1.1 to IC1.3 (4.20 mm apart)</c>.</summary>
    public string Message { get; }

    /// <summary>The primitive it is about: a pad, track, arc, via, fill, region (a piece of a pour) or polygon.</summary>
    public object First { get; }

    /// <summary>The other primitive, for a connection, short or clearance.</summary>
    public object? Second { get; }

    /// <summary>Where on the board.</summary>
    public CoordPoint Location { get; }

    /// <summary>The first primitive's net.</summary>
    public string? Net { get; internal init; }

    /// <summary>The other primitive's net.</summary>
    public string? OtherNet { get; internal init; }

    /// <summary>The copper layer, where it is on one.</summary>
    public int? Layer { get; internal init; }

    /// <summary>The rule broken, for clearance, width, via and board edge findings.</summary>
    public PcbRule? Rule { get; internal init; }

    /// <summary>What was measured: the gap, width or size (the via's diameter, or its hole when that is the fault).</summary>
    public Coord? Actual { get; internal init; }

    /// <summary>What the rule asks for: the least gap, or the limit passed.</summary>
    public Coord? Required { get; internal init; }

    /// <inheritdoc />
    public override string ToString() => Message;
}

/// <summary>What <see cref="PcbDocument.CheckCopper"/> found.</summary>
public sealed class PcbCheckResult
{
    internal PcbCheckResult(List<PcbCheckFinding> findings, List<string> notes)
    {
        Findings = findings;
        Notes = notes;
    }

    /// <summary>Everything found, errors and warnings, by kind.</summary>
    public IReadOnlyList<PcbCheckFinding> Findings { get; }

    /// <summary>What was not checked, such as rules with scopes this library cannot evaluate.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>The findings of one kind.</summary>
    public IEnumerable<PcbCheckFinding> Of(PcbCheckKind kind) => Findings.Where(f => f.Kind == kind);

    /// <summary>The findings that are errors, not warnings.</summary>
    public IEnumerable<PcbCheckFinding> Errors => Findings.Where(f => !f.IsWarning);

    /// <summary>Whether no errors were found (warnings allowed).</summary>
    public bool IsClean => !Errors.Any();

    /// <summary>
    /// Compares this with another result, such as what a report of Altium's lists (<see cref="PcbDrcReport.Resolve"/>).
    /// Findings are the same when they are of one kind and about the same objects; unrouted ones when they are of one net.
    /// </summary>
    /// <param name="other">The other result.</param>
    /// <returns>What both have, and what only one does.</returns>
    public PcbCheckComparison CompareWith(PcbCheckResult other)
    {
        static (PcbCheckKind, object?, object?) Key(PcbCheckFinding f)
        {
            if (f.Kind == PcbCheckKind.Unrouted) return (f.Kind, f.Net?.ToUpperInvariant(), null);
            if (f.Second is null) return (f.Kind, f.First, null);
            var swap = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(f.First) > System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(f.Second);
            return swap ? (f.Kind, f.Second, f.First) : (f.Kind, f.First, f.Second);
        }
        var mine = Findings.Select(Key).ToHashSet();
        var theirs = other.Findings.Select(Key).ToHashSet();
        return new PcbCheckComparison(Findings.Where(f => theirs.Contains(Key(f))).ToList(), Findings.Where(f => !theirs.Contains(Key(f))).ToList(),
            other.Findings.Where(f => !mine.Contains(Key(f))).ToList());
    }

    /// <inheritdoc />
    public override string ToString() => IsClean && Findings.Count == 0 ? "No errors"
        : string.Join(", ", Findings.GroupBy(f => f.Kind).Select(g => $"{g.Count()} {g.Key}"));
}

public sealed partial class PcbDocument
{
    /// <summary>
    /// Checks the board's copper, as far as Altium's design rule check does for routing: pads of a net whose copper
    /// does not join (unrouted connections), copper of different nets touching (shorts), copper closer than its
    /// Clearance rule, tracks and arcs outside their Width rule, vias outside their RoutingVias rule, holes outside
    /// their HoleSize rule, plated holes with less copper round them than their MinimumAnnularRing rule, holes nearer
    /// each other than their HoleToHoleClearance rule, and copper off the board or nearer its edge than a
    /// BoardOutlineClearance rule. Poured polygons count as their copper; a polygon not yet poured is a warning. An
    /// internal plane joins the vias and through-hole pads of its net, unless their PlaneConnect rule says No Connect.
    /// </summary>
    /// <returns>The findings.</returns>
    public PcbCheckResult CheckCopper() => new CopperChecker(this).Run();

    private sealed class CopperChecker(PcbDocument board)
    {
        private readonly PcbRuleIndex _index = new(board);
        private readonly List<PcbCheckFinding> _findings = new();
        private readonly List<string> _notes = new();
        private readonly Dictionary<object, int> _node = new(ReferenceEqualityComparer.Instance);
        private readonly List<object> _sources = new();
        private readonly Dictionary<object, PcbScopeSubject> _subjects = new(ReferenceEqualityComparer.Instance);
        private int[] _parent = [];

        public PcbCheckResult Run()
        {
            var shapes = PcbCopper.Shapes(board, _index);
            foreach (var pad in board.Pads.Cast<PcbPad>()) Node(pad);
            foreach (var shape in shapes) Node(shape.Source);
            _parent = Enumerable.Range(0, _sources.Count).ToArray();

            var clearances = _index.RulesOf<PcbClearanceRule>("Clearance").Cast<PcbClearanceRule>();
            var reach = clearances.Select(r => (double)r.LargestGap.ToRaw()).DefaultIfEmpty(0).Max();
            var reported = new HashSet<(object, object)>();
            foreach (var layer in shapes.GroupBy(s => s.Layer))
            {
                var sorted = layer.OrderBy(s => s.MinX).ToArray();
                for (var i = 0; i < sorted.Length; i++)
                {
                    var a = sorted[i];
                    for (var j = i + 1; j < sorted.Length && sorted[j].MinX <= a.MaxX + reach; j++)
                    {
                        var b = sorted[j];
                        if (b.MinY > a.MaxY + reach || a.MinY > b.MaxY + reach || ReferenceEquals(a.Source, b.Source)) continue;
                        Compare(a, b, reach, reported);
                    }
                }
            }

            BareHoles(shapes, reach);
            Planes();
            Connections();
            Antennae(shapes);
            Widths();
            Vias();
            Holes();
            Edge(shapes);
            Unpoured();
            Note();
            return new PcbCheckResult(_findings.OrderBy(f => f.Kind).ToList(), _notes);
        }

        // Ends of tracks at 45 degrees are rounded to whole units, so parallel tracks laid at a rule's gap can measure
        // a unit or two under it; Altium passes them.
        private const double Epsilon = 10;

        // A width an impedance profile works out is shown, and typed for a track, to 0.001 mm: half of that is not an error.
        private const double ProfileRounding = 200;

        private int Node(object source)
        {
            if (_node.TryGetValue(source, out var id)) return id;
            _node[source] = id = _sources.Count;
            _sources.Add(source);
            return id;
        }

        private int Find(int i) => _parent[i] == i ? i : _parent[i] = Find(_parent[i]);

        private PcbScopeSubject Subject(object source) =>
            _subjects.TryGetValue(source, out var s) ? s : _subjects[source] = _index.Subject(source);

        private static bool SameNet(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // Which of two primitives a finding names first, as Altium does: what was routed before what it meets.
        private static int Rank(object source) => source switch
        {
            PcbTrack or PcbArc => 0,
            PcbVia => 1,
            PcbFill or PcbRegion => 2,
            _ => 3,
        };

        private void Compare(CopperShape a, CopperShape b, double reach, HashSet<(object, object)> reported)
        {
            if (Rank(b.Source) < Rank(a.Source)) (a, b) = (b, a);
            var (gap, at) = CopperShape.Gap(a, b, reach);
            var pair = (a.Source, b.Source);
            if (gap <= 0)
            {
                if (SameNet(a.Net, b.Net))
                    _parent[Find(_node[a.Source])] = Find(_node[b.Source]);
                else if (a.Net is not null && b.Net is not null)
                {
                    if (reported.Add(pair) && reported.Add((b.Source, a.Source)))
                        Add(new PcbCheckFinding(PcbCheckKind.Short,
                            $"Short between {a.Net} and {b.Net} on the {PcbLayerNames.Of(a.Layer)}: {Describe(a.Source)} touches {Describe(b.Source)} at {At(at)}",
                            a.Source, b.Source, at.ToCoordPoint()) { Net = a.Net, OtherNet = b.Net, Layer = a.Layer });
                }
                else if (a.Net is null != (b.Net is null))
                {
                    var (loose, other) = a.Net is null ? (a, b) : (b, a);
                    if (loose.Component is null && reported.Add(pair) && reported.Add((b.Source, a.Source)))
                        Add(new PcbCheckFinding(PcbCheckKind.NoNet,
                            $"{Capital(Describe(loose.Source))} on no net touches {other.Net} ({Describe(other.Source)}) on the {PcbLayerNames.Of(a.Layer)} at {At(at)}",
                            loose.Source, other.Source, at.ToCoordPoint()) { OtherNet = other.Net, Layer = a.Layer });
                }
                return;
            }
            if (gap >= reach) return;
            var rule = PcbDocument.ClearanceRuleIn(_index, Subject(a.Source), Subject(b.Source));
            if (rule is null) return;
            var required = rule.GapBetween(a.Source, b.Source);
            if (gap + a.Slack + b.Slack >= required.ToRaw() - Epsilon)
            {
                HoleToCopper(a, b, rule);
                HoleToCopper(b, a, rule);
                return;
            }
            if (rule.IgnorePadToPadClearanceInFootprint && a.Source is PcbPad && b.Source is PcbPad && a.Component is not null && ReferenceEquals(a.Component, b.Component))
                return;
            if (!reported.Add(pair) || !reported.Add((b.Source, a.Source))) return;
            Add(new PcbCheckFinding(PcbCheckKind.Clearance,
                $"Clearance {Mm(gap)} < {Mm(required.ToRaw())} ({rule.Name}) on the {PcbLayerNames.Of(a.Layer)} between {Net(a.Net)} {Describe(a.Source)} and {Net(b.Net)} {Describe(b.Source)} at {At(at)}",
                a.Source, b.Source, at.ToCoordPoint())
            {
                Net = a.Net, OtherNet = b.Net, Layer = a.Layer, Rule = rule,
                Actual = Coord.FromRaw((int)Math.Round(gap)), Required = required,
            });
        }

        // A drill may wander: where the rule has a gap for holes, one keeps it from its edge, whatever copper is round it.
        private void HoleToCopper(CopperShape drilled, CopperShape other, PcbClearanceRule rule)
        {
            if (drilled.Component is not null && ReferenceEquals(drilled.Component, other.Component)) return;
            if (rule.HoleGap(PcbClearanceRule.ObjectKind(other.Source)) is not { } required || PcbCopper.HoleShape(board, _index, drilled) is not { } hole) return;
            var (gap, at) = CopperShape.Gap(hole, other, required.ToRaw());
            if (gap + other.Slack >= required.ToRaw() - Epsilon) return;
            Add(new PcbCheckFinding(PcbCheckKind.Clearance,
                $"Clearance {Mm(Math.Max(gap, 0))} < {Mm(required.ToRaw())} ({rule.Name}) on the {PcbLayerNames.Of(drilled.Layer)} between the hole of {Net(drilled.Net)} {Describe(drilled.Source)} and {Net(other.Net)} {Describe(other.Source)} at {At(at)}",
                drilled.Source, other.Source, at.ToCoordPoint())
            {
                Net = drilled.Net, OtherNet = other.Net, Layer = drilled.Layer, Rule = rule, Actual = Coord.FromRaw((int)Math.Round(Math.Max(gap, 0))), Required = required,
            });
        }

        // An internal plane joins the plated holes of its net that pass through it.
        private void Planes()
        {
            foreach (var joined in PcbRatsnest.PlaneJoins(board, _index, _sources, NetOfSource))
                for (var i = 1; i < joined.Count; i++) _parent[Find(_node[joined[i]])] = Find(_node[joined[0]]);
        }

        // Unrouted connections: for each net, its pads grouped by the copper joining them, and the shortest links that
        // would join the groups (as Altium's ratsnest shows them). Copper of a net reaching none of its pads is isolated.
        private void Connections()
        {
            foreach (var net in _sources.Select((s, i) => (Source: s, Net: NetOfSource(s), Id: i)).Where(x => x.Net is not null)
                         .GroupBy(x => x.Net!, StringComparer.OrdinalIgnoreCase))
            {
                var pads = net.Where(x => x.Source is PcbPad).ToList();
                var groups = pads.GroupBy(x => Find(x.Id)).Select(g => g.Select(x => (PcbPad)x.Source).ToList()).ToList();
                // Join the groups nearest first (Kruskal over pad-to-pad distances), as the board's ratsnest does.
                foreach (var (p1, p2, distance) in PcbRatsnest.Links(groups))
                {
                    var middle = new CoordPoint(Coord.FromRaw((p1.Location.X.ToRaw() + p2.Location.X.ToRaw()) / 2),
                        Coord.FromRaw((p1.Location.Y.ToRaw() + p2.Location.Y.ToRaw()) / 2));
                    Add(new PcbCheckFinding(PcbCheckKind.Unrouted,
                        $"Unrouted {net.Key}: {board.PadName(p1)} to {board.PadName(p2)} ({Mm(distance)} apart)",
                        p1, p2, middle) { Net = net.Key, OtherNet = net.Key });
                }

                var padRoots = pads.Select(x => Find(x.Id)).ToHashSet();
                foreach (var island in net.Where(x => x.Source is not PcbPad && !padRoots.Contains(Find(x.Id))).GroupBy(x => Find(x.Id)))
                {
                    var first = island.First().Source;
                    Add(new PcbCheckFinding(PcbCheckKind.Isolated,
                        $"{Capital(Describe(first))} of {net.Key}{(island.Count() > 1 ? $" (and {island.Count() - 1} more joined to it)" : "")} reaches none of the net's pads",
                        first, null, Where(first)) { Net = net.Key });
                }
            }
        }

        private string? NetOfSource(object source) => PcbRatsnest.NetOf(board, source);

        private void Widths()
        {
            var copper = _index.CopperLayers;
            foreach (var (primitive, width, layer, net) in board.Tracks.Cast<PcbTrack>().Where(t => t.IsFreePrimitive && copper.Contains(t.Layer) && !t.IsKeepout)
                         .Select(t => ((object)t, t.Width, t.Layer, t.Net ?? board.GetNetName(t.NetIndex)))
                         .Concat(board.Arcs.Cast<PcbArc>().Where(a => a.IsFreePrimitive && copper.Contains(a.Layer) && !a.IsKeepout)
                             .Select(a => ((object)a, a.Width, a.Layer, a.Net ?? board.GetNetName(a.NetIndex)))))
            {
                // A differential pair's tracks go by the pair's rule.
                if (net is not null && _index.PairOf(net) is not null && PcbDocument.RuleIn<PcbDiffPairsRoutingRule>(_index, primitive) is { } pairRule)
                {
                    if (!PcbDocument.ByLayer(pairRule.LayerValues, "WIDTH", _index).TryGetValue(layer, out var pair)) continue;
                    var wanted = pair.Min > Coord.Zero && width.ToRaw() < pair.Min.ToRaw() - ProfileRounding ? pair.Min : pair.Max > Coord.Zero && width.ToRaw() > pair.Max.ToRaw() + ProfileRounding ? pair.Max : (Coord?)null;
                    if (wanted is { } w)
                        Add(new PcbCheckFinding(PcbCheckKind.DifferentialPair,
                            $"Width {Mm(width.ToRaw())} is {(width < w ? "under" : "over")} {Mm(w.ToRaw())} ({pairRule.Name}): {net} {Describe(primitive)} on the {PcbLayerNames.Of(layer)} at {At(Pt.Of(Where(primitive)))}",
                            primitive, null, Where(primitive)) { Net = net, Layer = layer, Rule = pairRule, Actual = width, Required = w });
                    continue;
                }
                if (PcbDocument.RuleIn<PcbWidthRule>(_index, primitive) is not { } rule) continue;
                // A rule can have limits of the layer's own, as one that follows an impedance profile does.
                var (min, max) = (rule.MinLimit, rule.MaxLimit);
                if (PcbDocument.ByLayer(rule.LayerWidths, "WIDTH", _index).TryGetValue(layer, out var own))
                    (min, max) = (own.Min > Coord.Zero ? own.Min : min, own.Max > Coord.Zero ? own.Max : max);
                var limit = width.ToRaw() < min.ToRaw() - Epsilon ? min : width.ToRaw() > max.ToRaw() + Epsilon ? max : (Coord?)null;
                if (limit is null) continue;
                Add(new PcbCheckFinding(PcbCheckKind.Width,
                    $"Width {Mm(width.ToRaw())} is {(width < limit ? "under" : "over")} {Mm(limit.Value.ToRaw())} ({rule.Name}): {Net(net)} {Describe(primitive)} on the {PcbLayerNames.Of(layer)} at {At(Pt.Of(Where(primitive)))}",
                    primitive, null, Where(primitive)) { Net = net, Layer = layer, Rule = rule, Actual = width, Required = limit });
            }
        }

        private void Vias()
        {
            foreach (var via in board.Vias.Cast<PcbVia>())
            {
                if (PcbDocument.RuleIn<PcbRoutingViasRule>(_index, via) is not { } rule) continue;
                string? fault = null;
                Coord actual = via.Diameter, required = default;
                if (rule.MinWidth > Coord.Zero && via.Diameter < rule.MinWidth) (fault, required) = ($"diameter {Mm(via.Diameter.ToRaw())} under {Mm(rule.MinWidth.ToRaw())}", rule.MinWidth);
                else if (rule.MaxWidth > Coord.Zero && via.Diameter > rule.MaxWidth) (fault, required) = ($"diameter {Mm(via.Diameter.ToRaw())} over {Mm(rule.MaxWidth.ToRaw())}", rule.MaxWidth);
                else if (rule.MinHoleWidth > Coord.Zero && via.HoleSize < rule.MinHoleWidth) (fault, actual, required) = ($"hole {Mm(via.HoleSize.ToRaw())} under {Mm(rule.MinHoleWidth.ToRaw())}", via.HoleSize, rule.MinHoleWidth);
                else if (rule.MaxHoleWidth > Coord.Zero && via.HoleSize > rule.MaxHoleWidth) (fault, actual, required) = ($"hole {Mm(via.HoleSize.ToRaw())} over {Mm(rule.MaxHoleWidth.ToRaw())}", via.HoleSize, rule.MaxHoleWidth);
                if (fault is null) continue;
                var net = via.Net ?? board.GetNetName(via.NetIndex);
                Add(new PcbCheckFinding(PcbCheckKind.Via, $"Via {fault} ({rule.Name}): {Net(net)} via at {At(Pt.Of(via.Location))}",
                    via, null, via.Location) { Net = net, Rule = rule, Actual = actual, Required = required });
            }
        }

        // A drilled hole: a via's or a pad's, with its centre, radius and the copper round it (null for none).
        // A slot runs from one centre to the other; the length it is cut to is the size its rule is about, when that is the larger.
        private sealed record Hole(object Source, Pt Start, Pt End, double Radius, Coord Size, Coord? Ring, string? Net)
        {
            public Pt Centre => (Start + End) * 0.5;
            public double MinX => Math.Min(Start.X, End.X) - Radius;
            public double MaxX => Math.Max(Start.X, End.X) + Radius;
        }

        private List<Hole> DrilledHoles()
        {
            var holes = new List<Hole>();
            foreach (var via in board.Vias.Cast<PcbVia>().Where(v => v.HoleSize > Coord.Zero))
                holes.Add(new Hole(via, Pt.Of(via.Location), Pt.Of(via.Location), via.HoleSize.ToRaw() / 2.0, via.HoleSize,
                    Coord.FromRaw((via.Diameter.ToRaw() - via.HoleSize.ToRaw()) / 2), via.Net ?? board.GetNetName(via.NetIndex)));
            foreach (var pad in board.Pads.Cast<PcbPad>().Where(p => p.HoleSize > Coord.Zero))
            {
                Coord? ring = null;
                if (pad.IsPlated && pad.HoleType == PadHoleType.Round)
                {
                    var sizes = new[] { pad.SizeTop, pad.SizeMiddle, pad.SizeBottom };
                    var narrowest = sizes.Min(s => Math.Min(s.X.ToRaw(), s.Y.ToRaw()));
                    var offset = pad.OffsetXFromHoleCenter.Concat(pad.OffsetYFromHoleCenter).Select(o => Math.Abs(o)).DefaultIfEmpty(0).Max();
                    if (narrowest > pad.HoleSize.ToRaw()) ring = Coord.FromRaw((narrowest - pad.HoleSize.ToRaw()) / 2 - offset);
                }
                var hole = board.HoleOf(pad, _index);
                holes.Add(new Hole(pad, Pt.Of(hole.Start), Pt.Of(hole.End), hole.Diameter.ToRaw() / 2.0,
                    pad.HoleType == PadHoleType.Slot && pad.HoleSlotLength > pad.HoleSize.ToRaw() ? Coord.FromRaw(pad.HoleSlotLength) : pad.HoleSize, ring, pad.Net ?? board.GetNetName(pad.NetIndex)));
            }
            return holes;
        }

        // Hole sizes, the copper round plated holes, and the gaps between holes, as their rules allow.
        private void Holes()
        {
            var holes = DrilledHoles();
            foreach (var hole in holes)
            {
                var what = Describe(hole.Source);
                if (PcbDocument.RuleIn<PcbHoleSizeRule>(_index, hole.Source) is { AbsoluteValues: true } size)
                {
                    var limit = size.MinLimit > Coord.Zero && hole.Size < size.MinLimit ? size.MinLimit
                        : size.MaxLimit > Coord.Zero && hole.Size > size.MaxLimit ? size.MaxLimit : (Coord?)null;
                    if (limit is { } l)
                        Add(new PcbCheckFinding(PcbCheckKind.HoleSize,
                            $"Hole {Mm(hole.Size.ToRaw())} is {(hole.Size < l ? "under" : "over")} {Mm(l.ToRaw())} ({size.Name}): {Net(hole.Net)} {what} at {At(hole.Centre)}",
                            hole.Source, null, hole.Centre.ToCoordPoint()) { Net = hole.Net, Rule = size, Actual = hole.Size, Required = l });
                }
                if (hole.Ring is { } ring && PcbDocument.RuleIn<PcbMinimumAnnularRingRule>(_index, hole.Source) is { } annular
                    && ring.ToRaw() < annular.MinimumRing.ToRaw() - Epsilon)
                    Add(new PcbCheckFinding(PcbCheckKind.AnnularRing,
                        $"Annular ring {Mm(ring.ToRaw())} is under {Mm(annular.MinimumRing.ToRaw())} ({annular.Name}): {Net(hole.Net)} {what} at {At(hole.Centre)}",
                        hole.Source, null, hole.Centre.ToCoordPoint()) { Net = hole.Net, Rule = annular, Actual = ring, Required = annular.MinimumRing });
            }

            var rules = _index.RulesOf<PcbHoleToHoleClearanceRule>();
            if (rules.Count == 0) return;
            var reach = rules.Cast<PcbHoleToHoleClearanceRule>().Max(r => (double)r.Gap.ToRaw());
            var sorted = holes.OrderBy(h => h.MinX).ToArray();
            for (var i = 0; i < sorted.Length; i++)
            {
                var a = sorted[i];
                for (var j = i + 1; j < sorted.Length && sorted[j].MinX <= a.MaxX + reach; j++)
                {
                    var b = sorted[j];
                    var (apart, onA, onB) = CopperShape.SegmentDistance(a.Start, a.End, b.Start, b.End);
                    var gap = apart - a.Radius - b.Radius;
                    if (gap >= reach) continue;
                    var rule = HoleToHoleRule(a.Source, b.Source);
                    if (rule is null || gap >= rule.Gap.ToRaw() - Epsilon) continue;
                    var at = (onA + onB) * 0.5;
                    Add(new PcbCheckFinding(PcbCheckKind.HoleToHole,
                        $"Hole to hole {Mm(Math.Max(gap, 0))} < {Mm(rule.Gap.ToRaw())} ({rule.Name}): {Describe(a.Source)} and {Describe(b.Source)} at {At(at)}",
                        a.Source, b.Source, at.ToCoordPoint())
                    {
                        Net = a.Net, OtherNet = b.Net, Rule = rule, Actual = Coord.FromRaw((int)Math.Round(Math.Max(gap, 0))), Required = rule.Gap,
                    });
                }
            }
        }

        private PcbHoleToHoleClearanceRule? HoleToHoleRule(object first, object second)
        {
            var (a, b) = (Subject(first), Subject(second));
            foreach (var rule in _index.RulesOf<PcbHoleToHoleClearanceRule>())
            {
                var s1 = PcbScope.Parse(rule.Scope1Expression);
                var s2 = PcbScope.Parse(rule.Scope2Expression);
                if ((s1.Matches(a, _index) == true && s2.Matches(b, _index) == true) || (s1.Matches(b, _index) == true && s2.Matches(a, _index) == true))
                    return (PcbHoleToHoleClearanceRule)rule;
            }
            return null;
        }

        // Copper must lie on the board, clear of its edge and cut-outs by any BoardOutlineClearance rule.
        private void Edge(List<CopperShape> shapes)
        {
            var outline = board.GetBoardOutline();
            if (outline.Count < 3) return;
            var cutouts = board.Regions.Cast<PcbRegion>().Where(r => r.IsBoardCutout == true && r.Outline.Count >= 3)
                .Select(r => r.Outline.Select(Pt.Of).ToArray()).ToArray();
            var area = new CopperArea(outline.Select(Pt.Of).ToArray(), cutouts);
            var edgeRules = _index.RulesOf<PcbClearanceRule>("BoardOutlineClearance").Cast<PcbClearanceRule>().ToList();
            var reported = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var shape in shapes)
            {
                if (reported.Contains(shape.Source)) continue;
                var rule = edgeRules.FirstOrDefault(r => PcbScope.Parse(r.Scope1Expression).Matches(Subject(shape.Source), _index) == true
                                                         || PcbScope.Parse(r.Scope2Expression).Matches(Subject(shape.Source), _index) == true);
                var required = rule?.Gap.ToRaw() ?? 0;
                var centre = new Pt((shape.MinX + shape.MaxX) / 2, (shape.MinY + shape.MaxY) / 2);
                var (gap, at) = area.GapToEdges(shape, required + 1);
                var inside = area.Contains(shape.Lines.Length > 0 ? shape.Lines[0].A : shape.Areas[0].Outer[0]);
                if (inside && gap + shape.Slack + PcbCopper.RegionArcResolution >= required - Epsilon) continue;
                if (!inside && gap > 0) at = centre;
                reported.Add(shape.Source);
                var what = !inside ? "is off the board" : gap <= 0 ? "crosses the board edge" : $"is {Mm(gap)} from the board edge, under {Mm(required)} ({rule!.Name})";
                Add(new PcbCheckFinding(PcbCheckKind.BoardEdge, $"{Capital(Describe(shape.Source))} ({Net(shape.Net)}) {what} at {At(at)}",
                    shape.Source, null, at.ToCoordPoint())
                {
                    Net = shape.Net, Layer = shape.Layer, Rule = rule,
                    Actual = Coord.FromRaw((int)Math.Round(Math.Max(gap, 0))), Required = Coord.FromRaw((int)Math.Round((double)required)),
                });
            }
        }

        private void Unpoured()
        {
            var copper = _index.CopperLayers;
            for (var i = 0; i < board.Polygons.Count; i++)
            {
                var polygon = (PcbPolygon)board.Polygons[i];
                if (!copper.Contains(polygon.Layer) || polygon.IsKeepout) continue;
                if (board.Regions.Cast<PcbRegion>().Any(r => r.PolygonIndex == i)) continue;
                var first = polygon.Vertices.Count > 0 ? polygon.Vertices[0] : default;
                Add(new PcbCheckFinding(PcbCheckKind.UnpouredPolygon,
                    $"Polygon {polygon.Name} ({polygon.Net}) on the {PcbLayerNames.Of(polygon.Layer)} has no copper poured: pour it, or it does not count",
                    polygon, null, first) { Net = polygon.Net, Layer = polygon.Layer });
            }
        }

        // Holes of pads that have no copper on a layer: whatever crosses one there is cut by the drill, its own net included.
        private void BareHoles(List<CopperShape> shapes, double reach)
        {
            var covered = shapes.Select(s => (s.Source, s.Layer)).ToHashSet();
            var byLayer = shapes.ToLookup(s => s.Layer);
            foreach (var pad in board.Pads.Cast<PcbPad>().Where(p => p.HoleSize > Coord.Zero && !p.IsKeepout))
            {
                var hole = board.HoleOf(pad, _index);
                var net = pad.Net ?? board.GetNetName(pad.NetIndex);
                foreach (var layer in _index.CopperLayers.Where(l => !covered.Contains((pad, l))))
                {
                    var shape = new CopperShape { Source = pad, Layer = layer, Net = net, Lines = [(Pt.Of(hole.Start), Pt.Of(hole.End))], Radius = hole.Diameter.ToRaw() / 2.0 }.Measure();
                    foreach (var other in byLayer[layer])
                    {
                        if (other.MinX > shape.MaxX + reach || other.MaxX < shape.MinX - reach || other.MinY > shape.MaxY + reach || other.MaxY < shape.MinY - reach) continue;
                        if (ReferenceEquals(other.Source, pad) || other.Component is not null && ReferenceEquals(other.Component, _index.Subject(pad).Component)) continue;
                        var (gap, at) = CopperShape.Gap(shape, other, reach);
                        var rule = PcbDocument.ClearanceRuleIn(_index, Subject(pad), Subject(other.Source));
                        // A hole is no pad: it keeps the rule's plain gap, whatever the rule asks between pads and tracks.
                        double required = SameNet(net, other.Net) ? 0 : rule?.GapBetweenKinds("Hole", PcbClearanceRule.ObjectKind(other.Source)).ToRaw() ?? 0;
                        if (gap > 0 && gap + other.Slack >= required - Epsilon) continue;
                        if (gap <= 0 && !SameNet(net, other.Net))
                            Add(new PcbCheckFinding(PcbCheckKind.Short, $"Short between {Net(net)} and {Net(other.Net)} on the {PcbLayerNames.Of(layer)}: the hole of {Describe(pad)} goes through {Describe(other.Source)} at {At(at)}",
                                pad, other.Source, at.ToCoordPoint()) { Net = net, OtherNet = other.Net, Layer = layer });
                        Add(new PcbCheckFinding(PcbCheckKind.Clearance,
                            $"Clearance {Mm(Math.Max(gap, 0))} < {Mm(required)}{(rule is null ? "" : $" ({rule.Name})")} on the {PcbLayerNames.Of(layer)} between the hole of {Describe(pad)}, which has no copper there, and {Net(other.Net)} {Describe(other.Source)} at {At(at)}",
                            pad, other.Source, at.ToCoordPoint())
                        {
                            Net = net, OtherNet = other.Net, Layer = layer, Rule = rule, Actual = Coord.FromRaw((int)Math.Round(Math.Max(gap, 0))), Required = Coord.FromRaw((int)required),
                        });
                    }
                }
            }
        }

        // Tracks and arcs with an end that joins nothing, and vias that join only one thing. An end joins what its
        // round cap touches. A bit of track that joins the same one thing at both ends leads nowhere and does not count.
        private void Antennae(List<CopperShape> shapes)
        {
            if (_index.RulesOf<PcbNetAntennaeRule>().Count == 0) return;
            var byNet = shapes.Where(s => s.Net is not null).ToLookup(s => (s.Net!.ToUpperInvariant(), s.Layer));
            HashSet<object> JoinedTo(CopperShape shape, (Pt, Pt)[] lines)
            {
                var tip = new CopperShape { Source = shape.Source, Layer = shape.Layer, Lines = lines, Radius = shape.Radius }.Measure();
                return byNet[(shape.Net!.ToUpperInvariant(), shape.Layer)].Where(o => !ReferenceEquals(o.Source, shape.Source)
                        && o.MinX <= tip.MaxX && o.MaxX >= tip.MinX && o.MinY <= tip.MaxY && o.MaxY >= tip.MinY && CopperShape.Gap(tip, o, 1 + o.Slack).Gap <= 1 + o.Slack)
                    .Select(o => o.Source).ToHashSet(ReferenceEqualityComparer.Instance);
            }
            var runs = shapes.Where(s => s.Net is not null && s.Component is null && s.Source is PcbTrack or PcbArc)
                .Select(s => (Shape: s, Ends: new[] { (Point: s.Lines[0].A, Joins: JoinedTo(s, [(s.Lines[0].A, s.Lines[0].A)])), (Point: s.Lines[^1].B, Joins: JoinedTo(s, [(s.Lines[^1].B, s.Lines[^1].B)])) })).ToList();
            for (var again = true; again;)
            {
                var leaves = runs.Where(r => r.Ends.All(e => e.Joins.Count == 1) && ReferenceEquals(r.Ends[0].Joins.First(), r.Ends[1].Joins.First()) && r.Ends[0].Joins.First() is PcbTrack or PcbArc)
                    .Select(r => r.Shape.Source).ToHashSet(ReferenceEqualityComparer.Instance);
                // Of two that join only each other, one stays.
                foreach (var r in runs.Where(r => leaves.Contains(r.Shape.Source)))
                    if (leaves.Contains(r.Ends[0].Joins.First()) && Longer(r.Shape, r.Ends[0].Joins.First())) leaves.Remove(r.Shape.Source);
                again = leaves.Count > 0;
                runs.RemoveAll(r => leaves.Contains(r.Shape.Source));
                foreach (var r in runs) foreach (var e in r.Ends) e.Joins.ExceptWith(leaves);
            }
            bool Longer(CopperShape s, object other) => shapes.FirstOrDefault(o => ReferenceEquals(o.Source, other)) is { } o && s.MaxX - s.MinX + s.MaxY - s.MinY >= o.MaxX - o.MinX + o.MaxY - o.MinY;

            foreach (var (shape, ends) in runs)
            {
                if (!ends.Any(e => e.Joins.Count == 0) || PcbDocument.RuleIn<PcbNetAntennaeRule>(_index, shape.Source) is not { } rule) continue;
                var end = ends.First(e => e.Joins.Count == 0).Point;
                Add(new PcbCheckFinding(PcbCheckKind.Antenna, $"{Capital(Describe(shape.Source))} of {shape.Net} on the {PcbLayerNames.Of(shape.Layer)} ends at {At(end)} and joins nothing there",
                    shape.Source, null, end.ToCoordPoint()) { Net = shape.Net, Layer = shape.Layer, Rule = rule });
            }

            var planes = _index.Planes.Select(p => p.Net).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var via in shapes.Where(s => s.Net is not null && s.Component is null && s.Source is PcbVia).GroupBy(s => (PcbVia)s.Source))
            {
                if (planes.Contains(via.First().Net) || via.SelectMany(v => JoinedTo(v, v.Lines)).Distinct(ReferenceEqualityComparer.Instance).Take(2).Count() is var joined && joined > 1) continue;
                if (PcbDocument.RuleIn<PcbNetAntennaeRule>(_index, via.Key) is not { } rule) continue;
                Add(new PcbCheckFinding(PcbCheckKind.Antenna, $"Via of {via.First().Net} at {At(Pt.Of(via.Key.Location))} joins {(joined == 0 ? "nothing" : "only one thing")}",
                    via.Key, null, via.Key.Location) { Net = via.First().Net, Rule = rule });
            }
        }

        // Rules checked here, and rules that tell the pourer, the router or the fabricator what to do and are never broken.
        private static readonly HashSet<string> Checked = new(StringComparer.OrdinalIgnoreCase)
        {
            "Clearance", "ShortCircuit", "UnRoutedNet", "BoardOutlineClearance", "Width", "RoutingVias", "HoleSize", "MinimumAnnularRing", "HoleToHoleClearance",
            "PlaneConnect", "UnpouredPolygon", "NetAntennae",
        };
        private static readonly HashSet<string> Instructions = new(StringComparer.OrdinalIgnoreCase)
        {
            "SignalStimulus", "SupplyNets", "RoutingTopology", "RoutingPriority", "RoutingCorners", "FanoutControl", "PolygonConnect", "SolderMaskExpansion", "PasteMaskExpansion", "LayerPairs",
        };

        private void Note()
        {
            foreach (var kind in board.Rules.Where(r => r.Enabled && !Checked.Contains(r.RuleKind) && r is not PcbDiffPairsRoutingRule && !Instructions.Contains(r.RuleKind)).GroupBy(r => r.RuleKind).OrderBy(g => g.Key, StringComparer.Ordinal))
                _notes.Add($"{kind.Key} rules are not checked: {string.Join(", ", kind.Select(r => r.Name).Take(5))}{(kind.Count() > 5 ? $" and {kind.Count() - 5} more" : "")}.");
            if (_index.RulesOf<PcbDiffPairsRoutingRule>().Count > 0) _notes.Add("Of the DiffPairsRouting rules only the track widths are checked, not the gaps and uncoupled lengths.");
            if (_index.RulesOf<PcbClearanceRule>("BoardOutlineClearance").Count > 0) _notes.Add("BoardOutlineClearance rules are checked for copper only, not for the overlays.");
            var copper = _index.CopperLayers;
            var texts = board.Texts.Cast<PcbText>().Count(t => copper.Contains(t.Layer));
            if (texts > 0) _notes.Add($"{texts} text{(texts == 1 ? "" : "s")} on copper layers not checked.");
            foreach (var rule in board.Rules.Where(r => r.Enabled && r.RuleKind is "Clearance" or "BoardOutlineClearance" or "Width" or "RoutingVias" or "HoleSize" or "MinimumAnnularRing" or "HoleToHoleClearance" or "PlaneConnect"))
                if ((PcbScope.Parse(rule.Scope1Expression).Unsupported ?? PcbScope.Parse(rule.Scope2Expression).Unsupported) is { } term)
                    _notes.Add($"Rule {rule.Name} ({rule.RuleKind}) not applied: its scope uses {term}.");
        }

        private void Add(PcbCheckFinding finding) => _findings.Add(finding);

        private CoordPoint Where(object source) => source switch
        {
            PcbPad p => p.Location,
            PcbVia v => v.Location,
            PcbTrack t => new CoordPoint(Coord.FromRaw((t.Start.X.ToRaw() + t.End.X.ToRaw()) / 2), Coord.FromRaw((t.Start.Y.ToRaw() + t.End.Y.ToRaw()) / 2)),
            PcbArc a => a.Center,
            PcbFill f => f.Corner1,
            PcbRegion r when r.Outline.Count > 0 => r.Outline[0],
            _ => default,
        };

        private string Describe(object source) => source switch
        {
            PcbPad p => $"pad {board.PadName(p)}",
            PcbTrack => "track",
            PcbArc => "arc",
            PcbVia => "via",
            PcbFill => "fill",
            PcbRegion r when r.PolygonIndex != 0xFFFF && r.PolygonIndex < board.Polygons.Count => $"pour {((PcbPolygon)board.Polygons[r.PolygonIndex]).Name}",
            PcbRegion => "region",
            PcbPolygon g => $"polygon {g.Name}",
            _ => source.GetType().Name,
        };

        private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
        private static string Net(string? net) => net ?? "no-net";
        private static string Mm(double raw) => (raw / 10000 * 0.0254).ToString("0.000", CultureInfo.InvariantCulture) + " mm";
        private static string At(Pt p) => string.Create(CultureInfo.InvariantCulture, $"({p.X / 10000 * 0.0254:0.00}, {p.Y / 10000 * 0.0254:0.00}) mm");
        private static double Distance(CoordPoint a, CoordPoint b) =>
            Math.Sqrt(Math.Pow(a.X.ToRaw() - (double)b.X.ToRaw(), 2) + Math.Pow(a.Y.ToRaw() - (double)b.Y.ToRaw(), 2));
    }
}
