using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>Two check results side by side.</summary>
/// <param name="Both">The first result's findings the second has too.</param>
/// <param name="OnlyFirst">The findings only the first has.</param>
/// <param name="OnlySecond">The findings only the second has.</param>
public sealed record PcbCheckComparison(IReadOnlyList<PcbCheckFinding> Both, IReadOnlyList<PcbCheckFinding> OnlyFirst, IReadOnlyList<PcbCheckFinding> OnlySecond);

/// <summary>One violation a design rule check report of Altium's lists.</summary>
/// <param name="Kind">What it is about.</param>
/// <param name="Rule">The rule as the report words it, such as <c>Clearance Constraint (Gap=0.09mm) (All),(All)</c>.</param>
/// <param name="Message">The violation as the report words it. Its coordinates are from the board's origin.</param>
public sealed record PcbDrcViolation(PcbCheckKind Kind, string Rule, string Message);

/// <summary>
/// A design rule check report written by Altium Designer (Tools » Design Rule Check), the text (<c>.drc</c>) or the web
/// page (<c>.html</c>).
/// </summary>
public sealed partial class PcbDrcReport
{
    private PcbDrcReport(string? boardPath, List<PcbDrcViolation> violations, int? limit)
    {
        BoardPath = boardPath;
        Violations = violations;
        Limit = limit;
    }

    /// <summary>The board that was checked, as the report names it.</summary>
    public string? BoardPath { get; }

    /// <summary>Every violation listed, in the report's order.</summary>
    public IReadOnlyList<PcbDrcViolation> Violations { get; }

    /// <summary>The number of violations Altium stopped at; null when it checked everything.</summary>
    public int? Limit { get; }

    /// <summary>Whether Altium stopped before it had checked everything: what the report does not list may still be wrong.</summary>
    public bool StoppedAtLimit => Limit is not null;

    /// <summary>Reads a report file.</summary>
    /// <param name="path">The <c>.drc</c> or <c>.html</c> file.</param>
    /// <returns>The report.</returns>
    public static PcbDrcReport Read(string path) => Parse(File.ReadAllText(path));

