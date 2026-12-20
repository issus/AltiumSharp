using System.Reflection;
using OriginalCircuit.Altium.Serialization.Readers;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Blank PcbDocs with Altium Designer's own defaults, read from documents Altium Designer saved for File &gt; New &gt; PCB
/// (2 and 4 copper layers, and 6 with the layer stack set to JLCPCB's JLC06161H-3313 and its published thicknesses,
/// Dk and Df) and embedded in this assembly. Each was saved untouched; only its machine's values were then
/// replaced: <c>FILENAME</c> emptied, and <c>2DCONFIGFULLFILENAME</c> (the path of the user's view configuration file)
/// set to <c>(Not Saved)</c>, as Altium writes for the 3D one. Every other stream is Altium's, byte for byte; a
/// board made from one gets a fresh <c>UNIQUEID</c>, as each new document Altium makes does.
/// </summary>
internal static class PcbBlankDocuments
{
    /// <summary>The copper layer counts a blank exists for.</summary>
    internal static readonly int[] CopperLayerCounts = [2, 4, 6];

    /// <summary>A new document read from the blank for <paramref name="copperLayers"/>.</summary>
    internal static PcbDocument Create(int copperLayers)
    {
        if (Array.IndexOf(CopperLayerCounts, copperLayers) < 0)
            throw new ArgumentOutOfRangeException(nameof(copperLayers), copperLayers,
                $"A blank PcbDoc exists for {string.Join(", ", CopperLayerCounts[..^1])} or {CopperLayerCounts[^1]} copper layers.");
        var name = $"OriginalCircuit.Altium.Templates.Blank{copperLayers}L.PcbDoc";
        using var stream = typeof(PcbBlankDocuments).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded blank '{name}' is missing.");
        var document = new PcbDocReader().Read(stream);
        document.UniqueId = AltiumUniqueId.New();   // each new board is a document of its own
        return document;
    }
}
