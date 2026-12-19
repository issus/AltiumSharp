# Managing libraries (.PcbLib, .SchLib)

How to work with footprint and symbol libraries as collections: list and search them, check
them, compare versions, copy components between them, split and merge them, keep their files
stable in version control, and look after their 3D models and courtyards. Read
[start-here.md](start-here.md) first. Building a footprint or symbol from scratch is in the
[API reference](../../API-REFERENCE.md#creating-files).

## What a library holds

A library is a list of components with unique names (case is ignored). `Components` lists them; `library["name"]`
and `Contains("name")` look one up.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
foreach (var fp in footprints.Components.Cast<PcbComponent>())
    Console.WriteLine($"{fp.Name,-32} {fp.Pads.Count,4} pads {fp.Height.ToMm(),6:F2} mm high  {fp.Description}");

var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Symbols.SchLib");
foreach (var symbol in symbols.Components.Cast<SchComponent>())
{
    var parameters = string.Join(", ", symbol.Parameters.Cast<SchParameter>().Select(p => $"{p.Name}={p.Value}"));
    Console.WriteLine($"{symbol.Name,-32} {symbol.Pins.Count,4} pins {symbol.DesignatorPrefix,-4} {symbol.Description}  [{parameters}]");
}
```

- A symbol's parameters hold its designator ("U?"), comment and any part data (manufacturer,
  part number). `symbol.Implementations` holds its links to footprints and simulation models.
- `symbol.PartCount` is the number of parts of a multi-part symbol; each pin's `OwnerPartId`
  says which part it is on.
- Name lookups ignore case and match whole names. Search with LINQ for partial matches.

## Search a folder of libraries

`AltiumLibrary.OpenAsync` opens either kind of library as an `ILibrary`, whose `AllComponents`
have a `Name` and `Description`.

```csharp
async Task<List<(string File, string Name, string? Description)>> FindAsync(string folder, string text)
{
    var hits = new List<(string File, string Name, string? Description)>();
    foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                 .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".pcblib" or ".schlib"))
    {
        await using var library = await AltiumLibrary.OpenAsync(path);
        foreach (var component in library.AllComponents)
            if (component.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                (component.Description ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))
                hits.Add((path, component.Name, component.Description));
    }
    return hits;
}
```

Call it as `var hits = await FindAsync(@"C:\Libraries", "lfcsp");`.

- Opening a library reads the whole file, embedded 3D models included: tens of milliseconds for
  a small library, more for large ones. Cache the results when you search often.
- To search parameters too (a manufacturer part number), cast to `SchComponent` and look in
  `Parameters`.

## Validate a footprint library

The reader's `Diagnostics` report what it could not read; the rest are checks you choose.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var findings = footprints.Diagnostics.Select(d => $"{d.Severity}: {d.Message}").ToList();
foreach (var fp in footprints.Components.Cast<PcbComponent>())
{
    var pads = fp.Pads.Cast<PcbPad>().ToList();
    if (pads.Count == 0)
        findings.Add($"{fp.Name}: no pads");
    if (pads.Any(p => string.IsNullOrWhiteSpace(p.Designator)))
        findings.Add($"{fp.Name}: a pad has no designator");
    foreach (var repeated in pads.GroupBy(p => p.Designator).Where(g => !string.IsNullOrWhiteSpace(g.Key) && g.Count() > 1))
        findings.Add($"{fp.Name}: pad {repeated.Key} appears {repeated.Count()} times");
    if (string.IsNullOrWhiteSpace(fp.Description))
        findings.Add($"{fp.Name}: no description");
    if (fp.Height <= Coord.Zero)
        findings.Add($"{fp.Name}: no height");
}
findings.ForEach(Console.WriteLine);
```

- A repeated pad designator is sometimes intended: a thermal pad split into several pads, or
  mounting pads all named "MH". Report it; don't call it an error.
- Fiducials, logos and mechanical footprints have no pads on purpose.
- More checks: courtyards and 3D bodies (below), pad sizes against your rules, a pin-1 marker on
  the overlay (layer 33).

## Validate a symbol library

```csharp
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Symbols.SchLib");
var findings = symbols.Diagnostics.Select(d => $"{d.Severity}: {d.Message}").ToList();
foreach (var symbol in symbols.Components.Cast<SchComponent>())
{
    var pins = symbol.Pins.Cast<SchPin>().ToList();
    if (pins.Count == 0)
        findings.Add($"{symbol.Name}: no pins");
    foreach (var repeated in pins.GroupBy(p => (p.OwnerPartId, p.OwnerPartDisplayMode, p.Designator))
                 .Where(g => g.Count() > 1))
        findings.Add($"{symbol.Name}: pin {repeated.Key.Designator} appears {repeated.Count()} times in part {repeated.Key.OwnerPartId}");
    if (pins.Any(p => string.IsNullOrWhiteSpace(p.Name)))
        findings.Add($"{symbol.Name}: a pin has no name");
    if (string.IsNullOrWhiteSpace(symbol.DesignatorPrefix) || symbol.DesignatorPrefix == "?")
        findings.Add($"{symbol.Name}: no designator prefix");
}
findings.ForEach(Console.WriteLine);
```

