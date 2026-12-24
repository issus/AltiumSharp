using System.Globalization;
using System.Text.RegularExpressions;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>How a pad or via joins a polygon pour or plane of its net.</summary>
public enum PcbConnectStyle
{
    /// <summary>Solid copper: no thermal relief.</summary>
    Direct,

    /// <summary>Thermal relief: spokes across an air gap.</summary>
    Relief,

    /// <summary>Not joined: kept clear.</summary>
    NoConnect,
}

/// <summary>
/// A fabricator's limits, the smallest features it makes. <see cref="PcbRuleSet.ForFab"/> turns them into design
/// rules. Leave a value null to keep the board's own rule for it.
/// </summary>
public sealed record PcbFabCapabilities
{
    /// <summary>The narrowest track.</summary>
    public Coord? MinTrackWidth { get; init; }

    /// <summary>The track width to route with (the narrowest track, or 10 mil if wider, when not given).</summary>
    public Coord? PreferredTrackWidth { get; init; }

    /// <summary>The widest track the rule allows (3 mm when not given).</summary>
    public Coord? MaxTrackWidth { get; init; }

    /// <summary>The smallest gap between copper of different nets.</summary>
    public Coord? MinClearance { get; init; }

    /// <summary>The smallest via pad (the hole and twice the annular ring, when not given but those are).</summary>
    public Coord? MinViaDiameter { get; init; }

    /// <summary>The smallest via hole.</summary>
    public Coord? MinViaHole { get; init; }

    /// <summary>The via pad to place (the smallest, when not given).</summary>
    public Coord? PreferredViaDiameter { get; init; }

    /// <summary>The via hole to drill (the smallest, when not given).</summary>
    public Coord? PreferredViaHole { get; init; }

    /// <summary>The smallest drilled hole of any kind (the smallest via hole, when not given).</summary>
    public Coord? MinHole { get; init; }

    /// <summary>The largest drilled hole (Altium's 4 mm when not given).</summary>
    public Coord? MaxHole { get; init; }

    /// <summary>The least copper round a plated hole.</summary>
    public Coord? MinAnnularRing { get; init; }

    /// <summary>The smallest gap between the edges of two holes.</summary>
    public Coord? MinHoleToHole { get; init; }

    /// <summary>
    /// The least distance from the edge of a drilled hole to copper of another net, on every layer. It goes into the
    /// clearance rule, so it needs <see cref="MinClearance"/> too.
    /// </summary>
    public Coord? MinHoleToCopper { get; init; }

    /// <summary>The least distance from copper to the board's edge.</summary>
    public Coord? MinBoardEdgeClearance { get; init; }

    /// <summary>How far the solder mask opening grows past the copper.</summary>
    public Coord? SolderMaskExpansion { get; init; }

    /// <summary>The narrowest strip of solder mask that holds (between two openings).</summary>
    public Coord? MinSolderMaskSliver { get; init; }

    /// <summary>The least gap from silkscreen to a solder mask opening.</summary>
    public Coord? MinSilkToSolderMask { get; init; }

    /// <summary>The least gap between two pieces of silkscreen.</summary>
    public Coord? MinSilkToSilk { get; init; }
}

/// <summary>
/// A reusable set of design rules: a fabricator's limits and a house's rules, built once and applied to any board
/// with <see cref="PcbDocument.ApplyRules"/>. Each method adds one rule; give a scope (an Altium query such as
/// <c>InNetClass('Power')</c> or <c>IsVia</c>) to make it apply to some objects only, and a name to choose its name.
/// </summary>
/// <example><code>
/// var house = PcbRuleSet.ForFab(new PcbFabCapabilities
///     {
///         MinTrackWidth = Coord.FromMm(0.127), MinClearance = Coord.FromMm(0.127),
///         MinViaHole = Coord.FromMm(0.3), MinAnnularRing = Coord.FromMm(0.15),
///     })
///     .DirectConnectVias()                                   // no thermals on vias
///     .TentVias()
///     .Width(Coord.FromMm(0.5), scope: "InNetClass('Power')", name: "Power");
/// board.ApplyRules(house);
/// </code></example>
public sealed class PcbRuleSet
{
    private readonly List<PcbRule> _rules = new();

    /// <summary>The rules, in the order added.</summary>
    public IReadOnlyList<PcbRule> Rules => _rules;

