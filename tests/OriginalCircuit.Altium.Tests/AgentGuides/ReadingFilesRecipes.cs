using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/reading-files.md.</summary>
public sealed class ReadingFilesRecipes : AgentGuideTest
{
    [Fact]
    public async Task Open_a_file_from_a_path_or_a_stream()
    {
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("SPI Isolator.SchDoc"));

        await using var stream = File.OpenRead(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(stream);

        var bytes = await File.ReadAllBytesAsync(Sample("SPI Isolator.PcbDoc"));
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(new MemoryStream(bytes));

        using var symbolStream = File.OpenRead(Sample("SCH - RF - MIXER - AD ADL5801.SchLib"));
        SchLibrary symbols = new SchLibReader().Read(symbolStream);

        Assert.Equal(50, sheet.Components.Count);
        Assert.Single(footprints.Components);
        Assert.NotEmpty(board.Components);
        Assert.Equal("AD ADL5801", symbols.Components[0].Name);
        Assert.True(stream.CanRead);   // left open
    }

    [Fact]
    public async Task List_symbols_pins_and_graphics_of_a_schematic_library()
    {
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("SCH - MCU - STM32 - ST MICROELECTRONICS STM32U535CBUX UFQFPN48.SchLib"));

        foreach (var symbol in symbols.Components.Cast<SchComponent>())
            Console.WriteLine($"{symbol.Name}: {symbol.PartCount} part(s), {symbol.Pins.Count} pins, designator {symbol.Designator}, comment {symbol.Comment}");

        var first = (SchComponent)symbols.Components[0];
        Assert.Equal(2, first.PartCount);
        Assert.Equal("IC?", first.Designator);

