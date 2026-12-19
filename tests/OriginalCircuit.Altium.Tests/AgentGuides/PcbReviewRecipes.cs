using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/pcb-review.md.</summary>
public sealed class PcbReviewRecipes : AgentGuideTest
{
    private static async Task<PcbDocument> OpenBoard(string name) =>
        (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample(name));

    [Fact]
    public async Task Open_a_board_and_count_what_is_on_it()
    {
        var board = (PcbDocument)await AltiumLibrary.OpenPcbDocAsync(Sample("SPI Isolator.PcbDoc"));
        Console.WriteLine($"{board.Components.Count} components, {board.Nets.Count} nets, {board.Pads.Count} pads, " +
            $"{board.Tracks.Count} tracks, {board.Vias.Count} vias, {board.Polygons.Count} polygons, {board.Rules.Count} rules");

        Assert.Equal(50, board.Components.Count);
        Assert.Equal(25, board.Nets.Count);
        Assert.Equal(154, board.Vias.Count);
        Assert.Equal(41, board.Rules.Count);
    }

    [Fact]
    public async Task Board_outline_size_and_area()
    {
        var board = await OpenBoard("SPI Isolator.PcbDoc");

        var outline = board.GetBoardOutline();                // closed polygon; arc edges come as points
        var box = CoordRect.Union(outline.Select(p => new CoordRect(p, p)));
        Console.WriteLine($"Board: {box.Width.ToMm():F2} x {box.Height.ToMm():F2} mm, {outline.Count} outline points");

        double area = 0;                                      // shoelace formula, in mm²
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
            area += (outline[j].X.ToMm() + outline[i].X.ToMm()) * (outline[j].Y.ToMm() - outline[i].Y.ToMm());
        Console.WriteLine($"Area: {Math.Abs(area / 2):F1} mm²");

        Assert.Equal(45.0, box.Width.ToMm(), 2);
        Assert.Equal(37.5, box.Height.ToMm(), 2);
        // Rounded corners make the area a little under the full rectangle.
        Assert.InRange(Math.Abs(area / 2), 45.0 * 37.5 - 20, 45.0 * 37.5);
    }

    [Fact]
    public async Task Layer_stackup()
    {
        var board = await OpenBoard("MAX5719 Breakout.PcbDoc");

        var stackup = board.GetStackup();
        if (stackup is null)
            Console.WriteLine("No stack-up in the file");
        else
        {
            foreach (var layer in stackup.Layers)
                Console.WriteLine($"{layer.Name,-16} {layer.Kind,-11} {layer.ThicknessMm * 1000,8:F1} µm  {layer.Material}");
            Console.WriteLine($"{stackup.CopperLayers.Count()} copper layers, {stackup.TotalThicknessMm:F3} mm thick");
        }

        Assert.NotNull(stackup);
        Assert.Equal(4, stackup.CopperLayers.Count());
        Assert.Equal(1.61, stackup.TotalThicknessMm, 2);
        Assert.Equal(new int?[] { 1, 2, 3, 32 }, stackup.CopperLayers.Select(l => l.Layer));
        Assert.Equal(35.6, stackup.ForLayer(1)!.ThicknessMm * 1000, 1);
        Assert.Contains(stackup.Layers, l => l.Kind == PcbStackupLayerKind.Dielectric && l.Material == "FR-4");
    }

