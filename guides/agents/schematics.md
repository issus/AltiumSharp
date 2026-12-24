# Creating schematics

Draw a schematic sheet (`.SchDoc`) in code: place symbols from a `.SchLib`, wire their pins, add
power ports, net labels and junctions, then check the connectivity before saving. To place parts
from a database library, see [database libraries](database-libraries.md). To make the symbols
themselves, see [symbols](symbols.md).

## Place symbols from a library

`SchDocument.PlaceComponent` copies a library symbol onto the sheet as Altium Designer places
one. It turns and mirrors the graphics, gives everything new unique ids, merges the symbol's
fonts into the sheet, and positions the designator and comment beside the body.

```csharp
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Passives.SchLib");
var resistor = symbols["RESISTOR"]!;

var sheet = new SchDocument();
var r1 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(3000)),
    new SchPlacementOptions { Designator = "R1", Orientation = 3, SourceLibraryName = "Passives.SchLib" });
var r2 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2300)),
    new SchPlacementOptions { Designator = "R2", Orientation = 3, SourceLibraryName = "Passives.SchLib" });
```

| `SchPlacementOptions` | Default | Meaning |
|-----------------------|---------|---------|
| `Designator` | `null` | `"R1"`; null keeps the symbol's unannotated `R?` |
| `Orientation` | `0` | Quarter turns counter-clockwise, 0–3 (3 = 90° clockwise) |
| `IsMirrored` | `false` | Mirror left to right, after turning |
| `PartId` | `1` | The part of a multi-part symbol to show |
| `SourceLibraryName` | `null` | The library file name recorded on the part |
| `AutoPositionParameters` | `true` | Place Designator and Comment beside the body as Altium does |

- **Location.** The symbol's origin (0,0) lands at `location`. Keep locations on the 100-mil
  grid (or 50 mils) so pins land on grid and wires meet them exactly.
- **Designators.** You choose them; there is no annotation tool. Keep them unique per sheet and
  project.
- **Lookups.** `symbols[name]` finds a symbol by its library name and returns null when there is
  none.

## Start from a template

