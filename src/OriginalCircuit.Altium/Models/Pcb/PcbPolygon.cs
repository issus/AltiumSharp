using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// One vertex of a <see cref="PcbPolygon"/> outline (the <c>KIND/VX/VY/CX/CY/SA/EA/R</c> per-vertex
/// keys). <see cref="Kind"/> 0 = line vertex, 1 = arc; the C/SA/EA/R fields apply to arcs.
/// </summary>
public sealed class PcbPolygonVertex
{
    public int Kind { get; set; }
    public Coord X { get; set; }
    public Coord Y { get; set; }
    public Coord CenterX { get; set; }
    public Coord CenterY { get; set; }
    public double StartAngle { get; set; }
    public double EndAngle { get; set; }
    public Coord Radius { get; set; }
}

/// <summary>
/// Represents a PCB polygon copper pour.
/// </summary>
public sealed class PcbPolygon : IPcbZone
{
    private List<CoordPoint> _vertices = new();
    private List<PcbPolygonVertex> _outlineVertices = new();

    /// <summary>
    /// Polygon outline vertices (line points; projection of <see cref="OutlineVertices"/> X/Y).
    /// </summary>
    public IReadOnlyList<CoordPoint> Vertices => _vertices;

    /// <summary>Full per-vertex outline (line/arc with centers and angles), in source order.</summary>
    public List<PcbPolygonVertex> OutlineVertices => _outlineVertices;

    /// <summary>
    /// X location of the polygon.
    /// </summary>
    public Coord X { get; set; }

    /// <summary>
    /// Y location of the polygon.
    /// </summary>
    public Coord Y { get; set; }

    /// <summary>
    /// Layer this polygon is on.
    /// </summary>
    public int Layer { get; set; }

    /// <summary>
    /// Polygon name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The name of the net this pour is on. Altium stores a pour's net as the net's index in the
    /// board's net list; reading a board turns that into the net's name, and saving turns the name back
    /// into the index, adding the net to the board if it has none of that name. A number that names no
    /// net is saved as it stands, as an index.
    /// </summary>
    public string? Net { get; set; }

    /// <summary>The net name as the board was read or last saved, to tell a changed <see cref="Net"/>.</summary>
    internal string? NetAsRead { get; set; }

    /// <summary>
    /// Unique identifier.
    /// </summary>
    public string? UniqueId { get; set; }

    /// <summary>
    /// Whether this polygon is enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether this polygon is a keepout.
    /// </summary>
    public bool IsKeepout { get; set; }

    /// <summary>
    /// Whether this is an electrical primitive.
    /// </summary>
    public bool IsElectricalPrim { get; set; }

    /// <summary>
    /// Component index into the board's component list (-1 = not part of a component). Copper pours are
    /// board-level, so this is normally -1; it exists to give polygons the same ownership signal the
    /// other primitive types carry (see <see cref="IsFreePrimitive"/>).
    /// </summary>
    public int ComponentIndex { get; set; } = -1;

    /// <summary>
    /// Whether this is a free primitive (not owned by a component). Derived from
    /// <see cref="ComponentIndex"/> (&lt; 0 means free); copper pours are board-level, so this is
    /// normally <see langword="true"/>.
    /// </summary>
    public bool IsFreePrimitive => ComponentIndex < 0;

    /// <summary>
    /// Whether this is a pre-route.
    /// </summary>
    public bool IsPreRoute { get; set; }

    /// <summary>
    /// Whether this has a teardrop.
    /// </summary>
    public bool TearDrop { get; set; }

    /// <summary>
    /// Whether this is part of a polygon outline.
    /// </summary>
    public bool PolygonOutline { get; set; }

    /// <summary>
    /// Whether user routed this polygon.
    /// </summary>
    public bool UserRouted { get; set; }

    /// <summary>
    /// Union index for grouped primitives.
    /// </summary>
    public int UnionIndex { get; set; }

    /// <summary>
    /// Whether tenting is applied.
    /// </summary>
    public bool IsTenting { get; set; }