    [Fact]
    public async Task Component_list_with_side_position_and_rotation()
    {
        var board = await OpenBoard("SPI Isolator.PcbDoc");

        var origin = new CoordPoint(
            Coord.Parse(board.BoardParameters?.GetValueOrDefault("ORIGINX") ?? "0mil"),
            Coord.Parse(board.BoardParameters?.GetValueOrDefault("ORIGINY") ?? "0mil"));
        var placements = board.Components.Cast<PcbComponent>()
            .Select(part => (
                Designator: part.SourceDesignator,
                Footprint: part.Name,
                Side: part.Layer == 32 ? "Bottom" : "Top",
                X: (part.X - origin.X).ToMm(),
                Y: (part.Y - origin.Y).ToMm(),
                part.Rotation,
                Comment: part.Children.OfType<PcbText>().FirstOrDefault(t => t.IsComment)?.Text))
            .OrderBy(p => p.Designator)
            .ToList();
        foreach (var p in placements)
            Console.WriteLine($"{p.Designator,-6} {p.Footprint,-28} {p.Side,-6} X={p.X:F3} Y={p.Y:F3} mm {p.Rotation,4:F0}°  {p.Comment}");

        Assert.Equal(50, placements.Count);
        var r12 = Assert.Single(placements, p => p.Designator == "R12");
        Assert.Equal("YAGEO RES 0402_1005", r12.Footprint);
        Assert.Equal("Top", r12.Side);
        Assert.Equal("33 Ohms", r12.Comment);
        Assert.Equal(180, r12.Rotation);
        // Measured from the board origin, every part lies on the 45 x 37.5 mm board.
        Assert.All(placements, p => Assert.InRange(p.X, 0, 45));
        Assert.All(placements, p => Assert.InRange(p.Y, 0, 37.5));
    }

    [Fact]
    public async Task Pads_and_copper_of_each_net()
    {
        var board = await OpenBoard("SPI Isolator.PcbDoc");

        string NetName(int index) => index < board.Nets.Count ? board.Nets[index].Name : "(no net)";
        string PadName(PcbPad pad) => pad.ComponentIndex >= 0
            ? $"{((PcbComponent)board.Components[pad.ComponentIndex]).SourceDesignator}-{pad.Designator}"
            : $"free pad {pad.Designator}";

        var pads = board.Pads.Cast<PcbPad>().Where(p => p.NetIndex != 0xFFFF).ToLookup(p => NetName(p.NetIndex));
        var tracks = board.Tracks.Cast<PcbTrack>().Where(t => t.NetIndex != 0xFFFF).ToLookup(t => NetName(t.NetIndex));
        var vias = board.Vias.Cast<PcbVia>().Where(v => v.NetIndex != 0xFFFF).ToLookup(v => NetName(v.NetIndex));
        foreach (var net in board.Nets.OrderBy(n => n.Name))
        {
            Console.WriteLine($"{net.Name,-10} {tracks[net.Name].Count(),4} tracks {vias[net.Name].Count(),4} vias  " +
                string.Join(" ", pads[net.Name].Select(PadName)));
            if (pads[net.Name].Count() > 1 && !tracks[net.Name].Any() && !vias[net.Name].Any())
                Console.WriteLine($"  {net.Name} has {pads[net.Name].Count()} pads and no tracks or vias");
        }

        // A pad's ComponentIndex is its component's position in board.Components.
        foreach (var pad in board.Pads.Cast<PcbPad>().Where(p => p.ComponentIndex >= 0))
            Assert.Contains(pad, board.Components[pad.ComponentIndex].Pads);
        Assert.True(pads["DGND"].Count() > 5);
        Assert.All(pads["DGND"], p => Assert.Matches(@"^[A-Z]+\d+-\w+$", PadName(p)));
        Assert.NotEmpty(vias["DGND"]);
        Assert.NotEmpty(tracks["INA"]);
        Assert.Equal(board.Pads.Count(p => ((PcbPad)p).NetIndex != 0xFFFF), board.Nets.Sum(n => pads[n.Name].Count()));
    }

