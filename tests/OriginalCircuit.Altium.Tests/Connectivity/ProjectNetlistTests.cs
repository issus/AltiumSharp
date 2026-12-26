using OriginalCircuit.Altium;
using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Enums;
using Xunit;

namespace OriginalCircuit.Altium.Tests.Connectivity;

/// <summary>
/// Integration tests for the project-wide hierarchical netlist solver. Each test writes a couple of
/// tiny schematic documents to a temp directory, wires up a project, and asserts cross-sheet merging.
/// </summary>
public class ProjectNetlistTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "conn_" + Guid.NewGuid().ToString("N"));

    public ProjectNetlistTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    // ---- builders ----

    private static SchComponent Comp(string designator, string pin, int x, int y)
    {
        var c = new SchComponent { Name = designator, PartCount = 1, CurrentPartId = 1 };
        c.AddParameter(new SchParameter { Name = "Designator", Value = designator });
        c.AddPin(SchPin.Create(pin).At(Coord.FromMils(x), Coord.FromMils(y))
            .Length(Coord.FromMils(0)).Orient(PinOrientation.Right).Build());
        return c;
    }

    private static SchWire Wire(int x1, int y1, int x2, int y2)
    {
        var w = new SchWire();
        w.AddVertex(new CoordPoint(Coord.FromMils(x1), Coord.FromMils(y1)));
        w.AddVertex(new CoordPoint(Coord.FromMils(x2), Coord.FromMils(y2)));
        return w;
    }

    private async Task WriteDoc(string name, Action<SchDocument> build)
    {
        var doc = new SchDocument();
        build(doc);
        await doc.SaveAsync(Path.Combine(_dir, name));
    }

    private async Task<AltiumProject> Project(params string[] schDocNames)
    {
        var project = AltiumLibrary.CreateProject();
        project.FilePath = Path.Combine(_dir, "test.PrjPcb");
        foreach (var n in schDocNames)
            project.AddDocument(n);
        await Task.CompletedTask;
        return project;
    }

    // ---- tests ----

    [Fact]
    public async Task Port_And_SheetEntry_Merge_Across_Boundary()
    {
        // Parent: pin P1.1 -- wire -- sheet entry "NETX" (right edge of a sheet symbol -> child.SchDoc).
        await WriteDoc("parent.SchDoc", doc =>
        {
            var sym = new SchSheetSymbol
            {
                Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "child.SchDoc",
                SheetName = "U_CHILD",
            };
            sym.AddEntry(new SchSheetEntry { Side = 1, DistanceFromTop = Coord.FromMils(100), Name = "NETX" });
            doc.AddPrimitive(sym);
            // Entry connection point = (right=1500, top-100 = 1900).
            doc.AddPrimitive(Wire(1500, 1900, 2000, 1900));
            doc.AddComponent(Comp("P1", "1", 2000, 1900));
        });

        // Child: pin C1.1 -- wire -- port "NETX".
        await WriteDoc("child.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchPort
            {
                Name = "NETX",
                Location = new CoordPoint(Coord.FromMils(500), Coord.FromMils(500)),
                Width = Coord.FromMils(200),
                ConnectedEnd = 1, // left end = Location
            });
            doc.AddPrimitive(Wire(500, 500, 1000, 500));
            doc.AddComponent(Comp("C1", "1", 1000, 500));
        });

        var project = await Project("parent.SchDoc", "child.SchDoc");
        var pnl = await ProjectNetlistBuilder.BuildAsync(project);

        var pNet = pnl.NetForPin("P1", "1");
        var cNet = pnl.NetForPin("C1", "1");
        Assert.NotNull(pNet);
        Assert.NotNull(cNet);
        Assert.Equal(pNet, cNet); // merged across the port <-> sheet-entry boundary
    }

    [Fact]
    public async Task Power_Net_Unifies_Globally_Across_Sheets()
    {
        await WriteDoc("parent.SchDoc", doc =>
        {
            var sym = new SchSheetSymbol
            {
                Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "child.SchDoc",
                SheetName = "U_CHILD",
            };
            doc.AddPrimitive(sym);
            doc.AddPrimitive(Wire(3000, 3000, 3200, 3000));
            doc.AddComponent(Comp("P1", "1", 3000, 3000));
            doc.AddPrimitive(new SchPowerObject { Text = "GND", Location = new CoordPoint(Coord.FromMils(3200), Coord.FromMils(3000)) });
        });

        await WriteDoc("child.SchDoc", doc =>
        {
            doc.AddPrimitive(Wire(500, 500, 700, 500));
            doc.AddComponent(Comp("C1", "1", 500, 500));
            doc.AddPrimitive(new SchPowerObject { Text = "GND", Location = new CoordPoint(Coord.FromMils(700), Coord.FromMils(500)) });
        });

        var project = await Project("parent.SchDoc", "child.SchDoc");
        var pnl = await ProjectNetlistBuilder.BuildAsync(project);

        var pNet = pnl.NetForPin("P1", "1");
        Assert.NotNull(pNet);
        Assert.Equal("GND", pNet!.Name);
        Assert.Equal(pNet, pnl.NetForPin("C1", "1"));
    }

    [Fact]
    public async Task NetLabel_Scope_Flat_Merges_But_Hierarchical_Does_Not()
    {
        // Two sheets (parent references child), each with a wire+pin labelled "SIG", not otherwise joined.
        await WriteDoc("parent.SchDoc", doc =>
        {
            var sym = new SchSheetSymbol
            {
                Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "child.SchDoc",
                SheetName = "U_CHILD",
            };
            doc.AddPrimitive(sym);
            doc.AddPrimitive(Wire(3000, 3000, 3200, 3000));
            doc.AddComponent(Comp("P1", "1", 3000, 3000));
            doc.AddPrimitive(new SchNetLabel { Text = "SIG", Location = new CoordPoint(Coord.FromMils(3000), Coord.FromMils(3000)) });
        });

        await WriteDoc("child.SchDoc", doc =>
        {
            doc.AddPrimitive(Wire(500, 500, 700, 500));
            doc.AddComponent(Comp("C1", "1", 500, 500));
            doc.AddPrimitive(new SchNetLabel { Text = "SIG", Location = new CoordPoint(Coord.FromMils(500), Coord.FromMils(500)) });
        });

        var project = await Project("parent.SchDoc", "child.SchDoc");

        var flat = await ProjectNetlistBuilder.BuildAsync(project,
            new NetlistOptions { Scope = NetIdentifierScope.Flat, ScopeIsExplicit = true });
        Assert.Equal(flat.NetForPin("P1", "1"), flat.NetForPin("C1", "1")); // global labels merge

        var hier = await ProjectNetlistBuilder.BuildAsync(project,
            new NetlistOptions { Scope = NetIdentifierScope.Hierarchical, ScopeIsExplicit = true });
        Assert.NotNull(hier.NetForPin("P1", "1"));
        Assert.NotEqual(hier.NetForPin("P1", "1"), hier.NetForPin("C1", "1")); // sheet-local labels stay apart
    }

    [Fact]
    public async Task Repeat_Sheet_Symbol_Instantiates_Distinct_Channels()
    {
        // Child sheet with one component pin on a sheet-local net "SIG".
        await WriteDoc("rchild.SchDoc", doc =>
        {
            doc.AddPrimitive(Wire(0, 0, 100, 0));
            doc.AddComponent(Comp("X1", "1", 0, 0));
            doc.AddPrimitive(new SchNetLabel { Text = "SIG", Location = new CoordPoint(Coord.FromMils(0), Coord.FromMils(0)) });
        });

        // Parent instantiates the child three times via a Repeat() directive on the sheet symbol.
        await WriteDoc("rparent.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchSheetSymbol
            {
                Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "rchild.SchDoc",
                SheetName = "Repeat(CH,1,3)",
                NameLabel = new SchLabel { Text = "Repeat(CH,1,3)" },
            });
        });

        var project = await Project("rparent.SchDoc", "rchild.SchDoc");
        var pnl = await ProjectNetlistBuilder.BuildAsync(project);

        var channels = pnl.Sheets.Where(s => s.FileName == "rchild.SchDoc").ToList();
        Assert.Equal(3, channels.Count);
        Assert.All(channels, c => Assert.True(c.IsRepeated));
        Assert.Equal(new[] { 1, 2, 3 }, channels.Select(c => c.ChannelIndex!.Value).OrderBy(i => i).ToArray());
        Assert.All(channels, c => Assert.Equal("CH", c.ChannelName));

        // Each channel's "SIG" is a distinct net (X1.1 resolves to a different net per channel).
        var nets = channels.Select(c => pnl.NetForPin(c.Id, "X1", "1")).ToList();
        Assert.All(nets, n => Assert.NotNull(n));
        Assert.Equal(3, nets.Distinct().Count());
    }

    /// <summary>
    /// A sheet repeated three times, each channel with a GND power port and a hidden pin on VCC, under a
    /// parent with its own GND and VCC.
    /// </summary>
    private async Task<AltiumProject> RepeatedPowerProject(string hierarchyMode)
    {
        await WriteDoc("pchild.SchDoc", doc =>
        {
            doc.AddPrimitive(Wire(0, 0, 100, 0));
            doc.AddComponent(Comp("X1", "1", 0, 0));
            doc.AddPrimitive(new SchPowerObject { Text = "GND", Location = new CoordPoint(Coord.FromMils(100), Coord.FromMils(0)) });
            var v = Comp("X2", "1", 2000, 2000);
            var hidden = v.Pins.OfType<SchPin>().Single();
            hidden.IsHidden = true;
            hidden.HiddenNetName = "VCC";
            doc.AddComponent(v);
        });
        await WriteDoc("pparent.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchSheetSymbol
            {
                Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "pchild.SchDoc",
                SheetName = "Repeat(CH,1,3)",
                NameLabel = new SchLabel { Text = "Repeat(CH,1,3)" },
            });
            doc.AddPrimitive(Wire(3000, 3000, 3200, 3000));
            doc.AddComponent(Comp("P1", "1", 3000, 3000));
            doc.AddPrimitive(new SchPowerObject { Text = "GND", Location = new CoordPoint(Coord.FromMils(3200), Coord.FromMils(3000)) });
            doc.AddPrimitive(Wire(4000, 3000, 4200, 3000));
            doc.AddComponent(Comp("P2", "1", 4000, 3000));
            doc.AddPrimitive(new SchPowerObject { Text = "VCC", Location = new CoordPoint(Coord.FromMils(4200), Coord.FromMils(3000)) });
        });

        var path = Path.Combine(_dir, "power.PrjPcb");
        await File.WriteAllTextAsync(path,
            "[Design]\r\nVersion=1.0\r\nHierarchyMode=" + hierarchyMode + "\r\n\r\n" +
            "[Document1]\r\nDocumentPath=pparent.SchDoc\r\n\r\n[Document2]\r\nDocumentPath=pchild.SchDoc\r\n");
        return await AltiumLibrary.OpenProjectAsync(path);
    }

    [Theory]
    [InlineData("0", NetIdentifierScope.Hierarchical)]   // Automatic, with sheet symbols
    [InlineData("2", NetIdentifierScope.Hierarchical)]
    public async Task Power_Ports_In_Repeated_Channels_Are_Global_Under_Hierarchical(string mode, NetIdentifierScope expected)
    {
        var pnl = await ProjectNetlistBuilder.BuildAsync(await RepeatedPowerProject(mode));

        Assert.Equal(expected, pnl.Scope);
        var gnd = pnl.NetForPin("P1", "1");
        Assert.Equal("GND", gnd!.Name);
        foreach (var channel in pnl.Sheets.Where(s => s.FileName == "pchild.SchDoc"))
            Assert.Equal(gnd, pnl.NetForPin(channel.Id, "X1", "1"));
        Assert.Single(pnl.Nets, n => n.Name == "GND");
    }

    [Fact]
    public async Task Power_Ports_In_Repeated_Channels_Are_Channel_Local_Under_Strict_Hierarchical()
    {
        var pnl = await ProjectNetlistBuilder.BuildAsync(await RepeatedPowerProject("4"));

        Assert.Equal(NetIdentifierScope.StrictHierarchical, pnl.Scope);
        var channels = pnl.Sheets.Where(s => s.FileName == "pchild.SchDoc").ToList();
        var channelGnd = channels.Select(c => pnl.NetForPin(c.Id, "X1", "1")).ToList();
        Assert.Equal(3, channelGnd.Distinct().Count());
        Assert.DoesNotContain(pnl.NetForPin("P1", "1"), channelGnd);

        // Hidden pins stay global, as in Altium: the channels' hidden VCC pins are one net.
        var vcc = channels.Select(c => pnl.NetForPin(c.Id, "X2", "1")).ToList();
        Assert.NotNull(vcc[0]);
        Assert.Single(vcc.Distinct());
    }

    [Fact]
    public async Task Repeat_Channel_UidPath_Matches_Altiums_Pcb_SourceUniqueId()
    {
        await WriteDoc("rchild.SchDoc", doc => doc.AddComponent(Comp("X1", "1", 0, 0)));
        await WriteDoc("rparent.SchDoc", doc => doc.AddPrimitive(new SchSheetSymbol
        {
            Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
            XSize = Coord.FromMils(500),
            YSize = Coord.FromMils(400),
            FileName = "rchild.SchDoc",
            SheetName = "Repeat(CH,1,3)",
            UniqueId = "SYMREPTA",
        }));

        var project = await Project("rparent.SchDoc", "rchild.SchDoc");
        var pnl = await ProjectNetlistBuilder.BuildAsync(project);

        // Altium's PCB names channel k of a Repeat symbol "{k}{symbolUid}", e.g. \2SYMREPTA\<component uid>.
        var channel2 = pnl.FindInstanceByUidPath(new[] { "2SYMREPTA" });
        Assert.NotNull(channel2);
        Assert.Equal(2, channel2!.ChannelIndex);
        Assert.Equal(new[] { "2SYMREPTA" }, channel2.SymbolUidPath);
    }

    [Fact]
    public async Task Build_FromInMemoryHierarchy_MatchesBuildAsync()
    {
        SchDocument parent = null!, child = null!;
        await WriteDoc("parent.SchDoc", doc =>
        {
            var sym = new SchSheetSymbol
            {
                Location = new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2000)),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "child.SchDoc",
                SheetName = "U_CHILD",
            };
            sym.AddEntry(new SchSheetEntry { Side = 1, DistanceFromTop = Coord.FromMils(100), Name = "NETX" });
            doc.AddPrimitive(sym);
            doc.AddPrimitive(Wire(1500, 1900, 2000, 1900));
            doc.AddComponent(Comp("P1", "1", 2000, 1900));
            parent = doc;
        });
        await WriteDoc("child.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchPort
            {
                Name = "NETX",
                Location = new CoordPoint(Coord.FromMils(500), Coord.FromMils(500)),
                Width = Coord.FromMils(200),
                ConnectedEnd = 1,
            });
            doc.AddPrimitive(Wire(500, 500, 1000, 500));
            doc.AddComponent(Comp("C1", "1", 1000, 500));
            child = doc;
        });
        parent.FileName = "parent.SchDoc";
        child.FileName = "child.SchDoc";

        var project = await Project("parent.SchDoc", "child.SchDoc");
        var pnl = ProjectNetlistBuilder.Build(ProjectHierarchy.Build(project, new[] { parent, child }));

        Assert.NotNull(pnl.NetForPin("P1", "1"));
        Assert.Equal(pnl.NetForPin("P1", "1"), pnl.NetForPin("C1", "1"));
        Assert.Equal(2, pnl.Sheets.Count);
    }

    // ---- the MAX5719 breakout: physical names and variants ----

    private async Task<string?> BreakoutProject()
    {
        if (!File.Exists(Path.Combine(AgentGuides.AgentGuideTest.RepoRoot, "TestData", "MAX5719 Breakout.PcbDoc")))
            return null;
        return await AgentGuides.ProjectRecipes.CreateBreakoutProject(name => Path.Combine(_dir, name));
    }

    [SkippableFact]
    public async Task Physical_Net_Names_And_Designators_Match_The_Board()
    {
        var path = await BreakoutProject();
        Skip.If(path is null, "Test data not available");
        var project = await AltiumLibrary.OpenProjectAsync(path!);
        var netlist = await ProjectNetlistBuilder.BuildAsync(project);
        var board = (Models.Pcb.PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(_dir, "MAX5719 Breakout.PcbDoc"));

        // Every net, named as the board names it: the Level Shifter's channel nets carry the room name.
        Assert.Equal(board.Nets.Select(n => n.Name).Order(), netlist.Nets.Select(n => n.PhysicalName).Order());
        var miso = netlist.Nets.Single(n => n.PhysicalName == "MISO_3V3_SPI_SHIFT");
        Assert.Equal("MISO_3V3", miso.Name);
        Assert.Equal("IC5_SPI_SHIFT.5", Assert.Single(miso.Pins).PhysicalKey);
        Assert.Equal("IC5", miso.Pins[0].ComponentDesignator);

        // And every pin's pad is on that net. The board shows logical designators (it has two IC5s), so a
        // pin finds its board part by instance path.
        var components = board.Components.Cast<Models.Pcb.PcbComponent>().ToList();
        var padNets = board.Pads.Cast<Models.Pcb.PcbPad>().Where(p => p.ComponentIndex >= 0 && board.GetNetName(p.NetIndex) is not null)
            .GroupBy(p => $"{components[p.ComponentIndex].SourceUniqueId}.{p.Designator}")       // a part can have several pads of one name
            .ToDictionary(g => g.Key, g => Assert.Single(g.Select(p => board.GetNetName(p.NetIndex)).Distinct()));
        var pins = netlist.Nets.SelectMany(n => n.Pins.Select(p => (Net: n, Pin: p))).ToList();
        Assert.All(pins, x => Assert.NotNull(x.Pin.UniqueIdPath));
        var onPads = pins.Where(x => padNets.ContainsKey($"{x.Pin.UniqueIdPath}.{x.Pin.PinDesignator}")).ToList();
        Assert.True(onPads.Count > 100);
        Assert.All(onPads, x => Assert.Equal(x.Net.PhysicalName, padNets[$"{x.Pin.UniqueIdPath}.{x.Pin.PinDesignator}"]));
    }

    [SkippableFact]
    public async Task A_Variant_Applied_To_The_Hierarchy_Leaves_Out_And_Changes_Parts()
    {
        var path = await BreakoutProject();
        Skip.If(path is null, "Test data not available");
        var project = await AltiumLibrary.OpenProjectAsync(path!);
        var hierarchy = await ProjectHierarchy.LoadAsync(project);

        var variant = hierarchy.ApplyVariant("no COAX");                 // by name, case ignored
        var j3 = hierarchy.FindComponent("J3")!;
        var r1 = hierarchy.FindComponent("R1")!;

        Assert.False(variant.IsFitted(j3));                               // matched by instance path
        Assert.DoesNotContain(j3, variant.FittedComponents);
        Assert.Equal(hierarchy.Components.Count - 1, variant.FittedComponents.Count);
        Assert.Equal(VariationKind.Alternate, variant.GetVariation(r1)!.Kind);   // its path matches nothing: by designator
        Assert.True(variant.IsFitted(r1));
        Assert.Equal("4.7 kOhms", variant.GetParameterValue(r1, "value"));
        Assert.NotEqual("4.7 kOhms", r1.GetParameterValue("Value"));
        Assert.Equal(r1.Comment, variant.GetComment(r1));
        Assert.Null(variant.GetVariation(hierarchy.FindComponent("IC1")!));
        Assert.Empty(variant.UnmatchedVariations);
        Assert.Throws<KeyNotFoundException>(() => hierarchy.ApplyVariant("Missing"));
    }

    // ---- repeated entries ----

    private static CoordPoint At(int x, int y) => new(Coord.FromMils(x), Coord.FromMils(y));

    [Fact]
    public async Task A_Repeat_Entry_Hands_Each_Channel_One_Member_Of_The_Bus()
    {
        // Each channel's port CS ...
        await WriteDoc("tchild.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchPort { Name = "CS", Location = At(500, 500), Width = Coord.FromMils(200), ConnectedEnd = 1 });
            doc.AddPrimitive(Wire(500, 500, 1000, 500));
            doc.AddComponent(Comp("X1", "1", 1000, 500));
        });

        // ... reaches the parent through a Repeat(CS) entry wired to the bus CS[1..3]: channel k takes CS<k>.
        await WriteDoc("tparent.SchDoc", doc =>
        {
            var symbol = new SchSheetSymbol
            {
                Location = At(1000, 2000),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "tchild.SchDoc",
                SheetName = "Repeat(CH,1,3)",
                NameLabel = new SchLabel { Text = "Repeat(CH,1,3)" },
            };
            symbol.AddEntry(new SchSheetEntry { Side = 1, DistanceFromTop = Coord.FromMils(100), Name = "Repeat(CS)" });
            doc.AddPrimitive(symbol);
            doc.AddPrimitive(Wire(1500, 1900, 1700, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "CS", Location = At(1600, 1900) });
            doc.AddPrimitive(Bus(1700, 1900, 1700, 3700));
            doc.AddPrimitive(new SchNetLabel { Text = "CS[1..3]", Location = At(1700, 2500) });
            for (var k = 1; k <= 3; k++)
            {
                var y = 3000 + k * 200;
                doc.AddPrimitive(Wire(2800, y, 3000, y));
                doc.AddComponent(Comp($"P{k}", "1", 3000, y));
                doc.AddPrimitive(new SchNetLabel { Text = $"CS{k}", Location = At(2800, y) });
            }
        });

        var pnl = await ProjectNetlistBuilder.BuildAsync(await Project("tparent.SchDoc", "tchild.SchDoc"));

        var channels = pnl.Sheets.Where(s => s.FileName == "tchild.SchDoc").OrderBy(s => s.ChannelIndex).ToList();
        Assert.Equal(3, channels.Count);
        for (var k = 1; k <= 3; k++)
        {
            var net = pnl.NetForPin(channels[k - 1].Id, "X1", "1");
            Assert.NotNull(net);
            Assert.Equal(pnl.NetForPin($"P{k}", "1"), net);
            Assert.Equal($"CS{k}", net!.PhysicalName);
        }
    }

    // ---- buses ----

    private static SchBus Bus(int x1, int y1, int x2, int y2)
    {
        var bus = new SchBus();
        bus.AddVertex(At(x1, y1));
        bus.AddVertex(At(x2, y2));
        return bus;
    }

    // Each named net as a labelled wire from its pin.
    private static void Members(SchDocument doc, string designator, int y, params string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            doc.AddPrimitive(Wire(4000, y + i * 100, 4200, y + i * 100));
            doc.AddPrimitive(new SchNetLabel { Text = names[i], Location = At(4000, y + i * 100) });
            doc.AddComponent(Comp($"{designator}{i}", "1", 4200, y + i * 100));
        }
    }

    // A sheet with one bus port, named by it, and a labelled wire for each member.
    private Task BusSheet(string file, string port, string designator, params string[] names) => WriteDoc(file, doc =>
    {
        doc.AddPrimitive(new SchPort { Name = port, Location = At(500, 500), Width = Coord.FromMils(200), ConnectedEnd = 1 });
        doc.AddPrimitive(Bus(500, 500, 1000, 500));
        Members(doc, designator, 1000, names);
    });

    private static SchSheetSymbol Symbol(string file, string name, int x, int y, params string[] entries)
    {
        var symbol = new SchSheetSymbol
        {
            Location = At(x, y), XSize = Coord.FromMils(500), YSize = Coord.FromMils(1000), FileName = file, SheetName = name,
            NameLabel = new SchLabel { Text = name },
        };
        for (var i = 0; i < entries.Length; i++)
            symbol.AddEntry(new SchSheetEntry { Side = 1, DistanceFromTop = Coord.FromMils(100 * (i + 1)), Name = entries[i] });
        return symbol;
    }

    [Fact]
    public async Task A_Bus_Joins_Differently_Named_Ends_Member_By_Member()
    {
        // The bus ADR[0..2] of the parent goes to the sheet entry A[4..6]: ADR0 is the child's A4.
        await BusSheet("bchild.SchDoc", "A[4..6]", "U", "A4", "A5", "A6");
        await WriteDoc("bparent.SchDoc", doc =>
        {
            doc.AddPrimitive(Symbol("bchild.SchDoc", "U_CHILD", 1000, 2000, "A[4..6]"));
            doc.AddPrimitive(Bus(1500, 1900, 2000, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "ADR[0..2]", Location = At(1600, 1900) });
            Members(doc, "P", 3000, "ADR0", "ADR1", "ADR2", "A4");
        });

        var project = await Project("bparent.SchDoc", "bchild.SchDoc");
        var netlist = await ProjectNetlistBuilder.BuildAsync(project);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(netlist.NetForPin($"P{i}", "1"), netlist.NetForPin($"U{i}", "1"));
            Assert.Equal(2, netlist.NetForPin($"P{i}", "1")!.Pins.Count);
        }
        // The parent's own A4 is another net: the label, not the sheet entry, names the bus there.
        Assert.Single(netlist.NetForPin("P3", "1")!.Pins);

        var apart = await ProjectNetlistBuilder.BuildAsync(project, new NetlistOptions { ExpandBuses = false });
        Assert.NotEqual(apart.NetForPin("P0", "1"), apart.NetForPin("U0", "1"));
    }

    [Fact]
    public async Task A_Bus_Joins_The_Names_Its_Ends_Share()
    {
        // The entry takes the upper half of D[0..7], listed downwards.
        await BusSheet("dchild.SchDoc", "D[7..4]", "U", "D4", "D7");
        await WriteDoc("dparent.SchDoc", doc =>
        {
            doc.AddPrimitive(Symbol("dchild.SchDoc", "U_CHILD", 1000, 2000, "D[7..4]"));
            doc.AddPrimitive(Bus(1500, 1900, 2000, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "D[0..7]", Location = At(1600, 1900) });
            Members(doc, "P", 3000, "D4", "D7", "D0");
        });

        var netlist = await ProjectNetlistBuilder.BuildAsync(await Project("dparent.SchDoc", "dchild.SchDoc"));

        Assert.Equal(netlist.NetForPin("P0", "1"), netlist.NetForPin("U0", "1"));
        Assert.Equal(netlist.NetForPin("P1", "1"), netlist.NetForPin("U1", "1"));
        Assert.NotEqual(netlist.NetForPin("P0", "1"), netlist.NetForPin("P1", "1"));
        Assert.Single(netlist.NetForPin("P2", "1")!.Pins);
    }

    [Fact]
    public async Task An_Unlabelled_Bus_Joins_The_Sheets_At_Its_Ends()
    {
        // Two sheets joined on the parent by a bus with a corner and no label: PS_A[0..1] is A[0..1].
        await BusSheet("fpga.SchDoc", "PS_A[0..1]", "U", "PS_A0", "PS_A1");
        await BusSheet("ram.SchDoc", "A[0..1]", "M", "A0", "A1");
        await WriteDoc("uparent.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchParameter { Name = "SheetNumber", Value = "1" });
            doc.AddPrimitive(Symbol("fpga.SchDoc", "U_FPGA", 1000, 2000, "PS_A[0..1]"));
            doc.AddPrimitive(Symbol("ram.SchDoc", "U_RAM", 1000, 4000, "A[0..1]"));
            doc.AddPrimitive(Bus(1500, 1900, 2000, 1900));
            doc.AddPrimitive(Bus(2000, 1900, 2000, 3900));
            doc.AddPrimitive(Bus(2000, 3900, 1500, 3900));
            Members(doc, "P", 5000, "A0");      // on no bus
        });

        var project = await Project("uparent.SchDoc", "fpga.SchDoc", "ram.SchDoc");
        project.Design.Section.Set("AppendSheetNumberToLocalNets", "1");
        var netlist = await ProjectNetlistBuilder.BuildAsync(project);

        Assert.Equal(netlist.NetForPin("U0", "1"), netlist.NetForPin("M0", "1"));
        Assert.Equal(netlist.NetForPin("U1", "1"), netlist.NetForPin("M1", "1"));
        Assert.Equal(2, netlist.Nets.Count(n => n.Pins.Count == 2));
        Assert.Equal("A1", netlist.NetForPin("U1", "1")!.PhysicalName);
        Assert.Single(netlist.NetForPin("P0", "1")!.Pins);
    }

    // A sheet with a part on its port, for each channel of a repeated sheet symbol.
    private Task ChannelSheet(string file, string port) => WriteDoc(file, doc =>
    {
        doc.AddPrimitive(new SchPort { Name = port, Location = At(500, 500), Width = Coord.FromMils(200), ConnectedEnd = 1 });
        doc.AddPrimitive(Wire(500, 500, 1000, 500));
        doc.AddComponent(Comp("X1", "1", 1000, 500));
    });

    [Fact]
    public async Task A_Repeat_Entry_Takes_The_Bus_Its_Wire_Is_Labelled_With()
    {
        // Each channel's port CLKIN takes its member of CLKA[4..6], which the wire on the entry names but does not meet.
        await ChannelSheet("rchild.SchDoc", "CLKIN");
        await WriteDoc("rparent.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchParameter { Name = "SheetNumber", Value = "1" });
            doc.AddPrimitive(Symbol("rchild.SchDoc", "Repeat(OUT,0,2)", 1000, 2000, "Repeat(CLKIN)"));
            doc.AddPrimitive(Wire(1500, 1900, 2000, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "CLKA", Location = At(1600, 1900) });
            doc.AddPrimitive(Bus(3500, 2500, 3500, 3500));
            doc.AddPrimitive(new SchNetLabel { Text = "CLKA[4..6]", Location = At(3500, 2600) });
            Members(doc, "P", 3000, "CLKA4", "CLKA5", "CLKA6");
        });

        var project = await Project("rparent.SchDoc", "rchild.SchDoc");
        project.Design.Section.Set("AppendSheetNumberToLocalNets", "1");
        var netlist = await ProjectNetlistBuilder.BuildAsync(project);

        var channels = netlist.Sheets.Where(s => s.FileName == "rchild.SchDoc").OrderBy(s => s.ChannelIndex).ToList();
        Assert.Equal(3, channels.Count);
        for (var k = 0; k < 3; k++)
        {
            var net = netlist.NetForPin($"P{k}", "1");
            Assert.Equal(netlist.NetForPin(channels[k].Id, "X1", "1"), net);
            Assert.Equal((2, $"CLKA{4 + k}"), (net!.Pins.Count, net.PhysicalName));
        }
        Assert.DoesNotContain(netlist.Diagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
    }

    // A parent with REPEAT(BLOCK,0,3), its entry REPEAT(RF_RX) on one side and the bus RF_RX[0..3] on that side; what is
    // drawn on the entry's point, (x, 1900), is the test's.
    private async Task<(ProjectNetlist Netlist, HierarchySheetInstance Top)> RepeatedEntry(
        int side, Action<SchDocument, int, int> draw, bool mirrored = false)
    {
        await ChannelSheet("channel.SchDoc", "RF_RX");
        await WriteDoc("top.SchDoc", doc =>
        {
            var symbol = Symbol("channel.SchDoc", "REPEAT(BLOCK,0,3)", 1000, 2000);
            symbol.IsMirrored = mirrored;
            symbol.AddEntry(new SchSheetEntry { Side = side, DistanceFromTop = Coord.FromMils(100), Name = "REPEAT(RF_RX)" });
            doc.AddPrimitive(symbol);
            var right = (side == 1) != mirrored;
            draw(doc, right ? 1500 : 1000, right ? 1 : -1);
            Members(doc, "P", 3000, "RF_RX0", "RF_RX1", "RF_RX2", "RF_RX3");
        });
        var hierarchy = await ProjectHierarchy.LoadAsync(await Project("top.SchDoc", "channel.SchDoc"));
        return (ProjectNetlistBuilder.Build(hierarchy), hierarchy.Roots.Single());
    }

    private static void AssertChannels(ProjectNetlist netlist, bool connected)
    {
        var channels = netlist.Sheets.Where(s => s.FileName == "channel.SchDoc").OrderBy(s => s.ChannelIndex).ToList();
        Assert.Equal(4, channels.Count);
        for (var k = 0; k < 4; k++)
        {
            var above = netlist.NetForPin($"P{k}", "1")!;
            var below = netlist.NetForPin(channels[k].Id, "X1", "1")!;
            Assert.Equal(connected, ReferenceEquals(above, below));
            Assert.Equal(connected ? 2 : 1, above.Pins.Count);
            Assert.Equal(connected ? 2 : 1, below.Pins.Count);
            Assert.Equal($"RF_RX{k}", above.PhysicalName);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task A_Bus_Drawn_Onto_A_Repeat_Entry_Leaves_Its_Channels_Unconnected(int side, bool mirrored)
    {
        // Altium: "Wire Sheet Entry ... placed on a bus" and "Unconnected Sheet Entry", and every channel's net open.
        var (netlist, top) = await RepeatedEntry(side, (doc, x, away) =>
        {
            doc.AddPrimitive(Bus(x, 1900, x + 500 * away, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "RF_RX[0..3]", Location = At(x + 200 * away, 1900) });
        }, mirrored);

        AssertChannels(netlist, connected: false);
        var diagnostic = Assert.Single(netlist.Diagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        Assert.Equal((AltiumDiagnosticCode.BusOnRepeatSheetEntry, DiagnosticSeverity.Error), (diagnostic.Code, diagnostic.Severity));
        Assert.Contains("REPEAT(RF_RX)", diagnostic.Message);
        Assert.Contains($"({((side == 1) != mirrored ? 1500 : 1000)}, 1900) mil", diagnostic.Message);
        Assert.Equal("top.SchDoc", diagnostic.DocumentName);
        Assert.Same(top.Document.SheetSymbols.Single(), diagnostic.SheetSymbol);
        Assert.Same(top, diagnostic.SheetInstance);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task A_Labelled_Wire_From_A_Repeat_Entry_To_The_Bus_Connects_Its_Channels(int side, bool mirrored)
    {
        var (netlist, _) = await RepeatedEntry(side, (doc, x, away) =>
        {
            doc.AddPrimitive(Wire(x, 1900, x + 300 * away, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "RF_RX", Location = At(x + 100 * away, 1900) });
            doc.AddPrimitive(Bus(x + 300 * away, 1900, x + 800 * away, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "RF_RX[0..3]", Location = At(x + 500 * away, 1900) });
        }, mirrored);

        AssertChannels(netlist, connected: true);
        Assert.DoesNotContain(netlist.Diagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Repeat_Entry_With_Nothing_On_It_Joins_No_Bus_Of_Its_Name(bool noErc)
    {
        var (netlist, top) = await RepeatedEntry(1, (doc, x, _) =>
        {
            doc.AddPrimitive(Bus(3000, 1900, 3500, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "RF_RX[0..3]", Location = At(3200, 1900) });
            if (noErc)
                doc.AddPrimitive(new SchNoErc { Location = At(x, 1900), IsActive = true });
        });

        AssertChannels(netlist, connected: false);
        var reported = netlist.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
        if (noErc)
            Assert.Empty(reported);
        else
            Assert.Equal((AltiumDiagnosticCode.UnconnectedRepeatSheetEntry, DiagnosticSeverity.Warning, top.Document.SheetSymbols.Single()),
                (Assert.Single(reported).Code, reported[0].Severity, reported[0].SheetSymbol));
    }

    [Fact]
    public async Task A_Bus_On_A_Repeat_Entry_Is_Reported_Once_However_Often_Its_Sheet_Is_Placed()
    {
        await ChannelSheet("leaf.SchDoc", "CS");
        await WriteDoc("middle.SchDoc", doc =>
        {
            doc.AddPrimitive(Symbol("leaf.SchDoc", "Repeat(CH,1,2)", 1000, 2000, "Repeat(CS)"));
            doc.AddPrimitive(Bus(1500, 1900, 2000, 1900));
            doc.AddPrimitive(new SchNetLabel { Text = "CS[1..2]", Location = At(1700, 1900) });
        });
        await WriteDoc("root.SchDoc", doc => doc.AddPrimitive(Symbol("middle.SchDoc", "Repeat(M,1,2)", 1000, 2000)));

        var netlist = await ProjectNetlistBuilder.BuildAsync(await Project("root.SchDoc", "middle.SchDoc", "leaf.SchDoc"));

        Assert.Equal(4, netlist.Sheets.Count(s => s.FileName == "leaf.SchDoc"));
        Assert.Single(netlist.Diagnostics, d => d.Code == AltiumDiagnosticCode.BusOnRepeatSheetEntry);
    }

    [Fact]
    public async Task Repeat_Entries_Of_Two_Symbols_Join_Channel_By_Channel()
    {
        // Channel k of one repeated sheet drives channel k of the other, over a wire with no label.
        foreach (var (file, port) in new[] { ("from.SchDoc", "OUT"), ("to.SchDoc", "IN") })
            await WriteDoc(file, doc =>
            {
                doc.AddPrimitive(new SchPort { Name = port, Location = At(500, 500), Width = Coord.FromMils(200), ConnectedEnd = 1 });
                doc.AddPrimitive(Wire(500, 500, 1000, 500));
                doc.AddComponent(Comp("X_" + port, "1", 1000, 500));
            });
        await WriteDoc("ccparent.SchDoc", doc =>
        {
            doc.AddPrimitive(Symbol("from.SchDoc", "Repeat(A,1,2)", 1000, 2000, "Repeat(OUT)"));
            doc.AddPrimitive(Symbol("to.SchDoc", "Repeat(B,1,2)", 1000, 4000, "Repeat(IN)"));
            doc.AddPrimitive(Wire(1500, 1900, 1500, 3900));
        });

        var netlist = await ProjectNetlistBuilder.BuildAsync(await Project("ccparent.SchDoc", "from.SchDoc", "to.SchDoc"));

        var sheets = netlist.Sheets.Where(s => s.ChannelIndex is not null).ToLookup(s => s.FileName, s => s);
        for (var k = 1; k <= 2; k++)
        {
            var net = netlist.NetForPin(sheets["from.SchDoc"].Single(s => s.ChannelIndex == k).Id, "X_OUT", "1");
            Assert.Equal(netlist.NetForPin(sheets["to.SchDoc"].Single(s => s.ChannelIndex == k).Id, "X_IN", "1"), net);
            Assert.Equal(2, net!.Pins.Count);
        }
    }

    // ---- harnesses ----

    // A connector of a type at (x, y), its harness leaving on the left to (x - 500, y - 300), with a part on each member.
    private static void Harness(SchDocument doc, string type, int x, int y, string designator, params string[] members)
    {
        var connector = new SchHarnessConnector
        {
            Location = At(x, y), XSize = Coord.FromMils(500), YSize = Coord.FromMils(600),
            PrimaryConnectionPosition = Coord.FromMils(300), Side = 0,
        };
        connector.TypeLabel!.Text = type;
        for (var i = 0; i < members.Length; i++)
        {
            connector.Entries.Add(new SchHarnessEntry { Text = members[i], Side = 1, DistanceFromTop = Coord.FromMils(100 * (i + 1)) });
            doc.AddPrimitive(Wire(x + 500, y - 100 * (i + 1), x + 800, y - 100 * (i + 1)));
            doc.AddComponent(Comp($"{designator}{i}", "1", x + 800, y - 100 * (i + 1)));
        }
        doc.AddPrimitive(connector);
        doc.AddPrimitive(SignalHarness(x - 500, y - 300, x, y - 300));
    }

    private static SchSignalHarness SignalHarness(int x1, int y1, int x2, int y2)
    {
        var harness = new SchSignalHarness();
        harness.Vertices.Add(At(x1, y1));
        harness.Vertices.Add(At(x2, y2));
        return harness;
    }

    // A sheet whose connector goes to a harness port of another name than its type.
    private Task HarnessSheet(string file, string port, string type, string designator, params string[] members) => WriteDoc(file, doc =>
    {
        Harness(doc, type, 2000, 3000, designator, members);
        doc.AddPrimitive(new SchPort
        {
            Name = port, HarnessType = type, Location = At(1500, 2700), Width = Coord.FromMils(200), ConnectedEnd = 1,
        });
    });

    private static SchSheetSymbol HarnessSymbol(string file, string name, int y, string entry, string type)
    {
        var symbol = Symbol(file, name, 1000, y, entry);
        ((SchSheetEntry)symbol.Entries[0]).HarnessType = type;
        return symbol;
    }

    [Fact]
    public async Task A_Harness_Reaches_The_Sheet_Above_Whose_Connector_Only_Has_Its_Type()
    {
        // Port and sheet entry SPI1, connector SPI on the parent, with no label; and a second SPI harness beside it.
        await HarnessSheet("hchild.SchDoc", "SPI1", "SPI", "U", "CLK", "MOSI");
        await WriteDoc("hparent.SchDoc", doc =>
        {
            doc.AddPrimitive(HarnessSymbol("hchild.SchDoc", "U_CHILD", 3000, "SPI1", "SPI"));   // entry at (1500, 2900)
            Harness(doc, "SPI", 2000, 3200, "P", "MOSI", "CLK");
            Harness(doc, "SPI", 2000, 6000, "Q", "MOSI", "CLK");
        });

        var netlist = await ProjectNetlistBuilder.BuildAsync(await Project("hparent.SchDoc", "hchild.SchDoc"));

        Assert.Equal(netlist.NetForPin("U0", "1"), netlist.NetForPin("P1", "1"));   // CLK
        Assert.Equal(netlist.NetForPin("U1", "1"), netlist.NetForPin("P0", "1"));   // MOSI
        Assert.NotEqual(netlist.NetForPin("U0", "1"), netlist.NetForPin("U1", "1"));
        // Its type alone joins a harness to nothing.
        Assert.Single(netlist.NetForPin("Q0", "1")!.Pins);
        Assert.Single(netlist.NetForPin("Q1", "1")!.Pins);
    }

    [Fact]
    public async Task A_Harness_Joins_Sheets_That_Name_It_Differently()
    {
        // MASTER of one sheet is SLAVE of the other, over a harness the parent labels BUS and passes on by that name.
        await HarnessSheet("m.SchDoc", "MASTER", "SPI", "M", "CLK");
        await HarnessSheet("s.SchDoc", "SLAVE", "SPI_IN", "S", "CLK");
        await WriteDoc("mid.SchDoc", doc =>
        {
            doc.AddPrimitive(HarnessSymbol("m.SchDoc", "U_M", 3000, "MASTER", "SPI"));
            doc.AddPrimitive(HarnessSymbol("s.SchDoc", "U_S", 5000, "SLAVE", "SPI_IN"));
            doc.AddPrimitive(SignalHarness(1500, 2900, 1500, 4900));
            doc.AddPrimitive(new SchNetLabel { Text = "BUS", Location = At(1500, 4000) });
            Harness(doc, "SPI", 4000, 8000, "P", "CLK");
            doc.AddPrimitive(new SchNetLabel { Text = "BUS", Location = At(3600, 7700) });
        });

        var netlist = await ProjectNetlistBuilder.BuildAsync(await Project("mid.SchDoc", "m.SchDoc", "s.SchDoc"));

        var net = netlist.NetForPin("M0", "1");
        Assert.Equal(3, net!.Pins.Count);
        Assert.Equal(net, netlist.NetForPin("S0", "1"));
        Assert.Equal(net, netlist.NetForPin("P0", "1"));
    }

    [Fact]
    public async Task Each_Channel_Has_A_Harness_Of_Its_Own()
    {
        // One sheet used twice, each symbol's harness going to a connector of the type on the parent.
        await HarnessSheet("ch.SchDoc", "ADC", "ADC_DATA", "U", "D0");
        await WriteDoc("chparent.SchDoc", doc =>
        {
            doc.AddPrimitive(HarnessSymbol("ch.SchDoc", "U_A", 3000, "ADC", "ADC_DATA"));
            doc.AddPrimitive(HarnessSymbol("ch.SchDoc", "U_B", 5000, "ADC", "ADC_DATA"));
            Harness(doc, "ADC_DATA", 2000, 3200, "P", "D0");
            Harness(doc, "ADC_DATA", 2000, 5200, "Q", "D0");
        });

        var netlist = await ProjectNetlistBuilder.BuildAsync(await Project("chparent.SchDoc", "ch.SchDoc"));

        var p = netlist.NetForPin("P0", "1")!;
        var q = netlist.NetForPin("Q0", "1")!;
        Assert.NotEqual(p, q);
        Assert.Equal(["P0", "U0"], p.Pins.Select(x => x.ComponentDesignator).Order());
        Assert.Equal(["Q0", "U0"], q.Pins.Select(x => x.ComponentDesignator).Order());
        Assert.NotEqual(p.Pins.Single(x => x.ComponentDesignator == "U0").SheetInstanceId, q.Pins.Single(x => x.ComponentDesignator == "U0").SheetInstanceId);
    }

    // ---- names on the board ----

    /// <summary>
    /// A parent (sheet 1) and a child (sheet 7) under the given [Design] options. The child has a local label LOCAL,
    /// a local pair member DATA_P, a label LINKED on a net that leaves through port LINK, and an unlabelled net that
    /// leaves through port AUTO to P3 on the parent (its own pin is A1). The parent has a local label TOP.
    /// </summary>
    private async Task<ProjectNetlist> NamingDesign(string design, Action<SchDocument>? parent = null)
    {
        await WriteDoc("nparent.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchParameter { Name = "SheetNumber", Value = "1" });
            var symbol = new SchSheetSymbol
            {
                Location = At(1000, 2000),
                XSize = Coord.FromMils(500),
                YSize = Coord.FromMils(400),
                FileName = "nchild.SchDoc",
                SheetName = "U_CHILD",
            };
            symbol.AddEntry(new SchSheetEntry { Side = 1, DistanceFromTop = Coord.FromMils(100), Name = "LINK" });
            symbol.AddEntry(new SchSheetEntry { Side = 1, DistanceFromTop = Coord.FromMils(200), Name = "AUTO" });
            doc.AddPrimitive(symbol);
            doc.AddPrimitive(Wire(1500, 1900, 2000, 1900));
            doc.AddComponent(Comp("P1", "1", 2000, 1900));
            doc.AddPrimitive(Wire(1500, 1800, 2000, 1800));
            doc.AddComponent(Comp("P3", "1", 2000, 1800));
            doc.AddPrimitive(Wire(3000, 3000, 3200, 3000));
            doc.AddComponent(Comp("P2", "1", 3000, 3000));
            doc.AddPrimitive(new SchNetLabel { Text = "TOP", Location = At(3200, 3000) });
            parent?.Invoke(doc);
        });
        await WriteDoc("nchild.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchParameter { Name = "SheetNumber", Value = "7" });
            doc.AddPrimitive(Wire(0, 0, 200, 0));
            doc.AddComponent(Comp("C1", "1", 0, 0));
            doc.AddPrimitive(new SchNetLabel { Text = "LOCAL", Location = At(200, 0) });
            doc.AddPrimitive(Wire(0, 400, 200, 400));
            doc.AddComponent(Comp("C2", "1", 0, 400));
            doc.AddPrimitive(new SchNetLabel { Text = "DATA_P", Location = At(200, 400) });
            doc.AddPrimitive(new SchPort { Name = "LINK", Location = At(500, 800), Width = Coord.FromMils(200), ConnectedEnd = 1 });
            doc.AddPrimitive(Wire(500, 800, 1000, 800));
            doc.AddComponent(Comp("C3", "1", 1000, 800));
            doc.AddPrimitive(new SchNetLabel { Text = "LINKED", Location = At(700, 800) });
            doc.AddPrimitive(new SchPort { Name = "AUTO", Location = At(500, 1200), Width = Coord.FromMils(200), ConnectedEnd = 1 });
            doc.AddPrimitive(Wire(500, 1200, 1000, 1200));
            doc.AddComponent(Comp("A1", "1", 1000, 1200));
        });

        var path = Path.Combine(_dir, "naming.PrjPcb");
        await File.WriteAllTextAsync(path, "[Design]\r\nVersion=1.0\r\nHierarchyMode=0\r\n" + design +
            "\r\n[Document1]\r\nDocumentPath=nparent.SchDoc\r\n\r\n[Document2]\r\nDocumentPath=nchild.SchDoc\r\n");
        return await ProjectNetlistBuilder.BuildAsync(await AltiumLibrary.OpenProjectAsync(path));
    }

    private static string[] BoardNames(ProjectNetlist pnl) =>
        new[] { "P2", "C1", "C2", "C3", "A1" }.Select(d => pnl.NetForPin(d, "1")!.PhysicalName).ToArray();

    [Fact]
    public async Task By_Default_Nets_Keep_Their_Names_On_The_Board()
    {
        var pnl = await NamingDesign(string.Empty);

        // Ports may name nets, so the unlabelled net is AUTO.
        Assert.Equal(new[] { "TOP", "LOCAL", "DATA_P", "LINKED", "AUTO" }, BoardNames(pnl));
    }

    [Fact]
    public async Task Local_Nets_Take_Their_Sheet_Number_When_The_Project_Asks()
    {
        var pnl = await NamingDesign(
            "AllowPortNetNames=0\r\nAllowSheetEntryNetNames=0\r\nAppendSheetNumberToLocalNets=1\r\nNameNetsHierarchically=1\r\n");

        // LOCAL and TOP stay on their sheets and take its number, before a pair's _P; LINKED leaves its sheet and
        // keeps its name; nothing may name the last net, so it is named after the pin on the higher sheet (P3, not A1).
        Assert.Equal(new[] { "TOP_1", "LOCAL_7", "DATA_7_P", "LINKED", "NetP3_1" }, BoardNames(pnl));
        Assert.Equal("LOCAL", pnl.NetForPin("C1", "1")!.Name);
    }

    [Fact]
    public async Task A_Label_That_Shares_A_Naming_Ports_Name_Is_Not_Local()
    {
        // A label AUTO beside the sheet entry AUTO: the name is the hierarchy's, so it takes no sheet number while
        // entries may name nets, and does when they may not.
        static void Label(SchDocument doc) => doc.AddPrimitive(new SchNetLabel { Text = "AUTO", Location = At(1700, 1800) });

        var named = await NamingDesign("AppendSheetNumberToLocalNets=1\r\n", Label);
        var unnamed = await NamingDesign("AllowPortNetNames=0\r\nAllowSheetEntryNetNames=0\r\nAppendSheetNumberToLocalNets=1\r\n", Label);

        Assert.Equal("AUTO", named.NetForPin("P3", "1")!.PhysicalName);
        Assert.Equal("AUTO_1", unnamed.NetForPin("P3", "1")!.PhysicalName);
    }

    [Fact]
    public async Task A_Label_Joins_The_Power_Port_Of_Its_Name()
    {
        await WriteDoc("power.SchDoc", doc =>
        {
            doc.AddPrimitive(new SchPowerObject { Text = "VBAT", Location = At(0, 0) });
            doc.AddPrimitive(Wire(0, 0, 500, 0));
            doc.AddComponent(Comp("B1", "1", 500, 0));
            doc.AddPrimitive(Wire(0, 1000, 500, 1000));
            doc.AddPrimitive(new SchNetLabel { Text = "VBAT", Location = At(0, 1000) });
            doc.AddComponent(Comp("B2", "1", 500, 1000));
        });

        var pnl = await ProjectNetlistBuilder.BuildAsync(await Project("power.SchDoc"));

        Assert.Same(pnl.NetForPin("B1", "1"), pnl.NetForPin("B2", "1"));
        Assert.Equal("VBAT", pnl.NetForPin("B2", "1")!.PhysicalName);
    }

    [SkippableFact]
    public async Task Every_Net_Of_A_Harnessed_Strict_Hierarchical_Design_Is_Named_As_On_Its_Board()
    {
        // A private Altium design: 30 sheets, harnesses, differential pairs, repeated sheets inside repeated sheets,
        // power ports local to each sheet, sheet numbers appended to local nets and ports not naming nets.
        var dir = Path.Combine(AgentGuides.AgentGuideTest.RepoRoot, "PrivateTestData", "Coherent Digitiser");
        Skip.IfNot(File.Exists(Path.Combine(dir, "Coherent-Digitiser-8CH.PrjPcb")), "Private test data not available");
        var hierarchy = await ProjectHierarchy.LoadAsync(await AltiumLibrary.OpenProjectAsync(Path.Combine(dir, "Coherent-Digitiser-8CH.PrjPcb")));
        var netlist = ProjectNetlistBuilder.Build(hierarchy);
        var board = (Models.Pcb.PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(dir, "Coherent Digitiser.PcbDoc"));

        var padNets = new Dictionary<(string, string), string>();
        foreach (var part in board.Components.Cast<Models.Pcb.PcbComponent>())
            foreach (var pad in part.Pads.Cast<Models.Pcb.PcbPad>())
                if (part.SourceUniqueId is { } path && pad.Designator is { } pin && board.GetNetName(pad.NetIndex) is { } name)
                    padNets.TryAdd((path, pin), name);
        var pins = netlist.Nets.SelectMany(n => n.Pins.Select(p => (Net: n, Path: hierarchy.FindComponentByUniqueIdPath(p.UniqueIdPath!)!.BoardUniqueIdPath, p.PinDesignator)))
            .Where(x => padNets.ContainsKey((x.Path, x.PinDesignator))).ToList();
        Assert.True(pins.Count > 1500);
        Assert.All(pins, x => Assert.Equal(padNets[(x.Path, x.PinDesignator)], x.Net.PhysicalName));

        var names = netlist.Nets.Select(n => n.PhysicalName).ToHashSet();
        Assert.Superset(new HashSet<string> { "LED_0_23", "ADC0_26_N", "CAN_22_H", "ADC.ADC_CLK_1", "AIN1_U_Analogue1_N", "NetJ3_1" }, names);

        // So the board needs no changes.
        Assert.Empty(Models.Project.PcbUpdate.Compare(hierarchy, netlist, board).Changes);
    }

    [SkippableFact]
    public async Task A_Board_Updated_By_The_Latest_Altium_Needs_No_Changes()
    {
        // A private design from a recent Altium: sheet numbers appended to local nets, power port names first, labels
        // beside ports and sheet entries of their name, a label on a power port's net, and a Supply Nets rule per power net.
        var dir = Path.Combine(AgentGuides.AgentGuideTest.RepoRoot, "PrivateTestData", "ESC01");
        Skip.IfNot(File.Exists(Path.Combine(dir, "EDRONE-ESC01-STANDALONE.PrjPcb")), "Private test data not available");
        var hierarchy = await ProjectHierarchy.LoadAsync(await AltiumLibrary.OpenProjectAsync(Path.Combine(dir, "EDRONE-ESC01-STANDALONE.PrjPcb")));
        var netlist = ProjectNetlistBuilder.Build(hierarchy);
        var board = (Models.Pcb.PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Path.Combine(dir, "ESC01.PcbDoc"));

        Assert.Empty(Models.Project.PcbUpdate.Compare(hierarchy, netlist, board).Changes);

        // Its Supply Nets rules made again, as Altium made them: one per power net, each put first.
        var rules = board.Rules.Where(r => r.DefinedByLogicalDocument).ToList();
        foreach (var rule in rules)
            board.RemoveRule(rule);
        var update = Models.Project.PcbUpdate.Compare(hierarchy, netlist, board);
        update.Apply();
        Assert.Equal(rules.Select(r => r.Scope1Expression).Order(), board.Rules.Where(r => r.DefinedByLogicalDocument).Select(r => r.Scope1Expression).Order());
        Assert.Equal(rules.Select(r => (r.Name, r.Priority)).OrderBy(x => x.Priority), board.Rules.Where(r => r.DefinedByLogicalDocument).Select(r => (r.Name, r.Priority)).OrderBy(x => x.Priority));
        // Field for field, as Altium wrote them, but for the unique id and the name and priority its own order gives.
        static string Fields(Models.Pcb.PcbRule rule) => string.Join("|", rule.ToParameters()
            .Where(kv => kv.Key is not ("UNIQUEID" or "NAME" or "PRIORITY")).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));
        using var saved = new MemoryStream();
        new Serialization.Writers.PcbDocWriter().Write(board, saved);
        saved.Position = 0;
        var read = new Serialization.Readers.PcbDocReader().Read(saved);
        Assert.Equal(rules.Select(Fields).Order(), read.Rules.Where(r => r.DefinedByLogicalDocument).Select(Fields).Order());
    }
}
