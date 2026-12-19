# Creating schematic symbols (SchLib)

How to build schematic symbols in code and save them to a `.SchLib`: the body, pins and where they
connect, parameters, footprint links, multi-part symbols, text, and a rendered preview to check.
Units, namespaces and opening files are in [start-here.md](start-here.md).

## Make a library and a symbol

A `SchLibrary` holds symbols (`SchComponent`). A new `SchComponent` starts with Altium's defaults
(one part, pale yellow body colour, dark red outline), so set only what differs.

```csharp
var library = new SchLibrary();
var symbol = new SchComponent
{
    Name = "LM358",
    Description = "Dual operational amplifier",
    DesignatorPrefix = "U",
    Comment = "LM358",
};
library.Add(symbol);
```

- `Name` is the library reference: unique in the library, set before `Add`.
- `DesignatorPrefix = "U"` is saved as the `Designator` parameter `U?`. `Comment` is saved as the
  `Comment` parameter. After reading back, `symbol.Designator` is `"U?"`.
- The symbol's origin (0, 0) is where it is placed on a sheet. Keep it on a pin end or the body's
  centre, on the grid.

## Body rectangle

Draw the body around the origin. A new `SchRectangle` is filled pale yellow with a dark red border,
as in Altium.

```csharp
symbol.AddRectangle(new SchRectangle
{
    Corner1 = new CoordPoint(Coord.FromMils(-300), Coord.FromMils(-300)),
    Corner2 = new CoordPoint(Coord.FromMils(300), Coord.FromMils(300)),
});
```

- Schematics are drawn in mils on a 100 mil grid. Put body edges on multiples of 100 mil so the pins
  on them end on the grid.
- Colours are Win32 BGR integers (`0x0000FF` is red): `Color`, `FillColor`, `IsFilled`,
  `LineWidth`.
