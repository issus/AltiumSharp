using System.Text;
using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/schematic-review.md.</summary>
public sealed class SchematicReviewRecipes : AgentGuideTest
{
    // The SPI Isolator sheet with review problems planted: R5 unannotated, C5 renamed to a second C4, C7's footprint
    // link removed, R3 without a manufacturer, D1's comment naming a missing parameter, one INA net label renamed
    // IN_A, and a two-part MCU placed as IC9 (both parts) and IC10 (part A only).
    private async Task PlantProblemsAsync()
    {
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("SPI Isolator.SchDoc"));
        SchComponent Part(string designator) => sheet.Components.Cast<SchComponent>().First(c => c.Designator == designator);

        Part("R5").FindParameter("Designator")!.Value = "R?";
        Part("C5").FindParameter("Designator")!.Value = "C4";
        var c7 = Part("C7");
        foreach (var link in c7.Implementations.Cast<SchImplementation>().ToList())
            c7.RemoveImplementation(link);
        Part("R3").FindParameter("Manufacturer")!.Value = "";
        Part("D1").FindParameter("Comment")!.Value = "=Colour";
        Part("D1").Comment = "=Colour";
        ((SchNetLabel)sheet.NetLabels.First(l => l.Text == "INA")).Text = "IN_A";

        var mcu = (await AltiumLibrary.OpenSchLibAsync(Sample("SCH - MCU - STM32 - ST MICROELECTRONICS STM32U535CBUX UFQFPN48.SchLib"))).Components[0];
        sheet.PlaceComponent(mcu, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(20000)), new SchPlacementOptions { PartId = 1, Designator = "IC9" });
        sheet.PlaceComponent(mcu, new CoordPoint(Coord.FromMils(12000), Coord.FromMils(20000)), new SchPlacementOptions { PartId = 2, Designator = "IC9" });
        sheet.PlaceComponent(mcu, new CoordPoint(Coord.FromMils(22000), Coord.FromMils(20000)), new SchPlacementOptions { PartId = 1, Designator = "IC10" });
        await sheet.SaveAsync(Output("Sheet1.SchDoc"));

        // A footprint library with every footprint the sheet uses except the LED's.
        var library = new PcbLibrary();
        foreach (var name in sheet.Components.Cast<SchComponent>().SelectMany(c => c.Implementations).Where(i => i.ModelType == "PCBLIB")
                     .Select(i => i.ModelName!).Distinct().Where(n => n != "LED 0603_1608 GREEN"))
            library.Add(new PcbComponent { Name = name });
        await library.SaveAsync(Output("Footprints.PcbLib"));
    }

    [Fact]
    public async Task Review_a_sheet()
    {
        await PlantProblemsAsync();

        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Sheet1.SchDoc"));
        var parts = sheet.Components.Cast<SchComponent>().Where(c => c.ComponentType != ComponentType.Graphical).ToList();

        static string? Footprint(SchComponent part) =>
            part.Implementations.FirstOrDefault(i => i.ModelType == "PCBLIB" && i.IsCurrent)?.ModelName
            ?? part.Implementations.FirstOrDefault(i => i.ModelType == "PCBLIB")?.ModelName;

        foreach (var part in parts)
            Console.WriteLine($"{part.Designator,-6} {part.GetResolvedComment(sheet),-24} {part.GetParameterValue("Value"),-10} {Footprint(part)}");

        Assert.Equal(53, parts.Count);
        Assert.Equal("CAP 0603_1608", Footprint(parts.First(p => p.Designator == "C13")));
        Assert.Equal("Fiducial-1mm", Footprint(parts.First(p => p.Designator == "FID1")));   // the current one of three

        // Parts with no footprint
        var noFootprint = parts.Where(p => Footprint(p) is null).Select(p => p.Designator).Distinct().ToList();

        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        var unknownFootprint = parts.Where(p => Footprint(p) is { } name && !footprints.Contains(name))
            .Select(p => $"{p.Designator} ({Footprint(p)})").ToList();

        Assert.Equal(new[] { "C7", "IC9", "IC10" }, noFootprint);
        Assert.Equal(new[] { "D1 (LED 0603_1608 GREEN)", "D2 (LED 0603_1608 GREEN)" }, unknownFootprint.Order());

        // Missing values and parameters
        string[] required = ["Part Number", "Manufacturer"];
        var parameterProblems = new List<string>();
        foreach (var part in parts.Where(p => p.ComponentType.IsInBom()).DistinctBy(p => p.Designator))
        {
            foreach (var name in required.Where(name => string.IsNullOrWhiteSpace(part.GetParameterValue(name))))
                parameterProblems.Add($"{part.Designator}: no {name}");
            var comment = part.GetResolvedComment(sheet);
            if (string.IsNullOrWhiteSpace(comment) || comment.StartsWith('=') || comment == "*")
                parameterProblems.Add($"{part.Designator}: comment \"{comment}\" does not resolve");
        }

        // The sample's fiducials are typed Standard, not Standard (No BOM), so they are BOM parts here: a real finding.
        Assert.Equal(new[] { "FID1", "FID2", "FID3" }, parameterProblems.Where(p => p.StartsWith("FID")).Select(p => p[..4]).Distinct());
        Assert.Equal(new[]
        {
            "D1: comment \"=Colour\" does not resolve",
            "R3: no Manufacturer",
            "IC9: no Part Number", "IC9: no Manufacturer", "IC9: comment \"*\" does not resolve",
            "IC10: no Part Number", "IC10: no Manufacturer", "IC10: comment \"*\" does not resolve",
        }, parameterProblems.Where(p => !p.StartsWith("FID")));

        // Unannotated designators
        var unannotated = parts.Where(p => p.Designator is null || p.Designator.Contains('?'))
            .Select(p => $"{p.Designator ?? "(none)"} {p.LibReference}").ToList();

        Assert.Equal(new[] { "R? Resistor" }, unannotated);

        // Duplicate designators
        var duplicates = parts.Where(p => p.Designator is not null && !p.Designator.Contains('?'))
            .GroupBy(p => p.Designator!, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(p => p.LibReference).Distinct().Count() > 1 || g.Select(p => p.CurrentPartId).Distinct().Count() < g.Count())
            .Select(g => g.Key).ToList();

        Assert.Equal(new[] { "C4" }, duplicates);   // IC9's two parts are not a duplicate

        var compiled = ProjectHierarchy.Build(null, [sheet]);
        Console.WriteLine($"Duplicates: {string.Join(", ", compiled.DuplicateDesignators)}");
        foreach (var diagnostic in compiled.Diagnostics.Where(d => d.Code is AltiumDiagnosticCode.DuplicateDesignator or AltiumDiagnosticCode.UnannotatedDesignator))
            Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");

        Assert.Equal(new[] { "C4" }, compiled.DuplicateDesignators);
        Assert.Contains(compiled.Diagnostics, d => d.Code == AltiumDiagnosticCode.UnannotatedDesignator);
        Assert.Equal(2, compiled.FindComponent("IC9")!.Parts.Count);

        // BOM
        var bom = parts.Where(p => p.ComponentType.IsInBom() && p.Designator is not null)
            .GroupBy(p => p.Designator!).Select(g => g.First())
            .GroupBy(p => (Comment: p.GetResolvedComment(sheet) ?? "", Footprint: Footprint(p) ?? ""))
            .Select(g => (g.Key.Comment, g.Key.Footprint, Quantity: g.Count(),
                Designators: string.Join(", ", g.Select(p => p.Designator!).OrderBy(d => d.Length).ThenBy(d => d, StringComparer.Ordinal))))
            .OrderBy(line => line.Designators)
            .ToList();

        static string Csv(string text) => $"\"{text.Replace("\"", "\"\"")}\"";
        var csv = new StringBuilder("Quantity,Comment,Footprint,Designators\n");
        foreach (var line in bom)
            csv.Append($"{line.Quantity},{Csv(line.Comment)},{Csv(line.Footprint)},{Csv(line.Designators)}\n");
        await File.WriteAllTextAsync(Output("bom.csv"), csv.ToString());

        var tenMicro = Assert.Single(bom, l => l.Comment == "10 µF" && l.Footprint == "CAP 1206_3216 - 0.8MM");
        Assert.Equal(7, tenMicro.Quantity);
        Assert.Equal("C1, C2, C8, C9, C10, C11, C12", tenMicro.Designators);
        Assert.Single(bom, l => l.Designators == "C7" && l.Footprint == "");
        Assert.Single(bom, l => l.Designators == "IC9, IC10" && l.Quantity == 2);   // IC9 has two parts: counted once
        Assert.DoesNotContain(bom, l => l.Designators.Contains("TP"));                // Standard (No BOM)
        var lines = await File.ReadAllLinesAsync(Output("bom.csv"));
        Assert.Equal("Quantity,Comment,Footprint,Designators", lines[0]);
        Assert.Equal(bom.Count + 1, lines.Length);

        // Power ports and net labels
        var powerNets = sheet.PowerObjects.Select(p => p.Text).Distinct().Order().ToList();

        var netlist = SchematicNetlistBuilder.Build(sheet);
        var singlePinNets = netlist.Nets.Where(n => n.Pins.Count == 1).Select(n => $"{n.Name} ({n.Pins[0].Key})").ToList();
        var unconnectedPins = netlist.UnconnectedPins.Where(p => !sheet.NoErcs.Any(x => x.Location == p.Location)).Select(p => $"{p.Key} {p.PinName}").ToList();
        var lookAlikes = netlist.Nets.Select(n => n.Name).Distinct()
            .GroupBy(name => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant())
            .Where(g => g.Count() > 1).Select(g => string.Join(" / ", g)).ToList();

        Console.WriteLine(string.Join("; ", singlePinNets));
        Assert.Equal(new[] { "9V", "D5V", "DGND", "U5V", "UGND" }, powerNets);
        Assert.Contains(lookAlikes, l => l.Contains("IN_A") && l.Contains("INA"));
        Assert.Equal(27 + 21 + 27, unconnectedPins.Count);                         // IC9 A and B, IC10 A: nothing wired
        Assert.All(unconnectedPins, p => Assert.StartsWith("IC", p));
        Assert.Contains("IC10.1 VBAT", unconnectedPins);
        Assert.DoesNotContain(unconnectedPins, p => p.StartsWith("IC1."));

        // Multi-part components
        var incomplete = new List<string>();
        foreach (var group in parts.Where(p => p.PartCount > 1 && p.Designator is not null).GroupBy(p => p.Designator!))
        {
            var placed = group.Select(p => p.CurrentPartId).ToHashSet();
            var missingParts = Enumerable.Range(1, group.First().PartCount).Where(id => !placed.Contains(id)).Select(id => (char)('A' + id - 1));
            if (missingParts.Any())
                incomplete.Add($"{group.Key}: part {string.Join(", ", missingParts)} not placed");
        }

        var first = parts.First(p => p.PartCount > 1);
        var itsPins = first.Pins.Cast<SchPin>().Where(p => p.OwnerPartId == 0 || p.OwnerPartId == first.CurrentPartId).ToList();

        Assert.Equal(new[] { "IC10: part B not placed" }, incomplete);
        Assert.Equal("IC9", first.Designator);
        Assert.Equal(48, first.Pins.Count);                                        // every part's pins...
        Assert.Equal(27, itsPins.Count);                                           // ...27 of them part A's
    }

    [Fact]
    public async Task Review_a_whole_project()
    {
        await ProjectRecipes.CreateBreakoutProject(Output);
        var levelShifter = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Level Shifter.SchDoc"));
        var c18 = levelShifter.Components.Cast<SchComponent>().First(c => c.Designator == "C18");
        foreach (var link in c18.Implementations.Cast<SchImplementation>().ToList())
            c18.RemoveImplementation(link);
        await levelShifter.SaveAsync(Output("Level Shifter.SchDoc"));

        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var design = await ProjectHierarchy.LoadAsync(project);

        var projectNoFootprint = design.Components.Where(c => c.ComponentType != ComponentType.Graphical)
            .Where(c => !c.Component.Implementations.Any(i => i.ModelType == "PCBLIB"))
            .Select(c => c.Designator).ToList();
        Console.WriteLine($"Duplicates: {string.Join(", ", design.DuplicateDesignators)}; missing sheets: {string.Join(", ", design.MissingDocuments)}");

        Assert.Equal(new[] { "C18_LDAC_SHIFT", "C18_SPI_SHIFT" }, projectNoFootprint.Order());
        Assert.Empty(design.DuplicateDesignators);
        Assert.Empty(design.MissingDocuments);
    }
}
