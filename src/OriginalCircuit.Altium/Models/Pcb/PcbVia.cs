using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Represents a PCB via.
/// </summary>
public sealed class PcbVia : IPcbVia
{
    /// <inheritdoc />
    public CoordPoint Location { get; set; }

    /// <inheritdoc />
    public Coord Diameter { get; set; } = Coord.FromMils(50);

    /// <summary>Net index into the board's net list (0xFFFF = no net).</summary>
    public ushort NetIndex { get; set; } = 0xFFFF;

    /// <summary>Component index into the board's component list (-1 = not part of a component).</summary>
    public int ComponentIndex { get; set; } = -1;

    /// <inheritdoc />
    public Coord HoleSize { get; set; } = Coord.FromMils(28);

    /// <summary>
    /// Starting layer for the via.
    /// </summary>
    public int StartLayer { get; set; } = 1; // Top

    /// <summary>
    /// Ending layer for the via.
    /// </summary>
    public int EndLayer { get; set; } = 32; // Bottom

    /// <summary>
    /// The name of the net this via is on. On a board read from a file it is the name of the net
    /// <c>NetIndex</c> names. When the board is saved, a name changed since it was read (or set on a new via)
    /// moves the via to that net, adding the net to the board if it has none of that name; otherwise
    /// <c>NetIndex</c> is saved as it stands. Not saved in a footprint library, which has no nets.
    /// </summary>
    public string? Net { get; set; }

    /// <summary>The net name as the board was read or last saved, to tell a changed <see cref="Net"/>.</summary>
    internal string? NetAsRead { get; set; }

    string? IPcbVia.NetName { get => Net; set => Net = value; }

    bool IPcbVia.IsTentedTop { get => IsTented || IsTentingTop; set => Tent(value, IsTented || IsTentingBottom); }
    bool IPcbVia.IsTentedBottom { get => IsTented || IsTentingBottom; set => Tent(IsTented || IsTentingTop, value); }

    /// <summary>
    /// Whether this via is tented (covered with solder mask) on both sides, for drawing it. A file does not hold this: what is saved and
    /// read is <see cref="IsTentingTop"/> and <see cref="IsTentingBottom"/>.
    /// </summary>
    public bool IsTented { get; set; }

    /// <summary>
    /// Whether this via is a test point.
    /// </summary>
    public bool IsTestPoint { get; set; }

    /// <summary>
    /// Solder mask expansion override.
    /// </summary>
    public Coord SolderMaskExpansion { get; set; }

    /// <summary>
    /// Paste mask expansion override.
    /// </summary>
    public Coord PasteMaskExpansion { get; set; }

    /// <summary>
    /// Whether this via is hidden from view.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>
    /// Whether this via allows global editing.
    /// </summary>
    public bool AllowGlobalEdit { get; set; }

    /// <summary>
    /// Whether this via is moveable.
    /// </summary>
    public bool Moveable { get; set; }

    /// <summary>
    /// Whether the top side of the via is tented (covered with solder mask).
    /// </summary>
    public bool IsTentingTop { get; set; }

    /// <summary>
    /// Whether the bottom side of the via is tented (covered with solder mask).
    /// </summary>
    public bool IsTentingBottom { get; set; }

    /// <summary>
    /// Unique identifier for this via.
    /// </summary>
    public string? UniqueId { get; set; }

    /// <summary>
    /// Whether this via is enabled (active in the design).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether this via is locked from editing.
    /// </summary>
    public bool IsLocked { get; set; }

    /// <summary>
    /// Whether this via is a keepout region.
    /// </summary>
    public bool IsKeepout { get; set; }

    /// <summary>
    /// Layer this via is on (typically 74 = MultiLayer).
    /// </summary>
    public int Layer { get; set; } = 74;

    /// <summary>
    /// Diameter stack mode (0 = Simple).
    /// </summary>
    public int Mode { get; set; }

    /// <summary>
    /// Via barrel height (board stackup thickness between start and end layers).
    /// </summary>
    public Coord Height { get; set; }

    /// <summary>
    /// Whether this via is plated (always true for standard vias).
    /// </summary>
    public bool IsPlated { get; set; } = true;

    /// <summary>
    /// Thermal relief air gap width.
    /// </summary>
    public Coord ThermalReliefAirGap { get; set; } = Coord.FromMils(10);

    /// <summary>
    /// Number of thermal relief conductors (spokes).
    /// </summary>
    public int ThermalReliefConductors { get; set; } = 4;

    /// <summary>
    /// Thermal relief conductor width.
    /// </summary>
    public Coord ThermalReliefConductorsWidth { get; set; } = Coord.FromMils(10);

