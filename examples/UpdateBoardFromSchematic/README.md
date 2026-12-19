# Updating a board from its schematics

Altium Designer moves a design from its schematics to its board with **Design » Update PCB
Document**. It compares the two, lists the differences as an Engineering Change Order, and
makes them. This example does the same with `PcbUpdate`: it adds a 100nF capacitor to a sheet
of the MAX5719 breakout, then adds it to the board.

The complete, compiling source for this guide is [Program.cs](Program.cs). The agent guide
[Schematic to board](../../guides/agents/schematic-to-board.md) covers the same ground task by task.

## Run

```bash
dotnet run --project examples/UpdateBoardFromSchematic
```

With no arguments it works on a copy of the sample project in `TestData` (written to your
temp folder) and prints:

```
Placed C21 on DAC.SchDoc, between 5VDAC and GND.

2 changes:
  Add C21 (CAP 0603_1608)
  Add C21 to component class DAC

C21 on the board: footprint CAP 0603_1608, comment 100nF, at (91.12, 87.00) mm
  from Overview\DAC (\QTLUSBIY\...), library Capacitors.SchLib
  pad 1: 5VDAC
  pad 2: GND
  parameter Value = 100nF

Changes left: 0
```

Given a project, it lists the changes its board needs. With a footprint folder and `--apply`
it makes them and saves the board beside the original as `<name>.updated.PcbDoc`:

```bash
dotnet run --project examples/UpdateBoardFromSchematic -- "C:\path\to\Board.PrjPcb"
dotnet run --project examples/UpdateBoardFromSchematic -- "C:\path\to\Board.PrjPcb" "C:\Libraries\Footprints" --apply
```

## The steps

1. **The schematic.** A capacitor symbol links to its footprint by name
   (`AddFootprint("CAP 0603_1608")`). `SchDocument.PlaceComponent` puts it on the DAC sheet
   as `C21`, and two power ports on its pin ends put it between `5VDAC` and `GND`.
2. **Compare.** The project is loaded again (`ProjectHierarchy.LoadAsync`), its netlist built
   (`ProjectNetlistBuilder.Build`) and `PcbUpdate.Compare` lists what the board lacks: the part,
   and its membership of the DAC sheet's component class.
3. **Apply.** `PcbFootprintFinder` finds `CAP 0603_1608` in a PcbLib. `Apply` places it to the
   right of the board outline, with its pads on the nets of its pins, the links back to the
   schematic that Altium sets (`SourceUniqueId`, `SourceDesignator`, `SourceHierarchicalPath`,
   library names, `ChannelOffset`) and the schematic part's parameters.
4. **Check.** Comparing again finds nothing left to do.

## Notes

- The sample's board names the two channels of its repeated Level Shifter sheet by their
  logical designators (`IC5` twice), so the example's project uses
  `ChannelDesignatorFormatString=$Component`. With the default format, `$Component_$RoomName`,
  the update would also rename those parts to `IC5_SPI_SHIFT` and `IC5_LDAC_SHIFT`.
- Parts on the board that have no schematic part (fiducials, mounting holes placed on the
  board only) are listed as `RemoveComponent` but kept unless
  `RemoveComponentsNotInSchematic` is set.
- See the guide's limits: no rooms, no net classes from the schematic, variants not applied.
