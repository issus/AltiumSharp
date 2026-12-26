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
- `hierarchy.ApplyVariant(variant)` applies one to the compiled design (see
  [Build a project BOM](#build-a-project-bom)).
- `project.Configurations`, `project.OutputGroups` and `project.Design` (the `[Design]` settings)
  are read the same way.

## Create a variant

`AddVariant` adds a variant that fits everything. Take the parts from the compiled hierarchy, so
that each is named by its designator on the board and its instance path, as Altium names it.

```csharp
var project = await AltiumLibrary.OpenProjectAsync("Board.PrjPcb");
var hierarchy = await ProjectHierarchy.LoadAsync(project);

var lite = project.AddVariant("Lite");
lite.SetNotFitted(hierarchy.FindComponent("IC5_LDAC_SHIFT")!);         // one channel's part, not the other's
lite.SetParameter(hierarchy.FindComponent("R1")!, "Value", "4.7 kOhms");

var other = new ProjectAlternatePart
{
    LibraryIdentifier = @"C:\Libraries\Parts.DbLib/Capacitors",         // a database library's path and table
    SourceLibraryName = "Parts.DbLib",
    DatabaseTableName = "Capacitors",
    DesignItemId = "GRM188R61E106KA73D",                               // the part's key in the table
    Footprint = "CAP 0603_1608",
};
other.Parameters.Add(new("Value", "10uF"));
lite.SetAlternate(hierarchy.FindComponent("C1")!, other);

project.Design.CurrentVariant = lite.Description;                      // the one Altium shows
await project.SaveAsync("Board-variants.PrjPcb");
```

- **`SetNotFitted`, `SetAlternate` and `SetFitted`** replace what the variant did with the part
  before. `SetFitted` puts it back as designed, parameter changes included.
- **`SetParameter`** changes one value; `null` takes the change out. `Comment` changes the comment.
- **Database parts.** `ProjectAlternatePart.FromDatabase(part)` fills in the alternate from a
  `DbLibComponent` (see [database libraries](database-libraries.md)), all its parameters included.
- **`project.RemoveVariant(variant)`** removes one, and the references configurations and outputs
  make to it.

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

Apply a variant, then group the components it fits by their comment in that variant.

```csharp
var variant = hierarchy.ApplyVariant("No coax");             // or ApplyVariant(project.Variants[0])

var projectBom = variant.FittedComponents.Where(c => c.IsInBom)
    .GroupBy(c => variant.GetComment(c) ?? "")
    .Select(g => (Comment: g.Key, Quantity: g.Count(), Designators: string.Join(", ", g.Select(c => c.Designator))))
    .ToList();
```

- `variant.IsFitted(c)`, `variant.GetVariation(c)` (its `Kind` and `AlternatePart`, or `null`
  when the part is as designed) and `variant.GetParameterValue(c, name)`, which gives the
  variant's value for a changed parameter.
- A variation finds its component by instance path, so each channel of a repeated sheet can be
  varied apart, and by designator when the path matches nothing. A parameter change finds it by
  physical designator. `UnmatchedVariations` and `UnmatchedParameterVariations` list the rest.
- With no variant, use `hierarchy.Components` and `c.Comment`.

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

To list every difference between the board and the schematics, and update the board, use
[`PcbUpdate`](schematic-to-board.md#read-the-changes).

## Build the netlist

`ProjectNetlistBuilder` joins pins into nets on each sheet instance and across the hierarchy
(ports to sheet entries, power ports by name, net labels by the project's net-identifier scope, and a
net label to the power port of its name on its sheet).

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
  `Component` and `Pin` (the `SchComponent` and `SchPin`), `SheetInstanceId`, and the board names
  `PhysicalDesignator` and `PhysicalKey` (next section).
- **Power ports** join by name across the whole design, channels of repeated sheets included, as
  Altium does. Under `StrictHierarchical` a power port belongs to its own sheet instance (each
  channel apart) and leaves it only through ports and sheet entries, so a name can then cover
  several nets. Hidden pins' nets are global under every scope.
- A net label in a repeated sheet also gives one net per channel, under the same name.
  `net.PhysicalName` is the name on the board, with the room name added as Altium adds it
  (`MISO_3V3_SPI_SHIFT`); see the next section.
- **Buses** are followed through ports and sheet entries, labelled or not. Two ends that name the
  members differently join in order: the bus `ADR[0..2]` on the sheet entry `A[4..6]` makes `ADR0`
  the `A4` below. Ends that share member names join by name.
- **Harnesses** are followed the same way, whatever each sheet calls them: port `SPI1` of type `SPI`
  reaches a connector on the parent that only says `SPI`. Their entries join by name. The type alone
  joins nothing, so two `SPI` harnesses stay apart.
- A `Repeat(CS)` sheet entry on a `Repeat(...)` sheet symbol joins each channel's port `CS` to one
  member of the bus it is wired to on the parent, the first channel to the first member. Draw a
  **wire** from the entry to the bus and label it with the bus's name without its range: `CLKA` for
  the bus `CLKA[0..3]`. The label is enough if the wire doesn't reach the bus.
- **A bus drawn directly onto a `Repeat(CS)` entry connects nothing**, in Altium or here: every
  channel's net is open. `netlist.Diagnostics` has an error for it (`BusOnRepeatSheetEntry`), and a
  warning for a `Repeat` entry with nothing on it (`UnconnectedRepeatSheetEntry`).

## Use physical designators for pins in repeated sheets

`NetPin.ComponentDesignator` and `Key` are **as drawn**, so `IC5.5` can be in either channel.
`PhysicalDesignator` and `PhysicalKey` are the names on the board (`IC5_SPI_SHIFT.5`), and
`net.PhysicalName` is the net's name on the board.

```csharp
foreach (var pin in netlist.Nets.SelectMany(n => n.Pins).Where(p => hierarchy.Sheets[p.SheetInstanceId].IsMultiChannel))
    Console.WriteLine($"{pin.Key} is {pin.PhysicalKey}");
foreach (var net in netlist.Nets.Where(n => n.PhysicalName != n.Name))
    Console.WriteLine($"{net.Name} is {net.PhysicalName} on the board");
```

- `PhysicalName` follows the project's net-naming options, read from the `.PrjPcb` as Altium
  stores them (Project Options » Options):
  - **Which object names the net.** A net label or harness member (`ADC.ADC_CLK`) names it first,
    then a power port, then a port or sheet entry, if ports or sheet entries may name nets
    (`AllowPortNetNames`, `AllowSheetEntryNetNames`).
  - **Priority options.** `PowerPortNamesTakePriority` puts power ports first.
    `NameNetsHierarchically` makes the name on the highest sheet win.
  - **Repeated sheets.** A name from a repeated sheet takes the room name (`MISO_3V3_SPI_SHIFT`).
  - **Sheet numbers.** With `AppendSheetNumberToLocalNets`, a name from a sheet the net doesn't
    leave takes the sheet's `SheetNumber` parameter (`FB_11`; the top sheet's harness nets become
    `ADC.ADC_CLK_1`). A label that shares its name with a port or sheet entry on its net is not
    local while those may name nets: `CSENSE` stays `CSENSE`. Nor is the member of a bus that goes
    through a sheet entry (`DQ13`).
  - **Pairs.** Either suffix goes before a trailing `_P` or `_N`, or before the last part of a
    differential pair's name (`ADC0_26_N`, `CAN_22_H`).
  - **Unnamed nets.** A net nothing may name is named after the physical designator of its lowest
    pin (`NetIC5_SPI_SHIFT_3`); with `NameNetsHierarchically`, the lowest pin on the highest sheet.
  - **Checked against real boards.** Every `PhysicalName` matches the board on seven designs
    Altium updated, 718 nets in all. One has 30 sheets, harnesses, differential pairs, strict
    hierarchy and sheet numbers; one uses `Repeat(CS)` entries.
- `pin.UniqueIdPath` is the component's instance path, what a board component's `SourceUniqueId`
  holds. Use it to find the pin's part on the board: a board that shows logical designators has
  two `IC5`s.
- `SheetInstanceId` is the index of the pin's sheet in `hierarchy.Sheets`.
  `NetForPin(sheetInstanceId, designator, pin)` looks up a pin in one channel.
- A single sheet's netlist (`SchematicNetlistBuilder`) has no channels: there `PhysicalName` is
  `Name` and `PhysicalDesignator` is `ComponentDesignator`.

## Find the pins drawn together

`pin.WireGroup` numbers the drawn pieces of the nets: pins with the same number are joined by wires on
their sheet, or touch. Pins of one net with different numbers are joined by name alone (net labels,
power ports, ports, harnesses or buses). A decoupling capacitor drawn at a supply pin is in that pin's
group, and usually belongs beside it on the board.

```csharp
var supply = netlist.Nets.Single(n => n.PhysicalName == "GND");
foreach (var drawn in supply.Pins.GroupBy(p => p.WireGroup))
    Console.WriteLine($"{supply.Name}: {string.Join(" ", drawn.Select(p => p.PhysicalKey))}");
```

`ProjectNetlist` and `SchematicNetlist` are also an `INetlist` (`OriginalCircuit.Eda.Models.Nets`), for
code that is not to depend on Altium. Names are those on the board there (`INet.Name` is `PhysicalName`,
`INetPin.Designator` is `PhysicalDesignator`), and `INetPin.SchematicPath` equals the
`IPcbComponent.SchematicPath` of the part on the board.

## Find unconnected pins and single-pin nets

```csharp
var unconnected = netlist.UnconnectedPins.Where(p => !p.HasNoErc).Select(p => $"{p.PhysicalKey} {p.PinName}").ToList();
var singlePinNets = netlist.Nets.Where(n => n.Pins.Count == 1 && n.NoErcs.Count == 0)
    .Select(n => $"{n.PhysicalName}: {n.Pins[0].PhysicalKey}").ToList();
```

- `UnconnectedPins` are pins touching nothing. A pin with only a net label or a wire stub is a
  single-pin net instead.
- A No ERC marker says the pin or net is meant to be as drawn. `pin.NoErc` is the active marker on
  the pin's tip; `net.NoErcs` are those on any of the net's pins, wires, ports or sheet entries.

## Create a project file

```csharp
var newProject = AltiumLibrary.CreateProject();            // with the settings Altium gives a new project
newProject.AddDocument("Sheet1.SchDoc", sheet.UniqueId);  // listed under the document's own id
newProject.AddDocument("Board.PcbDoc", board.UniqueId);
await newProject.SaveAsync("New.PrjPcb");
```

`CreateProject` starts from a blank project Altium Designer saved: its options, error checks,
class generation and outputs. Ports don't name nets there (`AllowPortNetNames=0`), as in any new
Altium project. Document paths are relative to the project file. Saving keeps every section of a loaded project,
so an opened project can be edited and saved back.

## Limits

- **No ERC.** The netlist is not checked against pin types (No ERC markers are reported, not
  acted on). To compare the netlist with the board, and update the board, see
  [Schematic to board](schematic-to-board.md).
- **A variant changes the parts, not the connections.** A part it does not fit stays in the
  netlist, as in Altium; leave it out with `variant.IsFitted`. An alternate part is reported
  (`AlternatePart`), not loaded from its library.
- **Output jobs** (`OutputGroups`) are read, not run.
- **Only the files given.** Sheets come from disk next to the project (or from your callback);
  Altium's device sheets and vault documents are not fetched (they appear in `MissingDocuments`).

[Back to the index](README.md)
