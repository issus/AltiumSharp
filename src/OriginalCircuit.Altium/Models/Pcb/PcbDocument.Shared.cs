using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// The board as the format-neutral IPcbDocument describes it.
public sealed partial class PcbDocument
{
    private const int MultiLayer = 74, KeepOutLayer = 56;

    IReadOnlyList<IPcbNet> IPcbDocument.Nets => _nets;

    IReadOnlyList<IPcbDifferentialPair> IPcbDocument.DifferentialPairs => _differentialPairs;

    IReadOnlyList<IPcbZone> IPcbDocument.Zones => _polygons.Where(p => !p.IsKeepout).ToList();

    // Altium's other kinds of class (layers, polygons) group things the shared board has no classes of. A superclass,
    // "All ...", has every object of its kind and lists none. Those of xSignals are kept apart from the others.
    IReadOnlyList<PcbClass> IPcbDocument.Classes => _classes.Select(c => c.Kind switch
    {
        PcbRuleIndex.NetClass => new PcbClass(PcbClassKind.Net, c.Name, c.SuperClass ? _nets.Select(n => n.Name).ToList() : c.Members),
        PcbRuleIndex.ComponentClass => new PcbClass(PcbClassKind.Component, c.Name, c.SuperClass ? _components.Select(p => p.Designator).OfType<string>().ToList() : c.Members),
        PcbRuleIndex.PadClass => new PcbClass(PcbClassKind.Pad, c.Name, c.SuperClass
            ? _pads.Select(p => p.ComponentIndex >= 0 && p.ComponentIndex < _components.Count ? $"{_components[p.ComponentIndex].Designator}-{p.Designator}" : p.Designator ?? "").ToList()
            : c.Members),
        PcbRuleIndex.PairClass => new PcbClass(PcbClassKind.DifferentialPair, c.Name, c.SuperClass ? _differentialPairs.Select(p => p.Name).ToList() : c.Members),
        _ => null,
    }).OfType<PcbClass>()
        .Concat(_signalClasses.Select(c => new PcbClass(PcbClassKind.SignalPath, c.Name, c.SuperClass ? SignalPaths.Select(p => p.Name).ToList() : c.Members)))
        .ToList();

    IReadOnlyList<PcbLayerInfo> IPcbDocument.Layers
    {
        get
        {
            var layers = new List<PcbLayerInfo>();
            if (GetStackup() is { } stackup && stackup.CopperLayers.Any(l => l.Layer is not null))
            {
                foreach (var l in stackup.CopperLayers)
                    if (l.Layer is { } id)
                        layers.Add(new PcbLayerInfo(id, l.Name, l.IsPlane ? PcbLayerKind.Plane : PcbLayerKind.Signal, SideOf(id)) { PlaneNet = l.IsPlane ? l.Net : null });
            }
            else
            {
                layers.Add(new PcbLayerInfo(1, PcbLayerNames.Of(1), PcbLayerKind.Signal, PcbSide.Top));
                layers.Add(new PcbLayerInfo(32, PcbLayerNames.Of(32), PcbLayerKind.Signal, PcbSide.Bottom));
            }
            foreach (var (id, kind) in new[]
                     {
                         (33, PcbLayerKind.Silkscreen), (34, PcbLayerKind.Silkscreen), (35, PcbLayerKind.SolderPaste), (36, PcbLayerKind.SolderPaste),
                         (37, PcbLayerKind.SolderMask), (38, PcbLayerKind.SolderMask), (KeepOutLayer, PcbLayerKind.Keepout), (MultiLayer, PcbLayerKind.AllCopper),
                     })
                layers.Add(new PcbLayerInfo(id, PcbLayerNames.Of(id), kind, SideOf(id)));
            foreach (var m in MechanicalLayers.Layers.Where(m => m.Enabled))
            {
                var kind = m.Kind switch
                {
                    PcbMechanicalLayerKind.CourtyardTop or PcbMechanicalLayerKind.CourtyardBottom => PcbLayerKind.Courtyard,
                    PcbMechanicalLayerKind.AssemblyTop or PcbMechanicalLayerKind.AssemblyBottom => PcbLayerKind.Assembly,
                    PcbMechanicalLayerKind.Board or PcbMechanicalLayerKind.BoardShape => PcbLayerKind.BoardOutline,
                    _ => PcbLayerKind.Other,
                };
                var side = PcbMechanicalLayerKinds.IsTopKind(m.Kind) ? PcbSide.Top
                    : PcbMechanicalLayerKinds.PairTypeOf(m.Kind) is not null ? PcbSide.Bottom : PcbSide.None;
                layers.Add(new PcbLayerInfo(m.LayerId, m.Name, kind, side));
            }
            return layers;
        }
    }

