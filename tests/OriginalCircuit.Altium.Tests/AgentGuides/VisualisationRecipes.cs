using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Altium.Rendering.Gltf;
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Altium.Rendering.Svg;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;
using SkiaSharp;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/visualisation.md.</summary>
public sealed class VisualisationRecipes : AgentGuideTest
{
    // The size of a PNG or JPEG image, decoded (so the file is a real image).
    private static (int Width, int Height) ImageSize(byte[] bytes)
    {
        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        return (bitmap.Width, bitmap.Height);
    }

    private static (int Width, int Height) ImageSize(string path) => ImageSize(File.ReadAllBytes(path));

    // The SVG's root element, parsed (so the file is well-formed XML with an svg root).
    private static XElement SvgRoot(string path)
    {
        var root = XDocument.Load(path).Root!;
        Assert.Equal("svg", root.Name.LocalName);
        return root;
    }

    // An image with more than one colour in it: something was drawn.
    private static int DistinctColours(byte[] bytes)
    {
        using var bitmap = SKBitmap.Decode(bytes);
        return bitmap.Pixels.Distinct().Take(50).Count();
    }

    // The JSON chunk of a GLB file, checked for the glTF header.
    private static JsonDocument GlbJson(byte[] glb)
    {
        Assert.Equal("glTF", Encoding.ASCII.GetString(glb, 0, 4));
        Assert.Equal(2u, BitConverter.ToUInt32(glb, 4));
        Assert.Equal((uint)glb.Length, BitConverter.ToUInt32(glb, 8));
        var jsonLength = (int)BitConverter.ToUInt32(glb, 12);
        Assert.Equal("JSON", Encoding.ASCII.GetString(glb, 16, 4));
        return JsonDocument.Parse(Encoding.UTF8.GetString(glb, 20, jsonLength));
    }

    private static IEnumerable<string> NodeNames(JsonDocument gltf) =>
        gltf.RootElement.GetProperty("nodes").EnumerateArray()
            .Where(n => n.TryGetProperty("name", out _)).Select(n => n.GetProperty("name").GetString()!);

    [Fact]
    public async Task Footprint_to_png_and_svg()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        var footprint = footprints.Components[0];                 // or footprints["SOIC-8"] by name
        var options = new RenderOptions { Width = 800, Height = 600 };
        await new RasterRenderer().RenderAsync(footprint, Output("footprint.png"), options);
        await new SvgRenderer().RenderAsync(footprint, Output("footprint.svg"), options);