    /// <summary>
    /// Power plane clearance.
    /// </summary>
    public Coord PowerPlaneClearance { get; set; } = Coord.FromMils(20);

    /// <summary>
    /// Power plane relief expansion.
    /// </summary>
    public Coord PowerPlaneReliefExpansion { get; set; } = Coord.FromMils(20);

    /// <summary>
    /// Power plane connection style (Altium TPlaneConnectStyle: 0=Relief, 1=Direct, 2=NoConnect).
    /// For strongly-typed access use <see cref="PowerPlaneConnection"/>; to test whether thermal
    /// relief is in effect use <see cref="IsReliefEnabled"/>.
    /// </summary>
    public int PowerPlaneConnectStyle { get; set; }

    /// <summary>
    /// Strongly-typed view over <see cref="PowerPlaneConnectStyle"/>: how this via connects to an
    /// internal power/ground plane (thermal relief, direct/solid, or no connect).
    /// </summary>
    public PlaneConnectStyle PowerPlaneConnection
    {
        get => (PlaneConnectStyle)PowerPlaneConnectStyle;
        set => PowerPlaneConnectStyle = (int)value;
    }

    /// <summary>
    /// Whether thermal relief is enabled for this via's plane connection, i.e. whether
    /// <see cref="PowerPlaneConnection"/> is <see cref="PlaneConnectStyle.Relief"/>. When true, the
    /// relief geometry (<see cref="ThermalReliefConductorsWidth"/>, <see cref="ThermalReliefConductors"/>,
    /// <see cref="ThermalReliefAirGap"/> and <see cref="PowerPlaneReliefExpansion"/>) applies; when false
    /// the via is a direct/solid connection or not connected to the plane.
    /// </summary>
    public bool IsReliefEnabled => PowerPlaneConnectStyle == (int)PlaneConnectStyle.Relief;

    /// <summary>
    /// Whether solder mask expansion is overridden per-object.
    /// </summary>
    public bool SolderMaskExpansionManual { get; set; }

    /// <summary>
    /// Solder mask expansion mode (0 = None, 1 = From rule, 2 = Manual). Defaults to From rule.
    /// </summary>
    public int SolderMaskExpansionMode { get; set; } = 1;

    /// <summary>
    /// Drill layer pair type (0=Through, 1=BlindBuriedStart, 2=BlindBuriedMid, 3=BlindBuriedEnd).
    /// </summary>
    public int DrillLayerPairType { get; set; }

    /// <summary>
    /// Hole positive (upper) drill tolerance. Defaults to the "unset" sentinel (0x7FFFFFFF).
    /// </summary>
    public Coord HolePositiveTolerance { get; set; } = Coord.FromRaw(int.MaxValue);

    /// <summary>
    /// Hole negative (lower) drill tolerance. Defaults to the "unset" sentinel (0x7FFFFFFF).
    /// </summary>
    public Coord HoleNegativeTolerance { get; set; } = Coord.FromRaw(int.MaxValue);

    /// <summary>
    /// Whether this is a free primitive (not owned by a component). Derived from
    /// <see cref="ComponentIndex"/> (&lt; 0 means free), which is the authoritative ownership signal.
    /// </summary>
    public bool IsFreePrimitive => ComponentIndex < 0;

    /// <summary>
    /// Whether this via is part of a pre-route.
    /// </summary>
    public bool IsPreRoute { get; set; }

    /// <summary>
    /// Whether this via has a teardrop.
    /// </summary>
    public bool TearDrop { get; set; }

    /// <summary>
    /// Whether this via is a top-side test point.
    /// </summary>
    public bool IsTestpointTop { get; set; }

    /// <summary>
    /// Whether this via is a bottom-side test point.
    /// </summary>
    public bool IsTestpointBottom { get; set; }

    /// <summary>
    /// Whether this via is a top-side assembly test point.
    /// </summary>
    public bool IsAssyTestpointTop { get; set; }

    /// <summary>
    /// Whether this via is a bottom-side assembly test point.
    /// </summary>
    public bool IsAssyTestpointBottom { get; set; }

    /// <summary>
    /// Whether this via is an electrical primitive.
    /// </summary>
    public bool IsElectricalPrim { get; set; }

    /// <summary>
    /// Whether this via is a backdrill via.
    /// </summary>
    public bool IsBackdrill { get; set; }

    /// <summary>
    /// Whether this via is a counter hole.
    /// </summary>
    public bool IsCounterHole { get; set; }

    /// <summary>
    /// Whether user routed this via.
    /// </summary>
    public bool UserRouted { get; set; }

    /// <summary>
    /// Union index for grouped primitives.
    /// </summary>
    public int UnionIndex { get; set; }

