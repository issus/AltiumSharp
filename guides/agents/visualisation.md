# Rendering images and 3D models

How to turn footprints, symbols, schematic sheets and boards into PNG, JPEG or SVG images, and
boards into glTF 3D models, as files or as bytes to hand back to a user. Rendering needs the
packages `OriginalCircuit.Altium.Rendering.Raster` (PNG/JPEG), `.Svg` and `.Gltf` (3D). Read
[start-here.md](start-here.md) first.

## Namespaces

```csharp
using OriginalCircuit.Altium.Rendering;          // PcbRenderSettings, PcbRealisticStyle, PcbLayerGroups, PcbViewSide
using OriginalCircuit.Altium.Rendering.Raster;   // RasterRenderer (PNG, JPEG)
using OriginalCircuit.Altium.Rendering.Svg;      // SvgRenderer
using OriginalCircuit.Altium.Rendering.Gltf;     // GltfRenderer, GltfRenderSettings
using OriginalCircuit.Eda.Rendering;             // RenderOptions, RasterImageFormat
```

`RenderOptions` is in `OriginalCircuit.Eda.Rendering`, not `OriginalCircuit.Altium.Rendering`.

## A footprint or symbol to PNG and SVG

Both renderers take any library component and frame it to fill the image.

```csharp
var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync("Footprints.PcbLib");
var footprint = footprints.Components[0];                 // or footprints["SOIC-8"] by name
var options = new RenderOptions { Width = 800, Height = 600 };
await new RasterRenderer().RenderAsync(footprint, "footprint.png", options);
await new SvgRenderer().RenderAsync(footprint, "footprint.svg", options);
```

A multi-part symbol draws one part: the one in `CurrentPartId` (1 for part A).

```csharp
var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync("Symbols.SchLib");
var symbol = (SchComponent)symbols.Components[0];
await new SvgRenderer().RenderAsync(symbol, "symbol.svg", new RenderOptions { Width = 600, Height = 800 });

symbol.CurrentPartId = 2;                                  // part B of a multi-part symbol
await new RasterRenderer().RenderAsync(symbol, "symbol-part2.png", new RenderOptions { Width = 600, Height = 800 });
```

- The raster renderer picks PNG or JPEG from the file extension (`.png`, `.jpg`, `.jpeg`).
- The image is the size you ask for; the component is scaled to fit with a margin
  (`AutoZoom`, on by default). `BackgroundColor` is white unless set (`EdaColor.FromRgb(...)`).
- Footprints are drawn in Altium's layer colours. Hidden symbol fields and the Designator and
  Comment parameters are not drawn.
- `symbol.PartCount` tells how many parts there are.

## Images as bytes, for a reply or a web response

Every `RenderAsync` also writes to a `Stream`. Use a `MemoryStream` to get bytes.

```csharp
using var png = new MemoryStream();
await new RasterRenderer().RenderAsync(footprint, png, new RenderOptions { Width = 512, Height = 512 });
byte[] pngBytes = png.ToArray();
string dataUri = "data:image/png;base64," + Convert.ToBase64String(pngBytes);

using var jpeg = new MemoryStream();
await new RasterRenderer().RenderAsync(footprint, jpeg,
    new RenderOptions { Width = 512, Height = 512, Format = RasterImageFormat.Jpeg, Quality = 85 });

using var svg = new MemoryStream();
await new SvgRenderer().RenderAsync(footprint, svg, new RenderOptions { Width = 512, Height = 512 });
string svgText = Encoding.UTF8.GetString(svg.ToArray());   // UTF-8, starting with the <?xml ...?> declaration
```

- SVG output is UTF-8 (no byte-order mark) and begins with an `<?xml ...?>` declaration; drop
  the declaration before putting the text inside HTML.
- The renderers write asynchronously, so an ASP.NET response body can be the stream.
- JPEG has no transparency and blurs thin lines; prefer PNG or SVG for drawings.

## A gallery of a whole library

`AltiumLibrary.OpenAsync` opens either kind of library; `AllComponents` lists its footprints or
symbols. Render each to its own file and write an index page.

