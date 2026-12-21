# Reviewing a board (.PcbDoc)

How to pull the facts a design review needs out of a board: size, stack-up, parts and their
placement, nets, drills, track widths, design rules, polygons and silkscreen. The library reads
these values, and every check below is a few lines of your own code over the model. For unrouted
nets, shorts, clearances and the width and via rules, `board.CheckCopper()` does Altium's copper
checks for you: see [Routing: check the copper](routing.md#check-the-copper). Read
[start-here.md](start-here.md) first.

## Open the board

Cast to `PcbDocument`: the nets, rules, polygons, stack-up and outline are only on the class. The
sections below use this `board`.

```csharp
var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("Board.PcbDoc");
Console.WriteLine($"{board.Components.Count} components, {board.Nets.Count} nets, {board.Pads.Count} pads, " +
    $"{board.Tracks.Count} tracks, {board.Vias.Count} vias, {board.Polygons.Count} polygons, {board.Rules.Count} rules");
```

- `board.Pads` holds every pad, including the pads of components. Each component's other
  primitives (silkscreen, courtyard, 3D bodies) are in the board's flat lists too, linked by
  `ComponentIndex`. `PcbComponent.Children` gives all of one component's primitives.
- Check `board.Diagnostics` for records the reader skipped.

## Board outline and size

`GetBoardOutline()` returns the board edge as a closed list of points. Its bounding box is the
board's size.

```csharp
var outline = board.GetBoardOutline();                // closed polygon; arc edges come as points
var box = CoordRect.Union(outline.Select(p => new CoordRect(p, p)));
Console.WriteLine($"Board: {box.Width.ToMm():F2} x {box.Height.ToMm():F2} mm, {outline.Count} outline points");

double area = 0;                                      // shoelace formula, in mm²
for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
    area += (outline[j].X.ToMm() + outline[i].X.ToMm()) * (outline[j].Y.ToMm() - outline[i].Y.ToMm());
Console.WriteLine($"Area: {Math.Abs(area / 2):F1} mm²");
```

- The outline is empty when the file has no board shape. `board.Bounds` (the extent of all
  primitives) is the fallback.
- Cut-outs inside the board are not part of the outline.

## Layer stack-up

`GetStackup()` lists the physical layers from top to bottom with their thickness and material.

```csharp
var stackup = board.GetStackup();
if (stackup is null)
    Console.WriteLine("No stack-up in the file");
else
{
    foreach (var layer in stackup.Layers)
        Console.WriteLine($"{layer.Name,-16} {layer.Kind,-11} {layer.ThicknessMm * 1000,8:F1} µm  {layer.Material}");
    Console.WriteLine($"{stackup.CopperLayers.Count()} copper layers, {stackup.TotalThicknessMm:F3} mm thick");
}
```

- `Kind` is `Copper`, `Dielectric`, `SolderMask`, `Overlay` or `Paste`. A copper layer's `Layer`
  is its layer id (1, 2, ... 32, or 39-54 for a plane); `stackup.ForLayer(1)` finds the layer for an id.
  `IsPlane` and `Net` tell an internal plane and its net; `SignalLayers` and `Planes` list each kind.
- `board.GetLayerStack()` gives the stack in the form `SetLayerStack` takes (prepreg and core apart,
  Df, plane nets): see [Layer stack](pcb-documents.md#layer-stack).
- 35 µm of copper is 1 oz. `DielectricConstant` is set for dielectrics that store one.
- `board.LayerStack` is an older view of the same data (names and copper flags, no
  thicknesses). Use `GetStackup()`.

## Components: designator, footprint, side, position

On a board `Designator` is the designator, `Comment` the value and `Name` the footprint name. `X`/`Y` are
the footprint's origin in Altium's absolute coordinates; subtract the board origin for
pick-and-place values.

```csharp
var origin = new CoordPoint(
    Coord.Parse(board.BoardParameters?.GetValueOrDefault("ORIGINX") ?? "0mil"),
    Coord.Parse(board.BoardParameters?.GetValueOrDefault("ORIGINY") ?? "0mil"));
var placements = board.Components.Cast<PcbComponent>()
    .Select(part => (
        Designator: part.Designator,
        Footprint: part.Name,
        Side: part.Layer == 32 ? "Bottom" : "Top",
        X: (part.X - origin.X).ToMm(),
        Y: (part.Y - origin.Y).ToMm(),
        part.Rotation,
        part.Comment))
    .OrderBy(p => p.Designator)
    .ToList();
foreach (var p in placements)
    Console.WriteLine($"{p.Designator,-6} {p.Footprint,-28} {p.Side,-6} X={p.X:F3} Y={p.Y:F3} mm {p.Rotation,4:F0}°  {p.Comment}");
```

- `Rotation` is in degrees, counter-clockwise. Bottom-side parts have `Layer == 32`.
- `Designator` and `Comment` are the component's designator and comment texts (the `PcbText`s
  with `IsDesignator` and `IsComment`). `SourceDesignator` is the schematic designator it was
  placed from, which differs after re-annotating on the board.
- `SourceLibReference`, `SourceComponentLibrary` and `SourceUniqueId` link the part back to the
  schematic.
- `OrderBy(p => p.Designator)` sorts R10 before R2. Sort on the number for a natural order.

## Nets: pads, tracks and vias

Primitives carry a `NetIndex` into `board.Nets` (`0xFFFF` means no net), and `Net`, that net's
name (null for no net). A pad's `ComponentIndex` is its component's position in `board.Components`.

```csharp
string PadName(PcbPad pad) => pad.ComponentIndex >= 0
    ? $"{((PcbComponent)board.Components[pad.ComponentIndex]).Designator}-{pad.Designator}"
    : $"free pad {pad.Designator}";

var pads = board.Pads.Cast<PcbPad>().Where(p => p.Net != null).ToLookup(p => p.Net!);
var tracks = board.Tracks.Cast<PcbTrack>().Where(t => t.Net != null).ToLookup(t => t.Net!);
var vias = board.Vias.Cast<PcbVia>().Where(v => v.Net != null).ToLookup(v => v.Net!);
foreach (var net in board.Nets.OrderBy(n => n.Name))
{
    Console.WriteLine($"{net.Name,-10} {tracks[net.Name].Count(),4} tracks {vias[net.Name].Count(),4} vias  " +
        string.Join(" ", pads[net.Name].Select(PadName)));
    if (pads[net.Name].Count() > 1 && !tracks[net.Name].Any() && !vias[net.Name].Any())
        Console.WriteLine($"  {net.Name} has {pads[net.Name].Count()} pads and no tracks or vias");
}
```

- Arcs, fills and regions have `Net` and `NetIndex` too. A net joined only by a polygon pour has no
  tracks; check `board.Polygons` before calling it unrouted.
- "Has tracks" does not mean "fully routed": `board.CheckCopper().Of(PcbCheckKind.Unrouted)` lists the
  connections no copper makes ([check the copper](routing.md#check-the-copper)).
- Classes (net, component and other classes) are in `board.Classes`, differential pairs in
  `board.DifferentialPairs`.

## Track widths per net

Group the tracks by net, and compare each with the Width rule that applies to it.

```csharp
var widths = board.Tracks.Cast<PcbTrack>().Where(t => t.NetIndex != 0xFFFF)
    .GroupBy(t => board.Nets[t.NetIndex].Name)
    .Select(g => (Net: g.Key, Min: g.Min(t => t.Width), Max: g.Max(t => t.Width)))
    .OrderBy(w => w.Net)
    .ToList();
foreach (var (net, min, max) in widths)
    Console.WriteLine($"{net,-10} {min.ToMm():F3} to {max.ToMm():F3} mm");

// Each track against the Width rule that applies to it (the highest-priority one whose scope takes it in).
var outside = board.Tracks.Cast<PcbTrack>().Where(t => t.NetIndex != 0xFFFF)
    .Select(t => (Track: t, Rule: board.FindRule<PcbWidthRule>(t)))
    .Where(x => x.Rule is { } rule && (x.Track.Width < rule.MinLimit || x.Track.Width > rule.MaxLimit))
    .ToList();
foreach (var (track, rule) in outside)
    Console.WriteLine($"{board.Nets[track.NetIndex].Name} track {track.Width.ToMm():F3} mm is outside {rule!.Name}");
```

- `Coord` values compare with `<` and `>`, and work with `Min`/`Max`.
- `FindRule<T>(primitive)` picks the rule as Altium does: of the enabled rules of that kind whose scope
  (`InNet('VBUS')`, `InNetClass('Power')`, ...) takes the primitive in, the highest priority (lowest
  `Priority` number). See [Routing](routing.md#design-rules) for the scopes understood.
- Tracks with `NetIndex == 0xFFFF` are silkscreen, mechanical and courtyard lines, and any copper
  left without a net.

## Drills, smallest hole and annular ring

Vias and through-hole pads (`HoleSize > 0`) are the drilled holes.

```csharp
var vias = board.Vias.Cast<PcbVia>().ToList();
var drilledPads = board.Pads.Cast<PcbPad>().Where(p => p.HoleSize > Coord.Zero).ToList();

var drills = vias.Select(v => (Mm: Math.Round(v.HoleSize.ToMm(), 3), v.IsPlated))
    .Concat(drilledPads.Select(p => (Mm: Math.Round(p.HoleSize.ToMm(), 3), p.IsPlated)))
    .GroupBy(d => d).OrderBy(g => g.Key.Mm).ToList();
foreach (var drill in drills)
    Console.WriteLine($"{drill.Key.Mm:F3} mm {(drill.Key.IsPlated ? "plated" : "non-plated"),-10} x{drill.Count()}");

var smallestHole = drills[0].Key.Mm;
var viaRing = vias.Min(v => (v.Diameter - v.HoleSize).ToMm() / 2);
var padRing = drilledPads.Min(p => (Coord.Min(p.SizeTop.X, p.SizeTop.Y) - p.HoleSize).ToMm() / 2);
Console.WriteLine($"Smallest hole {smallestHole:F3} mm, via ring {viaRing:F3} mm, pad ring {padRing:F3} mm");
```

- A slot (`HoleType == PadHoleType.Slot`) has `HoleSize` as its width and `HoleSlotLength` as
  its length in raw units (`Coord.FromRaw(pad.HoleSlotLength)`).
- The pad ring above uses the top-layer size and a centred hole. Pads can differ per layer
  (`SizeMiddle`, `SizeBottom`) and offset their copper from the hole (`OffsetXFromHoleCenter`).
- A via's `StartLayer`/`EndLayer` tell blind and buried vias from through vias (1 to 32).

## Vias against the rules

The RoutingVias and HoleSize rules hold the limits; compare each via with them.

```csharp
var viaRule = board.Rules.OfType<PcbRoutingViasRule>().First();
var holeRule = board.Rules.OfType<PcbHoleSizeRule>().First();
var findings = new List<string>();
foreach (var via in board.Vias.Cast<PcbVia>())
{
    if (via.Diameter < viaRule.MinWidth || via.HoleSize < viaRule.MinHoleWidth)
        findings.Add($"Via at {via.Location} is under the {viaRule.Name} rule");
    if (via.HoleSize < holeRule.MinLimit || via.HoleSize > holeRule.MaxLimit)
        findings.Add($"Via at {via.Location} breaks the {holeRule.Name} rule");
}
findings.ForEach(Console.WriteLine);
```

- `via.Location` prints in mils. Use `via.Location.X.ToMm()` for millimetres.
- Compare against your fabricator's limits the same way: `Coord.FromMm(0.2)`.

## Design rules

`board.Rules` holds each rule as a typed class (`PcbClearanceRule`, `PcbWidthRule`,
`PcbRoutingViasRule`, `PcbHoleSizeRule`, ...) with its values as `Coord`s.

```csharp
foreach (var rule in board.Rules.Where(r => r.Enabled).OrderBy(r => r.RuleKind).ThenBy(r => r.Priority))
{
    var value = rule switch
    {
        PcbClearanceRule c => $"gap {c.Gap.ToMm():F3} mm",
        PcbWidthRule w => $"width {w.MinLimit.ToMm():F3} / {w.PreferredWidth.ToMm():F3} / {w.MaxLimit.ToMm():F3} mm",
        PcbRoutingViasRule v => $"via {v.MinWidth.ToMm():F3}-{v.MaxWidth.ToMm():F3} mm, hole {v.MinHoleWidth.ToMm():F3}-{v.MaxHoleWidth.ToMm():F3} mm",
        PcbHoleSizeRule h => $"hole {h.MinLimit.ToMm():F3}-{h.MaxLimit.ToMm():F3} mm",
        PcbHoleToHoleClearanceRule h => $"hole to hole {h.Gap.ToMm():F3} mm",
        PcbComponentClearanceRule c => $"component gap {c.Gap.ToMm():F3} mm",
        PcbSolderMaskExpansionRule m => $"mask expansion {m.Expansion.ToMm():F3} mm",
        PcbHeightRule h => $"height up to {h.MaxHeight.ToMm():F2} mm",
        _ => "",
    };
    Console.WriteLine($"{rule.RuleKind,-26} P{rule.Priority} {rule.Name,-26} {rule.Scope1Expression} / {rule.Scope2Expression}  {value}");
}
```

- `RuleKind` is Altium's rule type name ("Clearance", "Width", "RoutingVias"). Several rules of
  one kind differ by scope; `Priority` 1 wins.
- `Scope1Expression`/`Scope2Expression` are Altium query strings (`All`, `InNet('GND')`,
  `IsVia`). `board.ScopeMatches(scope, primitive)` tests one, and `board.FindRule<T>(primitive)` /
  `board.FindClearanceRule(a, b)` pick the rule that applies, as Altium does.
- Every rule also has `Parameters`, the raw key/value pairs as stored (`"GAP" = "7.874mil"`),
  including keys no typed property covers. A rule kind without a class is a `PcbRule` (or
  `PcbHeaderOnlyRule`) with only `Parameters`.
- Other typed rules: `PcbSilkToSolderMaskClearanceRule`, `PcbSilkToSilkClearanceRule`,
  `PcbMinimumSolderMaskSliverRule`, `PcbMinimumAnnularRingRule`, `PcbPasteMaskExpansionRule`,
  `PcbPolygonConnectRule` (with Altium's per-object form: `ThroughHolePads`, `SmdPads`, `Vias`),
  `PcbPlaneClearanceRule`, `PcbPlaneConnectRule`, `PcbDiffPairsRoutingRule`,
  `PcbMatchedLengthsRule`, `PcbLengthRule`, `PcbRoutingLayersRule`, `PcbSupplyNetsRule`,
  `PcbUnRoutedNetRule` and more.

## Components off the board or overlapping

Test each part's origin and extent against the outline, then compare extents pairwise. The
extent below is the part's pads and 3D bodies.

```csharp
bool OnBoard(CoordPoint p) => board.IsOnBoard(p);   // inside the outline, not in a cut-out

// A part's extent: its pads and 3D bodies (silkscreen and text left out).
CoordRect Extent(PcbComponent part) => CoordRect.Union(part.Children
    .Where(c => c is PcbPad or PcbComponentBody).Select(c => c.Bounds));

var findings = new List<string>();
var parts = board.Components.Cast<PcbComponent>().ToList();
foreach (var part in parts)
{
    var e = Extent(part);
    var corners = new[] { e.Min, e.Max, new CoordPoint(e.Min.X, e.Max.Y), new CoordPoint(e.Max.X, e.Min.Y) };
    if (!OnBoard(new CoordPoint(part.X, part.Y)))
        findings.Add($"{part.Designator} is placed off the board");
    else if (!corners.All(OnBoard))
        findings.Add($"{part.Designator} overhangs the board edge");
}
for (var i = 0; i < parts.Count; i++)
    for (var j = i + 1; j < parts.Count; j++)
        if (parts[i].Layer == parts[j].Layer && Extent(parts[i]).Intersects(Extent(parts[j])))
            findings.Add($"{parts[i].Designator} overlaps {parts[j].Designator}");
findings.ForEach(Console.WriteLine);
```

- Bounds are axis-aligned boxes, so parts at 45° and L-shaped bodies report overlaps that are not
  there. Treat findings as candidates.
- Some findings are by design: edge connectors overhang the edge, and small parts can sit under
  a raised module. Look before reporting them.
- A board's mechanical layer types (which layer is the courtyard) are not modelled on
  `PcbDocument`, so this uses 3D bodies rather than courtyards. If you know the courtyard layer
  (often Mechanical 15, layer id 71), use the part's primitives on it instead.
- `PcbComponentBody.OverallHeight` and `StandoffHeight` give heights for a height check.

## Silkscreen and designators

Silkscreen is layers 33 (top overlay) and 34 (bottom overlay). Text has `Height`, `StrokeWidth`
(stroke fonts), `IsTrueType` and `IsMirrored`; a component shows its designator when `NameOn`.

```csharp
var minHeight = Coord.FromMm(0.8);
var minStroke = Coord.FromMm(0.15);
var findings = new List<string>();
foreach (var text in board.Texts.Cast<PcbText>().Where(t => t.Layer is 33 or 34))
{
    if (text.Height < minHeight || (!text.IsTrueType && text.StrokeWidth < minStroke))
        findings.Add($"Small silk text '{text.Text}': {text.Height.ToMm():F2} mm high, {text.StrokeWidth.ToMm():F2} mm stroke");
    if (text.Layer == 34 && !text.IsMirrored)
        findings.Add($"Bottom silk text '{text.Text}' is not mirrored");
}
foreach (var part in board.Components.Cast<PcbComponent>().Where(c => !c.NameOn))
    findings.Add($"{part.Designator}: designator hidden");
findings.ForEach(Console.WriteLine);
```

- Silkscreen lines are `board.Tracks` and `board.Arcs` on layers 33/34; their `Width` is the line
  width.
- A part's designator text is `part.Children.OfType<PcbText>().First(t => t.IsDesignator)`;
  `part.Designator` is its text.
- `text.Bounds` is the area the text covers, rotated and mirrored: stroke text's glyph ink (from
  `PcbStrokeFontMetrics`, plus half the stroke width) or an inverted text's rectangle. It suits a
  silk-over-pad check. TrueType text is the exception: its bounds are an estimate (0.6 × height a
  character).

## Polygons (copper pours)

`board.Polygons` holds each pour's outline and settings. Its `Net` is the net's name.

```csharp
foreach (var pour in board.Polygons)
{
    Console.WriteLine($"{pour.Name,-16} layer {pour.Layer,-3} net {pour.Net,-6} {pour.Vertices.Count,3} vertices  " +
        $"{(pour.RemoveDead ? "removes dead copper" : "keeps dead copper")}");
}
var poured = board.Regions.Cast<PcbRegion>().Count(r => r.PolygonIndex != 0xFFFF);
Console.WriteLine($"{poured} poured copper regions");
```

- `Vertices` is the outline Altium pours inside. The poured copper is stored as regions in
  `board.Regions` with `PolygonIndex` set.
- Other settings: `HatchStyle`, `PourOverSameNetPolygons`, `RemoveIslandsByArea`,
  `RemoveNarrowNecks`, `MinTrack`, `IsHidden`.

## Limits

- **Copper checks only.** `CheckCopper` finds unrouted connections, shorts, clearance, width, via and
  board-edge errors. Silk-to-mask, solder-mask slivers, acid traps and similar checks need geometry you
  write yourself.
- **Mechanical layer kinds only where Altium saved them.** `board.MechanicalLayers` gives each
  layer's kind (courtyard, assembly, 3D body) and its pair, as the board's settings hold them; a
  board whose layers were never given a kind says nothing about which is the courtyard.
- **Lengths.** `PcbNet.RoutedLength` and similar fields hold what Altium last saved, if anything;
  they are not recomputed. Sum track lengths yourself for a current figure.
- **Panels.** In a panel (`board.EmbeddedBoards`) the tiled boards are references to other files;
  their content is not merged into the panel's lists.

Back to [the index](README.md). Types and members: [API reference](../../API-REFERENCE.md#pcb-document-types).
