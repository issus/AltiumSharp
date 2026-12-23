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
            }).ToList();
        }
    }

    private PcbRuleConstraint ConstraintOf(PcbRule rule, PcbRuleIndex index)
    {
        switch (rule)
        {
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
                    ByLayer = ByLayer(w.LayerWidths, "WIDTH", index),
                    Impedance = w is { ImpedanceProfileDriven: true, ImpedanceProfileValue: > 0 } ? w.ImpedanceProfileValue : null,
                    Profile = w.ImpedanceProfileDriven ? ProfileName(w.ImpedanceProfileId) : null,
                };
            case PcbDiffPairsRoutingRule d:
                return new PcbRuleConstraint.PairGap(new PcbValueRange(d.MinLimit, d.MostFreqGap, d.MaxLimit))
                {
                    ByLayer = ByLayer(d.LayerValues, "GAP", index),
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
            default:
                return new PcbRuleConstraint.Other(rule.RuleKind, rule.ToParameters());
        }
    }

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
