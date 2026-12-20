# Routing a board in code

How to finish a board's copper from code: the design rules that set widths, vias and clearances,
routing tracks and vias from pad to pad, pouring polygons, and checking the result for unrouted
connections, shorts and clearance errors before Altium Designer opens it. Start the board and place
its parts as in [Boards](pcb-documents.md) and [Schematic to board](schematic-to-board.md).

## Design rules

A board's rules (`board.Rules`) say how wide tracks are, what vias look like and how far apart copper
of different nets must be. A new blank board has Altium's defaults: 10 mil tracks (minimum, preferred
and maximum), 50 mil vias with 28 mil holes, 10 mil clearance. Ask which rule applies to something,
on the board or about to be, as Altium picks it:

```csharp
var width = board.FindRule<PcbWidthRule>(new PcbTrack { Net = "3V3", Layer = 1 });   // the rule a 3V3 track on top gets
var via = board.FindRule<PcbRoutingViasRule>(new PcbVia { Net = "GND" });
var gap = board.FindClearanceRule(new PcbTrack { Net = "3V3" }, new PcbPad { Net = "GND" });
Console.WriteLine($"{width!.PreferredWidth.ToMm()} mm tracks, {via!.Width.ToMm()} mm vias, {gap!.Gap.ToMm()} mm apart");
```

Add a rule for some nets ahead of the board's broad ones, as Altium's rules editor does:

```csharp
board.AddRuleFirst(new PcbWidthRule
{
    Name = "Power",
    Scope1Expression = "InNet('VIN') OR InNet('3V3') OR InNet('GND')",
    MinLimit = Coord.FromMm(0.25),
    PreferredWidth = Coord.FromMm(0.5),
    MaxLimit = Coord.FromMm(1.5),
});
```

- Of the enabled rules of a kind whose scope takes the object in, the one with the highest priority
  (lowest `Priority` number) applies. `AddRuleFirst` gives the new rule priority 1 and moves the
  others of its kind down; it sets `RuleKind` from the type, a unique `Name` and a fresh `UniqueId`.
- `FindClearanceRule(a, b)` wants one object in each scope (either way round) and checks the rule's
  `NetScope`: `DifferentNets`, `SameNet` or `AnyNet`.
- `board.ScopeMatches(scope, primitive)` tests a scope. It understands `All`, `InNet`, `InNetClass`,
  `InDifferentialPair`, `InDifferentialPairClass`, `InComponent`, `InComponentClass`, `HasFootprint`,
  `InPadClass`, `OnLayer`, `ExistsOnLayer`, `IsTrack`, `IsArc`, `IsVia`, `IsPad`, `IsFill`,
  `IsRegion`, `IsPolygon`, `IsText`, `IsSMDPad`, `IsThruPad`, `InPoly`, `InNamedPolygon`,
  `IsKeepOut` and `InAnyComponent`, joined by `AND`, `OR`, `NOT` and parentheses. Another term
  throws `NotSupportedException`, and `FindRule` passes over a rule that uses one.
- `OnLayer` takes Altium's layer names (`'Top Layer'`, `'Mid-Layer 1'`), the short ones (`'TOP'`,
  `'MID1'`) and the board's own stack names (`'Layer 1'`). A via or through-hole pad is on the
  multi-layer: `ExistsOnLayer` finds it on each copper layer it reaches.

## Route from pad to pad

`Route` starts at a pad, on its net. Each `To` adds tracks on the current layer; `Via` adds a via and
goes on on another layer. Tracks take the preferred width of the Width rule for the net and layer,
vias the size and hole of the RoutingVias rule.

```csharp
var c1 = board.FindPad("C1", "1")!;                        // part designator, pad designator
var ic1 = board.FindPad("IC1", "1")!;
var route = board.Route(c1)                                 // on c1's net, on its layer
    .To(new CoordPoint(Coord.FromMm(11.5), Coord.FromMm(10.7)))
    .To(ic1, PcbBend.VerticalFirst);                        // up or down, then across, ending on the pad

var gnd = board.Route(board.FindPad("C1", "2")!)
    .To(new CoordPoint(Coord.FromMm(9), Coord.FromMm(8.3)))
    .Via(32);                                               // a via to the bottom layer, where the GND pour is
Console.WriteLine($"{route.Tracks.Count} tracks at {route.Width.ToMm()} mm; via {gnd.Vias[0].Diameter.ToMm()} mm");
```

- `PcbBend` turns a corner on the way: `HorizontalFirst`, `VerticalFirst`, `DiagonalFirst` (45
  degrees, then straight: Altium's 45-degree routing) or `DiagonalLast`. `Direct` (the default) is
  one straight track.
- Set `route.Width` for different tracks, `route.Layer` to change layer without a via (it resets
  the width from the rule).
- `To(pad)` checks the pad is on the route's net and reaches its layer, and throws
  `InvalidOperationException` if not. A through-hole pad is on every layer; start on another with
  `board.Route(pad, layer: 32)`. `board.Route(point, net, layer)` starts anywhere.
- Vias run from the top copper layer to the bottom. Every track and via is added to the board as
  it is drawn; `route.Tracks` and `route.Vias` list them.
- Nothing checks the route against other copper as it goes.

## Limits

- **Rules about one or two objects.** Rules for lengths, fanout and testpoints are read and saved, not
  applied.

[Back to the index](README.md)
