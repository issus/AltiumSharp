# Projects, hierarchy and netlists

How to open an Altium project (`.PrjPcb`) and work across its sheets: list and open its
documents, read variants and parameters, compile the sheet hierarchy into physical components
(multi-channel designators, multi-part components), and build the netlist to find the pins on a
net and the pins on no net. Schematic connectivity is computed from the drawing; nothing is
stored in the files.

## Open a project and list its documents

A `.PrjPcb` is a text file listing the design's documents. `Kind` tells them apart.

```csharp
using OriginalCircuit.Altium.Models.Project;

var project = await AltiumLibrary.OpenProjectAsync("Board.PrjPcb");
Console.WriteLine($"{project.Name}: {project.Documents.Count} documents");
foreach (var document in project.Documents)
    Console.WriteLine($"{document.Kind}: {document.DocumentPath}");
```

- `Kind` is a `ProjectDocumentKind`: `Schematic`, `Pcb`, `SchematicLibrary`, `PcbLibrary`, and others.
  `project.SchematicDocuments` and `project.PcbDocuments` filter by it.
- `DocumentPath` is as written in the project, relative to the project's folder.
  `project.ResolveDocumentPath(document)` gives the full path.
- The sibling `.PrjPcbStructure` file, when present, is loaded into `project.Structure`.
- Projects from a stream: `OpenProjectAsync(stream, structureStreamOrNull)`, then supply the
  sheets through a callback (see the [API reference](../../API-REFERENCE.md#compiling-the-sheet-hierarchy)).

## Open the project's documents

The project opens its documents with the usual readers, resolving their paths from the project's
folder.

```csharp
foreach (var document in project.SchematicDocuments)
{
    var sheet = (SchDocument)await project.OpenSchematicAsync(document);
    Console.WriteLine($"{document.FileName}: {sheet.Components.Count} components");
}
var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());
```

`OpenSchematicAsync` throws `FileNotFoundException` when the file is missing. Check
`File.Exists(project.ResolveDocumentPath(document))` first when the project may be incomplete.

## Read variants and project parameters

Variants list the components that are not fitted or replaced, and parameter changes per
component. Project parameters are the last place a `=Name` reference is looked up.

```csharp
foreach (var variant in project.Variants)
{
    Console.WriteLine($"Variant {variant.Description}");
    foreach (var variation in variant.Variations)
        Console.WriteLine($"  {variation.Designator}: {variation.Kind} {variation.AlternatePart}");
    foreach (var change in variant.ParameterVariations)
        Console.WriteLine($"  {change.Designator}.{change.ParameterName} = {change.VariantValue}");
}
foreach (var parameter in project.Parameters)
    Console.WriteLine($"{parameter.Name} = {parameter.Value}");
```

- `variation.Kind` is `VariationKind.NotFitted` or `VariationKind.Alternate`. `UniqueId` is the
  component's instance path, which `hierarchy.FindComponentByUniqueIdPath` resolves, also in
  repeated sheets.
- Variants are read, not applied: nothing in the library leaves out a not-fitted part for you (see
  [Build a project BOM](#build-a-project-bom)).
- `project.Configurations`, `project.OutputGroups` and `project.Design` (the `[Design]` settings)
  are read the same way.

## Compile the sheet hierarchy

`ProjectHierarchy.LoadAsync` reads the project's schematic sheets from disk and compiles them as
Altium does: one sheet instance per sheet-symbol use and per channel of a repeated sheet.

```csharp
var hierarchy = await ProjectHierarchy.LoadAsync(project);
foreach (var instance in hierarchy.Sheets)
    Console.WriteLine($"{new string(' ', instance.Depth * 2)}{instance.FileName} [{instance.HierarchicalPath}] room {instance.RoomName}, {instance.Parts.Count} parts");
foreach (var diagnostic in hierarchy.Diagnostics)
    Console.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");
```

- A sheet used by two sheet symbols (or a `Repeat(...)` symbol) appears once per use, with
  `IsMultiChannel` set and its own `RoomName` (`SPI_SHIFT`, `CH3`).
- `hierarchy.MissingDocuments` lists sheets that could not be found; they are also diagnostics.
- With no `.PrjPcbStructure` file the top sheets are those no sheet symbol uses (reported as the
  `StructureFileMissing` info diagnostic).
- `ProjectHierarchy.Build(project, sheets)` compiles sheets already open; `project` may be `null`.

## List components with their physical designators

`hierarchy.Components` are the design's components as the BOM and the board see them: one per
physical designator, with the parts of a multi-part component merged.

```csharp
foreach (var component in hierarchy.Components.Where(c => c.IsInBom))
    Console.WriteLine($"{component.Designator} (drawn as {component.LogicalDesignator}) on {component.Sheet.FileName}: {component.Comment}, {component.Parts.Count} part(s)");

var shifter = hierarchy.FindComponent("IC5_SPI_SHIFT");
var partNumber = shifter?.GetParameterValue("Part Number");
```

| Member | Meaning |
|--------|---------|
| `Designator` | Physical designator: `IC5_SPI_SHIFT` in a repeated sheet, else as drawn |
| `LogicalDesignator` | As drawn on the sheet: `IC5` |
| `Comment`, `GetParameterValue(name)` | Resolved against the component, its sheet and the project |
| `Parts` | Each placed part (`PhysicalComponentPart`: `PartId`, `Sheet`, `Component`) |
| `Component` | The first part's `SchComponent` |
| `IsInBom`, `ComponentType` | Whether a BOM lists it |

The physical designator follows `hierarchy.DesignatorFormat`, Altium's default being
`$Component_$RoomName`.

## Build a project BOM

Group the physical components, leaving out those the chosen variant does not fit. Variations
name their component by instance path.

```csharp
var notFitted = (project.Variants.FirstOrDefault()?.Variations ?? [])
    .Where(v => v.Kind == VariationKind.NotFitted && v.UniqueId is not null)
    .Select(v => hierarchy.FindComponentByUniqueIdPath(v.UniqueId!))
    .ToHashSet();

var projectBom = hierarchy.Components.Where(c => c.IsInBom && !notFitted.Contains(c))
    .GroupBy(c => c.Comment ?? "")
    .Select(g => (Comment: g.Key, Quantity: g.Count(), Designators: string.Join(", ", g.Select(c => c.Designator))))
    .ToList();
```

Add the footprint to the key as in [schematic review](schematic-review.md#build-a-bom-grouped-by-comment-and-footprint),
using `c.Component.Implementations`.

## Match board components to schematic components

A board component's `SourceUniqueId` is the instance path of the schematic component it came
from, which tells the channels of a repeated sheet apart.

```csharp
foreach (var placed in board.Components.Cast<PcbComponent>().Where(c => c.SourceUniqueId is not null))
{
    var source = hierarchy.FindComponentByUniqueIdPath(placed.SourceUniqueId!);
    Console.WriteLine($"{placed.SourceDesignator} in {placed.SourceHierarchicalPath} is {source?.Designator ?? "not in the schematics"}");
}
```

## Build the netlist

`ProjectNetlistBuilder` joins pins into nets on each sheet instance and across the hierarchy
(ports to sheet entries, power ports by name, net labels by the project's net-identifier scope).

```csharp
using OriginalCircuit.Altium.Connectivity;

var netlist = ProjectNetlistBuilder.Build(hierarchy);
Console.WriteLine($"{netlist.Nets.Count} nets, scope {netlist.Scope}");
foreach (var net in netlist.Nets)
    Console.WriteLine($"{net.Name} [{net.Scope}]: {string.Join(" ", net.Pins.Select(p => p.Key))}");
```

- `await ProjectNetlistBuilder.BuildAsync(project)` loads the hierarchy itself; use `Build(hierarchy)`
  when you also need the hierarchy, so both share the same objects.
- `net.Scope` is how the net got its name: `Power`, `LocalSheet`, `CrossSheetPort`, `GlobalLabel`,
  `Harness` or `Auto`. An `Auto` net has no label or port and is named as Altium names it
  (`NetIC1_2`); `IsNamedExplicitly` is false for it.
- One sheet without a project: `SchematicNetlistBuilder.Build(sheet)` returns the same kind of
  nets (see [schematic review](schematic-review.md#check-power-ports-and-net-labels)).
- `netlist.Scope` is the project's Net Identifier Scope, read from `HierarchyMode` in the project
  file: `Flat`, `Hierarchical` (also what `Automatic` becomes when there are sheet symbols),
  `Global` or `StrictHierarchical`. `NetlistOptions` can override it (`Scope`, `ScopeIsExplicit`),
  and sets bus expansion and harness resolution.

## Find the pins on a net, and the net of a pin

Select nets by name with `Where`, not `First`: several nets can share a name (see the notes).

```csharp
var gndPins = netlist.Nets.Where(n => n.Name == "GND").SelectMany(n => n.Pins).ToList();
foreach (var pin in gndPins)
    Console.WriteLine($"{pin.Key} {pin.PinName} {pin.ElectricalType}");

var dacOutput = netlist.NetForPin("IC1", "2");
```

- `NetPin` has `ComponentDesignator`, `PinDesignator`, `PinName`, `ElectricalType`, `Location`,
  `Component` and `Pin` (the `SchComponent` and `SchPin`), and `SheetInstanceId`.
- **Power ports** join by name across the whole design, channels of repeated sheets included, as
  Altium does. Under `StrictHierarchical` a power port belongs to its own sheet instance (each
  channel apart) and leaves it only through ports and sheet entries, so a name can then cover
  several nets. Hidden pins' nets are global under every scope.
- A net label in a repeated sheet also gives one net per channel, under the same name. Altium adds
  the room name to tell them apart (`MISO_3V3_SPI_SHIFT`); the library does not.

## Use physical designators for pins in repeated sheets

`NetPin.ComponentDesignator` is the designator **as drawn**, so `IC5.5` can be in either channel.
`SheetInstanceId` is the index of the pin's sheet in `hierarchy.Sheets`, which leads to the
physical designator. `NetForPin(sheetInstanceId, designator, pin)` looks up a pin in one channel.

```csharp
string PhysicalKey(NetPin pin) =>
    (hierarchy.Sheets[pin.SheetInstanceId].Parts.FirstOrDefault(p => p.Component == pin.Component)?.PhysicalDesignator
     ?? pin.ComponentDesignator) + "." + pin.PinDesignator;

foreach (var pin in netlist.Nets.SelectMany(n => n.Pins).Where(p => hierarchy.Sheets[p.SheetInstanceId].IsMultiChannel))
    Console.WriteLine(PhysicalKey(pin));
```

This needs the netlist built from the same `hierarchy` (`ProjectNetlistBuilder.Build(hierarchy)`).

## Find unconnected pins and single-pin nets

```csharp
var unconnected = netlist.UnconnectedPins.Select(p => $"{PhysicalKey(p)} {p.PinName}").ToList();
var singlePinNets = netlist.Nets.Where(n => n.Pins.Count == 1).Select(n => $"{n.Name}: {PhysicalKey(n.Pins[0])}").ToList();
```

- `UnconnectedPins` are pins touching nothing. A pin with only a net label or a wire stub is a
  single-pin net instead.
- No ERC markers are not considered: filter them out by location
  (see [schematic review](schematic-review.md#check-power-ports-and-net-labels)).

## Create a project file

```csharp
var newProject = AltiumLibrary.CreateProject();
newProject.AddDocument("Sheet1.SchDoc");
newProject.AddDocument("Board.PcbDoc");
await newProject.SaveAsync("New.PrjPcb");
```

Document paths are relative to the project file. Saving keeps every section of a loaded project,
so an opened project can be edited and saved back.

## Limits

- **No ERC and no board comparison.** The netlist is not checked against pin types, and there is no
  schematic-to-board comparison (ECO); compare `netlist` with the board's `Nets` and pad
  `NetIndex` yourself.
- **Logical designators on pins.** `NetPin` has no physical designator; map it as above.
- **Repeated sheets.** Channel nets keep the drawn name (see [the pins on a net](#find-the-pins-on-a-net-and-the-net-of-a-pin)).
- **Variants are not applied** to the hierarchy, the netlist or a BOM.
- **Output jobs** (`OutputGroups`) are read, not run.
- **Only the files given.** Sheets come from disk next to the project (or from your callback);
  Altium's device sheets and vault documents are not fetched (they appear in `MissingDocuments`).

[Back to the index](README.md)
