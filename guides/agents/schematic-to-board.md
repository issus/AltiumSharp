# Schematic to board

Altium moves a design from its schematics to its board with **Design » Update PCB Document**. It
compares the two, lists the differences as an Engineering Change Order, then makes them: new
parts are placed beside the board with their pads on the right nets, and changed designators,
comments, footprints and parameters are carried across. `PcbUpdate` does the same. It works on
a project: its sheet hierarchy and netlist on one side, its board on the other.

Namespaces: `OriginalCircuit.Altium.Models.Project`, `.Models.Pcb`, `.Models.Sch`, `.Connectivity`,
`OriginalCircuit.Eda.Primitives`, `OriginalCircuit.Eda.Enums`.

## How a part gets from the sheet to the board

A board part belongs to the schematic part whose instance path is in its `SourceUniqueId`
(`\SheetSymbolId\ComponentId`). Designators can change and the link holds. Each channel of a
repeated sheet has its own path, so each channel is a part of its own. A placed part gets
these fields, as Altium sets them (checked on every part of three boards Altium updated, 788
parts):

| Board field | From the schematic |
|-------------|--------------------|
| `Designator`, `Comment` | The physical designator, the resolved comment |
| `Name` (the footprint) | The model name of the current PCBLIB footprint link |
| `SourceDesignator` | The logical designator (the one on the sheet) |
| `SourceUniqueId` | `BoardUniqueIdPath`: the first part's sheet path with the last part's unique id |
| `SourceHierarchicalPath` | The sheet's path, `Overview\DAC` |
| `SourceLibReference` | The design item id, else the library reference |
| `SourceComponentLibrary`, `SourceCompLibraryIdentifier` | The source library; with `/Table` for a DbLib part |
| `SourceCompLibIdentifierKind` | 2 for a DbLib part, else 1 |
| `ChannelOffset` | The part's place among its sheet's designators, in natural order, when placed |
| `SourceFootprintLibrary` | The PcbLib the footprint came from |
| Parameters (`GetComponentParameters`) | Every parameter but Designator and Comment |
| Pad nets | The net of the pin with the pad's designator |
| Component class | One per sheet, named after its room (the top sheet: its file name) |

## Add a capacitor to a sheet and to the board