    private static PcbSide SideOf(int layer) => layer switch
    {
        1 or 33 or 35 or 37 => PcbSide.Top,
        32 or 34 or 36 or 38 => PcbSide.Bottom,
        _ => PcbSide.None,
    };

    IReadOnlyList<PcbStackLayerInfo> IPcbDocument.Stackup => GetStackup() is not { IsFallback: false } stackup ? []
        : stackup.Layers.Select(l => new PcbStackLayerInfo(l.Name, l.Kind switch
        {
            PcbStackupLayerKind.Copper => PcbStackMaterialKind.Copper,
            PcbStackupLayerKind.Dielectric => PcbStackMaterialKind.Dielectric,
            PcbStackupLayerKind.SolderMask => PcbStackMaterialKind.SolderMask,
            _ => PcbStackMaterialKind.SurfacePrint,
        }, Coord.FromMm(l.ThicknessMm))
        {
            Layer = l.Layer,
            Material = string.IsNullOrWhiteSpace(l.Material) ? null : l.Material,
            DielectricConstant = l.DielectricConstant > 0 ? l.DielectricConstant : null,
        }).ToList();

    PcbOutline? IPcbDocument.Outline
    {
        get
        {
            var edges = GetBoardOutlineEdges();
            return edges.Count == 0 ? null : new PcbOutline(edges, _regions.Where(r => r.IsBoardCutout == true && r.Outline.Count >= 3)
                .Select(r => (IReadOnlyList<PcbOutlineEdge>)r.Outline.Select(PcbOutlineEdge.Line).ToList()).ToList());
        }
    }

    private sealed record Keepout(IReadOnlyList<CoordPoint> Outline, IReadOnlyList<int> Layers, bool BlocksTracks, bool BlocksVias, bool BlocksPours) : IPcbKeepout;

    IReadOnlyList<IPcbKeepout> IPcbDocument.Keepouts
    {
        get
        {
            var copper = new PcbRuleIndex(this).CopperLayers;
            var keepouts = new List<IPcbKeepout>();

            // On the Keep-Out Layer an object closes every copper layer; elsewhere one marked as a keepout closes its own.
            // Its restrictions are bits: 1 vias, 2 tracks, 4 poured copper (8 and 16 are pads); none given closes to all.
            void Add(IEnumerable<IReadOnlyList<CoordPoint>> outlines, int layer, bool isKeepout, int? restrictions)
            {
                var layers = layer is KeepOutLayer or MultiLayer ? copper : [layer];
                if (layer != KeepOutLayer && !isKeepout || !layers.All(copper.Contains)) return;
                var bits = restrictions is null or 0 ? 31 : restrictions.Value;
                foreach (var outline in outlines)
                    keepouts.Add(new Keepout(outline, layers, (bits & 2) != 0, (bits & 1) != 0, (bits & 4) != 0));
            }
            static IEnumerable<IReadOnlyList<CoordPoint>> Around((Pt, Pt)[] lines, Coord width, object source) =>
                PcbPourer.Grow(new CopperShape { Source = source, Layer = 0, Lines = lines, Radius = Math.Max(width.ToRaw(), 2) / 2.0 }, 0, PcbCopper.ArcTolerance)
                    .Select(path => (IReadOnlyList<CoordPoint>)path.Select(p => new Pt(p.X, p.Y).ToCoordPoint()).ToList());

            foreach (var t in _tracks) Add(Around([(Pt.Of(t.Start), Pt.Of(t.End))], t.Width, t), t.Layer, t.IsKeepout, t.KeepoutRestrictions);
            foreach (var a in _arcs) Add(Around(PcbCopper.ArcLines(a), a.Width, a), a.Layer, a.IsKeepout, a.KeepoutRestrictions);
            foreach (var f in _fills)
            {
                var c = (Pt.Of(f.Corner1) + Pt.Of(f.Corner2)) * 0.5;
                var h = (Pt.Of(f.Corner2) - Pt.Of(f.Corner1)) * 0.5;
                Add([new[] { new Pt(-h.X, -h.Y), new Pt(h.X, -h.Y), new Pt(h.X, h.Y), new Pt(-h.X, h.Y) }.Select(q => (c + q.Rotate(f.Rotation)).ToCoordPoint()).ToList()],
                    f.Layer, f.IsKeepout, f.KeepoutRestrictions);
            }
            foreach (var r in _regions.Where(r => r.IsBoardCutout != true && r.Outline.Count >= 3))
                Add([r.Outline], r.Layer, r.IsKeepout, r.KeepoutRestrictions);
            // A cutout in the polygons of a layer closes it to poured copper only.
            foreach (var r in _regions.Where(r => r is { Kind: 1, IsKeepout: false } && r.IsBoardCutout != true && r.Outline.Count >= 3))
                if (r.Layer == MultiLayer || copper.Contains(r.Layer)) keepouts.Add(new Keepout(r.Outline, r.Layer == MultiLayer ? copper : [r.Layer], false, false, true));
            return keepouts;
        }
    }