    /// <summary>
    /// Whether top side is tented.
    /// </summary>
    public bool IsTentingTop { get; set; }

    /// <summary>
    /// Whether bottom side is tented.
    /// </summary>
    public bool IsTentingBottom { get; set; }

    /// <summary>
    /// Whether this is a top-side test point.
    /// </summary>
    public bool IsTestpointTop { get; set; }

    /// <summary>
    /// Whether this is a bottom-side test point.
    /// </summary>
    public bool IsTestpointBottom { get; set; }

    /// <summary>
    /// Whether this is a top assembly test point.
    /// </summary>
    public bool IsAssyTestpointTop { get; set; }

    /// <summary>
    /// Whether this is a bottom assembly test point.
    /// </summary>
    public bool IsAssyTestpointBottom { get; set; }

    /// <summary>
    /// Power plane clearance.
    /// </summary>
    public Coord PowerPlaneClearance { get; set; }

    /// <summary>
    /// Power plane connection style.
    /// </summary>
    public int PowerPlaneConnectStyle { get; set; }

    /// <summary>
    /// Power plane relief expansion.
    /// </summary>
    public Coord PowerPlaneReliefExpansion { get; set; }

    /// <summary>
    /// Thermal relief air gap.
    /// </summary>
    public Coord ReliefAirGap { get; set; }

    /// <summary>
    /// Thermal relief conductor width.
    /// </summary>
    public Coord ReliefConductorWidth { get; set; }

    /// <summary>
    /// Number of thermal relief entries.
    /// </summary>
    public int ReliefEntries { get; set; }

    /// <summary>
    /// Solder mask expansion.
    /// </summary>
    public Coord SolderMaskExpansion { get; set; }

    /// <summary>
    /// Whether primitives are locked.
    /// </summary>
    public bool PrimitiveLock { get; set; }

    /// <summary>
    /// Polygon type token as stored (e.g. <c>Polygon</c>).
    /// </summary>
    public string PolygonType { get; set; } = "Polygon";

    /// <summary>
    /// Polygon hatch style token as stored (e.g. <c>Solid</c>).
    /// </summary>
    public string HatchStyle { get; set; } = "Solid";

    /// <summary>
    /// Whether the polygon pours over same-net objects (the <c>POUROVER</c> flag).
    /// </summary>
    public bool PourOver { get; set; } = true;

    // Common primitive prefix + extra typed fields recovered for byte-exact Polygons6 round-trip.
    /// <summary>Selection flag (transient; FALSE on disk).</summary>
    public bool Selection { get; set; }
    /// <summary>Whether the polygon is locked (the <c>LOCKED</c> flag).</summary>
    public bool Locked { get; set; }
    /// <summary>Pour-over style code (the <c>POUROVERSTYLE</c> key): 1 (with <see cref="PourOver"/>) pours over all
    /// copper of the polygon's net, as a new polygon in Altium does; 0 keeps clear of it.</summary>
    public int PourOverStyle { get; set; } = 1;
    /// <summary>Restore layer token (the <c>RESTORELAYER</c> key); typically <c>UNKNOWN</c>.</summary>
    public string RestoreLayer { get; set; } = "UNKNOWN";
    /// <summary>Restore net token (the <c>RESTORENET</c> key); typically empty.</summary>
    public string RestoreNet { get; set; } = string.Empty;
    /// <summary>Island-removal area threshold (the <c>AREATHRESHOLD</c> key), in square internal units (10<sup>8</sup> a
    /// square mil): 2500 square mils for a new polygon, as in Altium. Decimal for precision.</summary>
    public decimal AreaThreshold { get; set; } = 250_000_000_000m;
    /// <summary>Whether neck width comes from a rule (optional <c>NECKWIDTHFROMRULE</c> key); null when absent.</summary>
    public bool? NeckWidthFromRule { get; set; }

    /// <summary>
    /// Border width.
    /// </summary>
    public Coord BorderWidth { get; set; }

    /// <summary>
    /// Track size for hatched polygon.
    /// </summary>
    public Coord TrackSize { get; set; } = Coord.FromMils(8);