    /// <summary>
    /// Whether this is part of a polygon outline.
    /// </summary>
    public bool PolygonOutline { get; set; }

    /// <summary>
    /// Solder mask expansion from hole edge flag.
    /// </summary>
    public bool SolderMaskExpansionFromHoleEdge { get; set; }

    /// <summary>
    /// The size of the via (alias for Diameter).
    /// </summary>
    public Coord Size
    {
        get => Diameter;
        set => Diameter = value;
    }

    /// <summary>
    /// High layer (end layer for via span).
    /// </summary>
    public int HighLayer
    {
        get => EndLayer;
        set => EndLayer = value;
    }

    /// <summary>
    /// Low layer (start layer for via span).
    /// </summary>
    public int LowLayer
    {
        get => StartLayer;
        set => StartLayer = value;
    }

    /// <summary>
    /// Per-layer diameter values (32 entries, one per signal layer).
    /// Used when Mode is TopMiddleBottom or FullStack.
    /// </summary>
    public Coord[] Diameters => _diameters;
    private Coord[] _diameters = new Coord[32];

    private Guid _identityGuid = Guid.NewGuid();

    /// <summary>
    /// Via-stack identity GUID (SubRecord-1 offsets 259-274, "uid"). Altium gives the vias of a library that
    /// share a stack (diameters, hole, layers, mask and relief settings, but not position) one value, and each
    /// stack its own. Round-tripped from a loaded via. A new via starts with a fresh GUID, which the PcbLib
    /// writer replaces with its library's GUID for the via's stack unless this was set.
    /// </summary>
    public Guid IdentityGuid
    {
        get => _identityGuid;
        set
        {
            _identityGuid = value;
            IsIdentityGuidSet = true;
        }
    }

    /// <summary>Whether <see cref="IdentityGuid"/> was set (read from a file, or by the caller).</summary>
    internal bool IsIdentityGuidSet { get; private set; }

    /// <summary>
    /// Library-scoped identity GUID (SubRecord-1 offsets 275-290, "sig"): Altium gives every pad and via of a
    /// library it creates the same value. Round-tripped from a loaded via; left empty on a new via, which the
    /// PcbLib writer gives its library's value.
    /// </summary>
    public Guid IdentityGuidB { get; set; }

    // --- SubRecord-1 cache / reserved bytes modeled (not replayed) so a loaded via round-trips
    // byte-for-byte while a from-scratch via gets sensible defaults Altium revalidates. ---
    internal int CacheValid61 { get; set; }                 // 61-64 cache-validity word (0 in a new via)
    internal byte CacheValid67 { get; set; }                // 67 cache-validity byte (0 in a new via)
    internal byte ReservedByte70 { get; set; }              // 70 (low-cardinality reserved/index byte)
    internal byte ReservedByte72 { get; set; }              // 72 (flag byte 0x00/0x10/0x20)
    internal int SolderMaskBackRaw { get; set; }            // 242-245 back-side mask (usually == front, 0 for some)
    internal byte ReservedByte241 { get; set; }             // 241 (0 in a new via; 1 in some older libraries)
    internal byte ReservedByte304 { get; set; } = 0x1E;     // 304 (0x1E in a new via; 0x17/0x1D/0xFF in older libraries)

    /// <inheritdoc />
    public CoordRect Bounds => CoordRect.FromCenter(Location, Diameter, Diameter);

    /// <summary>
    /// Moves this via by the given offset, shifting its <see cref="Location"/>.
    /// </summary>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    public void Translate(Coord dx, Coord dy) => Location = Location.Offset(dx, dy);

    // Mirrors left-right about the vertical line x = axis (a component flip; see PcbComponent.Flip).
    internal void MirrorX(Coord axis) => Location = new CoordPoint(axis + axis - Location.X, Location.Y);

    /// <summary>
    /// Rotates this via counter-clockwise by <paramref name="degrees"/> about <paramref name="pivot"/>,
    /// moving its <see cref="Location"/>. A via is rotationally symmetric, so it has no orientation field.
    /// </summary>
    /// <param name="degrees">The rotation angle in degrees (counter-clockwise).</param>
    /// <param name="pivot">The point to rotate about.</param>
    public void Rotate(double degrees, CoordPoint pivot) => Location = Location.RotateAround(pivot, degrees);

    /// <summary>
    /// Creates a fluent builder for a new via.
    /// </summary>
    public static ViaBuilder Create() => new();

    // Another via with this one's settings, to be given a place, sizes and a net of its own.
    internal PcbVia CopyOfSettings()
    {
        var copy = (PcbVia)MemberwiseClone();
        copy._identityGuid = Guid.NewGuid();
        copy.IsIdentityGuidSet = false;
        (copy.UniqueId, copy.NetAsRead, copy.ComponentIndex, copy.UnionIndex) = (null, null, -1, 0);
        copy._diameters = Mode == 0 ? new Coord[32] : (Coord[])_diameters.Clone();   // one diameter for all layers, or each its own
        return copy;
    }

