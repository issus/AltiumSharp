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

## Save, then check what you wrote

Save to a new file, read it back and look at its diagnostics before replacing the original:

```csharp
await sheet.SaveAsync("Sheet1-edited.SchDoc");
var edited = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1-edited.SchDoc");
foreach (var diagnostic in edited.Diagnostics)
    Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");
```

## Annotate designators

Unannotated parts have designators ending in `?` (`R?`, `U?`). Number them top to bottom, then
left to right, skipping numbers already in use:

```csharp
var used = sheet.Components.Cast<SchComponent>().Select(c => c.Designator).OfType<string>().ToHashSet();
foreach (var part in sheet.Components.Cast<SchComponent>()
             .OrderByDescending(c => c.Location.Y).ThenBy(c => c.Location.X))
{
    var designator = part.FindParameter("Designator");
    if (designator is null || !designator.Value.EndsWith('?'))
        continue;
    var prefix = designator.Value.TrimEnd('?');
    var number = 1;
    while (used.Contains($"{prefix}{number}"))
        number++;
    designator.Value = $"{prefix}{number}";
    used.Add(designator.Value);
}
```

- **Whole projects.** Collect `used` from every sheet of the project, not one, so numbers stay
  unique.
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
