// ============================================================================
// Example: Updating a board from its schematics (Altium's ECO)
// ============================================================================
//
// Altium moves a design from its sheets to its board with Design » Update PCB
// Document: it compares the two, lists the differences as an Engineering Change
// Order, and makes them. PcbUpdate does the same.
//
// WHAT IT SHOWS
// ─────────────
//   With no arguments, on the MAX5719 breakout in TestData:
//   * Placing a 100nF capacitor (a symbol linked to footprint CAP 0603_1608) on the
//     DAC sheet, between the 5VDAC and GND power ports.
//   * Comparing the board with the sheets: "Add C21", "Add C21 to class DAC".
//   * Applying the changes: the footprint comes from a PcbLib, the part goes
//     beside the board with its pads on 5VDAC and GND and the fields Altium sets.
//
//   With a project, the changes its board needs; with --apply and a footprint
//   folder, makes them and saves the board as <name>.updated.PcbDoc (your board
//   is not changed).
//
// RUNNING
// ───────
//   dotnet run --project examples/UpdateBoardFromSchematic
//   dotnet run --project examples/UpdateBoardFromSchematic -- "C:\path\to\Board.PrjPcb"
//   dotnet run --project examples/UpdateBoardFromSchematic -- "C:\path\to\Board.PrjPcb" "C:\Libraries\Footprints" --apply
//
// ============================================================================

using OriginalCircuit.Altium;
using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

if (args.Length > 0)
{
    await UpdateProject(args[0], args.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)), args.Contains("--apply"));
    return;
}

var testData = FindRepoTestDataDir();
if (testData is null || !File.Exists(Path.Combine(testData, "DAC.SchDoc")))
{
    Console.WriteLine("No project given and the bundled TestData was not found.");
    return;
}

// ── 1. A copy of the sample project to work on ──────────────────────────────
var work = Path.Combine(Path.GetTempPath(), "AltiumUpdateBoardExample");
Directory.CreateDirectory(work);
foreach (var file in new[] { "Overview.SchDoc", "DAC.SchDoc", "Power Supply.SchDoc", "Level Shifter.SchDoc", "MAX5719 Breakout.PcbDoc" })
    File.Copy(Path.Combine(testData, file), Path.Combine(work, file), overwrite: true);
// TestData has no project file. The board names the channels of the repeated
// Level Shifter sheet by their logical designators ($Component), so the project must too.
var projectPath = Path.Combine(work, "Board.PrjPcb");
File.WriteAllText(projectPath,
    "[Design]\r\nVersion=1.0\r\nHierarchyMode=0\r\nChannelDesignatorFormatString=$Component\r\n\r\n" +
    "[Document1]\r\nDocumentPath=Overview.SchDoc\r\n\r\n[Document2]\r\nDocumentPath=DAC.SchDoc\r\n\r\n" +
    "[Document3]\r\nDocumentPath=Power Supply.SchDoc\r\n\r\n[Document4]\r\nDocumentPath=Level Shifter.SchDoc\r\n\r\n" +
    "[Document5]\r\nDocumentPath=MAX5719 Breakout.PcbDoc\r\n");

// ── 2. A capacitor symbol that names its footprint ───────────────────────────
// Pin 1 ends 100 mil above the origin, pin 2 100 mil below.
var capacitor = new SchComponent { Name = "Capacitor", Description = "Ceramic capacitor", DesignatorPrefix = "C", Comment = "100nF" };
capacitor.AddRectangle(new SchRectangle { Corner1 = Mils(-60, -20), Corner2 = Mils(60, 20) });
capacitor.AddPin(SchPin.Create("1").At(Coord.Zero, Coord.FromMils(20)).Length(Coord.FromMils(80)).Orient(PinOrientation.Up).Build());
capacitor.AddPin(SchPin.Create("2").At(Coord.Zero, Coord.FromMils(-20)).Length(Coord.FromMils(80)).Orient(PinOrientation.Down).Build());
capacitor.AddFootprint("CAP 0603_1608");
capacitor.AddParameter(new SchParameter { Name = "Value", Value = "100nF" });

