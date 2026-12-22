using System.Globalization;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Parses the board outline (physical board shape) from the Board6 parameter block.
///
/// Altium stores the outline as indexed vertices <c>KIND{i}, VX{i}, VY{i}, CX{i}, CY{i},
/// SA{i}, EA{i}, R{i}</c> forming a closed polygon, where <c>KIND=0</c> is a straight segment to
/// the next vertex and <c>KIND=1</c> is a circular arc (centre CX/CY, radius R, start/end angle
/// SA/EA). The final vertex repeats the first to close the loop.
/// </summary>
internal static class PcbBoardOutline
{
    private const double ArcStepDegrees = 4.0; // tessellation resolution for arc edges
    private const double EndpointTolMils = 0.5;

    /// <summary>
    /// One outline vertex and the edge leaving it: straight to the next vertex, or an arc about
    /// <paramref name="Center"/> from <paramref name="StartAngle"/> to <paramref name="EndAngle"/>
    /// (counter-clockwise degrees, as Altium stores them; either end can be the vertex).
    /// </summary>
    internal readonly record struct Edge(CoordPoint Point, bool IsArc, CoordPoint Center, Coord Radius, double StartAngle, double EndAngle)
    {
        public static Edge Line(CoordPoint point) => new(point, false, CoordPoint.Zero, Coord.Zero, 0, 0);
        public static Edge Arc(CoordPoint point, CoordPoint center, Coord radius, double startAngle, double endAngle) =>
            new(point, true, center, radius, startAngle, endAngle);
    }

    private static readonly System.Text.RegularExpressions.Regex OutlineKey =
        new(@"^(KIND|VX|VY|CX|CY|SA|EA|R)\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="key"/> is one of the outline's vertex keys (<c>KIND3</c>, <c>VX3</c>, …).</summary>
    public static bool IsOutlineKey(string key) => OutlineKey.IsMatch(key);

    /// <summary>
    /// The Board6 keys for <paramref name="edges"/>, as Altium writes them: eight keys a vertex, and a
    /// last vertex repeating the first to close the loop.
    /// </summary>
    public static List<KeyValuePair<string, string>> ToParameters(IReadOnlyList<Edge> edges)
    {
        var result = new List<KeyValuePair<string, string>>((edges.Count + 1) * 8);
        for (int i = 0; i <= edges.Count; i++)
        {
            var e = i < edges.Count ? edges[i] : Edge.Line(edges[0].Point);
            void Add(string key, string value) => result.Add(new(key + i.ToString(CultureInfo.InvariantCulture), value));
            Add("KIND", e.IsArc ? "1" : "0");
            Add("VX", MilText(e.Point.X));
            Add("VY", MilText(e.Point.Y));
            Add("CX", MilText(e.IsArc ? e.Center.X : Coord.Zero));
            Add("CY", MilText(e.IsArc ? e.Center.Y : Coord.Zero));
            Add("SA", DelphiExp(e.IsArc ? e.StartAngle : 0));
            Add("EA", DelphiExp(e.IsArc ? e.EndAngle : 0));
            Add("R", MilText(e.IsArc ? e.Radius : Coord.Zero));
        }
        return result;
    }

    /// <summary>
    /// A rectangle's outline, clockwise from its lower-left corner as Altium draws one, with each corner
    /// an arc of <paramref name="radius"/> (square corners when it is zero).
    /// </summary>
    public static List<Edge> RoundedRectangle(CoordRect rect, Coord radius)
    {
        Coord x0 = rect.Min.X, y0 = rect.Min.Y, x1 = rect.Max.X, y1 = rect.Max.Y, r = radius;
        CoordPoint P(Coord x, Coord y) => new(x, y);
        if (r <= Coord.Zero)
            return new() { Edge.Line(P(x0, y0)), Edge.Line(P(x0, y1)), Edge.Line(P(x1, y1)), Edge.Line(P(x1, y0)) };

        var edges = new List<Edge>();
        void Side(CoordPoint from) => edges.Add(Edge.Line(from));
        void Corner(CoordPoint from, CoordPoint center, double sa, double ea) => edges.Add(Edge.Arc(from, center, r, sa, ea));

        bool tall = y1 - y0 > r + r, wide = x1 - x0 > r + r;
        if (tall) Side(P(x0, y0 + r));
        Corner(P(x0, y1 - r), P(x0 + r, y1 - r), 90, 180);                // top-left
        if (wide) Side(P(x0 + r, y1));
        Corner(P(x1 - r, y1), P(x1 - r, y1 - r), 0, 90);                  // top-right
        if (tall) Side(P(x1, y1 - r));
        Corner(P(x1, y0 + r), P(x1 - r, y0 + r), 270, 360);               // bottom-right
        if (wide) Side(P(x1 - r, y0));
        Corner(P(x0 + r, y0), P(x0 + r, y0 + r), 180, 270);               // bottom-left
        return edges;
    }

    private static string MilText(Coord c) =>
        (c.ToRaw() / 10000.0).ToString("0.####", CultureInfo.InvariantCulture) + "mil";

    // Delphi FloatToStrF exponential form, as Altium writes the outline's angles (" 9.00000000000000E+0001").
    private static string DelphiExp(double v) =>
        (v < 0 ? "-" : " ") + Math.Abs(v).ToString("0.00000000000000E+0000", CultureInfo.InvariantCulture);

    private readonly record struct Vertex(
        double XMils, double YMils, bool IsArc,
        double CxMils, double CyMils, double RMils, double StartAngle, double EndAngle);

    /// <summary>
    /// Builds the board outline as a closed polygon of world-space points (arcs tessellated),
    /// or an empty list when the parameter block carries no outline.
    /// </summary>
    public static IReadOnlyList<CoordPoint> Parse(IReadOnlyDictionary<string, string>? boardParameters)
    {
        if (boardParameters is null) return Array.Empty<CoordPoint>();

        var vertices = new List<Vertex>();
        for (int i = 0; ; i++)
        {
            if (!boardParameters.TryGetValue($"VX{i}", out var vx) ||
                !boardParameters.TryGetValue($"VY{i}", out var vy))
                break;

            var kind = boardParameters.TryGetValue($"KIND{i}", out var k) ? k.Trim() : "0";
            if (kind == "1")
            {
                vertices.Add(new Vertex(Mils(vx), Mils(vy), true,
                    Mils(Get(boardParameters, $"CX{i}")), Mils(Get(boardParameters, $"CY{i}")),
                    Mils(Get(boardParameters, $"R{i}")),
                    Deg(Get(boardParameters, $"SA{i}")), Deg(Get(boardParameters, $"EA{i}"))));
            }
            else
            {
                vertices.Add(new Vertex(Mils(vx), Mils(vy), false, 0, 0, 0, 0, 0));
            }
        }

        // Drop the closing duplicate vertex (last == first).
        if (vertices.Count >= 2)
        {
            var first = vertices[0];
            var last = vertices[^1];
            if (Math.Abs(first.XMils - last.XMils) < 0.01 && Math.Abs(first.YMils - last.YMils) < 0.01)
                vertices.RemoveAt(vertices.Count - 1);
        }

        if (vertices.Count < 3) return Array.Empty<CoordPoint>();

        var points = new List<CoordPoint>(vertices.Count);
        for (int i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i];
            if (v.IsArc)
                TessellateArc(v, vertices[(i + 1) % vertices.Count], points);
            else
                points.Add(new CoordPoint(Coord.FromMils(v.XMils), Coord.FromMils(v.YMils)));
        }
        return points;
    }