    [Fact]
    public async Task Track_widths_per_net_against_the_width_rule()
    {
        var board = await OpenBoard("SPI Isolator.PcbDoc");

        var widthRule = board.Rules.OfType<PcbWidthRule>().First(r => r.Scope1Expression == "All");
        var widths = board.Tracks.Cast<PcbTrack>().Where(t => t.NetIndex != 0xFFFF)
            .GroupBy(t => board.Nets[t.NetIndex].Name)
            .Select(g => (Net: g.Key, Min: g.Min(t => t.Width), Max: g.Max(t => t.Width)))
            .OrderBy(w => w.Net)
            .ToList();
        foreach (var (net, min, max) in widths)
            Console.WriteLine($"{net,-10} {min.ToMm():F3} to {max.ToMm():F3} mm{(min < widthRule.MinLimit ? "  BELOW RULE" : "")}");

        Assert.Equal(0.09, widthRule.MinLimit.ToMm(), 3);
        Assert.Contains(widths, w => w.Net == "DGND");
        Assert.All(widths, w => Assert.True(w.Min >= widthRule.MinLimit && w.Max <= widthRule.MaxLimit));
        Assert.All(widths, w => Assert.True(w.Min <= w.Max));
    }

    [Fact]
    public async Task Drill_table_smallest_hole_and_annular_ring()
    {
        var board = await OpenBoard("USB Power Adapter.PcbDoc");

        var vias = board.Vias.Cast<PcbVia>().ToList();
        var drilledPads = board.Pads.Cast<PcbPad>().Where(p => p.HoleSize > Coord.Zero).ToList();

        var drills = vias.Select(v => (Mm: Math.Round(v.HoleSize.ToMm(), 3), v.IsPlated))
            .Concat(drilledPads.Select(p => (Mm: Math.Round(p.HoleSize.ToMm(), 3), p.IsPlated)))
            .GroupBy(d => d).OrderBy(g => g.Key.Mm).ToList();
        foreach (var drill in drills)
            Console.WriteLine($"{drill.Key.Mm:F3} mm {(drill.Key.IsPlated ? "plated" : "non-plated"),-10} x{drill.Count()}");

        var smallestHole = drills[0].Key.Mm;
        var viaRing = vias.Min(v => (v.Diameter - v.HoleSize).ToMm() / 2);
        var padRing = drilledPads.Min(p => (Coord.Min(p.SizeTop.X, p.SizeTop.Y) - p.HoleSize).ToMm() / 2);
        Console.WriteLine($"Smallest hole {smallestHole:F3} mm, via ring {viaRing:F3} mm, pad ring {padRing:F3} mm");

        Assert.Equal(0.3, vias.Min(v => v.HoleSize).ToMm(), 3);
        Assert.Equal(0.3, smallestHole, 3);
        Assert.Equal(0.15, viaRing, 3);
        Assert.InRange(padRing, 0.0, 1.0);
        Assert.Contains(drilledPads, p => p.HoleType == PadHoleType.Slot);
        Assert.Equal(vias.Count + drilledPads.Count, drills.Sum(g => g.Count()));
        Assert.Contains(drills, d => d.Key.Mm == 3.65);
    }

    [Fact]
    public async Task Vias_against_the_via_and_hole_size_rules()
    {
        var board = await OpenBoard("USB Power Adapter.PcbDoc");
        board.AddVia(PcbVia.Create().At(Coord.FromMm(40), Coord.FromMm(40))
            .Diameter(Coord.FromMm(0.3)).HoleSize(Coord.FromMm(0.1)).Build());     // one too small, to be found

        var viaRule = board.Rules.OfType<PcbRoutingViasRule>().First();
        var holeRule = board.Rules.OfType<PcbHoleSizeRule>().First();
        var findings = new List<string>();
        foreach (var via in board.Vias.Cast<PcbVia>())
        {
            if (via.Diameter < viaRule.MinWidth || via.HoleSize < viaRule.MinHoleWidth)
                findings.Add($"Via at {via.Location} is under the {viaRule.Name} rule");
            if (via.HoleSize < holeRule.MinLimit || via.HoleSize > holeRule.MaxLimit)
                findings.Add($"Via at {via.Location} breaks the {holeRule.Name} rule");
        }
        findings.ForEach(Console.WriteLine);

        Assert.Equal(0.45, viaRule.MinWidth.ToMm(), 3);
        Assert.Equal(0.15, viaRule.MinHoleWidth.ToMm(), 3);
        var finding = Assert.Single(findings);
        Assert.StartsWith("Via at (1574.8031mil, 1574.8031mil) is under the RoutingVias rule", finding);
    }