    IPcbTrack IPcbDocument.CreateTrack(CoordPoint start, CoordPoint end, Coord width, int layer, string? netName)
    {
        var track = new PcbTrack { Start = start, End = end, Width = width, Layer = layer, Net = netName, NetIndex = NetIndexFor(netName) };
        AddTrack(track);
        return track;
    }

    IPcbArc IPcbDocument.CreateArc(CoordPoint center, Coord radius, double startAngle, double endAngle, Coord width, int layer, string? netName)
    {
        var arc = new PcbArc
        {
            Center = center, Radius = radius, StartAngle = startAngle, EndAngle = endAngle, Width = width, Layer = layer,
            Net = netName, NetIndex = NetIndexFor(netName),
        };
        AddArc(arc);
        return arc;
    }

    IPcbVia IPcbDocument.CreateVia(CoordPoint location, Coord diameter, Coord holeSize, int startLayer, int endLayer, string? netName, IPcbVia? like)
    {
        var via = (like as PcbVia)?.CopyOfSettings() ?? new PcbVia();
        (via.Location, via.Diameter, via.HoleSize, via.StartLayer, via.EndLayer) = (location, diameter, holeSize, startLayer, endLayer);
        (via.Net, via.NetIndex) = (netName, NetIndexFor(netName));
        AddVia(via);
        if (like is null) MaskNew(via);
        return via;
    }

    IPcbNet IPcbDocument.AddNet(string name) => _nets[GetOrAddNet(name)];

    IPcbDifferentialPair IPcbDocument.CreateDifferentialPair(string name, string positiveNetName, string negativeNetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        GetOrAddNet(positiveNetName);
        GetOrAddNet(negativeNetName);
        var pair = new PcbDifferentialPair { Name = name, PositiveNetName = positiveNetName, NegativeNetName = negativeNetName };
        AddDifferentialPair(pair);
        return pair;
    }

    void IPcbDocument.AddClass(PcbClass pcbClass)
    {
        ArgumentNullException.ThrowIfNull(pcbClass);
        if (pcbClass.Kind == PcbClassKind.SignalPath)
        {
            var signals = _signalClasses.Find(c => string.Equals(c.Name, pcbClass.Name, StringComparison.OrdinalIgnoreCase));
            if (signals is { SuperClass: true }) return;
            if (signals is null) _signalClasses.Add(signals = new PcbSignalClass { Name = pcbClass.Name, SuperClass = false, UniqueId = AltiumUniqueId.New() });
            signals.Members.Clear();
            signals.Members.AddRange(pcbClass.Members);
            return;
        }
        var kind = KindOf(pcbClass.Kind);
        var own = _classes.Find(c => c.Kind == kind && string.Equals(c.Name, pcbClass.Name, StringComparison.OrdinalIgnoreCase));
        if (own is { SuperClass: true }) return;   // "All Nets" and the like have every object as it is
        if (own is null) AddClass(own = new PcbObjectClass { Kind = kind, Name = pcbClass.Name });
        own.Members.Clear();
        own.Members.AddRange(pcbClass.Members);
    }

