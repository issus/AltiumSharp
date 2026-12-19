using System.Text;
using OriginalCircuit.Altium;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering.Gltf;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Integration tests for the glTF board renderer: rendering a real board produces a valid GLB whose
/// scene carries the expected named, toggleable feature nodes, and the output format follows the
/// requested settings / file extension.
/// </summary>
public class GltfRenderingTests
{
    private static readonly byte[] GlbMagic = [0x67, 0x6C, 0x54, 0x46]; // "glTF"

    private static string GetTestDataPath()
    {
        var current = Directory.GetCurrentDirectory();
        var root = Path.GetFullPath(Path.Combine(current, "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData");
    }

    private static string ExtractGlbJson(byte[] glb)
    {
        int jsonLength = BitConverter.ToInt32(glb, 12); // chunk-0 length follows the 12-byte header
        return Encoding.UTF8.GetString(glb, 20, jsonLength);
    }

    [SkippableTheory]
    [InlineData("SPI Isolator.PcbDoc")]
    [InlineData("MAX5719 Breakout.PcbDoc")]
    public async Task RenderAsync_Glb_ProducesValidToggleableScene(string file)
    {
        var path = Path.Combine(GetTestDataPath(), file);
        Skip.IfNot(File.Exists(path), "Test data not available");
        var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);

        using var ms = new MemoryStream();
        await new GltfRenderer().RenderAsync(doc, ms); // GLB by default for a stream

        var bytes = ms.ToArray();
        Assert.True(bytes.Length > 1000, "GLB should be non-trivial");
        Assert.Equal(GlbMagic, bytes[..4]);

        string json = ExtractGlbJson(bytes);
        Assert.Contains("\"Substrate\"", json);
        Assert.Contains("Copper.", json);
        Assert.Contains("SolderMask.", json);    // the inverse mask layer (openings reveal the copper beneath)
        Assert.Contains("Silkscreen.", json);    // overlay tracks/arcs/text
        Assert.Contains("\"Drills\"", json);
        Assert.Contains("\"Components\"", json); // these boards have embedded component models
    }

    [SkippableFact]
    public async Task RenderAsync_Panel_CompositesEmbeddedSubBoards()
    {
        var path = Path.Combine(GetTestDataPath(), "SPI Isolator Panel.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");
        Skip.IfNot(File.Exists(Path.Combine(GetTestDataPath(), "SPI Isolator.PcbDoc")), "Sub-board not available");

        // Loading from a path records SourcePath, so the renderer resolves the panel's sibling sub-board.
        var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);
        Assert.NotEmpty(doc.EmbeddedBoards);

        using var ms = new MemoryStream();
        await new GltfRenderer().RenderAsync(doc, ms);