`AltiumLibrary.CreateSchDocFromTemplateAsync` makes a new sheet from an Altium template
(`.SchDot`): its size, grids, fonts, border, title block, logo and parameters. The title block's
`=Title` and similar fields show the sheet's parameters, so set those to fill it in. A value the
template gives (an engineer's name, say) is already there.

```csharp
var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync("Company A3.SchDot");
foreach (var parameter in sheet.Parameters.Cast<SchParameter>())
{
    parameter.Value = parameter.Name switch
    {
        "Title" => "Power Supply",
        "Revision" => "A",
        "SheetNumber" => "1",
        _ => parameter.Value,
    };
}
await sheet.SaveAsync("Power Supply.SchDoc");
```

The template's graphics are in `sheet.Templates[0].OwnedPrimitives`, not in `sheet.Labels`,
`sheet.Lines` and so on. The sheet records the template's full path, which Altium uses to update
the sheet from it; opening the sheet does not need the template.

## Place the parts of a multi-part component

Each placed part is its own component: a copy of the whole symbol that shows one part. Altium ties
the parts of one package together only by their designator, so place each part with its `PartId`
and the same `Designator`:

```csharp
var gate = symbols["74HC00"]!;
sheet.PlaceComponent(gate, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
    new SchPlacementOptions { PartId = 1, Designator = "U1" });
sheet.PlaceComponent(gate, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(1000)),
    new SchPlacementOptions { PartId = 2, Designator = "U1" });
```

A placed part holds the pins of every part. Only those whose `OwnerPartId` is its
`CurrentPartId` are drawn and connected, plus those with `OwnerPartId` 0, which are shared by
all parts.

## Find where a pin connects

A pin's `Location` is where it meets the symbol's body. Its electrical end, where wires attach,
is `Length` further out in the pin's `Orientation`. After placement, both are in sheet
coordinates.

```csharp
static CoordPoint PinTip(SchPin pin) => pin.Orientation switch
{
    PinOrientation.Right => new CoordPoint(pin.Location.X + pin.Length, pin.Location.Y),
    PinOrientation.Left => new CoordPoint(pin.Location.X - pin.Length, pin.Location.Y),
    PinOrientation.Up => new CoordPoint(pin.Location.X, pin.Location.Y + pin.Length),
    _ => new CoordPoint(pin.Location.X, pin.Location.Y - pin.Length),
};

static SchPin Pin(SchComponent part, string designator) => part.Pins.Cast<SchPin>()
    .First(p => p.Designator == designator && (p.OwnerPartId <= 0 || p.OwnerPartId == part.CurrentPartId));
```

## Wire pins together

A wire connects to a pin only where one of its vertices lies exactly on the pin's electrical
end. `From` starts the wire and each `To` adds a vertex, so a wire with a corner is
`From(a).To(corner).To(b)`.

```csharp
var mid = PinTip(Pin(r1, "2"));
var lower = PinTip(Pin(r2, "1"));
sheet.AddPrimitive(SchWire.Create()
    .From(mid.X, mid.Y)
    .To(lower.X, lower.Y)
    .Build());
```

## Power ports, net labels and junctions

A power port or net label names the net at the point it sits on. Power ports of the same name
are one net everywhere in the project. Net labels of the same name are one net on the sheet;
whether they reach other sheets depends on the project's net-identifier scope.

```csharp
var top = PinTip(Pin(r1, "1"));
var bottom = PinTip(Pin(r2, "2"));
sheet.AddPrimitive(SchPowerObject.Create("VCC").At(top.X, top.Y).Style(PowerPortStyle.Bar).Build());
sheet.AddPrimitive(SchPowerObject.Create("GND").At(bottom.X, bottom.Y).Style(PowerPortStyle.PowerGround).Rotation(270).Build());
sheet.AddPrimitive(SchNetLabel.Create("VOUT").At(mid.X, mid.Y).Build());
```

When a wire ends on the middle of another wire, add a junction there, as Altium does:

```csharp
var tap = new CoordPoint(mid.X, Coord.FromMils(2450));
sheet.AddPrimitive(SchWire.Create().From(tap.X, tap.Y).To(tap.X + Coord.FromMils(500), tap.Y).Build());
sheet.AddPrimitive(SchJunction.Create().At(tap.X, tap.Y).Build());
```

- **Styles.** `PowerPortStyle` (in `OriginalCircuit.Eda.Enums`): `Bar`, `Arrow`, `Circle`,
  `Wave`, `PowerGround`, `SignalGround`, `Earth` and the GOST styles. Rotate a ground symbol
  with `Rotation(270)` so it hangs down.
- **More objects.** Ports (`SchPort`), sheet symbols (`SchSheetSymbol`), buses and no-ERC
  markers (`SchNoErc`) are added the same way with `AddPrimitive`. See the
  [API reference](../../API-REFERENCE.md#schematic-document-schdoc).

## Number the parts

Place parts without a `Designator` and they keep the library's unannotated one (`IC?`, `C?`).
`Annotate` numbers them as Altium's Annotate Schematics does by default: each prefix from 1, in
rows from the top of the sheet, each from left to right, skipping numbers already used.

```csharp
var r4 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(3000), Coord.FromMils(3000)));   // R?
foreach (var part in sheet.Annotate())
    Console.WriteLine(part.Designator);   // R4: R1 to R3 are taken
```

For a project, pass the designators the other sheets use (`SchAnnotateOptions.Taken`). Give the
parts of a multi-part component their shared designator when you place them; `Annotate` numbers
each placed part on its own.

## Connect a pin to a net in one call

`ConnectPower` and `ConnectNetLabel` draw a short wire out from a pin's end, along the pin,
and put a power port or net label at its end. Ports point away from the part, so ports on
neighbouring pins don't overlap, and a label's wire is long enough for its name. Name the pin by
its designator, or by its name when no pin has that designator:

```csharp
var r3 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(3000)),
    new SchPlacementOptions { Designator = "R3", Orientation = 3, SourceLibraryName = "Passives.SchLib" });
sheet.ConnectPower(r3, "1", "VCC");              // a bar, 200 mil above pin 1
sheet.ConnectNetLabel(r3, "2", "VSENSE");        // a wire down from pin 2, labelled
var pin = sheet.FindPin(r3, "2");                // the pin itself
```

- **Ground.** A net whose name contains `GND` gets the ground symbol; set
  `SchConnectOptions.PowerStyle` for another symbol and `StubLength` for another length.
- **Space the parts.** The wires and ports reach about 500 mil out from each pin's end; leave
  that much room between parts, or the ports of one part land on another.
- **Pin names.** Check what a library calls its pins before connecting by name: one LED's pins
  are `A` and `K`, another's `1` and `2` with pin 1 the anode.

## Check the connectivity, then save

Build the sheet's netlist to check that every pin landed on the net you meant before saving.
Pins left on no wire appear in `UnconnectedPins`.

```csharp
var netlist = SchematicNetlistBuilder.Build(sheet);
Console.WriteLine(netlist.NetForPin("R1", "2")?.Name);   // VOUT
foreach (var net in netlist.Nets)
    Console.WriteLine($"{net.Name}: {string.Join(", ", net.Pins.Select(p => p.Key))}");
foreach (var pin in netlist.UnconnectedPins)
    Console.WriteLine($"Unconnected: {pin.Key}");

await sheet.SaveAsync("Divider.SchDoc");
```

`SchematicNetlistBuilder` is in `OriginalCircuit.Altium.Connectivity`. For a whole project,
with sheets joined by ports and sheet entries, see
[projects and netlists](projects-and-netlists.md). To look at the sheet, render it (see
[visualisation](visualisation.md)).

## Limits

- **No layout.** Nothing places parts or routes wires between them: you choose every location
  and wire vertex (`ConnectPower` and `ConnectNetLabel` draw only a pin's own stub). A 100-mil
  grid keeps the arithmetic simple.
- **Exact endpoints.** A wire that misses a pin's end by any amount is not connected.
  `NetlistOptions.Tolerance` can loosen the check, but Altium will not.
- **No annotation or ERC.** Designators are whatever you give, and there are no electrical
  rule checks beyond what the netlist reports.
- **Templates only for new sheets.** `new SchDocument()` is saved with the sheet settings and the
  empty, hidden sheet parameters (`Title`, `SheetNumber`, ...) Altium gives a new sheet. To use a
  template, [start from it](#start-from-a-template): nothing applies one to a sheet that exists.

[Back to the index](README.md)
