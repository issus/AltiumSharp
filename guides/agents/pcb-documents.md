# Creating and editing boards (PcbDoc)

How to build or change a `.PcbDoc` in code: start from Altium's blank board, set the outline, add
nets, copper, text and pours, place footprints from a library, move and rotate parts, remove
routing, and save. The library writes what you give it; it does not route, pour or check the
board. Units, layers and namespaces are in [start-here.md](start-here.md).

## Start a board

Start from Altium's own blank board: it has Altium's layer stack, default design rules, settings and
a 6000 x 4000 mil outline at (1000, 1000) mil, and no nets or primitives.

```csharp
var board = AltiumLibrary.CreateBlankPcbDoc(copperLayers: 4);
```

- `copperLayers` is 2 (the default), 4 or 6. Layer ids: 1 top, 2-31 mid-layers, 32 bottom (see
  [start-here.md](start-here.md#pcb-layers)).
- `new PcbDocument()` is an empty document with no layer stack, rules or outline. It saves and
  renders, but use the blank for a file meant to open in Altium Designer.
- To edit an existing board, open it instead: `(PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path)`.
- `board.Rules` holds the design rules (`PcbRule`); `AddRule` / `RemoveRule` change the list.

## Board outline

The outline is stored as numbered vertices (`VX0`, `VY0`, ...) in the board's parameters. There is no
outline setter; this rewrites the blank's rectangle (five vertices, the last repeating the first).

```csharp
using System.Globalization;

double width = 2000, height = 1200;                // mils; the board's bottom-left corner at (0, 0)
var corners = new[] { (0.0, 0.0), (width, 0.0), (width, height), (0.0, height), (0.0, 0.0) };   // closed: last = first
var parameters = board.BoardParametersOrdered!;
for (var i = 0; i < corners.Length; i++)
{
    foreach (var (key, mils) in new[] { ($"VX{i}", corners[i].Item1), ($"VY{i}", corners[i].Item2) })
    {
        var value = mils.ToString(CultureInfo.InvariantCulture) + "mil";
        parameters[parameters.FindIndex(p => p.Key == key)] = new(key, value);
        board.BoardParameters![key] = value;
    }
}
board.BoardRegions[0].SetOutline(corners.Take(4).Select(c => new CoordPoint(Coord.FromMils(c.Item1), Coord.FromMils(c.Item2))));
```

- Both parameter views must change: `BoardParametersOrdered` is what is saved, `BoardParameters` is
  what `GetBoardOutline()` reads. `BoardRegions[0]` is the board's layer-stack region, which follows
  the outline.
- `GetBoardOutline()` remembers the outline the first time it is called (rendering calls it). Set
  the outline before rendering, or reopen the file to see the new one.
- Changing the number of vertices, or adding arcs (`KIND{i}` = 1 with `CX`, `CY`, `R`, `SA`, `EA`),
  means inserting keys in the same pattern; the library has no helper for it.

## Nets

A net is a name in `board.Nets`. Pads, tracks, arcs, vias, fills and regions join a net through
`NetIndex`, their net's position in that list.

```csharp
board.AddNet(new PcbNet { Name = "GND" });
board.AddNet(new PcbNet { Name = "VCC" });
ushort NetIndex(string name) => (ushort)board.Nets.Select(n => n.Name).ToList().IndexOf(name);
```

- `NetIndex` 65535 (`0xFFFF`) means no net, the default.
- The builders' `.Net("VCC")` and the primitives' `Net` string are not saved in a PcbDoc. Set
  `NetIndex`.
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
```

- Arcs run counter-clockwise from `StartAngle` to `EndAngle` (degrees from +X).
- Connection is by geometry: a track joins a pad or via only if its end lies on it. Nothing snaps
  or checks it.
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

A `PcbPolygon` is a pour outline. Its `Net` is the net's index written as text, not the net's name.

```csharp
var pour = new PcbPolygon { Layer = 32, Name = "GND_Bottom", Net = NetIndex("GND").ToString(CultureInfo.InvariantCulture) };
foreach (var (x, y) in new[] { (1.0, 1.0), (49.0, 1.0), (49.0, 29.0), (1.0, 29.0), (1.0, 1.0) })   // closed: last = first
    pour.AddVertex(new CoordPoint(Coord.FromMm(x), Coord.FromMm(y)));
board.AddPolygon(pour);
```

- The library does not pour it: the file holds the outline and settings, with no copper. Repour in
  Altium Designer (Tools > Polygon Pours > Repour All) to make the copper; the renderers draw no
  copper for it until then.
- A pour read from a file keeps the copper Altium made (as regions), but moving anything does not
  update it.

## Place a footprint from a library

A placed part is a `PcbComponent` in `board.Components` whose primitives are in the board's own
lists, each with `ComponentIndex` set to the component's position. There is no one-call "place"
method: add the component, then move its primitives onto the board.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var part = (PcbComponent)footprints["QFN-24"]!;    // this object, and its primitives, become the board's
board.AddComponent(part);
var index = board.Components.Count - 1;            // the placed primitives name their component by this index
part.Layer = 1;                                    // top side
part.SourceDesignator = "U1";
part.NameOn = true;
foreach (var pad in part.Pads.Cast<PcbPad>()) { pad.ComponentIndex = index; board.AddPad(pad); }
foreach (var track in part.Tracks.Cast<PcbTrack>()) { track.ComponentIndex = index; board.AddTrack(track); }
foreach (var arc in part.Arcs.Cast<PcbArc>()) { arc.ComponentIndex = index; board.AddArc(arc); }
foreach (var via in part.Vias.Cast<PcbVia>()) { via.ComponentIndex = index; board.AddVia(via); }
foreach (var text in part.Texts.Cast<PcbText>()) { text.ComponentIndex = index; board.AddText(text); }
foreach (var fill in part.Fills.Cast<PcbFill>()) { fill.ComponentIndex = index; board.AddFill(fill); }
foreach (var region in part.Regions.Cast<PcbRegion>()) { region.ComponentIndex = index; board.AddRegion(region); }
foreach (var body in part.ComponentBodies.Cast<PcbComponentBody>()) { body.ComponentIndex = index; board.AddComponentBody(body); }
board.Models.AddRange(footprints.Models.Where(m => part.ComponentBodies.Any(b => ((PcbComponentBody)b).ModelId == m.Id)));
board.AddText(new PcbText
{
    Text = "U1",
    IsDesignator = true,                           // the text Altium shows as the designator
    ComponentIndex = index,
    Location = new CoordPoint(Coord.FromMm(-2), Coord.FromMm(2.6)),
    Height = Coord.FromMm(1),
    StrokeWidth = Coord.FromMm(0.15),
    Layer = 33,
});
part.MoveTo(new CoordPoint(Coord.FromMm(25), Coord.FromMm(15)));   // moves the part and everything it owns
```

- Build the whole part while it sits at the origin, as read from the library, then `MoveTo` (and
  `RotateBy`) once at the end.
- The placed objects are the library's objects. To place the same footprint twice, open the library
  again for each copy; there is no copy method.
- On a board, `PcbComponent.Name` is the footprint name. The designator is `SourceDesignator` and the
  text with `IsDesignator`; the value is `Comment` (shown when `CommentOn`).
- `board.Models` carries the STEP models the part's 3D bodies use, for 3D views and export.
- Bottom-side placement (mirroring onto layer 32 and the bottom overlay) has no helper; it needs
  every primitive's layer swapped and mirrored by hand.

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
var r12 = board.Components.Cast<PcbComponent>().First(c => c.SourceDesignator == "R12");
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
- Do not use `RemoveComponent` on a board you will save: it removes only the component record. Its
  pads and other primitives stay on the board, and every later component's primitives keep their old
  `ComponentIndex`, which now points one component too far. The library has no safe way to remove a
  placed part yet.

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
- No polygon pouring: new or moved pours have no copper until repoured in Altium Designer.
- No DRC and no connectivity check: clearances, unrouted nets, shorts and rule violations are not
  found. Design rules are stored, not evaluated.
- No ECO from a schematic: nets, components and pad nets are yours to create.
- No one-call footprint placement, no copy of a footprint, no flip to the bottom side.
- `RemoveComponent` leaves the part's primitives behind and shifts later components' indexes (see
  [Remove primitives](#remove-primitives)).
- No board outline setter; outlines are edited as raw vertex parameters.
- A new `PcbNet` has an empty `UniqueId` (Altium's own nets have an eight-letter id).

Back to [the index](README.md).