    /// <summary>
    /// Adds a rule of any kind (its kind comes from its type when not set). Its scopes, name and values are those
    /// given; <see cref="PcbDocument.ApplyRules"/> gives each board a copy.
    /// </summary>
    public PcbRuleSet Add(PcbRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (string.IsNullOrEmpty(rule.RuleKind))
            rule.RuleKind = PcbDocument.KindOf(rule) ?? throw new ArgumentException("Set the rule's RuleKind: a plain PcbRule has no kind of its own.", nameof(rule));
        _rules.Add(rule);
        return this;
    }

    /// <summary>Adds copies of another set's rules, after these.</summary>
    public PcbRuleSet Include(PcbRuleSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (var rule in other._rules) _rules.Add(rule.Copy());
        return this;
    }

    /// <summary>
    /// A set holding copies of a board's rules (all of them, or those <paramref name="include"/> takes): a house
    /// template set up in Altium, to apply to other boards.
    /// </summary>
    public static PcbRuleSet From(PcbDocument board, Func<PcbRule, bool>? include = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        var set = new PcbRuleSet();
        foreach (var rule in board.Rules.OrderBy(r => r.RuleKind, StringComparer.Ordinal).ThenBy(r => r.Priority))
            if (include?.Invoke(rule) ?? true) set._rules.Add(rule.Copy());
        return set;
    }

    private PcbRuleSet With(PcbRule rule, string kind, string scope, string scope2, string? name)
    {
        rule.RuleKind = kind;
        rule.Scope1Expression = scope;
        rule.Scope2Expression = scope2;
        rule.Name = name ?? string.Empty;
        _rules.Add(rule);
        return this;
    }

    /// <summary>
    /// The least gap between copper of different nets: between objects <paramref name="scope"/> takes and those
    /// <paramref name="scope2"/> takes. Set <paramref name="ignorePadToPadInFootprint"/> to let pads of one footprint
    /// be closer. <paramref name="holeToCopper"/> is the gap from the edges of drilled holes, which many fabricators
    /// want larger (see <see cref="PcbClearanceRule.HoleToCopper"/>).
    /// </summary>
    public PcbRuleSet Clearance(Coord gap, string scope = "All", string scope2 = "All", string? name = null, bool ignorePadToPadInFootprint = false, Coord? holeToCopper = null) =>
        With(new PcbClearanceRule { Gap = gap, GenericClearance = gap, NetScope = "DifferentNets", IgnorePadToPadClearanceInFootprint = ignorePadToPadInFootprint, HoleToCopper = holeToCopper },
            "Clearance", scope, scope2, name);

    /// <summary>The least distance from copper to the board's edge and cut-outs.</summary>
    public PcbRuleSet BoardOutlineClearance(Coord gap, string? name = null) =>
        With(new PcbClearanceRule { Gap = gap, GenericClearance = gap, NetScope = "DifferentNets" }, "BoardOutlineClearance", "All", "All", name);

    /// <summary>Track widths: the narrowest, the width to route with (the narrowest when not given), the widest (the preferred when not given).</summary>
    public PcbRuleSet Width(Coord min, Coord? preferred = null, Coord? max = null, string scope = "All", string? name = null)
    {
        var pref = preferred ?? min;
        var top = max ?? pref;
        if (min > pref || pref > top) throw new ArgumentException("A Width rule needs min <= preferred <= max.");
        return With(new PcbWidthRule { MinLimit = min, PreferredWidth = pref, MaxLimit = top }, "Width", scope, "All", name);
    }

    /// <summary>
    /// Vias: the pad <paramref name="diameter"/> and <paramref name="hole"/> to place, and the limits allowed (those
    /// placed when not given).
    /// </summary>
    public PcbRuleSet Vias(Coord diameter, Coord hole, Coord? minDiameter = null, Coord? minHole = null, Coord? maxDiameter = null,
        Coord? maxHole = null, string scope = "All", string? name = null)
    {
        if (hole >= diameter) throw new ArgumentException("A via's hole must be smaller than its diameter.");
        return With(new PcbRoutingViasRule
        {
            Width = diameter, HoleWidth = hole, MinWidth = minDiameter ?? diameter, MinHoleWidth = minHole ?? hole,
            MaxWidth = maxDiameter ?? diameter, MaxHoleWidth = maxHole ?? hole,
        }, "RoutingVias", scope, "All", name);
    }