```csharp
var library = await AltiumLibrary.OpenAsync("Footprints.PcbLib");   // a .PcbLib or a .SchLib
var indexPath = Path.GetFullPath("gallery/index.html");
var folder = Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!).FullName;
var renderer = new RasterRenderer();
var html = new StringBuilder("<!doctype html><title>Library</title>\n");
foreach (var component in library.AllComponents)
{
    var file = string.Concat(component.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".png";
    await renderer.RenderAsync(component, Path.Combine(folder, file), new RenderOptions { Width = 300, Height = 300 });
    html.Append($"<figure><img src=\"{Uri.EscapeDataString(file)}\"><figcaption>{System.Net.WebUtility.HtmlEncode(component.Name)}</figcaption></figure>\n");
}
await File.WriteAllTextAsync(indexPath, html.ToString());
```

- Component names can hold characters that are not allowed in file names (`/`, `:`); the
  replacement above handles them. Two names can still map to one file name.
- Each image is framed to its own component, so the gallery does not show relative sizes. Print
  `component.Bounds.Width.ToMm()` beside each one when size matters.

## A schematic sheet

A sheet renders whole, framed to its border. Match the image to the sheet's shape.

```csharp
var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync("Sheet1.SchDoc");
var page = sheet.SheetInfo.SheetRect;                      // the sheet border: A4, B, ...
var width = 2000;
var height = (int)(width * page.Height.ToMm() / page.Width.ToMm());
await new SvgRenderer().RenderAsync(sheet, "sheet.svg", new RenderOptions { Width = width, Height = height });
await new RasterRenderer().RenderAsync(sheet, "sheet.png", new RenderOptions { Width = width, Height = height });
```

- Sheet text is small: use 2000 pixels or more across a whole sheet, or SVG, which stays sharp
  at any zoom.
- There is no option to render one area or one component of a sheet. Render a library symbol
  for a single part.

## A board, top or bottom, with chosen layers

A board renders in Altium's layer colours. `PcbRenderSettings` picks the side and the layers.

```csharp
var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync("Board.PcbDoc");
var options = new RenderOptions { Width = 1600, Height = 1200 };
var raster = new RasterRenderer();
await raster.RenderAsync(board, "board-top.png", options);
await raster.RenderAsync(board, "board-bottom.png", options, PcbRenderSettings.Bottom);

var topCopperAndSilk = new PcbRenderSettings
{
    LayerFilter = layer => PcbLayerGroups.IsTopCopper(layer) || PcbLayerGroups.IsMultiLayer(layer) || layer == 33,
    ClipToBoardOutline = true,                             // trim anything past the board edge
};
await new SvgRenderer().RenderAsync(board, "top-copper.svg", options, topCopperAndSilk);
```

