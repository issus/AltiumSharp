using Clipper2Lib;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    /// <summary>
    /// Pours a polygon as Altium Designer does: fills its outline with copper on its layer, on the board and clear
    /// of its edge, of copper of other nets by the Clearance rules, and of keepouts and polygon cutouts; joins the
    /// pads and vias of its net as its PolygonConnect rule says (direct, thermal relief spokes, or not at all);
    /// pours over the tracks and other copper of its net; and then drops narrow necks, copper joined to none of
    /// its net (dead copper) and small islands, as the polygon's settings say. The copper is stored as Altium
    /// stores a pour: one region a piece, each with its shape-based twin. Its earlier copper goes first; other
    /// polygons' copper stays and is kept clear of.
    /// </summary>
    /// <param name="polygon">A polygon on the board.</param>
    /// <returns>The pieces of copper poured, empty when none is left.</returns>
    /// <exception cref="ArgumentException">The polygon is not on the board.</exception>
    /// <exception cref="NotSupportedException">The polygon is hatched: only solid pours are made.</exception>
    public IReadOnlyList<PcbRegion> Pour(PcbPolygon polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        var i = _polygons.IndexOf(polygon);
        if (i < 0) throw new ArgumentException("The polygon is not on this board.", nameof(polygon));
        ThrowIfHatched(polygon);
        RemovePour(polygon);
        var index = new PcbRuleIndex(this);
        return PcbPourer.Pour(this, index, PcbCopper.Shapes(this, index), polygon, i);
    }

    /// <summary>
    /// Pours every polygon on the board, as Altium's Repour All does: all their copper goes, then each polygon is
    /// poured in pour order (<see cref="PcbPolygon.PourIndex"/>, then board order), clear of those poured before it.
    /// Hidden (shelved) polygons, keepouts, polygons on layers that are not copper and those with no copper
    /// (<c>HatchStyle</c> <c>None</c>) are passed over.
    /// </summary>
    /// <returns>The pieces of copper poured.</returns>
    /// <exception cref="NotSupportedException">A polygon to pour is hatched: only solid pours are made. Nothing is
    /// changed.</exception>
    public IReadOnlyList<PcbRegion> PourAll()
        => PourInTurn(_polygons, _polygons.ToHashSet());

    /// <summary>
    /// Pours some of the board's polygons again, as <see cref="PourAll"/> does all: their copper goes, then each is poured in
    /// pour order, clear of those poured before it and of the copper the others have, which stays as it is.
    /// </summary>
    /// <param name="polygons">The polygons. Those <see cref="PourAll"/> passes over are passed over here.</param>
    /// <returns>The pieces of copper poured.</returns>
    /// <exception cref="ArgumentException">A polygon is not on the board. Nothing is changed.</exception>
    /// <exception cref="NotSupportedException">A polygon to pour is hatched: only solid pours are made. Nothing is changed.</exception>
    public IReadOnlyList<PcbRegion> Pour(IEnumerable<PcbPolygon> polygons)
    {
        ArgumentNullException.ThrowIfNull(polygons);
        var some = polygons.ToHashSet();
        if (some.Any(p => !_polygons.Contains(p))) throw new ArgumentException("A polygon is not on this board.", nameof(polygons));
        return PourInTurn(_polygons.Where(p => some.Contains(p) && !p.IsHidden).ToList(), some);
    }

    private List<PcbRegion> PourInTurn(IReadOnlyList<PcbPolygon> doomed, HashSet<PcbPolygon> wanted)
    {
        var index = new PcbRuleIndex(this);
        var copper = index.CopperLayers;
        var order = _polygons.Select((p, i) => (Polygon: p, Index: i))
            .Where(x => wanted.Contains(x.Polygon) && !x.Polygon.IsHidden && !x.Polygon.IsKeepout && copper.Contains(x.Polygon.Layer) && !IsOutlineOnly(x.Polygon))
            .OrderBy(x => x.Polygon.PourIndex).ThenBy(x => x.Index).ToList();
        foreach (var (polygon, _) in order) ThrowIfHatched(polygon);
        foreach (var polygon in doomed) RemovePour(polygon);
        var poured = new List<PcbRegion>();
        var shapes = PcbCopper.Shapes(this, index);   // the board's copper, with each pour's added as it is poured
        foreach (var (polygon, i) in order)
        {
            var regions = PcbPourer.Pour(this, index, shapes, polygon, i);
            shapes.AddRange(PcbCopper.RegionShapes(this, index, regions));
            poured.AddRange(regions);
        }
        return poured;
    }

    /// <summary>Removes a polygon's poured copper (its regions and their twins), leaving its outline.</summary>
    /// <param name="polygon">A polygon on the board.</param>
    /// <returns>The number of pieces removed.</returns>
    public int RemovePour(PcbPolygon polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        var i = _polygons.IndexOf(polygon);
        if (i < 0) return 0;
        var doomed = _regions.Where(r => r.PolygonIndex == i).ToList();
        foreach (var region in doomed) RemoveRegion(region);
        return doomed.Count;
    }

    private static bool IsOutlineOnly(PcbPolygon polygon) => string.Equals(polygon.HatchStyle, "None", StringComparison.OrdinalIgnoreCase);

    private static void ThrowIfHatched(PcbPolygon polygon)
    {
        if (!string.Equals(polygon.HatchStyle, "Solid", StringComparison.OrdinalIgnoreCase) && !IsOutlineOnly(polygon))
            throw new NotSupportedException($"Polygon {polygon.Name} is hatched ({polygon.HatchStyle}): only solid polygons are poured.");
    }

    /// <summary>
    /// The PolygonConnect rule between a pad or via and a polygon, as Altium picks it: of the enabled rules whose
    /// scopes take in the two (either way round), the one with the highest priority.
    /// </summary>
    internal static PcbPolygonConnectRule? PolygonConnectRuleIn(PcbRuleIndex index, PcbScopeSubject item, PcbScopeSubject polygon)
    {
        foreach (var rule in index.RulesOf<PcbPolygonConnectRule>())
        {
            var s1 = PcbScope.Parse(rule.Scope1Expression);
            var s2 = PcbScope.Parse(rule.Scope2Expression);
            if ((s1.Matches(item, index) == true && s2.Matches(polygon, index) == true) || (s1.Matches(polygon, index) == true && s2.Matches(item, index) == true))
                return (PcbPolygonConnectRule)rule;
        }
        return null;
    }
}