// ── 3. Place it on the DAC sheet, between 5VDAC and GND ──────────────────────
var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Path.Combine(work, "DAC.SchDoc"));
sheet.PlaceComponent(capacitor, Mils(1000, 1000), new SchPlacementOptions { Designator = "C21", SourceLibraryName = "Capacitors.SchLib" });
sheet.AddPrimitive(SchPowerObject.Create("5VDAC").At(Coord.FromMils(1000), Coord.FromMils(1100)).Style(PowerPortStyle.Bar).Build());
sheet.AddPrimitive(SchPowerObject.Create("GND").At(Coord.FromMils(1000), Coord.FromMils(900))
    .Style(PowerPortStyle.PowerGround).Rotation(270).Build());
await sheet.SaveAsync(Path.Combine(work, "DAC.SchDoc"));
Console.WriteLine("Placed C21 on DAC.SchDoc, between 5VDAC and GND.");

// ── 4. Compare the board with the sheets, then update it ─────────────────────
var project = await AltiumLibrary.OpenProjectAsync(projectPath);
var hierarchy = await ProjectHierarchy.LoadAsync(project);
var netlist = ProjectNetlistBuilder.Build(hierarchy);
var board = (PcbDocument)await project.OpenPcbAsync(project.PcbDocuments.First());

var update = PcbUpdate.Compare(hierarchy, netlist, board);
Console.WriteLine($"\n{update.Changes.Count} changes:");
foreach (var change in update.Changes)
    Console.WriteLine($"  {change}");

var footprints = new PcbFootprintFinder().AddFile(Path.Combine(testData, "PCB - CAPACITOR - MLCC - CAP 0603_1608.PcbLib"));
update.Apply(new PcbUpdateOptions { FindFootprint = footprints.Find });
var boardPath = Path.Combine(work, "MAX5719 Breakout.PcbDoc");
await board.SaveAsync(boardPath);

// ── 5. What the board got ────────────────────────────────────────────────────
var c21 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "C21");
Console.WriteLine($"\nC21 on the board: footprint {c21.Name}, comment {c21.Comment}, at ({c21.X.ToMm():F2}, {c21.Y.ToMm():F2}) mm");
Console.WriteLine($"  from {c21.SourceHierarchicalPath} ({c21.SourceUniqueId}), library {c21.SourceComponentLibrary}");
foreach (var pad in c21.Pads.Cast<PcbPad>())
    Console.WriteLine($"  pad {pad.Designator}: {board.GetNetName(pad.NetIndex)}");
foreach (var parameter in board.GetComponentParameters(c21))
    Console.WriteLine($"  parameter {parameter.Name} = {parameter.Value}");
Console.WriteLine($"\nChanges left: {PcbUpdate.Compare(hierarchy, netlist, board).Changes.Count}");
Console.WriteLine($"Saved {boardPath}");

static CoordPoint Mils(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

// Lists the changes a project's board needs; with apply, makes them and saves a copy of the board.
static async Task UpdateProject(string projectPath, string? footprintFolder, bool apply)
{
    var project = await AltiumLibrary.OpenProjectAsync(projectPath);
    var hierarchy = await ProjectHierarchy.LoadAsync(project);
    var netlist = ProjectNetlistBuilder.Build(hierarchy);
    var document = project.PcbDocuments.FirstOrDefault();
    if (document is null)
    {
        Console.WriteLine("The project has no board.");
        return;
    }
    var board = (PcbDocument)await project.OpenPcbAsync(document);

    var update = PcbUpdate.Compare(hierarchy, netlist, board);
    Console.WriteLine($"{update.Changes.Count} changes ({hierarchy.Components.Count} parts, designator format {hierarchy.DesignatorFormat}):");
    foreach (var group in update.Changes.GroupBy(c => c.Kind))
    {
        Console.WriteLine($"  {group.Key}: {group.Count()}");
        foreach (var change in group.Take(10))
            Console.WriteLine($"    {change}");
    }
    if (!apply)
        return;

    var finder = new PcbFootprintFinder();
    if (footprintFolder is not null)
        finder.AddFolder(footprintFolder);
    update.Apply(new PcbUpdateOptions { FindFootprint = finder.Find });
    foreach (var change in update.Changes.Where(c => !c.IsApplied && c.Error is not null))
        Console.WriteLine($"  not done: {change}: {change.Error}");
    var output = Path.ChangeExtension(project.ResolveDocumentPath(document) ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, document.FileName ?? "Board.PcbDoc"), ".updated.PcbDoc");
    await board.SaveAsync(output);
    Console.WriteLine($"Saved {output}");
}

static string? FindRepoTestDataDir()
{
    foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "TestData");
            if (Directory.Exists(candidate)) return candidate;
        }
    return null;
}
