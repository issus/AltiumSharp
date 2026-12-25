# Creating and editing boards (PcbDoc)

How to build or change a `.PcbDoc` in code: start from Altium's blank board, set the outline, add
nets, copper, text and pours, place footprints from a library, move and rotate parts, remove
routing, and save. Routing, pouring and checking the copper are in [Routing](routing.md). Units,
layers and namespaces are in [start-here.md](start-here.md).

## Start a board

Start from Altium's own blank board: it has Altium's layer stack, default design rules, settings and
a 6000 x 4000 mil outline at (1000, 1000) mil, and no nets or primitives.

```csharp
var board = AltiumLibrary.CreateBlankPcbDoc(copperLayers: 4);
board.SetLayerName(2, "L2-GND");          // the inner layers start as "Layer 1" and "Layer 2"
board.SetLayerName(3, "L3-PWR");
board.MechanicalLayers[13].Name = "Fab Notes";
board.MechanicalLayers[13].Enabled = true;
```

- `copperLayers` is 2 (the default), 4 or 6; for any other stack see [Layer stack](#layer-stack).
  Layer ids: 1 top, 2-31 mid-layers, 32 bottom, 39-54 planes (see [start-here.md](start-here.md#pcb-layers)).
- `SetLayerName(layer, name)` renames a copper layer of the stack as Altium's Layer Stack Manager
  does; `board.GetStackup()` lists the stack (names, thickness, layer ids). Changes to
  `board.MechanicalLayers` (names, enabled, layer types, pairs) are saved with the board.
- `new PcbDocument()` is an empty document with no layer stack, rules or outline. It saves and
  renders, but use the blank for a file meant to open in Altium Designer.
- To edit an existing board, open it instead: `(PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path)`.
- `board.Rules` holds the design rules (`PcbRule`); `AddRule` / `RemoveRule` change the list.

## Layer stack

`SetLayerStack` gives a board any stack Altium supports: up to 32 signal layers and 16 planes,
with each copper thickness, dielectric, material, Dk and Df your fabricator quotes. Build it layer by
layer, top copper to bottom copper, or start from `Standard`:

```csharp
var board = AltiumLibrary.CreateBlankPcbDoc();
var stack = new PcbLayerStackDefinition()
    .Signal("L1-TOP", Coord.FromMm(0.035))
    .Prepreg(Coord.FromMm(0.21), "2116", dielectricConstant: 4.3, lossTangent: 0.02)
    .Plane("L2-GND", net: "GND")
    .Core(Coord.FromMm(0.2), "FR-4", 4.6)
    .Signal("L3-SIG")
    .Prepreg(Coord.FromMm(0.55), "7628", 4.4)
    .Signal("L4-SIG")
    .Core(Coord.FromMm(0.2), "FR-4", 4.6)
    .Plane("L5-PWR", net: "3V3", pullback: Coord.FromMils(30))
    .Prepreg(Coord.FromMm(0.21), "2116", 4.3, 0.02)
    .Signal("L6-BOT", Coord.FromMm(0.035));
board.SetLayerStack(stack);
Console.WriteLine($"{stack.Thickness.ToMm():0.00} mm");

var eightLayers = PcbLayerStackDefinition.Standard(8, boardThickness: Coord.FromMm(1.6));
var read = board.GetLayerStack()!;               // the stack a board has, to change and set back
read.Layers[2].Net = "GND";
board.SetLayerStack(read);
```

- Layer ids: signal layers get 1 (top), 2, 3... in order and 32 (bottom); planes get 39, 40...
  (Internal Plane 1, 2...). Set `PcbStackLayer.Layer` to choose one. A stack read from a board
  keeps its ids, so changing it leaves the board's copper where it is.
- `Signal`, `Plane`, `Prepreg`, `Core` and `Dielectric` take a name (null gives Altium's: Top
  Layer, Layer 1..., Bottom Layer, Dielectric 1...), and copper defaults to 1 oz (1.4 mil, as
  Altium counts it); `PcbLayerStackDefinition.Ounces(2)` gives 2 oz. `TopSolderMask` and
  `BottomSolderMask` set the masks (0.4 mil, Dk 3.5 by default).
- `Standard(n)` is the usual symmetric build: prepreg under the outer layers, cores and prepregs
  alternating inside, the dielectric shared out to reach the board thickness.
- It throws `InvalidOperationException` if the stack is one Altium cannot hold (two copper layers
  touching, a plane on the outside, too many layers) or if primitives are on a layer it drops.
- A plane is solid copper on its net: it joins the vias and through-hole pads of that net that
  pass through it (as `CheckCopper` sees it), with thermal reliefs or direct connections as the
  PlaneConnect rule says. Nothing is routed or poured on a plane.
- Every table Altium keeps for the stack is rewritten as its Layer Stack Manager would write it, its
  own copy included (via spans that lose a layer are dropped; the through span runs top to bottom).

## Board outline

`SetBoardOutline` takes a rectangle, with rounded corners if you give a radius, or any polygon's corners.

```csharp
board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMils(2000), Coord.FromMils(1200)),
    cornerRadius: Coord.FromMils(100));

var notch = new[] { (0, 0), (2000, 0), (2000, 1200), (1200, 1200), (1200, 900), (0, 900) };   // mils
board.SetBoardOutline(notch.Select(c => new CoordPoint(Coord.FromMils(c.Item1), Coord.FromMils(c.Item2))));

bool onBoard = board.IsOnBoard(new CoordPoint(Coord.FromMils(500), Coord.FromMils(500)));
```

- It writes both parameter views (`BoardParameters`, `BoardParametersOrdered`) as Altium does: a
  rounded corner is an arc vertex. The board's layer-stack region (`BoardRegions[0]`) follows.
- `GetBoardOutline()` reads the current outline on each call; arcs come back as points.
- `IsOnBoard(point)` is true inside the outline or on its edge, and false inside a board cut-out
  (a region with `IsBoardCutout`). `PcbGeometry.IsInside(polygon, point)` tests any polygon.

For other curves, give the edges: each `PcbOutlineEdge` runs from its start to the next edge's
start, straight or as an arc about a centre.

```csharp
CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));
board.SetBoardOutline(new[]
{
    PcbOutlineEdge.Line(Mm(0, 0)),
    PcbOutlineEdge.Line(Mm(40, 0)),
    PcbOutlineEdge.Arc(Mm(40, 20), center: Mm(30, 20)),             // a half-round tab, anticlockwise to (20, 20)
    PcbOutlineEdge.Line(Mm(20, 20)),
    PcbOutlineEdge.Line(Mm(0, 20)),
});
foreach (var edge in board.GetBoardOutlineEdges())
    Console.WriteLine(edge.IsArc ? $"arc from {edge.Start} about {edge.Center}" : $"line from {edge.Start}");
```

- An arc's two ends must be the same distance from its centre; `clockwise: true` turns it the other
  way (a notch rather than a tab). `GetBoardOutlineEdges()` reads any board's outline this way.
- `PcbPolygon.SetOutline(edges)` gives a polygon the same kind of outline; pouring follows its arcs.

## Nets

A net is a name in `board.Nets`. Pads, tracks, arcs, vias, fills and regions join a net through
`NetIndex`, their net's position in that list, which is what the file stores.

```csharp
board.AddNet(new PcbNet { Name = "GND" });
board.AddNet(new PcbNet { Name = "VCC" });
ushort NetIndex(string name) => board.GetOrAddNet(name);   // the net's index, adding the net if the board lacks it
```

- `NetIndex` 65535 (`0xFFFF`) means no net, the default.
- Setting `Net` (or the builders' `.Net("VCC")`) works too: saving puts the primitive on the net of
  that name, adding the net if needed. On a board read from a file, `Net` is already the net's name.
- A name changed since reading wins over `NetIndex`; otherwise `NetIndex` is saved as it stands.
- Nets are not taken from a schematic: the library has no ECO / "update PCB". Make the nets and
  assign pads yourself (a netlist can come from the [project](projects-and-netlists.md)).

## Tracks, arcs and vias

Free primitives (not part of a component) are added straight to the board.

```csharp
var vcc = NetIndex("VCC");
board.AddTrack(new PcbTrack
{
    Start = new CoordPoint(Coord.FromMm(5), Coord.FromMm(10)),
    End = new CoordPoint(Coord.FromMm(20), Coord.FromMm(10)),
    Width = Coord.FromMm(0.3),
    Layer = 1,                                     // top copper
    NetIndex = vcc,
});
board.AddArc(new PcbArc
{
    Center = new CoordPoint(Coord.FromMm(20), Coord.FromMm(12)),
    Radius = Coord.FromMm(2),
    StartAngle = 270,                              // from (20, 10) round to (22, 12)
    EndAngle = 360,
    Width = Coord.FromMm(0.3),
    Layer = 1,
    NetIndex = vcc,
});
board.AddVia(new PcbVia
{
    Location = new CoordPoint(Coord.FromMm(22), Coord.FromMm(12)),
    Diameter = Coord.FromMm(0.6),
    HoleSize = Coord.FromMm(0.3),                  // top (1) to bottom (32) unless StartLayer/EndLayer say otherwise
    NetIndex = vcc,
});
board.ApplyMaskRules();                            // solder mask on new vias, by the board's rules
```

- A `new PcbVia` is open on both sides whatever the rules say. `ApplyMaskRules()` covers the vias whose
  SolderMaskExpansion rule is tented and opens the others by that rule's expansion, as Altium does; vias
  with a mask set by hand stay. Call it after a change of those rules too. `board.Route(...)` does it for its own vias.
- Arcs run counter-clockwise from `StartAngle` to `EndAngle` (degrees from +X).
- Connection is by geometry: a track joins a pad or via only if its end lies on it. To route from
  pad to pad on the pad's net, with the design rules' widths and via sizes, use
  [`board.Route(pad)`](routing.md#route-from-pad-to-pad).
- The [PCB fluent builders](../../API-REFERENCE.md#pcb-fluent-builders) (`PcbTrack.Create()...`)
  make the same objects; set `NetIndex` on the result.

## Text, fills and copper regions

Board text, rectangular fills and polygonal copper regions are added the same way. A fill or region
on a copper layer joins a net through `NetIndex`.

```csharp
board.AddText(new PcbText
{
    Text = "REV A",
    Location = new CoordPoint(Coord.FromMm(2), Coord.FromMm(2)),   // the text's bottom-left corner
    Height = Coord.FromMm(1.5),
    StrokeWidth = Coord.FromMm(0.2),
    Layer = 33,                                    // top overlay
});
board.AddFill(new PcbFill
{
    Corner1 = new CoordPoint(Coord.FromMm(30), Coord.FromMm(2)),
    Corner2 = new CoordPoint(Coord.FromMm(35), Coord.FromMm(6)),
    Layer = 32,                                    // bottom copper
    NetIndex = NetIndex("GND"),
});
var copper = PcbRegion.Create().OnLayer(1)
    .AddPoint(Coord.FromMm(40), Coord.FromMm(2)).AddPoint(Coord.FromMm(48), Coord.FromMm(2))
    .AddPoint(Coord.FromMm(48), Coord.FromMm(8))
    .Build();
copper.NetIndex = NetIndex("GND");
board.AddRegion(copper);
```

- A fill is an axis-aligned rectangle (`Rotation` turns it). A region is any polygon. Both are solid
  copper exactly as drawn, with no clearance cut around other nets.

## Polygon pours

A `PcbPolygon` is a pour outline. Its `Net` is the net's name (the file stores the net's index).

```csharp
var pour = new PcbPolygon { Layer = 32, Name = "GND_Bottom", Net = "GND" };
foreach (var (x, y) in new[] { (1.0, 1.0), (49.0, 1.0), (49.0, 29.0), (1.0, 29.0), (1.0, 1.0) })   // closed: last = first
    pour.AddVertex(new CoordPoint(Coord.FromMm(x), Coord.FromMm(y)));
board.AddPolygon(pour);
```

- Until poured it has no copper: `board.Pour(pour)` or `board.PourAll()` pour it as Altium does (see
  [Routing: pour polygons](routing.md#pour-polygons)), or repour in Altium Designer (Tools > Polygon
  Pours > Repour All). The renderers draw only poured copper.
- A pour read from a file keeps the copper Altium made (as regions), but moving anything does not
  update it: pour again.

## Place a footprint from a library

`PlaceFootprint` places a copy of a library footprint: its primitives join the board, a designator
text is added, the 3D models it shows come along, and the part is turned, flipped and moved.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var qfn = (PcbComponent)footprints["QFN-24"]!;
var part = board.PlaceFootprint(qfn, "U1", new CoordPoint(Coord.FromMm(25), Coord.FromMm(15)),
    rotation: 90, comment: "MAX5719");
var second = board.PlaceFootprint(qfn, "U2", new CoordPoint(Coord.FromMm(40), Coord.FromMm(15)),
    bottomSide: true);                             // the same footprint again, on the bottom
board.FlipComponent(second);                       // and back to the top
```

- The library footprint is left as it was, so it can be placed any number of times.
  `footprint.Copy()` gives a copy of your own to change first.
- `rotation` is the part's `Rotation` as Altium shows it; on the bottom, Altium's frame is mirrored
  top-to-bottom before that rotation.
- The designator text is 60 mil high on the overlay, above the part; a `comment` adds a hidden
  comment text below it (`CommentOn` shows it).
- `FlipComponent` (or `part.Flip()`) turns a part over as Altium's flip does: everything is mirrored
  about its reference point, top and bottom layers swap (copper, overlay, paste, mask, and each
  mechanical layer with its pair in `board.MechanicalLayers`), text reads mirrored, and
  `Rotation` becomes 180° minus itself (so `U2` above ends on the top at 180°).
- On a board, `PcbComponent.Name` is the footprint name. `Designator` reads and sets the text with
  `IsDesignator` (and `SourceDesignator`); `Comment` reads and sets the text with `IsComment`.

Then connect its pads to nets by designator:

```csharp
foreach (var pad in part.Pads.Cast<PcbPad>().Where(p => p.Designator is "25"))
    pad.NetIndex = NetIndex("GND");                // the exposed pad
```

## Move and rotate what is on a board

`MoveComponentTo` and `RotateComponent` move a placed part with everything it owns: pads, silkscreen,
bodies, designator. Free primitives have `Translate` and `Rotate`.

```csharp
var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("Board.PcbDoc");
var r12 = board.Components.Cast<PcbComponent>().First(c => c.Designator == "R12");
board.MoveComponentTo(r12, new CoordPoint(Coord.FromMm(50), Coord.FromMm(30)));   // its reference point goes there
board.RotateComponent(r12, 90);                    // counter-clockwise about its reference point
foreach (var track in board.Tracks.Cast<PcbTrack>().Where(t => t.IsFreePrimitive && t.Layer == 32))
    track.Translate(Coord.FromMm(1), Coord.Zero);  // free primitives move on their own
```

- `RotateComponent` adds to the current `Rotation` and takes an optional pivot;
  `component.SetRotation(degrees)` sets the rotation about the reference point.
- Tracks routed to a moved part stay where they were: the connection breaks. Nothing re-routes.
- `IsFreePrimitive` is true for a primitive that belongs to no component (`ComponentIndex` < 0).

## Remove primitives

`RemoveAll<T>` removes every primitive of a type that matches, and returns how many it removed.

```csharp
var gnd = (ushort)board.Nets.Select(n => n.Name).ToList().IndexOf("UGND");
var removed = board.RemoveAll<PcbTrack>(t => t.IsFreePrimitive && t.NetIndex == gnd);   // unroute UGND
Console.WriteLine($"Removed {removed} tracks");
```

- Single objects: `RemovePad`, `RemoveTrack`, `RemoveVia`, `RemoveArc`, `RemoveText`, `RemoveFill`,
  `RemoveRegion`, `RemovePolygon`.
- `RemoveComponent` removes a placed part with everything it owns: pads, silkscreen, courtyard, 3D
  bodies, designator text, its parameters and its place in component classes. Later parts' primitives
  are renumbered to match. `RemoveAll<PcbComponent>` does the same for every match. Tracks routed to
  the part stay.

## Save and check

Save, open the file again, check counts and diagnostics, and render a PNG to look at.

```csharp
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Rendering;

await board.SaveAsync("Board.PcbDoc");
var reread = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("Board.PcbDoc");
Console.WriteLine($"{reread.Components.Count} components, {reread.Pads.Count} pads, {reread.Tracks.Count} tracks, {reread.Nets.Count} nets");
foreach (var diagnostic in reread.Diagnostics)
    Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");
await new RasterRenderer().RenderAsync(reread, "Board.png", new RenderOptions { Width = 1600, Height = 1000 });
```

- The image is the top view, framed to the outline; bottom-side layers are left out of it. Pass
  `PcbRenderSettings.Bottom` (namespace `OriginalCircuit.Altium.Rendering`) as the last argument
  to see the bottom, seen from below. See
  [Boards](../../API-REFERENCE.md#boards-pcbdocument) for layer filters and the photorealistic view.
- Saving writes back everything that was read, including records the library does not model.

## Limits

- No autorouter, no interactive routing, no push-and-shove: you place every track and via.
- Pouring is solid only: a hatched polygon is not poured (see [Routing](routing.md#limits)).
- The design rule check covers copper only: [`CheckCopper`](routing.md#check-the-copper) finds
  unrouted connections, shorts and clearance, width, via and board-edge errors.
- Changes from a schematic aren't automatic: build a board's parts, nets, classes and supply rules from its
  project with [PcbUpdate](schematic-to-board.md).
- A part placed on a board cannot be copied (`Copy` throws); place its library footprint again.
- Blind and buried via spans, back-drilling and impedance profiles are not set up: give
  `SetLayerStack` the layers, then add those in Altium's Layer Stack Manager.
- Split planes (several nets on one plane) are not drawn: a plane carries one net.

Back to [the index](README.md).
