using System.Globalization;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// The board's design rules as the format-neutral PcbDesignRule describes them.
public sealed partial class PcbDocument
{
    IReadOnlyList<PcbDesignRule> IPcbDocument.DesignRules
    {
        get
        {
            var index = new PcbRuleIndex(this);
            return _rules.Select(r => new PcbDesignRule(r.Name, ConstraintOf(r, index), PcbScope.Parse(r.Scope1Expression).ToShared(index))
            {
                SecondScope = PcbScope.Parse(r.Scope2Expression).ToShared(index),
                Priority = r.Priority,
                Enabled = r.Enabled,
                Comment = r.Comment.Length > 0 ? r.Comment : null,
            }).ToList();
        }
    }

    private PcbRuleConstraint ConstraintOf(PcbRule rule, PcbRuleIndex index)
    {
        switch (rule)
        {
            // A distance between parts of one net is not what the shared Clearance is.
            case PcbClearanceRule when string.Equals(rule.NetScope, "SameNet", StringComparison.OrdinalIgnoreCase):
                return new PcbRuleConstraint.Other(rule.RuleKind, SettingsOf(rule));
            // The distance to the board's edge is a rule of its own kind with a clearance rule's settings.
            case PcbClearanceRule c when string.Equals(rule.RuleKind, "BoardOutlineClearance", StringComparison.OrdinalIgnoreCase):
                return new PcbRuleConstraint.EdgeClearance(c.LargestGap);
            case PcbClearanceRule c when string.Equals(rule.RuleKind, "Clearance", StringComparison.OrdinalIgnoreCase):
                return new PcbRuleConstraint.Clearance(c.Gap)
                {
                    ByKind = c.KindGaps().Select(g => (First: KindOf(g.First), Second: KindOf(g.Second), g.Gap))
                        .Where(g => g is { First: not null, Second: not null })
                        .Select(g => new PcbRuleConstraint.KindClearance(g.First!.Value, g.Second!.Value, g.Gap)).ToList(),
                    IgnoresPadsInOneComponent = c.IgnorePadToPadClearanceInFootprint,
                };
            case PcbWidthRule w:
                return new PcbRuleConstraint.TrackWidth(new PcbValueRange(w.MinLimit, w.PreferredWidth, w.MaxLimit))
                {
                    ByLayer = Filled(ByLayer(w.LayerWidths, "WIDTH", index), w.MinLimit, w.PreferredWidth, w.MaxLimit),
                    Impedance = w is { ImpedanceProfileDriven: true, ImpedanceProfileValue: > 0 } ? w.ImpedanceProfileValue : null,
                    Profile = w.ImpedanceProfileDriven ? ProfileName(w.ImpedanceProfileId) : null,
                };
            case PcbDiffPairsRoutingRule d:
                return new PcbRuleConstraint.PairGap(new PcbValueRange(d.MinLimit, d.MostFreqGap, d.MaxLimit))
                {
                    ByLayer = Filled(ByLayer(d.LayerValues, "GAP", index), d.MinLimit, d.MostFreqGap, d.MaxLimit),
                    WidthByLayer = ByLayer(d.LayerValues, "WIDTH", index),
                    MaxUncoupledLength = d.HasMaxUncoupledLength ? d.MaxUncoupledLength : null,
                    Impedance = d is { ImpedanceProfileDriven: true, ImpedanceProfileValue: > 0 } ? d.ImpedanceProfileValue : null,
                    Profile = d.ImpedanceProfileDriven ? ProfileName(d.ImpedanceProfileId) : null,
                };
            case PcbRoutingViasRule v:
                return new PcbRuleConstraint.ViaSize(new PcbValueRange(v.MinWidth, v.Width, v.MaxWidth), new PcbValueRange(v.MinHoleWidth, v.HoleWidth, v.MaxHoleWidth));
            case PcbRoutingLayersRule l:
                return new PcbRuleConstraint.RoutingLayers(l.LayerEnabled.Where(e => e.Value)
                    .SelectMany(e => index.LayersNamed(e.Key.EndsWith("_V5", StringComparison.OrdinalIgnoreCase) ? e.Key[..^3] : e.Key))
                    .Where(index.CopperLayers.Contains).Distinct().OrderBy(id => Array.IndexOf(index.CopperLayers, id)).ToList());
            case PcbHoleToHoleClearanceRule h:
                return new PcbRuleConstraint.HoleToHole(h.Gap);
            case PcbHoleSizeRule { AbsoluteValues: true } h:
                return new PcbRuleConstraint.HoleSize(h.MinLimit, h.MaxLimit);
            case PcbMinimumAnnularRingRule a:
                return new PcbRuleConstraint.AnnularRing(a.MinimumRing);
            case PcbLengthRule l:
                return new PcbRuleConstraint.Length(l.MinLimit, l.MaxLimit);
            case PcbMatchedLengthsRule m:
                return new PcbRuleConstraint.MatchedLength(m.Tolerance)
                {
                    DelayTolerance = m.UseDelayUnits ? m.DelayTolerance : null, BetweenNets = m.CheckOthers,
                    WithinPairs = m.CheckNetsInDiffPair, BetweenPairs = m.CheckDiffPairVsDiffPair,
                };
            case PcbComponentClearanceRule c:
                return new PcbRuleConstraint.ComponentClearance(c.Gap) { VerticalGap = c.VerticalGap };
            case PcbHeightRule h:
                return new PcbRuleConstraint.ComponentHeight(h.MinHeight, h.MaxHeight);
            case PcbSupplyNetsRule s:
                return new PcbRuleConstraint.Supply(s.Voltage);
            case PcbUnRoutedNetRule:
                return new PcbRuleConstraint.FullyRouted();
            case PcbRoutingTopologyRule { Topology: "Shortest" }:
                return new PcbRuleConstraint.Topology(PcbTopology.Shortest);
            case PcbRoutingTopologyRule { Topology: "Daisy_Simple" }:
                return new PcbRuleConstraint.Topology(PcbTopology.DaisyChain);
            case PcbReturnPathRule p:
                return new PcbRuleConstraint.ReturnPath(p.MinGap) { Profile = ProfileName(p.ImpedanceProfileId), IgnoresOwnOpenings = p.ExcludePadViaVoids };
            default:
                return new PcbRuleConstraint.Other(rule.RuleKind, SettingsOf(rule));
        }
    }

