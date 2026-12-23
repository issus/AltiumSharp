using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/projects-and-netlists.md.</summary>
public sealed class ProjectRecipes : AgentGuideTest
{
    /// <summary>
    /// Writes the MAX5719 breakout as a project in the test's folder: the Overview top sheet, whose sheet symbols use
    /// DAC, Power Supply and Level Shifter (twice: the SPI_SHIFT and LDAC_SHIFT channels), the board, a variant and a
    /// project parameter. TestData has no .PrjPcb, so the project file is written here.
    /// </summary>
    internal static async Task<string> CreateBreakoutProject(Func<string, string> output)
    {
        foreach (var file in new[] { "Overview.SchDoc", "DAC.SchDoc", "Power Supply.SchDoc", "Level Shifter.SchDoc", "MAX5719 Breakout.PcbDoc" })
            File.Copy(Sample(file), output(file));
        var overview = (SchDocument)await AltiumLibrary.OpenSchDocAsync(output("Overview.SchDoc"));
        var j3 = overview.Components.Cast<SchComponent>().First(c => c.Designator == "J3").UniqueId;   // on the top sheet: path \UniqueId
        var path = output("Board.PrjPcb");
        File.WriteAllText(path,
            "[Design]\r\nVersion=1.0\r\nHierarchyMode=0\r\n\r\n" +
            "[Document1]\r\nDocumentPath=Overview.SchDoc\r\n\r\n" +
            "[Document2]\r\nDocumentPath=DAC.SchDoc\r\n\r\n" +
            "[Document3]\r\nDocumentPath=Power Supply.SchDoc\r\n\r\n" +
            "[Document4]\r\nDocumentPath=Level Shifter.SchDoc\r\n\r\n" +
            "[Document5]\r\nDocumentPath=MAX5719 Breakout.PcbDoc\r\n\r\n" +
            "[ProjectVariant1]\r\nDescription=No coax\r\nAllowFabrication=1\r\nParameterCount=0\r\nVariationCount=2\r\n" +
            $"Variation1=Designator=J3|UniqueId=\\{j3}|Kind=1|AlternatePart=\r\n" +
            "Variation2=Designator=R1|UniqueId=\\IJKLMNOP|Kind=2|AlternatePart=RES 4k7\r\n" +
            "ParamVariationCount=1\r\nParamVariation1=ParameterName=Value|VariantValue=4.7 kOhms\r\nParamDesignator1=R1\r\n\r\n" +
            "[Parameter1]\r\nName=Revision\r\nValue=B\r\n\r\n");
        return path;
    }

    [Fact]
    public async Task Open_a_project_and_its_documents()
    {
        await CreateBreakoutProject(Output);

        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        Console.WriteLine($"{project.Name}: {project.Documents.Count} documents");
        foreach (var document in project.Documents)
            Console.WriteLine($"{document.Kind}: {document.DocumentPath}");

        Assert.Equal("Board", project.Name);
        Assert.Equal(5, project.Documents.Count);
        Assert.Equal(4, project.SchematicDocuments.Count());
        Assert.Equal(ProjectDocumentKind.Pcb, project.Documents[4].Kind);
        Assert.Equal(Output("Level Shifter.SchDoc"), project.ResolveDocumentPath(project.Documents[3]));
        Assert.Null(project.Structure);

        foreach (var document in project.SchematicDocuments)
        {
            var sheet = (SchDocument)await project.OpenSchematicAsync(document);
            Console.WriteLine($"{document.FileName}: {sheet.Components.Count} components");
        }
        var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

        Assert.NotEmpty(board.Components);
        File.Delete(Output("DAC.SchDoc"));
        await Assert.ThrowsAsync<FileNotFoundException>(async () => await project.OpenSchematicAsync(project.Documents[1]));
    }

