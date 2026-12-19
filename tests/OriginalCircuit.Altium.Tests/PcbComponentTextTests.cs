using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// A board component's designator and comment are its designator and comment texts, and its pattern is its name.
/// </summary>
public sealed class PcbComponentTextTests
{
    private static string Board => Path.Combine(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..")),
        "TestData", "SPI Isolator.PcbDoc");

    [SkippableFact]
    public void ReadComponents_HaveTheirDesignatorCommentAndPattern()
    {
        Skip.IfNot(File.Exists(Board), "Test data not available");
        var board = new PcbDocReader().Read(File.OpenRead(Board));
        var r12 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "R12");

        Assert.Equal("33 Ohms", r12.Comment);
        Assert.Equal("YAGEO RES 0402_1005", r12.Pattern);
        Assert.Equal(r12.Name, r12.Pattern);
        Assert.All(board.Components.Cast<PcbComponent>(), c =>
        {
            Assert.False(string.IsNullOrEmpty(c.Designator));
            Assert.False(string.IsNullOrEmpty(c.Comment));
        });
    }

    [SkippableFact]
    public void SettingDesignatorAndComment_ChangesTheirTexts_AndIsSaved()
    {
        Skip.IfNot(File.Exists(Board), "Test data not available");
        var board = new PcbDocReader().Read(File.OpenRead(Board));
        var r12 = board.Components.Cast<PcbComponent>().Single(c => c.Designator == "R12");
        r12.Designator = "R112";
        r12.Comment = "47 Ohms";
        Assert.Equal("R112", r12.SourceDesignator);
        Assert.Equal("R112", r12.Children.OfType<PcbText>().Single(t => t.IsDesignator).Text);
        Assert.Equal("47 Ohms", r12.Children.OfType<PcbText>().Single(t => t.IsComment).Text);

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(board, ms);
        ms.Position = 0;
        var reread = new PcbDocReader().Read(ms);
        var copy = reread.Components.Cast<PcbComponent>().Single(c => c.Designator == "R112");
        Assert.Equal("47 Ohms", copy.Comment);
        Assert.Equal("R112", copy.SourceDesignator);
    }

    [Fact]
    public void AComponentWithoutTexts_KeepsItsOwnCommentAndDesignator()
    {
        var footprint = new PcbComponent { Name = "R0402" };
        footprint.Comment = "10k";
        footprint.Designator = "R1";
        Assert.Equal("10k", footprint.Comment);
        Assert.Equal("R1", footprint.Designator);
        Assert.Equal("R1", footprint.SourceDesignator);
        footprint.Pattern = "R0603";
        Assert.Equal("R0603", footprint.Name);
    }
}
