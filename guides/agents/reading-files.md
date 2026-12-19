# Reading files

How to open each Altium file AltiumSharp reads and walk what is inside it: the symbols and
footprints of a library, the parts, parameters and footprint links on a schematic sheet, and the
components and pads of a board. Read [start here](start-here.md) first for namespaces, casting and
units. The examples print millimetres.

## Open a file from a path or a stream

Every `AltiumLibrary.Open*Async` method takes a path or a `Stream`. The low-level readers in
`OriginalCircuit.Altium.Serialization.Readers` read a stream synchronously and return the class, so
no cast is needed.

```csharp
using OriginalCircuit.Altium.Serialization.Readers;

var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1.SchDoc");

await using var stream = File.OpenRead("Footprints.PcbLib");
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(stream);

var bytes = await File.ReadAllBytesAsync("Board.PcbDoc");
var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(new MemoryStream(bytes));

using var symbolStream = File.OpenRead("Symbols.SchLib");
SchLibrary symbols = new SchLibReader().Read(symbolStream);
```

- **Streams.** The stream must be seekable. It is only read and is left open. Copy a network or
  zip-entry stream into a `MemoryStream` first.
- **Unknown library type.** `AltiumLibrary.OpenAsync(path)` opens a `.PcbLib` or `.SchLib` by its
  extension and returns `ILibrary`.
