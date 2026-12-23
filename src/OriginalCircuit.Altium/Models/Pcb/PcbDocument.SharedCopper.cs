using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// The board's copper and holes as plain geometry.
public sealed partial class PcbDocument
{
    IReadOnlyList<PcbCopperShape> IPcbDocument.GetCopper()
    {
        var index = new PcbRuleIndex(this);
        return PcbCopper.Shapes(this, index).Select(s =>
        {
            var pour = s.Source is PcbRegion { PolygonIndex: not 0xFFFF } r && r.PolygonIndex < _polygons.Count ? _polygons[r.PolygonIndex] : null;
            var kind = s.Source switch
            {
                PcbTrack => PcbScopeTest.Track,
                PcbArc => PcbScopeTest.Arc,
                PcbVia => PcbScopeTest.Via,
                PcbPad p => p.HoleSize > Coord.Zero ? PcbScopeTest.ThroughHolePad : PcbScopeTest.SmdPad,
                PcbFill => PcbScopeTest.Fill,
                _ => pour is null ? PcbScopeTest.Region : PcbScopeTest.Zone,
            };
            return new PcbCopperShape(s.Source, kind, s.Layer, s.Net)
            {
                Component = s.Component,
                Zone = pour,
                Lines = s.Lines.Select(l => (l.A.ToCoordPoint(), l.B.ToCoordPoint())).ToList(),
                Areas = s.Areas.Select(a => new PcbCopperArea(Ring(a.Outer), a.Holes.Select(Ring).ToList())).ToList(),
                Radius = Coord.FromRaw((int)Math.Round(s.Radius)),
                Tolerance = Coord.FromRaw((int)Math.Round(s.Slack)),
            };
        }).ToList();
        static IReadOnlyList<CoordPoint> Ring(Pt[] ring) => ring.Select(p => p.ToCoordPoint()).ToList();
    }

    IReadOnlyList<PcbHole> IPcbDocument.GetHoles()
    {
        var index = new PcbRuleIndex(this);
        var holes = new List<PcbHole>();
        foreach (var v in _vias.Where(v => v.HoleSize > Coord.Zero))
            holes.Add(new PcbHole(v, v.Location, v.Location, v.HoleSize, v.IsPlated, index.ViaLayers(v), v.Net ?? GetNetName(v.NetIndex)));
        holes.AddRange(_pads.Where(p => p.HoleSize > Coord.Zero).Select(p => HoleOf(p, index)));
        return holes;
    }

    internal PcbHole HoleOf(PcbPad p, PcbRuleIndex index)
    {
        // A slot is as wide as the hole size and as long as the slot length, turned with its own angle and the pad's;
        // a square hole is taken as the circle round it.
        var half = p.HoleType == PadHoleType.Slot ? Math.Max(p.HoleSlotLength - p.HoleSize.ToRaw(), 0) / 2.0 : 0;
        var along = new Pt(half, 0).Rotate(p.HoleRotation + p.Rotation);
        var width = p.HoleType == PadHoleType.Square ? Coord.FromRaw((int)Math.Ceiling(p.HoleSize.ToRaw() * Math.Sqrt(2))) : p.HoleSize;
        return new PcbHole(p, (Pt.Of(p.Location) - along).ToCoordPoint(), (Pt.Of(p.Location) + along).ToCoordPoint(), width, p.IsPlated,
            index.CopperLayers, p.Net ?? GetNetName(p.NetIndex));
    }
}
