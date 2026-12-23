using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Nets;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;
using Xunit;

namespace OriginalCircuit.Altium.Tests.Connectivity;

/// <summary>What a netlist says through the format-neutral <see cref="INetlist"/>.</summary>
public class SharedNetlistTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nets_" + Guid.NewGuid().ToString("N"));

    public SharedNetlistTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        GC.SuppressFinalize(this);
    }

    private static CoordPoint At(int x, int y) => new(Coord.FromMils(x), Coord.FromMils(y));

    private static SchComponent Part(string designator, params (string Pin, int X, int Y)[] pins)
    {
        var part = new SchComponent { Name = designator, PartCount = 1, CurrentPartId = 1 };
        part.AddParameter(new SchParameter { Name = "Designator", Value = designator });
        foreach (var (pin, x, y) in pins)
            part.AddPin(SchPin.Create(pin).At(Coord.FromMils(x), Coord.FromMils(y)).Length(Coord.Zero).Electrical(OriginalCircuit.Altium.Models.Sch.PinElectricalType.Power).Build());
        return part;
    }

    private static SchWire Wire(params (int X, int Y)[] points)
    {
        var wire = new SchWire();
        foreach (var (x, y) in points)
            wire.AddVertex(At(x, y));
        return wire;
    }

    private static SchDocument Sheet(string name, params object[] objects)
    {
        var sheet = new SchDocument { FileName = name };
        foreach (var o in objects)
            if (o is SchComponent part) sheet.AddComponent(part);
            else sheet.AddPrimitive(o);
        return sheet;
    }

    private static INetPin Pin(INetlist list, string designator, string pin) =>
        list.Nets.SelectMany(n => n.Pins).Single(p => p.Designator == designator && p.PinDesignator == pin);

    [Fact]
    public void Pins_Joined_By_Wires_Are_In_One_Group_And_Pins_Joined_By_Name_Are_Not()
    {
        INetlist list = SchematicNetlistBuilder.Build(Sheet("Power.SchDoc",
            Part("U1", ("1", 0, 0), ("2", 0, 500)), Part("C1", ("1", 300, 0)), Part("C2", ("1", 100, 200)),      // C2 on a branch of the wire
            Wire((0, 0), (300, 0)), Wire((100, 0), (100, 200)), new SchPowerObject { Text = "3V3", Location = At(200, 0) },
            Part("C9", ("1", 2000, 0)), Wire((2000, 0), (2200, 0)), new SchPowerObject { Text = "3V3", Location = At(2200, 0) },
            Part("R1", ("1", 0, 500))));                                                                       // on U1.2 itself

        var supply = list.NetOf("U1", "1")!;
        Assert.Equal("3V3", supply.Name);
        Assert.Equal(NetNaming.PowerSymbol, supply.Naming);
        Assert.True(supply.HasPowerSymbol);
        Assert.Equal(4, supply.Pins.Count);
        var drawn = Pin(list, "U1", "1").WireGroup;
        Assert.Equal(drawn, Pin(list, "C1", "1").WireGroup);
        Assert.Equal(drawn, Pin(list, "C2", "1").WireGroup);
        Assert.NotEqual(drawn, Pin(list, "C9", "1").WireGroup);
        Assert.Equal(Pin(list, "U1", "2").WireGroup, Pin(list, "R1", "1").WireGroup);
        Assert.NotEqual(drawn, Pin(list, "R1", "1").WireGroup);

        Assert.Equal(At(300, 0), Pin(list, "C1", "1").Location);
        Assert.Equal(OriginalCircuit.Eda.Enums.PinElectricalType.PowerIn, Pin(list, "U1", "1").ElectricalType);
        Assert.Equal("Power.SchDoc", Assert.Single(list.Sheets).FileName);
        Assert.Null(list.NetOf("U1", "9"));
    }

    [Fact]
    public void A_Label_On_A_Supply_Names_It_And_The_Symbol_Still_Tells_What_It_Is()
    {
        INetlist list = SchematicNetlistBuilder.Build(Sheet("Power.SchDoc", Part("U1", ("1", 0, 0)), Part("U2", ("1", 0, 500)), Part("U3", ("1", 300, 500)),
            Wire((0, 0), (300, 0)), new SchPowerObject { Text = "3V3", Location = At(300, 0) }, new SchNetLabel { Text = "VDD_CORE", Location = At(100, 0) },
            Wire((0, 500), (300, 500))));

        var core = list.NetOf("U1", "1")!;
        Assert.Equal(("VDD_CORE", NetNaming.Label, true), (core.Name, core.Naming, core.HasPowerSymbol));
        var plain = list.NetOf("U2", "1")!;
        Assert.Equal((NetNaming.None, false), (plain.Naming, plain.HasPowerSymbol));
    }

    [Fact]
    public void Each_Use_Of_A_Sheet_Has_Its_Own_Groups_And_Its_Names_On_The_Board()
    {
        var child = Sheet("child.SchDoc", Part("R1", ("1", 0, 0)), Part("R2", ("1", 100, 0)), Wire((0, 0), (100, 0)), new SchNetLabel { Text = "SIG", Location = At(50, 0) });
        var parent = Sheet("parent.SchDoc", new SchSheetSymbol
        {
            Location = At(1000, 2000), XSize = Coord.FromMils(500), YSize = Coord.FromMils(400), FileName = "child.SchDoc", SheetName = "Repeat(CH,1,2)",
            NameLabel = new SchLabel { Text = "Repeat(CH,1,2)" },
        });
        INetlist list = ProjectNetlistBuilder.Build(ProjectHierarchy.Build(null, [parent, child]));

        var nets = list.Nets.Where(n => n.SchematicName == "SIG").ToList();
        Assert.Equal(2, nets.Select(n => n.Name).Distinct().Count());
        foreach (var net in nets)
        {
            Assert.Single(net.Pins.Select(p => p.WireGroup).Distinct());
            Assert.Same(net, list.NetOf(net.Pins[0].Designator, "1"));
            var sheet = list.Sheets[Assert.Single(net.Sheets)];
            Assert.Equal((sheet.Index, "child.SchDoc", "CH"), (net.Pins[0].Sheet, sheet.FileName, sheet.ChannelName));
            Assert.Equal(sheet.SchematicPath, net.Pins[0].SchematicPath.Take(sheet.SchematicPath.Count));
            Assert.Equal("parent.SchDoc", list.Sheets[sheet.Parent!.Value].FileName);
        }
        Assert.NotEqual(nets[0].Pins[0].WireGroup, nets[1].Pins[0].WireGroup);
        Assert.Empty(nets[0].Pins.Select(p => p.Designator).Intersect(nets[1].Pins.Select(p => p.Designator)));
    }

    [Fact]
    public void Every_Part_Of_A_Component_Has_The_Path_The_Board_Has_For_It()
    {
        SchComponent Half(int part, string id, int x)
        {
            var half = new SchComponent { Name = "IC1", PartCount = 2, CurrentPartId = part, UniqueId = id, LibReference = "DUAL" };
            half.AddParameter(new SchParameter { Name = "Designator", Value = "IC1" });
            var pin = SchPin.Create(part.ToString(System.Globalization.CultureInfo.InvariantCulture)).At(Coord.FromMils(x), Coord.Zero).Length(Coord.Zero).Build();
            pin.OwnerPartId = part;
            half.AddPin(pin);
            return half;
        }

        var hierarchy = ProjectHierarchy.Build(null, [Sheet("Main.SchDoc", Half(1, "AAAAAAAA", 0), Half(2, "BBBBBBBB", 1000), Wire((0, 0), (1000, 0)))]);
        INetlist list = ProjectNetlistBuilder.Build(hierarchy);

        var component = Assert.Single(hierarchy.Components);
        var drawn = Assert.Single(list.Parts);
        Assert.Equal(("IC1", 2), (drawn.Designator, drawn.Pins.Count));
        Assert.Equal(drawn.SchematicPath, drawn.Pins[0].SchematicPath);
        var pins = Assert.Single(list.Nets).Pins;
        Assert.Equal(2, pins.Count);
        Assert.All(pins, p => Assert.Equal(component.BoardUniqueIdPath, "\\" + string.Join('\\', p.SchematicPath)));
    }

    [Fact]
    public void A_Part_Tells_What_The_Schematic_Says_Of_It()
    {
        var c1 = Part("C1", ("1", 0, 0), ("2", 500, 0));
        c1.Comment = "=Capacitance";
        c1.Description = "CAP CER 10UF 50V";
        c1.AddParameter(new SchParameter { Name = "Capacitance", Value = "10 µF" });
        var sheet = Sheet("Main.SchDoc", c1, Part("R1", ("1", 100, 0)), Wire((0, 0), (100, 0)));

        foreach (INetlist list in new INetlist[] { SchematicNetlistBuilder.Build(sheet), ProjectNetlistBuilder.Build(ProjectHierarchy.Build(null, [sheet])) })
        {
            Assert.Equal(["C1", "R1"], list.Parts.Select(p => p.Designator).Order());
            var part = list.Parts.Single(p => p.Designator == "C1");
            Assert.Equal(("10 µF", "CAP CER 10UF 50V", "10 µF"), (part.Comment, part.Description, part.Parameter("CAPACITANCE")));
            Assert.Contains("Capacitance", part.ParameterNames);
            Assert.Null(part.Parameter("Voltage"));
            Assert.Equal(["1", "2"], part.Pins.Select(p => p.PinDesignator).Order());                        // the one joined to nothing too
        }
    }

    [Fact]
    public void Directives_Come_With_Their_Values_In_Shared_Units()
    {
        var set = new SchParameterSet { Location = At(100, 0) };
        set.AddParameter(new SchParameter { Name = "Impedance", Value = "50" });
        set.AddParameter(new SchParameter { Name = "ClassName", Value = "RF" });
        INetlist list = SchematicNetlistBuilder.Build(Sheet("Rf.SchDoc", Part("U1", ("1", 0, 0)), Part("U2", ("1", 300, 0)), Wire((0, 0), (300, 0)), set));

        var directives = list.NetOf("U1", "1")!.Directives;
        Assert.Equal(50, directives.Single(d => d.Kind == NetDirectiveKind.Impedance).Impedance);
        Assert.Equal("RF", directives.Single(d => d.Kind == NetDirectiveKind.NetClass).NetClass);
    }

    [SkippableFact]
    public async Task Every_Pin_Finds_Its_Part_On_The_Board_And_Its_Pads_Net()
    {
        Skip.IfNot(File.Exists(Path.Combine(AgentGuides.AgentGuideTest.RepoRoot, "TestData", "MAX5719 Breakout.PcbDoc")), "Test data not available");
        var path = await AgentGuides.ProjectRecipes.CreateBreakoutProject(name => Path.Combine(_dir, name));
        INetlist list = await ProjectNetlistBuilder.BuildAsync(await AltiumLibrary.OpenProjectAsync(path));
        IPcbDocument board = await AltiumLibrary.OpenPcbDocAsync(Path.Combine(_dir, "MAX5719 Breakout.PcbDoc"));

        var parts = board.Components.Where(c => c.SchematicPath.Count > 0).ToDictionary(c => string.Join('/', c.SchematicPath));
        var found = 0;
        foreach (var net in list.Nets)
            foreach (var pin in net.Pins)
                if (parts.TryGetValue(string.Join('/', pin.SchematicPath), out var part))
                    foreach (var pad in part.Pads.Where(p => p.Designator == pin.PinDesignator && p.NetName is not null))
                    {
                        Assert.Equal(net.Name, pad.NetName);
                        found++;
                    }
        Assert.True(found > 100);
        Assert.Contains(list.Nets, n => n.HasPowerSymbol && n.Pins.Count > 10);
    }
}
