using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;
using SkiaSharp;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/footprints.md.</summary>
public sealed class FootprintRecipes : AgentGuideTest
{
    // Saves the library, reads it back and returns the named footprint as read.
    private async Task<(PcbLibrary Library, PcbComponent Footprint)> SaveAndRead(PcbLibrary library, string name)
    {
        var path = Output(Guid.NewGuid().ToString("N") + ".PcbLib");
        await library.SaveAsync(path);
        var read = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path);
        Assert.DoesNotContain(read.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return (read, (PcbComponent)read[name]!);
    }

    private static PcbPad PadNamed(PcbComponent footprint, string designator) =>
        footprint.Pads.Cast<PcbPad>().Single(p => p.Designator == designator);

    [Fact]
    public async Task Make_a_library_and_a_footprint()
    {
        var library = new PcbLibrary();
        var footprint = PcbComponent.Create("SOIC127P600X175-8N")
            .WithDescription("SOIC-8, 1.27 mm pitch, 3.9 x 4.9 mm body")
            .WithHeight(Coord.FromMm(1.75))
            .Build();
        library.Add(footprint);

        var (_, read) = await SaveAndRead(library, "SOIC127P600X175-8N");
        Assert.Equal("SOIC-8, 1.27 mm pitch, 3.9 x 4.9 mm body", read.Description);
        Assert.Equal(1.75, read.Height.ToMm(), 3);
    }

    [Fact]
    public async Task Smd_pads()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SMD" };
        library.Add(footprint);

        var rectangular = PcbPad.Create("1").At(Coord.FromMm(-2), Coord.FromMm(0))
            .Size(Coord.FromMm(1.0), Coord.FromMm(1.2)).Shape(PadShape.Rectangular).Smd().Build();
        var rounded = PcbPad.Create("2").At(Coord.FromMm(0), Coord.FromMm(0))
            .Size(Coord.FromMm(1.0), Coord.FromMm(1.2)).Shape(PadShape.RoundedRectangle).CornerRadius(25).Smd().Build();
        var round = PcbPad.Create("3").At(Coord.FromMm(2), Coord.FromMm(0))
            .Size(Coord.FromMm(1.0)).Shape(PadShape.Round).Smd().Build();
        var oval = PcbPad.Create("4").At(Coord.FromMm(4), Coord.FromMm(0))
            .Size(Coord.FromMm(0.6), Coord.FromMm(1.4)).Shape(PadShape.Round).Rotation(45).Smd().Build();
        footprint.AddPad(rectangular);
        footprint.AddPad(rounded);
        footprint.AddPad(round);
        footprint.AddPad(oval);