    /// <summary>The outline's edges as Altium stores them, an arc's direction resolved as <see cref="Parse"/> walks it.</summary>
    public static List<PcbOutlineEdge> ParseEdges(IReadOnlyDictionary<string, string>? boardParameters)
    {
        var edges = new List<PcbOutlineEdge>();
        if (boardParameters is null) return edges;
        var vertices = new List<Vertex>();
        for (int i = 0; boardParameters.TryGetValue($"VX{i}", out var vx) && boardParameters.TryGetValue($"VY{i}", out var vy); i++)
        {
            var isArc = boardParameters.TryGetValue($"KIND{i}", out var k) && k.Trim() == "1";
            vertices.Add(isArc
                ? new Vertex(Mils(vx), Mils(vy), true, Mils(Get(boardParameters, $"CX{i}")), Mils(Get(boardParameters, $"CY{i}")),
                    Mils(Get(boardParameters, $"R{i}")), Deg(Get(boardParameters, $"SA{i}")), Deg(Get(boardParameters, $"EA{i}")))
                : new Vertex(Mils(vx), Mils(vy), false, 0, 0, 0, 0, 0));
        }
        return ToEdges(vertices);
    }

    /// <summary>A polygon's outline as edges, resolved in the same way.</summary>
    public static List<PcbOutlineEdge> EdgesOf(PcbPolygon polygon)
    {
        if (polygon.OutlineVertices.Count == 0) return polygon.Vertices.Select(PcbOutlineEdge.Line).ToList();
        return ToEdges(polygon.OutlineVertices.Select(v => v.Kind == 1
            ? new Vertex(v.X.ToMils(), v.Y.ToMils(), true, v.CenterX.ToMils(), v.CenterY.ToMils(), v.Radius.ToMils(), v.StartAngle, v.EndAngle)
            : new Vertex(v.X.ToMils(), v.Y.ToMils(), false, 0, 0, 0, 0, 0)).ToList());
    }