    [Fact]
    public async Task Read_the_design_rules()
    {
        var board = await OpenBoard("SPI Isolator.PcbDoc");

        foreach (var rule in board.Rules.Where(r => r.Enabled).OrderBy(r => r.RuleKind).ThenBy(r => r.Priority))
        {
            var value = rule switch
            {
                PcbClearanceRule c => $"gap {c.Gap.ToMm():F3} mm",
                PcbWidthRule w => $"width {w.MinLimit.ToMm():F3} / {w.PreferredWidth.ToMm():F3} / {w.MaxLimit.ToMm():F3} mm",
                PcbRoutingViasRule v => $"via {v.MinWidth.ToMm():F3}-{v.MaxWidth.ToMm():F3} mm, hole {v.MinHoleWidth.ToMm():F3}-{v.MaxHoleWidth.ToMm():F3} mm",
                PcbHoleSizeRule h => $"hole {h.MinLimit.ToMm():F3}-{h.MaxLimit.ToMm():F3} mm",
                PcbHoleToHoleClearanceRule h => $"hole to hole {h.Gap.ToMm():F3} mm",
                PcbComponentClearanceRule c => $"component gap {c.Gap.ToMm():F3} mm",
                PcbSolderMaskExpansionRule m => $"mask expansion {m.Expansion.ToMm():F3} mm",
                PcbHeightRule h => $"height up to {h.MaxHeight.ToMm():F2} mm",
                _ => "",
            };
            Console.WriteLine($"{rule.RuleKind,-26} P{rule.Priority} {rule.Name,-26} {rule.Scope1Expression} / {rule.Scope2Expression}  {value}");
        }

        var clearance = Assert.IsType<PcbClearanceRule>(board.Rules.Single(r => r.RuleKind == "Clearance"));
        Assert.Equal(0.2, clearance.Gap.ToMm(), 3);
        Assert.Equal("All", clearance.Scope1Expression);
        Assert.Equal("7.874mil", clearance.Parameters["GAP"]);
        var width = board.Rules.OfType<PcbWidthRule>().Single();
        Assert.Equal(0.2, width.PreferredWidth.ToMm(), 3);
        Assert.Equal(0.254, board.Rules.OfType<PcbHoleToHoleClearanceRule>().Single().Gap.ToMm(), 3);
        Assert.Contains(board.Rules, r => r.Scope1Expression == "InNet('DGND')");
    }

    [Fact]
    public async Task Components_off_the_board_or_overlapping()
    {
        var board = await OpenBoard("USB Power Adapter.PcbDoc");
        var fid = board.Components.Cast<PcbComponent>().Single(p => p.SourceDesignator == "FID1");
        board.MoveComponentTo(fid, new CoordPoint(fid.X - Coord.FromMm(100), fid.Y));   // misplace one, to be found

        var edge = board.GetBoardOutline();
        bool OnBoard(CoordPoint p)                           // ray casting: is p inside the outline?
        {
            var inside = false;
            for (int i = 0, j = edge.Count - 1; i < edge.Count; j = i++)
            {
                double xi = edge[i].X.ToMm(), yi = edge[i].Y.ToMm(), xj = edge[j].X.ToMm(), yj = edge[j].Y.ToMm();
                if ((yi > p.Y.ToMm()) != (yj > p.Y.ToMm()) && p.X.ToMm() < (xj - xi) * (p.Y.ToMm() - yi) / (yj - yi) + xi)
                    inside = !inside;
            }
            return inside;
        }

        // A part's extent: its pads and 3D bodies (silkscreen and text left out).
        CoordRect Extent(PcbComponent part) => CoordRect.Union(part.Children
            .Where(c => c is PcbPad or PcbComponentBody).Select(c => c.Bounds));

        var findings = new List<string>();
        var parts = board.Components.Cast<PcbComponent>().ToList();
        foreach (var part in parts)
        {
            var e = Extent(part);
            var corners = new[] { e.Min, e.Max, new CoordPoint(e.Min.X, e.Max.Y), new CoordPoint(e.Max.X, e.Min.Y) };
            if (!OnBoard(new CoordPoint(part.X, part.Y)))
                findings.Add($"{part.SourceDesignator} is placed off the board");
            else if (!corners.All(OnBoard))
                findings.Add($"{part.SourceDesignator} overhangs the board edge");
        }
        for (var i = 0; i < parts.Count; i++)
            for (var j = i + 1; j < parts.Count; j++)
                if (parts[i].Layer == parts[j].Layer && Extent(parts[i]).Intersects(Extent(parts[j])))
                    findings.Add($"{parts[i].SourceDesignator} overlaps {parts[j].SourceDesignator}");
        findings.ForEach(Console.WriteLine);

        Assert.Contains("FID1 is placed off the board", findings);
        Assert.DoesNotContain(findings, f => f.Contains("FID2") || f.Contains("overlaps"));

        // Put the fiducial on top of J2: the overlap is found.
        var j2 = parts.Single(p => p.SourceDesignator == "J2");
        board.MoveComponentTo(fid, Extent(j2).Center);
        Assert.True(OnBoard(new CoordPoint(fid.X, fid.Y)));
        Assert.True(Extent(fid).Intersects(Extent(j2)));
    }

