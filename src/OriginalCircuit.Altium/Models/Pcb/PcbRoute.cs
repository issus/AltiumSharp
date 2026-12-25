using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>How <see cref="PcbRoute.To(CoordPoint, PcbBend)"/> gets to a point.</summary>
public enum PcbBend
{
    /// <summary>One straight track, at whatever angle.</summary>
    Direct,

    /// <summary>Across, then up or down: two tracks meeting at a right angle.</summary>
    HorizontalFirst,

    /// <summary>Up or down, then across.</summary>
    VerticalFirst,

    /// <summary>At 45 degrees first, then straight across or up: Altium's 45-degree routing, corner last.</summary>
    DiagonalFirst,

    /// <summary>Straight across or up first, then at 45 degrees: the corner first.</summary>
    DiagonalLast,
}

/// <summary>
/// A route being drawn on a board, from a pad or a point: tracks on one copper layer at a time, and vias to change
/// layer, all on one net. Each call adds to the board at once. Made by <see cref="PcbDocument.Route(PcbPad, int?)"/>.
/// </summary>
public sealed class PcbRoute
{
    private readonly PcbDocument _board;
    private readonly List<PcbTrack> _tracks = new();
    private readonly List<PcbVia> _vias = new();
    private int _layer;

    internal PcbRoute(PcbDocument board, string net, CoordPoint start, int layer)
    {
        _board = board;
        Net = net;
        Position = start;
        Layer = layer;
    }

    /// <summary>The net every track and via of the route is on.</summary>
    public string Net { get; }

    /// <summary>Where the route has got to: the next track starts here.</summary>
    public CoordPoint Position { get; private set; }

    /// <summary>
    /// The copper layer the next track goes on. Setting it sets <see cref="Width"/> to the preferred width the
    /// board's Width rule gives a track of this net on that layer.
    /// </summary>
    public int Layer
    {
        get => _layer;
        set
        {
            _layer = value;
            Width = _board.FindRule<PcbWidthRule>(new PcbTrack { Net = Net, Layer = value })?.PreferredWidth is { } w && w > Coord.Zero
                ? w : Coord.FromMils(10);
        }
    }

    /// <summary>The width of the next tracks: the Width rule's preferred width until set.</summary>
    public Coord Width { get; set; }

    /// <summary>The tracks added, in order.</summary>
    public IReadOnlyList<PcbTrack> Tracks => _tracks;

    /// <summary>The vias added, in order.</summary>
    public IReadOnlyList<PcbVia> Vias => _vias;

    /// <summary>Draws tracks from where the route is to a point, on the current layer.</summary>
    /// <param name="point">Where to go.</param>
    /// <param name="bend">How to get there: one straight track, or two meeting at a corner.</param>
    /// <returns>This route, to go on.</returns>
    public PcbRoute To(CoordPoint point, PcbBend bend = PcbBend.Direct)
    {
        foreach (var corner in Corners(Position, point, bend))
            Track(corner);
        Track(point);
        return this;
    }