        {
            var symbol = (SchComponent)symbols.Components[0];
            foreach (var pin in symbol.Pins.Cast<SchPin>().OrderBy(p => p.OwnerPartId))
                Console.WriteLine($"part {pin.OwnerPartId}: pin {pin.Designator} {pin.Name} {pin.ElectricalType}{(pin.IsHidden ? " (hidden)" : "")}");

            Console.WriteLine($"{symbol.Rectangles.Count} rectangles, {symbol.Lines.Count} lines, {symbol.Polylines.Count} polylines, {symbol.Arcs.Count} arcs, {symbol.Labels.Count} labels");
            foreach (var body in symbol.Rectangles.Cast<SchRectangle>())
                Console.WriteLine($"part {body.OwnerPartId} body from ({body.Corner1.X.ToMm()}, {body.Corner1.Y.ToMm()}) to ({body.Corner2.X.ToMm()}, {body.Corner2.Y.ToMm()}) mm");

            Assert.Equal(48, symbol.Pins.Count);
            Assert.Equal(new[] { 1, 2 }, symbol.Pins.Cast<SchPin>().Select(p => p.OwnerPartId).Distinct().Order());
            Assert.Contains(symbol.Pins.Cast<SchPin>(), p => p.Name == "VDD");
            Assert.NotEmpty(symbol.Rectangles);
            Assert.All(symbol.Rectangles.Cast<SchRectangle>(), r => Assert.InRange(r.OwnerPartId, 1, 2));
        }
    }

    [Fact]
    public async Task List_footprints_pads_and_other_primitives_of_a_pcb_library()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));

        foreach (var footprint in footprints.Components.Cast<PcbComponent>())
            Console.WriteLine($"{footprint.Name}: {footprint.Pads.Count} pads, height {footprint.Height.ToMm():F2} mm, {footprint.Description}");

        var qfn = (PcbComponent)footprints.Components[0];
        foreach (var pad in qfn.Pads.Cast<PcbPad>())
            Console.WriteLine($"pad {pad.Designator} at ({pad.Location.X.ToMm():F3}, {pad.Location.Y.ToMm():F3}) mm, " +
                $"{pad.SizeTop.X.ToMm():F3} x {pad.SizeTop.Y.ToMm():F3} mm {pad.ShapeTop}, layer {pad.Layer}, hole {pad.HoleSize.ToMm():F2} mm");

        var silkscreen = qfn.Tracks.Cast<PcbTrack>().Where(t => t.Layer == 33).ToList();
        Console.WriteLine($"{silkscreen.Count} top overlay tracks, {qfn.Arcs.Count} arcs, {qfn.Regions.Count} regions, {qfn.ComponentBodies.Count} 3D bodies");
        Console.WriteLine($"extent {qfn.Bounds.Width.ToMm():F2} x {qfn.Bounds.Height.ToMm():F2} mm");

        Assert.Equal("PSEMI QFN-24 4x4", qfn.Name);
        Assert.Equal(25, qfn.Pads.Count);                       // 24 leads and the thermal pad
        Assert.All(qfn.Pads.Cast<PcbPad>(), p => Assert.Equal(1, p.Layer));
        Assert.Equal(0.8, qfn.Height.ToMm(), 2);
        Assert.NotEmpty(silkscreen);
        Assert.Single(qfn.ComponentBodies);
        Assert.InRange(qfn.Bounds.Width.ToMm(), 4, 6);
    }

    [Fact]
    public async Task Find_a_symbol_or_footprint_by_name()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("SCH - RF - MIXER - AD ADL5801.SchLib"));

        var byName = footprints["PSEMI QFN-24 4x4"];            // null when absent
        bool hasMixer = symbols.Contains("AD ADL5801");

        Assert.NotNull(byName);
        Assert.True(hasMixer);
        Assert.NotNull(footprints["psemi qfn-24 4X4"]);
        Assert.Null(footprints["SOIC-8"]);
    }

    [Fact]
    public async Task List_find_and_read_the_parts_on_a_sheet()
    {
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("SPI Isolator.SchDoc"));

        foreach (var part in sheet.Components.Cast<SchComponent>())
            Console.WriteLine($"{part.Designator}: {part.LibReference} \"{part.GetResolvedComment(sheet)}\" part {part.CurrentPartId} of {part.PartCount}");

        var r1 = sheet.Components.Cast<SchComponent>().First(c => c.Designator == "R1");
        var capacitors = sheet.Components.Cast<SchComponent>().Where(c => c.Designator?.StartsWith('C') == true).ToList();

        Assert.Equal("Resistor", r1.LibReference);
        Assert.Equal(16, capacitors.Count);

        foreach (var parameter in r1.Parameters)
            Console.WriteLine($"{parameter.Name} = {parameter.Value}");

        string? partNumber = r1.GetParameterValue("Part Number");      // null when absent
        string? resistance = r1.GetResolvedParameterValue("Resistance", sheet);
        string? title = sheet.Parameters.FirstOrDefault(p => p.Name == "Title")?.Value;

        Assert.False(string.IsNullOrEmpty(partNumber));
        Assert.Equal("1 kOhms", resistance);
        Assert.Equal("*", title);
        Assert.Contains(r1.Parameters, p => p.Name == "Designator" && p.Value == "R1");

        Console.WriteLine(r1.Comment);                        // "=Resistance": as typed
        Console.WriteLine(r1.GetResolvedComment(sheet));      // "1 kOhms": as shown

        Assert.Equal("=Resistance", r1.Comment);
        Assert.Equal("1 kOhms", r1.GetResolvedComment(sheet));

        foreach (var link in r1.Implementations)
            Console.WriteLine($"{link.ModelType} {link.ModelName}{(link.IsCurrent ? " (current)" : "")}");

        var footprintName = r1.Implementations.FirstOrDefault(i => i.ModelType == "PCBLIB" && i.IsCurrent)?.ModelName;
        var library = r1.Implementations.OfType<SchImplementation>().First(i => i.ModelType == "PCBLIB").DataFileLocations.FirstOrDefault();

        Assert.Equal("YAGEO RES 0402_1005", footprintName);
        Assert.True(library is null || library.EndsWith(".PcbLib", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Read_wires_net_labels_power_ports_ports_and_sheet_symbols()
    {
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("Overview.SchDoc"));

        Console.WriteLine($"{sheet.Wires.Count} wires, {sheet.Junctions.Count} junctions, {sheet.Buses.Count} buses");
        foreach (var label in sheet.NetLabels)
            Console.WriteLine($"net label {label.Text}");
        foreach (var power in sheet.PowerObjects)
            Console.WriteLine($"power port {power.Text}");
        foreach (var port in sheet.Ports)
            Console.WriteLine($"port {port.Name}");
        foreach (var sheetSymbol in sheet.SheetSymbols)
            Console.WriteLine($"sheet symbol {sheetSymbol.SheetName} uses {sheetSymbol.FileName}, entries {string.Join(", ", sheetSymbol.Entries.Select(e => e.Name))}");

        Assert.NotEmpty(sheet.Wires);
        Assert.Equal(8, sheet.NetLabels.Count);
        Assert.Contains(sheet.PowerObjects, p => p.Text == "GND");
        Assert.Equal(new[] { "DAC.SchDoc", "Level Shifter.SchDoc", "Level Shifter.SchDoc", "Power Supply.SchDoc" },
            sheet.SheetSymbols.Select(s => s.FileName).Order());
        Assert.Contains(sheet.SheetSymbols, s => s.SheetName == "DAC" && s.Entries.Count > 0);

        var dac = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("DAC.SchDoc"));
        Assert.Equal(5, dac.Ports.Count);
    }

    [Fact]
    public async Task Read_a_boards_components_and_pads()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        foreach (var component in board.Components.Cast<PcbComponent>())
        {
            var designator = component.Children.OfType<PcbText>().FirstOrDefault(t => t.IsDesignator)?.Text ?? component.SourceDesignator;
            Console.WriteLine($"{designator}: {component.Name} at ({component.X.ToMm():F2}, {component.Y.ToMm():F2}) mm, {component.Rotation} deg, layer {component.Layer}, {component.Pads.Count} pads");
        }

        var designators = board.Components.Cast<PcbComponent>()
            .Select(c => c.Children.OfType<PcbText>().FirstOrDefault(t => t.IsDesignator)?.Text ?? c.SourceDesignator).ToList();
        Assert.Contains("R12", designators);
        Assert.Contains("IC1", designators);
        Assert.Contains(board.Components, c => c.Name == "YAGEO RES 0402_1005");   // the footprint, not the designator

        var isolator = board.Components.Cast<PcbComponent>().First(c => c.SourceDesignator == "IC1");
        foreach (var pad in isolator.Pads.Cast<PcbPad>())
            Console.WriteLine($"{pad.Designator}: {(pad.NetIndex < board.Nets.Count ? board.Nets[pad.NetIndex].Name : "no net")}");

        Assert.Equal(16, isolator.Pads.Count);
        Assert.Contains(isolator.Pads.Cast<PcbPad>(), p => p.NetIndex < board.Nets.Count && board.Nets[p.NetIndex].Name.Contains("GND"));
    }
}