    /// <summary>The smallest and largest drilled holes (pads and vias).</summary>
    public PcbRuleSet HoleSize(Coord min, Coord max, string scope = "All", string? name = null) =>
        With(new PcbHoleSizeRule { AbsoluteValues = true, MinLimit = min, MaxLimit = max, MinPercent = 20, MaxPercent = 80 }, "HoleSize", scope, "All", name);

    /// <summary>The least copper round a plated hole of a pad or via.</summary>
    public PcbRuleSet AnnularRing(Coord min, string scope = "All", string? name = null) =>
        With(new PcbMinimumAnnularRingRule { MinimumRing = min }, "MinimumAnnularRing", scope, "All", name);

    /// <summary>The least gap between the edges of two holes.</summary>
    public PcbRuleSet HoleToHoleClearance(Coord gap, bool allowStackedMicrovias = true, string scope = "All", string scope2 = "All", string? name = null) =>
        With(new PcbHoleToHoleClearanceRule { Gap = gap, AllowStackedMicrovias = allowStackedMicrovias }, "HoleToHoleClearance", scope, scope2, name);

    /// <summary>How far the solder mask opening grows past the copper; <paramref name="tented"/> covers the object
    /// with mask instead (Altium's Tented, as it stores it: <c>ISTENTINGTOP</c>).</summary>
    public PcbRuleSet SolderMaskExpansion(Coord expansion, string scope = "All", bool tented = false, string? name = null) =>
        With(new PcbSolderMaskExpansionRule { Expansion = expansion, IsTentingTop = tented }, "SolderMaskExpansion", scope, "All", name);

    /// <summary>Covers vias with solder mask (a SolderMaskExpansion rule for <c>IsVia</c>, tented).</summary>
    public PcbRuleSet TentVias(string? name = "SolderMaskExpansion_Via") =>
        SolderMaskExpansion(Coord.FromMils(4), "IsVia", tented: true, name: name);

    /// <summary>How far the paste opening grows past the copper (negative shrinks it).</summary>
    public PcbRuleSet PasteMaskExpansion(Coord expansion, string scope = "All", string? name = null) =>
        With(new PcbPasteMaskExpansionRule { Expansion = expansion }, "PasteMaskExpansion", scope, "All", name);

    /// <summary>The narrowest strip of solder mask allowed between two openings.</summary>
    public PcbRuleSet MinimumSolderMaskSliver(Coord min, string? name = null) =>
        With(new PcbMinimumSolderMaskSliverRule { MinSolderMaskWidth = min }, "MinimumSolderMaskSliver", "All", "All", name);

    /// <summary>The least gap from silkscreen to solder mask openings (of pads, as Altium's own rule scopes it).</summary>
    public PcbRuleSet SilkToSolderMaskClearance(Coord gap, bool toExposedCopper = true, string scope = "IsPad", string? name = null) =>
        With(new PcbSilkToSolderMaskClearanceRule { MinSilkScreenToMaskGap = gap, ClearanceToExposedCopper = toExposedCopper }, "SilkToSolderMaskClearance", scope, "All", name);

    /// <summary>The least gap between two pieces of silkscreen.</summary>
    public PcbRuleSet SilkToSilkClearance(Coord gap, string? name = null) =>
        With(new PcbSilkToSilkClearanceRule { Clearance = gap }, "SilkToSilkClearance", "All", "All", name);

    /// <summary>
    /// How pads and vias (those <paramref name="scope"/> takes) join polygon pours of their net. A relief has
    /// <paramref name="entries"/> spokes <paramref name="conductorWidth"/> wide (10 mil) across an
    /// <paramref name="airGap"/> (10 mil), at 45° when <paramref name="angle45"/>.
    /// </summary>
    public PcbRuleSet PolygonConnect(PcbConnectStyle style, string scope = "All", Coord? conductorWidth = null, Coord? airGap = null,
        int entries = 4, bool angle45 = false, string? name = null) =>
        With(new PcbPolygonConnectRule
        {
            ConnectStyle = Style(style), ReliefConductorWidth = conductorWidth ?? Coord.FromMils(10), AirGapWidth = airGap ?? Coord.FromMils(10),
            ReliefEntries = Entries(entries), PolygonReliefAngle = angle45 ? "45 Angle" : "90 Angle",
        }, "PolygonConnect", scope, "All", name);

