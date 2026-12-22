using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// Turns outline edges into the form Altium stores.
internal static class PcbOutlineEdges
{
    // As Altium stores an edge: an arc's radius and its anticlockwise start and end angles, either end its start.
    private static PcbBoardOutline.Edge ToAltium(PcbOutlineEdge edge, CoordPoint next)
    {
        var start = edge.Start;
        if (edge.Center is not { } c) return PcbBoardOutline.Edge.Line(start);
        double R(CoordPoint p) => Math.Sqrt(Math.Pow((p.X - c.X).ToRaw(), 2) + Math.Pow((p.Y - c.Y).ToRaw(), 2));
        var radius = R(start);
        if (radius < 1 || Math.Abs(R(next) - radius) > 10000)   // 1 mil
            throw new ArgumentException($"The arc from {start} about {c} does not end the same distance from its centre ({next}).");
        double A(CoordPoint p) => (Math.Atan2((p.Y - c.Y).ToRaw(), (p.X - c.X).ToRaw()) * 180 / Math.PI + 360) % 360;
        var (from, to) = edge.Clockwise ? (A(next), A(start)) : (A(start), A(next));
        if (Math.Abs(from - to) < 1e-9) throw new ArgumentException($"The arc from {start} about {c} ends where it starts.");
        return PcbBoardOutline.Edge.Arc(start, c, Coord.FromRaw((int)Math.Round(radius)), Math.Round(from, 6), Math.Round(to, 6));
    }

    public static List<PcbBoardOutline.Edge> ToAltium(IReadOnlyList<PcbOutlineEdge> edges)
    {
        var list = edges.ToList();
        if (list.Count > 1 && !list[^1].IsArc && list[^1].Start == list[0].Start) list.RemoveAt(list.Count - 1);
        if (list.Count < 2 || list.Count < 3 && !list.Any(e => e.IsArc))
            throw new ArgumentException("An outline needs at least three corners, or two with an arc between them.", nameof(edges));
        return list.Select((e, i) => ToAltium(e, list[(i + 1) % list.Count].Start)).ToList();
    }
}