// Pours one solid polygon with Clipper2, in raw board units.
internal static class PcbPourer
{

    // How far a spoke reaches past the relief's air gap into the pour.
    private const double SpokeOverlap = 10000;   // 1 mil

    public static List<PcbRegion> Pour(PcbDocument board, PcbRuleIndex index, List<CopperShape> shapes, PcbPolygon polygon, int polygonIndex)
    {
        var layer = polygon.Layer;
        var tolerance = polygon.ArcApproximation > Coord.Zero ? polygon.ArcApproximation.ToRaw() : PcbCopper.RegionArcResolution;
        var subject = index.Subject(polygon);
        var area = PourArea(board, index, polygon, subject, tolerance);
        if (area.Count == 0) return [];

        var bounds = Clipper.GetBounds(area);
        var maxGap = index.RulesOf<PcbClearanceRule>("Clearance").Cast<PcbClearanceRule>().Select(r => (double)r.LargestGap.ToRaw()).DefaultIfEmpty(0).Max();
        var holesMatter = index.RulesOf<PcbClearanceRule>("Clearance").Cast<PcbClearanceRule>().Any(r => r.HoleToCopper is not null);
        var reach = maxGap + tolerance + 100000;
        bool Near(CopperShape s) => s.MaxX >= bounds.left - reach && s.MinX <= bounds.right + reach && s.MaxY >= bounds.top - reach && s.MinY <= bounds.bottom + reach;

        var pourOver = polygon.PourOver && polygon.PourOverStyle != 0;
        var cuts = new Paths64();       // where this pour may not go
        var foreign = new Paths64();    // of those, the cuts round copper of other nets and keepouts: spokes and joins stay out too
        var joins = new Paths64();      // copper of its own net it pours over or joins directly
        var reliefs = new List<(CopperShape Shape, PcbPolygonConnection Rule)>();

        foreach (var shape in shapes)
        {
            if (shape.Layer != layer || !Near(shape)) continue;
            if (shape.Source is PcbRegion r && r.PolygonIndex == polygonIndex) continue;
            var sameNet = polygon.Net is { Length: > 0 } net && string.Equals(shape.Net, net, StringComparison.OrdinalIgnoreCase);
            if (!sameNet)
            {
                foreign.AddRange(Grow(shape, Gap(index, subject, shape.Source, false) + tolerance, tolerance));
                if (holesMatter && PcbDocument.ClearanceRuleIn(index, subject, index.Subject(shape.Source))?.HoleGap("Poly") is { } toHole && PcbCopper.HoleShape(board, index, shape) is { } hole)
                    foreign.AddRange(Grow(hole, toHole.ToRaw() + tolerance, tolerance));
                continue;
            }
            // Another pour of its net: poured over, but no connection (a piece reaching only that is dead copper).
            if (shape.Source is PcbRegion { PolygonIndex: not 0xFFFF }) continue;
            if (shape.Source is PcbPad or PcbVia)
            {
                var rule = PcbDocument.PolygonConnectRuleIn(index, index.Subject(shape.Source), subject)?.ConnectionFor(shape.Source);
                switch (rule?.ConnectStyle.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant())
                {
                    case "RELIEF":
                        cuts.AddRange(Grow(shape, rule.AirGapWidth.ToRaw() + tolerance, tolerance));
                        reliefs.Add((shape, rule));
                        break;
                    case "NOCONNECT":
                        cuts.AddRange(Grow(shape, Gap(index, subject, shape.Source, true) + tolerance, tolerance));
                        break;
                    default:   // Direct, and no rule at all
                        joins.AddRange(Grow(shape, 0, tolerance));
                        break;
                }
            }
            else if (pourOver)
                joins.AddRange(Grow(shape, 0, tolerance));
            else
                cuts.AddRange(Grow(shape, Gap(index, subject, shape.Source, true) + tolerance, tolerance));
        }

        foreach (var (keepout, source) in Keepouts(board, index, layer))
            foreach (var g in Grow(keepout, Gap(index, subject, source, false) + tolerance, tolerance)) foreign.Add(g);
        foreach (var (hole, source) in BareHoles(board, index, layer))
            foreach (var g in Grow(hole, Gap(index, subject, source, false, "Hole") + tolerance, tolerance)) foreign.Add(g);

        foreign = Clipper.Union(foreign, FillRule.NonZero);
        var poured = Clipper.Difference(area, Clipper.Union(cuts, foreign, FillRule.NonZero), FillRule.NonZero);
        if (polygon.RemoveNarrowNecks && polygon.NeckWidthThreshold > Coord.Zero)
            poured = RemoveNecks(poured, polygon.NeckWidthThreshold.ToRaw(), tolerance);

        // Copper of its net it pours over stays out of the air gaps round relief pads, as Altium pours it.
        var anchors = Clipper.Difference(Clipper.Union(joins, FillRule.NonZero), Clipper.Union(cuts, FillRule.NonZero), FillRule.NonZero);
        foreach (var (shape, rule) in reliefs)
            foreach (var spoke in Spokes(shape, rule, tolerance))
            {
                var box = Clipper.GetBounds(spoke);
                if (Overlaps(spoke, Clipper.RectClip(box, foreign))) continue;    // would come too near other copper
                if (!Overlaps(spoke, Clipper.RectClip(box, poured))) continue;    // reaches no copper of the pour
                anchors.AddRange(spoke);
            }
        anchors = Clipper.Intersect(Clipper.Union(anchors, FillRule.NonZero), area, FillRule.NonZero);
        var copper = Clipper.Difference(Clipper.Union(poured, anchors, FillRule.NonZero), foreign, FillRule.NonZero);

        var regions = new List<PcbRegion>();
        foreach (var (outer, holes) in Pieces(copper))
        {
            var piece = new Paths64 { outer };
            piece.AddRange(holes);
            var pieceArea = Clipper.Area(piece);
            var box = Clipper.GetBounds(piece);
            if (!Overlaps(piece, Clipper.RectClip(box, poured))) continue;                                     // only its own net's copper
            if (polygon.RemoveDead && !Overlaps(piece, Clipper.RectClip(box, anchors))) continue;
            if (polygon.RemoveIslandsByArea && (decimal)Math.Abs(pieceArea) < polygon.AreaThreshold) continue;
            regions.Add(Region(polygon, polygonIndex, regions.Count, outer, holes, tolerance));
        }
        foreach (var region in regions) board.AddRegion(region);
        return regions;
    }

