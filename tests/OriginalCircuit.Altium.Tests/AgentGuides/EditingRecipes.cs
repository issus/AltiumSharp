using System.Text.RegularExpressions;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/editing.md: changing existing sheets and libraries and saving them.</summary>
public sealed class EditingRecipes : AgentGuideTest
{
    [Fact]
    public async Task Edit_parameters_and_footprint_links_on_a_sheet()
    {
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("SPI Isolator.SchDoc"));

        foreach (var part in sheet.Components.Cast<SchComponent>().Where(c => Regex.IsMatch(c.Designator ?? "", @"^C\d+$")))
        {
            var rating = part.FindParameter("Voltage Rating");
            if (rating is null)
                part.AddParameter(new SchParameter { Name = "Voltage Rating", Value = "25V", IsVisible = false, Location = part.Location });
            else
                rating.Value = "25V";
        }

        foreach (var part in sheet.Components.Cast<SchComponent>())
            foreach (var footprint in part.Implementations.Cast<SchImplementation>().Where(i => i.ModelType == "PCBLIB"))
                if (footprint.ModelName == "CAP 0603_1608")
                    footprint.ModelName = "CAPC1608X90N";

        foreach (var part in sheet.Components.Cast<SchComponent>().Where(c => c.Designator?.StartsWith("FID") == true))
            foreach (var footprint in part.Implementations.Cast<SchImplementation>().Where(i => i.ModelType == "PCBLIB"))
                footprint.IsCurrent = footprint.ModelName == "Fiducial-1.5mm";

        await sheet.SaveAsync(Output("Sheet1-edited.SchDoc"));
        var edited = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Sheet1-edited.SchDoc"));
        foreach (var diagnostic in edited.Diagnostics)
            Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");

        var capacitors = sheet.Components.Cast<SchComponent>().Count(c => Regex.IsMatch(c.Designator ?? "", @"^C\d+$"));
        var parts = edited.Components.Cast<SchComponent>().ToList();
        Assert.True(capacitors > 0);
        Assert.Equal(capacitors, parts.Count(c => c.GetParameterValue("Voltage Rating") == "25V"));
        var footprints = parts.SelectMany(c => c.Implementations.Cast<SchImplementation>()).Select(i => i.ModelName).ToList();
        Assert.Contains("CAPC1608X90N", footprints);
        Assert.DoesNotContain("CAP 0603_1608", footprints);
        var fiducial = parts.First(c => c.Designator == "FID1").Implementations.Cast<SchImplementation>();
        Assert.Equal("Fiducial-1.5mm", fiducial.Single(i => i.IsCurrent).ModelName);
        Assert.DoesNotContain(edited.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task Remove_a_port_and_the_sheet_entry_that_joins_it()
    {
        var top = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("Overview.SchDoc"));
        var symbol = top.SheetSymbols.First(s => s.FileName == "DAC.SchDoc");

        foreach (var entry in symbol.Entries.Where(e => e.Name == "LDAC").ToList())
            top.RemoveSheetEntry(entry);
        var dac = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("DAC.SchDoc"));
        foreach (var port in dac.Ports.Where(p => p.Name == "LDAC").ToList())
            dac.RemovePort(port);

        await top.SaveAsync(Output("Overview.SchDoc"));
        await dac.SaveAsync(Output("DAC.SchDoc"));
        top = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Overview.SchDoc"));
        dac = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("DAC.SchDoc"));
        var original = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("Overview.SchDoc"));
        Assert.Equal(original.SheetSymbols.First(s => s.FileName == "DAC.SchDoc").Entries.Count - 1,
            top.SheetSymbols.First(s => s.FileName == "DAC.SchDoc").Entries.Count);
        Assert.DoesNotContain(dac.Ports, p => p.Name == "LDAC");
    }

    [Fact]
    public void Annotate_unnumbered_designators()
    {
        var sheet = new SchDocument();
        var resistor = ComponentPlacementTests.Symbol();
        sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)), new SchPlacementOptions { Designator = "R1" });
        sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(2000)));
        sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)));
        sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(500), Coord.FromMils(3000)));

        var numbered = sheet.Annotate();   // R? parts, top row first, each row left to right

        // Top to bottom, then left to right, skipping the R1 already used.
        Assert.Equal(["R1", "R3", "R4", "R2"], sheet.Components.Cast<SchComponent>().Select(c => c.Designator));
        Assert.Equal(3, numbered.Count);
    }

    [Fact]
    public async Task Edit_every_footprint_in_a_library()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));

        foreach (var footprint in footprints.Components.Cast<PcbComponent>())
        {
            foreach (var pad in footprint.Pads.Cast<PcbPad>().Where(p => p.Layer != 74))
            {
                pad.SolderMaskExpansionMode = 2;               // 0 none, 1 from the rules, 2 manual
                pad.SolderMaskExpansion = Coord.FromMm(0.05);
            }
        }
        await footprints.SaveAsync(Output("Footprints-edited.PcbLib"));

        var edited = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints-edited.PcbLib"));
        var pads = edited.Components.Cast<PcbComponent>().SelectMany(f => f.Pads.Cast<PcbPad>()).Where(p => p.Layer != 74).ToList();
        Assert.NotEmpty(pads);
        Assert.All(pads, p =>
        {
            Assert.Equal(2, p.SolderMaskExpansionMode);
            Assert.Equal(0.05, p.SolderMaskExpansion.ToMm(), 3);
        });
    }
}