        var (_, read) = await SaveAndRead(library, "SMD");
        Assert.Equal(4, read.Pads.Count);
        Assert.All(read.Pads.Cast<PcbPad>(), p => Assert.Equal(1, p.Layer));
        Assert.All(read.Pads.Cast<PcbPad>(), p => Assert.Equal(0, p.HoleSize.ToRaw()));
        Assert.Equal(PadShape.Rectangular, PadNamed(read, "1").ShapeTop);
        Assert.Equal(PadShape.RoundedRectangle, PadNamed(read, "2").ShapeTop);
        Assert.Equal(25, PadNamed(read, "2").CornerRadiusPercentage);
        Assert.Equal(PadShape.Round, PadNamed(read, "3").ShapeTop);
        Assert.Equal(1.4, PadNamed(read, "4").SizeTop.Y.ToMm(), 3);
        Assert.Equal(45, PadNamed(read, "4").Rotation, 3);
        Assert.Equal(-2, PadNamed(read, "1").Location.X.ToMm(), 3);
    }

    [Fact]
    public async Task Through_hole_pads()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "TH" };
        library.Add(footprint);

        var pin1 = PcbPad.Create("1").At(Coord.FromMm(0), Coord.FromMm(0))
            .Size(Coord.FromMm(1.7)).Shape(PadShape.Rectangular).ThroughHole(Coord.FromMm(1.0)).Build();
        var pin2 = PcbPad.Create("2").At(Coord.FromMm(2.54), Coord.FromMm(0))
            .Size(Coord.FromMm(1.7)).ThroughHole(Coord.FromMm(1.0)).Build();
        var mountingHole = PcbPad.Create("").At(Coord.FromMm(8), Coord.FromMm(0))
            .Size(Coord.FromMm(3.2)).ThroughHole(Coord.FromMm(3.2)).Plated(false).Build();
        footprint.AddPad(pin1);
        footprint.AddPad(pin2);
        footprint.AddPad(mountingHole);

        var (_, read) = await SaveAndRead(library, "TH");
        Assert.All(read.Pads.Cast<PcbPad>(), p => Assert.Equal(74, p.Layer));
        Assert.Equal(1.0, PadNamed(read, "1").HoleSize.ToMm(), 3);
        Assert.Equal(PadShape.Rectangular, PadNamed(read, "1").ShapeTop);
        Assert.Equal(PadShape.Round, PadNamed(read, "2").ShapeTop);
        Assert.True(PadNamed(read, "2").IsPlated);
        Assert.False(PadNamed(read, "").IsPlated);
        Assert.Equal(3.2, PadNamed(read, "").HoleSize.ToMm(), 3);
    }

    [Fact]
    public async Task Slotted_holes()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SLOT" };
        library.Add(footprint);

        var slot = PcbPad.Create("1").At(Coord.FromMm(0), Coord.FromMm(0))
            .Size(Coord.FromMm(2.9), Coord.FromMm(1.4)).ThroughHole(Coord.FromMm(0.7)).Build();
        slot.HoleType = PadHoleType.Slot;
        slot.HoleSlotLength = Coord.FromMm(2.2).ToRaw();      // end to end; HoleSize is the slot's width
        slot.Rotation = 90;                                   // a vertical slot: the slot turns with the pad
        footprint.AddPad(slot);

        var (_, read) = await SaveAndRead(library, "SLOT");
        var pad = PadNamed(read, "1");
        Assert.Equal(PadHoleType.Slot, pad.HoleType);
        Assert.Equal(2.2, Coord.FromRaw(pad.HoleSlotLength).ToMm(), 3);
        Assert.Equal(0.7, pad.HoleSize.ToMm(), 3);
        Assert.Equal(90, pad.Rotation, 3);
    }

    [Fact]
    public async Task Pin_in_paste_copper_offset_from_the_hole()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "PIP" };
        library.Add(footprint);

        var pinInPaste = PcbPad.Create("3").At(Coord.FromMm(3), Coord.FromMm(0))
            .Size(Coord.FromMm(1.6), Coord.FromMm(0.8)).ThroughHole(Coord.FromMm(0.4)).Build();
        Array.Fill(pinInPaste.OffsetXFromHoleCenter, Coord.FromMm(0.4).ToRaw());   // copper 0.4 mm right of the hole, every layer
        footprint.AddPad(pinInPaste);
        var topCopperAt = pinInPaste.CopperCenter(1);         // (3.4, 0) mm; Location stays the hole's centre

        Assert.Equal(3.4, topCopperAt.X.ToMm(), 3);
        var (_, read) = await SaveAndRead(library, "PIP");
        var pad = PadNamed(read, "3");
        Assert.Equal(3.0, pad.Location.X.ToMm(), 3);
        Assert.Equal(3.4, pad.CopperCenter(1).X.ToMm(), 3);
        Assert.Equal(3.4, pad.CopperCenter(32).X.ToMm(), 3);
    }

    [Fact]
    public async Task Soic_pad_rows_from_parameters()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SOIC127P600X175-8N" };
        library.Add(footprint);

        const int pins = 8;
        double pitch = 1.27, span = 5.4;                      // mm: pin pitch; pad centre to pad centre across the body
        for (var i = 0; i < pins; i++)
        {
            var left = i < pins / 2;                          // pins 1-4 down the left, 5-8 up the right
            var row = left ? i : pins - 1 - i;
            var x = left ? -span / 2 : span / 2;
            var y = ((pins / 2 - 1) / 2.0 - row) * pitch;
            footprint.AddPad(PcbPad.Create((i + 1).ToString())
                .At(Coord.FromMm(x), Coord.FromMm(y))
                .Size(Coord.FromMm(1.55), Coord.FromMm(0.6))
                .Shape(i == 0 ? PadShape.Rectangular : PadShape.RoundedRectangle)
                .Smd().Build());
        }

        var (_, read) = await SaveAndRead(library, "SOIC127P600X175-8N");
        Assert.Equal(8, read.Pads.Count);
        var p1 = PadNamed(read, "1");
        Assert.Equal(-2.7, p1.Location.X.ToMm(), 3);
        Assert.Equal(1.905, p1.Location.Y.ToMm(), 3);
        Assert.Equal(PadShape.Rectangular, p1.ShapeTop);
        Assert.Equal(-1.905, PadNamed(read, "4").Location.Y.ToMm(), 3);
        var p5 = PadNamed(read, "5");
        Assert.Equal(2.7, p5.Location.X.ToMm(), 3);
        Assert.Equal(-1.905, p5.Location.Y.ToMm(), 3);
        Assert.Equal(1.905, PadNamed(read, "8").Location.Y.ToMm(), 3);
    }

    [Fact]
    public async Task Qfn_pads_turned_onto_four_sides()
    {
        var library = new PcbLibrary();

        int perSide = 4;
        double qfnPitch = 0.5, padCentre = 1.45;              // mm: 16 pins, pad centres 1.45 mm from the middle
        var qfn = PcbComponent.Create("QFN50P300X300X80-17N").Build();
        var number = 1;
        for (var side = 0; side < 4; side++)                  // left, bottom, right, top: counter-clockwise
        {
            for (var i = 0; i < perSide; i++)
            {
                var along = ((perSide - 1) / 2.0 - i) * qfnPitch;
                var pad = PcbPad.Create((number++).ToString())
                    .At(Coord.FromMm(-padCentre), Coord.FromMm(along))
                    .Size(Coord.FromMm(0.8), Coord.FromMm(0.25))
                    .Shape(PadShape.RoundedRectangle).Smd().Build();
                pad.Rotate(side * 90, CoordPoint.Zero);       // turn the left row onto each side
                qfn.AddPad(pad);
            }
        }
        qfn.AddPad(PcbPad.Create("17").At(Coord.FromMm(0), Coord.FromMm(0))
            .Size(Coord.FromMm(1.7)).Shape(PadShape.Rectangular).Smd().Build());   // exposed pad
        library.Add(qfn);

        var (_, read) = await SaveAndRead(library, "QFN50P300X300X80-17N");
        Assert.Equal(17, read.Pads.Count);
        Assert.Equal(-1.45, PadNamed(read, "1").Location.X.ToMm(), 3);
        Assert.Equal(0.75, PadNamed(read, "1").Location.Y.ToMm(), 3);
        Assert.Equal(-0.75, PadNamed(read, "5").Location.X.ToMm(), 3);
        Assert.Equal(-1.45, PadNamed(read, "5").Location.Y.ToMm(), 3);
        Assert.Equal(90, PadNamed(read, "5").Rotation, 3);
        Assert.Equal(1.45, PadNamed(read, "9").Location.X.ToMm(), 3);
        Assert.Equal(-0.75, PadNamed(read, "9").Location.Y.ToMm(), 3);
        Assert.Equal(1.45, PadNamed(read, "16").Location.Y.ToMm(), 3);
        Assert.Equal(-0.75, PadNamed(read, "16").Location.X.ToMm(), 3);
    }

    [Fact]
    public async Task Solder_mask_and_paste_expansion()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "EP" };
        library.Add(footprint);

        var thermal = PcbPad.Create("9").At(Coord.FromMm(0), Coord.FromMm(0))
            .Size(Coord.FromMm(2.4)).Shape(PadShape.Rectangular).Smd().Build();
        thermal.SolderMaskExpansionMode = 2;                  // 0 none, 1 from the board's rules (the default), 2 manual
        thermal.SolderMaskExpansion = Coord.FromMm(0.05);
        thermal.PasteMaskExpansionMode = 2;
        thermal.PasteMaskExpansion = Coord.FromMm(-0.3);      // a stencil opening 0.3 mm smaller all round
        footprint.AddPad(thermal);

        var (_, read) = await SaveAndRead(library, "EP");
        var pad = PadNamed(read, "9");
        Assert.Equal(2, pad.SolderMaskExpansionMode);
        Assert.Equal(0.05, pad.SolderMaskExpansion.ToMm(), 3);
        Assert.Equal(2, pad.PasteMaskExpansionMode);
        Assert.Equal(-0.3, pad.PasteMaskExpansion.ToMm(), 3);
    }

    [Fact]
    public async Task Windowed_paste()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "EP" };
        library.Add(footprint);
        var thermal = PcbPad.Create("9").At(Coord.FromMm(0), Coord.FromMm(0))
            .Size(Coord.FromMm(2.4)).Shape(PadShape.Rectangular).Smd().Build();
        footprint.AddPad(thermal);

        thermal.PasteMaskExpansionMode = 2;
        thermal.PasteMaskExpansion = Coord.FromMm(-5);        // no paste from the pad itself
        foreach (var (x, y) in new[] { (-0.6, -0.6), (0.6, -0.6), (-0.6, 0.6), (0.6, 0.6) })
            footprint.AddFill(PcbFill.Create().From(Coord.FromMm(x - 0.45), Coord.FromMm(y - 0.45))
                .To(Coord.FromMm(x + 0.45), Coord.FromMm(y + 0.45)).OnLayer(35).Build());   // 35 = Top Paste

        var (_, read) = await SaveAndRead(library, "EP");
        Assert.Equal(4, read.Fills.Count);
        Assert.All(read.Fills.Cast<PcbFill>(), f => Assert.Equal(35, f.Layer));
        Assert.Equal(-5, PadNamed(read, "9").PasteMaskExpansion.ToMm(), 3);
    }

    [Fact]
    public async Task Silkscreen_outline_and_pin_1_marker()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SOIC127P600X175-8N" };
        library.Add(footprint);

        static void AddOutline(PcbComponent footprint, double halfX, double halfY, double width, int layer)
        {
            var corners = new[] { (-halfX, halfY), (halfX, halfY), (halfX, -halfY), (-halfX, -halfY) };
            for (var i = 0; i < 4; i++)
            {
                var (x1, y1) = corners[i];
                var (x2, y2) = corners[(i + 1) % 4];
                footprint.AddTrack(PcbTrack.Create()
                    .From(Coord.FromMm(x1), Coord.FromMm(y1)).To(Coord.FromMm(x2), Coord.FromMm(y2))
                    .Width(Coord.FromMm(width)).Layer(layer).Build());
            }
        }

        AddOutline(footprint, 1.6, 2.5, 0.12, 33);            // 33 = Top Overlay, clear of the pads
        footprint.AddArc(PcbArc.Create().Center(Coord.FromMm(-3.8), Coord.FromMm(2.4))
            .Radius(Coord.FromMm(0.1)).FullCircle().Width(Coord.FromMm(0.2)).Layer(33).Build());   // pin-1 dot
        footprint.AddText(PcbText.Create(".Designator").At(Coord.FromMm(-1.95), Coord.FromMm(3.0))
            .Height(Coord.FromMm(1.0)).StrokeWidth(Coord.FromMm(0.15)).Layer(33).Build());   // At is the text's bottom-left

        var (_, read) = await SaveAndRead(library, "SOIC127P600X175-8N");
        Assert.Equal(4, read.Tracks.Count);
        Assert.All(read.Tracks.Cast<PcbTrack>(), t => Assert.Equal(33, t.Layer));
        Assert.All(read.Tracks.Cast<PcbTrack>(), t => Assert.Equal(0.12, t.Width.ToMm(), 3));
        var dot = (PcbArc)Assert.Single(read.Arcs);
        Assert.Equal(-3.8, dot.Center.X.ToMm(), 3);
        Assert.Equal(360, dot.EndAngle - dot.StartAngle, 3);
        var text = (PcbText)Assert.Single(read.Texts);
        Assert.Equal(".Designator", text.Text);
        Assert.Equal(33, text.Layer);
    }

    [Fact]
    public async Task Courtyard_and_assembly_on_mechanical_layers()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SOIC127P600X175-8N" };
        library.Add(footprint);
        static void AddOutline(PcbComponent footprint, double halfX, double halfY, double width, int layer)
        {
            var corners = new[] { (-halfX, halfY), (halfX, halfY), (halfX, -halfY), (-halfX, -halfY) };
            for (var i = 0; i < 4; i++)
            {
                var (x1, y1) = corners[i];
                var (x2, y2) = corners[(i + 1) % 4];
                footprint.AddTrack(PcbTrack.Create()
                    .From(Coord.FromMm(x1), Coord.FromMm(y1)).To(Coord.FromMm(x2), Coord.FromMm(y2))
                    .Width(Coord.FromMm(width)).Layer(layer).Build());
            }
        }

        var layers = library.MechanicalLayers;
        var assembly = layers.AddComponentLayerPair(PcbComponentLayerType.Assembly);
        var courtyard = layers.AddComponentLayerPair(PcbComponentLayerType.Courtyard);
        AddOutline(footprint, 1.95, 2.45, 0.1, assembly.TopLayer);       // the body
        AddOutline(footprint, 3.73, 2.7, 0.05, courtyard.TopLayer);      // body and pads, plus 0.25 mm

        var (readLibrary, read) = await SaveAndRead(library, "SOIC127P600X175-8N");
        var readCourtyard = readLibrary.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Courtyard);
        var readAssembly = readLibrary.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Assembly);
        Assert.NotNull(readCourtyard);
        Assert.NotNull(readAssembly);
        Assert.Equal(courtyard.TopLayer, readCourtyard.Value.TopLayer);
        Assert.Equal(4, read.Tracks.Count(t => t.Layer == readCourtyard.Value.TopLayer));
        Assert.Equal(4, read.Tracks.Count(t => t.Layer == readAssembly.Value.TopLayer));
        Assert.InRange(courtyard.TopLayer, 57, 72);
    }

    [Fact]
    public async Task Extruded_3d_body()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SOIC127P600X175-8N" };
        library.Add(footprint);

        var body3D = library.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Body3D)
            ?? library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Body3D);
        var body = PcbComponentBody.Create()
            .AddPoint(Coord.FromMm(-1.95), Coord.FromMm(-2.45)).AddPoint(Coord.FromMm(1.95), Coord.FromMm(-2.45))
            .AddPoint(Coord.FromMm(1.95), Coord.FromMm(2.45)).AddPoint(Coord.FromMm(-1.95), Coord.FromMm(2.45))
            .StandoffHeight(Coord.FromMm(0.1)).OverallHeight(Coord.FromMm(1.75))
            .Build();
        body.Layer = body3D.TopLayer;
        footprint.AddComponentBody(body);

        var (_, read) = await SaveAndRead(library, "SOIC127P600X175-8N");
        var readBody = (PcbComponentBody)Assert.Single(read.ComponentBodies);
        Assert.Equal(4, readBody.Outline.Count);
        Assert.Equal(1.75, readBody.OverallHeight.ToMm(), 3);
        Assert.Equal(0.1, readBody.StandoffHeight.ToMm(), 3);
        Assert.Equal(body3D.TopLayer, readBody.Layer);
    }

    [Fact]
    public async Task Embedded_step_model()
    {
        // A real STEP payload, written out as the file the recipe reads.
        var source = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample(Path.Combine("Generated", "Individual", "PCB", "BODY_3D_STEP.PcbLib")));
        await File.WriteAllTextAsync(Output("SOIC-8.step"), source.Models[0].StepData);
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SOIC127P600X175-8N" };
        library.Add(footprint);

        var model = new PcbModel
        {
            Id = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}",
            Name = "SOIC-8.step",
            StepData = File.ReadAllText(Output("SOIC-8.step")),
        };
        model.RecomputeChecksum();
        library.Models.Add(model);

        var body3D = library.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Body3D)
            ?? library.MechanicalLayers.AddComponentLayerPair(PcbComponentLayerType.Body3D);
        var stepBody = PcbComponentBody.Create()
            .AddPoint(Coord.FromMm(-1.95), Coord.FromMm(-2.45)).AddPoint(Coord.FromMm(1.95), Coord.FromMm(-2.45))
            .AddPoint(Coord.FromMm(1.95), Coord.FromMm(2.45)).AddPoint(Coord.FromMm(-1.95), Coord.FromMm(2.45))
            .OverallHeight(Coord.FromMm(1.75))
            .ModelId(model.Id)
            .Build();
        stepBody.ModelName = model.Name;
        stepBody.ModelChecksum = model.Checksum;
        stepBody.Layer = body3D.TopLayer;
        footprint.AddComponentBody(stepBody);

        var (readLibrary, read) = await SaveAndRead(library, "SOIC127P600X175-8N");
        var readModel = Assert.Single(readLibrary.Models);
        Assert.Equal(model.Id, readModel.Id);
        Assert.Equal("SOIC-8.step", readModel.Name);
        Assert.Equal(source.Models[0].StepData.Length, readModel.StepData.Length);
        var readBody = (PcbComponentBody)Assert.Single(read.ComponentBodies);
        Assert.Equal(model.Id, readBody.ModelId);
        Assert.Equal("SOIC-8.step", readBody.ModelName);
    }

    [Fact]
    public async Task Custom_shape_pads()
    {
        var library = new PcbLibrary();

        var footprint = new PcbComponent { Name = "FTDFN-8" };
        var pad = PcbPad.Create("1").At(Coord.FromMm(-0.9), Coord.FromMm(0.6)).Smd(1).Build();
        var land = PcbRegion.Create().OnLayer(1)
            .AddPoint(Coord.FromMm(-1.1), Coord.FromMm(0.75)).AddPoint(Coord.FromMm(-0.3), Coord.FromMm(0.75))
            .AddPoint(Coord.FromMm(-0.3), Coord.FromMm(0.45)).AddPoint(Coord.FromMm(-0.8), Coord.FromMm(0.45))
            .AddPoint(Coord.FromMm(-0.8), Coord.FromMm(0.0)).AddPoint(Coord.FromMm(-1.1), Coord.FromMm(0.0))
            .Build();
        footprint.AddCustomPad(pad, land);   // pad becomes 1 x 1 mil round; land is linked to it
        library.Add(footprint);

        var (_, read) = await SaveAndRead(library, "FTDFN-8");
        var readPad = PadNamed(read, "1");
        Assert.Equal(1, readPad.SizeTop.X.ToMils(), 3);
        var shape = Assert.Single(read.GetCustomPadShapes(readPad));
        Assert.Equal(6, shape.Outline.Count);
        Assert.Equal(1, shape.Layer);
    }

    [Fact]
    public async Task Deterministic_output()
    {
        var library = new PcbLibrary { DeterministicSeed = "SOIC-8 rev 1" };
        library.Add(PcbComponent.Create("SOIC127P600X175-8N")
            .AddPad(p => p.At(Coord.FromMm(-2.7), Coord.FromMm(1.905)).Size(Coord.FromMm(1.55), Coord.FromMm(0.6)).Smd())
            .Build());
        await library.SaveAsync(Output("first.PcbLib"));
        await library.SaveAsync(Output("second.PcbLib"));
        var same = File.ReadAllBytes(Output("first.PcbLib")).SequenceEqual(File.ReadAllBytes(Output("second.PcbLib")));   // true

        Assert.True(same);

        // Without the seed, the two saves differ (fresh ids and times).
        var random = new PcbLibrary();
        random.Add(PcbComponent.Create("X").Build());
        await random.SaveAsync(Output("a.PcbLib"));
        var other = new PcbLibrary();
        other.Add(PcbComponent.Create("X").Build());
        await other.SaveAsync(Output("b.PcbLib"));
        Assert.False(File.ReadAllBytes(Output("a.PcbLib")).SequenceEqual(File.ReadAllBytes(Output("b.PcbLib"))));
    }

    [Fact]
    public async Task Save_read_back_and_render_to_check()
    {
        var library = new PcbLibrary();
        var footprint = new PcbComponent { Name = "SOIC127P600X175-8N" };
        library.Add(footprint);
        for (var i = 0; i < 8; i++)
        {
            var left = i < 4;
            footprint.AddPad(PcbPad.Create((i + 1).ToString())
                .At(Coord.FromMm(left ? -2.7 : 2.7), Coord.FromMm((1.5 - (left ? i : 7 - i)) * 1.27))
                .Size(Coord.FromMm(1.55), Coord.FromMm(0.6)).Smd().Build());
        }

        await library.SaveAsync(Output("Footprints.PcbLib"));

        var reread = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        var check = (PcbComponent)reread["SOIC127P600X175-8N"]!;
        Console.WriteLine($"{check.Name}: {check.Pads.Count} pads, {check.Bounds.Width.ToMm():F2} x {check.Bounds.Height.ToMm():F2} mm");
        foreach (var pad in check.Pads.Cast<PcbPad>())
            Console.WriteLine($"  {pad.Designator}: ({pad.Location.X.ToMm():F3}, {pad.Location.Y.ToMm():F3}) mm, {pad.ShapeTop} {pad.SizeTop.X.ToMm():F2} x {pad.SizeTop.Y.ToMm():F2}");

        await new RasterRenderer().RenderAsync(check, Output("SOIC-8.png"), new RenderOptions { Width = 1000, Height = 1000 });

        Assert.Equal(8, check.Pads.Count);
        Assert.Equal(6.95, check.Bounds.Width.ToMm(), 2);
        using var image = SKBitmap.Decode(Output("SOIC-8.png"));
        Assert.Equal(1000, image.Width);
        Assert.True(image.Pixels.Distinct().Count() > 2);
    }
}
