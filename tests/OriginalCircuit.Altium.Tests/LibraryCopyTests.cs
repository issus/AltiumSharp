using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Adding a symbol or footprint from one library to another brings what it depends on: its text's fonts, and the
/// embedded 3D models its bodies show.
/// </summary>
public sealed class LibraryCopyTests
{
    private static string TestData(string name) =>
        Path.Combine(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..")), "TestData", name);

    [Fact]
    public void AddingASymbolFromAnotherLibrary_GivesItsTextTheSameFonts()
    {
        var source = new SchLibrary();
        var arial = source.AddFont("Arial", 12, bold: true);
        var symbol = new SchComponent { Name = "AMP", DesignatorPrefix = "U" };
        source.Add(symbol);
        symbol.AddLabel(new SchLabel { Text = "AMP", Location = CoordPoint.Zero, FontId = arial, OwnerPartId = 1 });
        symbol.AddPin(new SchPin { Name = "IN", Designator = "1", Length = Coord.FromMils(200), OwnerPartId = 1, NameFontMode = 1, NameCustomFontId = arial });

        var target = new SchLibrary();
        target.AddFont("Courier New", 8);              // the target's font 2 is another font
        target.Add(symbol);

        using var ms = new MemoryStream();
        new SchLibWriter().Write(target, ms);
        ms.Position = 0;
        var read = new SchLibReader().Read(ms);
        var component = (SchComponent)read["AMP"]!;
        var label = component.Labels.Cast<SchLabel>().Single();
        var font = read.Fonts.Single(f => f.FontId == label.FontId);
        Assert.Equal("Arial", font.Name);
        Assert.True(font.Bold);
        Assert.Equal(12, font.Size);
        Assert.Equal(label.FontId, component.Pins.Cast<SchPin>().Single().NameCustomFontId);
        Assert.Contains(read.Fonts, f => f.Name == "Courier New");
    }

    [SkippableFact]
    public void AddingAFootprintFromAnotherLibrary_BringsItsEmbeddedModels()
    {
        var path = TestData("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib");
        Skip.IfNot(File.Exists(path), "Test data not available");
        var source = new PcbLibReader().Read(File.OpenRead(path));
        var footprint = (PcbComponent)source.Components.Single();
        var modelId = footprint.ComponentBodies.Cast<PcbComponentBody>().Single(b => !string.IsNullOrEmpty(b.ModelId)).ModelId;

        var target = new PcbLibrary();
        target.Add(footprint);
        Assert.Single(target.Models);

        using var ms = new MemoryStream();
        new PcbLibWriter().Write(target, ms);
        ms.Position = 0;
        var read = new PcbLibReader().Read(ms);
        var model = Assert.Single(read.Models);
        Assert.Equal(modelId, model.Id, ignoreCase: true);
        Assert.False(string.IsNullOrEmpty(model.StepData));
        Assert.Equal(source.Models.Single().StepData.Length, model.StepData.Length);
    }

    [SkippableFact]
    public void AddModelsUsedBy_AddsOnlyMissingModelsTheFootprintShows()
    {
        var path = TestData("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib");
        Skip.IfNot(File.Exists(path), "Test data not available");
        var source = new PcbLibReader().Read(File.OpenRead(path));
        var footprint = (PcbComponent)source.Components.Single();
        var target = new PcbLibrary();

        var unused = new PcbModel { Id = "{00000000-0000-0000-0000-000000000001}", Name = "unused.step" };
        Assert.Equal(1, target.AddModelsUsedBy(footprint, source.Models.Append(unused)));
        Assert.Equal(0, target.AddModelsUsedBy(footprint, source.Models));
        Assert.Single(target.Models);
    }
}
