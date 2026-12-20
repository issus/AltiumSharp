using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// One edge of an outline (a board's, or a polygon's): from <see cref="Start"/> to the start of the next edge (the
/// last edge closing back to the first), straight, or an arc about <see cref="Center"/> when it has one. An arc's
/// two ends must be the same distance from its centre.
/// </summary>
/// <param name="Start">Where the edge starts.</param>
/// <param name="Center">The centre of an arc edge; null for a straight one.</param>
/// <param name="Clockwise">Whether an arc edge turns clockwise from its start to its end.</param>
public readonly record struct PcbOutlineEdge(CoordPoint Start, CoordPoint? Center = null, bool Clockwise = false)
{
    /// <summary>A straight edge from <paramref name="start"/>.</summary>
    public static PcbOutlineEdge Line(CoordPoint start) => new(start);

    /// <summary>An arc edge from <paramref name="start"/> about <paramref name="center"/>, anticlockwise unless <paramref name="clockwise"/>.</summary>
    public static PcbOutlineEdge Arc(CoordPoint start, CoordPoint center, bool clockwise = false) => new(start, center, clockwise);

    /// <summary>Whether the edge is an arc.</summary>
    public bool IsArc => Center is not null;

    // As Altium stores an edge: an arc's radius and its anticlockwise start and end angles, either end its start.
    internal PcbBoardOutline.Edge ToAltium(CoordPoint next)
    {
        if (Center is not { } c) return PcbBoardOutline.Edge.Line(Start);
        double R(CoordPoint p) => Math.Sqrt(Math.Pow((p.X - c.X).ToRaw(), 2) + Math.Pow((p.Y - c.Y).ToRaw(), 2));
        var radius = R(Start);
        if (radius < 1 || Math.Abs(R(next) - radius) > 10000)   // 1 mil
            throw new ArgumentException($"The arc from {Start} about {c} does not end the same distance from its centre ({next}).");
        double A(CoordPoint p) => (Math.Atan2((p.Y - c.Y).ToRaw(), (p.X - c.X).ToRaw()) * 180 / Math.PI + 360) % 360;
        var (from, to) = Clockwise ? (A(next), A(Start)) : (A(Start), A(next));
        if (Math.Abs(from - to) < 1e-9) throw new ArgumentException($"The arc from {Start} about {c} ends where it starts.");
        return PcbBoardOutline.Edge.Arc(Start, c, Coord.FromRaw((int)Math.Round(radius)), Math.Round(from, 6), Math.Round(to, 6));
    }

    internal static List<PcbBoardOutline.Edge> ToAltium(IReadOnlyList<PcbOutlineEdge> edges)
    {
        var list = edges.ToList();
        if (list.Count > 1 && !list[^1].IsArc && list[^1].Start == list[0].Start) list.RemoveAt(list.Count - 1);
        if (list.Count < 2 || list.Count < 3 && !list.Any(e => e.IsArc))
            throw new ArgumentException("An outline needs at least three corners, or two with an arc between them.", nameof(edges));
        return list.Select((e, i) => e.ToAltium(list[(i + 1) % list.Count].Start)).ToList();
    }
}
