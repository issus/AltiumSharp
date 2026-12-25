using System;
using System.Globalization;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// An outline vertex of a shape-based region — a point with optional arc data (37 bytes on disk:
/// isRound + X/Y/CenterX/CenterY/Radius as int32 + start/end angle as double). See
/// docs/decompile/feature-shapebased-regions.md.
/// </summary>
public sealed class PcbExtendedVertex
{
    /// <summary>Raw "is round" byte (0 = straight segment, non-zero = arc).</summary>
    public byte IsRoundRaw { get; set; }
    /// <summary>Vertex X (internal units).</summary>
    public int X { get; set; }
    /// <summary>Vertex Y (internal units).</summary>
    public int Y { get; set; }
    /// <summary>Arc center X.</summary>
    public int CenterX { get; set; }
    /// <summary>Arc center Y.</summary>
    public int CenterY { get; set; }
    /// <summary>Arc radius.</summary>
    public int Radius { get; set; }
    /// <summary>Arc start angle (degrees).</summary>
    public double StartAngle { get; set; }
    /// <summary>Arc end angle (degrees).</summary>
    public double EndAngle { get; set; }
}

/// <summary>
/// A shape-based region (ShapeBasedRegions6 storage). Like a region but with arc-capable extended
/// outline vertices. Modeled byte-exact by preserving the raw header/length bytes and the typed
/// geometry. See docs/decompile/feature-shapebased-regions.md.
/// <para>
/// Implements <see cref="IPrimitive"/> so it is a first-class drawable alongside the other PCB
/// primitives — in particular so component-owned shape-based courtyards and 3D bodies (the common
/// home for footprint 3D bodies on modern boards) surface in <see cref="PcbComponent.Children"/>.
/// </para>
/// </summary>
public sealed class PcbShapeBasedRegion : IPrimitive
{
    /// <summary>Record type byte (0x0B = shape-based region, 0x0C = shape-based component body).</summary>
    internal byte TypeByte { get; set; } = 0x0B;

    /// <summary>Layer byte.</summary>
    public byte Layer { get; set; }
    /// <summary>Raw flags1 byte (bit 0x04 cleared = locked, 0x02 = polygon outline).</summary>
    internal byte Flags1 { get; set; } = 0x04;
    /// <summary>Raw flags2 byte (2 = keepout).</summary>
    internal byte Flags2 { get; set; }
    /// <summary>Net index (0xFFFF = none).</summary>
    public ushort NetIndex { get; set; } = 0xFFFF;
    /// <summary>Polygon index.</summary>
    public ushort PolygonIndex { get; set; } = 0xFFFF;
    /// <summary>Component index (0xFFFF = free).</summary>
    public ushort ComponentIndex { get; set; } = 0xFFFF;
    // The fixed header bytes after ComponentIndex (union-index-none "FF FF FF FF 00") and after the hole
    // count ("00 00"), and the SubRecord-1 length, are all constants/derived — written by the serializer,
    // not captured (verified across all 209 corpus shape-based records).
    /// <summary>
    /// The property block as an ordered, authorable key/value list (the <c>V7_LAYER</c>/<c>NAME</c>/
    /// <c>KIND</c>/<c>ISSHAPEBASED</c>… params), in source order. Reconstructed byte-for-byte by joining
    /// <c>KEY=VALUE</c> with <c>|</c> (a null value preserves a rare segment that has no <c>=</c>). This
    /// replaces the former opaque raw-byte capture. Authorable from scratch.
    /// </summary>
    public List<KeyValuePair<string, string?>> Properties { get; } = new();
    /// <summary>Count of NUL bytes that terminate the property block (inside its length-prefixed span).</summary>
    internal int PropsInnerNulls { get; set; }
    /// <summary>Whether an extra trailing NUL byte follows the property block's length-prefixed span.</summary>
    internal bool PropsHasTrailingNull { get; set; }