    // The polygon's outline, on the board and clear of its edge and cut-outs, less polygon cutouts on its layer.
    private static Paths64 PourArea(PcbDocument board, PcbRuleIndex index, PcbPolygon polygon, PcbScopeSubject subject, double tolerance)
    {
        var outline = Ring(Outline(polygon));
        if (outline.Count < 3) return [];
        var area = Clipper.Union(new Paths64 { outline }, FillRule.NonZero);

        var edge = board.GetBoardOutline();
        if (edge.Count >= 3)
        {
            var rule = index.RulesOf<PcbClearanceRule>("BoardOutlineClearance").Cast<PcbClearanceRule>()
                .FirstOrDefault(r => PcbScope.Parse(r.Scope1Expression).Matches(subject, index) == true || PcbScope.Parse(r.Scope2Expression).Matches(subject, index) == true);
            var gap = rule?.Gap.ToRaw() ?? 0;
            var boardArea = Clipper.Union(new Paths64 { Ring(edge) }, FillRule.NonZero);
            var cutouts = new Paths64(board.Regions.Cast<PcbRegion>().Where(r => r.IsBoardCutout == true && r.Outline.Count >= 3).Select(r => Ring(r.Outline)));
            if (gap > 0)
            {
                boardArea = Clipper.InflatePaths(boardArea, -gap, JoinType.Round, EndType.Polygon, 2, tolerance);
                cutouts = Clipper.InflatePaths(Clipper.Union(cutouts, FillRule.NonZero), gap, JoinType.Round, EndType.Polygon, 2, tolerance);
            }
            area = Clipper.Intersect(area, Clipper.Difference(boardArea, cutouts, FillRule.NonZero), FillRule.NonZero);
        }

        var polygonCutouts = new Paths64(board.Regions.Cast<PcbRegion>()
            .Where(r => r.Kind == 1 && r.Layer == polygon.Layer && r.Outline.Count >= 3)
            .Select(r => Ring(r.Outline)));
        return polygonCutouts.Count == 0 ? area : Clipper.Difference(area, polygonCutouts, FillRule.NonZero);
    }

