using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// A point in raw board units (doubles, so arcs and offsets keep their fractions).
internal readonly record struct Pt(double X, double Y)
{
    public static Pt Of(CoordPoint p) => new(p.X.ToRaw(), p.Y.ToRaw());
    public CoordPoint ToCoordPoint() => new(Coord.FromRaw(checked((int)Math.Round(X))), Coord.FromRaw(checked((int)Math.Round(Y))));
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double k) => new(a.X * k, a.Y * k);
    public Pt Rotate(double degrees)
    {
        if (degrees == 0) return this;
        var r = degrees * Math.PI / 180;
        double c = Math.Cos(r), s = Math.Sin(r);
        return new Pt(X * c - Y * s, X * s + Y * c);
    }
}

// A filled area: an outer ring with holes (rings without a repeated closing vertex).
internal sealed class CopperArea
{
    public CopperArea(Pt[] outer, Pt[][]? holes = null)
    {
        Outer = outer;
        Holes = holes ?? [];
        var edges = new List<(Pt, Pt)>();
        foreach (var ring in Holes.Prepend(Outer))
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                edges.Add((ring[j], ring[i]));
        Edges = edges.ToArray();
        MaxX = Outer.Max(q => q.X);
        if (Edges.Length > 16) _index = new EdgeGrid(Edges);
    }

    private double MaxX { get; }

    public Pt[] Outer { get; }
    public Pt[][] Holes { get; }
    public (Pt A, Pt B)[] Edges { get; }
    private readonly EdgeGrid? _index;

    public bool Contains(Pt p)
    {
        if (_index is null) return InRing(Outer, p) && !Holes.Any(h => InRing(h, p));
        // Count the edges (outer and holes alike) a ray to the right crosses, looking only at those near it.
        var inside = false;
        foreach (var (a, b) in _index.Query(p.X, p.Y, MaxX, p.Y))
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        return inside;
    }

    // How near a shape's copper comes to this area's edges, looking no further than reach (beyond, MaxValue).
    public (double Gap, Pt At) GapToEdges(CopperShape shape, double reach)
    {
        var limit = reach + shape.Radius;
        var best = (Gap: double.MaxValue, At: default(Pt));
        foreach (var (p, q) in shape.Lines.Concat(shape.Areas.SelectMany(a => a.Edges)))
            foreach (var (a, b) in EdgesNear(Math.Min(p.X, q.X) - limit, Math.Min(p.Y, q.Y) - limit, Math.Max(p.X, q.X) + limit, Math.Max(p.Y, q.Y) + limit))
            {
                var (d, pa, pb) = CopperShape.SegmentDistance(p, q, a, b);
                if (d - shape.Radius < best.Gap) best = (d - shape.Radius, new Pt((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2));
            }
        return best;
    }

    // The edges that may come within reach of a box (all of them, for a small area).
    public IEnumerable<(Pt A, Pt B)> EdgesNear(double minX, double minY, double maxX, double maxY) =>
        _index is null ? Edges : _index.Query(minX, minY, maxX, maxY);

    public static bool InRing(Pt[] ring, Pt p)
    {
        var inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y)
                && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    // A uniform grid of buckets over a large area's edges, so a nearby shape looks at the few edges near it.
    private sealed class EdgeGrid
    {
        private readonly (Pt A, Pt B)[] _edges;
        private readonly List<int>[] _cells;
        private readonly int _n;
        private readonly double _x0, _y0, _cw, _ch;
        private readonly int[] _stamp;
        private int _query;

        public EdgeGrid((Pt A, Pt B)[] edges)
        {
            _edges = edges;
            _stamp = new int[edges.Length];
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var (a, b) in edges)
            {
                minX = Math.Min(minX, Math.Min(a.X, b.X)); maxX = Math.Max(maxX, Math.Max(a.X, b.X));
                minY = Math.Min(minY, Math.Min(a.Y, b.Y)); maxY = Math.Max(maxY, Math.Max(a.Y, b.Y));
            }
            _n = Math.Clamp((int)Math.Sqrt(edges.Length / 2.0), 2, 256);
            _x0 = minX; _y0 = minY;
            _cw = Math.Max(1, (maxX - minX) / _n); _ch = Math.Max(1, (maxY - minY) / _n);
            _cells = new List<int>[_n * _n];
            for (var e = 0; e < edges.Length; e++)
            {
                var (a, b) = edges[e];
                var (c0, r0, c1, r1) = Span(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
                for (var r = r0; r <= r1; r++)
                    for (var c = c0; c <= c1; c++)
                        (_cells[r * _n + c] ??= new List<int>()).Add(e);
            }
        }

        private (int, int, int, int) Span(double minX, double minY, double maxX, double maxY) =>
            (Math.Clamp((int)((minX - _x0) / _cw), 0, _n - 1), Math.Clamp((int)((minY - _y0) / _ch), 0, _n - 1),
             Math.Clamp((int)((maxX - _x0) / _cw), 0, _n - 1), Math.Clamp((int)((maxY - _y0) / _ch), 0, _n - 1));

        public IEnumerable<(Pt A, Pt B)> Query(double minX, double minY, double maxX, double maxY)
        {
            var stamp = ++_query;
            var (c0, r0, c1, r1) = Span(minX, minY, maxX, maxY);
            for (var r = r0; r <= r1; r++)
                for (var c = c0; c <= c1; c++)
                    if (_cells[r * _n + c] is { } cell)
                        foreach (var e in cell)
                            if (_stamp[e] != stamp)
                            {
                                _stamp[e] = stamp;
                                yield return _edges[e];
                            }
        }
    }
}

// One primitive's copper on one layer: lines (a point is a zero-length line) and filled areas, grown by a radius.
// A track is its centre line grown by half its width; a rounded-rectangle pad its inner rectangle grown by the corner
// radius. Distances between shapes are exact for that form.
internal sealed class CopperShape
{
    public required object Source { get; init; }        // the primitive (a custom pad shape's pad; a pour's region)
    public required int Layer { get; init; }
    public string? Net { get; init; }
    public PcbComponent? Component { get; init; }
    public (Pt A, Pt B)[] Lines { get; init; } = [];
    public CopperArea[] Areas { get; init; } = [];
    public double Radius { get; init; }
    public double Slack { get; init; }                   // how far the stored shape may stray inside the true one (flattened arcs)
    public double MinX { get; private set; }
    public double MinY { get; private set; }
    public double MaxX { get; private set; }
    public double MaxY { get; private set; }