    /// <summary>
    /// Draws tracks to a pad's centre and ends there. The pad must be on the route's net (or on none) and reach
    /// the current layer.
    /// </summary>
    /// <param name="pad">The pad.</param>
    /// <param name="bend">How to get there.</param>
    /// <returns>This route.</returns>
    /// <exception cref="InvalidOperationException">The pad is on another net, or not on the route's layer.</exception>
    public PcbRoute To(PcbPad pad, PcbBend bend = PcbBend.Direct)
    {
        ArgumentNullException.ThrowIfNull(pad);
        var name = _board.PadName(pad);
        var net = _board.NetOf(pad);
        if (net is not null && !string.Equals(net, Net, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{name} is on {net}, not {Net}.");
        if (pad.Layer != 74 && pad.Layer != Layer)
            throw new InvalidOperationException($"{name} is on the {PcbLayerNames.Of(pad.Layer)}, the route on the {PcbLayerNames.Of(Layer)}: add a via first.");
        return To(pad.Location, bend);
    }

    /// <summary>
    /// Puts a via where the route is and goes on on another copper layer. The via's size and hole come from the
    /// board's RoutingVias rule for the net, and its solder mask from the SolderMaskExpansion rule; it runs from the
    /// top copper layer to the bottom.
    /// </summary>
    /// <param name="toLayer">The copper layer to go on with.</param>
    /// <returns>This route.</returns>
    public PcbRoute Via(int toLayer)
    {
        var via = new PcbVia { Location = Position, Net = Net, NetIndex = _board.GetOrAddNet(Net) };
        if (_board.FindRule<PcbRoutingViasRule>(via) is { } rule)
        {
            if (rule.Width > Coord.Zero) via.Diameter = rule.Width;
            if (rule.HoleWidth > Coord.Zero) via.HoleSize = rule.HoleWidth;
        }
        var copper = new PcbRuleIndex(_board).CopperLayers;
        via.StartLayer = copper[0];
        via.EndLayer = copper[^1];
        _board.AddVia(via);
        _board.MaskNew(via);
        _vias.Add(via);
        Layer = toLayer;
        return this;
    }

    private void Track(CoordPoint to)
    {
        if (to == Position) return;
        var track = new PcbTrack { Start = Position, End = to, Width = Width, Layer = Layer, Net = Net, NetIndex = _board.GetOrAddNet(Net) };
        _board.AddTrack(track);
        _tracks.Add(track);
        Position = to;
    }

    // The corner (if any) a bend turns at on the way from one point to another.
    private static IEnumerable<CoordPoint> Corners(CoordPoint from, CoordPoint to, PcbBend bend)
    {
        long dx = to.X.ToRaw() - from.X.ToRaw(), dy = to.Y.ToRaw() - from.Y.ToRaw();
        if (dx == 0 || dy == 0 || bend == PcbBend.Direct) yield break;
        switch (bend)
        {
            case PcbBend.HorizontalFirst:
                yield return new CoordPoint(to.X, from.Y);
                break;
            case PcbBend.VerticalFirst:
                yield return new CoordPoint(from.X, to.Y);
                break;
            case PcbBend.DiagonalFirst or PcbBend.DiagonalLast:
                // The diagonal covers the shorter of the two distances; the straight part the rest.
                var d = Math.Min(Math.Abs(dx), Math.Abs(dy));
                long ddx = Math.Sign(dx) * d, ddy = Math.Sign(dy) * d;
                if (Math.Abs(dx) == Math.Abs(dy)) yield break;
                yield return bend == PcbBend.DiagonalFirst
                    ? new CoordPoint(Coord.FromRaw(checked((int)(from.X.ToRaw() + ddx))), Coord.FromRaw(checked((int)(from.Y.ToRaw() + ddy))))
                    : new CoordPoint(Coord.FromRaw(checked((int)(to.X.ToRaw() - ddx))), Coord.FromRaw(checked((int)(to.Y.ToRaw() - ddy))));
                break;
        }
    }
}

public sealed partial class PcbDocument
{
    /// <summary>
    /// Finds a pad of a placed part by the part's designator and the pad's designator: <c>FindPad("IC1", "5")</c>.
    /// </summary>
    /// <param name="designator">The part's designator.</param>
    /// <param name="pad">The pad's designator (its pin number or name).</param>
    /// <returns>The pad (the first, if several share the designator, as an exposed pad's copper often does), or null.</returns>
    public PcbPad? FindPad(string designator, string pad)
    {
        ArgumentNullException.ThrowIfNull(designator);
        ArgumentNullException.ThrowIfNull(pad);
        var part = _components.FirstOrDefault(c => string.Equals(c.Designator, designator, StringComparison.OrdinalIgnoreCase));
        return part?.Pads.Cast<PcbPad>().FirstOrDefault(p => string.Equals(p.Designator, pad, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Starts a route at a pad's centre, on the pad's net and its layer (the top layer for a through-hole pad, or
    /// <paramref name="layer"/>). Tracks take the preferred width of the board's Width rule for the net and layer,
    /// vias the size of its RoutingVias rule.
    /// </summary>
    /// <param name="pad">The pad to start from; it must be on a net.</param>
    /// <param name="layer">The copper layer to start on, for a through-hole pad.</param>
    /// <returns>The route, to draw with <see cref="PcbRoute.To(CoordPoint, PcbBend)"/> and <see cref="PcbRoute.Via"/>.</returns>
    /// <exception cref="InvalidOperationException">The pad is on no net.</exception>
    public PcbRoute Route(PcbPad pad, int? layer = null)
    {
        ArgumentNullException.ThrowIfNull(pad);
        var net = NetOf(pad) ?? throw new InvalidOperationException($"{PadName(pad)} is on no net: start the route with Route(point, net, layer).");
        var start = pad.Layer == 74 ? layer ?? 1 : pad.Layer;
        if (pad.Layer != 74 && layer is { } other && other != pad.Layer)
            throw new InvalidOperationException($"{PadName(pad)} is on the {PcbLayerNames.Of(pad.Layer)}, not the {PcbLayerNames.Of(other)}.");
        return new PcbRoute(this, net, pad.Location, start);
    }

    /// <summary>Starts a route at a point, on a net and a copper layer.</summary>
    /// <param name="start">Where to start.</param>
    /// <param name="net">The net; added to the board if it is not there.</param>
    /// <param name="layer">The copper layer.</param>
    /// <returns>The route.</returns>
    public PcbRoute Route(CoordPoint start, string net, int layer = 1)
    {
        ArgumentException.ThrowIfNullOrEmpty(net);
        return new PcbRoute(this, net, start, layer);
    }

    internal string? NetOf(PcbPad pad) => pad.Net ?? GetNetName(pad.NetIndex);

    internal string PadName(PcbPad pad) =>
        pad.ComponentIndex >= 0 && pad.ComponentIndex < _components.Count
            ? $"{_components[pad.ComponentIndex].Designator}.{pad.Designator}"
            : $"Pad {pad.Designator}";
}