First the schematic. The symbol `Capacitor` links to the footprint `CAP 0603_1608`
([Footprint links](symbols.md#footprint-links)). Pin 1 ends 100 mil above its origin and pin 2
100 mil below, so the power ports sit on the pin ends:

```csharp
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Capacitors.SchLib");
var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync("DAC.SchDoc");
sheet.PlaceComponent(symbols["Capacitor"]!, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
    new SchPlacementOptions { Designator = "C21", SourceLibraryName = "Capacitors.SchLib" });
sheet.AddPrimitive(SchPowerObject.Create("5VDAC").At(Coord.FromMils(1000), Coord.FromMils(1100)).Style(PowerPortStyle.Bar).Build());
sheet.AddPrimitive(SchPowerObject.Create("GND").At(Coord.FromMils(1000), Coord.FromMils(900))
    .Style(PowerPortStyle.PowerGround).Rotation(270).Build());
await sheet.SaveAsync("DAC.SchDoc");
```

Then load the project again and compare its board with the sheets:

```csharp
var project = await AltiumLibrary.OpenProjectAsync("Board.PrjPcb");
var hierarchy = await ProjectHierarchy.LoadAsync(project);
var netlist = ProjectNetlistBuilder.Build(hierarchy);
var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

var update = PcbUpdate.Compare(hierarchy, netlist, board);
foreach (var change in update.Changes)
    Console.WriteLine(change);   // Add C21 (CAP 0603_1608), then Add C21 to component class DAC
```

Make the changes. The footprint finder looks the footprint up by name in the libraries you give it:

```csharp
var footprints = new PcbFootprintFinder()
    .AddFile("PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib");
update.Apply(new PcbUpdateOptions { FindFootprint = footprints.Find });
foreach (var change in update.Changes.Where(c => !c.IsApplied))
    Console.WriteLine($"Not done: {change} ({change.Error})");
await board.SaveAsync("Board.PcbDoc");
```

The capacitor is on the board, to the right of the outline, with its pads on the nets of its pins:

```csharp
var c21 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C21");
foreach (var pad in c21.Pads.Cast<PcbPad>())
    Console.WriteLine($"{pad.Designator}: {board.GetNetName(pad.NetIndex)}");   // 1: 5VDAC, 2: GND
```

- **Compare again.** After `Apply`, `PcbUpdate.Compare` finds nothing left. Comparing a board
  Altium has just updated also finds nothing. Use that as a check that the project loads as
  Altium loads it.
- **Footprints.** `AddFolder(folder)` adds every `.PcbLib` below a folder, opened only when
  needed (libraries whose file name holds the footprint's name first); `Add(library, path)`
  adds one already open. `FindFootprint` can be any function, such as a lookup in your own table.
- **Channel designators.** A repeated sheet's parts are named by the project's
  `ChannelDesignatorFormatString` (default `$Component_$RoomName`: `IC5_SPI_SHIFT`). A board
  whose channel parts carry other names, such as `IC5` for both channels, gets a
  `ChangeDesignator` for each, as Altium would rename them. Check `hierarchy.DesignatorFormat`.
- **Multi-part parts.** A part drawn as several parts (gates, or a microcontroller over four
  sheets) is one board part. Its `SourceUniqueId` is `BoardUniqueIdPath`, which can be no
  single part's path; `hierarchy.FindComponentByUniqueIdPath` finds the part by it.

## Read the changes

| `PcbChangeKind` | `From` → `To` | `Apply` |
|-----------------|---------------|---------|
| `AddComponent` | — → footprint name | Places the footprint, if `FindFootprint` finds it |
| `RemoveComponent` | designator → — | Only with `RemoveComponentsNotInSchematic` |
| `ChangeDesignator` | old → new | Renames the part and its class memberships |
| `ChangeComment` | old → new | Sets the comment |
| `ChangeFootprint` | old → new footprint | Replaces it where the old one was, pads kept on their nets (`ReplaceFootprints`) |
| `ChangeParameters` | — | Copies the schematic's parameters (`UpdateParameters`) |
| `AddNet` | — → net name | Adds the net |
| `ChangePadNet` | net → net (null: none) | Moves the pad (`change.Pad`) to the pin's net |
| `AddComponentClass`, `AddClassMember` | — → class name | Adds the class and the part's designator (`UpdateComponentClasses`) |

`change.Component` is the schematic part (a `PhysicalComponent`) and `change.BoardComponent`
the board part, set by `Apply` for a placed one. `IsApplied` and `Error` say what happened.
A board part with no schematic part, such as a fiducial or mounting hole placed on the board
only, is listed as `RemoveComponent` but kept unless you ask.

Nets go to the board under their `PhysicalName`, the name Altium gives them. It follows the
project's net-naming options: room names, sheet numbers, harness names and which objects may name
a net ([projects and netlists](projects-and-netlists.md#use-physical-designators-for-pins-in-repeated-sheets)).
So a board Altium updated shows no net changes, even on a 30-sheet design with harnesses and
strict hierarchy.

## Choose where new parts go

New parts go in columns to the right of the board outline, top down. To put them somewhere
else, return a placement; `null` leaves a part to the default:

```csharp
update.Apply(new PcbUpdateOptions
{
    FindFootprint = footprints.Find,
    Place = part => part.Designator == "C21"
        ? new PcbPlacement(new CoordPoint(Coord.FromMm(40), Coord.FromMm(20)), Rotation: 90)
        : null,                                    // anything else beside the board
});
```

`PcbPlacement(Location, Rotation, BottomSide)`: the reference point's location, the rotation
in degrees counter-clockwise, and the side (the bottom flips the part as Altium does).

## Place one part yourself

`PcbDocument.PlaceComponent` places one schematic part with all the fields above but its nets
and class. Connect the pads from the netlist yourself:

```csharp
var capacitors = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib");
var part = hierarchy.Components.Single(c => c.Designator == "C21");
var placed = board.PlaceComponent(part, (PcbComponent)capacitors["CAP 0603_1608"]!,
    new CoordPoint(Coord.FromMm(40), Coord.FromMm(20)), rotation: 90);
foreach (var net in netlist.Nets)
    foreach (var pin in net.Pins.Where(p => part.UniqueIdPaths.Contains(p.UniqueIdPath)))
        placed.Pads.Cast<PcbPad>().Single(p => p.Designator == pin.PinDesignator).Net = net.PhysicalName;
```

A pad's `Net` name becomes its `NetIndex` when the board is saved, or when you call
`board.ResolveNetNames()`. For a plain footprint with no schematic part, use
[PlaceFootprint](pcb-documents.md#place-a-footprint-from-a-library).

## A part's parameters on the board

The parameters the schematic gave a part are in the PCB's Properties panel under Parameters.
Read and replace them:

```csharp
var c1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1");
foreach (var parameter in board.GetComponentParameters(c1))
    Console.WriteLine($"{parameter.Name} = {parameter.Value}");
board.SetComponentParameters(c1, board.GetComponentParameters(c1)
    .Append(new PcbComponentParameter("Assembly", "Hand solder", IsImported: false)));
```

- Names match ignoring case, as in Altium; `SetComponentParameters` keeps them sorted by name.
- `IsImported` says the parameter came from the schematic. The next update replaces the
  parameters with the schematic's, so a parameter added on the board only is dropped then
  (unless `UpdateParameters = false`).

## Limits

- **No rooms.** Altium can make a room per sheet; `PcbUpdate` makes the component classes but
  not the rooms or their rules.
- **No net classes, differential pairs or rules from the schematic.** Parameter-set directives
  and net classes on the sheets aren't carried to the board.
- **Variants aren't applied.** Every part is placed, fitted or not; leave out the parts a variant doesn't fit
  (`hierarchy.ApplyVariant`) yourself.
- **Footprints from PcbLibs only.** Integrated libraries and vault footprints aren't searched;
  a vault part's footprint must be found by your own `FindFootprint`.
- **Pin and part swapping isn't read back.** A pad matches the pin with its designator.
- **Placement is plain.** New parts go beside the board, not near the parts they connect to;
  nothing is routed.
- **Library identifier kind.** Altium writes 4 for some vault parts and keeps the kind a part
  was first placed with; the schematic doesn't record either, so a placed part gets 1 or 2.
- **Pads with no pin keep their net.** A pad whose designator matches no pin, such as a
  mechanical tab, isn't changed.

[Back to the index](README.md)
