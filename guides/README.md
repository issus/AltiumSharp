# OriginalCircuit.Altium — Guides

Task-oriented guides for the library. **Every guide is rooted in a runnable example
project** under [`examples/`](../examples/): the prose lives in the example's own
`README.md`, right next to a `Program.cs` that compiles and runs. All example projects
are part of the solution, so they are built on every CI run — if a documented snippet
stops compiling, the build fails. The code in the guides is therefore always real,
working code, not pseudo-code that drifts out of date.

Run any example with:

```bash
dotnet run --project examples/<ExampleName>
```

Read-oriented examples load real sample files from [`TestData/`](../TestData/) by default,
and accept a path to your own file as an argument.

## Getting started

For installation, the quick-start, and the coordinate system, see the top-level
[README](../README.md) and the [API reference](../API-REFERENCE.md).

**For AI agents:** the [agent guides](agents/README.md) are short, task-by-task recipes, such as
reviewing a design, creating a footprint or placing database parts, indexed by task. Their code
is checked by the test suite rather than by example projects.

## Guides

### Reading & inspecting

| Guide | What you get | Example |
|-------|--------------|---------|
| [Loading & inspecting files](../examples/LoadFiles/) | Open all four file types and walk their contents | `LoadFiles` |
| [Inspecting a PCB](../examples/InspectBoard/) | Board size, layer stack, primitive/net counts, rule summary | `InspectBoard` |
| [Nets & connectivity](../examples/NetReport/) | Per-net copper membership, and what the model does/doesn't track | `NetReport` |
| [Schematic netlists](../examples/SchematicNetlist/) | Nets rebuilt from a sheet's or project's wires, labels, ports and power objects | `SchematicNetlist` |
| [Inspecting a whole project](../examples/InspectProject/) | Documents, variants, configurations and the sheet hierarchy from a `.PrjPcb` | `InspectProject` |

### Extracting

| Guide | What you get | Example |
|-------|--------------|---------|
| [Extracting a bill of materials](../examples/ExtractBom/) | Grouped BOM (CSV + HTML) from a `.SchDoc` | `ExtractBom` |
| [Pick-and-place / centroid file](../examples/GeneratePickAndPlace/) | Assembly centroid CSV from a `.PcbDoc` | `GeneratePickAndPlace` |
| [Extracting embedded assets](../examples/ExtractEmbeddedAssets/) | STEP 3D models and bitmap images to disk | `ExtractEmbeddedAssets` |

### Creating & authoring

| Guide | What you get | Example |
|-------|--------------|---------|
| [Creating files from scratch](../examples/CreateFiles/) | Build PcbLib, SchLib, SchDoc, PcbDoc with the fluent builders | `CreateFiles` |
| [Modifying existing files](../examples/ModifyFiles/) | Load → change → save round-trips for all four types | `ModifyFiles` |
| [Programmatic footprint generation](../examples/BuildFootprintGenerator/) | Parametric QFN/DIP footprint families | `BuildFootprintGenerator` |
| [Multi-part components](../examples/BuildMultiPartComponent/) | Symbols with `PartCount > 1` and `OwnerPartId`, and placing each part on a sheet | `BuildMultiPartComponent` |
| [Updating a board from its schematics](../examples/UpdateBoardFromSchematic/) | Add a capacitor to a sheet, then to the board, as Altium's Update PCB does; or list a project's changes | `UpdateBoardFromSchematic` |

### Rendering

| Guide | What you get | Example |
|-------|--------------|---------|
| [Rendering components & boards](../examples/RenderFiles/) | PNG/SVG output, board view sides, layer filtering | `RenderFiles` |
| [Component catalogs](../examples/LibraryCatalog/) | Render a whole library to a thumbnail gallery | `LibraryCatalog` |
| [Photorealistic boards](../examples/RenderBoard/) | A whole board rendered as a fab-house photo, from the console | `RenderBoard` |
| [3D board models](../examples/ExportBoardGltf/) | A board as a glTF/GLB model: layer stack, drills and component bodies | `ExportBoardGltf` |

### Integration

| Guide | What you get | Example |
|-------|--------------|---------|
| [Board viewer web app](../examples/BoardViewer/) | Drop a `.PcbDoc` into a browser page and explore its photorealistic render | `BoardViewer` |
| [3D board viewer web app](../examples/Board3DViewer/) | A Blazor Server app streaming a board's glTF model to a WebGL scene | `Board3DViewer` |

### Navigating & tooling

| Guide | What you get | Example |
|-------|--------------|---------|
| [Hierarchical schematics](../examples/WalkHierarchy/) | Walk sheet symbols into child sheets | `WalkHierarchy` |
| [Diffing libraries](../examples/DiffLibraries/) | Added / removed / changed components between two libraries | `DiffLibraries` |
| [Validating & linting](../examples/ValidateLibrary/) | Reader diagnostics plus library-hygiene checks | `ValidateLibrary` |

## A note on scope

The library reads and writes the four document/library types and `.PrjPcb` projects. The
schematic model itself is geometric; project-wide views are computed on demand:
`ProjectHierarchy` compiles the sheet hierarchy (channels, physical designators, multi-part
components) and `ProjectNetlistBuilder` solves connectivity. Guides call out the remaining
boundaries where they matter rather than implying capabilities that aren't there. The PCB side
models net membership directly (by `NetIndex`), which is what the
[nets guide](../examples/NetReport/) uses.