    /// <summary>Reads a report's text, of either format.</summary>
    /// <param name="text">What the file holds.</param>
    /// <returns>The report.</returns>
    /// <exception cref="FormatException">It is not a design rule check report.</exception>
    public static PcbDrcReport Parse(string text)
    {
        var violations = new List<PcbDrcViolation>();
        string? board = null;
        var rule = "";
        int? limit = StoppedLine().Match(text) is { Success: true } stop ? int.Parse(stop.Groups[1].Value, CultureInfo.InvariantCulture) : null;
        void Add(string message)
        {
            const string lead = "Violation between ";
            message = message.Trim();
            violations.Add(new PcbDrcViolation(KindOf(rule), rule, message.StartsWith(lead, StringComparison.Ordinal) ? message[lead.Length..] : message));
        }
        if (text.Contains("<html", StringComparison.OrdinalIgnoreCase))
        {
            foreach (Match m in HtmlPiece().Matches(text))
            {
                if (m.Groups["file"].Success) board ??= WebUtility.HtmlDecode(m.Groups["file"].Value);
                else if (m.Groups["rule"].Success) rule = Plain(m.Groups["rule"].Value);
                else if (rule.Length > 0 && Plain(m.Groups["row"].Value) is { Length: > 0 } message) Add(message);
            }
            if (board is null && rule.Length == 0) throw new FormatException("This page is not a design rule check report.");
        }
        else
        {
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("PCB File :", StringComparison.Ordinal)) board = line["PCB File :".Length..].Trim();
                else if (line.StartsWith("Processing Rule :", StringComparison.Ordinal)) rule = line["Processing Rule :".Length..].Trim();
                else if (line.StartsWith("Violation ", StringComparison.Ordinal)) Add(line);
            }
            if (board is null && rule.Length == 0) throw new FormatException("This text is not a design rule check report.");
        }
        return new PcbDrcReport(board, violations, limit);
        static string Plain(string html) => WebUtility.HtmlDecode(Tag().Replace(html, "")).Trim();
    }

    /// <summary>
    /// Finds the board's objects each violation is about, to give the report in the form <see cref="PcbDocument.CheckCopper"/>
    /// gives its own findings. The board must be the one that was checked, unchanged. A finding whose objects are not on it
    /// has the board itself as its <see cref="PcbCheckFinding.First"/>, and a note says how many there are.
    /// </summary>
    /// <param name="board">The board that was checked.</param>
    /// <returns>The violations as findings.</returns>
    public PcbCheckResult Resolve(PcbDocument board)
    {
        var index = new PcbRuleIndex(board);
        var origin = board.Origin;
        var findings = new List<PcbCheckFinding>();
        var lost = 0;
        foreach (var v in Violations)
        {
            var objects = new List<object>();
            CoordPoint? at = null;
            var layer = (int?)null;
            foreach (Match m in ObjectText().Matches(v.Message))
            {
                var points = Point().Matches(m.Groups["at"].Value).Select(p => new CoordPoint(Length(p.Groups[1].Value, p.Groups[3].Value) + origin.X, Length(p.Groups[2].Value, p.Groups[3].Value) + origin.Y)).ToArray();
                if (points.Length > 0) at ??= points[0];
                var layers = index.LayersNamed(m.Groups["layer"].Value.Trim());
                if (layers.Length > 0 && layers[0] != 74) layer ??= layers[0];
                if (Find(board, m.Groups["kind"].Value, m.Groups["name"].Value, points, layers) is { } found) objects.Add(found);
            }
            var nets = NetText().Matches(v.Message).Select(m => m.Groups[1].Value).ToList();
            if (objects.Count == 0)
                objects.AddRange(nets.Select(n => (object?)board.Nets.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase))).OfType<object>());
            if (objects.Count == 0) lost++;
            var measured = Measured().Match(v.Message);
            findings.Add(new PcbCheckFinding(v.Kind, v.Message, objects.FirstOrDefault() ?? board, objects.ElementAtOrDefault(1), at ?? default)
            {
                Net = nets.FirstOrDefault() ?? (objects.Count > 0 ? PcbRatsnest.NetOf(board, objects[0]) : null),
                OtherNet = nets.ElementAtOrDefault(1) ?? (objects.Count > 1 ? PcbRatsnest.NetOf(board, objects[1]) : null),
                Layer = layer,
                Actual = !measured.Success ? null : measured.Groups[1].Value == "Collision" ? Coord.Zero : Length(measured.Groups[2].Value, measured.Groups[3].Value),
                Required = measured.Success ? Length(measured.Groups[4].Value, measured.Groups[5].Value) : null,
            });
        }
        var notes = new List<string>();
        if (Limit is { } n) notes.Add($"Altium stopped after {n} violations: what comes after is not listed.");
        if (lost > 0) notes.Add($"{lost} violation{(lost == 1 ? " names" : "s name")} nothing that is on this board.");
        return new PcbCheckResult(findings, notes);
    }

    private static Coord Length(string number, string unit)
    {
        var value = double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
        return unit == "mm" ? Coord.FromMm(value) : Coord.FromMils(value);
    }

    private static object? Find(PcbDocument board, string kind, string name, CoordPoint[] at, int[] layers)
    {
        bool Near(CoordPoint a, CoordPoint b) => Math.Abs((long)a.X.ToRaw() - b.X.ToRaw()) <= 600 && Math.Abs((long)a.Y.ToRaw() - b.Y.ToRaw()) <= 600;   // the report's rounding
        bool OnLayer(int layer) => layers.Length == 0 || layers.Contains(layer);
        if (at.Length == 0) return null;
        switch (kind)
        {
            case "Pad":
                var pads = board.Pads.Cast<PcbPad>().Where(p => Near(p.Location, at[0])).ToList();
                return pads.FirstOrDefault(p => board.PadName(p).Replace('.', '-') == name) ?? pads.FirstOrDefault(p => OnLayer(p.Layer)) ?? pads.FirstOrDefault();
            case "Via":
                return board.Vias.Cast<PcbVia>().FirstOrDefault(v => Near(v.Location, at[0]));
            case "Track" when at.Length > 1:
                return board.Tracks.Cast<PcbTrack>().FirstOrDefault(t => OnLayer(t.Layer) && (Near(t.Start, at[0]) && Near(t.End, at[1]) || Near(t.Start, at[1]) && Near(t.End, at[0])));
            case "Arc":
                return board.Arcs.Cast<PcbArc>().FirstOrDefault(a => OnLayer(a.Layer) && Near(a.Center, at[0]));
            case "Fill" when at.Length > 1:
                return board.Fills.Cast<PcbFill>().FirstOrDefault(f => OnLayer(f.Layer) && (Near(f.Corner1, at[0]) || Near(f.Corner2, at[0])));
            case "Text":
                return board.Texts.Cast<PcbText>().FirstOrDefault(t => OnLayer(t.Layer) && Near(t.Location, at[0]));
            default:
                return null;
        }
    }

    private static PcbCheckKind KindOf(string rule)
    {
        bool Is(string start) => rule.StartsWith(start, StringComparison.OrdinalIgnoreCase);
        return Is("Clearance Constraint") ? PcbCheckKind.Clearance
            : Is("Short-Circuit") ? PcbCheckKind.Short
            : Is("Un-Routed Net") ? PcbCheckKind.Unrouted
            : Is("Width Constraint") ? PcbCheckKind.Width
            : Is("Routing Via") ? PcbCheckKind.Via
            : Is("Hole Size") ? PcbCheckKind.HoleSize
            : Is("Hole To Hole") ? PcbCheckKind.HoleToHole
            : Is("Minimum Annular Ring") ? PcbCheckKind.AnnularRing
            : Is("Board Clearance") || Is("Board Outline Clearance") ? PcbCheckKind.BoardEdge
            : Is("Net Antennae") ? PcbCheckKind.Antenna
            : Is("Matched Lengths") || Is("Matched Net Lengths") ? PcbCheckKind.MatchedLength
            : Is("Length Constraint") ? PcbCheckKind.Length
            : Is("Differential Pairs") ? PcbCheckKind.DifferentialPair
            : Is("Component Clearance") ? PcbCheckKind.ComponentClearance
            : PcbCheckKind.Other;
    }

    [GeneratedRegex(@"More than (\d+) violations detected, DRC was stopped", RegexOptions.IgnoreCase)]
    private static partial Regex StoppedLine();

    [GeneratedRegex(@"<th[^>]*class=""rule""[^>]*>(?<rule>.*?)</th>|<td class=""column1""><a href=""dxpprocess:[^""]*""[^>]*>(?<row>.*?)</td>|<a href=""file:///(?<file>[^""]*)"" class=""file"">", RegexOptions.Singleline)]
    private static partial Regex HtmlPiece();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tag();

    // Pad J13-M(56.5mm,84.15mm) on Multi-Layer; Track (52.9mm,84.1mm)(56mm,84.1mm) on Bottom Layer; Via (17.6mm,36.56mm) from Top Layer to Bottom Layer
    [GeneratedRegex(@"\b(?<kind>Pad|Via|Track|Arc|Fill|Text) ?(?<name>""[^""]*"" ?|[^\s(]*)(?<at>(\(-?[\d.]+(mm|mil),-?[\d.]+(mm|mil)\) ?)+)(on (?<layer>.+?)(?= And | \[|\s*$|\s+Actual | Location | Pad/Via))?")]
    private static partial Regex ObjectText();

    [GeneratedRegex(@"\((-?[\d.]+)(?:mm|mil),(-?[\d.]+)(mm|mil)\)")]
    private static partial Regex Point();

    [GeneratedRegex(@"\bNet (?!Lengths|Antennae|Constraint)(\S+)")]
    private static partial Regex NetText();

    [GeneratedRegex(@"\((Collision|(-?[\d.]+)(mm|mil)) [<>] ([\d.]+)(mm|mil)\)")]
    private static partial Regex Measured();
}
