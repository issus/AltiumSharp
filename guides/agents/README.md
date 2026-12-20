# AltiumSharp guides for AI agents

Task-by-task recipes for reading, reviewing, creating and rendering Altium Designer designs with
AltiumSharp (`OriginalCircuit.Altium`, .NET 10). They're written for LLM agents: a short
explanation, code to adapt, and the limits stated plainly so you don't promise what the library
can't do.

**The code is tested.** Every C# block in these guides appears verbatim in a recipe test under
[`tests/OriginalCircuit.Altium.Tests/AgentGuides/`](../../tests/OriginalCircuit.Altium.Tests/AgentGuides/),
where it is compiled and run against sample files. A check fails the build when a guide's code
drifts from its test. File names in the guides (`"Board.PcbDoc"`) stand for your own files.

Read **[start-here.md](start-here.md)** first. It covers packages, namespaces, opening and saving,
units, layer ids, diagnostics and the mistakes agents make most.

## Guides

| Guide | Use it to |
|-------|-----------|
| [Start here](start-here.md) | Set up: packages, namespaces, file types, open/save, `Coord` units, layers, pitfalls |
| [Reading files](reading-files.md) | Open any file and walk symbols, pins, footprints, pads, placed parts, parameters, wires |
| [Schematic review](schematic-review.md) | Check sheets: missing footprints or values, designators, BOM, power and net labels, multi-part parts |
| [PCB review](pcb-review.md) | Check boards: outline, stack-up, components, nets, widths, drills, rules, overlaps, silkscreen, pours |
| [Projects and netlists](projects-and-netlists.md) | Work across a `.PrjPcb`: documents, variants, hierarchy, physical designators, netlist, board matching |
| [Footprints](footprints.md) | Create PCB footprints: SMD/TH/slotted/offset pads, pad rows, mask, silk, courtyard, 3D bodies, custom pads |
| [Symbols](symbols.md) | Create schematic symbols: body, pins, hidden power pins, parameters, footprint links, multi-part |
| [Schematics](schematics.md) | Draw sheets: place symbols, wire pins, power ports, net labels, junctions, check connectivity |
| [Database libraries](database-libraries.md) | Read a `.DbLib`, look parts up in its database, place them as Altium does |
| [Schematic to board](schematic-to-board.md) | Update a board from its schematics: add parts, nets, footprints, parameters and classes, as Altium's ECO does |
| [Boards](pcb-documents.md) | Create and edit `.PcbDoc` files: outline, nets, tracks, vias, pours, footprints, moving things |
| [Routing](routing.md) | Route a board in code: design rules, tracks and vias pad to pad, pours, and a check for unrouted nets, shorts and clearances |
| [Editing](editing.md) | Change existing files: bulk parameters, footprint swaps, annotation, library-wide pad edits |
| [Library management](library-management.md) | Search, validate, diff, copy, split and merge libraries; 3D models; stable output for git |
| [Visualisation](visualisation.md) | Render footprints, symbols, libraries, sheets and boards to PNG/SVG, photorealistic, glTF 3D |

## Tasks

### Design review