    /// <summary>
    /// How pads and vias (those <paramref name="scope"/> takes) join planes of their net. A relief has
    /// <paramref name="entries"/> spokes <paramref name="conductorWidth"/> wide (10 mil) across an
    /// <paramref name="airGap"/> (10 mil), with the plane cleared <paramref name="expansion"/> (20 mil) past the hole.
    /// </summary>
    public PcbRuleSet PlaneConnect(PcbConnectStyle style, string scope = "All", Coord? conductorWidth = null, Coord? airGap = null,
        Coord? expansion = null, int entries = 4, string? name = null) =>
        With(new PcbPlaneConnectRule
        {
            PlaneConnectStyle = Style(style), ReliefConductorWidth = conductorWidth ?? Coord.FromMils(10), ReliefAirGap = airGap ?? Coord.FromMils(10),
            ReliefExpansion = expansion ?? Coord.FromMils(20), ReliefEntries = Entries(entries),
        }, "PlaneConnect", scope, "All", name);

    /// <summary>The gap a plane keeps round holes of other nets.</summary>
    public PcbRuleSet PlaneClearance(Coord gap, string scope = "All", string? name = null) =>
        With(new PcbPlaneClearanceRule { Clearance = gap }, "PlaneClearance", scope, "All", name);

    /// <summary>
    /// No thermal reliefs on vias: vias join pours and planes of their net with solid copper (PolygonConnect and
    /// PlaneConnect rules for <c>IsVia</c>, Direct).
    /// </summary>
    public PcbRuleSet DirectConnectVias() =>
        PolygonConnect(PcbConnectStyle.Direct, "IsVia", name: "PolygonConnect_Via")
            .PlaneConnect(PcbConnectStyle.Direct, "IsVia", name: "PlaneConnect_Via");

    private static string Style(PcbConnectStyle style) => style switch
    {
        PcbConnectStyle.Direct => "Direct",
        PcbConnectStyle.Relief => "Relief",
        PcbConnectStyle.NoConnect => "NoConnect",
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, null),
    };

    private static int Entries(int entries) => entries is 2 or 4
        ? entries : throw new ArgumentOutOfRangeException(nameof(entries), entries, "A thermal relief has 2 or 4 spokes.");

    /// <summary>
    /// The rules a fabricator's limits make: clearance, track width, vias, hole sizes, annular ring, hole to hole,
    /// board edge clearance, solder mask expansion and sliver, silkscreen clearances, for the values given.
    /// </summary>
    public static PcbRuleSet ForFab(PcbFabCapabilities fab)
    {
        ArgumentNullException.ThrowIfNull(fab);
        var set = new PcbRuleSet();
        if (fab.MinClearance is { } clearance) set.Clearance(clearance, holeToCopper: fab.MinHoleToCopper);
        else if (fab.MinHoleToCopper is not null) throw new ArgumentException("MinHoleToCopper is part of the clearance rule: give MinClearance too.", nameof(fab));
        if (fab.MinTrackWidth is { } track)
        {
            var preferred = fab.PreferredTrackWidth ?? (track > Coord.FromMils(10) ? track : Coord.FromMils(10));
            var max = fab.MaxTrackWidth ?? Coord.FromMm(3);
            set.Width(track, preferred, max > preferred ? max : preferred);
        }
        var minViaDiameter = fab.MinViaDiameter
            ?? (fab.MinViaHole is { } h && fab.MinAnnularRing is { } r ? Coord.FromRaw(h.ToRaw() + 2 * r.ToRaw()) : (Coord?)null);
        if (fab.MinViaHole is { } minHole && minViaDiameter is { } minDiameter)
        {
            var diameter = fab.PreferredViaDiameter ?? minDiameter;
            var hole = fab.PreferredViaHole ?? minHole;
            set.Vias(diameter, hole, minDiameter, minHole, Larger(diameter, Coord.FromMils(259.8425)), Larger(hole, Coord.FromMils(248.0315)));
        }
        if (fab.MinHole is not null || fab.MaxHole is not null || fab.MinViaHole is not null)
            set.HoleSize(fab.MinHole ?? fab.MinViaHole ?? Coord.FromMils(7.874), fab.MaxHole ?? Coord.FromMm(4));
        if (fab.MinAnnularRing is { } ring) set.AnnularRing(ring);
        if (fab.MinHoleToHole is { } holeGap) set.HoleToHoleClearance(holeGap);
        if (fab.MinBoardEdgeClearance is { } edge) set.BoardOutlineClearance(edge);
        if (fab.SolderMaskExpansion is { } mask) set.SolderMaskExpansion(mask);
        if (fab.MinSolderMaskSliver is { } sliver) set.MinimumSolderMaskSliver(sliver);
        if (fab.MinSilkToSolderMask is { } silkMask) set.SilkToSolderMaskClearance(silkMask);
        if (fab.MinSilkToSilk is { } silk) set.SilkToSilkClearance(silk);
        return set;

        static Coord Larger(Coord a, Coord b) => a > b ? a : b;
    }

    /// <inheritdoc />
    public override string ToString() => string.Join(Environment.NewLine, _rules.Select(r =>
        $"{r.RuleKind} {(string.IsNullOrEmpty(r.Name) ? "" : r.Name + " ")}[{r.Scope1Expression}]{(r.Scope2Expression == "All" ? "" : $" [{r.Scope2Expression}]")}"));

    // A scope as compared to another: spaces and case ignored.
    internal static string ScopeKey(string? scope) =>
        Regex.Replace((scope ?? "All").Trim(), @"\s+", "").ToUpperInvariant() is { Length: > 0 } key ? key : "ALL";
}

