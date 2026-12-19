# Creating footprints (PcbLib)

How to build PCB footprints in code and save them to a `.PcbLib`: pads of every kind, pad rows
computed from package parameters, mask and paste, silkscreen, courtyard and assembly layers, 3D
bodies, and checking the result. Units, layers and namespaces are in [start-here.md](start-here.md).

## Make a library and a footprint

A `PcbLibrary` holds footprints (`PcbComponent`). A library built in code is written as Altium
Designer writes one it creates, so it opens in Altium with no template.

```csharp
var library = new PcbLibrary();
var footprint = PcbComponent.Create("SOIC127P600X175-8N")
    .WithDescription("SOIC-8, 1.27 mm pitch, 3.9 x 4.9 mm body")
    .WithHeight(Coord.FromMm(1.75))
    .Build();
library.Add(footprint);
```

- The footprint's origin (0, 0) is its reference point. Centre the package on it, as IPC-7351 does.
- The name is the footprint's name in the library. Naming (IPC or your own scheme) is up to you.
  `Add` throws if the name is empty or already used; the library indexes it when added, so set the
  name first.
- Primitives can be added before or after `library.Add`: the library keeps the object.

## SMD pads

`PcbPad.Create(designator)` returns a builder. `.Smd()` puts the pad on top copper (layer 1) with
no hole; `.Smd(32)` puts it on the bottom.

```csharp
var rectangular = PcbPad.Create("1").At(Coord.FromMm(-2), Coord.FromMm(0))
    .Size(Coord.FromMm(1.0), Coord.FromMm(1.2)).Shape(PadShape.Rectangular).Smd().Build();
var rounded = PcbPad.Create("2").At(Coord.FromMm(0), Coord.FromMm(0))
    .Size(Coord.FromMm(1.0), Coord.FromMm(1.2)).Shape(PadShape.RoundedRectangle).CornerRadius(25).Smd().Build();
var round = PcbPad.Create("3").At(Coord.FromMm(2), Coord.FromMm(0))
    .Size(Coord.FromMm(1.0)).Shape(PadShape.Round).Smd().Build();
var oval = PcbPad.Create("4").At(Coord.FromMm(4), Coord.FromMm(0))
    .Size(Coord.FromMm(0.6), Coord.FromMm(1.4)).Shape(PadShape.Round).Rotation(45).Smd().Build();
footprint.AddPad(rectangular);
footprint.AddPad(rounded);
footprint.AddPad(round);
footprint.AddPad(oval);
```

- `At` is the pad's centre; `Size(width, height)` is X by Y before rotation. `Rotation` is in
  degrees, counter-clockwise.
- Shapes are `Round`, `Rectangular`, `Octagonal` and `RoundedRectangle`. There is no "oval": a
  `Round` pad with unequal sides is an obround (stadium), as in Altium.
- `CornerRadius` (`CornerRadiusPercentage`) is a percentage of half the shorter side: 100 makes
  the short ends fully round. The default is 50. It only applies to `RoundedRectangle`.
- A new `PcbPad` is a multi-layer, 60 mil round pad with a 30 mil hole until the builder changes it.
  Always call `.Smd()` or `.ThroughHole(...)`.

## Through-hole pads

`.ThroughHole(hole)` sets the drill diameter and makes the hole plated. The pad stays on the
multi-layer (74), so it has copper on every copper layer.

```csharp
var pin1 = PcbPad.Create("1").At(Coord.FromMm(0), Coord.FromMm(0))
    .Size(Coord.FromMm(1.7)).Shape(PadShape.Rectangular).ThroughHole(Coord.FromMm(1.0)).Build();
var pin2 = PcbPad.Create("2").At(Coord.FromMm(2.54), Coord.FromMm(0))
    .Size(Coord.FromMm(1.7)).ThroughHole(Coord.FromMm(1.0)).Build();
var mountingHole = PcbPad.Create("").At(Coord.FromMm(8), Coord.FromMm(0))
    .Size(Coord.FromMm(3.2)).ThroughHole(Coord.FromMm(3.2)).Plated(false).Build();
footprint.AddPad(pin1);
footprint.AddPad(pin2);
footprint.AddPad(mountingHole);
```