    private static Dictionary<string, string> SettingsOf(PcbRule rule)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in rule.IsModeled ? rule.ParametersToWrite() : rule.RawParametersToWrite()) settings[key] = value;
        return settings;
    }

    // Altium leaves out a layer's value where it is the rule's own.
    private static Dictionary<int, PcbValueRange> Filled(Dictionary<int, PcbValueRange> byLayer, Coord min, Coord preferred, Coord max) =>
        byLayer.ToDictionary(e => e.Key, e => new PcbValueRange(
            e.Value.Min > Coord.Zero ? e.Value.Min : min,
            e.Value.Preferred > Coord.Zero ? e.Value.Preferred : preferred,
            e.Value.Max > Coord.Zero ? e.Value.Max : max));

    void IPcbDocument.AddDesignRule(PcbDesignRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentException.ThrowIfNullOrEmpty(rule.Name);
        if (rule.Name.Contains('|')) throw new NotSupportedException($"Altium cannot have a rule named {rule.Name}.");
        if (rule.Comment?.Contains('|') == true) throw new NotSupportedException($"Altium cannot have a bar in what is said of a rule, as in {rule.Name}.");
        var index = new PcbRuleIndex(this);
        var (scope, second) = (PcbScope.QueryOf(rule.Scope, index), PcbScope.QueryOf(rule.SecondScope, index));
        var altium = RuleFor(rule.Constraint, index);
        altium.Scope1Expression = scope;
        altium.Scope2Expression = second;
        altium.Enabled = rule.Enabled;
        altium.Priority = Math.Max(1, rule.Priority);
        altium.UniqueId = AltiumUniqueId.New();
        altium.Name = FreeRuleName(rule.Name);
        altium.Comment = rule.Comment ?? "";
        var sameKind = _rules.Where(r => string.Equals(r.RuleKind, altium.RuleKind, StringComparison.OrdinalIgnoreCase)).ToList();
        if (sameKind.Exists(r => r.Priority == altium.Priority))
            foreach (var later in sameKind.Where(r => r.Priority >= altium.Priority)) later.Priority++;
        _rules.Add(altium);
    }

    void IPcbDocument.ChangeDesignRule(string name, PcbRuleConstraint constraint)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(constraint);
        var index = new PcbRuleIndex(this);
        var altium = RuleFor(constraint, index);
        var at = _rules.FindIndex(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(r.RuleKind, altium.RuleKind, StringComparison.OrdinalIgnoreCase));
        if (at < 0) throw new ArgumentException($"The board has no {altium.RuleKind} rule named {name}.", nameof(name));
        // Only the settings the two limits differ in are changed, so that what the shared form does not state stays.
        var old = _rules[at];
        var before = SettingsOf(RuleFor(ConstraintOf(old, index), index));
        var after = SettingsOf(altium);
        var settings = (old.IsModeled ? old.ParametersToWrite() : old.RawParametersToWrite()).ToList();
        foreach (var key in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(before.GetValueOrDefault(key), after.GetValueOrDefault(key), StringComparison.Ordinal)) continue;
            var i = settings.FindIndex(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
            if (!after.TryGetValue(key, out var value)) { if (i >= 0) settings.RemoveAt(i); }
            else if (i >= 0) settings[i] = new(settings[i].Key, value);
            else settings.Add(new(key, value));
        }
        _rules[at] = PcbRule.From(old.RuleKind, settings);
        _rules[at].RawLeader = old.RawLeader;
    }

    bool IPcbDocument.RemoveDesignRule(string name) => _rules.RemoveAll(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;

    // The Altium rule that states a limit, with its kind and settings; ConstraintOf the other way round.
    private PcbRule RuleFor(PcbRuleConstraint constraint, PcbRuleIndex index)
    {
        PcbRule rule = constraint switch
        {
            PcbRuleConstraint.Clearance c => new PcbClearanceRule
            {
                Gap = c.Gap, GenericClearance = c.Gap, NetScope = "DifferentNets", IgnorePadToPadClearanceInFootprint = c.IgnoresPadsInOneComponent,
                ObjectClearances = string.Join(';', c.ByKind.SelectMany(k => MatrixKinds(k.First).SelectMany(first => MatrixKinds(k.Second)
                    .Select(other => $"ClearanceObj_{first}-ClearanceObj_{other}:{k.Gap.ToRaw().ToString(CultureInfo.InvariantCulture)}"))).Distinct()),
            },
            PcbRuleConstraint.EdgeClearance e => new PcbClearanceRule { RuleKind = "BoardOutlineClearance", Gap = e.Gap, GenericClearance = e.Gap, NetScope = "DifferentNets" },
            PcbRuleConstraint.TrackWidth w => WidthRule(w),
            PcbRuleConstraint.PairGap g => PairRule(g),
            PcbRuleConstraint.ViaSize { Diameter: var d, Hole: var h } when (Whole(d), Whole(h)) is var (dw, hw) => new PcbRoutingViasRule
            {
                MinWidth = dw.Min, Width = dw.Preferred, MaxWidth = dw.Max, MinHoleWidth = hw.Min, HoleWidth = hw.Preferred, MaxHoleWidth = hw.Max,
            },
            PcbRuleConstraint.RoutingLayers l => LayersRule(l),
            PcbRuleConstraint.HoleToHole h => new PcbHoleToHoleClearanceRule { Gap = h.Gap, AllowStackedMicrovias = true },
            PcbRuleConstraint.HoleSize h => new PcbHoleSizeRule { AbsoluteValues = true, MinLimit = h.Min, MaxLimit = h.Max, MinPercent = 20, MaxPercent = 80 },
            PcbRuleConstraint.AnnularRing a => new PcbMinimumAnnularRingRule { MinimumRing = a.Width },
            PcbRuleConstraint.Length l => new PcbLengthRule { MinLimit = l.Min, MaxLimit = l.Max },
            PcbRuleConstraint.MatchedLength m => new PcbMatchedLengthsRule
            {
                Tolerance = m.Tolerance, UseDelayUnits = m.DelayTolerance is not null, DelayTolerance = m.DelayTolerance ?? 0,
                CheckOthers = m.BetweenNets, CheckNetsInDiffPair = m.WithinPairs, CheckDiffPairVsDiffPair = m.BetweenPairs, CheckXSignals = m.BetweenNets,
            },
            PcbRuleConstraint.Topology t => new PcbRoutingTopologyRule { Topology = t.Order == PcbTopology.DaisyChain ? "Daisy_Simple" : "Shortest" },
            // Altium's rule takes the layers from an impedance profile, and does without none.
            PcbRuleConstraint.ReturnPath { Profile: { } p } r when ProfileId(p) is { } id => new PcbReturnPathRule { ImpedanceProfileId = id, MinGap = r.Margin, ExcludePadViaVoids = r.IgnoresOwnOpenings },
            PcbRuleConstraint.ReturnPath r => throw new NotSupportedException(r.Profile is null
                ? "Altium's return path rule needs an impedance profile, to tell which layers return currents run in."
                : $"The board has no impedance profile {r.Profile}, which its return path rule needs."),
            PcbRuleConstraint.ComponentClearance c => new PcbComponentClearanceRule { Gap = c.Gap, VerticalGap = c.VerticalGap ?? c.Gap, CollisionCheckMode = 3 },
            PcbRuleConstraint.ComponentHeight h => new PcbHeightRule { MinHeight = h.Min, MaxHeight = h.Max, PreferredHeight = h.Max },
            PcbRuleConstraint.Supply s => new PcbSupplyNetsRule { Voltage = s.Voltage },
            PcbRuleConstraint.FullyRouted => new PcbUnRoutedNetRule(),
            // Another kind of Altium rule, with its settings as they were. Altium crashes on a rule of a kind it does not know.
            PcbRuleConstraint.Other o when PcbRuleLeaders.TryGet(o.Kind, out _) && o.Values.GetValueOrDefault("RULEKIND") == o.Kind => PcbRule.From(o.Kind, o.Values.ToList()),
            PcbRuleConstraint.Other o => throw new NotSupportedException($"Altium has no rule of the kind {o.Kind}."),
            _ => throw new NotSupportedException($"Altium has no rule for {constraint}."),
        };
        if (rule.RuleKind.Length == 0) rule.RuleKind = KindOf(rule)!;
        return rule;

        // What a range leaves out is its preferred value, or the nearest it gives.
        static PcbValueRange Whole(PcbValueRange r)
        {
            var preferred = r.Preferred > Coord.Zero ? r.Preferred : r.Min > Coord.Zero ? r.Min : r.Max;
            return new PcbValueRange(r.Min > Coord.Zero ? r.Min : preferred, preferred, r.Max > Coord.Zero ? r.Max : preferred);
        }

        void Layers(List<KeyValuePair<string, Coord>> values, IReadOnlyDictionary<int, PcbValueRange> byLayer, string what)
        {
            // Altium gives widths and gaps for the signal layers only.
            foreach (var (layer, range) in byLayer.Where(e => e.Key is >= 1 and <= 32).OrderBy(e => e.Key))
            {
                var name = layer == 1 ? "TOPLAYER" : layer == 32 ? "BOTTOMLAYER" : $"MIDLAYER{layer - 1}";
                var whole = Whole(range);
                values.Add(new($"{name}_MIN{what}", whole.Min));
                values.Add(new($"{name}_MAX{what}", whole.Max));
                values.Add(new($"{name}_PREF{what}", whole.Preferred));
            }
        }

        PcbWidthRule WidthRule(PcbRuleConstraint.TrackWidth w)
        {
            var whole = Whole(w.Width);
            var id = ProfileId(w.Profile);
            var result = new PcbWidthRule
            {
                MinLimit = whole.Min, PreferredWidth = whole.Preferred, MaxLimit = whole.Max,
                HasImpedanceProfile = id is not null, ImpedanceProfileDriven = id is not null, ImpedanceProfileId = id ?? "", ImpedanceProfileValue = w.Impedance ?? 0,
            };
            if (id is not null && w.Impedance is { } ohms) (result.HasImpedance, result.MinImpedance, result.MaxImpedance, result.FavoredImpedance) = (true, ohms, ohms, ohms);
            Layers(result.LayerWidths, w.ByLayer, "WIDTH");
            return result;
        }

        PcbDiffPairsRoutingRule PairRule(PcbRuleConstraint.PairGap g)
        {
            var whole = Whole(g.Gap);
            var id = ProfileId(g.Profile);
            var result = new PcbDiffPairsRoutingRule
            {
                MinLimit = whole.Min, MostFreqGap = whole.Preferred, MaxLimit = whole.Max,
                HasMaxUncoupledLength = g.MaxUncoupledLength is not null, MaxUncoupledLength = g.MaxUncoupledLength ?? Coord.Zero,
                HasImpedanceProfile = id is not null, ImpedanceProfileDriven = id is not null, ImpedanceProfileId = id ?? "", ImpedanceProfileValue = g.Impedance ?? 0,
            };
            Layers(result.LayerValues, g.ByLayer, "GAP");
            Layers(result.LayerValues, g.WidthByLayer, "WIDTH");
            return result;
        }

        // Every signal layer Altium has is named; one this board is without stays open, as Altium's own rule has it.
        PcbRoutingLayersRule LayersRule(PcbRuleConstraint.RoutingLayers l)
        {
            var result = new PcbRoutingLayersRule();
            for (var layer = 1; layer <= 32; layer++)
                result.LayerEnabled.Add(new(layer == 1 ? "TOP LAYER" : layer == 32 ? "BOTTOM LAYER" : $"MID LAYER {layer - 1}",
                    l.Layers.Contains(layer) || !index.CopperLayers.Contains(layer)));
            return result;
        }
    }

    // The board's own id of the impedance profile of a name; null when it has none, and the widths then stand by themselves.
    private string? ProfileId(string? name)
    {
        for (var i = 0; name is not null && Board6($"V9_IMPEDANCEPROFILE{i}_ID") is { } id; i++)
            if (string.Equals(name, id, StringComparison.OrdinalIgnoreCase) || string.Equals(name, Board6($"V9_IMPEDANCEPROFILE{i}_NAME"), StringComparison.OrdinalIgnoreCase))
                return id;
        return null;
    }

    private static string[] MatrixKinds(PcbScopeTest kind) => kind switch
    {
        PcbScopeTest.Track => ["Track"],
        PcbScopeTest.Arc => ["Arc"],
        PcbScopeTest.Via => ["Via"],
        PcbScopeTest.ThroughHolePad => ["THPad"],
        PcbScopeTest.SmdPad => ["SMDPad"],
        PcbScopeTest.Pad => ["SMDPad", "THPad"],
        PcbScopeTest.Fill => ["Fill"],
        PcbScopeTest.Zone => ["Poly"],
        PcbScopeTest.Region => ["Region"],
        PcbScopeTest.Text => ["Text"],
        PcbScopeTest.Hole => ["Hole"],
        _ => throw new NotSupportedException($"Altium's clearance matrix has no {kind}."),
    };

    // The clearance matrix's kinds of object.
    private static PcbScopeTest? KindOf(string matrixKind) => matrixKind.ToUpperInvariant() switch
    {
        "TRACK" => PcbScopeTest.Track,
        "ARC" => PcbScopeTest.Arc,
        "VIA" => PcbScopeTest.Via,
        "THPAD" => PcbScopeTest.ThroughHolePad,
        "SMDPAD" => PcbScopeTest.SmdPad,
        "FILL" => PcbScopeTest.Fill,
        "POLY" => PcbScopeTest.Zone,
        "REGION" => PcbScopeTest.Region,
        "TEXT" => PcbScopeTest.Text,
        "HOLE" => PcbScopeTest.Hole,
        _ => null,
    };

    // A rule's values for single layers, from keys such as TOPLAYER_MINWIDTH and MIDLAYER1_PREFGAP.
    internal static Dictionary<int, PcbValueRange> ByLayer(IEnumerable<KeyValuePair<string, Coord>> values, string what, PcbRuleIndex index)
    {
        var result = new Dictionary<int, PcbValueRange>();
        foreach (var (key, value) in values)
        {
            var bar = key.LastIndexOf('_');
            if (bar <= 0 || !key.EndsWith(what, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var layer in index.LayersNamed(key[..bar]).Where(index.CopperLayers.Contains))
            {
                var range = result.GetValueOrDefault(layer);
                result[layer] = key[(bar + 1)..^what.Length].ToUpperInvariant() switch
                {
                    "MIN" => range with { Min = value },
                    "MAX" => range with { Max = value },
                    "PREF" => range with { Preferred = value },
                    _ => range,
                };
            }
        }
        return result;
    }
}
