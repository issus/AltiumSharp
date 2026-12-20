using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/schematic-to-board.md.</summary>
public sealed class SchematicToBoardRecipes : AgentGuideTest
{
    private const string CapacitorLibrary = "PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib";

    /// <summary>
    /// The MAX5719 breakout project (its channels named <c>$Component</c>, as the parts on its board are) and a schematic
    /// library with a capacitor symbol linked to the CAP 0603_1608 footprint: pin 1 ends 100 mil above the origin,
    /// pin 2 100 mil below.
    /// </summary>
    private async Task CreateProject()
    {
        Skip.IfNot(File.Exists(Sample(CapacitorLibrary)) && File.Exists(Sample("Overview.SchDoc")), "Test data not available");
        var path = await ProjectRecipes.CreateBreakoutProject(Output);
        File.WriteAllText(path, File.ReadAllText(path).Replace("HierarchyMode=0\r\n", "HierarchyMode=0\r\nChannelDesignatorFormatString=$Component\r\n", StringComparison.Ordinal));

        var symbol = new SchComponent { Name = "Capacitor", Description = "Ceramic capacitor", DesignatorPrefix = "C", Comment = "100nF" };
        symbol.AddRectangle(new SchRectangle
        {
            Corner1 = new CoordPoint(Coord.FromMils(-60), Coord.FromMils(-20)),
            Corner2 = new CoordPoint(Coord.FromMils(60), Coord.FromMils(20)),
        });
        symbol.AddPin(SchPin.Create("1").At(Coord.Zero, Coord.FromMils(20)).Length(Coord.FromMils(80)).Orient(PinOrientation.Up).Build());
        symbol.AddPin(SchPin.Create("2").At(Coord.Zero, Coord.FromMils(-20)).Length(Coord.FromMils(80)).Orient(PinOrientation.Down).Build());
        symbol.AddFootprint("CAP 0603_1608");
        symbol.AddParameter(new SchParameter { Name = "Value", Value = "100nF" });
        var library = new SchLibrary();
        library.Add(symbol);
        await library.SaveAsync(Output("Capacitors.SchLib"));
    }

