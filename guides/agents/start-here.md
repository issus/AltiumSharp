# Start here: using AltiumSharp from an agent

AltiumSharp (`OriginalCircuit.Altium`) reads and writes Altium Designer files in .NET 10, with no
Altium install needed. This page covers what every task needs: packages, namespaces, opening and
saving, units and layers. Read it once, then go to the task you have in the
[index](README.md).

## Packages

| Package | Add it for |
|---------|------------|
| `OriginalCircuit.Altium` | Everything: reading, writing, editing, placing, projects, netlists, DbLib files |
| `OriginalCircuit.Altium.Rendering.Raster` | PNG/JPEG images (SkiaSharp) |
| `OriginalCircuit.Altium.Rendering.Svg` | SVG images (no native dependencies) |
| `OriginalCircuit.Altium.Rendering.Gltf` | 3D board models (`.glb`/`.gltf`) |
| `OriginalCircuit.Altium.Database` | Reading the SQL Server (or other) database behind a `.DbLib` |

In this repository, reference the projects under `src/` instead (see the
[API reference](../../API-REFERENCE.md#installation)).

## Namespaces

```csharp
using OriginalCircuit.Altium;                    // AltiumLibrary (open/create), exceptions
using OriginalCircuit.Altium.Models.Pcb;         // PcbDocument, PcbLibrary, PcbComponent, PcbPad, ...
using OriginalCircuit.Altium.Models.Sch;         // SchDocument, SchLibrary, SchComponent, SchPin, ...
using OriginalCircuit.Altium.Diagnostics;        // AltiumDiagnostic, AltiumDiagnosticCode
using OriginalCircuit.Eda.Primitives;            // Coord, CoordPoint, CoordRect
using OriginalCircuit.Eda.Enums;                 // PinOrientation, PowerPortStyle, DiagnosticSeverity, ...
using PinElectricalType = OriginalCircuit.Altium.Models.Sch.PinElectricalType;
using PadShape = OriginalCircuit.Altium.Models.Pcb.PadShape;
using PadHoleType = OriginalCircuit.Altium.Models.Pcb.PadHoleType;
```

`PinElectricalType`, `PadShape` and `PadHoleType` exist in both `OriginalCircuit.Eda.Enums` and
the Altium models. With both namespaces imported, the aliases above avoid the "ambiguous
reference" error (CS0104). Use the Altium ones.

## Files and their classes

| Extension | Class | Holds | Open with |
|-----------|-------|-------|-----------|
| `.PcbDoc` | `PcbDocument` | A board: components, pads, tracks, vias, polygons, nets, rules, layer stack | `OpenPcbDocAsync` |
| `.PcbLib` | `PcbLibrary` | Footprints (`PcbComponent`) | `OpenPcbLibAsync` |
| `.SchDoc` | `SchDocument` | A schematic sheet: placed components, wires, net labels, ports | `OpenSchDocAsync` |
| `.SchLib` | `SchLibrary` | Symbols (`SchComponent`) | `OpenSchLibAsync` |
| `.PrjPcb` | `AltiumProject` | A project: its documents, variants, parameters | `OpenProjectAsync` |
| `.DbLib` | `DbLibFile` | A database library's links | `DbLibFile.Read` |

The `AltiumLibrary.Open*Async` methods return interfaces. Cast them to the class to reach
everything:

```csharp
var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("Board.PcbDoc");
var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1.SchDoc");
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Symbols.SchLib");
```

Every model saves itself, to a path or a stream:

```csharp
await board.SaveAsync("Board-edited.PcbDoc");
await symbols.SaveAsync("Symbols-edited.SchLib");
```

Saving writes back everything that was read, including records the library does not model, so a
loaded file can be edited and saved without losing anything. New files start from `new
PcbLibrary()`, `new SchLibrary()`, `new SchDocument()` or `AltiumLibrary.CreateBlankPcbDoc()`.

## Units

Every length is a `Coord`: a fixed-point integer with 10,000 raw units per mil. Build lengths
from millimetres or mils and read them back the same way. Never write raw numbers.

```csharp
Coord width = Coord.FromMm(1.6);
Coord pitch = Coord.FromMils(50);
double inMm = width.ToMm();               // 1.6
double inMils = pitch.ToMils();           // 50
int raw = pitch.ToRaw();                  // 500000
var at = new CoordPoint(Coord.FromMm(10), Coord.FromMm(5));
```

- **Directions.** X runs right and Y runs up, as in Altium.
- **Angles.** Degrees, counter-clockwise from +X.
- **Schematic orientation.** Rotation is in quarter turns (`Orientation` 0–3).
- **Raw fields.** A few fields hold raw units as plain `int`, such as `PcbPad.HoleSlotLength`
  and `OffsetXFromHoleCenter`. Set them with `Coord.FromMm(x).ToRaw()`.

## PCB layers

`Layer` is an integer layer id:

| Id | Layer | Id | Layer |
|----|-------|----|-------|
| 1 | Top copper | 33 / 34 | Top / bottom overlay (silkscreen) |
| 2–31 | Mid-layers 1–30 | 35 / 36 | Top / bottom paste |
| 32 | Bottom copper | 37 / 38 | Top / bottom solder mask |
| 39–54 | Internal planes 1–16 | 56 | Keep-out |
| 57–72 | Mechanical 1–16 | 74 | Multi-layer (through-hole pads, vias) |

Mechanical 17–32 use `PcbMechanicalLayer.LayerIdOf(n)`. The full table is in the
[API reference](../../API-REFERENCE.md#layer-id-reference).

## Problems in files

Reading never stops for a record it cannot use: it skips the record and says why in
`Diagnostics`. Check it after opening a file you did not make:

```csharp
foreach (var diagnostic in board.Diagnostics)
    Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");
```

A file that cannot be read at all throws `AltiumCorruptFileException` (an `AltiumFileException`):

```csharp
try
{
    await AltiumLibrary.OpenPcbDocAsync("NotAnAltiumFile.PcbDoc");
}
catch (AltiumFileException ex)
{
    Console.WriteLine($"Cannot read it: {ex.Message}");
}
```

## Things that trip agents up

- **Async everywhere.** Opening, saving and rendering are async (`await`). Readers and writers
  also have synchronous `Read`/`Write` methods taking a `Stream`.
- **Casting.** Collections hold interfaces (`IPcbPad`, `ISchPin`). Cast to the class
  (`PcbPad`, `SchPin`) for Altium-specific properties: `board.Pads.Cast<PcbPad>()`.
- **Mils and millimetres.** Altium shows mils by default. Say which unit you report.
- **Designators.** On a schematic the designator is a parameter, and `component.Designator`
  reads it. On a board, `PcbComponent.SourceDesignator` is the designator, and the
  component's designator text is the `PcbText` with `IsDesignator`. `PcbComponent.Name` is the
  footprint's name, not the designator.
- **Multi-part components.** Each placed part is its own `SchComponent`, sharing a designator
  (see [schematics](schematics.md)).
- **Nets.** On a board, pads and tracks carry a `NetIndex` into `board.Nets` and the net's name
  as `Net`. On a schematic, connectivity is computed (see [projects and netlists](projects-and-netlists.md)).