- Other graphics: `SchLine`, `SchPolyline`, `SchPolygon`, `SchArc`, `SchEllipse`, `SchBezier`,
  `SchRoundedRectangle` (see [Schematic Fluent Builders](../../API-REFERENCE.md#schematic-fluent-builders)).

## Pins

`SchPin.Create(designator)` returns a builder. The pin's `Location` is its **inner end**, where it
meets the body. `Orientation` is the direction the pin points, away from the body. Wires connect at
the **outer end**: `Location` moved `Length` in that direction.

```csharp
symbol.AddPin(SchPin.Create("3").WithName("IN+")
    .At(Coord.FromMils(-300), Coord.FromMils(100))   // the inner end, on the body's left edge
    .Length(Coord.FromMils(200))
    .Orient(PinOrientation.Left)                     // points left: wires connect at (-500, 100)
    .Electrical(PinElectricalType.Input)
    .Build());
symbol.AddPin(SchPin.Create("1").WithName("OUT")
    .At(Coord.FromMils(300), Coord.FromMils(0))
    .Length(Coord.FromMils(200))
    .Orient(PinOrientation.Right)                    // points right: wires connect at (500, 0)
    .Electrical(PinElectricalType.Output)
    .Build());
```

- Pins on the left edge point `Left`, on the right edge `Right`, on the top `Up`, on the bottom
  `Down`. A pin pointing into the body is the commonest mistake: its wire end lands on the body edge.
- The designator ("3") is the pad number it maps to in the footprint; the name ("IN+") is the signal.
- Lengths are usually 200 or 300 mil. Default electrical type is `Passive`; others are `Input`,
  `Output`, `InputOutput`, `OpenCollector`, `OpenEmitter`, `HiZ` and `Power`.
- `.HideName()` / `.HideDesignator()` hide the texts (for a resistor's pins, say).
- `PinElectricalType` needs the alias in [start-here.md](start-here.md#namespaces) when
  `OriginalCircuit.Eda.Enums` is imported.

To find where each pin connects (to check it lands on the grid, or to draw wires to it on a sheet):

```csharp
foreach (var pin in symbol.Pins.Cast<SchPin>())
{
    var end = pin.Orientation switch
    {
        PinOrientation.Right => new CoordPoint(pin.Location.X + pin.Length, pin.Location.Y),
        PinOrientation.Left => new CoordPoint(pin.Location.X - pin.Length, pin.Location.Y),
        PinOrientation.Up => new CoordPoint(pin.Location.X, pin.Location.Y + pin.Length),
        _ => new CoordPoint(pin.Location.X, pin.Location.Y - pin.Length),
    };
    Console.WriteLine($"{pin.Designator} {pin.Name}: wires connect at ({end.X.ToMils()}, {end.Y.ToMils()}) mil");
}
```

## Pins from a table, on the 100 mil grid

Generate the body and pins from a pin list. Rows are 100 mil apart, and the body edges sit at
multiples of 100 mil, so every pin end lands on the grid.

```csharp
var regulator = new SchComponent { Name = "LDO-5", DesignatorPrefix = "U", Comment = "LDO-5" };
var leftPins = new[] { ("1", "VIN", PinElectricalType.Power), ("3", "EN", PinElectricalType.Input) };
var rightPins = new[] { ("5", "VOUT", PinElectricalType.Power), ("4", "NC", PinElectricalType.Passive) };
var rows = Math.Max(leftPins.Length, rightPins.Length);
regulator.AddRectangle(new SchRectangle
{
    Corner1 = new CoordPoint(Coord.FromMils(-300), Coord.FromMils(100)),
    Corner2 = new CoordPoint(Coord.FromMils(300), Coord.FromMils(-100 * rows)),
});
for (var side = 0; side < 2; side++)
{
    var pins = side == 0 ? leftPins : rightPins;
    for (var row = 0; row < pins.Length; row++)
    {
        var (designator, name, type) = pins[row];
        regulator.AddPin(SchPin.Create(designator).WithName(name)
            .At(Coord.FromMils(side == 0 ? -300 : 300), Coord.FromMils(-100 * row))
            .Length(Coord.FromMils(200))
            .Orient(side == 0 ? PinOrientation.Left : PinOrientation.Right)
            .Electrical(type)
            .Build());
    }
}
library.Add(regulator);
```

- Conventions (inputs left, outputs right, power top, ground bottom) are yours to choose.
- Leave a blank row between pin groups by skipping a row index.

## Hidden power pins

Set `IsHidden` on a pin to keep it in the symbol without drawing it.

```csharp
var gnd = SchPin.Create("2").WithName("GND")
    .At(Coord.FromMils(0), Coord.FromMils(-200)).Length(Coord.FromMils(200))
    .Orient(PinOrientation.Down).Electrical(PinElectricalType.Power).Build();
gnd.IsHidden = true;                                 // not drawn on the symbol or the sheet
regulator.AddPin(gnd);
```

- The pin's "connect to" net (`SchPin.HiddenNetName`) is not saved in a `.SchLib` by this library,
  so a hidden pin saved here is connected to nothing. Prefer visible power pins, or shared power
  pins in part 0 (see [multi-part symbols](#multi-part-symbols)).

## Parameters

The Designator and Comment parameters come from `DesignatorPrefix` and `Comment`. Add any others
with `SchParameter.Create`. New parameters are hidden; `.Visible()` shows one at its `At` point.

```csharp
symbol.Comment = "=Value";                           // show the Value parameter as the comment
symbol.AddParameter(SchParameter.Create("Value").WithValue("LM358").Build());
symbol.AddParameter(SchParameter.Create("Manufacturer Part Number").WithValue("LM358DR").Build());
symbol.AddParameter(SchParameter.Create("Supply").WithValue("3-32 V")
    .At(Coord.FromMils(-300), Coord.FromMils(-400)).Visible().Build());
```

- `"=Value"` is Altium's reference to another parameter. After reading back, `symbol.Comment` is the
  raw `"=Value"`; `symbol.GetResolvedComment()` gives `"LM358"`.
- Read a parameter with `symbol.GetParameterValue("Value")` or `symbol.FindParameter("Value")`
  (names compare case-insensitively).
- Parameter names are free text. BOM tools usually expect names such as `Manufacturer`,
  `Manufacturer Part Number` or `Value`; the library does not enforce any.

## Footprint links

`AddFootprint` links the symbol to a footprint by name, as the Models list in Altium does. The first
footprint link becomes the current one.

```csharp
symbol.AddFootprint("SOIC127P600X175-8N", "Footprints.PcbLib", "SOIC-8");
symbol.AddFootprint("DIP794W53P254L959H508Q8N", description: "DIP-8");   // an alternative, not current
```

- The first argument must match the footprint's `Name` in the PcbLib exactly. The library path is
  optional; without it Altium searches its available libraries.
- Pin designators must match the footprint's pad designators; nothing checks this.
- Links are `symbol.Implementations` (`SchImplementation`, `ModelType` `"PCBLIB"`, `IsCurrent`).
  `SchImplementation.Footprint(...)` makes one without adding it.

## Multi-part symbols

A package with several identical units (a dual op-amp) is one symbol with `PartCount` > 1. Every pin
and graphic has an `OwnerPartId`: 1, 2, ... for its part, or 0 for "part zero", which is drawn in
every part.

```csharp
var dual = new SchComponent { Name = "LM358", DesignatorPrefix = "U", Comment = "LM358", PartCount = 2 };
void AddPin(int part, string designator, string name, int x, int y, PinOrientation direction, PinElectricalType type)
{
    var pin = SchPin.Create(designator).WithName(name).At(Coord.FromMils(x), Coord.FromMils(y))
        .Length(Coord.FromMils(200)).Orient(direction).Electrical(type).Build();
    pin.OwnerPartId = part;                          // the builder leaves it unset, which means part 1
    dual.AddPin(pin);
}
var parts = new[] { (Plus: "3", Minus: "2", Out: "1"), (Plus: "5", Minus: "6", Out: "7") };
for (var part = 1; part <= parts.Length; part++)
{
    dual.AddRectangle(new SchRectangle
    {
        Corner1 = new CoordPoint(Coord.FromMils(-400), Coord.FromMils(-300)),
        Corner2 = new CoordPoint(Coord.FromMils(400), Coord.FromMils(300)),
        OwnerPartId = part,
    });
    AddPin(part, parts[part - 1].Plus, "+", -400, 100, PinOrientation.Left, PinElectricalType.Input);
    AddPin(part, parts[part - 1].Minus, "-", -400, -100, PinOrientation.Left, PinElectricalType.Input);
    AddPin(part, parts[part - 1].Out, "OUT", 400, 0, PinOrientation.Right, PinElectricalType.Output);
}
AddPin(0, "8", "V+", 0, 300, PinOrientation.Up, PinElectricalType.Power);       // part 0: drawn in every part
AddPin(0, "4", "V-", 0, -300, PinOrientation.Down, PinElectricalType.Power);
library.Add(dual);
```

- Anything added without an `OwnerPartId` (pins, rectangles, labels) goes to part 1. Set it on
  every graphic of parts 2 and up, or they appear only on part 1.
- Each part is drawn around the same origin; on a sheet each placed part is its own component
  sharing the designator (see [schematics](schematics.md)).
- Parameters and footprint links belong to the whole symbol, not a part.

## Text labels

`SchLabel` is free text in the symbol. `library.AddFont` returns a font id to use for it.

```csharp
var bold = library.AddFont("Arial", 10, bold: true);  // a font id for the label
symbol.AddLabel(new SchLabel
{
    Text = "OP AMP",
    Location = new CoordPoint(Coord.FromMils(-250), Coord.FromMils(200)),
    FontId = bold,
});
```

- `Location` is the text's anchor, bottom-left by default (`Justification`). `Rotation` is in
  degrees. Font 1 (Times New Roman 10) is the default.

## Save, read back and render a preview

Save, open the file again, and check what was read. Then render the symbol to a PNG and look at it:
pins on the outside of the body, names inside, nothing overlapping.

```csharp
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Rendering;

await library.SaveAsync("Symbols.SchLib");

var reread = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Symbols.SchLib");
var check = (SchComponent)reread["LM358"]!;
Console.WriteLine($"{check.Name}: {check.PartCount} part(s), designator {check.Designator}, comment {check.Comment}");
foreach (var pin in check.Pins.Cast<SchPin>())
    Console.WriteLine($"  part {pin.OwnerPartId}, pin {pin.Designator} {pin.Name} ({pin.ElectricalType}) at ({pin.Location.X.ToMils()}, {pin.Location.Y.ToMils()}) mil pointing {pin.Orientation}");

check.CurrentPartId = 2;                             // the part to draw
await new RasterRenderer().RenderAsync(check, "LM358-B.png", new RenderOptions { Width = 600, Height = 600 });
```

- The preview draws one part (`CurrentPartId`, default 1) plus part 0, without the symbol's
  parameters (they show once it is placed on a sheet). Hidden pins are not drawn.
- `SvgRenderer` (in `OriginalCircuit.Altium.Rendering.Svg`) writes SVG the same way.
- Each new pin, rectangle, label and symbol gets a random `UniqueId` when constructed, so running
  the same code twice writes different files even with `SchLibrary.DeterministicSeed` set, unless
  you set each `UniqueId` yourself (see
  [Deterministic Output](../../API-REFERENCE.md#deterministic-output)).

## Limits

- No checks: nothing finds pins off the grid, pins pointing into the body, overlapping pins,
  duplicate pin designators, or pins with no matching footprint pad. Read back and render to check.
- No ERC (electrical rules check) in the library.
- A hidden pin's "connect to" net (`HiddenNetName`) is not saved in a `.SchLib`.
- No copy method for a symbol or its primitives within a library; to place a symbol on a sheet use
  `SchDocument.PlaceComponent`, which copies it (see [schematics](schematics.md)).
- IEEE pin symbols (dot, clock, ...) are the pin's `SymbolInnerEdge` / `SymbolOuterEdge` /
  `SymbolInside` / `SymbolOutside` codes; there is no named enum for them.

Back to [the index](README.md).
