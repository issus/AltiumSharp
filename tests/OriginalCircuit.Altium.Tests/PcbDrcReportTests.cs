using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="PcbDrcReport"/>: Altium's design rule check reports, and what they are about on the board.</summary>
public sealed class PcbDrcReportTests
{
    private static CoordPoint Mm(double x, double y) => new(Coord.FromMm(x), Coord.FromMm(y));

    // The board of PcbRouteTests with its origin at (2, 1) mm and a VIN track over C1.2, which is GND.
    private static (PcbDocument Board, PcbTrack Track) Shorted()
    {
        var board = PcbRouteTests.Board();
        board.SetBoardOutline(new CoordRect(Coord.Zero, Coord.Zero, Coord.FromMm(30), Coord.FromMm(15)));
        board.BoardParameters!["ORIGINX"] = "78.7402mil";
        board.BoardParameters["ORIGINY"] = "39.3701mil";
        if (board.BoardParametersOrdered is { } ordered)
        {
            ordered.RemoveAll(kv => kv.Key is "ORIGINX" or "ORIGINY");
            ordered.Add(new("ORIGINX", "78.7402mil"));
            ordered.Add(new("ORIGINY", "39.3701mil"));
        }
        board.Route(Mm(5.8, 8), "VIN").To(Mm(5.8, 2));
        return (board, board.Tracks.Cast<PcbTrack>().Single());
    }

    private const string Text = """
        Protel Design System Design Rule Check
        PCB File : C:\Boards\Demo.PcbDoc
        Date     : 01/02/2026
        Time     : 10:11:12

        Processing Rule : Clearance Constraint (Gap=0.254mm) (All),(All)
           Violation between Clearance Constraint: (Collision < 0.254mm) Between Pad C1-2(3.8mm,4mm) on Top Layer And Track (3.8mm,7mm)(3.8mm,1mm) on Top Layer 
        Rule Violations :1

        Processing Rule : Short-Circuit Constraint (Allowed=No) (All),(All)
           Violation between Short-Circuit Constraint: Between Pad C1-2(3.8mm,4mm) on Top Layer And Track (3.8mm,1mm)(3.8mm,7mm) on Top Layer Location : [X = 5.8mm][Y = 5mm]
        Rule Violations :1

        Processing Rule : Un-Routed Net Constraint ( (All) )
           Violation between Un-Routed Net Constraint: Net GND Between Pad C1-2(3.8mm,4mm) on Top Layer And Pad X9-2(99mm,4mm) on Multi-Layer 
        Rule Violations :1

        Processing Rule : Width Constraint (Min=0.3mm) (Max=1mm) (Preferred=0.3mm) (All)
           Violation between Width Constraint: Track (3.8mm,7mm)(3.8mm,1mm) on Top Layer Actual Width = 0.254mm, Target Width = 0.3mm
        Rule Violations :1

        Processing Rule : Matched Lengths(Delay Tolerance=2ps) (All)
           Violation between Matched Net Lengths: Between Net VIN And Net GND Delay:10ps is not within 2ps tolerance of Delay:20ps (10ps smaller)
        Rule Violations :1

        Violations Detected : 5
        Waived Violations : 0
        Time Elapsed        : 00:00:01
        """;

    [Fact]
    public void A_report_s_violations_are_found_on_the_board()
    {
        var (board, track) = Shorted();
        var report = PcbDrcReport.Parse(Text.Replace("\n", "\r\n"));

        Assert.Equal((@"C:\Boards\Demo.PcbDoc", false, 5), (report.BoardPath, report.StoppedAtLimit, report.Violations.Count));
        var result = report.Resolve(board);

        Assert.Equal(new[] { PcbCheckKind.Clearance, PcbCheckKind.Short, PcbCheckKind.Unrouted, PcbCheckKind.Width, PcbCheckKind.MatchedLength }, result.Findings.Select(f => f.Kind));
        var pad = board.FindPad("C1", "2");
        foreach (var f in result.Findings.Take(2)) Assert.True(ReferenceEquals(f.First, pad) && ReferenceEquals(f.Second, track), f.Message);
        Assert.Equal((Coord.Zero, 0.254, 1), (result.Findings[0].Actual, result.Findings[0].Required!.Value.ToMm(), result.Findings[0].Layer));
        Assert.Equal(("GND", pad), (result.Findings[2].Net, result.Findings[2].First));
        Assert.Same(track, result.Findings[3].First);
        Assert.Equal(("VIN", "GND"), (result.Findings[4].Net, result.Findings[4].OtherNet));
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void A_report_is_compared_with_a_check()
    {
        var (board, _) = Shorted();

        var compared = board.CheckCopper().CompareWith(PcbDrcReport.Parse(Text).Resolve(board));

        Assert.Contains(compared.Both, f => f.Kind == PcbCheckKind.Short);
        Assert.Contains(compared.OnlyFirst, f => f.Kind == PcbCheckKind.Unrouted && f.Net == "VIN");
        Assert.Equal(new[] { PcbCheckKind.Width, PcbCheckKind.MatchedLength }, compared.OnlySecond.Where(f => f.Kind != PcbCheckKind.Clearance).Select(f => f.Kind));
    }

    [Fact]
    public void A_report_cut_short_says_so()
    {
        var (board, _) = Shorted();
        var report = PcbDrcReport.Parse(Text + "\nERROR : More than 500 violations detected, DRC was stopped\n");

        Assert.Equal((true, 500), (report.StoppedAtLimit, report.Limit));
        Assert.Contains("stopped after 500", Assert.Single(report.Resolve(board).Notes));
    }

    [Fact]
    public void The_web_page_says_the_same_as_the_text()
    {
        var html = """
            <html><body><a href="file:///C:\Boards\Demo.PcbDoc" class="file">Demo.PcbDoc</a>
            <table><tr><th style="text-align : left" colspan="2" class="rule">Short-Circuit Constraint (Allowed=No) (All),(All)</th></tr>
            <tr><td class="column1"><a href="dxpprocess://PCB:Zoom?Location1.X=1mil"><acronym title="Zoom">Short-Circuit Constraint: Between Pad C1-2(3.8mm,4mm) on Top Layer And Track (3.8mm,7mm)(3.8mm,1mm) on Top Layer Location : [X = 5.8mm][Y = 5mm]</acronym></a></td></tr></table></body></html>
            """;
        var (board, track) = Shorted();
        var report = PcbDrcReport.Parse(html);

        Assert.Equal(@"C:\Boards\Demo.PcbDoc", report.BoardPath);
        var found = Assert.Single(report.Resolve(board).Findings);
        Assert.Equal((PcbCheckKind.Short, (object?)track), (found.Kind, found.Second));
        Assert.Throws<FormatException>(() => PcbDrcReport.Parse("something else"));
    }
}
