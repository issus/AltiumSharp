using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// What a board update takes from a schematic beyond its parts and nets, as Altium's Update PCB does: the sheet's
/// component class (even for a project of one sheet), a Supply Nets rule per power net, and the net classes,
/// differential pairs and pair classes the schematic's directives ask for.
/// </summary>
public sealed class PcbUpdateDirectiveTests
{
    private static CoordPoint At(int x, int y) => new(Coord.FromMils(x), Coord.FromMils(y));

    private static SchComponent Part(string designator, int x, int y)
    {
        var part = new SchComponent { Name = "PART", UniqueId = "UID" + designator, CurrentPartId = 1, PartCount = 1 };
        part.AddParameter(new SchParameter { Name = "Designator", Value = designator });
        part.AddPin(SchPin.Create("1").At(Coord.FromMils(x), Coord.FromMils(y)).Length(Coord.FromMils(0)).Orient(PinOrientation.Right).Build());
        return part;
    }

    private static SchWire Wire(int x1, int y1, int x2, int y2) =>
        SchWire.Create().From(Coord.FromMils(x1), Coord.FromMils(y1)).To(Coord.FromMils(x2), Coord.FromMils(y2)).Build();

    private static SchParameterSet Directive(int x, int y, params (string Name, string Value)[] parameters)
    {
        var set = new SchParameterSet { Location = At(x, y) };
        foreach (var (name, value) in parameters)
            set.AddParameter(new SchParameter { Name = name, Value = value });
        return set;
    }

    // One sheet: X1 on the VCC power port, X2 on GND, X3 and X4 on the labelled pair USB_P and USB_N (a differential
    // pair in pair class USB and net class HS), and X5 on VBUS, which a rule directive makes a 5 V supply.
    private static SchDocument Sheet()
    {
        var sheet = new SchDocument { FileName = "Main.SchDoc" };
        sheet.AddPrimitive(new SchPowerObject { Text = "VCC", Location = At(500, 1000) });
        sheet.AddPrimitive(Wire(500, 1000, 1000, 1000));
        sheet.AddComponent(Part("X1", 1000, 1000));
        sheet.AddPrimitive(new SchPowerObject { Text = "GND", Location = At(500, 1500) });
        sheet.AddPrimitive(Wire(500, 1500, 1000, 1500));
        sheet.AddComponent(Part("X2", 1000, 1500));
        foreach (var (name, y, designator) in new[] { ("USB_P", 2000, "X3"), ("USB_N", 2500, "X4") })
        {
            sheet.AddPrimitive(Wire(500, y, 1000, y));
            sheet.AddPrimitive(new SchNetLabel { Text = name, Location = At(500, y) });
            sheet.AddComponent(Part(designator, 1000, y));
            sheet.AddPrimitive(Directive(700, y, ("DifferentialPair", "True"), ("DifferentialPairClassName", "USB"), ("ClassName", "HS")));
        }
        sheet.AddPrimitive(Wire(500, 3000, 1000, 3000));
        sheet.AddPrimitive(new SchNetLabel { Text = "VBUS", Location = At(500, 3000) });
        sheet.AddComponent(Part("X5", 1000, 3000));
        sheet.AddPrimitive(Directive(700, 3000, ("Rule", "RULEKIND=SupplyNets\u00A6VOLTAGE=5.000\u00A6SCOPE1EXPRESSION=All")));
        return sheet;
    }

    private static (ProjectHierarchy Hierarchy, ProjectNetlist Netlist) Design(Action<AltiumProject>? configure = null)
    {
        var project = AltiumLibrary.CreateProject();
        project.AddDocument("Main.SchDoc");
        configure?.Invoke(project);
        var hierarchy = ProjectHierarchy.Build(project, new[] { Sheet() });
        return (hierarchy, ProjectNetlistBuilder.Build(hierarchy));
    }

    private static PcbFootprintSource OnePad(PhysicalComponent _)
    {
        var footprint = new PcbComponent { Pattern = "ONEPAD" };
        footprint.AddPad(PcbPad.Create("1").Size(Coord.FromMils(50)).Build());
        return new PcbFootprintSource(footprint);
    }