    public CopperShape Measure()
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Add(Pt p) { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); }
        foreach (var (a, b) in Lines) { Add(a); Add(b); }
        foreach (var area in Areas) foreach (var p in area.Outer) Add(p);
        (MinX, MinY, MaxX, MaxY) = (minX - Radius, minY - Radius, maxX + Radius, maxY + Radius);
        return this;
    }

    // Points of this shape's core that tell whether it lies inside another's area: line ends and area vertices.
    private IEnumerable<Pt> Probes()
    {
        foreach (var (a, b) in Lines) { yield return a; yield return b; }
        foreach (var area in Areas) yield return area.Outer[0];
    }

    // The gap between two shapes' copper (negative or zero where they touch) and the nearest points, looking no
    // further than a gap of `reach`: farther apart, the gap returned is only known to be more than reach.
    public static (double Gap, Pt At) Gap(CopperShape a, CopperShape b, double reach)
    {
        var limit = reach + a.Radius + b.Radius;   // the core distance beyond which nothing matters
        foreach (var p in a.Probes())
            foreach (var area in b.Areas)
                if (area.Contains(p)) return (-b.Radius - a.Radius, p);
        foreach (var p in b.Probes())
            foreach (var area in a.Areas)
                if (area.Contains(p)) return (-b.Radius - a.Radius, p);

        var best = double.MaxValue;
        Pt at = default;
        foreach (var (p1, q1) in a.CoreEdges(b, limit))
        {
            foreach (var (p2, q2) in b.CoreEdgesNear(p1, q1, limit))
            {
                var (d, pa, pb) = SegmentDistance(p1, q1, p2, q2);
                if (d < best)
                {
                    best = d;
                    at = new Pt((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2);
                    if (d == 0) return (-a.Radius - b.Radius, at);
                }
            }
        }
        return (best - a.Radius - b.Radius, at);
    }

    // This shape's lines and the edges of its areas that come near the other shape's box.
    private IEnumerable<(Pt A, Pt B)> CoreEdges(CopperShape other, double limit)
    {
        foreach (var line in Lines) yield return line;
        foreach (var area in Areas)
            foreach (var e in area.EdgesNear(other.MinX + other.Radius - limit, other.MinY + other.Radius - limit,
                         other.MaxX - other.Radius + limit, other.MaxY - other.Radius + limit))
                yield return e;
    }

    private IEnumerable<(Pt A, Pt B)> CoreEdgesNear(Pt p, Pt q, double limit)
    {
        foreach (var line in Lines) yield return line;
        foreach (var area in Areas)
            foreach (var e in area.EdgesNear(Math.Min(p.X, q.X) - limit, Math.Min(p.Y, q.Y) - limit, Math.Max(p.X, q.X) + limit, Math.Max(p.Y, q.Y) + limit))
                yield return e;
    }

    // The distance between two segments and the nearest point on each (zero where they cross).
    public static (double D, Pt A, Pt B) SegmentDistance(Pt p1, Pt q1, Pt p2, Pt q2)
    {
        var d1 = q1 - p1;
        var d2 = q2 - p2;
        if (Cross(d1, p2 - p1) * Cross(d1, q2 - p1) < 0 && Cross(d2, p1 - p2) * Cross(d2, q1 - p2) < 0)
        {
            var t = Cross(p2 - p1, d2) / Cross(d1, d2);
            var x = p1 + d1 * t;
            return (0, x, x);
        }
        var best = (D: double.MaxValue, A: p1, B: p2);
        void Try(Pt point, Pt a, Pt b, bool pointOnFirst)
        {
            var closest = Closest(point, a, b);
            var d = Math.Sqrt((point.X - closest.X) * (point.X - closest.X) + (point.Y - closest.Y) * (point.Y - closest.Y));
            if (d < best.D) best = pointOnFirst ? (d, point, closest) : (d, closest, point);
        }
        Try(p1, p2, q2, true);
        Try(q1, p2, q2, true);
        Try(p2, p1, q1, false);
        Try(q2, p1, q1, false);
        return best;
    }

    private static double Cross(Pt a, Pt b) => a.X * b.Y - a.Y * b.X;

    public static Pt Closest(Pt p, Pt a, Pt b)
    {
        var d = b - a;
        var l = d.X * d.X + d.Y * d.Y;
        if (l == 0) return a;
        var t = Math.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / l, 0, 1);
        return a + d * t;
    }
}

