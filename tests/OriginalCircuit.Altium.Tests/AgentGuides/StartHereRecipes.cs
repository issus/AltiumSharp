using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/start-here.md.</summary>
public sealed class StartHereRecipes : AgentGuideTest
{
    [Fact]
    public async Task Open_cast_and_save_each_kind_of_file()
    {
        File.Copy(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"), Output("Footprints.PcbLib"));

        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        var sheet = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Sample("SPI Isolator.SchDoc"));
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("SCH - RF - MIXER - AD ADL5801.SchLib"));

        Assert.NotEmpty(board.Components);
        Assert.NotEmpty(sheet.Components);
        Assert.NotEmpty(footprints.Components);
        Assert.NotEmpty(symbols.Components);

        await board.SaveAsync(Output("Board-edited.PcbDoc"));
        await symbols.SaveAsync(Output("Symbols-edited.SchLib"));

        var again = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Output("Board-edited.PcbDoc"));
        Assert.Equal(board.Components.Count, again.Components.Count);
        Assert.True(File.Exists(Output("Symbols-edited.SchLib")));
    }

    [Fact]
    public void Lengths_are_coords()
    {
        Coord width = Coord.FromMm(1.6);
        Coord pitch = Coord.FromMils(50);
        double inMm = width.ToMm();               // 1.6
        double inMils = pitch.ToMils();           // 50
        int raw = pitch.ToRaw();                  // 500000
        var at = new CoordPoint(Coord.FromMm(10), Coord.FromMm(5));

        Assert.Equal(1.6, inMm, 3);
        Assert.Equal(50, inMils, 3);
        Assert.Equal(500000, raw);
        Assert.Equal(10, at.X.ToMm(), 3);
    }

    [Fact]
    public async Task Problems_in_files_are_diagnostics_or_exceptions()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        foreach (var diagnostic in board.Diagnostics)
            Console.WriteLine($"{diagnostic.Severity}: {diagnostic.Message}");

        Assert.DoesNotContain(board.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        await File.WriteAllTextAsync(Output("NotAnAltiumFile.PcbDoc"), "This is not a compound file.");
        try
        {
            await AltiumLibrary.OpenPcbDocAsync(Output("NotAnAltiumFile.PcbDoc"));
        }
        catch (AltiumFileException ex)
        {
            Console.WriteLine($"Cannot read it: {ex.Message}");
        }

        await Assert.ThrowsAnyAsync<AltiumFileException>(async () => await AltiumLibrary.OpenPcbDocAsync(Output("NotAnAltiumFile.PcbDoc")));
    }
}
