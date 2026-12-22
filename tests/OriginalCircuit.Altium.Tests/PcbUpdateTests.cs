using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Tests.AgentGuides;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Updating a board from its schematics (<see cref="PcbUpdate"/>), placing a schematic part on a board
/// (<see cref="PcbDocument.PlaceComponent"/>) and a board part's parameters, checked against the MAX5719 breakout,
/// whose board Altium updated from its schematics.
/// </summary>
public sealed class PcbUpdateTests : AgentGuideTest
{
    private const string CapacitorLibrary = "PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib";

    /// <summary>
    /// The breakout project, naming the channels of the repeated Level Shifter sheet by their logical designators (IC5
    /// twice), as the parts on its board are named. (The real project's format is <c>$Component_$RoomName</c>, with
    /// which the update renames those ten parts, as Altium's own ECO log names them.)
    /// </summary>
    private async Task<(ProjectHierarchy Hierarchy, ProjectNetlist Netlist)> Project()
    {
        Skip.IfNot(File.Exists(Sample("Overview.SchDoc")), "Test data not available");
        var path = await ProjectRecipes.CreateBreakoutProject(Output);
        File.WriteAllText(path, File.ReadAllText(path).Replace("HierarchyMode=0\r\n", "HierarchyMode=0\r\nChannelDesignatorFormatString=$Component\r\n", StringComparison.Ordinal));
        var hierarchy = await ProjectHierarchy.LoadAsync(await AltiumLibrary.OpenProjectAsync(path));
        return (hierarchy, ProjectNetlistBuilder.Build(hierarchy));
    }

    private async Task<PcbDocument> Board() => (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("MAX5719 Breakout.PcbDoc"));

    private static PcbComponent Part(PcbDocument board, string sourceUniqueId) =>
        board.Components.Cast<PcbComponent>().Single(c => c.SourceUniqueId == sourceUniqueId);

    private static List<string> Records(PcbDocument board) =>
        board.PrimitiveParameters.Select(r => string.Join("|", r.OrderedParameters!.Select(kv => kv.Key + "=" + kv.Value))).ToList();

    // The board was updated by an Altium that did not yet add Supply Nets rules; today's adds one per power net.
    private static IEnumerable<PcbChange> NotRules(PcbUpdate update) => update.Changes.Where(c => c.Kind != PcbChangeKind.AddRule);

    [SkippableFact]
    public async Task A_board_Altium_updated_needs_only_the_supply_nets_rules_Altium_now_adds()
    {
        var (hierarchy, netlist) = await Project();
        var board = await Board();

        var update = PcbUpdate.Compare(hierarchy, netlist, board);

        // A Supply Nets rule of 0 V for each net with a power port, and nothing else.
        var powerNets = netlist.Nets.Where(n => n.Pins.Count > 0 && n.SourcePrimitives.OfType<SchPowerObject>().Any()).Select(n => $"InNet('{n.PhysicalName}')");
        Assert.All(update.Changes, c => Assert.Equal(0, Assert.IsType<PcbSupplyNetsRule>(c.Rule).Voltage));
        Assert.Equal(powerNets.Order(), update.Changes.Select(c => c.Rule!.Scope1Expression).Order());

        update.Apply();
        var added = board.Rules.OfType<PcbSupplyNetsRule>().ToList();
        Assert.Equal(update.Changes.Count, added.Count);
        // Named in the order they are added, and each put first, as Altium does.
        Assert.Equal("Schematic Supply Nets", added[0].Name);
        Assert.Equal("Schematic Supply Nets_1", added[1].Name);
        Assert.Equal(Enumerable.Range(1, added.Count).Reverse(), added.Select(r => r.Priority));
        Assert.All(added, r => Assert.True(r.DefinedByLogicalDocument));
        Assert.Empty(PcbUpdate.Compare(hierarchy, netlist, board).Changes);
    }

    [SkippableFact]
    public async Task Every_parameter_group_reads_back_as_Altium_stored_it()
    {
        Skip.IfNot(File.Exists(Sample("MAX5719 Breakout.PcbDoc")), "Test data not available");
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("MAX5719 Breakout.PcbDoc"));
        var before = Records(board);

        foreach (var part in board.Components.Cast<PcbComponent>())
            board.SetComponentParameters(part, board.GetComponentParameters(part));