        string json = ExtractGlbJson(ms.ToArray());
        Assert.Contains("EmbeddedBoard.SPI Isolator", json); // the tiled sub-board array node
        Assert.Contains("\"r2c2\"", json);                   // its 3×3 grid is instanced (last cell present)
    }

    // Altium seats an embedded STEP model by its MODEL.3D.DZ and rotations only: a body's STANDOFFHEIGHT records the
    // model's clearance off the board and does not move it.
    [SkippableFact]
    public async Task RenderAsync_StandoffHeight_DoesNotLiftEmbeddedModels()
    {
        var path = Path.Combine(GetTestDataPath(), "SPI Isolator.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");

        async Task<Dictionary<string, (double Min, double Max)>> ComponentHeights(Coord standoff)
        {
            var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);
            foreach (var body in doc.ComponentBodies.OfType<PcbComponentBody>())
                body.StandoffHeight = standoff;
            using var ms = new MemoryStream();
            await new GltfRenderer().RenderAsync(doc, ms);
            using var json = System.Text.Json.JsonDocument.Parse(ExtractGlbJson(ms.ToArray()));
            var root = json.RootElement;
            var accessors = root.GetProperty("accessors");
            var heights = new Dictionary<string, (double, double)>();
            foreach (var node in root.GetProperty("nodes").EnumerateArray())
            {
                if (!node.TryGetProperty("extras", out var extras) || !extras.TryGetProperty("role", out var role) ||
                    role.GetString() != "component" || !node.TryGetProperty("mesh", out var meshIndex))
                    continue;
                var mesh = root.GetProperty("meshes")[meshIndex.GetInt32()];
                var position = accessors[mesh.GetProperty("primitives")[0].GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                heights[node.GetProperty("name").GetString()!] =
                    (position.GetProperty("min")[2].GetDouble(), position.GetProperty("max")[2].GetDouble());
            }
            return heights;
        }

        var seated = await ComponentHeights(Coord.Zero);
        var raised = await ComponentHeights(Coord.FromMm(5));

        Assert.NotEmpty(seated);
        Assert.Equal(seated.Keys.Order(), raised.Keys.Order());
        foreach (var (name, (min, max)) in seated)
        {
            Assert.Equal(min, raised[name].Min, 4);
            Assert.Equal(max, raised[name].Max, 4);
        }
    }

    [Fact]
    public async Task RenderAsync_ExtrudedBody_IsAPrismBetweenItsHeights()
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc();
        doc.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(20), Coord.FromMm(20)));
        var part = new PcbComponent { Name = "BOX", X = Coord.FromMm(10), Y = Coord.FromMm(10) };
        doc.AddComponent(part);
        part.Designator = "J1";
        var body = new PcbComponentBody
        {
            ComponentIndex = 0, Layer = 57,                       // no model: an extruded body
            StandoffHeight = Coord.FromMm(0.5), OverallHeight = Coord.FromMm(3), BodyColor3D = 0x0000FF,   // red
        };
        foreach (var (x, y) in new[] { (8.0, 8.0), (12.0, 8.0), (12.0, 12.0), (8.0, 12.0) })
            body.AddPoint(new CoordPoint(Coord.FromMm(x), Coord.FromMm(y)));
        doc.AddComponentBody(body);

        async Task<(double MinZ, double MaxZ, double Width, string Side, double BoardBottom, double BoardTop)> Render()
        {
            using var ms = new MemoryStream();
            await new GltfRenderer().RenderAsync(doc, ms);
            using var json = System.Text.Json.JsonDocument.Parse(ExtractGlbJson(ms.ToArray()));
            var root = json.RootElement;
            var accessors = root.GetProperty("accessors");
            (double, double, double) Extent(System.Text.Json.JsonElement node)
            {
                var mesh = root.GetProperty("meshes")[node.GetProperty("mesh").GetInt32()];
                var position = accessors[mesh.GetProperty("primitives")[0].GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                return (position.GetProperty("min")[2].GetDouble(), position.GetProperty("max")[2].GetDouble(),
                    position.GetProperty("max")[0].GetDouble() - position.GetProperty("min")[0].GetDouble());
            }
            var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
            var box = nodes.Single(n => n.TryGetProperty("name", out var name) && name.GetString() == "J1");
            Assert.True(box.GetProperty("extras").GetProperty("extruded").GetBoolean());
            var substrate = nodes.First(n => n.TryGetProperty("name", out var name) && name.GetString() == "Substrate" && n.TryGetProperty("mesh", out _));
            var (minZ, maxZ, width) = Extent(box);
            var (bottom, top, _) = Extent(substrate);
            return (minZ, maxZ, width, box.GetProperty("extras").GetProperty("side").GetString()!, bottom, top);
        }

        var onTop = await Render();
        Assert.Equal(("top", 2.5, 4.0), (onTop.Side, Math.Round(onTop.MaxZ - onTop.MinZ, 3), Math.Round(onTop.Width, 3)));
        Assert.True(onTop.MinZ > onTop.BoardTop);

        doc.FlipComponent(part);
        var underneath = await Render();
        Assert.Equal(("bottom", 2.5), (underneath.Side, Math.Round(underneath.MaxZ - underneath.MinZ, 3)));
        Assert.True(underneath.MaxZ < underneath.BoardBottom);
    }

    [SkippableFact]
    public async Task RenderAsync_BottomSidePart_IsTurnedOver_NotMirrored()
    {
        var path = Path.Combine(GetTestDataPath(), "MAX5719 Breakout.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");

        // Each vertex of a part's model, in the order the mesh holds them, and the board's faces.
        async Task<(List<System.Numerics.Vector3> Part, float Bottom, float Top)> Render(PcbDocument doc, string designator)
        {
            using var ms = new MemoryStream();
            await new GltfRenderer().RenderAsync(doc, ms);
            var glb = ms.ToArray();
            int jsonLength = BitConverter.ToInt32(glb, 12);
            using var json = System.Text.Json.JsonDocument.Parse(Encoding.UTF8.GetString(glb, 20, jsonLength));
            var root = json.RootElement;
            int bin = 20 + jsonLength + 8;
            List<System.Numerics.Vector3> Positions(System.Text.Json.JsonElement node)
            {
                var mesh = root.GetProperty("meshes")[node.GetProperty("mesh").GetInt32()];
                var accessor = root.GetProperty("accessors")[mesh.GetProperty("primitives")[0].GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
                int offset = bin + (view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
                return Enumerable.Range(0, accessor.GetProperty("count").GetInt32())
                    .Select(i => new System.Numerics.Vector3(BitConverter.ToSingle(glb, offset + (12 * i)), BitConverter.ToSingle(glb, offset + (12 * i) + 4), BitConverter.ToSingle(glb, offset + (12 * i) + 8)))
                    .ToList();
            }
            var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
            var substrate = Positions(nodes.First(n => n.TryGetProperty("name", out var name) && name.GetString() == "Substrate" && n.TryGetProperty("mesh", out _)));
            var part = Positions(nodes.Single(n => n.TryGetProperty("name", out var name) && name.GetString() == designator));
            return (part, substrate.Min(v => v.Z), substrate.Max(v => v.Z));
        }

        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);
        var ic2 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "IC2");   // SOT-23-5: two leads on one side, three on the other
        var top = await Render(board, "IC2");
        board.FlipComponent(ic2);
        var bottom = await Render(board, "IC2");

        // Turned over about the part's Y axis: x mirrored about the part, y kept, the height below the
        // bottom face what it was above the top face. A mirror image would also mirror y.
        // (x is compared about each mesh's own middle, so where the part is turned about does not matter)
        float topMiddle = (top.Part.Min(v => v.X) + top.Part.Max(v => v.X)) / 2;
        float bottomMiddle = (bottom.Part.Min(v => v.X) + bottom.Part.Max(v => v.X)) / 2;
        Assert.Equal(top.Part.Count, bottom.Part.Count);
        for (int i = 0; i < top.Part.Count; i++)
        {
            Assert.Equal(topMiddle - top.Part[i].X, bottom.Part[i].X - bottomMiddle, 0.01f);
            Assert.Equal(top.Part[i].Y, bottom.Part[i].Y, 0.01f);
            Assert.Equal(top.Part[i].Z - top.Top, bottom.Bottom - bottom.Part[i].Z, 0.01f);
        }
    }

    [SkippableFact]
    public async Task RenderAsync_BareBoard_OmitsComponents()
    {
        var path = Path.Combine(GetTestDataPath(), "SPI Isolator.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");
        var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);

        using var ms = new MemoryStream();
        await new GltfRenderer().RenderAsync(doc, ms, new GltfRenderSettings { IncludeComponents = false });

        string json = ExtractGlbJson(ms.ToArray());
        Assert.Contains("\"Substrate\"", json);
        Assert.DoesNotContain("\"Components\"", json);
    }

    [SkippableFact]
    public async Task RenderAsync_CopperFilter_RestrictsCopperLayers()
    {
        var path = Path.Combine(GetTestDataPath(), "MAX5719 Breakout.PcbDoc"); // a 4-layer board
        Skip.IfNot(File.Exists(path), "Test data not available");
        var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);

        using var ms = new MemoryStream();
        await new GltfRenderer().RenderAsync(doc, ms, new GltfRenderSettings
        {
            IncludeComponents = false,
            CopperLayerFilter = new[] { 1, 32 }, // top + bottom only
        });

        string json = ExtractGlbJson(ms.ToArray());
        Assert.Contains("Copper.", json);
        Assert.DoesNotContain("Copper.2 GND", json); // inner layer excluded
    }

    [SkippableTheory]
    [InlineData(".glb", (byte)0x67)] // "glTF" magic
    [InlineData(".gltf", (byte)0x7B)] // '{'  JSON
    public async Task RenderAsync_File_InfersFormatFromExtension(string ext, byte firstByte)
    {
        var path = Path.Combine(GetTestDataPath(), "SPI Isolator.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");
        var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);

        var outPath = Path.Combine(Path.GetTempPath(), $"gltf_test_{Guid.NewGuid():N}{ext}");
        try
        {
            await new GltfRenderer().RenderAsync(doc, outPath, new GltfRenderSettings { IncludeComponents = false });
            Assert.True(File.Exists(outPath));
            using var fs = File.OpenRead(outPath);
            Assert.Equal(firstByte, (byte)fs.ReadByte());
        }
        finally
        {
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }
}