- Pins are grouped by part and display mode: the same designator in two display modes
  (`OwnerPartDisplayMode`) of one part is normal.
- Graphic-only symbols (title blocks, logos) have no pins on purpose.

## Check a symbol against its footprint

A symbol names its footprint in a `PCBLIB` implementation. Compare its pin designators with the
footprint's pad designators.

```csharp
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Symbols.SchLib");
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var report = new List<string>();
foreach (var symbol in symbols.Components.Cast<SchComponent>())
{
    var link = symbol.Implementations.Cast<SchImplementation>()
        .FirstOrDefault(i => string.Equals(i.ModelType, "PCBLIB", StringComparison.OrdinalIgnoreCase) && i.IsCurrent);
    if (link?.ModelName is null || footprints[link.ModelName] is not PcbComponent footprint)
    {
        report.Add($"{symbol.Name}: footprint '{link?.ModelName}' is not in the library");
        continue;
    }
    var pins = symbol.Pins.Cast<SchPin>().Select(p => p.Designator).ToHashSet();
    var pads = footprint.Pads.Cast<PcbPad>().Select(p => p.Designator).ToHashSet();
    report.Add($"{symbol.Name} -> {footprint.Name}: pins with no pad [{string.Join(", ", pins.Except(pads))}], " +
        $"pads with no pin [{string.Join(", ", pads.Except(pins))}]");
}
report.ForEach(Console.WriteLine);
```