public sealed partial class PcbDocument
{
    /// <summary>
    /// Applies a <see cref="PcbRuleSet"/>: each rule replaces the board's rule of its kind with the same scopes
    /// (keeping that rule's name, priority and id unless the set names it), or is added. An added rule with a scope
    /// goes above the board's rules of its kind, in the order the set gives them, so it wins over them; one for
    /// <c>All</c> goes below them, as a catch-all. Priorities are then numbered 1, 2, ... in each kind.
    /// </summary>
    /// <param name="rules">The rules.</param>
    public void ApplyRules(PcbRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (var kind in rules.Rules.GroupBy(r => r.RuleKind, StringComparer.OrdinalIgnoreCase))
        {
            var existing = _rules.Where(r => string.Equals(r.RuleKind, kind.Key, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Priority).ToList();
            var above = new List<PcbRule>();
            var below = new List<PcbRule>();
            foreach (var template in kind)
            {
                var rule = template.Copy();
                var at = existing.FindIndex(r => SameScopes(r, rule));
                if (at >= 0)
                {
                    var old = existing[at];
                    rule.UniqueId = old.UniqueId;
                    rule.Priority = old.Priority;
                    rule.Name = string.IsNullOrEmpty(template.Name) ? old.Name : template.Name;
                    rule.Layer = old.Layer;
                    rule.RawLeader = old.RawLeader;
                    rule.SourceParametersOrdered = old.SourceParametersOrdered;
                    existing[at] = rule;
                    _rules[_rules.IndexOf(old)] = rule;
                    continue;
                }
                rule.UniqueId = AltiumUniqueId.New();
                rule.Name = UniqueRuleName(string.IsNullOrEmpty(template.Name) ? rule.RuleKind : template.Name);
                (IsCatchAll(rule) ? below : above).Add(rule);
                _rules.Add(rule);
            }
            var priority = 1;
            foreach (var rule in above.Concat(existing).Concat(below)) rule.Priority = priority++;
        }

        static bool SameScopes(PcbRule a, PcbRule b) =>
            PcbRuleSet.ScopeKey(a.Scope1Expression) == PcbRuleSet.ScopeKey(b.Scope1Expression)
            && PcbRuleSet.ScopeKey(a.Scope2Expression) == PcbRuleSet.ScopeKey(b.Scope2Expression);
        static bool IsCatchAll(PcbRule r) => PcbRuleSet.ScopeKey(r.Scope1Expression) == "ALL" && PcbRuleSet.ScopeKey(r.Scope2Expression) == "ALL";
    }

    // A rule name no rule of the board has: the stem, else the stem with _1, _2 and so on.
    private string UniqueRuleName(string stem)
    {
        var name = stem;
        for (var n = 1; _rules.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
            name = stem + "_" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }
}