    private static bool Overlaps(Paths64 a, Paths64 b) => b.Count > 0 && Clipper.Area(Clipper.Intersect(a, b, FillRule.NonZero)) > 0;

    // A polygon's outline with its arcs flattened.
    private static IReadOnlyList<CoordPoint> Outline(PcbPolygon polygon)
    {
        var vertices = polygon.OutlineVertices;
        if (vertices.Count == 0 || vertices.All(v => v.Kind == 0)) return polygon.Vertices;
        var edges = vertices.Select(v => v.Kind == 0
            ? PcbBoardOutline.Edge.Line(new CoordPoint(v.X, v.Y))
            : PcbBoardOutline.Edge.Arc(new CoordPoint(v.X, v.Y), new CoordPoint(v.CenterX, v.CenterY), v.Radius, v.StartAngle, v.EndAngle)).ToList();
        if (edges.Count > 1 && edges[0].Point == edges[^1].Point) edges.RemoveAt(edges.Count - 1);
        return PcbBoardOutline.Parse(PcbBoardOutline.ToParameters(edges).ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    // The clearance a pour keeps from a primitive, by the Clearance rules (with no rule, none). For copper of its own
    // net that it neither pours over nor joins, the rule for copper of another net.
    // Of the clearance matrix, the entry for the polygon and the primitive's kind (or `kind`, for a bare hole).
    private static double Gap(PcbRuleIndex index, PcbScopeSubject polygon, object source, bool sameNet, string? kind = null)
    {
        var other = index.Subject(source);
        if (sameNet) polygon = polygon with { Net = null };
        return PcbDocument.ClearanceRuleIn(index, polygon, other)?.GapBetweenKinds("Poly", kind ?? PcbClearanceRule.ObjectKind(source)).ToRaw() ?? 0;
    }

    // Keepouts the pour must stay out of on a layer: keepout copper on it, and anything on the Keep-Out layer.
    private static IEnumerable<(CopperShape Shape, object Source)> Keepouts(PcbDocument board, PcbRuleIndex index, int layer)
    {
        const int KeepOutLayer = 56;
        static bool Restricts(int? restrictions) => restrictions is null || (restrictions.Value & 4) != 0;   // bit 2: copper
        foreach (var t in board.Tracks.Cast<PcbTrack>().Where(t => (t.IsKeepout && t.Layer == layer || t.Layer == KeepOutLayer) && Restricts(t.KeepoutRestrictions)))
            yield return (new CopperShape { Source = t, Layer = layer, Lines = [(Pt.Of(t.Start), Pt.Of(t.End))], Radius = t.Width.ToRaw() / 2.0 }.Measure(), t);
        foreach (var a in board.Arcs.Cast<PcbArc>().Where(a => a.IsKeepout && a.Layer == layer || a.Layer == KeepOutLayer))
            yield return (new CopperShape { Source = a, Layer = layer, Lines = PcbCopper.ArcLines(a), Radius = a.Width.ToRaw() / 2.0 }.Measure(), a);
        foreach (var f in board.Fills.Cast<PcbFill>().Where(f => f.IsKeepout && f.Layer == layer || f.Layer == KeepOutLayer))
        {
            var c = (Pt.Of(f.Corner1) + Pt.Of(f.Corner2)) * 0.5;
            var h = (Pt.Of(f.Corner2) - Pt.Of(f.Corner1)) * 0.5;
            var corners = new[] { new Pt(-h.X, -h.Y), new Pt(h.X, -h.Y), new Pt(h.X, h.Y), new Pt(-h.X, h.Y) }.Select(q => c + q.Rotate(f.Rotation)).ToArray();
            yield return (new CopperShape { Source = f, Layer = layer, Areas = [new CopperArea(corners)] }.Measure(), f);
        }
        foreach (var r in board.Regions.Cast<PcbRegion>().Where(r => (r.IsKeepout && r.Layer == layer || r.Layer == KeepOutLayer && r.IsBoardCutout != true) && r.Outline.Count >= 3 && Restricts(r.KeepoutRestrictions)))
            yield return (new CopperShape { Source = r, Layer = layer, Areas = [new CopperArea(r.Outline.Select(Pt.Of).ToArray(), r.Holes.Where(h => h.Count >= 3).Select(h => h.Select(Pt.Of).ToArray()).ToArray())] }.Measure(), r);
    }

    // Holes through a layer with no copper round them there: unplated holes, and plated ones whose pad has none on it.
    private static IEnumerable<(CopperShape Shape, object Source)> BareHoles(PcbDocument board, PcbRuleIndex index, int layer)
    {
        var copper = index.CopperLayers;
        foreach (var pad in board.Pads.Cast<PcbPad>().Where(p => p.Layer == 74 && p.HoleSize > Coord.Zero))
        {
            if (pad.IsPlated && !PcbCopper.IsAllHole(pad, layer, copper) && PcbCopper.PadShape(pad, layer, copper) is not null) continue;
            var hole = board.HoleOf(pad, index);
            yield return (new CopperShape { Source = pad, Layer = layer, Lines = [(Pt.Of(hole.Start), Pt.Of(hole.End))], Radius = hole.Diameter.ToRaw() / 2.0 }.Measure(), pad);
        }
    }

    // Thermal relief spokes from a pad or via across its air gap, a little into the pour.
    private static IEnumerable<Paths64> Spokes(CopperShape shape, PcbPolygonConnection rule, double tolerance)
    {
        var width = rule.ReliefConductorWidth.ToRaw();
        if (width <= 0 || rule.ReliefEntries <= 0) yield break;
        var gap = rule.AirGapWidth.ToRaw() + tolerance;
        var reach = Grow(shape, gap + SpokeOverlap, tolerance);   // as Altium draws them: across the pad, to just past the gap
        var centre = new Pt((shape.MinX + shape.MaxX) / 2, (shape.MinY + shape.MaxY) / 2);
        var length = Math.Max(shape.MaxX - shape.MinX, shape.MaxY - shape.MinY) + gap + 2 * SpokeOverlap;
        var rotation = shape.Source is PcbPad pad ? pad.Rotation : 0;
        var first = rule.PolygonReliefAngle.StartsWith("45", StringComparison.Ordinal) ? 45.0 : 0.0;
        var step = rule.ReliefEntries == 2 ? 180.0 : 360.0 / rule.ReliefEntries;
        for (var k = 0; k < rule.ReliefEntries; k++)
        {
            var dir = new Pt(1, 0).Rotate(rotation + first + k * step);
            var side = new Pt(-dir.Y, dir.X) * (width / 2);
            var tip = centre + dir * length;
            var bar = new Path64 { P(centre - side), P(tip - side), P(tip + side), P(centre + side) };
            if (!Clipper.IsPositive(bar)) bar.Reverse();
            var spoke = Clipper.Intersect(new Paths64 { bar }, reach, FillRule.NonZero);
            if (spoke.Count > 0) yield return spoke;
        }
    }

    // Takes away copper narrower than the width: what a disc that wide cannot reach, moving inside the copper. (Its
    // outer corners are rounded to half the width, a sliver of copper each.)
    private static Paths64 RemoveNecks(Paths64 copper, double width, double tolerance)
    {
        var shrunk = Clipper.InflatePaths(copper, -width / 2, JoinType.Round, EndType.Polygon, 2, tolerance);
        var opened = Clipper.InflatePaths(shrunk, width / 2, JoinType.Round, EndType.Polygon, 2, tolerance);
        return Clipper.Intersect(copper, opened, FillRule.NonZero);
    }

    // A shape's copper grown by a distance (shrunk, for a negative one), as closed paths with outers positive.
    internal static Paths64 Grow(CopperShape shape, double by, double tolerance)
    {
        var d = shape.Radius + by;
        var result = new Paths64();
        foreach (var (a, b) in shape.Lines)
        {
            if (d <= 0) continue;
            if (Math.Abs(a.X - b.X) < 1 && Math.Abs(a.Y - b.Y) < 1) result.Add(Circle(a, d, tolerance));
            else result.AddRange(Clipper.InflatePaths(new Paths64 { new Path64 { P(a), P(b) } }, d, JoinType.Round, EndType.Round, 2, tolerance));
        }
        foreach (var area in shape.Areas)
        {
            var rings = new Paths64 { Oriented(area.Outer, true) };
            // An outline that crosses itself, as some teardrops' do, runs the other way round in part, and that part would shrink.
            if (shape.Source is PcbRegion { PolygonIndex: 0xFFFF }) rings = Clipper.Union(rings, FillRule.NonZero);
            foreach (var hole in area.Holes) rings.Add(Oriented(hole, false));
            if (Math.Abs(d) < 1) result.AddRange(Clipper.Union(rings, FillRule.NonZero));
            else result.AddRange(Clipper.InflatePaths(rings, d, JoinType.Round, EndType.Polygon, 2, tolerance));
        }
        return result;
    }

    private static Path64 Circle(Pt centre, double radius, double tolerance)
    {
        var step = radius <= tolerance ? Math.PI / 4 : 2 * Math.Acos(1 - tolerance / radius);
        var n = Math.Clamp((int)Math.Ceiling(2 * Math.PI / step), 8, 720);
        var path = new Path64(n);
        for (var k = 0; k < n; k++)
            path.Add(P(centre + new Pt(radius, 0).Rotate(360.0 * k / n)));
        return path;
    }

    private static Path64 Oriented(Pt[] ring, bool positive)
    {
        var path = new Path64(ring.Select(P));
        if (Clipper.IsPositive(path) != positive) path.Reverse();
        return path;
    }

    private static Path64 Ring(IEnumerable<CoordPoint> points)
    {
        var path = new Path64(points.Select(p => new Point64(p.X.ToRaw(), p.Y.ToRaw())));
        if (path.Count > 1 && path[0] == path[^1]) path.RemoveAt(path.Count - 1);
        if (!Clipper.IsPositive(path)) path.Reverse();
        return path;
    }

    private static Point64 P(Pt p) => new((long)Math.Round(p.X), (long)Math.Round(p.Y));

    // Each piece of copper: an outer ring and its holes (islands inside a hole are pieces of their own).
    private static IEnumerable<(Path64 Outer, List<Path64> Holes)> Pieces(Paths64 copper)
    {
        var tree = new PolyTree64();
        var clipper = new Clipper64();
        clipper.AddSubject(copper);
        clipper.Execute(ClipType.Union, FillRule.NonZero, tree);
        var pending = new Stack<PolyPath64>();
        for (var k = 0; k < tree.Count; k++) pending.Push((PolyPath64)tree[k]);
        var found = new List<(Path64, List<Path64>)>();
        while (pending.Count > 0)
        {
            var outer = pending.Pop();
            var holes = new List<Path64>();
            for (var k = 0; k < outer.Count; k++)
            {
                var hole = (PolyPath64)outer[k];
                holes.Add(hole.Polygon!);
                for (var m = 0; m < hole.Count; m++) pending.Push((PolyPath64)hole[m]);
            }
            found.Add((outer.Polygon!, holes));
        }
        // Largest first, as Altium numbers a pour's pieces.
        return found.OrderByDescending(f => Math.Abs(Clipper.Area(f.Item1)));
    }

    private static PcbRegion Region(PcbPolygon polygon, int polygonIndex, int piece, Path64 outer, List<Path64> holes, double tolerance)
    {
        var region = new PcbRegion
        {
            Layer = polygon.Layer,
            Kind = 0,
            PolygonIndex = (ushort)polygonIndex,
            SubPolyIndex = piece,
            ArcApproximation = Coord.FromRaw((int)Math.Round(tolerance)),
        };
        foreach (var p in outer) region.AddPoint(new CoordPoint(Coord.FromRaw(checked((int)p.X)), Coord.FromRaw(checked((int)p.Y))));
        foreach (var hole in holes)
            region.Holes.Add(hole.Select(p => new CoordPoint(Coord.FromRaw(checked((int)p.X)), Coord.FromRaw(checked((int)p.Y)))).ToList());
        return region;
    }
}
