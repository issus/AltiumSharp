# Editing existing designs

Open a file, change it and save it. Typical jobs are bulk parameter updates, footprint swaps,
annotation and pad changes across a library. Saving writes back everything that was read,
including records the library does not model, so only what you change changes.

## Set a parameter on many parts

Parameters belong to each placed component. `FindParameter` finds one by name (ignoring case),
and `AddParameter` adds one.

```csharp
var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1.SchDoc");

foreach (var part in sheet.Components.Cast<SchComponent>().Where(c => Regex.IsMatch(c.Designator ?? "", @"^C\d+$")))
{
    var rating = part.FindParameter("Voltage Rating");
    if (rating is null)
        part.AddParameter(new SchParameter { Name = "Voltage Rating", Value = "25V", IsVisible = false, Location = part.Location });
    else
        rating.Value = "25V";
}
```

- **Visibility.** A visible parameter is drawn at its `Location`. Hidden ones (`IsVisible =
  false`) can sit anywhere.
- **Multi-part components.** Each placed part has its own parameters. Update every part with
  the designator, or the parts will disagree.

## Swap or choose footprints

A placed part's footprints are its implementations with `ModelType == "PCBLIB"`. `ModelName` is
the footprint's name in the PcbLib. Exactly one should be `IsCurrent`.

```csharp
foreach (var part in sheet.Components.Cast<SchComponent>())
    foreach (var footprint in part.Implementations.Cast<SchImplementation>().Where(i => i.ModelType == "PCBLIB"))
        if (footprint.ModelName == "CAP 0603_1608")
            footprint.ModelName = "CAPC1608X90N";

foreach (var part in sheet.Components.Cast<SchComponent>().Where(c => c.Designator?.StartsWith("FID") == true))
    foreach (var footprint in part.Implementations.Cast<SchImplementation>().Where(i => i.ModelType == "PCBLIB"))
        footprint.IsCurrent = footprint.ModelName == "Fiducial-1.5mm";
```

The same loops work on the symbols of a `SchLibrary` (`symbols.Components`). To add a footprint
link to a symbol, use `symbol.AddFootprint(name, libraryPath)`.

## Remove ports, sheet symbols and harnesses

`RemovePort`, `RemoveSheetSymbol`, `RemoveSheetEntry`, `RemoveHarnessConnector`, `RemoveHarnessEntry`
and `RemoveSignalHarness` take one object off the sheet. `RemovePrimitive` removes any object
`AddPrimitive` adds. Each returns `false` when the sheet did not hold the object.

```csharp
var top = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Overview.SchDoc");
var symbol = top.SheetSymbols.First(s => s.FileName == "DAC.SchDoc");

foreach (var entry in symbol.Entries.Where(e => e.Name == "LDAC").ToList())
    top.RemoveSheetEntry(entry);
var dac = (SchDocument)await AltiumLibrary.OpenSchDocAsync("DAC.SchDoc");
foreach (var port in dac.Ports.Where(p => p.Name == "LDAC").ToList())
    dac.RemovePort(port);
```

- **What goes with it.** A sheet symbol takes its entries and labels, a harness connector its
  entries and type label, and a port the parameters it owns.
- **What stays.** Wires, net labels and signal harnesses that met the object, and the sheet a
  sheet symbol refers to.
- **Copy the list first.** Call `ToList()` before removing inside a loop.

## Save, then check what you wrote

Save to a new file, read it back and look at its diagnostics before replacing the original:

```csharp
await sheet.SaveAsync("Sheet1-edited.SchDoc");
var edited = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1-edited.SchDoc");
foreach (var diagnostic in edited.Diagnostics)
    Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");
```

## Annotate designators

Unannotated parts have designators ending in `?` (`R?`, `U?`). `Annotate` numbers them as Altium's
Annotate Schematics does by default: rows from the top of the sheet, each left to right, each prefix
from 1, skipping numbers already in use.

```csharp
var numbered = sheet.Annotate();   // R? parts, top row first, each row left to right
```

- **Whole projects.** Pass the designators of the other sheets
  (`new SchAnnotateOptions { Taken = ... }`) so numbers stay unique.
- **Multi-part components.** Parts of one package must share a designator, so give all its
  parts the same number.
- **The board.** The board's components (`PcbComponent.Name`) are not renamed with the sheet.
  Altium carries the change over when the design is next synchronised.

## Change every footprint in a library

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");

foreach (var footprint in footprints.Components.Cast<PcbComponent>())
{
    foreach (var pad in footprint.Pads.Cast<PcbPad>().Where(p => p.Layer != 74))
    {
        pad.SolderMaskExpansionMode = 2;               // 0 none, 1 from the rules, 2 manual
        pad.SolderMaskExpansion = Coord.FromMm(0.05);
    }
}
await footprints.SaveAsync("Footprints-edited.PcbLib");
```

- **Pad layers.** Surface-mount pads are on one copper layer (1 top, 32 bottom). Through-hole
  pads are on the multi-layer (74).
- **Pad sizes.** `SizeTop` (with `SizeMiddle`/`SizeBottom`), `ShapeTop`, `HoleSize` and
  `CornerRadiusPercentage` change the copper. See [footprints](footprints.md).
- **Boards.** To edit components and primitives on a board, see [boards](pcb-documents.md).

## Limits

- **No undo.** Keep the original file until the edited one has been checked.
- **No cross-checks.** Nothing confirms that a footprint you name exists in a PcbLib, or that
  the sheet and board still agree. Check yourself with the library tools in
  [library management](library-management.md), or compare netlists (see
  [projects and netlists](projects-and-netlists.md)).
- **Library changes stay in the library.** Changing a symbol or footprint does not update
  copies already placed on sheets or boards.

[Back to the index](README.md)
