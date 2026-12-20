using System.Xml.Linq;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Altium.Rendering.Svg;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Tests;

/// <summary>A part's <c>.Designator</c> and <c>.Comment</c> texts show its designator and comment, in the model and when drawn.</summary>
public sealed class PcbSpecialStringTests
{
    // C1 placed with a footprint that labels itself ".Designator" and ".Comment" on the top overlay, in a TrueType
    // font so the SVG holds the words.
    private static (PcbDocument Board, PcbComponent Part) Board()
    {
        var board = AltiumLibrary.CreateBlankPcbDoc();
        var footprint = PcbRouteTests.Chip();
        foreach (var (text, y) in new[] { (".Designator", 1.5), (".Comment", -1.5) })
            footprint.AddText(new PcbText { Text = text, Layer = 33, Location = new CoordPoint(Coord.Zero, Coord.FromMm(y)), Height = Coord.FromMm(1), IsTrueType = true, TextKind = PcbTextKind.TrueType });
        board.PlaceFootprint(footprint, "C1", new CoordPoint(Coord.FromMm(10), Coord.FromMm(10)), comment: "100nF");
        return (board, (PcbComponent)board.Components.Single());
    }

    [Fact]
    public void A_footprint_s_special_strings_show_the_part_s_designator_and_comment()
    {
        var (board, part) = Board();

        var index = board.Components.ToList().IndexOf(part);   // a placed part's texts are the board's, by component index
        var shown = board.Texts.Cast<PcbText>().Where(t => t.ComponentIndex == index && !t.IsDesignator && !t.IsComment).Select(t => t.ShownTextOn(part)).ToList();

        Assert.Equal(new[] { "C1", "100nF" }, shown);
        Assert.Equal(".Designator", new PcbText { Text = ".Designator" }.ShownTextOn(null));
    }

    [Fact]
    public async Task The_board_drawing_shows_the_part_s_designator_not_the_special_string()
    {
        var (board, _) = Board();

        using var ms = new MemoryStream();
        await new SvgRenderer().RenderAsync(board, ms, new RenderOptions { Width = 400, Height = 300 });
        ms.Position = 0;
        var words = XDocument.Load(ms).Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToList();

        Assert.Contains("100nF", words);
        Assert.DoesNotContain(".Designator", words);
        Assert.DoesNotContain(".Comment", words);
    }
}