// Turns a board's primitives into their copper on each layer.
internal static class PcbCopper
{
    // How far a chord may stray from the arc it stands for, in raw units (0.01 mil).
    public const double ArcTolerance = 100;

    // Altium's resolution for flattening region and outline arcs: 0.5 mil.
    public const double RegionArcResolution = 5000;

    // The hole through a pad's or via's copper, without that copper; null for what has none.
    public static CopperShape? HoleShape(PcbDocument board, PcbRuleIndex index, CopperShape copper)
    {
        PcbHole? hole = copper.Source switch
        {
            PcbVia v when v.HoleSize > Coord.Zero => new PcbHole(v, v.Location, v.Location, v.HoleSize, true, [], copper.Net),
            PcbPad p when p.HoleSize > Coord.Zero => board.HoleOf(p, index),
            _ => null,
        };
        return hole is null ? null : new CopperShape
        {
            Source = copper.Source, Layer = copper.Layer, Net = copper.Net, Component = copper.Component, Lines = [(Pt.Of(hole.Start), Pt.Of(hole.End))], Radius = hole.Diameter.ToRaw() / 2.0,
        }.Measure();
    }

    public static List<CopperShape> Shapes(PcbDocument board, PcbRuleIndex index)
    {
        var copper = index.CopperLayers;
        var isCopper = new HashSet<int>(copper);
        var shapes = new List<CopperShape>();
        PcbComponent? Owner(int i) => i >= 0 && i < board.Components.Count ? (PcbComponent)board.Components[i] : null;
        string? NetOf(string? name, ushort i) => name ?? board.GetNetName(i);

        foreach (var t in board.Tracks.Cast<PcbTrack>().Where(t => isCopper.Contains(t.Layer) && !t.IsKeepout))
            shapes.Add(new CopperShape { Source = t, Layer = t.Layer, Net = NetOf(t.Net, t.NetIndex), Component = Owner(t.ComponentIndex), Lines = [(Pt.Of(t.Start), Pt.Of(t.End))], Radius = t.Width.ToRaw() / 2.0 }.Measure());
        foreach (var a in board.Arcs.Cast<PcbArc>().Where(a => isCopper.Contains(a.Layer) && !a.IsKeepout))
            shapes.Add(new CopperShape { Source = a, Layer = a.Layer, Net = NetOf(a.Net, a.NetIndex), Component = Owner(a.ComponentIndex), Lines = ArcLines(a), Radius = a.Width.ToRaw() / 2.0, Slack = ArcTolerance }.Measure());
        foreach (var v in board.Vias.Cast<PcbVia>().Where(v => !v.IsKeepout))
            foreach (var layer in index.ViaLayers(v))
                shapes.Add(new CopperShape { Source = v, Layer = layer, Net = NetOf(v.Net, v.NetIndex), Component = Owner(v.ComponentIndex), Lines = [(Pt.Of(v.Location), Pt.Of(v.Location))], Radius = v.Diameter.ToRaw() / 2.0 }.Measure());

        var customShapes = board.Regions.Cast<PcbRegion>().Where(r => r.CustomShapeOf is not null).Select(r => r.CustomShapeOf!).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var p in board.Pads.Cast<PcbPad>().Where(p => !p.IsKeepout))
            foreach (var layer in p.Layer == 74 ? copper : isCopper.Contains(p.Layer) ? [p.Layer] : [])
                if (!customShapes.Contains(p) && !IsAllHole(p, layer, copper) && PadShape(p, layer, copper, NetOf(p.Net, p.NetIndex), Owner(p.ComponentIndex)) is { } shape)
                    shapes.Add(shape);

