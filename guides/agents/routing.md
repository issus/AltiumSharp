# Routing a board in code

How to finish a board's copper from code: the design rules that set widths, vias and clearances,
routing tracks and vias from pad to pad, pouring polygons, and checking the result for unrouted
connections, shorts and clearance errors before Altium Designer opens it. Start the board and place
its parts as in [Boards](pcb-documents.md) and [Schematic to board](schematic-to-board.md).

To lay out or route more than a few nets, use OriginalCircuit.Eda.Layout, which works on this library's boards: an autorouter,
length tuning, placement, copying of repeated channels, and `eda-layout`, a command-line tool that checks a board and edits it
from a list without any code. Its [guides for agents](https://github.com/issus/OriginalCircuit.Eda.Layout/blob/main/guides/agents/README.md)
tell how to lay out and route a whole board with it, with every parameter, edit and check.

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
  `NetScope`: `DifferentNets`, `SameNet` or `AnyNet`. Its `GapBetween(a, b)` gives the gap for the
  pair: the rule's clearance-matrix entry for their kinds (track and through-hole pad, say), or `Gap`.
- `board.ScopeMatches(scope, primitive)` tests a scope. It understands `All`, `InNet`, `InNetClass`,
  `InDifferentialPair`, `InDifferentialPairClass`, `InComponent`, `InComponentClass`, `HasFootprint`,
  `InPadClass`, `OnLayer`, `ExistsOnLayer`, `IsTrack`, `IsArc`, `IsVia`, `IsPad`, `IsFill`,
  `IsRegion`, `IsPolygon`, `IsText`, `IsSMDPad`, `IsThruPad`, `InPoly`, `InNamedPolygon`,
  `IsKeepOut` and `InAnyComponent`, joined by `AND`, `OR`, `NOT` and parentheses. Another term
  throws `NotSupportedException`, and `FindRule` passes over a rule that uses one.
- `OnLayer` takes Altium's layer names (`'Top Layer'`, `'Mid-Layer 1'`), the short ones (`'TOP'`,
  `'MID1'`) and the board's own stack names (`'Layer 1'`). A via or through-hole pad is on the
  multi-layer: `ExistsOnLayer` finds it on each copper layer it reaches.

## Fab and house rules

A `PcbRuleSet` holds a fabricator's limits and your house rules, built once and applied to any
board. `ForFab` makes the rules a fabricator's capabilities ask for; the other methods add one rule
each, for everything or for what a scope takes in.

```csharp
var fab = new PcbFabCapabilities
{
    MinTrackWidth = Coord.FromMm(0.127), PreferredTrackWidth = Coord.FromMm(0.2),
    MinClearance = Coord.FromMm(0.127),
    MinViaHole = Coord.FromMm(0.3), MinAnnularRing = Coord.FromMm(0.15),
    PreferredViaDiameter = Coord.FromMm(0.6), PreferredViaHole = Coord.FromMm(0.3),
    MinHoleToHole = Coord.FromMm(0.5), MinHoleToCopper = Coord.FromMm(0.2), MinBoardEdgeClearance = Coord.FromMm(0.3),
    SolderMaskExpansion = Coord.FromMm(0.05), MinSolderMaskSliver = Coord.FromMm(0.1),
};
var house = PcbRuleSet.ForFab(fab)
    .DirectConnectVias()                                       // no thermals on vias (pours and planes)
    .TentVias()
    .PolygonConnect(PcbConnectStyle.Relief, airGap: Coord.FromMm(0.25))
    .Width(Coord.FromMm(0.3), Coord.FromMm(0.5), Coord.FromMm(3), scope: "InNetClass('Power')", name: "Power")
    .Clearance(Coord.FromMm(0.5), scope: "InNetClass('HV')", name: "HV");
board.ApplyRules(house);
```

- `ApplyRules` replaces the board's rule of the same kind and scopes (it keeps that rule's name,
  priority and id unless you name it), or adds one. Added rules with a scope go above the board's
  rules of their kind, in the order you gave them, so they win; added rules for `All` go below, as
  catch-alls. Each board gets its own copies, so one set serves many boards.
- `TentVias` and `SolderMaskExpansion` hold for new vias. Call `board.ApplyMaskRules()` afterwards to bring the
  board's vias in line.
- Rules: `Clearance`, `BoardOutlineClearance`, `Width`, `Vias`, `HoleSize`, `AnnularRing`,
  `HoleToHoleClearance`, `SolderMaskExpansion` (with `tented`), `TentVias`, `PasteMaskExpansion`,
  `MinimumSolderMaskSliver`, `SilkToSolderMaskClearance`, `SilkToSilkClearance`, `PolygonConnect`,
  `PlaneConnect`, `PlaneClearance` and `DirectConnectVias`; `Add(rule)` adds any `PcbRule`.
- `ForFab` leaves out what you don't give. A via's smallest diameter is the hole and twice the
  annular ring when not given; tracks route at the preferred width (10 mil or the narrowest, when not
  given) up to 3 mm.
- `MinHoleToCopper` is the gap from the edge of any drilled hole to copper of another net, which makers
  want larger than the gap between tracks. It goes into the clearance rule (`PcbClearanceRule.HoleToCopper`);
  a clearance rule without it keeps copper from bare holes by its plain `Gap` only.
- `PcbRuleSet.From(templateBoard, rule => ...)` copies a board's rules, such as a house template set
  up in Altium, to apply to new boards. `Include(otherSet)` joins two sets.