    [Fact]
    public async Task Read_variants_and_project_parameters()
    {
        await CreateBreakoutProject(Output);
        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));

        foreach (var variant in project.Variants)
        {
            Console.WriteLine($"Variant {variant.Description}");
            foreach (var variation in variant.Variations)
                Console.WriteLine($"  {variation.Designator}: {variation.Kind} {variation.AlternatePart}");
            foreach (var change in variant.ParameterVariations)
                Console.WriteLine($"  {change.Designator}.{change.ParameterName} = {change.VariantValue}");
        }
        foreach (var parameter in project.Parameters)
            Console.WriteLine($"{parameter.Name} = {parameter.Value}");

        var only = Assert.Single(project.Variants);
        Assert.Equal("No coax", only.Description);
        Assert.Equal(new[] { VariationKind.NotFitted, VariationKind.Alternate }, only.Variations.Select(v => v.Kind));
        Assert.Equal("RES 4k7", only.Variations[1].AlternatePart);
        Assert.Matches(@"^\\[A-Z]{8}$", only.Variations[0].UniqueId);
        var change1 = Assert.Single(only.ParameterVariations);
        Assert.Equal(("R1", "Value", "4.7 kOhms"), (change1.Designator, change1.ParameterName, change1.VariantValue));
        Assert.Equal(("Revision", "B"), (project.Parameters[0].Name, project.Parameters[0].Value));
    }

    [Fact]
    public async Task Create_a_variant()
    {
        await CreateBreakoutProject(Output);
        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var hierarchy = await ProjectHierarchy.LoadAsync(project);

        var lite = project.AddVariant("Lite");
        lite.SetNotFitted(hierarchy.FindComponent("IC5_LDAC_SHIFT")!);         // one channel's part, not the other's
        lite.SetParameter(hierarchy.FindComponent("R1")!, "Value", "4.7 kOhms");

        var other = new ProjectAlternatePart
        {
            LibraryIdentifier = @"C:\Libraries\Parts.DbLib/Capacitors",         // a database library's path and table
            SourceLibraryName = "Parts.DbLib",
            DatabaseTableName = "Capacitors",
            DesignItemId = "GRM188R61E106KA73D",                               // the part's key in the table
            Footprint = "CAP 0603_1608",
        };
        other.Parameters.Add(new("Value", "10uF"));
        lite.SetAlternate(hierarchy.FindComponent("C1")!, other);

        project.Design.CurrentVariant = lite.Description;                      // the one Altium shows
        await project.SaveAsync(Output("Board-variants.PrjPcb"));

        project = await AltiumLibrary.OpenProjectAsync(Output("Board-variants.PrjPcb"));
        Assert.Equal(new[] { "No coax", "Lite" }, project.Variants.Select(v => v.Description));
        var view = (await ProjectHierarchy.LoadAsync(project)).ApplyVariant("Lite");
        Assert.Empty(view.UnmatchedVariations);
        Assert.Equal("IC5_LDAC_SHIFT", Assert.Single(view.Hierarchy.Components, c => !view.IsFitted(c)).Designator);
        Assert.Equal("4.7 kOhms", view.GetParameterValue(view.Hierarchy.FindComponent("R1")!, "Value"));
        var c1 = view.Hierarchy.FindComponent("C1")!;
        Assert.Equal((VariationKind.Alternate, "10uF"), (view.GetVariation(c1)!.Kind, view.GetComment(c1)));
    }

    [Fact]
    public async Task Compile_the_hierarchy_list_components_build_a_bom_and_match_the_board()
    {
        await CreateBreakoutProject(Output);
        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

        var hierarchy = await ProjectHierarchy.LoadAsync(project);
        foreach (var instance in hierarchy.Sheets)
            Console.WriteLine($"{new string(' ', instance.Depth * 2)}{instance.FileName} [{instance.HierarchicalPath}] room {instance.RoomName}, {instance.Parts.Count} parts");
        foreach (var diagnostic in hierarchy.Diagnostics)
            Console.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");

        Assert.Equal(5, hierarchy.Sheets.Count);
        Assert.Equal("Overview.SchDoc", Assert.Single(hierarchy.Roots).FileName);
        var channels = hierarchy.Sheets.Where(s => s.IsMultiChannel).ToList();
        Assert.Equal(new[] { "LDAC_SHIFT", "SPI_SHIFT" }, channels.Select(s => s.RoomName).Order());
        Assert.All(channels, s => Assert.Equal("Level Shifter.SchDoc", s.FileName));
        Assert.Contains(hierarchy.Sheets, s => s.HierarchicalPath == @"Overview\DAC");
        Assert.Empty(hierarchy.MissingDocuments);
        Assert.Contains(hierarchy.Diagnostics, d => d.Code == AltiumDiagnosticCode.StructureFileMissing);

        foreach (var component in hierarchy.Components.Where(c => c.IsInBom))
            Console.WriteLine($"{component.Designator} (drawn as {component.LogicalDesignator}) on {component.Sheet.FileName}: {component.Comment}, {component.Parts.Count} part(s)");

        var shifter = hierarchy.FindComponent("IC5_SPI_SHIFT");
        var partNumber = shifter?.GetParameterValue("Part Number");

        Assert.Equal(49, hierarchy.Components.Count);
        Assert.Equal("IC5", shifter!.LogicalDesignator);
        Assert.Equal("TXU0304PWR", partNumber);
        Assert.Equal("TXU0304PWR", shifter.Comment);
        Assert.NotNull(hierarchy.FindComponent("IC5_LDAC_SHIFT"));
        Assert.Null(hierarchy.FindComponent("IC5"));
        Assert.Equal("$Component_$RoomName", hierarchy.DesignatorFormat);

        var variant = hierarchy.ApplyVariant("No coax");             // or ApplyVariant(project.Variants[0])

        var projectBom = variant.FittedComponents.Where(c => c.IsInBom)
            .GroupBy(c => variant.GetComment(c) ?? "")
            .Select(g => (Comment: g.Key, Quantity: g.Count(), Designators: string.Join(", ", g.Select(c => c.Designator))))
            .ToList();

        Assert.Equal("J3", Assert.Single(hierarchy.Components, c => !variant.IsFitted(c)).Designator);
        Assert.Equal(VariationKind.Alternate, variant.GetVariation(hierarchy.FindComponent("R1")!)!.Kind);
        Assert.Equal("4.7 kOhms", variant.GetParameterValue(hierarchy.FindComponent("R1")!, "Value"));
        Assert.DoesNotContain(projectBom, l => l.Comment == "901-10510-2");          // J3, not fitted
        var shifters = Assert.Single(projectBom, l => l.Comment == "TXU0304PWR");
        Assert.Equal(2, shifters.Quantity);
        Assert.Equal(hierarchy.Components.Count(c => c.IsInBom) - 1, projectBom.Sum(l => l.Quantity));

        foreach (var placed in board.Components.Cast<PcbComponent>().Where(c => c.SourceUniqueId is not null))
        {
            var source = hierarchy.FindComponentByUniqueIdPath(placed.SourceUniqueId!);
            Console.WriteLine($"{placed.SourceDesignator} in {placed.SourceHierarchicalPath} is {source?.Designator ?? "not in the schematics"}");
        }

        var physical = board.Components.Cast<PcbComponent>()
            .Select(c => hierarchy.FindComponentByUniqueIdPath(c.SourceUniqueId!)?.Designator).ToList();
        Assert.All(physical, Assert.NotNull);
        Assert.Contains("IC5_SPI_SHIFT", physical);
        Assert.Contains("IC5_LDAC_SHIFT", physical);
        Assert.Equal(physical.Count, physical.Distinct().Count());
    }

    [Fact]
    public async Task Build_the_netlist_and_find_pins_nets_and_unconnected_pins()
    {
        await CreateBreakoutProject(Output);
        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var hierarchy = await ProjectHierarchy.LoadAsync(project);

        var netlist = ProjectNetlistBuilder.Build(hierarchy);
        Console.WriteLine($"{netlist.Nets.Count} nets, scope {netlist.Scope}");
        foreach (var net in netlist.Nets)
            Console.WriteLine($"{net.Name} [{net.Scope}]: {string.Join(" ", net.Pins.Select(p => p.Key))}");

        Assert.Equal(NetIdentifierScope.Hierarchical, netlist.Scope);
        Assert.Contains(netlist.Nets, n => n.Name == "5VDAC" && n.Scope == NetScope.Power);
        Assert.Equal(netlist.Nets.Count, (await ProjectNetlistBuilder.BuildAsync(project)).Nets.Count);

        var gndPins = netlist.Nets.Where(n => n.Name == "GND").SelectMany(n => n.Pins).ToList();
        foreach (var pin in gndPins)
            Console.WriteLine($"{pin.Key} {pin.PinName} {pin.ElectricalType}");

        var dacOutput = netlist.NetForPin("IC1", "2");

        Assert.Contains(gndPins, p => p.Key == "J1.2");                              // top sheet
        Assert.Contains(gndPins, p => p.Key == "C2.1");                              // DAC sheet, the same net as J1.2
        Assert.Same(netlist.NetForPin("J1", "2"), netlist.NetForPin("C2", "1"));
        Assert.Equal(2, gndPins.Count(p => p.Key == "IC5.7"));                       // both channels
        Assert.Single(netlist.Nets, n => n.Name == "GND");                          // power ports are global under Hierarchical
        Assert.Equal("DAC_OUT", dacOutput!.Name);
        Assert.Contains(dacOutput.Pins, p => p.Key == "IC2.3");

        foreach (var pin in netlist.Nets.SelectMany(n => n.Pins).Where(p => hierarchy.Sheets[p.SheetInstanceId].IsMultiChannel))
            Console.WriteLine($"{pin.Key} is {pin.PhysicalKey}");
        foreach (var net in netlist.Nets.Where(n => n.PhysicalName != n.Name))
            Console.WriteLine($"{net.Name} is {net.PhysicalName} on the board");

        var channelPins = netlist.Nets.SelectMany(n => n.Pins).Where(p => p.ComponentDesignator == "IC5").Select(p => p.PhysicalKey).ToList();
        Assert.Contains("IC5_SPI_SHIFT.7", channelPins);
        Assert.Contains("IC5_LDAC_SHIFT.7", channelPins);
        Assert.Equal("J1.2", gndPins.First(p => p.Key == "J1.2").PhysicalKey);
        Assert.All(hierarchy.Sheets, s => Assert.Same(s, hierarchy.Sheets[s.Index]));
        Assert.Contains(netlist.Nets, n => n.Name == "MISO_3V3" && n.PhysicalName == "MISO_3V3_LDAC_SHIFT");

        var supply = netlist.Nets.Single(n => n.PhysicalName == "GND");
        foreach (var drawn in supply.Pins.GroupBy(p => p.WireGroup))
            Console.WriteLine($"{supply.Name}: {string.Join(" ", drawn.Select(p => p.PhysicalKey))}");

        Assert.True(supply.Pins.Select(p => p.WireGroup).Distinct().Count() > 1);    // on several sheets
        Assert.All(supply.Pins.GroupBy(p => p.WireGroup), drawn => Assert.Single(drawn.Select(p => p.SheetInstanceId).Distinct()));

        var unconnected = netlist.UnconnectedPins.Where(p => !p.HasNoErc).Select(p => $"{p.PhysicalKey} {p.PinName}").ToList();
        var singlePinNets = netlist.Nets.Where(n => n.Pins.Count == 1 && n.NoErcs.Count == 0)
            .Select(n => $"{n.PhysicalName}: {n.Pins[0].PhysicalKey}").ToList();

        Console.WriteLine(string.Join("; ", singlePinNets));
        Assert.Equal(new[] { "IC1.1 RFB", "IC1.13 INV" }, unconnected.Order());
        Assert.DoesNotContain("MISO_3V3_SPI_SHIFT: IC5_SPI_SHIFT.5", singlePinNets);   // the top sheet marks it No ERC
        Assert.Contains(netlist.Nets, n => n.PhysicalName == "MISO_3V3_SPI_SHIFT" && n.NoErcs.Count == 1);
    }

    [Fact]
    public async Task Create_a_project_file()
    {
        var sheet = new SchDocument();
        var board = AltiumLibrary.CreateBlankPcbDoc();

        var newProject = AltiumLibrary.CreateProject();            // with the settings Altium gives a new project
        newProject.AddDocument("Overview.SchDoc", sheet.UniqueId);  // listed under the document's own id
        newProject.AddDocument("MAX5719 Breakout.PcbDoc", board.UniqueId);
        await newProject.SaveAsync(Output("New.PrjPcb"));

        var reopened = await AltiumLibrary.OpenProjectAsync(Output("New.PrjPcb"));
        Assert.Equal(new[] { "Overview.SchDoc", "MAX5719 Breakout.PcbDoc" }, reopened.Documents.Select(d => d.DocumentPath));
        Assert.Equal(new[] { ProjectDocumentKind.Schematic, ProjectDocumentKind.Pcb }, reopened.Documents.Select(d => d.Kind));
        Assert.Equal(Output("New.PrjPcb"), newProject.FilePath);
        Assert.Equal(sheet.UniqueId, reopened.Documents[0].DocumentUniqueId);
    }
}