    private static List<PcbOutlineEdge> ToEdges(List<Vertex> vertices)
    {
        var edges = new List<PcbOutlineEdge>();
        if (vertices.Count >= 2 && Math.Abs(vertices[0].XMils - vertices[^1].XMils) < 0.01 && Math.Abs(vertices[0].YMils - vertices[^1].YMils) < 0.01)
            vertices.RemoveAt(vertices.Count - 1);
        static CoordPoint P(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));
        for (int i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i];
            edges.Add(v.IsArc
                ? PcbOutlineEdge.Arc(P(v.XMils, v.YMils), P(v.CxMils, v.CyMils), ResolveArc(v, vertices[(i + 1) % vertices.Count]).clockwise)
                : PcbOutlineEdge.Line(P(v.XMils, v.YMils)));
        }
        return edges;
    }

    // Appends the arc's start point plus intermediate samples (the next vertex contributes the
    // end point on its own iteration), walking the circle in the resolved direction.
    private static void TessellateArc(Vertex v, Vertex next, List<CoordPoint> points)
    {
        var (clockwise, sweep) = ResolveArc(v, next);
        double r = v.RMils > 0 ? v.RMils : Hypot(v.XMils - v.CxMils, v.YMils - v.CyMils);
        if (r <= 0 || sweep <= 0)
        {
            points.Add(new CoordPoint(Coord.FromMils(v.XMils), Coord.FromMils(v.YMils)));
            return;
        }

        double startAngle = Math.Atan2(v.YMils - v.CyMils, v.XMils - v.CxMils);
        int steps = Math.Max(1, (int)Math.Ceiling(sweep / ArcStepDegrees));
        double sweepRad = sweep * Math.PI / 180.0 * (clockwise ? -1.0 : 1.0);

        for (int s = 0; s < steps; s++) // exclude the end point (added by the next vertex)
        {
            double a = startAngle + sweepRad * (s / (double)steps);
            double x = v.CxMils + r * Math.Cos(a);
            double y = v.CyMils + r * Math.Sin(a);
            points.Add(new CoordPoint(Coord.FromMils(x), Coord.FromMils(y)));
        }
    }

    // Port of altium_monkey resolve_outline_arc_segment: returns (clockwise, sweepDegrees).
    private static (bool clockwise, double sweep) ResolveArc(Vertex start, Vertex end)
    {
        double sx = start.XMils - start.CxMils, sy = start.YMils - start.CyMils;
        double ex = end.XMils - start.CxMils, ey = end.YMils - start.CyMils;

        bool clockwise = (sx * ey - sy * ex) < 0.0;
        double startAng = Mod360(RadToDeg(Math.Atan2(sy, sx)));
        double endAng = Mod360(RadToDeg(Math.Atan2(ey, ex)));
        double sweep = clockwise ? Mod360(startAng - endAng) : Mod360(endAng - startAng);

        double r = start.RMils > 0 ? start.RMils : Hypot(sx, sy);
        if (r <= 0.0) return (clockwise, sweep);

        double saR = start.StartAngle * Math.PI / 180.0, eaR = start.EndAngle * Math.PI / 180.0;
        double saX = start.CxMils + r * Math.Cos(saR), saY = start.CyMils + r * Math.Sin(saR);
        double eaX = start.CxMils + r * Math.Cos(eaR), eaY = start.CyMils + r * Math.Sin(eaR);

        double currToSa = Hypot(start.XMils - saX, start.YMils - saY);
        double currToEa = Hypot(start.XMils - eaX, start.YMils - eaY);
        double nextToSa = Hypot(end.XMils - saX, end.YMils - saY);
        double nextToEa = Hypot(end.XMils - eaX, end.YMils - eaY);

        double span = Mod360(start.EndAngle - start.StartAngle);
        if (span == 0.0) span = 360.0;

        bool ccwMatch = currToSa <= EndpointTolMils && nextToEa <= EndpointTolMils;
        bool cwMatch = currToEa <= EndpointTolMils && nextToSa <= EndpointTolMils;

        if (ccwMatch && cwMatch)
            return ((currToEa + nextToSa) < (currToSa + nextToEa), span);
        if (ccwMatch) return (false, span);
        if (cwMatch) return (true, span);
        return (clockwise, sweep);
    }

    private static string? Get(IReadOnlyDictionary<string, string> d, string key)
        => d.TryGetValue(key, out var v) ? v : null;

    private static double Mils(string? s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        s = s.Replace("mil", "", StringComparison.OrdinalIgnoreCase).Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static double Deg(string? s)
        => double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static double Hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
    private static double Mod360(double a) => ((a % 360.0) + 360.0) % 360.0;
    private static double RadToDeg(double r) => r * 180.0 / Math.PI;
}
