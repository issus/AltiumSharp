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

    // Altium draws a body's outline round its model, so each part's mesh has to lie on it: as the board was saved, and
    // after a part is flipped, and turned on either side.
    [SkippableTheory]
    [InlineData("VCOCXO Breakout.PcbDoc")]      // its headers are assemblies, each piece placed by the assembly
    [InlineData("MAX5719 Breakout.PcbDoc")]
    [InlineData("SPI Isolator.PcbDoc")]
    public async Task RenderAsync_Models_LieOnTheirBodiesOutlines(string file)
    {
        var path = Path.Combine(GetTestDataPath(), file);
        Skip.IfNot(File.Exists(path), "Test data not available");
        var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);

        await AssertModelsOnOutlines(doc);
        foreach (var part in doc.Components.Cast<PcbComponent>()) part.RotateBy(90);
        await AssertModelsOnOutlines(doc);
        foreach (var part in doc.Components.Cast<PcbComponent>().ToList()) doc.FlipComponent(part);
        await AssertModelsOnOutlines(doc);
        foreach (var part in doc.Components.Cast<PcbComponent>()) part.RotateBy(90);
        await AssertModelsOnOutlines(doc);
    }

    // The same on a board with parts that Altium itself flipped and turned.
    [SkippableFact]
    public async Task RenderAsync_Models_LieOnTheirBodiesOutlines_WhereAltiumFlippedThem()
    {
        var path = Path.Combine(GetTestDataPath(), "..", "PrivateTestData", "Coherent Digitiser.PcbDoc");
        Skip.IfNot(File.Exists(path), "Coherent Digitiser board not available");
        await AssertModelsOnOutlines((PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path));
    }

    private static async Task AssertModelsOnOutlines(PcbDocument doc)
    {
        using var ms = new MemoryStream();
        await new GltfRenderer().RenderAsync(doc, ms);
        var drawn = ComponentExtents(ms.ToArray());
        // Parts with one body, which has a model: the mesh is named after the part.
        var bodies = doc.ComponentBodies.OfType<PcbComponentBody>().Where(b => b.ComponentIndex >= 0 && b.ComponentIndex < doc.Components.Count)
            .GroupBy(b => ((PcbComponent)doc.Components[b.ComponentIndex]).Designator ?? "")
            .Where(g => g.Count() == 1 && drawn.ContainsKey(g.Key) && g.Single().ModelType != 0 && g.Single().Outline.Count >= 3).Select(g => (g.Key, Body: g.Single())).ToList();
        Assert.True(bodies.Count > 5);

        var offsets = bodies.Select(b =>
        {
            var (x, y) = (b.Body.Outline.Select(p => p.X.ToMm()).ToList(), b.Body.Outline.Select(p => p.Y.ToMm()).ToList());
            var (min, max) = drawn[b.Key];
            return (b.Key, X: ((min.X + max.X) / 2) - ((x.Min() + x.Max()) / 2), Y: ((min.Y + max.Y) / 2) - ((y.Min() + y.Max()) / 2),
                Width: max.X - min.X - (x.Max() - x.Min()), Height: max.Y - min.Y - (y.Max() - y.Min()));
        }).ToList();
        // The scene is centred on the board: the same offset for every part.
        double cx = offsets.Select(o => o.X).Order().ElementAt(offsets.Count / 2), cy = offsets.Select(o => o.Y).Order().ElementAt(offsets.Count / 2);
        var off = offsets.Where(o => Math.Abs(o.X - cx) > 0.06 || Math.Abs(o.Y - cy) > 0.06 || Math.Abs(o.Width) > 0.12 || Math.Abs(o.Height) > 0.12).ToList();
        Assert.True(off.Count == 0, string.Join("\n", off.Select(o => $"{o.Key} is {o.X - cx:F3}, {o.Y - cy:F3} mm off its outline, and {o.Width:F3} by {o.Height:F3} mm larger")));
    }

    private static Dictionary<string, (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max)> ComponentExtents(byte[] glb)
    {
        using var json = System.Text.Json.JsonDocument.Parse(ExtractGlbJson(glb));
        var root = json.RootElement;
        var extents = new Dictionary<string, (System.Numerics.Vector3, System.Numerics.Vector3)>();
        static System.Numerics.Vector3 Vector(System.Text.Json.JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
        foreach (var node in root.GetProperty("nodes").EnumerateArray())
        {
            if (!node.TryGetProperty("extras", out var extras) || !extras.TryGetProperty("role", out var role) || role.GetString() != "component"
                || !node.TryGetProperty("mesh", out var mesh)) continue;
            var position = root.GetProperty("accessors")[root.GetProperty("meshes")[mesh.GetInt32()].GetProperty("primitives")[0]
                .GetProperty("attributes").GetProperty("POSITION").GetInt32()];
            extents[node.GetProperty("name").GetString()!] = (Vector(position.GetProperty("min")), Vector(position.GetProperty("max")));
        }
        return extents;
    }

    [SkippableFact]
    public async Task RenderAsync_ModelInAnotherUnit_IsDrawnInItsSize()
    {
        var path = Path.Combine(GetTestDataPath(), "SPI Isolator.PcbDoc");
        Skip.IfNot(File.Exists(path), "Test data not available");
        async Task<System.Numerics.Vector3> Size(Func<string, string> change)
        {
            var doc = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(path);
            foreach (var model in doc.Models) model.StepData = change(model.StepData);
            using var ms = new MemoryStream();
            await new GltfRenderer().RenderAsync(doc, ms);
            var (min, max) = ComponentExtents(ms.ToArray())["R10"];
            return max - min;
        }

        // The same numbers, said to be in centimetres and in inches.
        const string millimetre = "( LENGTH_UNIT ( ) NAMED_UNIT ( * ) SI_UNIT ( .MILLI., .METRE. ) )";
        string InInches(string step)
        {
            int end = step.LastIndexOf("ENDSEC", StringComparison.Ordinal);
            return step[..end].Replace(millimetre, "( CONVERSION_BASED_UNIT ( 'INCH', #9000001 ) LENGTH_UNIT ( ) NAMED_UNIT ( #9000003 ) )")
                + $"#9000001 = LENGTH_MEASURE_WITH_UNIT ( LENGTH_MEASURE ( 25.4 ), #9000002 ) ;\n#9000002 = {millimetre} ;\n"
                + "#9000003 = DIMENSIONAL_EXPONENTS ( 1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 ) ;\n" + step[end..];
        }
        var inMillimetres = await Size(s => s);
        var inCentimetres = await Size(s => s.Replace(".MILLI.", ".CENTI."));
        var inInches = await Size(InInches);
        Assert.Equal(1.0, Math.Max(inMillimetres.X, inMillimetres.Y), 0.01);       // an 0402
        foreach (var (size, by) in new[] { (inCentimetres, 10f), (inInches, 25.4f) })
        {
            Assert.Equal(inMillimetres.X * by, size.X, 0.02);
            Assert.Equal(inMillimetres.Y * by, size.Y, 0.02);
            Assert.Equal(inMillimetres.Z * by, size.Z, 0.02);
        }
    }

    // Altium turns a mirrored text's box over about the text's location: it stores the box's centre as the snap point,
    // which lies to the left of the location. PcbText.Bounds has it so, and the ink has to fill it.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 90)]
    [InlineData(true, 90)]
    [InlineData(true, 30)]
    public async Task RenderAsync_InvertedText_FillsItsBounds(bool isMirrored, double rotation)
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc();
        doc.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(60), Coord.FromMm(60)));
        int layer = isMirrored ? 34 : 33;
        var text = new PcbText
        {
            Text = "FEED", Location = new CoordPoint(Coord.FromMm(30), Coord.FromMm(30)), Rotation = rotation, Layer = layer,
            Height = Coord.FromMm(3), TextKind = PcbTextKind.TrueType, IsTrueType = true, FontName = "Arial", IsMirrored = isMirrored,
            IsInverted = true, UseInvertedRectangle = true, InvertedRectWidth = Coord.FromMm(14), InvertedRectHeight = Coord.FromMm(5),
        };
        doc.AddText(text);

        var ink = (await FlatMeshes(doc))[isMirrored ? "Silkscreen.Bottom" : "Silkscreen.Top"].SelectMany(t => new[] { t.A, t.B, t.C }).ToList();

        Assert.Equal(text.Bounds.Min.X.ToMm(), ink.Min(p => p.X), 0.01);
        Assert.Equal(text.Bounds.Max.X.ToMm(), ink.Max(p => p.X), 0.01);
        Assert.Equal(text.Bounds.Min.Y.ToMm(), ink.Min(p => p.Y), 0.01);
        Assert.Equal(text.Bounds.Max.Y.ToMm(), ink.Max(p => p.Y), 0.01);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenderAsync_RoutedSlots_AreCutThroughTheBoard(bool isCut)
    {
        var doc = BoardWithRouting(
            (10, 10, 20, 10, 2),        // within the board
            (40, 15, 50, 15, 2),        // open at the right edge
            (0, 20, 40, 20, 2));        // right across: the board falls into two
        doc.AddFill(new PcbFill { Corner1 = new CoordPoint(Coord.FromMm(5), Coord.FromMm(5)), Corner2 = new CoordPoint(Coord.FromMm(35), Coord.FromMm(25)), Layer = 1 });

        var meshes = await FlatMeshes(doc, new GltfRenderSettings { CutRoutedSlots = isCut });

        foreach (var name in new[] { "Substrate", "SolderMask.Top", "Copper.Top Layer" })
        {
            bool IsThere(double x, double y) => Covers(meshes[name], x, y);
            Assert.Equal(!isCut, IsThere(15, 10));
            Assert.Equal(!isCut, IsThere(20.7, 10));            // the slot's round end
            Assert.Equal(!isCut, IsThere(30, 20.9));
            Assert.True(IsThere(15, 11.2) && IsThere(21.2, 10) && IsThere(30, 21.2) && IsThere(30, 18.8));
        }
        Assert.Equal(!isCut, Covers(meshes["Substrate"], 39.5, 15));
        Assert.True(Covers(meshes["Substrate"], 38.8, 15));
        Assert.True(Covers(meshes["Substrate"], 20, 28));       // what is cut off is still there
    }

    // The tool's path round a board, half its width outside the edge, takes nothing off it.
    [Fact]
    public async Task RenderAsync_RoutingRoundTheBoard_LeavesItWhole()
    {
        var doc = BoardWithRouting((-1, -1, 41, -1, 2), (41, -1, 41, 31, 2), (41, 31, -1, 31, 2), (-1, 31, -1, -1, 2));

        var meshes = await FlatMeshes(doc);

        foreach (var name in new[] { "Substrate", "SolderMask.Top" })
            foreach (var (x, y) in new[] { (0.02, 15), (39.98, 15), (20, 0.02), (20, 29.98), (20.0, 15.0) })
                Assert.True(Covers(meshes[name], x, y), $"{name} at {x}, {y}");
    }

    // 40 by 30 mm, with what a router cuts on a mechanical layer of its own.
    private static PcbDocument BoardWithRouting(params (double X0, double Y0, double X1, double Y1, double Width)[] strokes)
    {
        var doc = AltiumLibrary.CreateBlankPcbDoc();
        doc.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(40), Coord.FromMm(30)));
        doc.BoardParameters!["LAYER67MECHKIND"] = "RouteToolPath";
        // Something for the solder mask to be open over.
        doc.AddPad(new PcbPad { Location = new CoordPoint(Coord.FromMm(3), Coord.FromMm(3)), SizeTop = new CoordPoint(Coord.FromMm(1), Coord.FromMm(1)), Layer = 1 });
        foreach (var (x0, y0, x1, y1, width) in strokes)
            doc.AddTrack(new PcbTrack { Start = new CoordPoint(Coord.FromMm(x0), Coord.FromMm(y0)), End = new CoordPoint(Coord.FromMm(x1), Coord.FromMm(y1)), Width = Coord.FromMm(width), Layer = 67 });
        return doc;
    }

    // The triangles of each feature seen from above, in the board's millimetres.
    private static async Task<Dictionary<string, List<(System.Numerics.Vector2 A, System.Numerics.Vector2 B, System.Numerics.Vector2 C)>>> FlatMeshes(PcbDocument doc, GltfRenderSettings? settings = null)
    {
        using var ms = new MemoryStream();
        await new GltfRenderer().RenderAsync(doc, ms, settings);
        var glb = ms.ToArray();
        using var json = System.Text.Json.JsonDocument.Parse(ExtractGlbJson(glb));
        var root = json.RootElement;
        int bin = 20 + BitConverter.ToInt32(glb, 12) + 8;
        // The scene is centred on the board.
        var outline = doc.GetBoardOutline();
        var centre = new System.Numerics.Vector2((float)(outline.Min(p => p.X.ToMm()) + outline.Max(p => p.X.ToMm())) / 2, (float)(outline.Min(p => p.Y.ToMm()) + outline.Max(p => p.Y.ToMm())) / 2);
        (int Offset, int Count, bool IsWide) Data(int index)
        {
            var accessor = root.GetProperty("accessors")[index];
            var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
            int At(System.Text.Json.JsonElement e) => e.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            return (bin + At(view) + At(accessor), accessor.GetProperty("count").GetInt32(), accessor.GetProperty("componentType").GetInt32() == 5125);
        }
        var meshes = new Dictionary<string, List<(System.Numerics.Vector2, System.Numerics.Vector2, System.Numerics.Vector2)>>();
        foreach (var node in root.GetProperty("nodes").EnumerateArray())
        {
            if (!node.TryGetProperty("mesh", out var mesh)) continue;
            var primitive = root.GetProperty("meshes")[mesh.GetInt32()].GetProperty("primitives")[0];
            var (points, _, _) = Data(primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32());
            var (indices, count, isWide) = Data(primitive.GetProperty("indices").GetInt32());
            System.Numerics.Vector2 Corner(int i)
            {
                int at = points + (12 * (isWide ? BitConverter.ToInt32(glb, indices + (4 * i)) : BitConverter.ToUInt16(glb, indices + (2 * i))));
                return new System.Numerics.Vector2(BitConverter.ToSingle(glb, at), BitConverter.ToSingle(glb, at + 4)) + centre;
            }
            meshes[node.GetProperty("name").GetString()!] = Enumerable.Range(0, count / 3).Select(i => (Corner(3 * i), Corner((3 * i) + 1), Corner((3 * i) + 2))).ToList();
        }
        return meshes;
    }

    private static bool Covers(List<(System.Numerics.Vector2 A, System.Numerics.Vector2 B, System.Numerics.Vector2 C)> mesh, double x, double y)
    {
        var p = new System.Numerics.Vector2((float)x, (float)y);
        static float Side(System.Numerics.Vector2 a, System.Numerics.Vector2 b, System.Numerics.Vector2 p) => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));
        return mesh.Any(t =>
        {
            // Walls are seen edge on and cover nothing.
            if (Math.Abs(Side(t.A, t.B, t.C)) < 1e-6f) return false;
            var (a, b, c) = (Side(t.A, t.B, p), Side(t.B, t.C, p), Side(t.C, t.A, p));
            return (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0);
        });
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