    /// <summary>
    /// Grid size for hatched polygon.
    /// </summary>
    public Coord Grid { get; set; } = Coord.FromMils(20);

    /// <summary>
    /// Minimum track width.
    /// </summary>
    public Coord MinTrack { get; set; } = Coord.FromMils(3);

    /// <summary>
    /// Whether to avoid obstacles.
    /// </summary>
    public bool AvoidObstacles { get; set; }

    /// <summary>
    /// Whether to avoid obstacles (alternate spelling).
    /// </summary>
    public bool AvoidObsticles { get; set; }

    /// <summary>
    /// Whether arc pour mode is used.
    /// </summary>
    public bool ArcPourMode { get; set; }

    /// <summary>
    /// Whether the copper-fill cache is marked invalid (the optional <c>COPPERINVALIDATE</c> key,
    /// emitted between <c>IGNOREVIOLATIONS</c> and <c>AUTONAME</c>); null when the key is absent.
    /// </summary>
    public bool? CopperInvalidate { get; set; }

    /// <summary>
    /// Whether to auto-generate the name (the optional <c>AUTONAME</c> key); null when the key is
    /// absent (older polygons omit it). Presence is not inferable from the value, so it is nullable.
    /// </summary>
    public bool? AutoGenerateName { get; set; }

    /// <summary>
    /// Whether to clip acute corners.
    /// </summary>
    public bool ClipAcuteCorners { get; set; }

    /// <summary>
    /// Whether to draw dead copper.
    /// </summary>
    public bool DrawDeadCopper { get; set; }

    /// <summary>
    /// Whether to draw removed islands.
    /// </summary>
    public bool DrawRemovedIslands { get; set; }

    /// <summary>
    /// Whether to draw removed necks.
    /// </summary>
    public bool DrawRemovedNecks { get; set; }

    /// <summary>
    /// Whether to expand outline.
    /// </summary>
    public bool ExpandOutline { get; set; }

    /// <summary>
    /// Whether to ignore violations.
    /// </summary>
    public bool IgnoreViolations { get; set; }

    /// <summary>
    /// Island area threshold.
    /// </summary>
    public int IslandAreaThreshold { get; set; }

    /// <summary>
    /// Whether to mitre corners.
    /// </summary>
    public bool MitreCorners { get; set; }

    /// <summary>
    /// Neck width threshold.
    /// </summary>
    public Coord NeckWidthThreshold { get; set; } = Coord.FromMils(5);

    /// <summary>
    /// Whether to obey polygon cutout. <see langword="null"/> when the source file omitted the
    /// parameter (older Altium versions did not write it); the writer then omits it too.
    /// </summary>
    public bool? ObeyPolygonCutout { get; set; }

    /// <summary>
    /// Whether to use optimal void rotation. <see langword="null"/> when the source file omitted the
    /// parameter (older Altium versions did not write it); the writer then omits it too.
    /// </summary>
    public bool? OptimalVoidRotation { get; set; }

    /// <summary>
    /// Number of outline points.
    /// </summary>
    public int PointCount { get; set; }

    /// <summary>
    /// Whether to remove dead copper.
    /// </summary>
    public bool RemoveDead { get; set; } = true;

    /// <summary>
    /// Whether to remove islands by area.
    /// </summary>
    public bool RemoveIslandsByArea { get; set; } = true;

    /// <summary>
    /// Whether to remove narrow necks.
    /// </summary>
    public bool RemoveNarrowNecks { get; set; } = true;

    /// <summary>
    /// Whether to use octagons.
    /// </summary>
    public bool UseOctagons { get; set; }

    /// <summary>
    /// Whether this polygon allows global editing.
    /// </summary>
    public bool AllowGlobalEdit { get; set; }

    /// <summary>
    /// Whether this polygon is moveable.
    /// </summary>
    public bool Moveable { get; set; }

    /// <summary>
    /// Paste mask expansion override.
    /// </summary>
    public Coord PasteMaskExpansion { get; set; }