- A square pin 1 (`Rectangular`) is the usual through-hole pin-1 mark.
- A non-plated hole is a pad with `.Plated(false)` and a size equal to the hole.
- `Size` and `Shape` set all three layers of a simple pad stack. For a different bottom side, set
  `SizeBottom` / `ShapeBottom` after `Build()` and `Mode = 1` (top-middle-bottom stack); the writer
  does not change `Mode` for you.

## Slotted holes

A slot is `HoleType = PadHoleType.Slot`. `HoleSize` is the slot's width and `HoleSlotLength` its
length end to end, along the pad's X axis. `HoleSlotLength` is a raw `int`: convert with `ToRaw()`.

```csharp
var slot = PcbPad.Create("1").At(Coord.FromMm(0), Coord.FromMm(0))
    .Size(Coord.FromMm(2.9), Coord.FromMm(1.4)).ThroughHole(Coord.FromMm(0.7)).Build();
slot.HoleType = PadHoleType.Slot;
slot.HoleSlotLength = Coord.FromMm(2.2).ToRaw();      // end to end; HoleSize is the slot's width
slot.Rotation = 90;                                   // a vertical slot: the slot turns with the pad
footprint.AddPad(slot);
```

- Make the copper longer than the slot in the same direction (here 2.9 x 1.4 mm round, an obround).
- `HoleRotation` turns the slot relative to the pad, on top of `Rotation`. Leave it 0 unless the slot
  must lie across the pad. See [Slotted and Offset Holes](../../API-REFERENCE.md#slotted-and-offset-holes).

## Pin-in-paste: copper offset from the hole

`Location` is always the hole's centre. `OffsetXFromHoleCenter` / `OffsetYFromHoleCenter` move the
copper, one entry per copper layer (32 entries, raw units, index 0 = top, 31 = bottom), in the pad's
own frame (they turn with `Rotation`).

```csharp
var pinInPaste = PcbPad.Create("3").At(Coord.FromMm(3), Coord.FromMm(0))
    .Size(Coord.FromMm(1.6), Coord.FromMm(0.8)).ThroughHole(Coord.FromMm(0.4)).Build();
Array.Fill(pinInPaste.OffsetXFromHoleCenter, Coord.FromMm(0.4).ToRaw());   // copper 0.4 mm right of the hole, every layer
footprint.AddPad(pinInPaste);
var topCopperAt = pinInPaste.CopperCenter(1);         // (3.4, 0) mm; Location stays the hole's centre
```

- `CopperCenter(layerId)` (1 = top, 32 = bottom, 2-31 mid) gives where that layer's copper lands.
- Set single entries (`[0]` top, `[31]` bottom) to offset only some layers.

## Pad rows from parameters (SOIC)

Compute pads from the package's numbers instead of listing them. Pins count counter-clockwise from
pin 1, seen from the top: down the left side, then up the right.

```csharp
const int pins = 8;
double pitch = 1.27, span = 5.4;                      // mm: pin pitch; pad centre to pad centre across the body
for (var i = 0; i < pins; i++)
{
    var left = i < pins / 2;                          // pins 1-4 down the left, 5-8 up the right
    var row = left ? i : pins - 1 - i;
    var x = left ? -span / 2 : span / 2;
    var y = ((pins / 2 - 1) / 2.0 - row) * pitch;
    footprint.AddPad(PcbPad.Create((i + 1).ToString())
        .At(Coord.FromMm(x), Coord.FromMm(y))
        .Size(Coord.FromMm(1.55), Coord.FromMm(0.6))
        .Shape(i == 0 ? PadShape.Rectangular : PadShape.RoundedRectangle)
        .Smd().Build());
}
```

- Pad sizes and the span come from the land-pattern calculation (IPC-7351 or the datasheet's
  recommended land pattern). The library has no calculator: you supply the numbers.
- Work in millimetres (or mils) as `double`, and convert once with `Coord.FromMm` at the end.

## Pad rings turned onto four sides (QFN)

For quad packages, build one side and turn each pad about the origin with `PcbPad.Rotate`, which
moves the pad and turns it.

```csharp
int perSide = 4;
double qfnPitch = 0.5, padCentre = 1.45;              // mm: 16 pins, pad centres 1.45 mm from the middle
var qfn = PcbComponent.Create("QFN50P300X300X80-17N").Build();
var number = 1;
for (var side = 0; side < 4; side++)                  // left, bottom, right, top: counter-clockwise
{
    for (var i = 0; i < perSide; i++)
    {
        var along = ((perSide - 1) / 2.0 - i) * qfnPitch;
        var pad = PcbPad.Create((number++).ToString())
            .At(Coord.FromMm(-padCentre), Coord.FromMm(along))
            .Size(Coord.FromMm(0.8), Coord.FromMm(0.25))
            .Shape(PadShape.RoundedRectangle).Smd().Build();
        pad.Rotate(side * 90, CoordPoint.Zero);       // turn the left row onto each side
        qfn.AddPad(pad);
    }
}
qfn.AddPad(PcbPad.Create("17").At(Coord.FromMm(0), Coord.FromMm(0))
    .Size(Coord.FromMm(1.7)).Shape(PadShape.Rectangular).Smd().Build());   // exposed pad
library.Add(qfn);
```

- The turned pads keep their size and get `Rotation` 90, 180 or 270. To keep every pad at 0
  degrees, place each side in its own loop and swap width and height on the top and bottom rows.
- A BGA grid is two nested loops over rows and columns, with designators like `"A1"`.

## Solder mask and paste expansion

Each pad has a mode and a value for each. The mode is 0 (none), 1 (from the board's design rules,
the default) or 2 (manual, using the value). A negative paste value shrinks the stencil opening.

```csharp
var thermal = PcbPad.Create("9").At(Coord.FromMm(0), Coord.FromMm(0))
    .Size(Coord.FromMm(2.4)).Shape(PadShape.Rectangular).Smd().Build();
thermal.SolderMaskExpansionMode = 2;                  // 0 none, 1 from the board's rules (the default), 2 manual
thermal.SolderMaskExpansion = Coord.FromMm(0.05);
thermal.PasteMaskExpansionMode = 2;
thermal.PasteMaskExpansion = Coord.FromMm(-0.3);      // a stencil opening 0.3 mm smaller all round
footprint.AddPad(thermal);
```

For windowed paste on an exposed pad, remove the pad's own paste with a large negative expansion and
draw the windows as fills on the paste layer (35 top, 36 bottom):

```csharp
thermal.PasteMaskExpansionMode = 2;
thermal.PasteMaskExpansion = Coord.FromMm(-5);        // no paste from the pad itself
foreach (var (x, y) in new[] { (-0.6, -0.6), (0.6, -0.6), (-0.6, 0.6), (0.6, 0.6) })
    footprint.AddFill(PcbFill.Create().From(Coord.FromMm(x - 0.45), Coord.FromMm(y - 0.45))
        .To(Coord.FromMm(x + 0.45), Coord.FromMm(y + 0.45)).OnLayer(35).Build());   // 35 = Top Paste
```

## Silkscreen outline and pin-1 marker

Silkscreen is tracks, arcs and text on the Top Overlay (layer 33). A small helper draws a rectangle
as four tracks; the sections below reuse it.

```csharp
static void AddOutline(PcbComponent footprint, double halfX, double halfY, double width, int layer)
{
    var corners = new[] { (-halfX, halfY), (halfX, halfY), (halfX, -halfY), (-halfX, -halfY) };
    for (var i = 0; i < 4; i++)
    {
        var (x1, y1) = corners[i];
        var (x2, y2) = corners[(i + 1) % 4];
        footprint.AddTrack(PcbTrack.Create()
            .From(Coord.FromMm(x1), Coord.FromMm(y1)).To(Coord.FromMm(x2), Coord.FromMm(y2))
            .Width(Coord.FromMm(width)).Layer(layer).Build());
    }
}

AddOutline(footprint, 1.6, 2.5, 0.12, 33);            // 33 = Top Overlay, clear of the pads
footprint.AddArc(PcbArc.Create().Center(Coord.FromMm(-3.8), Coord.FromMm(2.4))
    .Radius(Coord.FromMm(0.1)).FullCircle().Width(Coord.FromMm(0.2)).Layer(33).Build());   // pin-1 dot
footprint.AddText(PcbText.Create(".Designator").At(Coord.FromMm(-1.95), Coord.FromMm(3.0))
    .Height(Coord.FromMm(1.0)).StrokeWidth(Coord.FromMm(0.15)).Layer(33).Build());   // At is the text's bottom-left
```

- Keep silkscreen off the copper (about 0.2 mm from pad edges); nothing checks it for you.
- A filled dot is an arc whose width is twice its radius. Arc angles are degrees, counter-clockwise
  from +X; `FullCircle()` is 0 to 360.
- `.Designator` and `.Comment` are special strings Altium replaces with the part's designator and
  comment on a board.
- PCB text is placed by its bottom-left corner. The text builder's `Justify` is not saved to the
  file, so do not rely on it.

## Courtyard and assembly on mechanical layers

Courtyard, assembly and 3D body outlines go on mechanical layers that the library names and pairs
(top and bottom). Ask the library for a component layer pair, then draw on its `TopLayer`.

```csharp
var layers = library.MechanicalLayers;
var assembly = layers.AddComponentLayerPair(PcbComponentLayerType.Assembly);
var courtyard = layers.AddComponentLayerPair(PcbComponentLayerType.Courtyard);
AddOutline(footprint, 1.95, 2.45, 0.1, assembly.TopLayer);       // the body
AddOutline(footprint, 3.73, 2.7, 0.05, courtyard.TopLayer);      // body and pads, plus 0.25 mm
```

- `AddComponentLayerPair(type)` takes the first two free mechanical layers; pass layer numbers
  (`AddComponentLayerPair(type, 13, 14)`) to choose them. Other types include `Body3D`,
  `ComponentCenter`, `Designator` and `Value`.
- In a library read from disk, use `layers.GetComponentLayerPair(type)` first, so new footprints use
  the layers the library already has.
- The courtyard excess (0.25 mm here) is your choice. See
  [Component Layer Pairs](../../API-REFERENCE.md#component-layer-pairs-mechanical-layers).

## 3D body: extruded

A `PcbComponentBody` is a 3D body: an outline extruded from `StandoffHeight` to `OverallHeight`
above the board. Put it on the `Body3D` pair's top layer.

```csharp
var body3D = library.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Body3D)
    ?? library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Body3D);
var body = PcbComponentBody.Create()
    .AddPoint(Coord.FromMm(-1.95), Coord.FromMm(-2.45)).AddPoint(Coord.FromMm(1.95), Coord.FromMm(-2.45))
    .AddPoint(Coord.FromMm(1.95), Coord.FromMm(2.45)).AddPoint(Coord.FromMm(-1.95), Coord.FromMm(2.45))
    .StandoffHeight(Coord.FromMm(0.1)).OverallHeight(Coord.FromMm(1.75))
    .Build();
body.Layer = body3D.TopLayer;
footprint.AddComponentBody(body);
```

## 3D body: embedded STEP model

A STEP model is stored once in the library (`PcbLibrary.Models`) and placed by a body whose
`ModelId` names it.

```csharp
var model = new PcbModel
{
    Id = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}",
    Name = "SOIC-8.step",
    StepData = File.ReadAllText("SOIC-8.step"),
};
model.RecomputeChecksum();
library.Models.Add(model);

var body3D = library.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Body3D)
    ?? library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Body3D);
var stepBody = PcbComponentBody.Create()
    .AddPoint(Coord.FromMm(-1.95), Coord.FromMm(-2.45)).AddPoint(Coord.FromMm(1.95), Coord.FromMm(-2.45))
    .AddPoint(Coord.FromMm(1.95), Coord.FromMm(2.45)).AddPoint(Coord.FromMm(-1.95), Coord.FromMm(2.45))
    .OverallHeight(Coord.FromMm(1.75))
    .ModelId(model.Id)
    .Build();
stepBody.ModelName = model.Name;
stepBody.ModelChecksum = model.Checksum;
stepBody.Layer = body3D.TopLayer;
footprint.AddComponentBody(stepBody);
```

- The model must be STEP text (ISO-10303-21); it is stored compressed in the library.
- The body's `Model2DLocation` (default 0, 0) places the model's origin. Turn or lift the model
  with the body's `Model3DRotX/Y/Z` (degrees) and `Model3DDz`.
- Several footprints can share one model: give each body the same `ModelId`.
- A new GUID makes the output differ on every run; use a fixed GUID string for repeatable files.

## Custom-shape pads

A pad whose copper is a polygon (an L-shaped land, say) is stored as Altium stores it: a 1 x 1 mil
round pad at the anchor, plus a copper region linked to it.

```csharp
var footprint = new PcbComponent { Name = "FTDFN-8" };
var pad = PcbPad.Create("1").At(Coord.FromMm(-0.9), Coord.FromMm(0.6)).Smd(1).Build();
var land = PcbRegion.Create().OnLayer(1)
    .AddPoint(Coord.FromMm(-1.1), Coord.FromMm(0.75)).AddPoint(Coord.FromMm(-0.3), Coord.FromMm(0.75))
    .AddPoint(Coord.FromMm(-0.3), Coord.FromMm(0.45)).AddPoint(Coord.FromMm(-0.8), Coord.FromMm(0.45))
    .AddPoint(Coord.FromMm(-0.8), Coord.FromMm(0.0)).AddPoint(Coord.FromMm(-1.1), Coord.FromMm(0.0))
    .Build();
footprint.AddCustomPad(pad, land);   // pad becomes 1 x 1 mil round; land is linked to it
```

- The anchor (`At`) must lie inside the region, and the region must be on the pad's copper layer.
- Mask and paste openings follow the region, grown by the pad's own expansions.
- `footprint.GetCustomPadShapes(pad)` returns a pad's regions. See
  [Custom-Shape Pads](../../API-REFERENCE.md#custom-shape-pads).

## Repeatable output

A library normally gets new GUIDs, ids and timestamps each time it is written. Set
`DeterministicSeed` to write the same bytes every time, which keeps generated libraries diffable in
source control.

```csharp
var library = new PcbLibrary { DeterministicSeed = "SOIC-8 rev 1" };
library.Add(PcbComponent.Create("SOIC127P600X175-8N")
    .AddPad(p => p.At(Coord.FromMm(-2.7), Coord.FromMm(1.905)).Size(Coord.FromMm(1.55), Coord.FromMm(0.6)).Smd())
    .Build());
await library.SaveAsync("first.PcbLib");
await library.SaveAsync("second.PcbLib");
var same = File.ReadAllBytes("first.PcbLib").SequenceEqual(File.ReadAllBytes("second.PcbLib"));   // true
```

- Set the seed before saving and before reading `library.UniqueId`. A different seed gives
  different ids. Ids you set yourself (such as a `PcbModel.Id`) are kept as they are. See
  [Deterministic Output](../../API-REFERENCE.md#deterministic-output).

## Save, read back and render to check

Save, open the file again, and check what was read, not what you built. Then render the footprint
to a PNG and look at it: pin 1 in the right corner, pads clear of each other, silkscreen clear of
the copper.

```csharp
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Rendering;

await library.SaveAsync("Footprints.PcbLib");

var reread = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var check = (PcbComponent)reread["SOIC127P600X175-8N"]!;
Console.WriteLine($"{check.Name}: {check.Pads.Count} pads, {check.Bounds.Width.ToMm():F2} x {check.Bounds.Height.ToMm():F2} mm");
foreach (var pad in check.Pads.Cast<PcbPad>())
    Console.WriteLine($"  {pad.Designator}: ({pad.Location.X.ToMm():F3}, {pad.Location.Y.ToMm():F3}) mm, {pad.ShapeTop} {pad.SizeTop.X.ToMm():F2} x {pad.SizeTop.Y.ToMm():F2}");

await new RasterRenderer().RenderAsync(check, "SOIC-8.png", new RenderOptions { Width = 1000, Height = 1000 });
```

- The image is framed to the footprint. Pads are drawn with their designators, holes in teal,
  top overlay in yellow, mechanical layers in their own colours.
- `Bounds` covers the pads and every other primitive; compare it with the package drawing.
- `SvgRenderer` (in `OriginalCircuit.Altium.Rendering.Svg`) writes SVG the same way.

## Limits

- No land-pattern calculator: pad sizes, courtyard excess and names (IPC-7351 or not) are yours.
- No checks: nothing finds overlapping pads, silkscreen on copper, duplicate designators or a
  missing pin 1. Read back and render to check.
- No copy method for a footprint or a primitive. To reuse a footprint from another library, open
  that library and `Add` its footprint object to yours.
- PCB text justification is not stored (text is placed by its bottom-left corner).
- The library stores STEP models but does not make them; supply STEP text.
- Extruded bodies are saved, but the glTF export draws only bodies with an embedded STEP model.

Back to [the index](README.md).
