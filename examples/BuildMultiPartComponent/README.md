# Building and placing a multi-part schematic component

A multi-part (multi-unit) component is one physical package drawn as several independent
symbols — e.g. a dual gate placed as part A and part B. The package is one `SchComponent`
with `PartCount > 1`; each child primitive carries an `OwnerPartId` that says which part
it belongs to.

The complete, compiling source for this guide is [Program.cs](Program.cs).

## Run

```bash
dotnet run --project examples/BuildMultiPartComponent
```

## What it shows

```csharp
var gate = new SchComponent { Name = "DUAL_GATE", PartCount = 2, DesignatorPrefix = "U" };

for (var part = 1; part <= 2; part++)
{
    gate.AddRectangle(new SchRectangle { /* corners, color */ OwnerPartId = part });

    var pin = SchPin.Create("1").WithName("A")
        .At(Coord.FromMm(-5.08), Coord.FromMm(2.54))      // on the body's left edge
        .Length(Coord.FromMm(2.54)).Orient(PinOrientation.Left)
        .Electrical(PinElectricalType.Input).Build();
    pin.OwnerPartId = part;            // the pin builder doesn't set this — set it after Build()
    gate.AddPin(pin);
}
```

A pin's location is where it meets the body. It runs its length in its orientation, away from
the body, and wires connect at that far end.

`OwnerPartId` lives on every schematic primitive (`SchPin`, `SchRectangle`, …) but not on
the builders, so set it on the built object.

## Placing the parts on a sheet

On a schematic sheet every placed part is its own component: a copy of the whole symbol
that shows only one part (its `CurrentPartId`). Altium ties the parts of one package
together by their shared designator, so place each part with `PlaceComponent`, giving each
its `PartId` and the same `Designator` (here `symbol` is the DUAL_GATE read back from
MultiPart.SchLib, and `Mils` makes a point from mils):

```csharp
var sheet = new SchDocument();
var partA = sheet.PlaceComponent(symbol, Mils(1000, 1000),
    new SchPlacementOptions { PartId = 1, Designator = "U1", SourceLibraryName = "MultiPart.SchLib" });
var partB = sheet.PlaceComponent(symbol, Mils(2000, 1000),
    new SchPlacementOptions { PartId = 2, Designator = "U1", SourceLibraryName = "MultiPart.SchLib", IsMirrored = true });
await sheet.SaveAsync("MultiPart.SchDoc");
```

Each part is placed, turned (`Orientation`, 0–3 quarter turns counter-clockwise) and
mirrored on its own. Its Designator and Comment are positioned beside that part's body,
as Altium positions them. Pins drawn on part 1 only (the shared VCC and GND here) appear
only where part 1 is placed. A `PartId` outside 1 to `PartCount` throws
`ArgumentOutOfRangeException`.

## Sample output

```
Built DUAL_GATE: PartCount = 2

In memory:
  Part 1: 5 pins (1:A, 2:B, 3:Y, 14:VCC, 7:GND)
  Part 2: 3 pins (4:A, 5:B, 6:Y)

Reloaded from MultiPart.SchLib (PartCount = 2):
  Part 1: 5 pins (1:A, 2:B, 3:Y, 14:VCC, 7:GND)
  Part 2: 3 pins (4:A, 5:B, 6:Y)

Placed on MultiPart.SchDoc:
  U1 part 1 of 2 at (1000, 1000) mil: 1:A, 2:B, 3:Y, 14:VCC, 7:GND
  U1 part 2 of 2 at (2000, 1000) mil, mirrored: 4:A, 5:B, 6:Y
```

The save/reload confirms the per-part assignment survives the round-trip: pins come back
split across their parts exactly as built. On the sheet, the two placed components share
designator U1 and each shows only its own part's pins.

## Notes

- `PartCount` and per-pin `OwnerPartId` both round-trip through the SchLib writer/reader.
- Pins with `OwnerPartId` left at its default are written as part 1 (parts are 1-based).
- Nothing checks that the parts of one package share a designator; as in Altium, that is
  up to you. Place a part again with a different designator and it is a second package.

See the [guides index](../../guides/README.md) for the full set of examples.