    /// <summary>Covers the via with solder mask by hand, or uncovers it, so that the board's rules no longer decide it.</summary>
    internal void Tent(bool top, bool bottom)
    {
        if ((top, bottom) == (IsTentingTop, IsTentingBottom) && (!IsTented || top && bottom)) return;
        (IsTented, IsTentingTop, IsTentingBottom) = (false, top, bottom);
        (SolderMaskExpansionMode, SolderMaskExpansionManual) = (2, true);
        if (SolderMaskExpansion < Coord.Zero) SolderMaskExpansion = Coord.Zero;   // what a rule that covers it left: it would stay closed
    }

    /// <summary>
    /// Gives the via the mask a rule asks for, as Altium saves it: covered on both sides, with an expansion that closes the opening, or
    /// open by the rule's expansion.
    /// </summary>
    /// <returns>Whether that changed anything.</returns>
    internal bool MaskBy(PcbSolderMaskExpansionRule rule)
    {
        var was = (IsTentingTop, IsTentingBottom, SolderMaskExpansion);
        (IsTented, IsTentingTop, IsTentingBottom) = (false, rule.IsTentingTop, rule.IsTentingTop);
        SolderMaskExpansion = rule.IsTentingTop ? -Diameter : rule.Expansion;
        return was != (IsTentingTop, IsTentingBottom, SolderMaskExpansion);
    }

    /// <summary>Gives the via the mask of another.</summary>
    internal void MaskLike(PcbVia other)
    {
        (IsTented, IsTentingTop, IsTentingBottom) = (false, other.IsTentingTop, other.IsTentingBottom);
        (SolderMaskExpansionMode, SolderMaskExpansionManual) = (other.SolderMaskExpansionMode, other.SolderMaskExpansionManual);
        SolderMaskExpansion = other.SolderMaskExpansion < Coord.Zero ? -Diameter : other.SolderMaskExpansion;
        SolderMaskExpansionFromHoleEdge = other.SolderMaskExpansionFromHoleEdge;
    }
}

/// <summary>
/// Fluent builder for creating PCB vias.
/// </summary>
public sealed class ViaBuilder
{
    private readonly PcbVia _via = new();

    internal ViaBuilder()
    {
    }

    /// <summary>
    /// Sets the via location.
    /// </summary>
    public ViaBuilder At(Coord x, Coord y)
    {
        _via.Location = new CoordPoint(x, y);
        return this;
    }

    /// <summary>
    /// Sets the via location.
    /// </summary>
    public ViaBuilder At(CoordPoint location)
    {
        _via.Location = location;
        return this;
    }

    /// <summary>
    /// Sets the via diameter.
    /// </summary>
    public ViaBuilder Diameter(Coord diameter)
    {
        _via.Diameter = diameter;
        return this;
    }

    /// <summary>
    /// Sets the hole size.
    /// </summary>
    public ViaBuilder HoleSize(Coord holeSize)
    {
        _via.HoleSize = holeSize;
        return this;
    }

    /// <summary>
    /// Configures as a through-hole via (top to bottom).
    /// </summary>
    public ViaBuilder ThroughHole()
    {
        _via.StartLayer = 1;
        _via.EndLayer = 32;
        return this;
    }

    /// <summary>
    /// Configures as a blind via.
    /// </summary>
    public ViaBuilder Blind(int startLayer, int endLayer)
    {
        _via.StartLayer = startLayer;
        _via.EndLayer = endLayer;
        return this;
    }

    /// <summary>
    /// Sets the start and end layers.
    /// </summary>
    public ViaBuilder Layers(int fromLayer, int toLayer)
    {
        _via.StartLayer = fromLayer;
        _via.EndLayer = toLayer;
        return this;
    }

    /// <summary>
    /// Sets whether solder mask covers the via, on both sides.
    /// </summary>
    public ViaBuilder Tented(bool tented = true)
    {
        _via.Tent(tented, tented);
        _via.IsTented = tented;
        return this;
    }

    /// <summary>
    /// Assigns the via to a net.
    /// </summary>
    public ViaBuilder Net(string netName)
    {
        _via.Net = netName;
        return this;
    }

    /// <summary>
    /// Builds the via.
    /// </summary>
    public PcbVia Build() => _via;

    /// <summary>
    /// Implicit conversion to PcbVia.
    /// </summary>
    public static implicit operator PcbVia(ViaBuilder builder) => builder.Build();
}