    [Fact]
    public async Task Silkscreen_text_and_designator_checks()
    {
        var board = await OpenBoard("USB Power Adapter.PcbDoc");

        var minHeight = Coord.FromMm(0.8);
        var minStroke = Coord.FromMm(0.15);
        var findings = new List<string>();
        foreach (var text in board.Texts.Cast<PcbText>().Where(t => t.Layer is 33 or 34))
        {
            if (text.Height < minHeight || (!text.IsTrueType && text.StrokeWidth < minStroke))
                findings.Add($"Small silk text '{text.Text}': {text.Height.ToMm():F2} mm high, {text.StrokeWidth.ToMm():F2} mm stroke");
            if (text.Layer == 34 && !text.IsMirrored)
                findings.Add($"Bottom silk text '{text.Text}' is not mirrored");
        }
        foreach (var part in board.Components.Cast<PcbComponent>().Where(c => !c.NameOn))
            findings.Add($"{part.SourceDesignator}: designator hidden");
        findings.ForEach(Console.WriteLine);

        Assert.Contains("J1: designator hidden", findings);
        Assert.Equal(5, findings.Count(l => l.EndsWith("designator hidden")));
        Assert.DoesNotContain(findings, l => l.StartsWith("Bottom silk"));
        Assert.All(board.Texts.Cast<PcbText>().Where(t => t.Layer is 33 or 34), t => Assert.True(t.Height.ToMm() >= 1.5));
    }

    [Fact]
    public async Task Polygon_pours_and_their_nets()
    {
        var board = await OpenBoard("SPI Isolator.PcbDoc");

        foreach (var pour in board.Polygons)
        {
            var net = int.TryParse(pour.Net, out var index) && index < board.Nets.Count ? board.Nets[index].Name : pour.Net;
            Console.WriteLine($"{pour.Name,-16} layer {pour.Layer,-3} net {net,-6} {pour.Vertices.Count,3} vertices  " +
                $"{(pour.RemoveDead ? "removes dead copper" : "keeps dead copper")}");
        }
        var poured = board.Regions.Cast<PcbRegion>().Count(r => r.PolygonIndex != 0xFFFF);
        Console.WriteLine($"{poured} poured copper regions");

        Assert.Equal(9, poured);
        var ugnd = board.Polygons.Single(p => p.Name == "UGND_L01_P008");
        Assert.Equal("UGND", board.Nets[int.Parse(ugnd.Net!)].Name);
        Assert.Equal(1, ugnd.Layer);
        Assert.Equal(8, ugnd.Vertices.Count);
        Assert.Contains(board.Polygons, p => p.Layer == 32 && board.Nets[int.Parse(p.Net!)].Name == "DGND");
    }
}