    /// <summary>
    /// Whether this polygon is hidden from view.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>
    /// Whether the polygon has been poured (filled with copper).
    /// </summary>
    public bool Poured { get; set; }

    /// <summary>
    /// Pour precedence index (order when multiple polygons overlap).
    /// </summary>
    public int PourIndex { get; set; }

    /// <summary>
    /// Area of the poured polygon in internal coordinate units squared.
    /// </summary>
    public long AreaSize { get; set; }

    /// <summary>
    /// Arc approximation tolerance.
    /// </summary>
    public Coord ArcApproximation { get; set; } = Coord.FromMils(0.5);

    /// <summary>
    /// Whether to pour over same-net polygons.
    /// </summary>
    public bool PourOverSameNetPolygons { get; set; }

    /// <summary>
    /// Additional parameters not modeled as typed properties.
    /// Preserved for round-trip fidelity.
    /// </summary>
    public Dictionary<string, string>? AdditionalParameters { get; set; }

    string? IPcbZone.NetName => string.IsNullOrEmpty(Net) ? null : Net;
    IReadOnlyList<int> IPcbZone.Layers => [Layer];
    IReadOnlyList<PcbOutlineEdge> IPcbZone.Outline => PcbBoardOutline.EdgesOf(this);
    int IPcbZone.PourOrder => PourIndex;

    // Another polygon with this one's settings, not poured, to be given an outline, a layer and a net of its own.
    internal PcbPolygon CopyOfSettings()
    {
        var copy = (PcbPolygon)MemberwiseClone();
        (copy._vertices, copy._outlineVertices) = ([], []);
        copy.AdditionalParameters = AdditionalParameters is { } more ? new Dictionary<string, string>(more, more.Comparer) : null;
        (copy.UniqueId, copy.NetAsRead, copy.ComponentIndex, copy.UnionIndex, copy.Poured, copy.AreaSize) = (null, null, -1, 0, false, 0);
        return copy;
    }

    /// <summary>
    /// Adds a vertex to the polygon outline.
    /// </summary>
    public void AddVertex(CoordPoint point) => _vertices.Add(point);

    /// <summary>
    /// Sets the polygon's outline to <paramref name="edges"/>, straight or arcs (see <see cref="PcbOutlineEdge"/>):
    /// both <see cref="Vertices"/> (its corners, closed) and <see cref="OutlineVertices"/> (with the arcs, as saved).
    /// </summary>
    /// <exception cref="ArgumentException">Fewer than three corners (two with an arc), or an arc whose ends are not the
    /// same distance from its centre.</exception>
    public void SetOutline(IEnumerable<PcbOutlineEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        var altium = PcbOutlineEdges.ToAltium(edges.ToList());
        _vertices.Clear();
        OutlineVertices.Clear();
        foreach (var e in altium.Append(PcbBoardOutline.Edge.Line(altium[0].Point)))   // closed: the first corner again
        {
            _vertices.Add(e.Point);
            OutlineVertices.Add(new PcbPolygonVertex
            {
                Kind = e.IsArc ? 1 : 0, X = e.Point.X, Y = e.Point.Y,
                CenterX = e.IsArc ? e.Center.X : Coord.Zero, CenterY = e.IsArc ? e.Center.Y : Coord.Zero,
                Radius = e.IsArc ? e.Radius : Coord.Zero, StartAngle = e.StartAngle, EndAngle = e.EndAngle,
            });
        }
    }

    /// <summary>
    /// Moves this polygon by the given offset, shifting its location and every outline vertex (both the
    /// simple <see cref="Vertices"/> and the full <see cref="OutlineVertices"/>, including arc centers).
    /// </summary>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    public void Translate(Coord dx, Coord dy)
    {
        X += dx;
        Y += dy;

        for (var i = 0; i < _vertices.Count; i++)
            _vertices[i] = _vertices[i].Offset(dx, dy);

        foreach (var v in OutlineVertices)
        {
            v.X += dx;
            v.Y += dy;
            if (v.Kind != 0) // arc vertex: shift its center too
            {
                v.CenterX += dx;
                v.CenterY += dy;
            }
        }
    }
}