        foreach (var f in board.Fills.Cast<PcbFill>().Where(f => isCopper.Contains(f.Layer) && !f.IsKeepout))
        {
            var c = (Pt.Of(f.Corner1) + Pt.Of(f.Corner2)) * 0.5;
            var h = (Pt.Of(f.Corner2) - Pt.Of(f.Corner1)) * 0.5;
            var corners = new[] { new Pt(-h.X, -h.Y), new Pt(h.X, -h.Y), new Pt(h.X, h.Y), new Pt(-h.X, h.Y) }.Select(q => c + q.Rotate(f.Rotation)).ToArray();
            shapes.Add(new CopperShape { Source = f, Layer = f.Layer, Net = NetOf(f.Net, f.NetIndex), Component = Owner(f.ComponentIndex), Areas = [new CopperArea(corners)] }.Measure());
        }

        shapes.AddRange(RegionShapes(board, index, board.Regions.Cast<PcbRegion>()));
        return shapes;
    }

    // Whether a pad's copper on a layer is no larger than its round hole, which then takes all of it.
    internal static bool IsAllHole(PcbPad pad, int layer, int[] copper)
    {
        if (pad.HoleSize <= Coord.Zero || pad.HoleType != PadHoleType.Round || PadShape(pad, layer, copper) is not { } shape) return false;
        return Math.Max(shape.MaxX - shape.MinX, shape.MaxY - shape.MinY) <= pad.HoleSize.ToRaw() + 1;
    }

    // The copper of regions: copper regions on copper layers, each a shape (a custom pad shape's being its pad's).
    public static IEnumerable<CopperShape> RegionShapes(PcbDocument board, PcbRuleIndex index, IEnumerable<PcbRegion> regions)
    {
        var isCopper = new HashSet<int>(index.CopperLayers);
        PcbComponent? Owner(int i) => i >= 0 && i < board.Components.Count ? (PcbComponent)board.Components[i] : null;
        string? NetOf(string? name, ushort i) => name ?? board.GetNetName(i);
        foreach (var r in regions)
        {
            if (!isCopper.Contains(r.Layer) || r.IsKeepout || r.Kind != 0 || r.IsBoardCutout == true || r.Outline.Count < 3) continue;
            var pour = r.PolygonIndex != 0xFFFF && r.PolygonIndex < board.Polygons.Count ? (PcbPolygon)board.Polygons[r.PolygonIndex] : null;
            object source = (object?)r.CustomShapeOf ?? r;   // each piece of a pour on its own: a dead island joins nothing
            var net = r.CustomShapeOf is { } pad ? NetOf(pad.Net, pad.NetIndex) : pour?.Net ?? NetOf(r.Net, r.NetIndex);
            var area = new CopperArea(r.Outline.Select(Pt.Of).ToArray(), r.Holes.Where(h => h.Count >= 3).Select(h => h.Select(Pt.Of).ToArray()).ToArray());
            // Altium flattens a region's arcs (a pour's clearance round a pad) to chords inside them, at its arc resolution.
            var slack = r.ArcApproximation > Coord.Zero ? r.ArcApproximation.ToRaw() : RegionArcResolution;
            // A board may keep a custom pad's shape apart from the component the pad is of.
            var owner = Owner(r.CustomShapeOf is { ComponentIndex: >= 0 } shaped ? shaped.ComponentIndex : r.ComponentIndex);
            yield return new CopperShape { Source = source, Layer = r.Layer, Net = net, Component = owner, Areas = [area], Slack = slack }.Measure();
        }
    }

    // The arc's centre line as chords no more than ArcTolerance inside it.
    public static (Pt, Pt)[] ArcLines(PcbArc arc)
    {
        var c = Pt.Of(arc.Center);
        double r = arc.Radius.ToRaw();
        var sweep = arc.EndAngle - arc.StartAngle;
        while (sweep <= 0) sweep += 360;
        if (sweep > 360) sweep = 360;
        var step = r <= ArcTolerance ? 90 : 2 * Math.Acos(1 - ArcTolerance / r) * 180 / Math.PI;
        var n = Math.Clamp((int)Math.Ceiling(sweep / step), 1, 720);
        var points = Enumerable.Range(0, n + 1).Select(i => c + new Pt(r, 0).Rotate(arc.StartAngle + sweep * i / n)).ToArray();
        return Enumerable.Range(0, n).Select(i => (points[i], points[i + 1])).ToArray();
    }

    // A pad's copper on one layer, at its offset from the hole and turned with the pad; null where it has none.
    public static CopperShape? PadShape(PcbPad pad, int layer, int[] copper, string? net = null, PcbComponent? component = null)
    {
        PadShape shape;
        CoordPoint size;
        int offsetIndex;
        if (pad.Layer != 74 || layer == copper[0])
        {
            (shape, size, offsetIndex) = (pad.ShapeTop, pad.SizeTop, 0);
        }
        else if (layer == copper[^1])
        {
            (shape, size, offsetIndex) = (pad.ShapeBottom, pad.SizeBottom, 31);
        }
        else
        {
            (shape, size, offsetIndex) = (pad.ShapeMiddle, pad.SizeMiddle, layer - 1);
            if (pad.Mode == 2 && layer >= 2 && layer <= 30 && pad.LayerXSizes[layer - 2] > 0)
            {
                size = new CoordPoint(Coord.FromRaw(pad.LayerXSizes[layer - 2]), Coord.FromRaw(pad.LayerYSizes[layer - 2]));
                if (Enum.IsDefined(typeof(PadShape), (int)pad.InternalLayerShapes[layer - 2]))
                    shape = (PadShape)pad.InternalLayerShapes[layer - 2];
            }
        }
        double sx = size.X.ToRaw(), sy = size.Y.ToRaw();
        if (sx <= 0 || sy <= 0) return null;
        var offset = offsetIndex is >= 0 and < 32 ? new Pt(pad.OffsetXFromHoleCenter[offsetIndex], pad.OffsetYFromHoleCenter[offsetIndex]) : default;
        var centre = Pt.Of(pad.Location);
        Pt Place(Pt local) => centre + (local + offset).Rotate(pad.Rotation);
        double hx = sx / 2, hy = sy / 2;

        switch (shape)
        {
            case Pcb.PadShape.Rectangular:
                return Box(hx, hy, 0);
            case Pcb.PadShape.RoundedRectangle:
                return Box(hx, hy, Math.Min(hx, hy) * Math.Clamp(pad.CornerRadiusPercentage, 0, 100) / 100.0);
            case Pcb.PadShape.Octagonal:
                var cut = Math.Min(sx, sy) / 4;
                var corners = new[]
                {
                    new Pt(hx - cut, -hy), new Pt(hx, -hy + cut), new Pt(hx, hy - cut), new Pt(hx - cut, hy),
                    new Pt(-hx + cut, hy), new Pt(-hx, hy - cut), new Pt(-hx, -hy + cut), new Pt(-hx + cut, -hy),
                };
                return new CopperShape { Source = pad, Layer = layer, Net = net, Component = component, Areas = [new CopperArea(corners.Select(Place).ToArray())] }.Measure();
            default:   // round: a circle, or an obround along its longer side
                return Box(hx, hy, Math.Min(hx, hy));
        }

        // A rectangle with rounded corners: its inner rectangle (a line or point when thin) grown by the radius.
        CopperShape Box(double halfX, double halfY, double radius)
        {
            double ix = halfX - radius, iy = halfY - radius;
            if (ix > 0 && iy > 0)
            {
                var ring = new[] { new Pt(-ix, -iy), new Pt(ix, -iy), new Pt(ix, iy), new Pt(-ix, iy) }.Select(Place).ToArray();
                return new CopperShape { Source = pad, Layer = layer, Net = net, Component = component, Areas = [new CopperArea(ring)], Radius = radius }.Measure();
            }
            var a = ix > 0 ? new Pt(-ix, 0) : iy > 0 ? new Pt(0, -iy) : default;
            return new CopperShape { Source = pad, Layer = layer, Net = net, Component = component, Lines = [(Place(a), Place(a * -1))], Radius = radius }.Measure();
        }
    }
}