    [Fact]
    public void A_new_board_takes_the_sheets_class_its_supply_nets_and_its_directives()
    {
        var (hierarchy, netlist) = Design();
        var board = AltiumLibrary.CreateBlankPcbDoc();

        var update = PcbUpdate.Compare(hierarchy, netlist, board);

        var notParts = update.Changes.Where(c => c.Kind is not (PcbChangeKind.AddComponent or PcbChangeKind.AddNet or PcbChangeKind.ChangePadNet)).Select(c => c.ToString());
        Assert.Equal(new[]
        {
            "Add component class Main",
            "Add X1 to component class Main", "Add X2 to component class Main", "Add X3 to component class Main",
            "Add X4 to component class Main", "Add X5 to component class Main",
            "Add net class HS", "Add USB_N to net class HS", "Add USB_P to net class HS",
            "Add differential pair USB (USB_P, USB_N)",
            "Add differential pair class USB", "Add USB to differential pair class USB",
            "Add rule Supply Nets [Voltage = 0.000] InNet('VCC')",
            "Add rule Supply Nets [Voltage = 0.000] InNet('GND')",
            "Add rule Supply Nets [Voltage = 5.000] InNet('VBUS')",
        }, notParts);

        update.Apply(new PcbUpdateOptions { FindFootprint = OnePad });
        Assert.All(update.Changes, c => Assert.True(c.IsApplied, $"{c}: {c.Error}"));

        Assert.Equal(new[] { "X1", "X2", "X3", "X4", "X5" }, board.Classes.Single(c => c.Kind == "1" && c.Name == "Main").Members);
        Assert.Equal(new[] { "USB_N", "USB_P" }, board.Classes.Single(c => c.Kind == "0" && c.Name == "HS").Members);
        var pair = Assert.Single(board.DifferentialPairs);
        Assert.Equal(("USB", "USB_P", "USB_N"), (pair.Name, pair.PositiveNetName, pair.NegativeNetName));
        Assert.Equal(new[] { "USB" }, board.Classes.Single(c => c.Kind == "6" && c.Name == "USB").Members);

        // Named in the order they are added, and each put first, as Altium does.
        var rules = board.Rules.OfType<PcbSupplyNetsRule>().Where(r => r.DefinedByLogicalDocument).OrderBy(r => r.Priority).ToList();
        Assert.Equal(new[] { "Schematic Supply Nets_2", "Schematic Supply Nets_1", "Schematic Supply Nets" }, rules.Select(r => r.Name));
        Assert.Equal(new[] { 5.0, 0, 0 }, rules.Select(r => r.Voltage));
        Assert.All(rules, r => Assert.Equal(("All", "DifferentNets", "SameLayer"), (r.Scope2Expression, r.NetScope, r.LayerKind)));

        Assert.Empty(PcbUpdate.Compare(hierarchy, netlist, board).Changes);
    }

    [Fact]
    public void The_projects_class_generation_options_are_obeyed()
    {
        var (hierarchy, netlist) = Design(project =>
        {
            project.Documents.Single().Section.Set("ClassGenCCAutoEnabled", "0");
            project.GetOrCreateSection("PrjClassGen").Set("NetClassManualEnabled", "0");
        });

        var kinds = PcbUpdate.Compare(hierarchy, netlist, AltiumLibrary.CreateBlankPcbDoc()).Changes.Select(c => c.Kind).ToHashSet();

        Assert.DoesNotContain(PcbChangeKind.AddComponentClass, kinds);
        Assert.DoesNotContain(PcbChangeKind.AddNetClass, kinds);
        Assert.Contains(PcbChangeKind.AddDifferentialPair, kinds);
        Assert.Contains(PcbChangeKind.AddRule, kinds);
    }

    [Fact]
    public void A_pair_named_with_the_projects_own_suffixes_is_found()
    {
        var sheet = Sheet();
        foreach (var label in sheet.NetLabels.OfType<SchNetLabel>().Where(l => l.Text.StartsWith("USB_", StringComparison.Ordinal)))
            label.Text = label.Text == "USB_P" ? "USB_DP" : "USB_DM";
        var project = AltiumLibrary.CreateProject();
        project.AddDocument("Main.SchDoc");
        var suffix = project.GetOrCreateSection("DiffPairSuffix1");
        suffix.Set("Positive", "_DP");
        suffix.Set("Negative", "_DM");
        var hierarchy = ProjectHierarchy.Build(project, new[] { sheet });

        var update = PcbUpdate.Compare(hierarchy, ProjectNetlistBuilder.Build(hierarchy), AltiumLibrary.CreateBlankPcbDoc());

        var pair = Assert.Single(update.Changes, c => c.Kind == PcbChangeKind.AddDifferentialPair);
        Assert.Equal(("USB", "USB_DP", "USB_DM"), (pair.To, pair.Net, pair.NegativeNet));
    }

    [Fact]
    public void Rules_already_on_the_board_are_not_added_again_and_new_ones_go_first()
    {
        var (hierarchy, netlist) = Design();
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var mine = new PcbSupplyNetsRule { Name = "Mine", RuleKind = "SupplyNets", Scope1Expression = "InNet ( 'VCC' )", Priority = 1, Voltage = 3.3 };
        board.AddRule(mine);

        var update = PcbUpdate.Compare(hierarchy, netlist, board);
        Assert.Equal(new[] { "InNet('GND')", "InNet('VBUS')" }, update.Changes.Where(c => c.Kind == PcbChangeKind.AddRule).Select(c => c.Rule!.Scope1Expression));

        update.Apply(new PcbUpdateOptions { FindFootprint = OnePad });
        Assert.Equal(3, mine.Priority);
        Assert.Equal(3.3, mine.Voltage);
    }

    [Fact]
    public void New_parts_beside_the_board_keep_clear_of_each_others_text()
    {
        var (hierarchy, netlist) = Design();
        var board = AltiumLibrary.CreateBlankPcbDoc();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(20)), Coord.FromMm(1));

        PcbUpdate.Compare(hierarchy, netlist, board).Apply(new PcbUpdateOptions { FindFootprint = OnePad });

        // Each part with its designator: beside the board and clear of every other.
        var boxes = board.Components.Cast<PcbComponent>()
            .Select(part => part.Children.Select(c => c.Bounds).Aggregate((a, b) => a.Union(b)))
            .ToList();
        Assert.Equal(5, boxes.Count);
        Assert.All(boxes, box => Assert.True(box.Min.X > Coord.FromMm(30)));
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Intersects(boxes[j]), $"parts {i} and {j} overlap");
    }
}