        Assert.Equal((800, 600), ImageSize(Output("footprint.png")));
        Assert.True(DistinctColours(File.ReadAllBytes(Output("footprint.png"))) > 3);
        var svg = SvgRoot(Output("footprint.svg"));
        Assert.Equal("800", svg.Attribute("width")?.Value);
        Assert.True(svg.Descendants().Count() > 25);              // 25 pads and the outline
    }

    [Fact]
    public async Task Symbol_and_one_part_of_a_multi_part_symbol()
    {
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("SCH - MCU - STM32 - ST MICROELECTRONICS STM32U535CBUX UFQFPN48.SchLib"));
        var symbol = (SchComponent)symbols.Components[0];
        await new SvgRenderer().RenderAsync(symbol, Output("symbol.svg"), new RenderOptions { Width = 600, Height = 800 });

        symbol.CurrentPartId = 2;                                  // part B of a multi-part symbol
        await new RasterRenderer().RenderAsync(symbol, Output("symbol-part2.png"), new RenderOptions { Width = 600, Height = 800 });

        Assert.Equal(2, symbol.PartCount);
        var svgText = File.ReadAllText(Output("symbol.svg"));
        SvgRoot(Output("symbol.svg"));
        Assert.Equal((600, 800), ImageSize(Output("symbol-part2.png")));

        // The two parts draw different pins: part 1's SVG differs from part 2's.
        var part2Svg = Output("symbol-part2.svg");
        await new SvgRenderer().RenderAsync(symbol, part2Svg, new RenderOptions { Width = 600, Height = 800 });
        Assert.NotEqual(svgText, File.ReadAllText(part2Svg));
    }

    [Fact]
    public async Task Render_to_bytes_for_a_reply()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        var footprint = footprints.Components[0];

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

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, pngBytes[..4]);
        Assert.Equal((512, 512), ImageSize(pngBytes));
        Assert.StartsWith("data:image/png;base64,iVBOR", dataUri);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, jpeg.ToArray()[..3]);
        Assert.Equal((512, 512), ImageSize(jpeg.ToArray()));
        Assert.Equal("svg", XDocument.Parse(svgText).Root!.Name.LocalName);
    }

    [Fact]
    public async Task Gallery_of_a_whole_library()
    {
        var library = await AltiumLibrary.OpenAsync(Sample("Generated/TestPcbLib.PcbLib"));   // a .PcbLib or a .SchLib
        var indexPath = Path.GetFullPath(Output("gallery/index.html"));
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

        var images = Directory.GetFiles(folder, "*.png");
        Assert.Equal(25, images.Length);
        Assert.All(images, i => Assert.Equal((300, 300), ImageSize(i)));
        Assert.Equal(25, Regex.Count(File.ReadAllText(indexPath), "<figure>"));
    }

    [Fact]
    public async Task Schematic_sheet_to_svg_and_png()
    {
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("Power Supply.SchDoc"));
        var page = sheet.SheetInfo.SheetRect;                      // the sheet border: A4, B, ...
        var width = 2000;
        var height = (int)(width * page.Height.ToMm() / page.Width.ToMm());
        await new SvgRenderer().RenderAsync(sheet, Output("sheet.svg"), new RenderOptions { Width = width, Height = height });
        await new RasterRenderer().RenderAsync(sheet, Output("sheet.png"), new RenderOptions { Width = width, Height = height });

        Assert.Equal(1321, height);                               // an 11500 x 7600 mil sheet
        var svg = SvgRoot(Output("sheet.svg"));
        Assert.Equal("2000", svg.Attribute("width")?.Value);
        Assert.True(svg.Descendants().Count() > 100);
        Assert.Contains(svg.Descendants(), e => e.Name.LocalName == "text");
        Assert.Equal((2000, 1321), ImageSize(Output("sheet.png")));
        Assert.True(DistinctColours(File.ReadAllBytes(Output("sheet.png"))) > 5);
    }

    [Fact]
    public async Task Board_top_bottom_and_chosen_layers()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("USB Power Adapter.PcbDoc"));
        var options = new RenderOptions { Width = 1600, Height = 1200 };
        var raster = new RasterRenderer();
        await raster.RenderAsync(board, Output("board-top.png"), options);
        await raster.RenderAsync(board, Output("board-bottom.png"), options, PcbRenderSettings.Bottom);

        var topCopperAndSilk = new PcbRenderSettings
        {
            LayerFilter = layer => PcbLayerGroups.IsTopCopper(layer) || PcbLayerGroups.IsMultiLayer(layer) || layer == 33,
            ClipToBoardOutline = true,                             // trim anything past the board edge
        };
        await new SvgRenderer().RenderAsync(board, Output("top-copper.svg"), options, topCopperAndSilk);

        var top = File.ReadAllBytes(Output("board-top.png"));
        var bottom = File.ReadAllBytes(Output("board-bottom.png"));
        Assert.Equal((1600, 1200), ImageSize(top));
        Assert.Equal((1600, 1200), ImageSize(bottom));
        Assert.NotEqual(top, bottom);
        Assert.True(DistinctColours(top) > 5);
        var full = Output("board-top.svg");
        await new SvgRenderer().RenderAsync(board, full, options);
        Assert.True(SvgRoot(Output("top-copper.svg")).Descendants().Count() < SvgRoot(full).Descendants().Count());
    }

    [Fact]
    public async Task Photorealistic_board()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("USB Power Adapter.PcbDoc"));

        await new RasterRenderer().RenderRealisticAsync(board, Output("board-real.png"),
            new RenderOptions { Width = 1600, Height = 1600 }, PcbRealisticStyle.BlackEnig);

        var style = PcbRealisticStyle.GreenHasl.For(PcbViewSide.Bottom);
        style.Supersample = 2;                                     // smoother edges, 4x the work
        await new RasterRenderer().RenderRealisticAsync(board, Output("board-real-bottom.png"),
            new RenderOptions { Width = 1600, Height = 1600 }, style);

        var (width, height) = ImageSize(Output("board-real.png"));
        // The image is cropped to the board's framing bounds (55.8 x 26.5 mm with its connectors): 1600 x 760.
        var frame = board.GetFramingBounds();
        Assert.Equal(1600, width);
        Assert.InRange(height, 1600 * frame.Height.ToMm() / frame.Width.ToMm() - 3, 1600 * frame.Height.ToMm() / frame.Width.ToMm() + 3);
        Assert.Equal((width, height), ImageSize(Output("board-real-bottom.png")));
        Assert.True(DistinctColours(File.ReadAllBytes(Output("board-real.png"))) > 10);
    }

    [Fact]
    public async Task Board_as_a_3d_model()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("USB Power Adapter.PcbDoc"));

        await new GltfRenderer().RenderAsync(board, Output("board.glb"));
        await new GltfRenderer().RenderAsync(board, Output("bare-board.glb"), new GltfRenderSettings
        {
            IncludeComponents = false,
            CopperFinish = GltfCopperFinish.Hasl,
            ClipToBoardOutline = true,
        });

        var full = File.ReadAllBytes(Output("board.glb"));
        var bare = File.ReadAllBytes(Output("bare-board.glb"));
        using var fullJson = GlbJson(full);
        using var bareJson = GlbJson(bare);
        Assert.Contains("Substrate", NodeNames(fullJson));
        Assert.Contains("Components", NodeNames(fullJson));
        Assert.Contains("Molex 2047110001", NodeNames(fullJson));        // J2, named by its footprint
        Assert.Contains("Copper.Top Layer", NodeNames(bareJson));
        Assert.DoesNotContain("Molex 2047110001", NodeNames(bareJson));
        Assert.True(bare.Length < full.Length);
    }

    [Fact]
    public async Task Board_as_glb_bytes()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("USB Power Adapter.PcbDoc"));

        using var glb = new MemoryStream();
        await new GltfRenderer().RenderAsync(board, glb, new GltfRenderSettings { IncludeComponents = false });
        byte[] model = glb.ToArray();

        using var json = GlbJson(model);
        Assert.Contains(NodeNames(json), n => n.StartsWith("Copper"));
    }

    [Fact]
    public async Task Size_the_image_to_the_board()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));

        var frame = board.GetFramingBounds();                      // the board outline and what overhangs it
        const double pixelsPerMm = 20;                             // about 500 dpi
        var options = new RenderOptions
        {
            Width = (int)Math.Ceiling(frame.Width.ToMm() * pixelsPerMm),
            Height = (int)Math.Ceiling(frame.Height.ToMm() * pixelsPerMm),
        };
        await new RasterRenderer().RenderAsync(board, Output("board.png"), options);

        var (width, height) = ImageSize(Output("board.png"));
        Assert.Equal((options.Width, options.Height), (width, height));
        Assert.InRange(width, 45 * 20, 60 * 20);
        Assert.InRange(height, 37 * 20, 55 * 20);
    }
}