        Assert.Equal(before, Records(board));
        var c1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1");
        Assert.Contains(new PcbComponentParameter("Manufacturer", "Samsung Electro-Mechanics"), board.GetComponentParameters(c1));
    }

    [SkippableFact]
    public async Task Parameters_with_equals_signs_and_unicode_survive_a_save()
    {
        Skip.IfNot(File.Exists(Sample("MAX5719 Breakout.PcbDoc")), "Test data not available");
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("MAX5719 Breakout.PcbDoc"));
        var c1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1");
        var parameters = new[]
        {
            new PcbComponentParameter("Value", "22 µF"),
            new PcbComponentParameter("Note", "a=b"),
            new PcbComponentParameter("value", "replaced: names ignore case"),
        };

        board.SetComponentParameters(c1, parameters);
        await board.SaveAsync(Output("parameters.PcbDoc"));
        var read = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("parameters.PcbDoc"));

        Assert.Equal(new[] { new PcbComponentParameter("Note", "a=b"), new PcbComponentParameter("value", "replaced: names ignore case") },
            read.GetComponentParameters(read.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1")));
        Assert.Equal(Records(board), Records(read));
    }

    [SkippableFact]
    public async Task Removing_a_part_keeps_the_other_parts_parameters()
    {
        Skip.IfNot(File.Exists(Sample("MAX5719 Breakout.PcbDoc")), "Test data not available");
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("MAX5719 Breakout.PcbDoc"));
        var before = board.Components.Cast<PcbComponent>().Where(c => c.Designator != "C1")
            .ToDictionary(c => c.SourceUniqueId!, c => board.GetComponentParameters(c));

        board.RemoveComponent(board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C1"));
        await board.SaveAsync(Output("removed.PcbDoc"));
        var read = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("removed.PcbDoc"));

        foreach (var part in read.Components.Cast<PcbComponent>())
            Assert.Equal(before[part.SourceUniqueId!], read.GetComponentParameters(part));
    }

    [SkippableFact]
    public async Task A_removed_part_comes_back_as_Altium_placed_it()
    {
        Skip.IfNot(File.Exists(Sample(CapacitorLibrary)), "Test data not available");
        var (hierarchy, netlist) = await Project();
        var original = await Board();
        var board = await Board();
        const string c1Path = "\\QTLUSBIY\\LLWQQVWE";     // C1 on the DAC sheet
        var old = Part(original, c1Path);
        board.RemoveComponent(Part(board, c1Path));

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        Assert.Equal(new[] { PcbChangeKind.AddComponent, PcbChangeKind.AddClassMember }, NotRules(update).Select(c => c.Kind));
        Assert.Equal("CAP 0603_1608", update.Changes[0].To);
        Assert.Equal("C1", update.Changes[0].Component!.Designator);

        update.Apply(new PcbUpdateOptions
        {
            FindFootprint = new PcbFootprintFinder().AddFile(Sample(CapacitorLibrary)).Find,
            Place = _ => new PcbPlacement(new CoordPoint(old.X, old.Y), old.Rotation),
        });
        Assert.All(update.Changes, c => Assert.True(c.IsApplied, c.ToString()));
        await board.SaveAsync(Output("updated.PcbDoc"));
        var read = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("updated.PcbDoc"));
        var c1 = Part(read, c1Path);

        Assert.Equal(
            (old.Designator, old.Comment, old.Name, old.SourceDesignator, old.SourceHierarchicalPath, old.SourceLibReference,
                old.SourceComponentLibrary, old.SourceCompLibraryIdentifier, old.SourceCompLibIdentifierKind, old.SourceDescription,
                old.ChannelOffset, old.ComponentKind, old.ComponentKindVersion2, old.FootprintDescription, old.Height, old.Layer,
                old.PrimitiveLock, old.UserRouted),
            (c1.Designator, c1.Comment, c1.Name, c1.SourceDesignator, c1.SourceHierarchicalPath, c1.SourceLibReference,
                c1.SourceComponentLibrary, c1.SourceCompLibraryIdentifier, c1.SourceCompLibIdentifierKind, c1.SourceDescription,
                c1.ChannelOffset, c1.ComponentKind, c1.ComponentKindVersion2, c1.FootprintDescription, c1.Height, c1.Layer,
                c1.PrimitiveLock, c1.UserRouted));
        Assert.Equal(Pads(original, old), Pads(read, c1));
        Assert.Equal(original.GetComponentParameters(old).Select(p => (p.Name.ToUpperInvariant(), p.Value)),
            read.GetComponentParameters(c1).Select(p => (p.Name.ToUpperInvariant(), p.Value)));
        Assert.Contains("C1", read.Classes.Single(c => c.Name == "DAC").Members);
        Assert.Equal(Kinds(old), Kinds(c1));   // with the second copy of its 3D body
        Assert.Empty(PcbUpdate.Compare(hierarchy, netlist, read).Changes);

        static List<string> Kinds(PcbComponent part) => part.Children.Select(c => c.GetType().Name).Order().ToList();
        static List<string> Pads(PcbDocument board, PcbComponent part) => part.Pads.Cast<PcbPad>()
            .Select(p => $"{p.Designator} {p.Location} {board.GetNetName(p.NetIndex)}").Order(StringComparer.Ordinal).ToList();
    }

    [SkippableFact]
    public async Task A_multi_part_component_is_known_by_its_first_sheet_and_last_part()
    {
        // The Coherent digitiser's microcontroller (IC6) has ten parts on four sheets. Its board part names the sheet
        // of part 1 (MCU - Power) with the unique id of part 10 (on MCU - GPIO3): no part's own path.
        var dir = Path.Combine(RepoRoot, "PrivateTestData");
        Skip.IfNot(File.Exists(Path.Combine(dir, "Coherent Digitiser.PcbDoc")) && File.Exists(Path.Combine(dir, "Microcontroller.SchDoc")), "Private test data not available");
        foreach (var file in new[] { "Microcontroller.SchDoc", "MCU - Flash.SchDoc", "MCU - GPIO1.SchDoc", "MCU - GPIO2.SchDoc", "MCU - GPIO3.SchDoc", "MCU - Power.SchDoc" })
            File.Copy(Path.Combine(dir, file), Output(file));
        File.WriteAllText(Output("MCU.PrjPcb"), "[Design]\r\nHierarchyMode=4\r\n\r\n[Document1]\r\nDocumentPath=Microcontroller.SchDoc\r\n\r\n" +
            string.Concat(new[] { "MCU - Flash", "MCU - GPIO1", "MCU - GPIO2", "MCU - GPIO3", "MCU - Power" }.Select((f, i) => $"[Document{i + 2}]\r\nDocumentPath={f}.SchDoc\r\n\r\n")));
        var hierarchy = await ProjectHierarchy.LoadAsync(await AltiumLibrary.OpenProjectAsync(Output("MCU.PrjPcb")));
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(dir, "Coherent Digitiser.PcbDoc"));

        var ic6 = hierarchy.Components.Single(c => c.Designator == "IC6");
        var onBoard = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "IC6").SourceUniqueId!;

        Assert.Equal(10, ic6.Parts.Count);
        Assert.DoesNotContain(ic6.BoardUniqueIdPath, ic6.UniqueIdPaths);
        // Here Microcontroller.SchDoc is the top sheet; on the board it sits under the digitiser's top sheet.
        Assert.EndsWith(ic6.BoardUniqueIdPath, onBoard, StringComparison.Ordinal);
        Assert.Equal(onBoard.Length, ic6.BoardUniqueIdPath.Length + 9);
        Assert.Same(ic6, hierarchy.FindComponentByUniqueIdPath(ic6.BoardUniqueIdPath));

        var placed = AltiumLibrary.CreateBlankPcbDoc().PlaceComponent(ic6, new PcbComponent { Name = "QFP" }, CoordPoint.Zero);
        Assert.Equal(ic6.BoardUniqueIdPath, placed.SourceUniqueId);
    }

    [SkippableFact]
    public async Task Each_channel_of_a_repeated_sheet_is_its_own_part()
    {
        var (hierarchy, netlist) = await Project();
        var board = await Board();
        var channels = board.Components.Cast<PcbComponent>().Where(c => c.Designator == "IC5").ToList();
        Assert.Equal(2, channels.Count);
        board.RemoveComponent(channels[1]);

        var update = PcbUpdate.Compare(hierarchy, netlist, board);

        var add = Assert.Single(update.Changes, c => c.Kind == PcbChangeKind.AddComponent);
        Assert.Equal(channels[1].SourceUniqueId, add.Component!.Parts[0].UniqueIdPath);
        Assert.Equal(channels[1].SourceHierarchicalPath, add.Component.Sheet.HierarchicalPath);
        Assert.Equal("IC5", add.Component.Designator);   // the project names channels $Component, as the board's parts are
    }

    [SkippableFact]
    public async Task Changes_on_the_schematic_are_found_and_made()
    {
        var (hierarchy, netlist) = await Project();
        var board = await Board();
        var r1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "R1");
        var r1Pad = r1.Pads.Cast<PcbPad>().First();
        var net = board.GetNetName(r1Pad.NetIndex);
        r1.Designator = "R99";
        r1.Comment = "wrong";
        board.SetComponentParameters(r1, new[] { new PcbComponentParameter("Value", "1") });
        r1Pad.Net = "GND";
        board.ResolveNetNames();

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        Assert.Equal(
            new[] { PcbChangeKind.ChangeDesignator, PcbChangeKind.ChangeComment, PcbChangeKind.ChangeParameters, PcbChangeKind.ChangePadNet },
            NotRules(update).Select(c => c.Kind));
        Assert.Equal(("R99", "R1"), (update.Changes[0].From, update.Changes[0].To));
        Assert.Equal(("GND", net), (update.Changes[3].From, update.Changes[3].To));

        update.Apply();
        Assert.Empty(PcbUpdate.Compare(hierarchy, netlist, board).Changes);
        Assert.Equal("R1", r1.Designator);
    }

    [SkippableFact]
    public async Task A_part_not_on_the_schematic_is_removed_only_when_asked()
    {
        var (hierarchy, netlist) = await Project();
        var board = await Board();
        var r1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "R1");
        r1.SourceUniqueId = "\\NOTHERE";

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        update.Apply();
        Assert.Contains(r1, board.Components);
        Assert.False(update.Changes.Single(c => c.Kind == PcbChangeKind.RemoveComponent).IsApplied);
        Assert.Single(update.Changes, c => c.Kind == PcbChangeKind.AddComponent && !c.IsApplied && c.Error is not null);   // no footprint finder

        update = PcbUpdate.Compare(hierarchy, netlist, board);
        update.Apply(new PcbUpdateOptions { RemoveComponentsNotInSchematic = true });
        Assert.DoesNotContain(r1, board.Components);
    }

    [SkippableFact]
    public async Task New_parts_go_beside_the_board_without_overlapping()
    {
        Skip.IfNot(File.Exists(Sample(CapacitorLibrary)), "Test data not available");
        var (hierarchy, netlist) = await Project();
        var board = await Board();
        foreach (var designator in new[] { "C1", "C2", "C3" })
            board.RemoveComponent(board.Components.Cast<PcbComponent>().Single(c => c.Designator == designator));
        var right = board.GetBoardOutline().Max(p => p.X);

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        update.Apply(new PcbUpdateOptions { FindFootprint = new PcbFootprintFinder().AddFile(Sample(CapacitorLibrary)).Find });

        var added = update.Changes.Where(c => c.Kind == PcbChangeKind.AddComponent).Select(c => c.BoardComponent!).ToList();
        Assert.Equal(3, added.Count);
        Assert.All(added, p => Assert.True(p.Bounds.Min.X > right));
        for (int i = 0; i < added.Count; i++)
            for (int j = i + 1; j < added.Count; j++)
                Assert.False(added[i].Bounds.Intersects(added[j].Bounds), $"{added[i].Designator} overlaps {added[j].Designator}");
    }

    [SkippableFact]
    public async Task A_changed_footprint_is_replaced_where_the_old_one_was()
    {
        Skip.IfNot(File.Exists(Sample(CapacitorLibrary)), "Test data not available");
        var (hierarchy, netlist) = await Project();
        var board = await Board();
        var r1 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "R1");
        var (x, y, rotation, nets) = (r1.X, r1.Y, r1.Rotation, r1.Pads.Cast<PcbPad>().Select(p => board.GetNetName(p.NetIndex)).Order().ToList());
        var sheet = hierarchy.Components.Single(c => c.Designator == "R1").Component;
        var footprint = sheet.Implementations.OfType<SchImplementation>().First(i => i.IsCurrent);
        footprint.ModelName = "CAP 0603_1608";

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        var change = Assert.Single(update.Changes, c => c.Kind == PcbChangeKind.ChangeFootprint);
        Assert.Equal("CAP 0603_1608", change.To);
        update.Apply(new PcbUpdateOptions { FindFootprint = new PcbFootprintFinder().AddFile(Sample(CapacitorLibrary)).Find });

        var replaced = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "R1");
        Assert.Equal(("CAP 0603_1608", x, y, rotation), (replaced.Name, replaced.X, replaced.Y, replaced.Rotation));
        Assert.Equal(nets, replaced.Pads.Cast<PcbPad>().Select(p => board.GetNetName(p.NetIndex)).Order().ToList());
        var left = PcbUpdate.Compare(hierarchy, netlist, board).Changes;
        Assert.True(left.Count == 0, string.Join("; ", left));
    }
}
