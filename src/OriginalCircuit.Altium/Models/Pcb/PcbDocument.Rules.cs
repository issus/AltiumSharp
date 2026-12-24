using System.Globalization;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    /// <summary>
    /// Whether a rule scope (Altium's query, such as <c>InNetClass('Power') AND OnLayer('Top Layer')</c>) takes in
    /// a primitive: a track, arc, via, pad, fill, region, polygon, text or component of this board, or one not yet
    /// added (a <c>new PcbTrack { Net = "VCC", Layer = 1 }</c> to ask what a track would get).
    /// </summary>
    /// <param name="scope">The scope: <c>All</c>, <c>InNet</c>, <c>InNetClass</c>, <c>InDifferentialPair</c>,
    /// <c>InDifferentialPairClass</c>, <c>InComponent</c>, <c>InComponentClass</c>, <c>HasFootprint</c>, <c>InPadClass</c>,
    /// <c>OnLayer</c>, <c>ExistsOnLayer</c>, <c>IsTrack</c>, <c>IsArc</c>, <c>IsVia</c>, <c>IsPad</c>, <c>IsFill</c>,
    /// <c>IsRegion</c>, <c>IsPolygon</c>, <c>IsText</c>, <c>IsSMTPin</c>, <c>IsThruPin</c>, <c>InPoly</c>,
    /// <c>InNamedPolygon</c>, <c>IsKeepOut</c> and <c>InAnyComponent</c>, joined by AND, OR, NOT and parentheses.</param>
    /// <param name="primitive">The primitive.</param>
    /// <exception cref="NotSupportedException">The scope uses a query term this library does not evaluate.</exception>
    public bool ScopeMatches(string scope, object primitive)
    {
        var parsed = PcbScope.Parse(scope);
        var index = new PcbRuleIndex(this);
        return parsed.Matches(index.Subject(primitive), index)
            ?? throw new NotSupportedException($"The scope uses '{parsed.Unsupported}', which this library does not evaluate.");
    }

    /// <summary>
    /// The rule of a kind that applies to a primitive, as Altium picks it: of the enabled rules whose scope takes
    /// the primitive in, the one with the highest priority (the lowest number). A rule whose scope this library cannot
    /// evaluate is passed over.
    /// </summary>
    /// <typeparam name="TRule">The rule kind: <see cref="PcbWidthRule"/>, <see cref="PcbRoutingViasRule"/>,
    /// <see cref="PcbPolygonConnectRule"/>, <see cref="PcbPlaneConnectRule"/>, <see cref="PcbPlaneClearanceRule"/> and
    /// the other rules about one object. For the clearance between two objects use <see cref="FindClearanceRule"/>.</typeparam>
    /// <param name="primitive">The primitive, on the board or about to be (see <see cref="ScopeMatches"/>).</param>
    /// <returns>The rule, or null when none applies.</returns>
    public TRule? FindRule<TRule>(object primitive) where TRule : PcbRule => RuleIn<TRule>(new PcbRuleIndex(this), primitive);

    internal static TRule? RuleIn<TRule>(PcbRuleIndex index, object primitive) where TRule : PcbRule
    {
        var subject = index.Subject(primitive);
        foreach (var rule in index.RulesOf<TRule>())
            if (PcbScope.Parse(rule.Scope1Expression).Matches(subject, index) == true)
                return (TRule)rule;
        return null;
    }

    /// <summary>
    /// The clearance rule between two primitives, as Altium picks it: of the enabled Clearance rules whose first
    /// scope takes in one and second scope the other (either way round), and whose net scope fits (different nets,
    /// the same net, or any), the one with the highest priority. Two primitives with no net count as different nets.
    /// </summary>
    /// <param name="first">One primitive.</param>
    /// <param name="second">The other.</param>
    /// <returns>The rule, or null when none applies.</returns>
    public PcbClearanceRule? FindClearanceRule(object first, object second)
    {
        var index = new PcbRuleIndex(this);
        return ClearanceRuleIn(index, index.Subject(first), index.Subject(second));
    }

    internal static PcbClearanceRule? ClearanceRuleIn(PcbRuleIndex index, PcbScopeSubject a, PcbScopeSubject b)
    {
        var sameNet = a.Net is not null && string.Equals(a.Net, b.Net, StringComparison.OrdinalIgnoreCase);
        foreach (var rule in index.RulesOf<PcbClearanceRule>("Clearance"))
        {
            var fits = rule.NetScope.ToUpperInvariant() switch
            {
                "DIFFERENTNETS" => !sameNet,
                "SAMENET" => sameNet,
                _ => true,
            };
            if (!fits) continue;
            var s1 = PcbScope.Parse(rule.Scope1Expression);
            var s2 = PcbScope.Parse(rule.Scope2Expression);
            if ((s1.Matches(a, index) == true && s2.Matches(b, index) == true) || (s1.Matches(b, index) == true && s2.Matches(a, index) == true))
                return (PcbClearanceRule)rule;
        }
        return null;
    }

    /// <summary>
    /// Adds a design rule as Altium's rules editor adds a new one: ahead of the rules of its kind already on the
    /// board (priority 1, theirs each moved down one), so a narrower rule, such as wider tracks for
    /// <c>InNetClass('Power')</c>, wins over the board's broad one. It gets its kind from its type if not set (a
    /// <see cref="PcbWidthRule"/> is a Width rule), a name not already used by its kind (its kind, then
    /// <c>_1</c>, <c>_2</c> and so on), and a fresh unique id.
    /// </summary>
    /// <param name="rule">The rule.</param>
    public void AddRuleFirst(PcbRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (string.IsNullOrEmpty(rule.RuleKind))
            rule.RuleKind = KindOf(rule) ?? throw new ArgumentException("Set the rule's RuleKind: a plain PcbRule has no kind of its own.", nameof(rule));
        var sameKind = _rules.Where(r => string.Equals(r.RuleKind, rule.RuleKind, StringComparison.OrdinalIgnoreCase)).ToList();
        var stem = string.IsNullOrEmpty(rule.Name) ? rule.RuleKind : rule.Name;
        rule.Name = FreeRuleName(stem);
        if (string.IsNullOrEmpty(rule.UniqueId)) rule.UniqueId = AltiumUniqueId.New();
        foreach (var other in sameKind) other.Priority++;
        rule.Priority = 1;
        _rules.Add(rule);
    }

    // A name no rule has: the one given, or it with a number after it.
    private string FreeRuleName(string stem)
    {
        var name = stem;
        for (var n = 1; _rules.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
            name = stem + "_" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    internal static string? KindOf(PcbRule rule) => rule switch
    {
        PcbClearanceRule => "Clearance",
        PcbComponentClearanceRule => "ComponentClearance",
        PcbWidthRule => "Width",
        PcbDiffPairsRoutingRule => "DiffPairsRouting",
        PcbUnRoutedNetRule => "UnRoutedNet",
        PcbHoleSizeRule => "HoleSize",
        PcbHoleToHoleClearanceRule => "HoleToHoleClearance",
        PcbMinimumAnnularRingRule => "MinimumAnnularRing",
        PcbMinimumSolderMaskSliverRule => "MinimumSolderMaskSliver",
        PcbSilkToSolderMaskClearanceRule => "SilkToSolderMaskClearance",
        PcbSilkToSilkClearanceRule => "SilkToSilkClearance",
        PcbHeightRule => "Height",
        PcbLayerPairsRule => "LayerPairs",
        PcbLengthRule => "Length",
        PcbMatchedLengthsRule => "MatchedLengths",
        PcbNetAntennaeRule => "NetAntennae",
        PcbFanoutControlRule => "FanoutControl",
        PcbAssemblyTestpointRule => "AssemblyTestpoint",
        PcbFabricationTestpointRule => "FabricationTestpoint",
        PcbFabricationTestPointUsageRule => "FabricationTestPointUsage",
        PcbSignalStimulusRule => "SignalStimulus",
        PcbPlaneClearanceRule => "PlaneClearance",
        PcbPlaneConnectRule => "PlaneConnect",
        PcbPolygonConnectRule => "PolygonConnect",
        PcbReturnPathRule => "ReturnPath",
        PcbRoutingCornersRule => "RoutingCorners",
        PcbRoutingLayersRule => "RoutingLayers",
        PcbRoutingPriorityRule => "RoutingPriority",
        PcbRoutingTopologyRule => "RoutingTopology",
        PcbRoutingViasRule => "RoutingVias",
        PcbShortCircuitRule => "ShortCircuit",
        PcbSolderMaskExpansionRule => "SolderMaskExpansion",
        PcbPasteMaskExpansionRule => "PasteMaskExpansion",
        PcbSupplyNetsRule => "SupplyNets",
        _ => null,
    };
}