- The bottom view is mirrored, as seen from below, and hides top-side layers.
- `LayerFilter` gets each layer id (see [layers](start-here.md#pcb-layers)). `PcbLayerGroups`
  has `IsCopper`, `IsMidCopper`, `IsInternalPlane`, `IsOverlay`, `IsPaste`, `IsSolderMask`,
  `IsMechanical`, `IsMultiLayer` and `IsKeepout`. Without a filter, `ShowMechanical = false` and
  `ShowInternalCopper = false` are shortcuts.
- Multi-layer (74) holds through-hole pads and vias: include it with copper.
- The board is framed to `board.GetFramingBounds()`: the outline plus whatever touches it.

## Photorealistic board

`RenderRealisticAsync` draws the board as made: laminate, copper, mask, finish, silkscreen,
drills. The image is cropped to the board's shape inside the size you give.

```csharp
await new RasterRenderer().RenderRealisticAsync(board, "board-real.png",
    new RenderOptions { Width = 1600, Height = 1600 }, PcbRealisticStyle.BlackEnig);

var style = PcbRealisticStyle.GreenHasl.For(PcbViewSide.Bottom);
style.Supersample = 2;                                     // smoother edges, 4x the work
await new RasterRenderer().RenderRealisticAsync(board, "board-real-bottom.png",
    new RenderOptions { Width = 1600, Height = 1600 }, style);
```

- Presets: `GreenEnig` (the default), `GreenHasl`, `BlackEnig`, `BlueHasl`, `RedHasl`,
  `WhiteEnig`, `PurpleEnig`. Each returns a new style you can change: `SolderMaskColor`,
  `SilkscreenColor`, `Finish` (`SurfaceFinish.Hasl`, `Enig`, `Osp`, ...), `ShowSolderMask`,
  `ShowSilkscreen`, `ClipToBoardOutline`.
- With a 1600 x 1600 request, a board twice as wide as it is tall comes out about 1600 x 800. Set
  `CropToBoardBounds = false` for exactly the requested size.
- `SvgRenderer` has the same `RenderRealisticAsync`; `Supersample` is ignored there.
- Components are not drawn, only their pads and silkscreen. Use the 3D model to show parts.

## Board as a 3D model (glTF)

`GltfRenderer` writes the board, its layer stack and each component's 3D body as a glTF 2.0
model. `.glb` gives one binary file; `.gltf` gives JSON.

```csharp
await new GltfRenderer().RenderAsync(board, "board.glb");
await new GltfRenderer().RenderAsync(board, "bare-board.glb", new GltfRenderSettings
{
    IncludeComponents = false,
    CopperFinish = GltfCopperFinish.Hasl,
    ClipToBoardOutline = true,
});
```

For bytes, render to a stream (GLB unless `Format` says otherwise):

```csharp
using var glb = new MemoryStream();
await new GltfRenderer().RenderAsync(board, glb, new GltfRenderSettings { IncludeComponents = false });
byte[] model = glb.ToArray();
```

- Units are metres, Y up, as glTF expects. Open the file in any glTF viewer (Blender, three.js,
  online viewers).
- Nodes are named: `Substrate`, `Copper.Top Layer`, `SolderMask.Top`, `Silkscreen.Top`, `Drills`,
  and under `Components` one node per 3D body, named by its part's designator
  (an extruded body is drawn as a prism).
- Slots are cut through the board where tracks, arcs, fills or regions lie on a mechanical layer of the kind
  `RouteToolPath`, each as wide as it is drawn. Set `CutRoutedSlots = false` if that layer shows something else.
- Component bodies come from the STEP models embedded in the board (`board.Models`); a body that
  names a model the board does not embed is left out.
- Embedded STEP models are tessellated on each render: about 1.5 s for a 4-layer board with 30
  models, against 0.4 s with `IncludeComponents = false`.
- Files are large: tens of MB for a small 4-layer board, mostly copper and silkscreen. Drop parts
  with `IncludeSolderMask`, `IncludeSilkscreen`, `IncludeDrills` and `CopperLayerFilter`, or raise
  `ArcChordToleranceMm`.
- `BuildDocument(board)` returns the scene without writing it.

## Picking a size

Pixels per millimetre is a good unit for boards. Size the image from the board's framing bounds
so it has no empty bands.

```csharp
var frame = board.GetFramingBounds();                      // the board outline and what overhangs it
const double pixelsPerMm = 20;                             // about 500 dpi
var options = new RenderOptions
{
    Width = (int)Math.Ceiling(frame.Width.ToMm() * pixelsPerMm),
    Height = (int)Math.Ceiling(frame.Height.ToMm() * pixelsPerMm),
};
await new RasterRenderer().RenderAsync(board, "board.png", options);
```

- About 10 px/mm shows a board's layout, 20 px/mm makes 0.5 mm pitch pads distinct, 40 px/mm
  shows fine silkscreen. A footprint thumbnail reads well at 300-500 px; a symbol at 600-800 px.
- A raster image costs 4 bytes per pixel in memory (times `Supersample`² for realistic renders);
  stay under about 8000 x 8000.
- To send an image to a model or chat UI, 1000-1600 px on the long side is usually enough.

## Limits

- **No crop or zoom to an area.** Renders frame the whole component, board or sheet. To show a
  region, render large and crop the bitmap yourself.
- **No net highlighting.** Colours are per layer; there is no option to colour one net.
- **Placed components alone.** A component taken from a board holds only its pads (its other
  primitives are in the board's lists), so rendering it alone draws pads only. Render the
  footprint from its library instead.
- **Fonts.** TrueType text is drawn with the fonts installed where it is drawn (for SVG, the
  viewer's machine); a missing font falls back to another, which changes text widths.
- **No PDF output.** Convert SVG with another tool if a PDF is needed.

Back to [the index](README.md). More options: [API reference, Rendering](../../API-REFERENCE.md#rendering).
