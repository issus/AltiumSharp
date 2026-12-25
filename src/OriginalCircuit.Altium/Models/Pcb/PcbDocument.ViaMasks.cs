using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    /// <summary>
    /// Gives vias the solder mask the board's SolderMaskExpansion rules ask for, as Altium does: where the rule for a via is tented, mask
    /// covers it on both sides, otherwise it is open by the rule's expansion. A via whose mask is set by hand
    /// (<see cref="PcbVia.SolderMaskExpansionMode"/> is not 1) stays as it is, and so does one no rule applies to.
    /// Vias made by <see cref="PcbRoute.Via"/> and by the shared board interface have this already; those made with
    /// <c>new PcbVia</c> and <see cref="AddVia"/> do not.
    /// </summary>
    /// <param name="vias">The vias, with their nets set; null for all on the board.</param>
    /// <returns>How many of them were otherwise.</returns>
    public int ApplyMaskRules(IEnumerable<PcbVia>? vias = null)
    {
        var index = new PcbRuleIndex(this);
        return (vias ?? _vias).Count(via => via.SolderMaskExpansionMode == 1 && RuleIn<PcbSolderMaskExpansionRule>(index, via) is { } rule && via.MaskBy(rule));
    }

    /// <summary>
    /// Gives a new via the mask its rule asks for. Where that leaves it open, and most of the board's vias are covered otherwise than by a
    /// rule, it is covered like them.
    /// </summary>
    internal void MaskNew(PcbVia via)
    {
        var rule = RuleIn<PcbSolderMaskExpansionRule>(new PcbRuleIndex(this), via);
        if (rule is not null) via.MaskBy(rule);
        if (rule is { IsTentingTop: true }) return;
        var (all, covered) = (0, 0);
        PcbVia? pattern = null;
        foreach (var other in _vias)
        {
            if (ReferenceEquals(other, via) || other.ComponentIndex >= 0) continue;
            all++;
            if (!other.IsTentingTop || !other.IsTentingBottom || rule is not null && other.SolderMaskExpansionMode == 1) continue;
            covered++;
            pattern ??= other;
        }
        if (pattern is not null && 2 * covered > all) via.MaskLike(pattern);
    }
}