- **Untrusted files.** `OpenSchDocAsync(stream, new AltiumReaderOptions { ReadEmbeddedPayloads = false })`
  (and the other stream overloads) skip embedded images and 3D models. See the
  [API reference](../../API-REFERENCE.md#loading-from-streams).
- **Projects.** `.PrjPcb` files open with `OpenProjectAsync` (see
  [projects and netlists](projects-and-netlists.md)).

## List the symbols in a schematic library

A `SchLibrary` holds `SchComponent` symbols. `Name` is the library reference that placed parts
point back to.

```csharp
foreach (var symbol in symbols.Components.Cast<SchComponent>())
    Console.WriteLine($"{symbol.Name}: {symbol.PartCount} part(s), {symbol.Pins.Count} pins, designator {symbol.Designator}, comment {symbol.Comment}");
```

- In a library, `Designator` is the unannotated prefix, such as `IC?`.
- `PartCount` above 1 means a multi-part symbol (U1A, U1B, ...).

## Read a symbol's pins

Pins are `SchPin`. In a multi-part symbol each pin belongs to one part through `OwnerPartId`.

```csharp
var symbol = (SchComponent)symbols.Components[0];
foreach (var pin in symbol.Pins.Cast<SchPin>().OrderBy(p => p.OwnerPartId))
    Console.WriteLine($"part {pin.OwnerPartId}: pin {pin.Designator} {pin.Name} {pin.ElectricalType}{(pin.IsHidden ? " (hidden)" : "")}");
```

| Property | Meaning |
|----------|---------|
| `Designator` | Pin number, such as `1` or `A3` |
| `Name` | Pin name, such as `VDD` |
| `ElectricalType` | `Input`, `InputOutput`, `Output`, `OpenCollector`, `Passive`, `HiZ`, `OpenEmitter`, `Power` |
| `Location`, `Length`, `Orientation` | The pin's body end, its length and the way it points. The wire end is `Location` moved by `Length` in the `Orientation` direction |
| `OwnerPartId` | The part it belongs to, from 1; 0 for a pin shared by every part |
| `IsHidden`, `HiddenNetName` | A hidden pin and the net it joins (hidden power pins) |
| `Functions` | Alternate pin functions, when the symbol defines them |

## Read a symbol's graphics

Each kind of primitive has its own collection on the component: `Rectangles`, `Lines`,
`Polylines`, `Polygons`, `Arcs`, `Ellipses`, `Labels`, `TextFrames`, `Images` and more.

```csharp
Console.WriteLine($"{symbol.Rectangles.Count} rectangles, {symbol.Lines.Count} lines, {symbol.Polylines.Count} polylines, {symbol.Arcs.Count} arcs, {symbol.Labels.Count} labels");
foreach (var body in symbol.Rectangles.Cast<SchRectangle>())
    Console.WriteLine($"part {body.OwnerPartId} body from ({body.Corner1.X.ToMm()}, {body.Corner1.Y.ToMm()}) to ({body.Corner2.X.ToMm()}, {body.Corner2.Y.ToMm()}) mm");
```

## List the footprints in a PCB library

A `PcbLibrary` holds `PcbComponent` footprints. `Name` is the footprint name.

```csharp
foreach (var footprint in footprints.Components.Cast<PcbComponent>())
    Console.WriteLine($"{footprint.Name}: {footprint.Pads.Count} pads, height {footprint.Height.ToMm():F2} mm, {footprint.Description}");
```

## Read a footprint's pads

Pads are `PcbPad`. Sizes and positions are relative to the footprint origin.

```csharp
var qfn = (PcbComponent)footprints.Components[0];
foreach (var pad in qfn.Pads.Cast<PcbPad>())
    Console.WriteLine($"pad {pad.Designator} at ({pad.Location.X.ToMm():F3}, {pad.Location.Y.ToMm():F3}) mm, " +
        $"{pad.SizeTop.X.ToMm():F3} x {pad.SizeTop.Y.ToMm():F3} mm {pad.ShapeTop}, layer {pad.Layer}, hole {pad.HoleSize.ToMm():F2} mm");
```

- `Layer` 1 is a top-side surface-mount pad; 74 (multi-layer) is a through-hole pad.
- `SizeTop`, `SizeMiddle`, `SizeBottom` and `ShapeTop`, `ShapeMiddle`, `ShapeBottom` differ only on
  pad stacks. `Rotation` is in degrees.
- Slots: `HoleType`, `HoleSlotLength` (raw units, see [start here](start-here.md#units)).

## Read a footprint's other primitives

Silkscreen, assembly and courtyard lines are tracks and arcs on their layers. `Bounds` is the
footprint's extent.

```csharp
var silkscreen = qfn.Tracks.Cast<PcbTrack>().Where(t => t.Layer == 33).ToList();
Console.WriteLine($"{silkscreen.Count} top overlay tracks, {qfn.Arcs.Count} arcs, {qfn.Regions.Count} regions, {qfn.ComponentBodies.Count} 3D bodies");
Console.WriteLine($"extent {qfn.Bounds.Width.ToMm():F2} x {qfn.Bounds.Height.ToMm():F2} mm");
```

Layer ids are in [start here](start-here.md#pcb-layers). 3D models are covered in the
[API reference](../../API-REFERENCE.md#3d-models).

## Find a symbol or footprint by name

Libraries are indexed by name, ignoring case.

```csharp
var byName = footprints["PSEMI QFN-24 4x4"];            // null when absent
bool hasMixer = symbols.Contains("AD ADL5801");
```

## List the parts placed on a sheet

Each placed part on a `SchDocument` is a `SchComponent` with its pins, graphics and parameters at
their sheet positions.

```csharp
foreach (var part in sheet.Components.Cast<SchComponent>())
    Console.WriteLine($"{part.Designator}: {part.LibReference} \"{part.GetResolvedComment(sheet)}\" part {part.CurrentPartId} of {part.PartCount}");
```

| Property | Meaning |
|----------|---------|
| `Designator` | The `Designator` parameter, such as `R1` (`R?` before annotation); `null` when there is none |
| `LibReference` | The symbol's name in its library |
| `SourceLibraryName` | The `.SchLib` it was placed from |
| `Comment` / `GetResolvedComment(sheet)` | The comment as typed (`=Value`) / as Altium shows it (`10k`) |
| `CurrentPartId`, `PartCount` | Which part this record is (1 = A) and how many the symbol has |
| `ComponentType` | `Standard`, `StandardNoBom` (test points, fiducials), `Graphical`, ... |
| `Location`, `Orientation`, `IsMirrored` | Placement; `Orientation` in quarter turns |

## Find a part by designator

```csharp
var r1 = sheet.Components.Cast<SchComponent>().First(c => c.Designator == "R1");
var capacitors = sheet.Components.Cast<SchComponent>().Where(c => c.Designator?.StartsWith('C') == true).ToList();
```

A multi-part component has one record per placed part, all with the same designator. Use
`Where`, not `First`, when that matters (see [schematic review](schematic-review.md)).

## Read a part's parameters

Parameters are name/value pairs (`SchParameter`). Lookups by name ignore case.

```csharp
foreach (var parameter in r1.Parameters)
    Console.WriteLine($"{parameter.Name} = {parameter.Value}");

string? partNumber = r1.GetParameterValue("Part Number");      // null when absent
string? resistance = r1.GetResolvedParameterValue("Resistance", sheet);
string? title = sheet.Parameters.FirstOrDefault(p => p.Name == "Title")?.Value;
```

- `Designator` and `Comment` are parameters too.
- `GetResolvedParameterValue` follows a value of the form `=Name` to the parameter it names: on the
  part, then the sheet, then the project (pass the `AltiumProject` as a third argument).
- Sheet parameters (title block fields) that were never filled in hold `*`.

## Read the comment

The comment is usually a reference such as `=Value` or `=Part Number`. Resolve it to get the text
Altium shows.

```csharp
Console.WriteLine(r1.Comment);                        // "=Resistance": as typed
Console.WriteLine(r1.GetResolvedComment(sheet));      // "1 kOhms": as shown
```

A reference that names no parameter is returned unchanged, still starting with `=`.

## Read a part's footprint links

Footprints, simulation models and 3D models are linked through `Implementations`. A footprint
link has `ModelType` `PCBLIB`; the one in use has `IsCurrent`.

```csharp
foreach (var link in r1.Implementations)
    Console.WriteLine($"{link.ModelType} {link.ModelName}{(link.IsCurrent ? " (current)" : "")}");

var footprintName = r1.Implementations.FirstOrDefault(i => i.ModelType == "PCBLIB" && i.IsCurrent)?.ModelName;
var library = r1.Implementations.OfType<SchImplementation>().First(i => i.ModelType == "PCBLIB").DataFileLocations.FirstOrDefault();
```

- A part can link several footprints; one is current.
- `DataFileLocations` names the `.PcbLib` to take it from. It is empty (so `library` is `null`)
  when Altium searches every available library.
- Symbols in a `SchLibrary` carry the same `Implementations`.

## Read wires, net labels, power ports, ports and sheet symbols

The sheet's other objects have their own collections.

```csharp
Console.WriteLine($"{sheet.Wires.Count} wires, {sheet.Junctions.Count} junctions, {sheet.Buses.Count} buses");
foreach (var label in sheet.NetLabels)
    Console.WriteLine($"net label {label.Text}");
foreach (var power in sheet.PowerObjects)
    Console.WriteLine($"power port {power.Text}");
foreach (var port in sheet.Ports)
    Console.WriteLine($"port {port.Name}");
foreach (var sheetSymbol in sheet.SheetSymbols)
    Console.WriteLine($"sheet symbol {sheetSymbol.SheetName} uses {sheetSymbol.FileName}, entries {string.Join(", ", sheetSymbol.Entries.Select(e => e.Name))}");
```

Wires are geometry only. For which pins are connected, build a netlist (see
[projects and netlists](projects-and-netlists.md)).

## Read a board's components and pads

On a board, `PcbComponent.Name` is the **footprint name**, not the designator. The designator is
the component's designator text, and `SourceDesignator` is the schematic designator it was placed
from.

```csharp
foreach (var component in board.Components.Cast<PcbComponent>())
{
    var designator = component.Children.OfType<PcbText>().FirstOrDefault(t => t.IsDesignator)?.Text ?? component.SourceDesignator;
    Console.WriteLine($"{designator}: {component.Name} at ({component.X.ToMm():F2}, {component.Y.ToMm():F2}) mm, {component.Rotation} deg, layer {component.Layer}, {component.Pads.Count} pads");
}
```

A pad's net is an index into `board.Nets`; 65535 (`0xFFFF`) means no net.

```csharp
var isolator = board.Components.Cast<PcbComponent>().First(c => c.SourceDesignator == "IC1");
foreach (var pad in isolator.Pads.Cast<PcbPad>())
    Console.WriteLine($"{pad.Designator}: {(pad.NetIndex < board.Nets.Count ? board.Nets[pad.NetIndex].Name : "no net")}");
```

- `component.Pads` holds the pads; `component.Children` holds everything the component owns
  (pads, overlay, text, 3D bodies).
- The comment shown on the board is the text with `IsComment`; `PcbComponent.Comment` is often empty.
- `X`, `Y` are board coordinates; `Layer` 1 is top, 32 is bottom.

## Limits

- **Formats.** Binary `.SchDoc`, `.SchLib`, `.PcbDoc`, `.PcbLib`, plus `.PrjPcb` and `.DbLib`
  text files. Schematics saved as ASCII throw `AltiumAsciiFileException`. Integrated libraries
  (`.IntLib`) and other Altium files are not read.
- **No pin connection point.** There is no property for the end of a pin a wire attaches to;
  compute it from `Location`, `Length` and `Orientation`.
- **No board designator property.** Read the designator text or `SourceDesignator`, as above.
- **Records it does not model** are kept and written back on save, but have no typed properties.

[Back to the index](README.md)