    private async Task AddCapacitorToTheSheet()
    {
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Capacitors.SchLib"));
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("DAC.SchDoc"));
        sheet.PlaceComponent(symbols["Capacitor"]!, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
            new SchPlacementOptions { Designator = "C21", SourceLibraryName = "Capacitors.SchLib" });
        sheet.AddPrimitive(SchPowerObject.Create("5VDAC").At(Coord.FromMils(1000), Coord.FromMils(1100)).Style(PowerPortStyle.Bar).Build());
        sheet.AddPrimitive(SchPowerObject.Create("GND").At(Coord.FromMils(1000), Coord.FromMils(900))
            .Style(PowerPortStyle.PowerGround).Rotation(270).Build());
        await sheet.SaveAsync(Output("DAC.SchDoc"));
    }

    [SkippableFact]
    public async Task Add_a_capacitor_to_a_sheet_and_the_board()
    {
        await CreateProject();

        await AddCapacitorToTheSheet();

        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var hierarchy = await ProjectHierarchy.LoadAsync(project);
        var netlist = ProjectNetlistBuilder.Build(hierarchy);
        var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        foreach (var change in update.Changes)
            Console.WriteLine(change);   // Add C21 (CAP 0603_1608), Add C21 to component class DAC, then Supply Nets rules

        Assert.Equal(new[] { "Add C21 (CAP 0603_1608)", "Add C21 to component class DAC" }, update.Changes.Take(2).Select(c => c.ToString()));
        // The sample board predates the Supply Nets rules Altium now adds for each power net.
        Assert.All(update.Changes.Skip(2), c => Assert.IsType<PcbSupplyNetsRule>(c.Rule));

        var footprints = new PcbFootprintFinder()
            .AddFile(Sample("PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib"));
        update.Apply(new PcbUpdateOptions { FindFootprint = footprints.Find });
        foreach (var change in update.Changes.Where(c => !c.IsApplied))
            Console.WriteLine($"Not done: {change} ({change.Error})");
        await board.SaveAsync(Output("MAX5719 Breakout.PcbDoc"));

        var c21 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C21");
        foreach (var pad in c21.Pads.Cast<PcbPad>())
            Console.WriteLine($"{pad.Designator}: {board.GetNetName(pad.NetIndex)}");   // 1: 5VDAC, 2: GND

        Assert.All(update.Changes, c => Assert.True(c.IsApplied));
        var read = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("MAX5719 Breakout.PcbDoc"));
        var saved = read.Components.Cast<PcbComponent>().Single(c => c.Designator == "C21");
        Assert.Equal(new[] { "1: 5VDAC", "2: GND" }, saved.Pads.Cast<PcbPad>().Select(p => $"{p.Designator}: {read.GetNetName(p.NetIndex)}").Order());
        Assert.Equal(("100nF", "Capacitor", "Capacitors.SchLib", @"Overview\DAC"),
            (saved.Comment, saved.SourceLibReference, saved.SourceComponentLibrary, saved.SourceHierarchicalPath));
        Assert.Equal(new[] { new PcbComponentParameter("Value", "100nF") }, read.GetComponentParameters(saved));
        Assert.Contains("C21", read.Classes.Single(c => c.Name == "DAC").Members);
        Assert.True(saved.Bounds.Min.X > read.GetBoardOutline().Max(p => p.X));   // beside the board
        Assert.Empty(PcbUpdate.Compare(hierarchy, netlist, read).Changes);
    }

    [SkippableFact]
    public async Task Choose_where_new_parts_go()
    {
        await CreateProject();
        await AddCapacitorToTheSheet();
        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var hierarchy = await ProjectHierarchy.LoadAsync(project);
        var netlist = ProjectNetlistBuilder.Build(hierarchy);
        var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());
        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        var footprints = new PcbFootprintFinder().AddFile(Sample(CapacitorLibrary));

        update.Apply(new PcbUpdateOptions
        {
            FindFootprint = footprints.Find,
            Place = part => part.Designator == "C21"
                ? new PcbPlacement(new CoordPoint(Coord.FromMm(40), Coord.FromMm(20)), Rotation: 90)
                : null,                                    // anything else beside the board
        });

        var c21 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C21");
        Assert.Equal((40.0, 20.0, 90.0), (Math.Round(c21.X.ToMm(), 3), Math.Round(c21.Y.ToMm(), 3), c21.Rotation));
    }

    [SkippableFact]
    public async Task Place_one_part_yourself()
    {
        await CreateProject();
        await AddCapacitorToTheSheet();
        var project = await AltiumLibrary.OpenProjectAsync(Output("Board.PrjPcb"));
        var hierarchy = await ProjectHierarchy.LoadAsync(project);
        var netlist = ProjectNetlistBuilder.Build(hierarchy);
        var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

        var capacitors = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib"));
        var part = hierarchy.Components.Single(c => c.Designator == "C21");
        var placed = board.PlaceComponent(part, (PcbComponent)capacitors["CAP 0603_1608"]!,
            new CoordPoint(Coord.FromMm(40), Coord.FromMm(20)), rotation: 90);
        foreach (var net in netlist.Nets)
            foreach (var pin in net.Pins.Where(p => part.UniqueIdPaths.Contains(p.UniqueIdPath)))
                placed.Pads.Cast<PcbPad>().Single(p => p.Designator == pin.PinDesignator).Net = net.PhysicalName;

        board.ResolveNetNames();
        Assert.Equal(new[] { "1: 5VDAC", "2: GND" }, placed.Pads.Cast<PcbPad>().Select(p => $"{p.Designator}: {board.GetNetName(p.NetIndex)}").Order());
        // Only the class membership (and the sample board's missing Supply Nets rules) is left for PcbUpdate.
        Assert.Equal(new[] { PcbChangeKind.AddClassMember },
            PcbUpdate.Compare(hierarchy, netlist, board).Changes.Where(c => c.Kind != PcbChangeKind.AddRule).Select(c => c.Kind));
    }

    [Fact]
    public void Carry_a_directive_to_the_board()
    {
        // X1 and X2 on the labelled nets USB_P and USB_N.
        var sheet = new SchDocument { FileName = "Main.SchDoc" };
        foreach (var (designator, net, y) in new[] { ("X1", "USB_P", 2000), ("X2", "USB_N", 2500) })
        {
            var part = new SchComponent { Name = "PART", UniqueId = "UID" + designator, CurrentPartId = 1, PartCount = 1 };
            part.AddParameter(new SchParameter { Name = "Designator", Value = designator });
            part.AddPin(SchPin.Create("1").At(Coord.FromMils(1000), Coord.FromMils(y)).Length(Coord.FromMils(0)).Orient(PinOrientation.Right).Build());
            sheet.AddComponent(part);
            sheet.AddPrimitive(SchWire.Create().From(Coord.FromMils(500), Coord.FromMils(y)).To(Coord.FromMils(1000), Coord.FromMils(y)).Build());
            sheet.AddPrimitive(new SchNetLabel { Text = net, Location = new CoordPoint(Coord.FromMils(500), Coord.FromMils(y)) });
        }

        // The directive on USB_P's wire, and the same on USB_N's.
        var directive = new SchParameterSet { Location = new CoordPoint(Coord.FromMils(700), Coord.FromMils(2000)) };
        directive.AddParameter(new SchParameter { Name = "DifferentialPair", Value = "True" });
        directive.AddParameter(new SchParameter { Name = "ClassName", Value = "HS" });
        sheet.AddPrimitive(directive);
        var negative = new SchParameterSet { Location = new CoordPoint(Coord.FromMils(700), Coord.FromMils(2500)) };
        foreach (var parameter in directive.Parameters)
            negative.AddParameter(new SchParameter { Name = parameter.Name, Value = parameter.Value });
        sheet.AddPrimitive(negative);

        var project = AltiumLibrary.CreateProject();
        project.AddDocument("Main.SchDoc");
        var hierarchy = ProjectHierarchy.Build(project, new[] { sheet });
        var update = PcbUpdate.Compare(hierarchy, ProjectNetlistBuilder.Build(hierarchy), AltiumLibrary.CreateBlankPcbDoc());

        var changes = update.Changes.Select(c => c.ToString()).ToList();
        Assert.Contains("Add differential pair USB (USB_P, USB_N)", changes);
        Assert.Contains("Add USB_N to net class HS", changes);
        Assert.Contains("Add USB_P to net class HS", changes);
    }

    [SkippableFact]
    public async Task Read_and_set_a_parts_parameters_on_the_board()
    {
        Skip.IfNot(File.Exists(Sample("MAX5719 Breakout.PcbDoc")), "Test data not available");
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("MAX5719 Breakout.PcbDoc"));

        var c1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1");
        foreach (var parameter in board.GetComponentParameters(c1))
            Console.WriteLine($"{parameter.Name} = {parameter.Value}");
        board.SetComponentParameters(c1, board.GetComponentParameters(c1)
            .Append(new PcbComponentParameter("Assembly", "Hand solder", IsImported: false)));

        var parameters = board.GetComponentParameters(c1);
        Assert.Equal(29, parameters.Count);
        Assert.Equal(new PcbComponentParameter("Assembly", "Hand solder", false), parameters[1]);   // kept sorted by name: after Applications
    }
}