- Altium's per-object PolygonConnect form (its rule editor's Advanced mode) is read and kept:
  `ThroughHolePads`, `SmdPads` and `Vias` on `PcbPolygonConnectRule`; pours follow each.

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
- Nothing checks the route against other copper as it goes: [check the copper](#check-the-copper)
  when the routing is done.

## Pour polygons

A polygon (`PcbPolygon`) is an outline; its copper is what pouring makes of it. `Pour` pours one as
Altium does, `PourAll` all of them:

```csharp
var gnd = new PcbPolygon { Name = "GND_Bottom", Layer = 32, Net = "GND" };   // Altium's settings for a new polygon
foreach (var corner in board.GetBoardOutline()) gnd.AddVertex(corner);
board.AddPolygon(gnd);
var pieces = board.Pour(gnd);                                // or board.PourAll()
Console.WriteLine($"{pieces.Count} piece(s) of GND copper");
```

- The copper keeps clear of copper of other nets by the Clearance rules (with their per-object gaps,
  `PcbClearanceRule.GapBetween`), of the board edge and cut-outs (and any BoardOutlineClearance
  rule), of keepouts and of polygon cutouts (regions of `Kind` 1) on its layer.
- Pads and vias of its net are joined as the PolygonConnect rule says: `Relief` (an air gap with
  spokes; a spoke that would come too near other copper or reach no copper is left out), `Direct` or
  `NoConnect`. Tracks and other copper of its net are poured over (`PourOver` with `PourOverStyle` 1,
  as a new polygon has) or kept clear of (`PourOverStyle` 0). Another polygon's copper of the same
  net is poured over but joins nothing.
- Then necks narrower than `NeckWidthThreshold` go (`RemoveNarrowNecks`), pieces joined to nothing of
  its net (`RemoveDead`), and pieces smaller than `AreaThreshold` (`RemoveIslandsByArea`, in square
  internal units: 10<sup>8</sup> a square mil). A new `PcbPolygon` has Altium's settings: all three
  on, 5 mil necks, 2500 square mil islands.
- The copper is stored as Altium stores a pour: a region a piece (`PolygonIndex` the polygon's
  index, `SubPolyIndex` its number, largest first), each saved with its shape-based twin. Pouring
  again replaces it; `RemovePour(polygon)` takes it away. `PourAll` pours in `PourIndex` order, each
  polygon clear of those poured before it.
- Repouring Altium's boards gives the copper Altium poured to within half a percent of its area.
  Pour after routing: copper added later does not move a pour (as in Altium), and
  [the check](#check-the-copper) counts a polygon only by its poured copper.

## Check the copper

`CheckCopper` finds what Altium's DRC would on the copper, from the board's rules:

```csharp
var result = board.CheckCopper();
foreach (var finding in result.Findings)
    Console.WriteLine($"{finding.Kind}: {finding.Message}");
if (!result.IsClean) Console.WriteLine(result);                 // e.g. "2 Unrouted, 1 Clearance"
```

| Kind | Found when |
|------|------------|
| `Unrouted` | Pads of one net no copper joins: one finding for each connection Altium would draw a ratsnest line for, nearest pads first |
| `Short` | Copper of two nets touches |
| `Clearance` | Copper of two nets (or as the rule's `NetScope` says) is closer than the Clearance rule for the pair |
| `Width` | A track or arc is narrower or wider than its Width rule allows |
| `Via` | A via's diameter or hole is outside its RoutingVias rule |
| `HoleSize` | A pad's or via's hole is smaller or larger than its HoleSize rule allows |
| `AnnularRing` | A plated hole has less copper round it than its MinimumAnnularRing rule allows |
| `HoleToHole` | Two holes' edges are nearer than their HoleToHoleClearance rule allows |
| `BoardEdge` | Copper is off the board, crosses its edge or is nearer it than a BoardOutlineClearance rule |
| `NoNet` | Copper with no net touches copper of a net |
| `Isolated` (warning) | Copper of a net reaches none of the net's pads |
| `UnpouredPolygon` (warning) | A polygon has no poured copper, so joins nothing |

- Each finding has the primitives (`First`, `Second`), `Location`, `Net`, `OtherNet`, `Layer`, the
  `Rule` broken and the `Actual` and `Required` values. `result.Of(kind)` picks one kind;
  `result.Errors` leaves out the warnings; `IsClean` is true when there are no errors.
- A polygon joins pads only through its poured copper (the regions Altium stores for it). A board
  Altium poured is checked as poured.
- Pads are checked with their shapes on each layer (rectangles, rounded rectangles, octagons,
  rounds, custom shapes), vias only on the layers they reach. Gaps within a micron or so of a
  rule pass, as in Altium, where pours and 45-degree corners sit exactly on the gap.
- `IgnorePadToPadClearanceInFootprint` on a Clearance rule is honoured.
- `result.Notes` says what was not checked: texts on copper layers, and rules whose scopes use terms
  `ScopeMatches` does not understand.

## Limits

- **Rules about one or two objects.** Rules for lengths, fanout and testpoints are read and saved, not
  applied.
- **The copper check** has no keepout, solder mask or silkscreen checks, and does not apply polygon
  connect styles (a pour's thermal reliefs are taken as poured). Annular rings are checked on round
  holes; slots and percentage HoleSize rules are not. A plane joins the vias and
  through-hole pads of its net (not those its PlaneConnect rule sets to No Connect); clearances to a
  plane's copper are not checked.
- **Pours** are solid only: a hatched polygon throws `NotSupportedException`. Planes are not
  poured: give a plane its net in the [layer stack](pcb-documents.md#layer-stack). Neck removal rounds the pour's outer corners to half the neck width.


[Back to the index](README.md)
