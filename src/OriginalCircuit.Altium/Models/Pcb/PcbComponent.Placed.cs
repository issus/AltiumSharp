using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// The component as the ground and room it takes up, and as IPcbComponent moves it.
public sealed partial class PcbComponent
{
    private const double CourtyardJoin = 0.05;    // millimetres two lines of a courtyard may miss each other by
    private const double ArcStep = 7.5;           // degrees

    void IPcbComponent.Flip() => Flip();

    /// <summary>
    /// The component's courtyard where it stands, as closed outlines: the lines, arcs, regions and fills of its footprint on the
    /// mechanical layer of its side with the layer type Top or Bottom Courtyard, or, when no layer has that type, on one
    /// named a courtyard. Lines that do not close are taken as the box round them. Empty when there are none.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<CoordPoint>> Courtyard
    {
        get
        {
            var mechanical = OwnerDocument?.MechanicalLayers ?? OwnerLibrary?.MechanicalLayers;
            if (mechanical is null) return [];
            var bottom = Layer == 32;
            var layers = mechanical.Layers.Where(l => l.Kind == (bottom ? PcbMechanicalLayerKind.CourtyardBottom : PcbMechanicalLayerKind.CourtyardTop)).Select(l => l.LayerId).ToHashSet();
            if (layers.Count == 0 && !mechanical.Layers.Any(l => l.Kind is PcbMechanicalLayerKind.CourtyardTop or PcbMechanicalLayerKind.CourtyardBottom))
                layers = mechanical.Layers.Where(l => l.Name.Contains("courtyard", StringComparison.OrdinalIgnoreCase)
                    && !l.Name.Contains(bottom ? "top" : "bottom", StringComparison.OrdinalIgnoreCase)).Select(l => l.LayerId).ToHashSet();
            if (layers.Count == 0) return [];

            var loops = new List<IReadOnlyList<CoordPoint>>();
            var lines = new List<List<CoordPoint>>();
            foreach (var child in Children)
                switch (child)
                {
                    case PcbTrack t when layers.Contains(t.Layer): lines.Add([t.Start, t.End]); break;
                    case PcbArc a when layers.Contains(a.Layer): lines.Add(PointsOf(a)); break;
                    case PcbRegion r when layers.Contains(r.Layer) && r.Outline.Count >= 3: loops.Add(r.Outline.ToList()); break;
                    case PcbFill f when layers.Contains(f.Layer):
                        var centre = new CoordPoint((f.Corner1.X + f.Corner2.X) / 2, (f.Corner1.Y + f.Corner2.Y) / 2);
                        loops.Add(new[] { f.Corner1, new CoordPoint(f.Corner2.X, f.Corner1.Y), f.Corner2, new CoordPoint(f.Corner1.X, f.Corner2.Y) }
                            .Select(p => p.RotateAround(centre, f.Rotation)).ToList());
                        break;
                }
            loops.AddRange(Join(lines));
            return loops;
        }
    }

    /// <summary>
    /// The component's 3D bodies where it stands, as solids: each body's outline from its standoff to its overall height.
    /// </summary>
    public IReadOnlyList<PcbSolid> Solids => Children.OfType<PcbComponentBody>().Where(b => b.Outline.Count >= 3 && b.OverallHeight > b.StandoffHeight)
        .Select(b => new PcbSolid(b.Outline.ToList(), b.StandoffHeight, b.OverallHeight, b.BodyProjection == 1 ? PcbSide.Bottom : PcbSide.Top)).ToList();

    private static List<CoordPoint> PointsOf(PcbArc arc)
    {
        var sweep = arc.EndAngle - arc.StartAngle;
        while (sweep <= 0) sweep += 360;
        var n = Math.Max(1, (int)Math.Ceiling(Math.Min(sweep, 360) / ArcStep));
        var from = new CoordPoint(arc.Center.X + arc.Radius, arc.Center.Y);
        return Enumerable.Range(0, n + 1).Select(i => from.RotateAround(arc.Center, arc.StartAngle + sweep * i / n)).ToList();
    }

    // Closed outlines from lines whose ends meet.
    private static IEnumerable<IReadOnlyList<CoordPoint>> Join(List<List<CoordPoint>> lines)
    {
        static double Apart(CoordPoint a, CoordPoint b) => Math.Sqrt(Math.Pow((a.X - b.X).ToMm(), 2) + Math.Pow((a.Y - b.Y).ToMm(), 2));
        var open = new List<CoordPoint>();
        var found = 0;
        var left = lines.Where(l => l.Count > 2 || Apart(l[0], l[^1]) > 0).ToList();
        while (left.Count > 0)
        {
            var path = left[0];
            left.RemoveAt(0);
            while (Apart(path[0], path[^1]) > CourtyardJoin || path.Count < 3)
            {
                var next = left.MinBy(l => Math.Min(Apart(l[0], path[^1]), Apart(l[^1], path[^1])));
                if (next is null || Math.Min(Apart(next[0], path[^1]), Apart(next[^1], path[^1])) > CourtyardJoin) break;
                left.Remove(next);
                if (Apart(next[^1], path[^1]) < Apart(next[0], path[^1])) next.Reverse();
                path.AddRange(next.Skip(1));
            }
            if (path.Count > 3 && Apart(path[0], path[^1]) <= CourtyardJoin)
            {
                path.RemoveAt(path.Count - 1);
                found++;
                yield return path;
            }
            else open.AddRange(path);
        }
        if (found > 0 || open.Count < 2) yield break;
        CoordPoint min = new(open.Min(p => p.X), open.Min(p => p.Y)), max = new(open.Max(p => p.X), open.Max(p => p.Y));
        if (max.X > min.X && max.Y > min.Y) yield return [min, new CoordPoint(max.X, min.Y), max, new CoordPoint(min.X, max.Y)];
    }
}