- Symbols placed from a database library (`.DbLib`) often carry no footprint link: the database
  row names the footprint instead (see [the API reference](../../API-REFERENCE.md#database-libraries-dblib)).
- `link.DataFileLocations` may name the PcbLib the footprint should come from.
- Pads with no pin are often fine (mounting pads, an exposed pad tied to a ground pin by name);
  pins with no pad are almost always a fault.
- `symbol.AddFootprint("SOIC-8")` adds a link.

## Compare two versions of a library

Reduce each component to a signature string and compare by name. Add whatever fields matter to
you to the signature.

```csharp
using OriginalCircuit.Eda.Models;                 // IComponent

static string Signature(IComponent component) => component switch
{
    PcbComponent fp => string.Join(";", fp.Pads.Cast<PcbPad>().OrderBy(p => p.Designator)
        .Select(p => $"{p.Designator}@{p.Location}:{p.SizeTop}:{p.HoleSize}")) + $"|{fp.Children.Count()} primitives",
    SchComponent symbol => string.Join(";", symbol.Pins.Cast<SchPin>().OrderBy(p => p.Designator)
        .Select(p => $"{p.Designator}={p.Name}@{p.Location}")) + $"|{symbol.PartCount} parts",
    _ => component.Bounds.ToString(),
};

var before = (await AltiumLibrary.OpenAsync("Footprints-v1.PcbLib")).AllComponents.ToDictionary(c => c.Name, Signature);
var after = (await AltiumLibrary.OpenAsync("Footprints-v2.PcbLib")).AllComponents.ToDictionary(c => c.Name, Signature);
var changes = after.Keys.Except(before.Keys).Select(name => $"+ {name}")
    .Concat(before.Keys.Except(after.Keys).Select(name => $"- {name}"))
    .Concat(before.Keys.Intersect(after.Keys).Where(name => before[name] != after[name]).Select(name => $"~ {name}"))
    .ToList();
changes.ForEach(Console.WriteLine);
```

- Library files are not comparable byte for byte (ids and dates change on each save unless
  saved with a seed, below). Compare the models, as here.
- A renamed component shows as one removed and one added.

## Copy a footprint to another library

`Add` takes a component from any library. A footprint's 3D bodies point at models in the
library's `Models` list by id, so copy those too.

```csharp
var source = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Vendor.PcbLib");
var target = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var footprint = (PcbComponent)source["PSEMI QFN-24 4x4"]!;
target.Add(footprint);                                    // throws if the name is taken
var modelIds = footprint.ComponentBodies.Cast<PcbComponentBody>().Select(b => b.ModelId).ToHashSet();
target.Models.AddRange(source.Models.Where(m => modelIds.Contains(m.Id) && !target.Models.Any(t => t.Id == m.Id)));
await target.SaveAsync("Footprints.PcbLib");
```

- Rename before adding when the name is taken: `footprint.Name = "QFN-24 (vendor)";`.
- The same object is now in both libraries; changing it changes both. Reopen the source if you
  need it untouched.
- Primitives keep their layer ids. If the two libraries use different mechanical layers for the
  courtyard or assembly drawing, move them (`track.Layer = ...`).

## Copy a symbol to another library

Text in a symbol names its font by an id into the library's font table. Add the source's fonts to
the target and renumber, or text can end up in the wrong font.

```csharp
void CopySymbol(SchLibrary from, SchComponent symbol, SchLibrary to)
{
    // Font ids index the library's font table: give the target the source's fonts and renumber.
    var fontMap = from.Fonts.ToDictionary(f => f.FontId, f => to.AddFont(f.Name, f.Size, f.Bold, f.Italic, f.Underline));
    int Map(int id) => fontMap.GetValueOrDefault(id, id);
    foreach (var parameter in symbol.Parameters.Cast<SchParameter>())
        parameter.FontId = Map(parameter.FontId);
    foreach (var label in symbol.Labels.Cast<SchLabel>())
        label.FontId = Map(label.FontId);
    foreach (var frame in symbol.TextFrames.Cast<SchTextFrame>())
        frame.FontId = Map(frame.FontId);
    foreach (var pin in symbol.Pins.Cast<SchPin>())
    {
        if (pin.NameCustomFontId > 0) pin.NameCustomFontId = Map(pin.NameCustomFontId);
        if (pin.DesignatorCustomFontId > 0) pin.DesignatorCustomFontId = Map(pin.DesignatorCustomFontId);
    }
    symbol.Fonts = to.Fonts;
    to.Add(symbol);                                       // throws if the name is taken
}
```

Call it as `CopySymbol(source, (SchComponent)source["LM358"]!, target);` and save the target.

- `SchLibrary.Add` alone keeps the font ids as they were. That is only safe when both libraries
  have the same font table.
- The symbol is changed in place; reopen the source if you need it as it was.

## Split a library into one file per component

Open the library once per component and remove the others. Everything else in the file (layers,
fonts, settings) comes along unchanged.

```csharp
var path = Path.GetFullPath("Footprints.PcbLib");
var folder = Path.GetDirectoryName(path)!;
var names = ((PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path)).Components.Select(c => c.Name).ToList();
foreach (var name in names)
{
    var single = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path);   // a fresh copy for each component
    foreach (var other in names.Where(n => n != name))
        single.Remove(other);
    var used = single.Components.Cast<PcbComponent>().SelectMany(c => c.ComponentBodies.Cast<PcbComponentBody>())
        .Select(b => b.ModelId).ToHashSet();
    single.Models.RemoveAll(m => !used.Contains(m.Id));
    var file = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".PcbLib";
    await single.SaveAsync(Path.Combine(folder, file));
}
```

- A SchLib splits the same way with `OpenSchLibAsync`; there are no models to prune.
- The files are written beside the source. A component named like the source file would
  overwrite it; write to another folder if that can happen.

## Merge libraries

Add every component of each source to a new library, skipping names already taken.

```csharp
var merged = new PcbLibrary();
var skipped = new List<string>();
foreach (var path in new[] { "Passives.PcbLib", "ICs.PcbLib", "Connectors.PcbLib" })
{
    var source = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path);
    foreach (var footprint in source.Components.Cast<PcbComponent>())
    {
        if (merged.Contains(footprint.Name))
        {
            skipped.Add($"{footprint.Name} from {path}: the name is taken");
            continue;
        }
        merged.Add(footprint);
        var modelIds = footprint.ComponentBodies.Cast<PcbComponentBody>().Select(b => b.ModelId).ToHashSet();
        merged.Models.AddRange(source.Models.Where(m => modelIds.Contains(m.Id) && !merged.Models.Any(x => x.Id == m.Id)));
    }
}
await merged.SaveAsync("Merged.PcbLib");
skipped.ForEach(Console.WriteLine);
```

- A new `PcbLibrary` has default mechanical layer names and no component layer pairs. To keep
  the first source's layer setup, open it and add the others to it instead of starting empty.
- For symbols, merge into a `SchLibrary` with `CopySymbol` from the section above.
- Two components with one name may still differ; compare them (see above) before skipping.

## Stable files for version control

Set `DeterministicSeed` before saving and the same library gives the same bytes every time, so a
commit shows a change only when something changed.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
footprints.DeterministicSeed = "Footprints";              // any fixed text: same seed, same bytes
await footprints.SaveAsync("Footprints.PcbLib");
```

- `SchLibrary` has the same property.
- Without a seed, each save writes new random ids and the current time, so the file changes even
  when nothing else did.
- Ids already in the file are kept; the seed only fixes the ids the writer has to make. Keep one
  seed per library. Details: [API reference](../../API-REFERENCE.md#deterministic-output).
- Libraries are binary files. Diff them with the comparison above, not with text diff.

## Embedded 3D models

A PcbLib's STEP models are in `Models`; a footprint's 3D body points at one by `ModelId`. An
extruded body (a plain box from an outline and height) has `ModelEmbed == false` and no model.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var models = footprints.Models.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var report = new List<string>();
foreach (var fp in footprints.Components.Cast<PcbComponent>())
    foreach (var body in fp.ComponentBodies.Cast<PcbComponentBody>().Where(b => b.ModelEmbed && b.ModelId is not null))
    {
        used.Add(body.ModelId!);
        report.Add(models.TryGetValue(body.ModelId!, out var model)
            ? $"{fp.Name}: {model.Name}, {model.StepData.Length / 1024} KB of STEP"
            : $"{fp.Name}: model {body.ModelId} is not embedded");
    }
foreach (var unused in footprints.Models.Where(m => !used.Contains(m.Id)))
    report.Add($"Model {unused.Name} is not used by any footprint");
report.ForEach(Console.WriteLine);
```

`StepData` is the STEP file's text. Export a model, or replace it with a new STEP file:

```csharp
var step = footprints.Models[0];
await File.WriteAllTextAsync("model.step", step.StepData);   // export it

step.StepData = await File.ReadAllTextAsync("new.step");      // replace it
step.RecomputeChecksum();
await footprints.SaveAsync("Footprints.PcbLib");
```

- `model.Name` is the original STEP file name. The model's own rotation and offset are
  `RotationX/Y/Z` and `Dz`; the body's placement is `Model3DRotX/Y/Z` and `Model3DDz` on
  `PcbComponentBody`.
- A replacement STEP must use the same origin and orientation as the old one, or the body will
  sit wrong. The library does not check this.
- Adding a model to a footprint from scratch: [API reference](../../API-REFERENCE.md#3d-models).

## Footprints without 3D bodies or courtyards

Courtyards are lines on a mechanical layer. A library with component layer pairs says which
layer; otherwise use the layer your library uses (Mechanical 15 is common).

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var courtyard = footprints.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Courtyard)?.TopLayer
    ?? PcbMechanicalLayer.LayerIdOf(15);                  // no typed pair: the layer your library uses
var findings = new List<string>();
foreach (var fp in footprints.Components.Cast<PcbComponent>().Where(c => c.Pads.Count > 0))
{
    var bodies = fp.ComponentBodies.Cast<PcbComponentBody>().ToList();
    if (bodies.Count == 0)
        findings.Add($"{fp.Name}: no 3D body");
    else if (!bodies.Any(b => b.ModelEmbed))
        findings.Add($"{fp.Name}: extruded 3D body only, no STEP model");
    var outline = fp.Tracks.Cast<PcbTrack>().Where(t => t.Layer == courtyard).Select(t => t.Bounds)
        .Concat(fp.Arcs.Cast<PcbArc>().Where(a => a.Layer == courtyard).Select(a => a.Bounds))
        .Concat(fp.Regions.Cast<PcbRegion>().Where(r => r.Layer == courtyard).Select(r => r.Bounds))
        .ToList();
    if (outline.Count == 0)
        findings.Add($"{fp.Name}: nothing on the courtyard layer");
    else if (fp.Pads.Any(p => !CoordRect.Union(outline).Contains(p.Bounds.Min) || !CoordRect.Union(outline).Contains(p.Bounds.Max)))
        findings.Add($"{fp.Name}: a pad lies outside the courtyard");
}
findings.ForEach(Console.WriteLine);
```

- `footprints.MechanicalLayers` lists the 32 mechanical layers (`[n].Name`, `Enabled`, `Kind`)
  and their `Pairs`. `GetComponentLayerPair` returns null when the library has no pair of that
  type; many libraries made before Altium's typed layers have none.
- The pad test uses bounding boxes, so it misses a courtyard that is not a rectangle.
- To add pairs (Courtyard, Assembly, 3D Body) to a library, see
  [component layer pairs](../../API-REFERENCE.md#component-layer-pairs-mechanical-layers).

## Limits

- **No library-to-library copy helper.** `Add` takes the object as it is: copy 3D models
  (footprints) and renumber fonts (symbols) yourself, as above.
- **No IntLib.** Integrated libraries (`.IntLib`) are not read or written; extract their sources
  in Altium first.
- **No geometric checks.** Pad-to-pad clearance, silk over pads, paste ratios and IPC naming
  are yours to compute from the model.
- **No STEP validation.** `StepData` is stored and written as text; the library does not check
  that it is valid STEP or that it lines up with the footprint.
- **Names are unique, ignoring case.** `Add` throws on a name already in the library, even one
  that differs only in case.

Back to [the index](README.md).