    // "All Nets" and the like cannot go.
    bool IPcbDocument.RemoveClass(PcbClassKind kind, string name) => kind == PcbClassKind.SignalPath
        ? _signalClasses.RemoveAll(c => !c.SuperClass && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) > 0
        : KindOf(kind) is var own && _classes.RemoveAll(c => !c.SuperClass && c.Kind == own && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    private static string KindOf(PcbClassKind kind) => kind switch
    {
        PcbClassKind.Net => PcbRuleIndex.NetClass,
        PcbClassKind.Component => PcbRuleIndex.ComponentClass,
        PcbClassKind.Pad => PcbRuleIndex.PadClass,
        PcbClassKind.DifferentialPair => PcbRuleIndex.PairClass,
        _ => throw new NotSupportedException($"Altium has no class of {kind}."),
    };

    void IPcbDocument.SetOutline(PcbOutline outline)
    {
        ArgumentNullException.ThrowIfNull(outline);
        // The cutouts first, so that one that cannot be made leaves the board as it was.
        var cutouts = outline.Cutouts.Select(cutout =>
        {
            var region = new PcbRegion { Layer = MultiLayer, Kind = 1, IsBoardCutout = true };
            region.SetOutline(Corners(cutout));
            return region;
        }).ToList();
        SetBoardOutline(outline.Edges);
        _regions.RemoveAll(r => r.IsBoardCutout == true);
        foreach (var cutout in cutouts) AddRegion(cutout);
    }

    // An outline's corners, its arcs as chords no more than the arc tolerance off them.
    private static List<CoordPoint> Corners(IReadOnlyList<PcbOutlineEdge> edges)
    {
        var corners = new List<CoordPoint>();
        for (var i = 0; i < edges.Count; i++)
        {
            corners.Add(edges[i].Start);
            if (edges[i].Center is not { } center) continue;
            var next = edges[(i + 1) % edges.Count].Start;
            double Angle(CoordPoint p) => Math.Atan2((p.Y - center.Y).ToRaw(), (p.X - center.X).ToRaw()) * 180 / Math.PI;
            var sweep = ((Angle(next) - Angle(edges[i].Start)) % 360 + 360) % 360;
            if (edges[i].Clockwise) sweep -= 360;
            if (sweep == 0) sweep = 360;
            var radius = double.Hypot((edges[i].Start.X - center.X).ToRaw(), (edges[i].Start.Y - center.Y).ToRaw());
            var step = radius > PcbCopper.ArcTolerance ? 2 * Math.Acos(1 - PcbCopper.ArcTolerance / radius) * 180 / Math.PI : 90;
            var count = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / step));
            for (var k = 1; k < count; k++) corners.Add(edges[i].Start.RotateAround(center, sweep * k / count));
        }
        return corners;
    }

    IPcbZone IPcbDocument.CreateZone(IReadOnlyList<PcbOutlineEdge> outline, int layer, string? netName, string? name, int pourOrder, IPcbZone? like)
    {
        var polygon = (like as PcbPolygon)?.CopyOfSettings() ?? new PcbPolygon();
        (polygon.Layer, polygon.Net, polygon.Name, polygon.PourIndex) = (layer, netName, name, pourOrder);
        polygon.SetOutline(outline);
        if (netName is not null) GetOrAddNet(netName);
        AddPolygon(polygon);
        return polygon;
    }

    bool IPcbDocument.RemoveZone(IPcbZone zone) => zone is PcbPolygon polygon && RemovePolygon(polygon);

    void IPcbDocument.CreateKeepout(IReadOnlyList<CoordPoint> outline, IReadOnlyList<int> layers, bool blocksTracks, bool blocksVias, bool blocksPours)
    {
        ArgumentNullException.ThrowIfNull(outline);
        ArgumentNullException.ThrowIfNull(layers);
        if (outline.Count < 3) throw new ArgumentException("A keepout needs at least three corners.", nameof(outline));
        if (!blocksTracks && !blocksVias && !blocksPours) throw new ArgumentException("A keepout must keep something out.");
        // As Keepouts reads them: the Keep-Out Layer closes every copper layer, and the bits are vias, tracks and pours,
        // with those of pads (8 and 16) when all is closed.
        var copper = new PcbRuleIndex(this).CopperLayers;
        if (layers.FirstOrDefault(l => !copper.Contains(l), -1) is >= 0 and var other) throw new ArgumentException($"Layer {other} is not one of the board's copper layers.", nameof(layers));
        var bits = blocksTracks && blocksVias && blocksPours ? 31 : (blocksVias ? 1 : 0) | (blocksTracks ? 2 : 0) | (blocksPours ? 4 : 0);
        foreach (var layer in copper.All(layers.Contains) ? [KeepOutLayer] : layers.Distinct().ToArray())
        {
            var region = new PcbRegion { Layer = layer, IsKeepout = true, KeepoutRestrictions = bits };
            region.SetOutline(outline);
            AddRegion(region);
        }
    }

    private ushort NetIndexFor(string? netName) => netName is null ? (ushort)0xFFFF : GetOrAddNet(netName);
}