| Task | Where |
|------|-------|
| List a sheet's parts with designator, comment, value and footprint | [schematic-review: List the placed parts](schematic-review.md#list-the-placed-parts) |
| Find parts with no footprint, no value, `R?` designators or duplicates | [schematic-review](schematic-review.md#find-parts-with-no-footprint) |
| Build a BOM grouped by comment and footprint | [schematic-review: Build a BOM](schematic-review.md#build-a-bom-grouped-by-comment-and-footprint) |
| Check power ports, net labels and multi-part parts | [schematic-review](schematic-review.md#check-power-ports-and-net-labels) |
| Review a whole multi-sheet project | [schematic-review: Review a whole project](schematic-review.md#review-a-whole-project) |
| Board size, outline and layer stack-up | [pcb-review](pcb-review.md#board-outline-and-size) |
| Components: side, position, rotation, footprint | [pcb-review: Components](pcb-review.md#components-designator-footprint-side-position) |
| Nets, track widths per net, drills and annular rings | [pcb-review](pcb-review.md#nets-pads-tracks-and-vias) |
| Read the design rules and check vias against them | [pcb-review: Design rules](pcb-review.md#design-rules) |
| Find unrouted nets, shorts and clearance errors | [routing: Check the copper](routing.md#check-the-copper) |
| Pour polygons (thermal reliefs, dead copper, islands) | [routing: Pour polygons](routing.md#pour-polygons) |
| Components off the board or overlapping | [pcb-review](pcb-review.md#components-off-the-board-or-overlapping) |
| Netlist, pins on a net, unconnected pins, single-pin nets | [projects-and-netlists](projects-and-netlists.md#build-the-netlist) |
| Match board components to schematic components | [projects-and-netlists](projects-and-netlists.md#match-board-components-to-schematic-components) |
| Compare a board with its schematics (ECO) | [schematic-to-board](schematic-to-board.md#read-the-changes) |
| Validate a library; check a symbol against its footprint | [library-management](library-management.md#validate-a-footprint-library) |
| Compare two versions of a library | [library-management](library-management.md#compare-two-versions-of-a-library) |

### Design creation

| Task | Where |
|------|-------|
| Footprint with SMD or through-hole pads | [footprints](footprints.md#smd-pads) |
| Slotted holes; pin-in-paste copper offset from the hole | [footprints](footprints.md#slotted-holes) |
| Pad rows and QFN rings from package parameters | [footprints](footprints.md#pad-rows-from-parameters-soic) |
| Silkscreen, pin-1 marker, courtyard and assembly layers | [footprints](footprints.md#silkscreen-outline-and-pin-1-marker) |
| 3D body: extruded or embedded STEP | [footprints](footprints.md#3d-body-extruded) |
| Symbol with pins on the 100 mil grid, hidden power pins | [symbols](symbols.md#pins-from-a-table-on-the-100-mil-grid) |
| Multi-part symbol (gates of a package) | [symbols: Multi-part symbols](symbols.md#multi-part-symbols) |
| Link a symbol to its footprints | [symbols: Footprint links](symbols.md#footprint-links) |
| Place symbols on a sheet and wire them | [schematics](schematics.md#place-symbols-from-a-library) |
| Number unannotated parts (`IC?` to `IC1`) | [schematics](schematics.md#number-the-parts) |
| Connect a pin to a power port or net label with a stub wire | [schematics](schematics.md#connect-a-pin-to-a-net-in-one-call) |
| Place database parts from a DbLib | [database-libraries](database-libraries.md#place-parts-on-a-sheet) |
| Start a board; outline, nets, tracks, vias, pours | [pcb-documents](pcb-documents.md#start-a-board) |
| Put a footprint on a board, move and rotate things | [pcb-documents](pcb-documents.md#place-a-footprint-from-a-library) |
| Which width, via and clearance rule applies; add a rule for some nets | [routing](routing.md#design-rules) |
| Route tracks and vias from pad to pad | [routing](routing.md#route-from-pad-to-pad) |
| Add a part to a sheet and then to the board | [schematic-to-board](schematic-to-board.md#add-a-capacitor-to-a-sheet-and-to-the-board) |
| Place a schematic part on the board yourself | [schematic-to-board](schematic-to-board.md#place-one-part-yourself) |
| Create a project file | [projects-and-netlists](projects-and-netlists.md#create-a-project-file) |
| Byte-identical output for version control | [library-management](library-management.md#stable-files-for-version-control) |

### Changing existing designs

| Task | Where |
|------|-------|
| Set a parameter on many parts | [editing](editing.md#set-a-parameter-on-many-parts) |
| Swap footprints or choose the current one | [editing](editing.md#swap-or-choose-footprints) |
| Annotate `R?` designators | [editing](editing.md#annotate-designators) |
| Change every footprint in a library | [editing](editing.md#change-every-footprint-in-a-library) |
| Copy, split or merge libraries | [library-management](library-management.md#copy-a-footprint-to-another-library) |

### Visualisation

| Task | Where |
|------|-------|
| A footprint or symbol to PNG/SVG | [visualisation](visualisation.md#a-footprint-or-symbol-to-png-and-svg) |
| Image bytes to return to a user | [visualisation](visualisation.md#images-as-bytes-for-a-reply-or-a-web-response) |
| A gallery of a library | [visualisation](visualisation.md#a-gallery-of-a-whole-library) |
| A schematic sheet | [visualisation](visualisation.md#a-schematic-sheet) |
| A board, top or bottom, chosen layers | [visualisation](visualisation.md#a-board-top-or-bottom-with-chosen-layers) |
| Photorealistic board | [visualisation](visualisation.md#photorealistic-board) |
| 3D model (glTF/GLB) of a board | [visualisation](visualisation.md#board-as-a-3d-model-gltf) |

## More

- [API reference](../../API-REFERENCE.md): every type, with longer examples.
- [Example projects](../README.md): runnable programs, one per task, built by CI.
