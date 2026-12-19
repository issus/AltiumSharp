# Reviewing a schematic

Design-review checks on schematic sheets: list the parts, then find missing footprints, missing
values and parameters, unannotated and duplicate designators, suspect nets and incomplete
multi-part components, and build a BOM. Each check is plain LINQ over the sheet; adapt the rules to
your house style. For reading parts and parameters in general, see [reading files](reading-files.md).

## List the placed parts

Take the parts that go on the board (everything but graphical symbols) and print designator,
comment, value and footprint. `Footprint` is a helper the later checks reuse.

```csharp
using OriginalCircuit.Altium.Models;   // ComponentType, IsInBom()

var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1.SchDoc");
var parts = sheet.Components.Cast<SchComponent>().Where(c => c.ComponentType != ComponentType.Graphical).ToList();

static string? Footprint(SchComponent part) =>
    part.Implementations.FirstOrDefault(i => i.ModelType == "PCBLIB" && i.IsCurrent)?.ModelName
    ?? part.Implementations.FirstOrDefault(i => i.ModelType == "PCBLIB")?.ModelName;

foreach (var part in parts)
    Console.WriteLine($"{part.Designator,-6} {part.GetResolvedComment(sheet),-24} {part.GetParameterValue("Value"),-10} {Footprint(part)}");
```

