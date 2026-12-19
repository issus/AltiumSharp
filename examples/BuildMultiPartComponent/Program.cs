// ============================================================================
// Example: Building a multi-part schematic component
// ============================================================================
//
// A multi-part (multi-unit) component is one physical package drawn as several
// independent symbols — e.g. a dual gate placed as part A and part B. The package
// is one SchComponent with PartCount > 1; each child primitive is tagged with an
// OwnerPartId that says which part it belongs to.
//
// WHAT IT SHOWS
// ─────────────
//   * SchComponent.PartCount = 2 for a two-part package.
//   * Setting OwnerPartId on each pin and body so it renders only on its part.
//   * Saving the symbol library and reading it back to confirm the part split.
//   * Placing the package's parts on a schematic sheet: one PlaceComponent call
//     per part, each with its PartId and the same designator.
//
// RUNNING
// ───────
//   dotnet run --project examples/BuildMultiPartComponent
//
// ============================================================================

using OriginalCircuit.Altium;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using PinElectricalType = OriginalCircuit.Altium.Models.Sch.PinElectricalType;
using OriginalCircuit.Eda.Primitives;

var outDir = Path.Combine(Path.GetTempPath(), "AltiumMultiPartExample");
Directory.CreateDirectory(outDir);

// A dual 2-input gate: two identical parts (A and B) plus shared power pins.
var gate = new SchComponent
{
    Name = "DUAL_GATE",
    Description = "Dual 2-input gate (2 parts)",
    DesignatorPrefix = "U",
    PartCount = 2
};

for (var part = 1; part <= 2; part++)
{
    // Body rectangle belongs to this part only.
    gate.AddRectangle(new SchRectangle
    {
        Corner1 = new CoordPoint(Coord.FromMm(-5.08), Coord.FromMm(-5.08)),
        Corner2 = new CoordPoint(Coord.FromMm(5.08), Coord.FromMm(5.08)),
        Color = 128,
        OwnerPartId = part
    });

    // Part 1 uses pins 1/2/3, part 2 uses 4/5/6.
    var baseDes = (part - 1) * 3;
    AddPin(gate, $"{baseDes + 1}", "A", -5.08, 2.54, PinOrientation.Left, PinElectricalType.Input, part);
    AddPin(gate, $"{baseDes + 2}", "B", -5.08, -2.54, PinOrientation.Left, PinElectricalType.Input, part);
    AddPin(gate, $"{baseDes + 3}", "Y", 5.08, 0.0, PinOrientation.Right, PinElectricalType.Output, part);
}

// Shared power pins — conventionally drawn on part 1.
AddPin(gate, "14", "VCC", 0.0, 5.08, PinOrientation.Up, PinElectricalType.Power, 1);
AddPin(gate, "7", "GND", 0.0, -5.08, PinOrientation.Down, PinElectricalType.Power, 1);

var lib = new SchLibrary();
lib.Add(gate);

Console.WriteLine($"Built {gate.Name}: PartCount = {gate.PartCount}");
PrintParts("In memory", gate);

// Save and read back to confirm the per-part assignment survives a round-trip.
var path = Path.Combine(outDir, "MultiPart.SchLib");
await lib.SaveAsync(path);

var loaded = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(path);
var reloaded = (SchComponent)loaded.Components.First();
PrintParts($"Reloaded from {Path.GetFileName(path)} (PartCount = {reloaded.PartCount})", reloaded);

// ── Placing the parts on a sheet ────────────────────────────────────────────
//
// On a sheet, every placed part is its own component: a copy of the whole symbol
// that shows only one part (its CurrentPartId). Altium ties the parts of one
// package together by their shared designator, so place each part with the same
// Designator and its own PartId. Shared pins drawn on part 1 (VCC, GND here)
// appear only where part 1 is placed.

var sheet = new SchDocument();
var partA = sheet.PlaceComponent(reloaded, Mils(1000, 1000), new SchPlacementOptions
{
    PartId = 1,
    Designator = "U1",
    SourceLibraryName = Path.GetFileName(path),
});
var partB = sheet.PlaceComponent(reloaded, Mils(2000, 1000), new SchPlacementOptions
{
    PartId = 2,
    Designator = "U1",
    SourceLibraryName = Path.GetFileName(path),
    IsMirrored = true,       // each part can be turned and mirrored on its own
});

var sheetPath = Path.Combine(outDir, "MultiPart.SchDoc");
await sheet.SaveAsync(sheetPath);

var placedSheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(sheetPath);
Console.WriteLine($"\nPlaced on {Path.GetFileName(sheetPath)}:");
foreach (var placed in placedSheet.Components.Cast<SchComponent>())
{
    var shown = placed.Pins.Cast<SchPin>().Where(p => p.OwnerPartId == placed.CurrentPartId);
    Console.WriteLine($"  {placed.Designator} part {placed.CurrentPartId} of {placed.PartCount} at " +
                      $"({placed.Location.X.ToMils():0}, {placed.Location.Y.ToMils():0}) mil" +
                      $"{(placed.IsMirrored ? ", mirrored" : "")}: " +
                      string.Join(", ", shown.Select(p => $"{p.Designator}:{p.Name}")));
}

// ── Helpers ─────────────────────────────────────────────────────────────────

static CoordPoint Mils(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

// A pin's location is where it meets the body; it runs its length in its orientation, away from the body,
// and wires connect at that far end.
static void AddPin(SchComponent comp, string designator, string name,
                   double xMm, double yMm, PinOrientation orient, PinElectricalType type, int part)
{
    var pin = SchPin.Create(designator)
        .WithName(name)
        .At(Coord.FromMm(xMm), Coord.FromMm(yMm))
        .Length(Coord.FromMm(2.54))
        .Orient(orient)
        .Electrical(type)
        .Build();
    pin.OwnerPartId = part;   // tag the pin with its part (the builder doesn't set this)
    comp.AddPin(pin);
}

static void PrintParts(string heading, SchComponent comp)
{
    Console.WriteLine($"\n{heading}:");
    foreach (var group in comp.Pins.GroupBy(p => ((SchPin)p).OwnerPartId).OrderBy(g => g.Key))
        Console.WriteLine($"  Part {group.Key}: {group.Count()} pins " +
                          $"({string.Join(", ", group.Select(p => $"{p.Designator}:{p.Name}"))})");
}
