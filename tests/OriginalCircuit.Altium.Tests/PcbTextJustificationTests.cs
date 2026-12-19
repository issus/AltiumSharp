using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// <see cref="PcbText.Justification"/> is the text-box justification Altium stores, so it survives a save.
/// </summary>
public sealed class PcbTextJustificationTests
{
    [Theory]
    [InlineData(TextJustification.BottomLeft, PcbTextJustification.LeftBottom)]
    [InlineData(TextJustification.BottomCenter, PcbTextJustification.CenterBottom)]
    [InlineData(TextJustification.BottomRight, PcbTextJustification.RightBottom)]
    [InlineData(TextJustification.MiddleLeft, PcbTextJustification.LeftCenter)]
    [InlineData(TextJustification.MiddleCenter, PcbTextJustification.CenterCenter)]
    [InlineData(TextJustification.MiddleRight, PcbTextJustification.RightCenter)]
    [InlineData(TextJustification.TopLeft, PcbTextJustification.LeftTop)]
    [InlineData(TextJustification.TopCenter, PcbTextJustification.CenterTop)]
    [InlineData(TextJustification.TopRight, PcbTextJustification.RightTop)]
    public void Justification_IsTheStoredTextBoxJustification_AndRoundTrips(TextJustification justification, PcbTextJustification stored)
    {
        var text = PcbText.Create("REV A").At(Coord.FromMm(1), Coord.FromMm(1)).Justify(justification).Build();
        Assert.Equal(stored, text.InvertedRectJustification);

        var doc = AltiumLibrary.CreateBlankPcbDoc();
        doc.AddText(text);
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(doc, ms);
        ms.Position = 0;
        var read = (PcbText)new PcbDocReader().Read(ms).Texts.Single();

        Assert.Equal(justification, read.Justification);
        Assert.Equal(stored, read.InvertedRectJustification);
    }

    [Fact]
    public void ManualJustification_ReadsAsBottomLeft()
    {
        var text = new PcbText { InvertedRectJustification = PcbTextJustification.Manual };
        Assert.Equal(TextJustification.BottomLeft, text.Justification);
    }
}