- `GetResolvedComment(sheet)` turns `=Value` or `=Part Number` into the text Altium shows.
- `Value` is an ordinary parameter; many parts (ICs, connectors) do not have one.
- `ComponentType.StandardNoBom` (test points, fiducials) parts are on the board but not in the BOM:
  `part.ComponentType.IsInBom()` tells them apart. The type is what the library part set: a
  fiducial from a library that left it `Standard` (the SPI Isolator's) is in the BOM, in Altium
  too. Flag such parts in a review rather than dropping them.

## Find parts with no footprint

A part with no `PCBLIB` implementation has nothing to place on the board. Checking the linked
names against your footprint libraries finds links to footprints that do not exist.

```csharp
var noFootprint = parts.Where(p => Footprint(p) is null).Select(p => p.Designator).Distinct().ToList();

var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var unknownFootprint = parts.Where(p => Footprint(p) is { } name && !footprints.Contains(name))
    .Select(p => $"{p.Designator} ({Footprint(p)})").ToList();
```

- `Contains` ignores case, as Altium does.
- Database (`.DbLib`) and managed parts carry their footprint links on the sheet too, so the same
  check applies.

## Find missing values and parameters

List the parameters every BOM part must have, and flag comments that do not resolve: a comment
that still starts with `=` names a parameter the part lacks, and `*` is an unset default.

```csharp
string[] required = ["Part Number", "Manufacturer"];
var parameterProblems = new List<string>();
foreach (var part in parts.Where(p => p.ComponentType.IsInBom()).DistinctBy(p => p.Designator))
{
    foreach (var name in required.Where(name => string.IsNullOrWhiteSpace(part.GetParameterValue(name))))
        parameterProblems.Add($"{part.Designator}: no {name}");
    var comment = part.GetResolvedComment(sheet);
    if (string.IsNullOrWhiteSpace(comment) || comment.StartsWith('=') || comment == "*")
        parameterProblems.Add($"{part.Designator}: comment \"{comment}\" does not resolve");
}
```

- `DistinctBy` checks a multi-part component once (its parts share a designator and parameters).
- A fiducial or test point typed `Standard` instead of `Standard (No BOM)` shows up here without a
  part number. That is a finding: fix its type.
- Parameter names are matched ignoring case. Values are free text; the library does not check units.

## Find unannotated designators

Before annotation a designator ends in `?` (`R?`). A part with no designator at all is also an
error.

```csharp
var unannotated = parts.Where(p => p.Designator is null || p.Designator.Contains('?'))
    .Select(p => $"{p.Designator ?? "(none)"} {p.LibReference}").ToList();
```

The library does not annotate; set the designator with `part.FindParameter("Designator")!.Value = "R7"`.

## Find duplicate designators

Several records may share a designator legitimately: the parts of one multi-part component (U1A,
U1B). A duplicate is a designator used by different symbols, or by the same part number twice.

```csharp
var duplicates = parts.Where(p => p.Designator is not null && !p.Designator.Contains('?'))
    .GroupBy(p => p.Designator!, StringComparer.OrdinalIgnoreCase)
    .Where(g => g.Select(p => p.LibReference).Distinct().Count() > 1 || g.Select(p => p.CurrentPartId).Distinct().Count() < g.Count())
    .Select(g => g.Key).ToList();
```

`ProjectHierarchy` compiles sheets the way Altium does and reports the same problems as
diagnostics. It works on one sheet with no project:

```csharp
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Project;

var compiled = ProjectHierarchy.Build(null, [sheet]);
Console.WriteLine($"Duplicates: {string.Join(", ", compiled.DuplicateDesignators)}");
foreach (var diagnostic in compiled.Diagnostics.Where(d => d.Code is AltiumDiagnosticCode.DuplicateDesignator or AltiumDiagnosticCode.UnannotatedDesignator))
    Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");
```

## Build a BOM grouped by comment and footprint

Count each component once (a multi-part component has one record per part), then group by comment
and footprint.

```csharp
using System.Text;

var bom = parts.Where(p => p.ComponentType.IsInBom() && p.Designator is not null)
    .GroupBy(p => p.Designator!).Select(g => g.First())
    .GroupBy(p => (Comment: p.GetResolvedComment(sheet) ?? "", Footprint: Footprint(p) ?? ""))
    .Select(g => (g.Key.Comment, g.Key.Footprint, Quantity: g.Count(),
        Designators: string.Join(", ", g.Select(p => p.Designator!).OrderBy(d => d.Length).ThenBy(d => d, StringComparer.Ordinal))))
    .OrderBy(line => line.Designators)
    .ToList();

static string Csv(string text) => $"\"{text.Replace("\"", "\"\"")}\"";
var csv = new StringBuilder("Quantity,Comment,Footprint,Designators\n");
foreach (var line in bom)
    csv.Append($"{line.Quantity},{Csv(line.Comment)},{Csv(line.Footprint)},{Csv(line.Designators)}\n");
await File.WriteAllTextAsync("bom.csv", csv.ToString());
```

- Fix duplicate designators first: grouping by designator counts two parts that share one as one.
- Ordering by length, then text, sorts `R2` before `R10` within a prefix.
- Add columns from parameters (`GetParameterValue("Manufacturer")`) as needed. The
  [ExtractBom example](../../examples/ExtractBom/Program.cs) writes CSV and HTML.
- A design of several sheets, or with repeated (multi-channel) sheets, needs the project's
  physical designators: see [Review a whole project](#review-a-whole-project).

## Check power ports and net labels

Power ports and net labels name nets. A netlist of the sheet shows nets with one pin, pins
connected to nothing, and names that differ only in case or punctuation (`IN_A` and `INA`).

```csharp
using OriginalCircuit.Altium.Connectivity;

var powerNets = sheet.PowerObjects.Select(p => p.Text).Distinct().Order().ToList();

var netlist = SchematicNetlistBuilder.Build(sheet);
var singlePinNets = netlist.Nets.Where(n => n.Pins.Count == 1 && n.NoErcs.Count == 0).Select(n => $"{n.Name} ({n.Pins[0].Key})").ToList();
var unconnectedPins = netlist.UnconnectedPins.Where(p => !p.HasNoErc).Select(p => $"{p.Key} {p.PinName}").ToList();
var lookAlikes = netlist.Nets.Select(n => n.Name).Distinct()
    .GroupBy(name => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant())
    .Where(g => g.Count() > 1).Select(g => string.Join(" / ", g)).ToList();
```

- `NetPin.Key` is `designator.pin`, such as `IC1.7`.
- A No ERC marker says a pin or net is meant to be as drawn: `p.HasNoErc` (on the pin's tip) and
  `n.NoErcs` (anywhere on the net) leave those out.
- On one sheet, a net that leaves through a port has a single pin here. Build the project netlist
  (see [projects and netlists](projects-and-netlists.md)) to judge those.

## Check multi-part components

Each placed part is its own `SchComponent` with the shared designator and its `CurrentPartId` (1
is A). Find components with parts not placed:

```csharp
var incomplete = new List<string>();
foreach (var group in parts.Where(p => p.PartCount > 1 && p.Designator is not null).GroupBy(p => p.Designator!))
{
    var placed = group.Select(p => p.CurrentPartId).ToHashSet();
    var missingParts = Enumerable.Range(1, group.First().PartCount).Where(id => !placed.Contains(id)).Select(id => (char)('A' + id - 1));
    if (missingParts.Any())
        incomplete.Add($"{group.Key}: part {string.Join(", ", missingParts)} not placed");
}

var first = parts.First(p => p.PartCount > 1);
var itsPins = first.Pins.Cast<SchPin>().Where(p => p.OwnerPartId == 0 || p.OwnerPartId == first.CurrentPartId).ToList();
```

A placed part carries the pins of **every** part of its symbol; only those with its
`CurrentPartId` (or 0, shared) are on the sheet. Filter as in the last line before checking pins.

## Review a whole project

Designators are only unique across the whole design, and repeated sheets give each channel its
own physical designator (`R1_CH2`). Compile the project and run the checks over its components.

```csharp
var project = await AltiumLibrary.OpenProjectAsync("Board.PrjPcb");
var design = await ProjectHierarchy.LoadAsync(project);

var projectNoFootprint = design.Components.Where(c => c.ComponentType != ComponentType.Graphical)
    .Where(c => !c.Component.Implementations.Any(i => i.ModelType == "PCBLIB"))
    .Select(c => c.Designator).ToList();
Console.WriteLine($"Duplicates: {string.Join(", ", design.DuplicateDesignators)}; missing sheets: {string.Join(", ", design.MissingDocuments)}");
```

`PhysicalComponent` merges the parts of a multi-part component and resolves its `Comment` against
the sheet and project. More in [projects and netlists](projects-and-netlists.md).

## Limits

- **No ERC.** There is no electrical rules check: no pin-type conflict matrix, no check of driven
  inputs or power pins. The netlist gives you the connections to write such rules yourself.
- **No annotation or footprint search.** The library does not renumber designators, and it only
  knows the footprint libraries you open (not Altium's installed, vault or managed libraries).
- **Compiler parity.** `ProjectHierarchy` reports duplicate and unannotated designators, missing
  sheets and hierarchy errors, not Altium's full list of compiler messages.

[Back to the index](README.md)
