using OriginalCircuit.Altium.Connectivity.Internal;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>Geometry tests on PCB shapes given as polygons, such as a board outline or a region.</summary>
public static class PcbGeometry
{
    /// <summary>
    /// Whether <paramref name="point"/> is inside the closed polygon through <paramref name="polygon"/>
    /// (even-odd rule; a point on an edge counts as inside). False for fewer than three points.
    /// </summary>
    public static bool IsInside(IReadOnlyList<CoordPoint> polygon, CoordPoint point)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        return ConnectivityGeometry.PointInPolygon(point, polygon);
    }

    /// <summary>Whether <paramref name="point"/> lies on an edge of the closed polygon through <paramref name="polygon"/>.</summary>
    public static bool IsOnEdge(IReadOnlyList<CoordPoint> polygon, CoordPoint point)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            if (ConnectivityGeometry.PointOnSegment(point, polygon[j], polygon[i], 0))
                return true;
        return false;
    }
}
