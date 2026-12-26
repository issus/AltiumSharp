# OriginalCircuit.Altium V2 - API Reference

> Comprehensive API documentation for the OriginalCircuit.Altium library.
>
> **AI agents and LLMs:** start with the task-oriented [agent guides](guides/agents/README.md): short
> recipes, each compiled and run by the test suite, for design review, creating footprints, symbols and
> schematics, placing parts from libraries and databases, and rendering boards.

## Table of Contents

- [Overview](#overview)
- [Installation](#installation)
- [Quick Start](#quick-start)
- [Coordinate System](#coordinate-system)
- [Creating Files](#creating-files)
  - [PCB Footprint Library (PcbLib)](#pcb-footprint-library-pcblib)
  - [Component Layer Pairs (Mechanical Layers)](#component-layer-pairs-mechanical-layers)
  - [Schematic Symbol Library (SchLib)](#schematic-symbol-library-schlib)
  - [Deterministic Output](#deterministic-output)
  - [Schematic Document (SchDoc)](#schematic-document-schdoc)
  - [Placing Components on a Sheet](#placing-components-on-a-sheet)
  - [Database Libraries (DbLib)](#database-libraries-dblib)
  - [PCB Document (PcbDoc)](#pcb-document-pcbdoc)
- [Loading Files](#loading-files)
  - [High-Level API (AltiumLibrary)](#high-level-api-altiumlibrary)
  - [Low-Level Readers](#low-level-readers)
  - [Loading from Streams](#loading-from-streams)
- [Projects, Hierarchy and BOM Data](#projects-hierarchy-and-bom-data)
  - [Updating a Board from its Schematics](#updating-a-board-from-its-schematics)
- [Routing a Board](#routing-a-board)
  - [Design Rules](#design-rules)
  - [Routing Tracks and Vias](#routing-tracks-and-vias)
  - [Pouring Polygons](#pouring-polygons)
  - [Checking the Copper](#checking-the-copper)
- [Modifying Files](#modifying-files)
- [Rendering](#rendering)
  - [Raster (PNG and JPEG)](#raster-png-and-jpeg)
  - [SVG](#svg)
  - [Boards (PcbDocument)](#boards-pcbdocument)
  - [Photorealistic Board View](#photorealistic-board-view)
  - [3D Models (glTF)](#3d-models-gltf)
  - [CoordTransform](#coordtransform)
  - [Layer Colors](#layer-colors)
- [PCB Fluent Builders](#pcb-fluent-builders)
- [Schematic Fluent Builders](#schematic-fluent-builders)
- [Error Handling](#error-handling)
- [Complete Type Reference](#complete-type-reference)
- [Layer ID Reference](#layer-id-reference)

---

## Overview

OriginalCircuit.Altium reads and writes Altium Designer files:

| File Type | Extension | Model Class | Purpose |
|-----------|-----------|-------------|---------|
| PCB Footprint Library | `.PcbLib` | `PcbLibrary` | Collection of PCB footprints |
| Schematic Symbol Library | `.SchLib` | `SchLibrary` | Collection of schematic symbols |
| Schematic Document | `.SchDoc` | `SchDocument` | Schematic sheet with placed components |
| PCB Document | `.PcbDoc` | `PcbDocument` | PCB layout with routed board |

**Target Framework:** .NET 10.0

**NuGet Packages:**

| Package | Description |
|---------|-------------|
| `OriginalCircuit.Altium` | Core library (models, readers, writers) |
| `OriginalCircuit.Altium.Rendering.Core` | Rendering abstractions |
| `OriginalCircuit.Altium.Rendering.Raster` | PNG output via SkiaSharp |
| `OriginalCircuit.Altium.Rendering.Svg` | SVG output (no external deps) |
| `OriginalCircuit.Altium.Rendering.Gltf` | 3D board models (glTF 2.0 / GLB) with placed component bodies |
| `OriginalCircuit.Altium.Database` | Reads a DbLib's database (SQL Server, or any ADO.NET connection) and places its parts |

---

## Installation

### Project Reference (local)

```xml
<ItemGroup>
  <ProjectReference Include="path/to/src/OriginalCircuit.Altium/OriginalCircuit.Altium.csproj" />
  <!-- Optional: for rendering -->
  <ProjectReference Include="path/to/src/OriginalCircuit.Altium.Rendering.Core/OriginalCircuit.Altium.Rendering.Core.csproj" />
  <ProjectReference Include="path/to/src/OriginalCircuit.Altium.Rendering.Raster/OriginalCircuit.Altium.Rendering.Raster.csproj" />
  <ProjectReference Include="path/to/src/OriginalCircuit.Altium.Rendering.Svg/OriginalCircuit.Altium.Rendering.Svg.csproj" />
  <ProjectReference Include="path/to/src/OriginalCircuit.Altium.Rendering.Gltf/OriginalCircuit.Altium.Rendering.Gltf.csproj" />
  <!-- Optional: for DbLib databases -->
  <ProjectReference Include="path/to/src/OriginalCircuit.Altium.Database/OriginalCircuit.Altium.Database.csproj" />
</ItemGroup>
```

### Required Namespaces

```csharp
using OriginalCircuit.Altium;                       // AltiumLibrary facade
using OriginalCircuit.Altium.Models.Pcb;             // PcbLibrary, PcbDocument, PcbComponent, etc.
using OriginalCircuit.Altium.Models.Sch;             // SchLibrary, SchDocument, SchComponent, etc.
using OriginalCircuit.Altium.Models.Project;         // AltiumProject, ProjectHierarchy
using OriginalCircuit.Altium.Models.Database;        // DbLibFile, DbLibComponent
using OriginalCircuit.Altium.Connectivity;           // ProjectNetlistBuilder, netlists
using OriginalCircuit.Eda.Primitives;                // Coord, CoordPoint, CoordRect
using OriginalCircuit.Eda.Models.Pcb;                // IPcbDocument, PcbOutlineEdge, PcbDesignRule
using OriginalCircuit.Eda.Enums;                     // PinOrientation, TextJustification, DiagnosticSeverity, ...
using OriginalCircuit.Altium.Extensions;             // .Mils(), .Mm() extension methods
using OriginalCircuit.Altium.Serialization.Writers;  // PcbLibWriter, SchLibWriter, etc.
using OriginalCircuit.Altium.Serialization.Readers;  // PcbLibReader, SchLibReader, etc.
using OriginalCircuit.Altium.Rendering;              // LayerColors, PcbRenderSettings, PcbRealisticStyle
using OriginalCircuit.Eda.Rendering;                 // RenderOptions, CoordTransform
using OriginalCircuit.Altium.Rendering.Raster;       // RasterRenderer
using OriginalCircuit.Altium.Rendering.Svg;          // SvgRenderer
using OriginalCircuit.Altium.Diagnostics;            // AltiumDiagnostic, AltiumDiagnosticCode
using OriginalCircuit.Altium.Rendering.Gltf;         // GltfRenderer, GltfRenderSettings
using OriginalCircuit.Altium.Database;               // DbLibDatabase, DbLibConnectionString

// A few enums exist both in OriginalCircuit.Eda.Enums and in the Altium models, with the Altium
// values; with both namespaces imported, alias the Altium ones:
using PinElectricalType = OriginalCircuit.Altium.Models.Sch.PinElectricalType;
using PadShape = OriginalCircuit.Altium.Models.Pcb.PadShape;
using PadHoleType = OriginalCircuit.Altium.Models.Pcb.PadHoleType;
```

---

## Quick Start

```csharp
using OriginalCircuit.Altium;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

// Create a library with one footprint
var lib = AltiumLibrary.CreatePcbLib();
var comp = PcbComponent.Create("R0402")
    .WithDescription("0402 Resistor")
    .AddPad(p => p.At(Coord.FromMm(-0.5), Coord.FromMm(0))
        .Size(Coord.FromMm(0.6), Coord.FromMm(0.8)).WithDesignator("1").Layer(1))
    .AddPad(p => p.At(Coord.FromMm(0.5), Coord.FromMm(0))
        .Size(Coord.FromMm(0.6), Coord.FromMm(0.8)).WithDesignator("2").Layer(1))
    .Build();
lib.Add(comp);
await lib.SaveAsync("output.PcbLib");

// Read it back
var loaded = await AltiumLibrary.OpenPcbLibAsync("output.PcbLib");
Console.WriteLine($"{loaded.Count} components");
```

---

## Coordinate System

The library uses a fixed-point integer coordinate system. The `Coord` struct handles all conversions.

### Coord (readonly struct)

**Namespace:** `OriginalCircuit.Eda.Primitives`

**Internal unit:** 10,000 units = 1 mil (thousandth of an inch), ~393,701 units = 1 mm

```csharp
// Creation
var c1 = Coord.FromMm(2.54);          // 2.54 mm
var c2 = Coord.FromMils(100);         // 100 mils (= 2.54 mm)
var c3 = Coord.FromInches(0.1);       // 0.1 inches (= 2.54 mm)
var c4 = Coord.FromRaw(2540000);      // Raw internal value

// Conversion
double mm = c1.ToMm();                // 2.54
double mils = c1.ToMils();            // 100.0
double inches = c1.ToInches();        // 0.1
int raw = c1.ToRaw();                 // 2540000

// Parsing (supports "mil", "mm", "in" suffixes; defaults to mils)
var c5 = Coord.Parse("2.54mm");
var c6 = Coord.Parse("100mil");
Coord.TryParse("1.27mm", out var c7);

// Constants
Coord.Zero      // 0
Coord.OneMil    // 1 mil
Coord.OneMm     // 1 mm
Coord.OneInch   // 1 inch

// Arithmetic
var sum = c1 + c2;
var diff = c1 - c2;
var scaled = c1 * 2;
var half = c1 / 2;
var neg = -c1;

// Comparison (implements IComparable<Coord>)
bool eq = c1 == c2;
bool lt = c1 < c2;
bool gt = c1 > c2;

// Helpers
Coord.Min(c1, c2);
Coord.Max(c1, c2);
Coord.Abs(c1);

// Ratio (Coord / Coord returns double)
double ratio = c1 / c2;

// Formatting (supports "mil", "mm", "in", "raw" format specifiers)
string s = c1.ToString("mm", CultureInfo.InvariantCulture);    // e.g. "2.54mm"
string t = c1.ToString();                                       // mils, e.g. "100mil"
```

### Extension Methods

**Namespace:** `OriginalCircuit.Altium.Extensions`

```csharp
using OriginalCircuit.Altium.Extensions;

0.5.Mm()         // double -> Coord (0.5 mm)
2.54.Mm()        // double -> Coord (2.54 mm)
100.Mils()       // int -> Coord (100 mils)
1.0.Inches()     // double -> Coord (1 inch)
```

### CoordPoint (readonly struct)

```csharp
var pt = new CoordPoint(Coord.FromMm(2.54), Coord.FromMm(5.08));
Coord x = pt.X;                        // X coordinate
Coord y = pt.Y;                        // Y coordinate
var (x2, y2) = pt;                     // Deconstruct
var moved = pt.Offset(0.5.Mm(), 0.Mm());
double dist = pt.DistanceTo(CoordPoint.Zero);   // Distance in mils
var rotated = pt.Rotate(90);           // Rotate 90 degrees around origin
var rotated2 = pt.RotateAround(center, 45);     // Rotate around a point

// Arithmetic
var sum = pt + otherPt;
var diff = pt - otherPt;
var scaled = pt * 2.0;
var neg = -pt;

// Constants and equality
CoordPoint.Zero                        // (0, 0)
bool eq = pt == otherPt;
```

### CoordRect (readonly struct)

```csharp
// Construction
var rect = new CoordRect(
    Coord.FromMm(0), Coord.FromMm(0),         // min X, min Y
    Coord.FromMm(2.54), Coord.FromMm(5.08));  // max X, max Y
var rect2 = new CoordRect(pointA, pointB);     // From two CoordPoints
var rect3 = CoordRect.FromCenterAndSize(center, width, height);

// Properties
var center = rect.Center;              // CoordPoint
var width = rect.Width;                // Coord
var height = rect.Height;              // Coord
CoordPoint min = rect.Min;             // Bottom-left corner
CoordPoint max = rect.Max;             // Top-right corner
bool empty = rect.IsEmpty;

// Operations
bool hit = rect.Contains(new CoordPoint(1.27.Mm(), 1.27.Mm()));
bool overlaps = rect.Intersects(otherRect);
var intersection = rect.Intersect(otherRect);
var bigger = rect.Inflate(0.25.Mm());
var combined = rect.Union(otherRect);

// Constants
CoordRect.Empty                        // Empty rectangle
```

---

## Creating Files

### PCB Footprint Library (PcbLib)

```csharp
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Writers;

var pcbLib = new PcbLibrary();

// Fluent builder API for creating components
var resistor = PcbComponent.Create("R0402")
    .WithDescription("0402 Resistor Footprint")
    .WithHeight(Coord.FromMm(0.4))
    .AddPad(pad => pad
        .At(Coord.FromMm(-0.5), Coord.FromMm(0))
        .Size(Coord.FromMm(0.6), Coord.FromMm(0.8))
        .HoleSize(Coord.FromMm(0))
        .WithDesignator("1")
        .Layer(1))                      // Top Layer
    .AddPad(pad => pad
        .At(Coord.FromMm(0.5), Coord.FromMm(0))
        .Size(Coord.FromMm(0.6), Coord.FromMm(0.8))
        .HoleSize(Coord.FromMm(0))
        .WithDesignator("2")
        .Layer(1))
    .AddTrack(track => track            // Silkscreen courtyard
        .From(Coord.FromMm(-0.75), Coord.FromMm(-0.5))
        .To(Coord.FromMm(0.75), Coord.FromMm(-0.5))
        .Width(Coord.FromMm(0.12))
        .Layer(33))                     // Top Overlay
    .AddArc(arc => arc                  // Pin 1 marker
        .At(Coord.FromMm(-0.75), Coord.FromMm(0))
        .Radius(Coord.FromMm(0.12))
        .Angles(0, 360)
        .Width(Coord.FromMm(0.08))
        .Layer(33))
    .AddText(".Designator", text => text
        .At(Coord.FromMm(0), Coord.FromMm(1.0))
        .Height(Coord.FromMm(0.8))
        .Layer(33))
    .Build();

pcbLib.Add(resistor);

// Alternative: build component then add primitives imperatively
var dip8 = PcbComponent.Create("DIP8")
    .WithDescription("8-pin DIP Package")
    .WithHeight(Coord.FromMm(3.0))
    .Build();

for (var i = 0; i < 4; i++)
{
    dip8.AddPad(new PcbPad
    {
        Location = new CoordPoint(Coord.FromMm(-3.81 + i * 2.54), Coord.FromMm(-3.81)),
        SizeTop = new CoordPoint(Coord.FromMm(1.5), Coord.FromMm(1.5)),
        HoleSize = Coord.FromMm(0.8),
        Layer = 74,     // Multi-layer (through-hole)
        Designator = (i + 1).ToString()
    });
}
pcbLib.Add(dip8);

// Save
using var fs = File.Create("MyComponents.PcbLib");
new PcbLibWriter().Write(pcbLib, fs);
```

### Component Layer Pairs (Mechanical Layers)

A library's mechanical layers — names, enabled state and layer types — and its layer pairs are in
`PcbLibrary.MechanicalLayers`. Add the component layer pairs a footprint needs (Top/Bottom Assembly, Courtyard,
3D Body, …) as Altium Designer's Layer Stack Manager does, then put primitives on the pair's layers:

```csharp
var library = (PcbLibrary)AltiumLibrary.CreatePcbLib();
var layers = library.MechanicalLayers;

// On the layers you choose (enabled, typed and named "Top Assembly" / "Bottom Assembly")...
var assembly  = layers.AddComponentLayerPair(PcbComponentLayerType.Assembly, 13, 14);
var courtyard = layers.AddComponentLayerPair(PcbComponentLayerType.Courtyard, 15, 16);
// ...or on the first two free mechanical layers.
var body3D    = layers.AddComponentLayerPair(PcbComponentLayerType.Body3D);

var footprint = new PcbComponent { Name = "R0603" };
footprint.AddTrack(new PcbTrack
{
    Start = new CoordPoint(Coord.FromMm(-0.8), Coord.FromMm(-0.4)),
    End = new CoordPoint(Coord.FromMm(0.8), Coord.FromMm(-0.4)),
    Width = Coord.FromMm(0.1),
    Layer = assembly.TopLayer,          // Mechanical 13 (layer id 69)
});
var body = new PcbComponentBody { Layer = body3D.TopLayer };  // give it an outline or model, then
footprint.AddComponentBody(body);                              // add it like any other primitive
library.Add(footprint);
```

- The pair types are `Assembly`, `Coating`, `ComponentCenter`, `ComponentOutline`, `Courtyard`, `Designator`,
  `Dimensions`, `GluePoints`, `GoldPlating`, `Value`, `Body3D`, `DiePads` and `WireBonding`.
- `layers.GetComponentLayerPair(type)` finds a library's existing pair, so a footprint can be added to a library
  read from disk on the layers that library already uses. `layers[n]` gives Mechanical *n* (`Name`, `Enabled`,
  `Kind`), `layers.AddPair(top, bottom)` pairs two layers without a type, and `RemovePair` /
  `RemoveComponentLayerPair` unpair them.
- `pair.TopLayer` / `pair.BottomLayer` are the layer ids to give primitives: 57–72 for Mechanical 1–16 and
  `0x01020000 + n` for Mechanical 17–32 (`PcbMechanicalLayer.LayerIdOf(n)`).
- Changes are saved in the library header and its `LayerKindMapping` as Altium Designer saves them; a library
  whose mechanical layers are left alone is written as it was read.

### Custom-Shape Pads

A pad whose copper is a region (an L-shaped land, say) is stored by Altium Designer as a 1 x 1 mil round pad at
the pad's anchor plus copper regions on its layer that name the pad:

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

- The region's `PADINDEX` is the pad's 1-based position among all the footprint's primitives. A footprint read
  from a file links each such region to its pad (`PcbRegion.CustomShapeOf`), and the writer takes `PADINDEX`
  from the pad's current position, so adding or removing primitives keeps the link.
- Altium makes the pad's solder mask and paste openings from the region with the pad's own expansions, so no
  mask or paste regions are needed. Set the pad's paste expansion to manual and very negative to leave its paste
  out (for windowed paste drawn as separate paste-layer regions).
- `footprint.GetCustomPadShapes(pad)` gives a pad's regions; removing the pad leaves them as plain copper.
- In a board (PcbDoc), `PADINDEX` is instead the pad's 1-based position in the board's pad list (`Pads6`);
  boards read from a file are linked the same way.
- The 2D renderers and the glTF export draw a custom pad's copper from its regions and its solder-mask opening as the regions grown
  by the pad's mask expansion.

### Slotted and Offset Holes

A slotted hole is `HoleType = PadHoleType.Slot` with `HoleSlotLength` (raw `Coord` units) along
the pad's X axis. It turns with the pad's `Rotation`, plus its own `HoleRotation`.

A pin-in-paste pad has its copper offset from its hole. `Location` is the hole's centre, and
`OffsetXFromHoleCenter`/`OffsetYFromHoleCenter` (32 entries, raw units, index 0 top, 31 bottom)
place the copper in the pad's frame. `CopperCenter(layerId)` gives where each layer's copper
lands. All the renderers draw both.

```csharp
var slot = PcbPad.Create("1").At(Coord.FromMm(0), Coord.FromMm(0))
    .Size(Coord.FromMm(2.9), Coord.FromMm(1.4)).ThroughHole(Coord.FromMm(0.7)).Build();
slot.HoleType = PadHoleType.Slot;
slot.HoleSlotLength = Coord.FromMm(2.2).ToRaw();
slot.Rotation = 90;                                    // a tall slot: the slot turns with the pad

var pinInPaste = PcbPad.Create("3").At(Coord.FromMm(3), Coord.FromMm(0))
    .Size(Coord.FromMm(1.6), Coord.FromMm(0.8)).ThroughHole(Coord.FromMm(0.4)).Build();
Array.Fill(pinInPaste.OffsetXFromHoleCenter, Coord.FromMm(0.4).ToRaw());   // copper 0.4 mm right of the hole, every layer
var topCopperAt = pinInPaste.CopperCenter(1);          // (3.4, 0) mm
```

### Schematic Symbol Library (SchLib)

```csharp
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Writers;

var schLib = new SchLibrary();

// Create component with direct object construction + pin builders
var resistor = new SchComponent
{
    Name = "RES",
    Description = "Generic Resistor",
    PartCount = 1
};

// Rectangular body
resistor.AddRectangle(new SchRectangle
{
    Corner1 = new CoordPoint(Coord.FromMm(-1.0), Coord.FromMm(-2.54)),
    Corner2 = new CoordPoint(Coord.FromMm(1.0), Coord.FromMm(2.54)),
    Color = 128,
    IsFilled = true,
    FillColor = 0xFFFFFF
});

// Pins using fluent builder
// A pin's Location is where it meets the body; it runs Length in its Orientation, away from the
// body, and wires connect at that far end.
resistor.AddPin(SchPin.Create("1")
    .WithName("A")
    .At(Coord.FromMm(0), Coord.FromMm(2.54))
    .Length(Coord.FromMm(2.54))
    .Orient(PinOrientation.Up)
    .Electrical(PinElectricalType.Passive)
    .Build());

resistor.AddPin(SchPin.Create("2")
    .WithName("B")
    .At(Coord.FromMm(0), Coord.FromMm(-2.54))
    .Length(Coord.FromMm(2.54))
    .Orient(PinOrientation.Down)
    .Electrical(PinElectricalType.Passive)
    .Build());

schLib.Add(resistor);

// Create an op-amp using polylines for the triangle body
var opamp = new SchComponent
{
    Name = "OPAMP",
    Description = "Operational Amplifier",
    PartCount = 1
};

opamp.AddPolyline(SchPolyline.Create()
    .LineWidth(1).Color(128)
    .From(Coord.FromMm(-2.54), Coord.FromMm(-3.81))
    .To(Coord.FromMm(-2.54), Coord.FromMm(3.81))
    .To(Coord.FromMm(5.08), Coord.FromMm(0))
    .To(Coord.FromMm(-2.54), Coord.FromMm(-3.81))
    .Build());

opamp.AddPin(SchPin.Create("3").WithName("+")
    .At(Coord.FromMm(-2.54), Coord.FromMm(1.27))
    .Length(Coord.FromMm(5.08)).Orient(PinOrientation.Left)
    .Electrical(PinElectricalType.Input).Build());

opamp.AddPin(SchPin.Create("2").WithName("-")
    .At(Coord.FromMm(-2.54), Coord.FromMm(-1.27))
    .Length(Coord.FromMm(5.08)).Orient(PinOrientation.Left)
    .Electrical(PinElectricalType.Input).Build());

opamp.AddPin(SchPin.Create("1").WithName("OUT")
    .At(Coord.FromMm(5.08), Coord.FromMm(0))
    .Length(Coord.FromMm(5.08)).Orient(PinOrientation.Right)
    .Electrical(PinElectricalType.Output).Build());

schLib.Add(opamp);

using var fs = File.Create("MySymbols.SchLib");
new SchLibWriter().Write(schLib, fs);
```

### Deterministic Output

A library normally gets random GUIDs and unique ids, and the current time, each time it is written, as Altium
Designer gives it. Set `DeterministicSeed` on a `PcbLibrary` or `SchLibrary` to write the same bytes every time:

```csharp
var pcbLib = new PcbLibrary { DeterministicSeed = "SOT-23-5 rev 3" };
var schLib = new SchLibrary { DeterministicSeed = "LDO rev 3" };
```

- Every id the writer makes is derived from the seed and what the id is for (a name-based UUID, or eight letters for
  a unique id): in a PcbLib the header and layer-stack GUIDs, the pad and via stack GUIDs, the footprints'
  `PrimitiveGuids` tables, the unique ids of pads that have none, the `PadViaLibrary` id and the library's own id; in
  a SchLib each component storage's class id, the UniqueIDs of the Designator and Comment parameters made for a
  component built in code, and the library's own id. Another seed gives other ids.
- Every storage's creation and modification time is written as zero. A PcbLib's header keeps the date and time of
  the blank library it is made from, and its file name is left empty, so writing to a file or to a stream gives the
  same bytes.
- Ids already held are kept: read from a file, set by you, or made by an earlier save.
- Set the seed before reading the library's `UniqueId`, which is made the first time it is read.
- A schematic primitive built in code (a component, pin, rectangle, implementation...) is given a random
  `UniqueId` when it is constructed: set it yourself to keep it stable.

### Schematic Document (SchDoc)

```csharp
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Writers;

var schDoc = new SchDocument();

// Optional: set document header parameters
schDoc.HeaderParameters = new Dictionary<string, string>
{
    ["HEADER"] = "Protel for Windows - Schematic Capture Binary File Version 5.0",
    ["SHEETSTYLE"] = "4",
    ["SYSTEMFONT"] = "1",
    ["FONTNAME1"] = "Times New Roman",
    ["SIZE1"] = "10"
};

// Place a component
var r1 = new SchComponent
{
    Name = "R1",
    PartCount = 1,
    Location = new CoordPoint(Coord.FromMm(50.8), Coord.FromMm(50.8))
};
r1.AddPin(SchPin.Create("1").WithName("A")
    .At(Coord.FromMm(0), Coord.FromMm(2.54))
    .Length(Coord.FromMm(2.54)).Orient(PinOrientation.Up).Build());
r1.AddPin(SchPin.Create("2").WithName("B")
    .At(Coord.FromMm(0), Coord.FromMm(-2.54))
    .Length(Coord.FromMm(2.54)).Orient(PinOrientation.Down).Build());
schDoc.AddComponent(r1);

// Add wires (using fluent builder)
schDoc.AddPrimitive(SchWire.Create()
    .From(Coord.FromMm(50.8), Coord.FromMm(55.88))
    .To(Coord.FromMm(50.8), Coord.FromMm(63.5))
    .Color(128)
    .Build());

// Add net labels
schDoc.AddPrimitive(new SchNetLabel
{
    Text = "VCC",
    Location = new CoordPoint(Coord.FromMm(50.8), Coord.FromMm(63.5)),
    Color = 128
});

// Add a power ground symbol
schDoc.AddPrimitive(new SchPowerObject
{
    Text = "GND",
    Location = new CoordPoint(Coord.FromMm(50.8), Coord.FromMm(38.1)),
    Style = PowerPortStyle.Bar,
    Color = 128
});

// Add a junction
schDoc.AddPrimitive(new SchJunction
{
    Location = new CoordPoint(Coord.FromMm(50.8), Coord.FromMm(63.5)),
    Color = 128
});

// Add a sheet symbol (hierarchical design)
schDoc.AddPrimitive(new SchSheetSymbol
{
    Location = new CoordPoint(Coord.FromMm(76.2), Coord.FromMm(50.8)),
    XSize = Coord.FromMm(10.16),
    YSize = Coord.FromMm(7.62),
    FileName = "SubSheet.SchDoc",
    SheetName = "SubSheet",
    Color = 128
});

// Add a port
schDoc.AddPrimitive(new SchPort
{
    Name = "DATA_IN",
    Location = new CoordPoint(Coord.FromMm(25.4), Coord.FromMm(50.8)),
    IoType = 1,
    Style = 3,
    Width = Coord.FromMm(5.08),
    Height = Coord.FromMm(0.76),
    Color = 128
});

using var fs = File.Create("MySchematic.SchDoc");
new SchDocWriter().Write(schDoc, fs);
```

### Starting a Sheet from a Template

`AltiumLibrary.CreateSchDocFromTemplateAsync` makes a new sheet from an Altium template file
(`.SchDot`), as Altium Designer does. The sheet takes the template's settings (size, zones, grids,
fonts) and parameters. The template's border, title block and logo go under a template record, in
`SchDocument.Templates`, apart from what is drawn on the sheet.

```csharp
var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync("Company A3.SchDot");
sheet.Parameters.Cast<SchParameter>().Single(p => p.Name == "Title").Value = "Power Supply"; // shown by =Title
await sheet.SaveAsync("Power Supply.SchDoc");

// From a stream, with the template path or name the sheet is to record
using var stream = File.OpenRead("Company A3.SchDot");
var other = await AltiumLibrary.CreateSchDocFromTemplateAsync(stream, "Company A3.SchDot");
```

The sheet records the template's full path (`SchTemplate.FileName`, `SheetInfo.TemplateFileName`),
by which Altium finds it to update the sheet. A file with no sheet settings, such as a library,
throws `AltiumCorruptFileException`.

### Placing Components on a Sheet

`SchDocument.PlaceComponent` places a library symbol on a sheet as Altium Designer does. Every
child of the symbol is copied, turned and mirrored, and given new unique ids. The symbol's fonts
are merged into the sheet's font table. The visible parameters Altium positions itself
(Designator, Comment, ...) are placed beside the body. The placed part links back to its library
with `LibraryPath = "*"` and `SourceLibraryName`. When the sheet is saved, each pin gets the hidden
`PinUniqueId` parameter Altium gives placed pins.

```csharp
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Passives.SchLib");
var resistor = symbols["RESISTOR"]!;          // look a symbol up by name

var sheet = new SchDocument();
var r1 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
    new SchPlacementOptions
    {
        Designator = "R1",                     // replaces the symbol's "R?"
        Orientation = 1,                       // quarter turns counter-clockwise: 0-3
        IsMirrored = false,                    // mirrored across the vertical, after turning
        PartId = 1,                            // which part of a multi-part symbol
        SourceLibraryName = "Passives.SchLib", // recorded on the part; "*" when not given
        AutoPositionParameters = true,         // place Designator/Comment as Altium does (default)
    });
await sheet.SaveAsync("Sheet1.SchDoc");
```

| `SchPlacementOptions` | Default | Meaning |
|-----------------------|---------|---------|
| `Orientation` | `0` | Quarter turns counter-clockwise (0-3); throws `ArgumentOutOfRangeException` otherwise |
| `IsMirrored` | `false` | Mirror across the vertical axis, applied after turning |
| `PartId` | `1` | The part shown (1 to `PartCount`); throws `ArgumentOutOfRangeException` otherwise |
| `Designator` | `null` | Designator text; null keeps the symbol's (e.g. `R?`) |
| `SourceLibraryName` | `null` | The library file name recorded on the part (`*` when null) |
| `AutoPositionParameters` | `true` | Position visible auto-positioned parameters beside the body |

**Multi-part components.** Each placed part is its own component: a copy of the whole symbol
showing one part (its `CurrentPartId`). Altium ties the parts of one package together only by
their designator, so place each part with its `PartId` and the same `Designator`:

```csharp
var gate = symbols["74HC00"]!;
sheet.PlaceComponent(gate, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
    new SchPlacementOptions { PartId = 1, Designator = "U1" });
sheet.PlaceComponent(gate, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(1000)),
    new SchPlacementOptions { PartId = 2, Designator = "U1" });
```

`SchDocument.AddFont(name, size, bold, italic, underline)` returns the id of a font in the sheet's
font table, adding it when the sheet does not have it; placement uses it for the symbol's fonts.

### Annotating a Sheet

```csharp
var numbered = sheet.Annotate();                                   // IC? -> IC1, C? -> C1, C2...
sheet.Annotate(new SchAnnotateOptions { Taken = otherSheetsDesignators, StartIndex = 100 });
```

`Annotate` numbers the parts whose designator ends in `?`, per prefix, across then down (rows from
the top, each left to right), the lowest free numbers first, and returns them in that order.

### Connecting Pins

```csharp
var u1 = sheet.PlaceComponent(regulator, new CoordPoint(Coord.FromMils(3000), Coord.FromMils(3000)));
sheet.ConnectPower(u1, "IN", "VIN");        // a 200 mil wire out from the pin, then a power port pointing away
sheet.ConnectPower(u1, "GND", "GND");       // a name containing GND gets the ground symbol
sheet.ConnectNetLabel(u1, "PG", "POWER_GOOD", new SchConnectOptions { StubLength = Coord.FromMils(300) });
SchPin pin = sheet.FindPin(u1, "5");        // by designator, then by name
```

A net label's wire is made long enough for its text, in 100 mil steps, and the label reads left to
right (or bottom to top). `FindPin` looks only at the part the component shows, and throws when no
pin, or more than one, answers to the name.

### Database Libraries (DbLib)

A `.DbLib` links Altium Designer to a database of parts. The core package reads the DbLib file
and maps a row onto a part; the `OriginalCircuit.Altium.Database` package reads the database.

```csharp
using OriginalCircuit.Altium.Database;
using OriginalCircuit.Altium.Models.Database;

var library = DbLibFile.Read("Parts.DbLib");
Console.WriteLine(library.ConnectionString);       // OLE DB connection string, as stored (may hold a password)
foreach (var table in library.Tables.Where(t => t.Enabled))
    Console.WriteLine($"{table.TableName}: key column {library.KeyField(table.TableName)}");

// SQL Server: opened from the DbLib's own OLE DB connection string, translated for SqlClient
await using var database = DbLibDatabase.OpenSqlServer(library);

var part = await database.FindAsync("RC0402FR-0710KL");   // searches the enabled tables by key
var sheet = new SchDocument();
var r1 = await database.PlaceAsync(sheet, part!, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
    new SchPlacementOptions { Designator = "R1" });
```

A part placed from a DbLib gets what Altium gives it:

- **Source library and database link.** The DbLib file name as `SourceLibraryName`, the table as
  `DatabaseTableName`, and the key as `DesignItemId`.
- **Properties.** The database's `[Description]`.
- **Parameters.** Each non-blank column becomes a parameter, hidden unless its field map has
  `VisibleOnAdd`. A parameter the symbol already has (its Comment, say) takes the database's
  value and visibility.
- **Footprints.** `[Footprint Ref]`, `[Footprint Ref 2]`, ... become PCB footprint links. The first
  is current, and they replace any footprint the symbol links to.

| Type | Members |
|------|---------|
| `DbLibFile` | `Read(path)`, `Parse(text, filePath)`, `FilePath`, `FileName`, `ConnectionString`, `Tables`, `FieldMaps`, `FindTable`, `FieldMapsFor`, `KeyField`, `QuotedTableName`, `Quote`, `ResolveLibraryPath`, `LibrarySearchPath`, `SearchSubDirectories`, `AddMode`/`RemoveMode`/`UpdateMode` |
| `DbLibTable` | `TableName`, `SchemaName`, `Enabled`, `UserWhere`, `UserWhereText` |
| `DbLibFieldMap` | `TableName`, `FieldName`, `IsKey`, `ParameterName`, `PropertyName` (bracketed targets such as `Library Ref`), `VisibleOnAdd` |
| `DbLibComponent` | `FromRow(library, table, row)`, `FormatValue(value)`, `Key`, `LibraryRef`, `LibraryPath`, `Description`, `Footprints`, `Parameters`, `ResolveSymbolLibrary()`, `ReadSymbolAsync()` |
| `DbLibDatabase` | `OpenSqlServer(library, connectionString?)`, `new DbLibDatabase(library, DbConnection, ownsConnection)`, `FindAsync(key)`, `FindAsync(table, key)`, `GetKeysAsync(table)`, `ReadTableAsync(table)`, `ReadSymbolAsync(part)`, `PlaceAsync(sheet, key or part, location, options)` |
| `DbLibConnectionString` | `ToSqlClient(oleDb)`, `IsSqlServer(oleDb)`, `Provider(oleDb)` |

Notes:

- **Providers.** `OpenSqlServer` handles the SQL Server OLE DB providers (`SQLOLEDB`, `SQLNCLI*`,
  `MSOLEDBSQL*`), keeping each provider's encryption default as Altium connects. For Access, Excel
  or anything else, pass your own `DbConnection` (an `OleDbConnection` on Windows, say) to the
  constructor.
- **Lookups.** Parts are looked up by the table's key column; a table's custom `UserWhere`
  condition is not applied.
- **Value formatting.** Values are formatted in the current culture, as Altium uses Windows'
  regional settings: dates and times to the nearest second, numbers as `IFormattable`.
- **Libraries.** Symbol and footprint libraries are found relative to the DbLib's folder, then on
  its `LibrarySearchPath`.
- **No database package.** Without it, build the row yourself and call
  `DbLibComponent.FromRow(library, table, row)`, then
  `sheet.PlaceComponent(part, symbol, location, options)`.

### PCB Document (PcbDoc)

```csharp
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Writers;

var pcbDoc = new PcbDocument();

// Board parameters
pcbDoc.BoardParameters = new Dictionary<string, string>
{
    ["LAYER1NAME"] = "TopLayer",
    ["LAYER32NAME"] = "BottomLayer",
    ["BOARDTHICKNESS"] = "1600000"
};

// Board outline: a 50 x 30 mm rectangle with 2 mm corners (or SetBoardOutline(corners) for any polygon)
pcbDoc.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(50), Coord.FromMm(30)), Coord.FromMm(2));
bool inside = pcbDoc.IsOnBoard(new CoordPoint(Coord.FromMm(25), Coord.FromMm(15)));   // outline minus cut-outs
// Any shape with arcs: each PcbOutlineEdge runs from its start to the next one's, straight or about a centre
//   pcbDoc.SetBoardOutline(new[] { PcbOutlineEdge.Line(p0), PcbOutlineEdge.Arc(p1, center), PcbOutlineEdge.Line(p2) });
//   IReadOnlyList<PcbOutlineEdge> edges = pcbDoc.GetBoardOutlineEdges();   // polygon.SetOutline(edges) likewise

// Define nets
pcbDoc.AddNet(new PcbNet { Name = "VCC" });
pcbDoc.AddNet(new PcbNet { Name = "GND" });

// Place components: a copy of a library footprint, with its designator, models, side and rotation
var library = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var r1 = pcbDoc.PlaceFootprint((PcbComponent)library["0402"]!, "R1",
    new CoordPoint(Coord.FromMm(20), Coord.FromMm(10)), rotation: 90, comment: "10k");
var r2 = pcbDoc.PlaceFootprint((PcbComponent)library["0402"]!, "R2",
    new CoordPoint(Coord.FromMm(20), Coord.FromMm(14)), bottomSide: true);
pcbDoc.FlipComponent(r2);                              // over to the other side, as Altium flips
var ground = r1.Courtyard;                             // closed outlines, from the courtyard layer of its side
var solids = r1.Solids;                                // its 3D bodies as outlines from one height to another
var myCopy = ((PcbComponent)library["0402"]!).Copy();  // a footprint copy of your own
var mechanical = pcbDoc.MechanicalLayers;              // names, layer types and component layer pairs (saved)
pcbDoc.SetLayerName(32, "Bottom");                     // a copper layer of the stack, as the Layer Stack Manager names it
pcbDoc.SetLayerStack(PcbLayerStackDefinition.Standard(6, boardThickness: Coord.FromMm(1.6)));
pcbDoc.SetLayerStack(new PcbLayerStackDefinition()      // or layer by layer, top copper to bottom copper
    .Signal("L1").Prepreg(Coord.FromMm(0.2), "2116", 4.3, lossTangent: 0.02)
    .Plane("GND", net: "GND").Core(Coord.FromMm(1.1), "FR-4", 4.6)
    .Plane("PWR", net: "3V3").Prepreg(Coord.FromMm(0.2), "2116", 4.3).Signal("L4"));
var stack = pcbDoc.GetLayerStack();                     // the board's stack, to change and set back
var parameters = pcbDoc.GetComponentParameters(r1);   // the parameters the schematic gave the part
pcbDoc.SetComponentParameters(r1, parameters.Append(new PcbComponentParameter("Value", "10k")));

// Add pads
pcbDoc.AddPad(new PcbPad
{
    Location = new CoordPoint(Coord.FromMm(25.4), Coord.FromMm(25.4)),
    SizeTop = new CoordPoint(Coord.FromMm(0.6), Coord.FromMm(0.8)),
    HoleSize = Coord.FromMm(0),
    Layer = 1,
    Designator = "1"
});

// Add tracks
pcbDoc.AddTrack(new PcbTrack
{
    Start = new CoordPoint(Coord.FromMm(25.4), Coord.FromMm(25.4)),
    End = new CoordPoint(Coord.FromMm(30.48), Coord.FromMm(25.4)),
    Width = Coord.FromMm(0.254),
    Layer = 1
});

// Add vias
pcbDoc.AddVia(new PcbVia
{
    Location = new CoordPoint(Coord.FromMm(30.48), Coord.FromMm(25.4)),
    Diameter = Coord.FromMm(1.0),
    HoleSize = Coord.FromMm(0.5)
});

// Add arcs
pcbDoc.AddArc(new PcbArc
{
    Center = new CoordPoint(Coord.FromMm(25.9), Coord.FromMm(25.4)),
    Radius = Coord.FromMm(0.75),
    StartAngle = 0,
    EndAngle = 360,
    Width = Coord.FromMm(0.12),
    Layer = 33      // Top Overlay
});

// Add a copper pour polygon
var polygon = new PcbPolygon
{
    Layer = 1, Net = "GND", Name = "GND_Pour", PolygonType = "Polygon"
};
polygon.AddVertex(new CoordPoint(Coord.FromMm(22.86), Coord.FromMm(22.86)));
polygon.AddVertex(new CoordPoint(Coord.FromMm(33.02), Coord.FromMm(22.86)));
polygon.AddVertex(new CoordPoint(Coord.FromMm(33.02), Coord.FromMm(27.94)));
polygon.AddVertex(new CoordPoint(Coord.FromMm(22.86), Coord.FromMm(27.94)));
pcbDoc.AddPolygon(polygon);

// Add design rules
pcbDoc.AddRule(new PcbRule
{
    Name = "Clearance_1",
    RuleKind = "Clearance",
    Enabled = true,
    Priority = 1,
    UniqueId = "CLR001",
    Scope1Expression = "All",
    Scope2Expression = "All",
    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["NAME"] = "Clearance_1", ["RULEKIND"] = "Clearance",
        ["ENABLED"] = "TRUE", ["PRIORITY"] = "1",
        ["SCOPE1EXPRESSION"] = "All", ["SCOPE2EXPRESSION"] = "All",
        ["GAP"] = "0.254mm"
    }
});

// Save (async high-level API)
await pcbDoc.SaveAsync("MyBoard.PcbDoc");
```

---

## Loading Files

### High-Level API (AltiumLibrary)

```csharp
using OriginalCircuit.Altium;

// Auto-detect library type from extension (.PcbLib or .SchLib only)
var library = await AltiumLibrary.OpenAsync("parts.PcbLib");  // Returns ILibrary

// Type-specific loaders
var pcbLib = await AltiumLibrary.OpenPcbLibAsync("footprints.PcbLib");
var schLib = await AltiumLibrary.OpenSchLibAsync("symbols.SchLib");
var schDoc = await AltiumLibrary.OpenSchDocAsync("schematic.SchDoc");
var pcbDoc = await AltiumLibrary.OpenPcbDocAsync("board.PcbDoc");

// With cancellation
var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var lib = await AltiumLibrary.OpenPcbLibAsync("large.PcbLib", cts.Token);
```

### Low-Level Readers

```csharp
using OriginalCircuit.Altium.Serialization.Readers;

// Synchronous read from stream
using var stream = File.OpenRead("parts.PcbLib");
var lib = new PcbLibReader().Read(stream);

// Async read from file path
var lib2 = await new SchLibReader().ReadAsync("symbols.SchLib");
```

### Loading from Streams

```csharp
// In-memory round-trip
var fileBytes = await File.ReadAllBytesAsync("parts.PcbLib");
using var memStream = new MemoryStream(fileBytes);
var lib = await AltiumLibrary.OpenPcbLibAsync(memStream);
```

The stream overloads need a seekable stream. They only read it, never write to it (even
when it is writable), and leave it open. They check their cancellation token while they read.

```csharp
// Bound or skip embedded payloads (sheet images, 3D models) from untrusted documents
var options = new AltiumReaderOptions { ReadEmbeddedPayloads = false };    // images and STEP data left out
var sheet = await AltiumLibrary.OpenSchDocAsync(uploadStream, options, cancellationToken);
var reader = new PcbDocReader(new AltiumReaderOptions { MaxInflatedPayloadBytes = 64 * 1024 * 1024 });
var board = reader.Read(boardStream, cancellationToken);   // a model past the limit: empty StepData + a warning
```

### Inspecting Loaded Data

```csharp
// PcbLib
var pcbLib = await AltiumLibrary.OpenPcbLibAsync("parts.PcbLib");
Console.WriteLine($"Components: {pcbLib.Count}");
Console.WriteLine($"Contains R0402: {pcbLib.Contains("R0402")}");

foreach (var component in pcbLib.Components)
{
    Console.WriteLine($"{component.Name}: {component.Description}");
    Console.WriteLine($"  Pads: {component.Pads.Count}");
    Console.WriteLine($"  Tracks: {component.Tracks.Count}");
    Console.WriteLine($"  Bounds: {component.Bounds.Width.ToMm():F2} x {component.Bounds.Height.ToMm():F2} mm");

    foreach (var pad in component.Pads)
    {
        var p = (PcbPad)pad;
        Console.WriteLine($"  Pad {p.Designator}: ({p.Location.X.ToMm():F2}, {p.Location.Y.ToMm():F2}) mm");
    }
}

// SchDoc
var schDoc = await AltiumLibrary.OpenSchDocAsync("schematic.SchDoc");
Console.WriteLine($"Components: {schDoc.Components.Count}");
Console.WriteLine($"Wires: {schDoc.Wires.Count}");
Console.WriteLine($"Net labels: {schDoc.NetLabels.Count}");
Console.WriteLine($"Power objects: {schDoc.PowerObjects.Count}");

// PcbDoc - cast to PcbDocument for advanced features
var pcbDoc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("board.PcbDoc");
Console.WriteLine($"Nets: {pcbDoc.Nets.Count}");
Console.WriteLine($"Polygons: {pcbDoc.Polygons.Count}");
Console.WriteLine($"Rules: {pcbDoc.Rules.Count}");

// Check diagnostics
foreach (var diag in pcbDoc.Diagnostics)
    Console.WriteLine($"[{diag.Severity}] {diag.Message}");
```

---

## Projects, Hierarchy and BOM Data

### Opening a Project

```csharp
using OriginalCircuit.Altium.Models.Project;

// From disk: also loads the sibling .PrjPcbStructure (the compiled sheet hierarchy)
var project = await AltiumLibrary.OpenProjectAsync("Board.PrjPcb");

// From streams (e.g. an uploaded zip): pass the structure file's stream, or null.
// Files that are not UTF-8 are read as Windows-1252.
var uploaded = await AltiumLibrary.OpenProjectAsync(prjStream, structureStreamOrNull);
// equivalently: uploaded.Structure = ProjectStructure.Parse(structureStream);
```

### Compiling the Sheet Hierarchy

`ProjectHierarchy` compiles the schematic sheets the way Altium does: one sheet instance per
sheet-symbol use and per `Repeat(name, first, last)` channel, Altium's room names, physical
designators and multi-part merging. It works from documents in memory.

```csharp
// Sheets from a callback, given each path as written and the location of the sheet that asks for it
// (null for a project document): the project's documents, then the sheets their symbols use (e.g.
// device sheets). Return the stream with the document's location (its key, passed on to the sheets
// it uses), or a null stream when it is missing (see hierarchy.MissingDocuments). Optionally, a last
// resort for a file name none of whose paths opened. Streams need not be seekable.
var hierarchy = await ProjectHierarchy.LoadAsync(uploaded,
    (path, usedBy) => upload.Find(path, nextTo: usedBy) is { } entry ? (entry.Open(), entry.FullName) : (null, null),
    openByFileName: (name, path, usedBy) => upload.FindByName(name) is { } entry ? (entry.Open(), entry.FullName) : (null, null));
// hierarchy.Sheets[i].DocumentKey is the entry's location; two files of one name are two sheets

// The older overload is given only the path, and knows documents by file name
var byName = await ProjectHierarchy.LoadAsync(uploaded, path => zip.GetEntry(path.Replace('\\', '/'))?.Open());

// Limits for untrusted input (defaults: depth 64, 10,000 sheet instances, 200,000 parts, ids,
// designators and channel names of 255 characters), symbols to leave out, and reader options
var bounded = await ProjectHierarchy.LoadAsync(uploaded, open, options: new ProjectHierarchyOptions
{
    MaxSheetInstances = 2_000,
    MaxComponentParts = 100_000,
    FollowSheetSymbol = symbol => !IsExcluded(symbol.FileName),   // skipped as SheetSymbolNotFollowed
    ReaderOptions = new AltiumReaderOptions { ReadEmbeddedPayloads = false },
});
if (bounded.IsTruncated) { /* a limit was reached; see Diagnostics */ }

// Or from disk next to the project file (each sheet known by its full path), or from SchDocuments
// already open (set FileName; known by file name)
var fromDisk = await ProjectHierarchy.LoadAsync(project);
var fromOpen = ProjectHierarchy.Build(project, new[] { topSheet, channelSheet }, options: null, cancellationToken);

// Paths are resolved as Windows resolves them; use the same rules to match other paths
var key = ProjectHierarchy.NormalizeFileName(hierarchy.MissingDocuments[0]); // "Rev B\ Io.SchDoc" -> "Io.SchDoc"
var name = ProjectHierarchy.NormalizeFileName(@"Main.SchDoc\.");               // "Main.SchDoc"
var path = ProjectHierarchy.NormalizePath(@"Sheets.\Old\..\Power.SchDoc ");    // "Sheets\Power.SchDoc"
var order = ProjectHierarchy.OrderSiblings(sheet.SheetSymbols);              // the order sheets are asked for

foreach (var c in hierarchy.Components.Where(c => c.IsInBom))
{
    // c.Designator        physical, e.g. "R2_CH3" ($Component_$RoomName); else the logical one
    // c.LogicalDesignator as drawn, e.g. "R2"
    // c.Comment           the Comment parameter with "=Value" / "=Part Number" resolved
    //                     (resolve many yourself: c.Component.GetResolvedComment(hierarchy.ParameterScopeFor(sheet)))
    // c.Parts             every placed part (U1A, U1B, ...), possibly on different sheets
    // c.ComponentType     Standard, StandardNoBom (test points, fiducials), ...
    // c.GetParameterValue("Manufacturer"), c.Component (the SchComponent)
}

// Match PCB components and variant entries by their unique-id path
var placed = hierarchy.FindComponentByUniqueIdPath(pcbComponent.SourceUniqueId!);

// Separate components that share a designator stay separate (a BOM counts each)
foreach (var designator in hierarchy.DuplicateDesignators)
    Console.WriteLine($"{designator}: {hierarchy.FindComponents(designator).Count} components");

// Each diagnostic has a code and says where it was found
foreach (var d in hierarchy.Diagnostics)
{
    if (d.Code == AltiumDiagnosticCode.MaxDepthExceeded)
        Console.WriteLine($"Too deep at {d.SheetSymbol?.NameLabel?.Text} on {d.SheetInstance?.FileName}");
    Console.WriteLine($"[{d.Severity}] {d.Code}: {d.Message}");
}

// Group diagnostics by document: DocumentKey is one string per document, DocumentPath the path as written
foreach (var group in hierarchy.Diagnostics.Where(d => d.DocumentKey is not null).GroupBy(d => d.DocumentKey))
    Console.WriteLine($"{group.Key}: {string.Join(", ", group.Select(d => d.Code))}");
```

| Type | Key members |
|------|-------------|
| `ProjectHierarchy` | `Roots`, `Sheets`, `Parts`, `Components`, `Documents` (by file name), `DocumentsByKey`, `DesignatorFormat`, `Diagnostics`, `IsTruncated`, `MissingDocuments`, `DuplicateDesignators`, `FindComponent`, `FindComponents`, `FindComponentByUniqueIdPath`, `FindSheetByUniqueIdPath`, `ApplyVariant`, `ParameterScopeFor`, `FormatDesignator`, `NormalizeFileName`, `NormalizePath`, `OrderSiblings` |
| `ProjectHierarchyOptions` | `MaxDepth`, `MaxSheetInstances`, `MaxComponentParts`, `MaxUniqueIdLength`, `MaxDesignatorLength`, `MaxRoomNameLength`, `FollowSheetSymbol`, `ReaderOptions`, `Default` |
| `HierarchySheetInstance` | `Document`, `FileName`, `DocumentKey`, `Parent`, `Children`, `SheetSymbol`, `RepeatIndex`, `ChannelName`, `RoomName`, `ChannelIndex`, `IsMultiChannel`, `UniqueIdPath`, `HierarchicalPath`, `Parts` |
| `PhysicalComponent` | `Designator`, `LogicalDesignator`, `Parts`, `Component`, `Sheet`, `ComponentType`, `IsInBom`, `Comment`, `UniqueIdPaths`, `GetParameterValue` |
| `PhysicalComponentPart` | `Component`, `Sheet`, `LogicalDesignator`, `PhysicalDesignator`, `PartId`, `UniqueIdPath`, `Owner` |
| `VariantView` (`hierarchy.ApplyVariant(variant or name)`) | `Variant`, `FittedComponents`, `IsFitted`, `GetVariation`, `GetParameterValue`, `GetComment`, `UnmatchedVariations`, `UnmatchedParameterVariations` |
| `AltiumDiagnostic` | `Severity`, `Message`, `Code` (`AltiumDiagnosticCode`), `DocumentName`, `DocumentKey`, `DocumentPath`, `SheetInstance`, `SheetInstances`, `SheetSymbol`, `Designator`, `DesignatorTokens` |
| `AltiumReaderOptions` | `ReadEmbeddedPayloads`, `MaxInflatedPayloadBytes`, `MaxInflatedTotalBytes`, `Default` |
| `ParameterScope` | `Find`, `WithSheet`, `Empty`; used by `SchComponent.GetResolvedComment(scope)` and friends |
| `RepeatInfo` (`SchSheetSymbol.Repeat`) | `IsRepeated`, `IsUnreadable`, `ChannelName`, `FirstInstance`, `LastInstance`, `InstanceCount`, `Parse`, `MentionsRepeat` |

Room names follow Altium's "flat numbered" style (`ChannelRoomNamingStyle=0`): a `Repeat`
channel is its name plus index (`CH3`); any other instance is its symbol designator, numbered
1..n across the whole design (bottom to top, then left to right) when several instances share
it. With the "flat alpha" style (`1`) the numbers are letters: index 0 of a `Repeat` is A (`CHD` for
index 3), and so is the first of the symbols that share a designator (`U_DriverA`). Components on a sheet that is used once keep their logical designators; on a sheet used
more than once they get the project's designator format, with Altium's keywords `$Component`,
`$ComponentPrefix`, `$ComponentIndex`, `$RoomName`, `$ChannelPrefix`, `$ChannelIndex` and
`$ChannelAlpha` (a component the format cannot be filled for gets `$Component_$RoomName`).
Records with one designator merge into one component only as its parts (U1A, U1B): different
part numbers from the same library symbol.
`ProjectNetlistBuilder.Build(hierarchy)` builds a netlist from the same in-memory hierarchy. It
follows buses through ports and sheet entries, joining the members of ends named differently
(`ADR[0..2]` and `A[4..6]`) in order, and gives each channel its member of the bus that a
`Repeat(CS)` entry is wired to. That takes a wire on the entry, labelled `CS` for the bus
`CS[0..3]`: as in Altium, a bus drawn directly onto the entry leaves every channel unconnected.
`ProjectNetlist.Diagnostics` reports that as an error (`AltiumDiagnosticCode.BusOnRepeatSheetEntry`),
and a `Repeat` entry with nothing on it as a warning (`UnconnectedRepeatSheetEntry`). Harnesses are followed likewise, whatever each sheet calls them, and their
entries join by name.
Its nets carry the names Altium gives them on the board (`SchematicNet.PhysicalName`). They follow
the project's net-naming options: room names on repeated sheets (`MISO_3V3_SPI_SHIFT`), sheet
numbers on local nets (`FB_11`, `ADC0_26_N`), harness names (`ADC.ADC_CLK_1`), and whether ports
and sheet entries name nets, power ports take priority, and higher-level names win. Its
pins the physical designator and instance path (`NetPin.PhysicalDesignator`, `PhysicalKey`,
`UniqueIdPath`). No ERC markers are reported on pins (`NetPin.NoErc`, `HasNoErc`) and nets
(`SchematicNet.NoErcs`).

A variant applied to the hierarchy gives the parts it fits and the values it changes:

```csharp
var variant = hierarchy.ApplyVariant("No coax");
var bom = variant.FittedComponents.Where(c => c.IsInBom).GroupBy(c => variant.GetComment(c));
string? value = variant.GetParameterValue(hierarchy.FindComponent("R1")!, "Value");
```

#### Creating Variants

```csharp
var lite = project.AddVariant("Lite");                                // [ProjectVariantN], after the documents
lite.SetNotFitted(hierarchy.FindComponent("J3")!);                    // or ("J3", @"\CWVLSYAN"): designator and instance path
lite.SetParameter(hierarchy.FindComponent("R1")!, "Value", "4.7k");   // null takes the change out
lite.SetAlternate(hierarchy.FindComponent("C1")!, ProjectAlternatePart.FromDatabase(dbLibComponent));
lite.SetFitted(hierarchy.FindComponent("J3")!);                       // as designed again
project.Design.CurrentVariant = "Lite";
project.RemoveVariant(project.Variants[0]);                           // and the references to it
await project.SaveAsync();
```

The section is written as Altium writes it: each variation followed by the parameter changes of its
part. A part with only parameter changes is listed as fitted (`Kind=0`). `ProjectAlternatePart`
holds the alternate's library link, footprint and parameters; set `IsSameFootprint`, or leave it
null to compare the footprint with the component's own.

### Updating a Board from its Schematics

`PcbUpdate` compares a board with its project's sheets, as Altium's Design » Update PCB Document
does, and makes the changes. A board part belongs to the schematic part whose instance path is
in its `SourceUniqueId`.

```csharp
var netlist = ProjectNetlistBuilder.Build(hierarchy);
var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

var update = PcbUpdate.Compare(hierarchy, netlist, board);
foreach (var change in update.Changes)                 // PcbChange: Kind, Component, BoardComponent, Pad, From, To
    Console.WriteLine(change);                         // "Add C21 (CAP 0603_1608)", "Change designator R9 to R10", ...

update.Apply(new PcbUpdateOptions
{
    FindFootprint = new PcbFootprintFinder().AddFolder(@"C:\Libraries\Footprints").Find,
    Place = part => null,                              // a PcbPlacement, or null for beside the board
    RemoveComponentsNotInSchematic = false,            // the default: keep board-only parts
});
var missed = update.Changes.Where(c => !c.IsApplied);  // each with its Error, such as a footprint not found

// One part by hand: the footprint with the fields Altium copies, its parameters, no nets or class
var capacitors = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Capacitors.PcbLib");
var placed = board.PlaceComponent(hierarchy.FindComponent("C21")!, (PcbComponent)capacitors["CAP 0603_1608"]!,
    new CoordPoint(Coord.FromMm(40), Coord.FromMm(20)), rotation: 90, footprintLibrary: "Capacitors.PcbLib");
```

| `PcbChangeKind` | Applied by `Apply` |
|-----------------|--------------------|
| `AddComponent` | Places the footprint `FindFootprint` gives, pads on the nets of their pins |
| `RemoveComponent` | Only with `RemoveComponentsNotInSchematic` |
| `ChangeDesignator`, `ChangeComment` | Renames (class members too), sets the comment |
| `ChangeFootprint` | Replaces it where the old one was, pads kept on their nets (`ReplaceFootprints`) |
| `ChangeParameters` | Copies the schematic part's parameters (`UpdateParameters`) |
| `AddNet`, `ChangePadNet` | Adds the net; moves the pad to its pin's net |
| `AddComponentClass`, `AddClassMember` | A class per sheet, named after its room (`UpdateComponentClasses`) |
| `AddNetClass`, `AddNetClassMember` | A net class per `ClassName` directive (`UpdateNetClasses`) |
| `AddDifferentialPair`, `AddDifferentialPairClass`, `AddDifferentialPairClassMember` | Pairs from `DifferentialPair=True` directives, classes from `DifferentialPairClassName` (`UpdateDifferentialPairs`) |
| `AddRule` | A Supply Nets rule per power net or SupplyNets rule directive, put first (`UpdateRules`) |

A board part's `SourceUniqueId` is the schematic part's `BoardUniqueIdPath` (for a multi-part
component, the first part's sheet path with the last part's unique id).
`PcbFootprintFinder` looks a footprint up by name (`FootprintName(component)`: the current
PCBLIB link's model name) in libraries added with `Add(library, path)`, `AddFile(path)` or
`AddFolder(folder)`; files are opened when first needed. See the
[schematic-to-board guide](guides/agents/schematic-to-board.md) for the fields a placed part gets.

### Component Data on a Single Sheet

```csharp
var component = (SchComponent)schDoc.Components[0];
var designator = component.Designator;                        // the "Designator" parameter
var comment = component.GetResolvedComment((SchDocument)schDoc, project); // "=Value" -> "10k"
var mpn = component.GetResolvedParameterValue("Part Number");
var inBom = component.ComponentType.IsInBom();                // reads COMPONENTKINDVERSION2
```

---

## Routing a Board

### Design Rules

`FindRule<T>` and `FindClearanceRule` pick the rule that applies to a primitive (on the board or
not yet added) as Altium does: the enabled rule of that kind with the highest priority (lowest
`Priority` number) whose scope takes it in. `ScopeMatches` evaluates one scope.

```csharp
PcbWidthRule? width = board.FindRule<PcbWidthRule>(new PcbTrack { Net = "3V3", Layer = 1 });
PcbRoutingViasRule? vias = board.FindRule<PcbRoutingViasRule>(via);
PcbClearanceRule? gap = board.FindClearanceRule(track, pad);          // either way round; checks NetScope
bool takesIt = board.ScopeMatches("InNetClass('Power') AND OnLayer('Top Layer')", track);

board.AddRuleFirst(new PcbWidthRule { Scope1Expression = "InNet('VIN')", MinLimit = min, PreferredWidth = pref, MaxLimit = max });
string name = PcbLayerNames.Of(2);                                    // "Mid-Layer 1"
```

| Member | Description |
|--------|-------------|
| `ScopeMatches(scope, primitive)` | Evaluates `All`, `InNet`, `InNetClass`, `InDifferentialPair(Class)`, `InComponent(Class)`, `HasFootprint`, `InPadClass`, `OnLayer`, `ExistsOnLayer`, `Is*` kinds, `InPoly`, `InNamedPolygon`, `IsKeepOut`, `InAnyComponent` with `AND`/`OR`/`NOT` and `= True`/`= False`; other terms throw `NotSupportedException` |
| `FindRule<TRule>(primitive)` | The rule of a one-object kind (Width, RoutingVias, PolygonConnect, PlaneConnect, ...) that applies; rules with unknown terms are passed over |
| `FindClearanceRule(a, b)` | The Clearance rule between two primitives |
| `PcbClearanceRule.GapBetween(a, b)` | The rule's gap for two primitives: its clearance-matrix (`ObjectClearances`) entry for their kinds, or `Gap` |
| `PcbClearanceRule.HoleToCopper` | The gap from the edges of drilled holes, vias' too, to copper of other nets (the matrix's Hole row); null for none |
| `AddRuleFirst(rule)` | Adds a rule at priority 1 of its kind (others move down), with its kind, a unique name and a fresh id |
| `IPcbDocument.DesignRules`, `AddDesignRule(rule)`, `ChangeDesignRule(name, limit)`, `RemoveDesignRule(name)` | The rules in the format-neutral form (`PcbDesignRule`), to read, change, or carry to a board of another format |
| `ApplyRules(ruleSet)` | Applies a `PcbRuleSet`: replaces the board's rule of the same kind and scopes, or adds one (scoped rules above the board's, `All` rules below) |
| `ApplyMaskRules(vias)` | Covers vias with solder mask, or opens them, as their SolderMaskExpansion rule says; all the board's vias when none are given. Vias with a mask set by hand stay. Returns how many changed |
| `PcbRule.Copy()` | A copy of a rule, not on any board, every value and unmodeled key kept |

#### Rule Sets: Fab and House Rules

```csharp
var house = PcbRuleSet.ForFab(new PcbFabCapabilities
    {
        MinTrackWidth = Coord.FromMm(0.127), MinClearance = Coord.FromMm(0.127),
        MinViaHole = Coord.FromMm(0.3), MinAnnularRing = Coord.FromMm(0.15), MinHoleToHole = Coord.FromMm(0.5),
    })
    .DirectConnectVias()                                              // no thermal reliefs on vias
    .TentVias()
    .Width(Coord.FromMm(0.3), Coord.FromMm(0.5), Coord.FromMm(3), scope: "InNetClass('Power')", name: "Power");
board.ApplyRules(house);                                              // the same set on board after board
var fromTemplate = PcbRuleSet.From(templateBoard, r => r.RuleKind != "RoomDefinition");
```

| `PcbRuleSet` member | Description |
|---------------------|-------------|
| `ForFab(capabilities)` | Clearance, Width, RoutingVias, HoleSize, MinimumAnnularRing, HoleToHoleClearance, BoardOutlineClearance, solder mask and silkscreen rules from a `PcbFabCapabilities` (values left null are left out) |
| `Clearance`, `BoardOutlineClearance`, `Width`, `Vias`, `HoleSize`, `AnnularRing`, `HoleToHoleClearance` | One rule each, with optional `scope` (and `scope2` for two-object rules) and `name`; `Clearance` takes `holeToCopper` as well |
| `SolderMaskExpansion(expansion, scope, tented)`, `TentVias()`, `PasteMaskExpansion`, `MinimumSolderMaskSliver`, `SilkToSolderMaskClearance`, `SilkToSilkClearance` | Mask, paste and silkscreen rules |
| `PolygonConnect(style, scope, ...)`, `PlaneConnect(style, scope, ...)`, `PlaneClearance` | `PcbConnectStyle.Direct`, `Relief` or `NoConnect`, with relief spokes, air gap and (planes) expansion |
| `DirectConnectVias()` | PolygonConnect and PlaneConnect rules for `IsVia`, Direct: no thermals on vias |
| `Add(rule)`, `Include(set)`, `From(board, filter)` | Any rule; another set's rules; a board's rules |
| `Rules` | The rules, in the order added |

`PcbPolygonConnectRule` reads and writes Altium's per-object form (`ThroughHolePads`, `SmdPads`, `Vias`, each a
`PcbPolygonConnection`; `ConnectionFor(primitive)` gives the one that applies), and pours follow it.
`PcbMinimumAnnularRingRule.MinimumRing` is the least copper round a plated hole.

### Routing Tracks and Vias

```csharp
PcbPad? pad = board.FindPad("IC1", "5");                       // part designator, pad designator
PcbRoute route = board.Route(pad!)                              // on the pad's net and layer
    .To(point)                                                  // a straight track
    .To(corner, PcbBend.DiagonalFirst)                          // 45 degrees, then straight
    .Via(32)                                                    // RoutingVias rule size; go on on the bottom
    .To(otherPad, PcbBend.HorizontalFirst);                     // must be on the same net and reach the layer
PcbRoute fromPoint = board.Route(start, "GND", layer: 1);
```

| `PcbRoute` member | Description |
|-------------------|-------------|
| `Net`, `Layer`, `Position` | The route's net, current copper layer and end point |
| `Width` | The next tracks' width: the Width rule's preferred width for the net and layer until set |
| `To(point, bend)` / `To(pad, bend)` | Adds tracks; `PcbBend.Direct`, `HorizontalFirst`, `VerticalFirst`, `DiagonalFirst`, `DiagonalLast` |
| `Via(toLayer)` | Adds a through via (top to bottom copper) and switches layer |
| `Tracks`, `Vias` | What the route added to the board |

### Pouring Polygons

```csharp
var gnd = new PcbPolygon { Name = "GND_Bottom", Layer = 32, Net = "GND" };   // Altium's new-polygon settings
foreach (var corner in board.GetBoardOutline()) gnd.AddVertex(corner);
board.AddPolygon(gnd);
IReadOnlyList<PcbRegion> pieces = board.Pour(gnd);   // its copper, one region a piece
board.PourAll();                                       // every polygon, in PourIndex order
board.RemovePour(gnd);                                 // its copper only
```

| Member | Description |
|--------|-------------|
| `Pour(polygon)` | Pours a solid polygon: clear of other nets (Clearance rules), the board edge, keepouts and polygon cutouts; its net's pads and vias joined by the PolygonConnect rule (`Relief`, `Direct`, `NoConnect`); its net's other copper poured over (`PourOverStyle` 1) or avoided (0); then narrow necks, dead copper and small islands removed as the polygon says. Replaces its earlier copper; throws `NotSupportedException` for a hatched polygon |
| `PourAll()` | Removes every pour's copper, then pours each polygon (not hidden, keepout or outline-only) in `PourIndex` order |
| `Pour(polygons)` | Pours several again in `PourIndex` order, as `PourAll` does; the copper of the others stays and is kept clear of |
| `RemovePour(polygon)` | Removes a polygon's copper (regions and their twins); returns how many |

A new `PcbPolygon` has Altium's settings for a new polygon: `PourOver` with `PourOverStyle` 1, `RemoveDead`,
`RemoveNarrowNecks` below 5 mil, `RemoveIslandsByArea` below 2500 square mils (`AreaThreshold`, in square internal
units), 0.5 mil `ArcApproximation`.

### Checking the Copper

```csharp
PcbCheckResult result = board.CheckCopper();
bool clean = result.IsClean;                                    // no errors (warnings allowed)
foreach (var f in result.Of(PcbCheckKind.Clearance))
    Console.WriteLine($"{f.Message}: {f.Actual?.ToMm()} < {f.Required?.ToMm()} mm ({f.Rule?.Name})");
```

| `PcbCheckKind` | Found when |
|----------------|------------|
| `Unrouted` | Pads of a net that no copper joins (one per missing connection) |
| `Short` | Copper of two nets touches |
| `Clearance` | Copper closer than its Clearance rule (with the rule's `NetScope`) |
| `Width` | A track or arc outside its Width rule's minimum and maximum, the layer's own when the rule has them |
| `DifferentialPair` | A track of a pair outside the widths its DiffPairsRouting rule allows on the layer |
| `Antenna` | A track or arc with an end that joins nothing, or a via that joins only one thing (NetAntennae rules) |
| `Via` | A via's diameter or hole outside its RoutingVias rule |
| `HoleSize` | A pad's or via's hole outside its HoleSize rule |
| `AnnularRing` | A plated round hole with less copper round it than its MinimumAnnularRing rule |
| `HoleToHole` | Two holes' edges nearer than their HoleToHoleClearance rule |
| `BoardEdge` | Copper off the board, across its edge or nearer than a BoardOutlineClearance rule |
| `NoNet` | Copper with no net touches copper of a net |
| `Isolated` | Warning: copper of a net reaching none of its pads |
| `UnpouredPolygon` | Warning: a polygon with no poured copper |

| `PcbCheckResult` member | Description |
|-------------------------|-------------|
| `Findings`, `Errors` | Everything found; the findings that are not warnings |
| `Of(kind)` | The findings of one kind |
| `IsClean` | True when there are no errors |
| `Notes` | What was not checked (kinds of rule, texts on copper, rules with unsupported scopes) |
| `CompareWith(other)` | What both results have, and what only one does |

| `PcbCheckFinding` member | Description |
|--------------------------|-------------|
| `Kind`, `IsWarning`, `Message` | What was found, in Altium's terms |
| `First`, `Second` | The primitives involved (`Second` null for one-object findings) |
| `Location`, `Layer` | Where (layer 0 for findings not on one layer) |
| `Net`, `OtherNet` | Their nets |
| `Rule`, `Actual`, `Required` | The rule broken and the measured and required values |

#### Altium's own report

```csharp
var report = PcbDrcReport.Read("Design Rule Check - Board.drc");   // or the .html
PcbCheckResult altium = report.Resolve(board);                     // the same kinds of finding, on the board's primitives
var compared = board.CheckCopper().CompareWith(altium);            // Both, OnlyFirst, OnlySecond
if (report.StoppedAtLimit) Console.WriteLine($"Altium stopped after {report.Limit} violations");
```

The board must be the one that was checked, unchanged. Kinds only a report has are `MatchedLength`, `Length`,
`ComponentClearance` and `Other` (such as solder mask slivers).

Check a file after saving it, and see what changed between two:

```csharp
foreach (var d in PcbDocument.VerifyFile("Board.PcbDoc")) Console.WriteLine(d.Message);   // empty when every list agrees
foreach (var d in AltiumFileComparison.Compare("Before.PcbDoc", "After.PcbDoc")) Console.WriteLine(d);
```

## Modifying Files

The typical workflow is: load -> modify -> save.

```csharp
// Load a PcbLib
var lib = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("parts.PcbLib");

// Remove a component
lib.Remove("OLD_PART");

// Add a new component
lib.Add(PcbComponent.Create("NEW_PART")
    .WithDescription("New footprint")
    .AddPad(p => p.At(Coord.FromMm(0), Coord.FromMm(0))
        .Size(Coord.FromMm(1.27), Coord.FromMm(1.27)).WithDesignator("1").Layer(74))
    .Build());

// Save back
await lib.SaveAsync("parts.PcbLib");

// Load a SchLib and modify a component
var schLib = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("symbols.SchLib");
var comp = (SchComponent)schLib.Components.First();
comp.AddLabel(new SchLabel
{
    Text = "R",
    Location = new CoordPoint(Coord.FromMm(0), Coord.FromMm(0)),
    FontId = 1,
    Color = 128
});

// Save with writer
using var fs = File.Create("symbols.SchLib");
new SchLibWriter().Write(schLib, fs);

// Load a SchDoc and add wires
var schDoc = (SchDocument)await AltiumLibrary.OpenSchDocAsync("schematic.SchDoc");
schDoc.AddPrimitive(SchWire.Create()
    .From(Coord.FromMm(50.8), Coord.FromMm(55.88))
    .To(Coord.FromMm(63.5), Coord.FromMm(55.88))
    .Color(128)
    .Build());

// Remove what is no longer wanted: any object, with what it holds and the parameters it owns
foreach (var port in schDoc.Ports.Where(p => p.Name == "UNUSED").ToList())
    schDoc.RemovePort(port);
schDoc.RemoveSheetSymbol(schDoc.SheetSymbols[0]);               // its entries and labels too
schDoc.RemoveSheetEntry(schDoc.SheetSymbols[0].Entries[0]);
schDoc.RemoveHarnessConnector(schDoc.HarnessConnectors[0]);     // its entries and type label too
schDoc.RemovePrimitive(schDoc.Wires[0]);                        // everything AddPrimitive adds

// Load a PcbDoc and add tracks
var pcbDoc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("board.PcbDoc");
pcbDoc.AddTrack(new PcbTrack
{
    Start = new CoordPoint(Coord.FromMm(12.7), Coord.FromMm(0)),
    End = new CoordPoint(Coord.FromMm(12.7), Coord.FromMm(7.62)),
    Width = Coord.FromMm(0.254),
    Layer = 1
});
```

---

## Rendering

### Raster (PNG and JPEG)

```csharp
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Rendering;

var renderer = new RasterRenderer();

// Render a PCB component
var pcbComponent = PcbComponent.Create("R0402")
    .AddPad(p => p.At(Coord.FromMm(0), Coord.FromMm(0))
        .Size(Coord.FromMm(1.5), Coord.FromMm(0.6)).WithDesignator("1").Layer(1))
    .Build();

using var ms = new MemoryStream();
await renderer.RenderAsync(pcbComponent, ms, new RenderOptions { Width = 512, Height = 512 });
// ms now contains PNG data

// Render to file
await renderer.RenderAsync(pcbComponent, "output.png", new RenderOptions { Width = 2048, Height = 2048 });

// JPEG output: set RenderOptions.Format (with optional Quality), or render to a .jpg/.jpeg path
await renderer.RenderAsync(pcbComponent, ms,
    new RenderOptions { Width = 512, Height = 512, Format = RasterImageFormat.Jpeg, Quality = 85 });
await renderer.RenderAsync(pcbComponent, "output.jpg");   // format inferred from the extension

// Render a schematic component
var schComponent = new SchComponent { Name = "R1" };
schComponent.AddRectangle(new SchRectangle
{
    Corner1 = new CoordPoint(Coord.FromMm(-1.27), Coord.FromMm(-2.54)),
    Corner2 = new CoordPoint(Coord.FromMm(1.27), Coord.FromMm(2.54)),
    Color = 0x00FF0000,
    FillColor = 0x0000FFFF,
    IsFilled = true
});
await renderer.RenderAsync(schComponent, "sch_output.png", new RenderOptions { Width = 256, Height = 256 });
```

### SVG

```csharp
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Altium.Rendering.Svg;
using OriginalCircuit.Eda.Rendering;

var renderer = new SvgRenderer();

using var ms = new MemoryStream();
await renderer.RenderAsync(component, ms, new RenderOptions { Width = 512, Height = 512 });

// Read the SVG string
ms.Position = 0;
var svgContent = new StreamReader(ms).ReadToEnd();
```

### Boards (PcbDocument)

Both renderers take a whole board. `PcbRenderSettings` chooses the side and the layers; the
board is framed to its outline.

```csharp
var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("Board.PcbDoc");

await new SvgRenderer().RenderAsync(board, "board-top.svg", new RenderOptions { Width = 2000, Height = 1500 });
await new RasterRenderer().RenderAsync(board, "board-bottom.png", new RenderOptions { Width = 2000, Height = 1500 },
    PcbRenderSettings.Bottom);                         // the bottom, seen from below

var copperOnly = new PcbRenderSettings
{
    ViewSide = PcbViewSide.Top,
    LayerFilter = layer => layer is 1 or 74,           // top copper and multi-layer pads only
    ShowMechanical = false,
    ClipToBoardOutline = true,
};
await new RasterRenderer().RenderAsync(board, "top-copper.png", new RenderOptions { Width = 2000, Height = 1500 }, copperOnly);

// Or anything that draws on an IRenderContext, in pixels from the top left:
await new RasterRenderer().RenderAsync(context => context.FillEllipse(50, 50, 20, 20, 0xFFE5484D), "dot.png",
    new RenderOptions { Width = 100, Height = 100 });
```

### Photorealistic Board View

`RenderRealisticAsync` draws the board as fabricated: laminate, copper, solder mask, surface
finish, silkscreen and drills. It doesn't use the Altium editor's layer colours.

```csharp
await new RasterRenderer().RenderRealisticAsync(board, "board-real.png",
    new RenderOptions { Width = 2400, Height = 1800 }, PcbRealisticStyle.BlackEnig);

var style = PcbRealisticStyle.GreenHasl;
style.ViewSide = PcbViewSide.Bottom;
style.Supersample = 2;                                 // anti-aliasing for raster output
await new SvgRenderer().RenderRealisticAsync(board, "board-real-bottom.svg", null, style);
```

Presets: `GreenEnig` (default), `GreenHasl`, `BlackEnig`, `BlueHasl`, `RedHasl`, `WhiteEnig`,
`PurpleEnig`. Every colour, the finish (`Finish`, a `SurfaceFinish`) and each layer's visibility
(`ShowSolderMask`, `ShowSilkscreen`, `ShowSurfaceFinish`, `ShowDrillHoles`) can be set.

### 3D Models (glTF)

`OriginalCircuit.Altium.Rendering.Gltf` exports the board as a glTF 2.0 scene. The scene holds the
layer stack (copper, laminate at its stack-up thickness, solder mask, silkscreen and drills) and
each placed component's 3D body (embedded STEP models are tessellated). Every feature is a named
node that a viewer can toggle. Board cut-outs are cut through it, and so are the slots drawn on a
mechanical layer of the kind `RouteToolPath`, unless `CutRoutedSlots` is false.

```csharp
using OriginalCircuit.Altium.Rendering.Gltf;

await new GltfRenderer().RenderAsync(board, "board.glb");            // binary glTF; ".gltf" writes JSON
await new GltfRenderer().RenderAsync(board, "bare-board.glb", new GltfRenderSettings
{
    IncludeComponents = false,
    CopperFinish = GltfCopperFinish.Hasl,
    ClipToBoardOutline = true,
});
```

### RenderOptions

```csharp
var options = new RenderOptions
{
    Width = 1024,                       // Output width in pixels (default: 1024)
    Height = 768,                       // Output height in pixels (default: 768)
    BackgroundColor = EdaColor.White,   // Background (EdaColor; default: white)
    AutoZoom = true,                    // Auto-fit component to viewport (default: true)
    Scale = 1.0,                        // Scale factor (default: 1.0)
    Format = RasterImageFormat.Png,     // Raster output: Png (default) or Jpeg
    Quality = 100                       // JPEG quality 1-100 (ignored for PNG)
};
```

### CoordTransform

```csharp
using OriginalCircuit.Altium.Rendering;

var transform = new CoordTransform
{
    ScreenWidth = 800,
    ScreenHeight = 600
};

// Auto-zoom to fit bounds
var bounds = component.Bounds;
transform.AutoZoom(bounds);

// Convert world coordinates to screen coordinates
var (sx, sy) = transform.WorldToScreen(Coord.FromMm(0), Coord.FromMm(0));
```

### Layer Colors

```csharp
using OriginalCircuit.Altium.Rendering;

uint color = LayerColors.GetColor(1);        // Top Layer -> ARGB color
int priority = LayerColors.GetDrawPriority(1); // Draw order (higher = drawn later)
```

---

## PCB Fluent Builders

All PCB primitives have a `Create()` static method returning a fluent builder.

### PcbPad

```csharp
// SMD pad
var smd = PcbPad.Create("A1")
    .At(0.5.Mm(), 0.Mm())
    .Size(0.6.Mm(), 0.8.Mm())
    .Shape(PadShape.RoundedRectangle)
    .CornerRadius(50)               // 50% corner radius
    .Rotation(45)                   // Rotation in degrees
    .Smd()                          // Sets Layer=1, HoleSize=0
    .Build();

// Through-hole pad
var th = PcbPad.Create("1")
    .At(0.Mm(), 0.Mm())
    .Size(1.5.Mm(), 1.5.Mm())
    .Shape(PadShape.Round)
    .ThroughHole(0.8.Mm())         // Sets HoleSize, IsPlated=true
    .Layer(74)                      // Multi-layer for through-hole
    .Build();
```

### PcbTrack

```csharp
var track = PcbTrack.Create()
    .From(0.Mm(), 0.Mm())
    .To(2.54.Mm(), 2.54.Mm())
    .Width(0.254.Mm())
    .OnLayer(1)
    .Build();
track.Net = "VCC";                  // or NetIndex = board.GetOrAddNet("VCC")
```

On a board, a primitive's net is its `NetIndex` into `PcbDocument.Nets`; that is what the file
stores. `Net` is the net's name: a board read from a file fills it in, and saving puts a primitive
whose `Net` was set or changed on the net of that name, adding the net if the board has none
(`PcbDocument.ResolveNetNames()` does this on demand). The builders' `.Net(name)` sets it.
`GetOrAddNet(name)` and `GetNetName(index)` convert between the two. Footprint libraries have no nets.

### PcbVia

```csharp
// Through-hole via
var via = PcbVia.Create()
    .At(1.27.Mm(), 1.27.Mm())
    .Diameter(0.5.Mm())
    .HoleSize(0.25.Mm())
    .ThroughHole()                  // StartLayer=1, EndLayer=32
    .Net("GND")
    .Build();

// Blind via
var blind = PcbVia.Create()
    .At(0.Mm(), 0.Mm())
    .Diameter(0.5.Mm())
    .HoleSize(0.25.Mm())
    .Blind(1, 2)                    // Start layer, end layer
    .Tented()
    .Build();
```

### PcbArc

```csharp
var arc = PcbArc.Create()
    .Center(0.Mm(), 0.Mm())         // or .At(x, y)
    .Radius(1.27.Mm())
    .FullCircle()                   // StartAngle=0, EndAngle=360
    .Width(0.254.Mm())
    .Layer(33)                      // Top Overlay; .OnLayer() also works
    .Build();

// Partial arc
var partial = PcbArc.Create()
    .Center(0.Mm(), 0.Mm())
    .Radius(1.Mm())
    .Angles(0, 180)                 // Start angle, end angle
    .Width(0.254.Mm())
    .Build();
```

### PcbText

```csharp
var text = PcbText.Create(".Designator")
    .At(0.Mm(), 2.Mm())
    .Height(1.Mm())
    .StrokeWidth(0.15.Mm())
    .Rotation(90)
    .Layer(33)
    .Build();

// TrueType font text
var ttText = PcbText.Create("Hello")
    .At(0.Mm(), 0.Mm())
    .Height(1.Mm())
    .TrueType("Arial")
    .Mirrored(false)
    .Build();
```

### PcbFill

```csharp
var fill = PcbFill.Create()
    .From(0.Mm(), 0.Mm())
    .To(2.54.Mm(), 1.27.Mm())
    .OnLayer(1)
    .Rotation(45)
    .Build();
```

### PcbRegion

```csharp
var region = PcbRegion.Create()
    .AddPoint(0.Mm(), 0.Mm())
    .AddPoint(2.54.Mm(), 0.Mm())
    .AddPoint(2.54.Mm(), 1.27.Mm())
    .AddPoint(0.Mm(), 1.27.Mm())
    .OnLayer(1)
    .Net("GND")
    .Build();
```

### PcbComponentBody

```csharp
var body = PcbComponentBody.Create()
    .AddPoint(0.Mm(), 0.Mm())
    .AddPoint(2.Mm(), 0.Mm())
    .AddPoint(2.Mm(), 1.Mm())
    .AddPoint(0.Mm(), 1.Mm())
    .StandoffHeight(0.Mm())
    .OverallHeight(1.Mm())
    .ModelId("model-id")  // links the body to an embedded PcbModel by its GUID
    .Build();
```

### PcbComponent

```csharp
var component = PcbComponent.Create("R0402")
    .WithDescription("0402 Resistor Footprint")
    .WithHeight(0.35.Mm())
    .AddPad(pad => pad
        .At(-0.5.Mm(), 0.Mm())
        .Size(0.5.Mm(), 0.6.Mm())
        .Shape(PadShape.RoundedRectangle)
        .Smd())
    .AddPad(pad => pad
        .At(0.5.Mm(), 0.Mm())
        .Size(0.5.Mm(), 0.6.Mm())
        .Shape(PadShape.RoundedRectangle)
        .Smd())
    .AddText(".Designator", text => text
        .At(0.Mm(), 0.8.Mm())
        .Height(0.6.Mm()))
    .Build();

// Implicit conversion also works (Build() is optional in assignment)
PcbComponent comp = PcbComponent.Create("TEST").WithDescription("Test");
```

---

## Schematic Fluent Builders

### SchPin

A pin's `Location` is the end that meets the symbol's body. The pin runs `Length` in its
`Orientation`, away from the body, and wires connect at that far end. A pin on the left of a
body points `Left`:

```csharp
var pin = SchPin.Create("1")
    .WithName("INPUT")
    .At(Coord.FromMm(-2.54), Coord.FromMm(0))   // the body's left edge
    .Length(Coord.FromMm(5.08))
    .Orient(PinOrientation.Left)                 // wires connect at x = -7.62 mm
    .Electrical(PinElectricalType.Input)
    .Build();
```

### SchWire

```csharp
var wire = SchWire.Create()
    .From(Coord.FromMm(0), Coord.FromMm(0))
    .To(Coord.FromMm(7.62), Coord.FromMm(0))
    .AddPoint(Coord.FromMm(7.62), Coord.FromMm(5.08))  // Multi-segment
    .Color(128)
    .Build();
```

### SchPolyline

```csharp
var polyline = SchPolyline.Create()
    .LineWidth(1)
    .Color(128)
    .From(Coord.FromMm(-2.54), Coord.FromMm(-3.81))
    .To(Coord.FromMm(-2.54), Coord.FromMm(3.81))
    .To(Coord.FromMm(5.08), Coord.FromMm(0))
    .To(Coord.FromMm(-2.54), Coord.FromMm(-3.81))
    .Build();
```

### SchPolygon

```csharp
var polygon = SchPolygon.Create()
    .AddVertex(Coord.FromMm(0), Coord.FromMm(0))
    .AddVertex(Coord.FromMm(2.54), Coord.FromMm(0))
    .AddVertex(Coord.FromMm(1.27), Coord.FromMm(2.54))
    .Color(128)
    .Filled(true)
    .FillColor(0x00FF00)
    .Build();
```

### SchBezier

```csharp
var bezier = SchBezier.Create()
    .AddPoint(Coord.FromMm(0), Coord.FromMm(0))
    .AddPoint(Coord.FromMm(1.27), Coord.FromMm(2.54))
    .AddPoint(Coord.FromMm(2.54), Coord.FromMm(2.54))
    .AddPoint(Coord.FromMm(3.81), Coord.FromMm(0))
    .Color(128)
    .Build();
```

### SchComponent (builder)

```csharp
var comp = SchComponent.Create("RESISTOR")
    .WithDescription("Generic Resistor")
    .WithDesignatorPrefix("R")
    .WithPartCount(1)
    .AddRectangle(rect => rect
        .From(Coord.FromMm(-1.27), Coord.FromMm(-2.54))
        .To(Coord.FromMm(1.27), Coord.FromMm(2.54))
        .LineWidth(SchLineWidth.Small))
    .AddPin(pin => pin
        .WithName("A")
        .At(Coord.FromMm(-1.27), Coord.FromMm(0))
        .Length(Coord.FromMm(2.54))
        .Orient(PinOrientation.Left))
    .Build();

// Note: the lambda-based AddPin does not support setting the designator.
// To set pin designators, use the standalone builder and add directly:
comp.AddPin(SchPin.Create("1")
    .WithName("A")
    .At(Coord.FromMm(-1.27), Coord.FromMm(0))
    .Length(Coord.FromMm(2.54))
    .Orient(PinOrientation.Left)
    .Electrical(PinElectricalType.Passive)
    .Build());
```

---

## Error Handling

### Exception Hierarchy

```
AltiumFileException                     (base, has FilePath)
  ├── AltiumCorruptFileException        (adds StreamName)
  │     └── AltiumAsciiFileException    (a document saved in Altium's ASCII text format)
  └── AltiumUnsupportedFeatureException (adds RecordType)
```

### Diagnostics

Non-fatal issues are collected in the `Diagnostics` property instead of throwing:

```csharp
var lib = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("parts.PcbLib");

foreach (var diag in lib.Diagnostics)
{
    // diag.Severity: Info, Warning, Error
    // diag.Message: human-readable description
    // diag.StreamName: which stream in the compound file
    // diag.RecordIndex: which record number
    Console.WriteLine($"[{diag.Severity}] {diag.Message}");
}
```

### Handling Corrupt Files

```csharp
try
{
    var lib = await AltiumLibrary.OpenPcbLibAsync("corrupt.PcbLib");
}
catch (AltiumAsciiFileException ex)
{
    Console.WriteLine($"{ex.FilePath} is an ASCII document; save it in Altium as binary.");
}
catch (AltiumCorruptFileException ex)
{
    Console.WriteLine($"Corrupt file: {ex.FilePath}");
    Console.WriteLine($"Stream: {ex.StreamName}");
    Console.WriteLine($"Details: {ex.Message}");
}
```

---

## Complete Type Reference

### PCB Primitive Types

| Type | Key Properties | Builder |
|------|---------------|---------|
| `PcbPad` | `Designator`, `Location`, `SizeTop`, `SizeBottom`, `HoleSize`, `ShapeTop`, `ShapeBottom`, `Layer`, `Rotation`, `IsPlated`, `CornerRadiusPercentage` | `PcbPad.Create(designator)` |
| `PcbTrack` | `Start`, `End`, `Width`, `Layer`, `Net` | `PcbTrack.Create()` |
| `PcbVia` | `Location`, `Diameter`, `HoleSize`, `StartLayer`, `EndLayer`, `Net`, `IsTented` | `PcbVia.Create()` |
| `PcbArc` | `Center`, `Radius`, `StartAngle`, `EndAngle`, `Width`, `Layer` | `PcbArc.Create()` |
| `PcbText` | `Text`, `Location`, `Height`, `StrokeWidth`, `Rotation`, `Layer`, `FontName`, `Justification`, `Bounds`, `ShownTextOn(part)` (`.Designator`/`.Comment` as the part shows them) | `PcbText.Create(text)` |
| `PcbStrokeFontMetrics` | `Advance(ch, font)`, `MeasureWidth(text, font)`, `MeasureInk(text, font)`, `LineSpacing` (all in text heights) | static |
| `PcbFill` | `Corner1`, `Corner2`, `Layer`, `Rotation` | `PcbFill.Create()` |
| `PcbRegion` | `Outline` (vertices), `Layer` | `PcbRegion.Create()` |
| `PcbComponentBody` | `Outline` (vertices), `Layer` | `PcbComponentBody.Create()` |

### PCB Document Types

| Type | Key Properties |
|------|---------------|
| `PcbNet` | `Name` |
| `PcbPolygon` | `Layer`, `Net`, `Name`, `PolygonType`, `Vertices` (via `AddVertex()`) |
| `PcbRule` | `Name`, `RuleKind`, `Enabled`, `Priority`, `Comment`, `UniqueId`, `Scope1Expression`, `Scope2Expression`, `Parameters` |
| `PcbObjectClass` | `Name`, `Kind`, `Members`, `Parameters` |
| `PcbComponentParameter` | `Name`, `Value`, `IsImported` (from `GetComponentParameters`) |
| `PcbDifferentialPair` | `Name`, `PositiveNetName`, `NegativeNetName` |
| `PcbRoom` | `Name`, `UniqueId`, `Parameters` |
| `PcbEmbeddedBoard` | `DocumentPath`, `Layer`, `Rotation`, `ColCount`, `RowCount`, `ColSpacing`, `RowSpacing` |
| `PcbModel` | `Id`, `Name`, `IsEmbedded`, `StepData`, `RotationX/Y/Z`, `Dz` |

### Schematic Primitive Types

| Type | Key Properties | Builder |
|------|---------------|---------|
| `SchPin` | `Designator`, `Name`, `Location`, `Length`, `Orientation`, `ElectricalType`, `ShowName`, `ShowDesignator` | `SchPin.Create(designator)` |
| `SchWire` | `Vertices`, `Color`, `LineWidth`, `LineStyle` | `SchWire.Create()` |
| `SchLine` | `Start`, `End`, `Color`, `Width` (`SchLineWidth`) | `SchLine.Create()` |
| `SchRectangle` | `Corner1`, `Corner2`, `Color`, `FillColor`, `IsFilled`, `LineWidth` (`SchLineWidth`) | `SchRectangle.Create()` |
| `SchLabel` | `Text`, `Location`, `Color`, `FontId` | `SchLabel.Create(text)` |
| `SchArc` | `Center`, `Radius`, `StartAngle`, `EndAngle`, `Color`, `LineWidth` | `SchArc.Create()` |
| `SchEllipse` | `Center`, `RadiusX`, `RadiusY`, `Color`, `FillColor`, `IsFilled` | `SchEllipse.Create()` |
| `SchEllipticalArc` | `Center`, `PrimaryRadius`, `SecondaryRadius`, `StartAngle`, `EndAngle`, `LineWidth` (`SchLineWidth`) | `SchEllipticalArc.Create()` |
| `SchPolyline` | `Vertices`, `Color`, `LineWidth` | `SchPolyline.Create()` |
| `SchPolygon` | `Vertices`, `Color`, `FillColor`, `IsFilled` | `SchPolygon.Create()` |
| `SchBezier` | `ControlPoints`, `Color`, `LineWidth` | `SchBezier.Create()` |
| `SchRoundedRectangle` | `Corner1`, `Corner2`, `CornerRadiusX`, `CornerRadiusY`, `Color`, `FillColor` | `SchRoundedRectangle.Create()` |
| `SchPie` | `Center`, `Radius`, `StartAngle`, `EndAngle`, `Color`, `FillColor` | `SchPie.Create()` |
| `SchNetLabel` | `Text`, `Location`, `Color`, `FontId`, `Orientation` | `SchNetLabel.Create(text)` |
| `SchJunction` | `Location`, `Color`, `Size` | `SchJunction.Create()` |
| `SchParameter` | `Name`, `Value`, `Location`, `Color`, `FontId`, `IsVisible` | `SchParameter.Create(name)` |
| `SchTextFrame` | `Corner1`, `Corner2`, `Text`, `FontId`, `ShowBorder`, `IsFilled` | `SchTextFrame.Create(text)` |
| `SchImage` | `Corner1`, `Corner2`, `ImageData`, `Filename`, `EmbedImage`, `KeepAspect`, `Orientation` | `SchImage.Create()` |
| `SchPowerObject` | `Text`, `Location`, `Style`, `Color`, `ShowNetName` | `SchPowerObject.Create(netName)` |
| `SchPort` | `Name`, `Location`, `IoType`, `Style`, `Width`, `Height` | Direct construction |
| `SchSheetSymbol` | `Location`, `XSize`, `YSize`, `FileName`, `SheetName`, `Entries` | Direct construction |
| `SchSheetEntry` | `Name`, `IoType`, `Side`, `DistanceFromTop` | Direct construction |
| `SchBus` | `Vertices`, `Color`, `LineWidth` (via `AddVertex()`) | Direct construction |
| `SchBusEntry` | `Location`, `Corner`, `Color` | Direct construction |
| `SchBlanket` | `Vertices`, `Color` (via `AddVertex()`) | Direct construction |
| `SchNoErc` | `Location`, `IsActive`, `Color` | Direct construction |

### Enums

**PCB:**
| Enum | Values |
|------|--------|
| `PadShape` | `Round=1`, `Rectangular=2`, `Octagonal=3`, `RoundedRectangle=9` |
| `PadHoleType` | `Round=0`, `Square=1`, `Slot=2` |
| `PcbTextKind` | `Stroke=0`, `TrueType=1`, `BarCode=2` |
| `TextJustification` | `BottomLeft(0)` through `TopRight(8)` (3x3 grid) |

**Schematic:**
| Enum | Values |
|------|--------|
| `PinOrientation` | `Right=0`, `Up=1`, `Left=2`, `Down=3` |
| `PinElectricalType` | `Input=0`, `InputOutput=1`, `Output=2`, `OpenCollector=3`, `Passive=4`, `HiZ=5`, `OpenEmitter=6`, `Power=7` |
| `PowerPortStyle` | `Circle=0`, `Arrow=1`, `Bar=2`, `Wave=3`, `PowerGround=4`, `SignalGround=5`, `Earth=6`, `GostArrow=7`, `GostPowerGround=8`, `GostEarth=9`, `GostBar=10` |
| `SchLineStyle` | `Solid=0`, `Dashed=1`, `Dotted=2` |
| `SchLineWidth` | `Smallest=0` (hairline), `Small=1` (10 mil, also the width pins are drawn at), `Medium=2` (30 mil), `Large=3` (50 mil); `ToCoord()` gives the drawn width. The other primitives' `int LineWidth` holds the same index |

---

## Layer ID Reference

Altium layer IDs used in the `Layer` property:

| ID | Name | Description |
|----|------|-------------|
| 1 | Top Layer | Top copper |
| 2-31 | Mid-Layer 1-30 | Internal signal layers |
| 32 | Bottom Layer | Bottom copper |
| 33 | Top Overlay | Top silkscreen |
| 34 | Bottom Overlay | Bottom silkscreen |
| 35 | Top Paste | Top solder paste |
| 36 | Bottom Paste | Bottom solder paste |
| 37 | Top Solder | Top solder mask |
| 38 | Bottom Solder | Bottom solder mask |
| 39-54 | Internal Plane 1-16 | Internal planes |
| 55 | Drill Guide | Drill guide |
| 56 | Keep-Out Layer | Keep-out |
| 57-72 | Mechanical 1-16 | Mechanical layers |
| 73 | Drill Drawing | Drill drawing |
| 74 | Multi-Layer | Through-hole pads and vias |
| 0x01020011-0x01020020 | Mechanical 17-32 | Mechanical layers with no one-byte id (`PcbMechanicalLayer.LayerIdOf(n)`) |

---

## Saving Files

### High-Level API (SaveAsync)

All model types support `SaveAsync`:

```csharp
// Save to file path
await library.SaveAsync("output.PcbLib");

// Save to stream
using var ms = new MemoryStream();
await library.SaveAsync(ms);

// With cancellation (an existing file is overwritten)
await library.SaveAsync("output.PcbLib", cancellationToken: token);
```

### Low-Level Writers

Writers have both synchronous `Write()` and asynchronous `WriteAsync()` methods.
Note: writers take **concrete types** (e.g. `PcbLibrary`), not interfaces.

```csharp
using OriginalCircuit.Altium.Serialization.Writers;

// Synchronous
using var stream = File.Create("output.PcbLib");
new PcbLibWriter().Write(pcbLibrary, stream);

// Async
await new PcbLibWriter().WriteAsync(pcbLibrary, stream);

// All writer types (sync shown, async variants also available):
new PcbLibWriter().Write(pcbLibrary, stream);       // PcbLibrary
new SchLibWriter().Write(schLibrary, stream);       // SchLibrary
new SchDocWriter().Write(schDocument, stream);      // SchDocument
new PcbDocWriter().Write(pcbDocument, stream);      // PcbDocument
```

### Factory Methods

```csharp
var pcbLib = AltiumLibrary.CreatePcbLib();     // Empty IPcbLibrary
var schLib = AltiumLibrary.CreateSchLib();      // Empty ISchLibrary
var schDoc = AltiumLibrary.CreateSchDoc();      // Empty ISchDocument
var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync("Company A3.SchDot"); // SchDocument from a template
var pcbDoc = AltiumLibrary.CreatePcbDoc();      // Empty IPcbDocument
```

---

## 3D Models

PcbLib files can contain embedded STEP 3D models:

```csharp
var library = new PcbLibrary();

// Add a component
library.Add(PcbComponent.Create("SOT23").Build());

// Add an embedded 3D model
library.Models.Add(new PcbModel
{
    Id = "3D-MODEL-001",
    Name = "SOT23.step",
    IsEmbedded = true,
    ModelSource = "Undefined",         // Default for embedded models
    RotationX = 0, RotationY = 0, RotationZ = 90.0,
    Dz = 50,
    StepData = "ISO-10303-21;\nHEADER;\n..."  // STEP file content
});
```

---

## Complete Working Examples

The [`examples/`](examples/) directory holds runnable projects, all built by CI; the
[guides index](guides/README.md) lists them by topic. They include `CreateFiles`, `LoadFiles`,
`ModifyFiles`, `RenderFiles`, `BuildFootprintGenerator`, `BuildMultiPartComponent` (building a
multi-part symbol and placing its parts), `ExtractBom`, `GeneratePickAndPlace`, `InspectBoard`,
`InspectProject`, `NetReport`, `SchematicNetlist`, `WalkHierarchy`, `DiffLibraries`,
`ValidateLibrary`, `LibraryCatalog`, `RenderBoard`, `ExportBoardGltf`, and the `BoardViewer` and
`Board3DViewer` web apps.

```bash
dotnet run --project examples/CreateFiles
```

For task-by-task recipes aimed at AI agents, see the [agent guides](guides/agents/README.md).