    /// <summary>Looks up a property value by key (case-insensitive); null if absent.</summary>
    public string? GetProperty(string key)
    {
        foreach (var p in Properties)
            if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }
    /// <summary>Outline vertices (the last is the closing vertex; <c>count</c> on disk is N-1).</summary>
    public List<PcbExtendedVertex> Outline { get; } = new();
    /// <summary>Hole contours (simple x/y double vertices).</summary>
    public List<List<(double X, double Y)>> Holes { get; } = new();

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            if (Outline.Count == 0)
                return CoordRect.Empty;

            int minX = Outline[0].X, maxX = minX, minY = Outline[0].Y, maxY = minY;
            for (var i = 1; i < Outline.Count; i++)
            {
                var v = Outline[i];
                if (v.X < minX) minX = v.X;
                if (v.X > maxX) maxX = v.X;
                if (v.Y < minY) minY = v.Y;
                if (v.Y > maxY) maxY = v.Y;
            }
            return new CoordRect(
                new CoordPoint(Coord.FromRaw(minX), Coord.FromRaw(minY)),
                new CoordPoint(Coord.FromRaw(maxX), Coord.FromRaw(maxY)));
        }
    }

    /// <summary>
    /// Replaces the outline with a straight-segment polygon through the given points (arc data dropped),
    /// keeping the holes. Used to mirror a <see cref="PcbRegion.SetOutline"/> onto this shape-based twin so
    /// the two stored copies of the region stay consistent.
    /// </summary>
    internal void SetLineOutline(IReadOnlyList<CoordPoint> points)
    {
        Outline.Clear();
        foreach (var p in points)
            Outline.Add(new PcbExtendedVertex { X = p.X.ToRaw(), Y = p.Y.ToRaw() }); // IsRoundRaw = 0 (line segment)
        // Altium closes a shape-based outline by repeating its first vertex; without it the last edge is lost.
        if (points.Count > 0 && points[^1] != points[0])
            Outline.Add(new PcbExtendedVertex { X = points[0].X.ToRaw(), Y = points[0].Y.ToRaw() });
    }

    /// <summary>Replaces the properties with those of a property block (<c>KEY=VALUE</c> joined with <c>|</c>).</summary>
    internal void SetProperties(string text)
    {
        Properties.Clear();
        foreach (var pair in text.Split('|'))
        {
            var eq = pair.IndexOf('=');
            Properties.Add(eq < 0 ? new KeyValuePair<string, string?>(pair, null) : new(pair[..eq], pair[(eq + 1)..]));
        }
    }

    /// <summary>Sets the <c>PADINDEX</c> of a custom pad's shape, which has one; removes it when the pad is gone.</summary>
    internal void SetPadIndex(int? padIndex)
    {
        var i = FindProperty("PADINDEX");
        if (i < 0) return;
        if (padIndex is { } index)
            Properties[i] = new(Properties[i].Key, index.ToString(CultureInfo.InvariantCulture));
        else
            Properties.RemoveAt(i);
    }

    /// <summary>
    /// Made by the writer from its region (a region added in code), and so remade from the region on each write.
    /// </summary>
    internal bool IsGenerated { get; set; }

    /// <summary>
    /// Moves this shape-based region/body by the given offset, shifting every outline and hole vertex
    /// (arc centers included) and the linked 3D-model placement (the <c>MODEL.2D.X</c>/<c>MODEL.2D.Y</c>
    /// properties, when present) so the 2D shape and the 3D model stay aligned.
    /// </summary>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    public void Translate(Coord dx, Coord dy)
    {
        var rdx = dx.ToRaw();
        var rdy = dy.ToRaw();

        foreach (var v in Outline)
        {
            v.X += rdx;
            v.Y += rdy;
            if (v.IsRoundRaw != 0) // arc vertex: shift its center too
            {
                v.CenterX += rdx;
                v.CenterY += rdy;
            }
        }

        double ddx = rdx, ddy = rdy;
        foreach (var hole in Holes)
            for (var i = 0; i < hole.Count; i++)
                hole[i] = (hole[i].X + ddx, hole[i].Y + ddy);

        TranslateMilProperty("MODEL.2D.X", dx);
        TranslateMilProperty("MODEL.2D.Y", dy);
    }

    // Mirrors left-right about the vertical line x = axis (a component flip; see PcbComponent.Flip).
    // A body's twin also takes the flipped side's projection and model rotation, as PcbComponentBody.MirrorX does.
    internal void MirrorX(Coord axis)
    {
        long ax = 2L * axis.ToRaw();
        foreach (var v in Outline)
        {
            v.X = checked((int)(ax - v.X));
            if (v.IsRoundRaw != 0)
            {
                v.CenterX = checked((int)(ax - v.CenterX));
                (v.StartAngle, v.EndAngle) = PcbComponentFlip.MirrorArc(v.StartAngle, v.EndAngle);
            }
        }
        foreach (var hole in Holes)
            for (var i = 0; i < hole.Count; i++)
                hole[i] = (ax - hole[i].X, hole[i].Y);

        var ix = FindProperty("MODEL.2D.X");
        if (ix >= 0 && Properties[ix].Value is { } vx && Coord.TryParse(vx, out var x))
            Properties[ix] = new(Properties[ix].Key, FormatMil(axis + axis - x));
        SetAngleProperty("MODEL.2D.ROTATION", a => -a, "0.######");
        SetAngleProperty("MODEL.3D.ROTZ", a => 180 + a, "0.000");   // see PcbComponentBody.MirrorX
        var ip = FindProperty("BODYPROJECTION");
        if (ip >= 0) Properties[ip] = new(Properties[ip].Key, Properties[ip].Value == "1" ? "0" : "1");
    }

    private void SetAngleProperty(string key, Func<double, double> change, string format)
    {
        var i = FindProperty(key);
        if (i < 0 || Properties[i].Value is not { } value
            || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var current))
            return;
        Properties[i] = new(Properties[i].Key, PcbRotation.Normalize360(change(current)).ToString(format, CultureInfo.InvariantCulture));
    }

    // The layer id, which for a mechanical layer above 16 is in its name only: its byte is that of Mechanical 16.
    internal int NamedLayer =>
        FindProperty("V7_LAYER") is >= 0 and var i && Serialization.Writers.PcbLibWriter.LayerNameToLayer(Properties[i].Value) is > 0xFF and var id ? id : Layer;

    /// <summary>Sets the layer, and the <c>V7_LAYER</c> property that names it.</summary>
    internal void SetLayer(int layer)
    {
        if (layer is < 0 or > 255 && PcbMechanicalLayer.NumberOf(layer) is null) return;
        Layer = Serialization.Writers.PcbLibWriter.V6LayerByte(layer);
        var i = FindProperty("V7_LAYER");
        if (i >= 0) Properties[i] = new(Properties[i].Key, Serialization.Writers.PcbDocWriter.LayerByteToName(layer));
    }

    /// <summary>
    /// Rotates this shape-based region/body counter-clockwise by <paramref name="degrees"/> about
    /// <paramref name="pivot"/>: turns every outline and hole vertex (arc centres included) and the linked
    /// 3D-model placement — the <c>MODEL.2D.X</c>/<c>MODEL.2D.Y</c> point is rotated and the
    /// <c>MODEL.2D.ROTATION</c> placement angle is spun (when present). The intrinsic model mounting
    /// (<c>MODEL.3D.ROTX/Y/Z</c>) is left untouched — the renderer's in-plane rotation is
    /// <c>MODEL.2D.ROTATION</c> on top of <c>MODEL.3D.ROTZ</c>, so advancing both would rotate the body twice.
    /// </summary>
    /// <param name="degrees">The rotation angle in degrees (counter-clockwise).</param>
    /// <param name="pivot">The point to rotate about.</param>
    public void Rotate(double degrees, CoordPoint pivot)
    {
        var (cos, sin) = PcbRotation.CosSin(degrees);
        double cx = pivot.X.ToRaw(), cy = pivot.Y.ToRaw();

        foreach (var v in Outline)
        {
            var (nx, ny) = PcbRotation.RotateRaw(v.X, v.Y, cx, cy, cos, sin);
            v.X = checked((int)Math.Round(nx));
            v.Y = checked((int)Math.Round(ny));
            if (v.IsRoundRaw != 0) // arc vertex: rotate its centre too
            {
                var (ncx, ncy) = PcbRotation.RotateRaw(v.CenterX, v.CenterY, cx, cy, cos, sin);
                v.CenterX = checked((int)Math.Round(ncx));
                v.CenterY = checked((int)Math.Round(ncy));
            }
        }

        foreach (var hole in Holes)
            for (var i = 0; i < hole.Count; i++)
                hole[i] = PcbRotation.RotateRaw(hole[i].X, hole[i].Y, cx, cy, cos, sin);

        RotateMilPointProperty("MODEL.2D.X", "MODEL.2D.Y", cx, cy, cos, sin);
        AddAngleProperty("MODEL.2D.ROTATION", degrees);
    }

    private int FindProperty(string key)
    {
        for (var i = 0; i < Properties.Count; i++)
            if (string.Equals(Properties[i].Key, key, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private static string FormatMil(Coord c)
        => c.ToMils().ToString("0.######", CultureInfo.InvariantCulture) + "mil";

    /// <summary>
    /// Shifts a mil-encoded coordinate property (e.g. <c>MODEL.2D.X</c>) by <paramref name="delta"/>,
    /// reformatting in Altium's <c>0.######mil</c> form. No-op when the key is absent or unparseable
    /// (so a property that isn't a coordinate is never corrupted).
    /// </summary>
    private void TranslateMilProperty(string key, Coord delta)
    {
        var i = FindProperty(key);
        if (i < 0 || Properties[i].Value is not { } value || !Coord.TryParse(value, out var coord))
            return;
        Properties[i] = new KeyValuePair<string, string?>(Properties[i].Key, FormatMil(coord + delta));
    }

    /// <summary>
    /// Rotates a mil-encoded point stored as two properties (X and Y keys) about (<paramref name="cx"/>,
    /// <paramref name="cy"/>). No-op when either key is absent or unparseable.
    /// </summary>
    private void RotateMilPointProperty(string keyX, string keyY, double cx, double cy, double cos, double sin)
    {
        int ix = FindProperty(keyX), iy = FindProperty(keyY);
        if (ix < 0 || iy < 0) return;
        if (Properties[ix].Value is not { } vx || !Coord.TryParse(vx, out var px)) return;
        if (Properties[iy].Value is not { } vy || !Coord.TryParse(vy, out var py)) return;
        var (nx, ny) = PcbRotation.RotateRaw(px.ToRaw(), py.ToRaw(), cx, cy, cos, sin);
        Properties[ix] = new KeyValuePair<string, string?>(Properties[ix].Key, FormatMil(Coord.FromRaw(checked((int)Math.Round(nx)))));
        Properties[iy] = new KeyValuePair<string, string?>(Properties[iy].Key, FormatMil(Coord.FromRaw(checked((int)Math.Round(ny)))));
    }

    /// <summary>
    /// Adds <paramref name="degrees"/> to a degrees-encoded angle property (normalized to [0, 360)).
    /// No-op when the key is absent or unparseable.
    /// </summary>
    private void AddAngleProperty(string key, double degrees)
    {
        var i = FindProperty(key);
        if (i < 0 || Properties[i].Value is not { } value
            || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var current))
            return;
        var rotated = PcbRotation.Normalize360(current + degrees);
        Properties[i] = new KeyValuePair<string, string?>(Properties[i].Key, rotated.ToString("0.######", CultureInfo.InvariantCulture));
    }
}
