namespace OriginalCircuit.Altium.Models.Project;

/// <summary>
/// A <see cref="ProjectVariant"/> applied to a compiled <see cref="ProjectHierarchy"/>: which physical
/// components it fits, which it replaces with an alternate part, and the parameter values it changes.
/// Made by <see cref="ProjectHierarchy.ApplyVariant(ProjectVariant)"/>.
/// </summary>
/// <remarks>
/// A variation is matched to its component by instance path (<see cref="ProjectVariation.UniqueId"/>),
/// which tells the channels of a repeated sheet apart, and by physical designator when the path is
/// missing or matches nothing. A parameter change is matched by physical designator, as Altium stores it.
/// A variant changes what is assembled, not the connectivity: a part that is not fitted stays in the
/// netlist and on the board, as it does in Altium.
/// </remarks>
public sealed class VariantView
{
    private readonly Dictionary<PhysicalComponent, ProjectVariation> _variations = new();
    private readonly Dictionary<(string Designator, string Parameter), string> _parameters =
        new(new DesignatorParameterComparer());

    internal VariantView(ProjectHierarchy hierarchy, ProjectVariant variant)
    {
        Hierarchy = hierarchy;
        Variant = variant;

        var unmatched = new List<ProjectVariation>();
        foreach (var variation in variant.Variations)
        {
            var component = (string.IsNullOrEmpty(variation.UniqueId) ? null : hierarchy.FindComponentByUniqueIdPath(variation.UniqueId))
                ?? (string.IsNullOrEmpty(variation.Designator) ? null : hierarchy.FindComponent(variation.Designator));
            if (component is null)
                unmatched.Add(variation);
            else
                _variations[component] = variation;
        }
        UnmatchedVariations = unmatched;

        var unmatchedParameters = new List<ProjectParameterVariation>();
        foreach (var change in variant.ParameterVariations)
        {
            if (hierarchy.FindComponent(change.Designator) is null)
                unmatchedParameters.Add(change);
            else
                _parameters[(change.Designator.Trim(), change.ParameterName)] = change.VariantValue;
        }
        UnmatchedParameterVariations = unmatchedParameters;
    }

    /// <summary>The hierarchy the variant is applied to.</summary>
    public ProjectHierarchy Hierarchy { get; }

    /// <summary>The variant.</summary>
    public ProjectVariant Variant { get; }

    /// <summary>The variations whose component is not in the hierarchy (by instance path or designator).</summary>
    public IReadOnlyList<ProjectVariation> UnmatchedVariations { get; }

    /// <summary>The parameter changes whose designator is not in the hierarchy.</summary>
    public IReadOnlyList<ProjectParameterVariation> UnmatchedParameterVariations { get; }

    /// <summary>The physical components the variant fits: every component except those it marks not fitted.</summary>
    public IReadOnlyList<PhysicalComponent> FittedComponents => Hierarchy.Components.Where(IsFitted).ToList();

    /// <summary>The variation the variant gives a component, or <c>null</c> when it is fitted as designed.</summary>
    public ProjectVariation? GetVariation(PhysicalComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return _variations.GetValueOrDefault(component);
    }

    /// <summary>Whether the variant fits the component (it is not marked <see cref="VariationKind.NotFitted"/>).</summary>
    public bool IsFitted(PhysicalComponent component) => GetVariation(component)?.Kind != VariationKind.NotFitted;

    /// <summary>
    /// A parameter of the component in this variant: the variant's value when it changes the parameter,
    /// otherwise <see cref="PhysicalComponent.GetParameterValue"/>.
    /// </summary>
    public string? GetParameterValue(PhysicalComponent component, string name)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(name);
        return _parameters.TryGetValue((component.Designator, name), out var value)
            ? value
            : component.GetParameterValue(name);
    }

    /// <summary>
    /// The component's comment in this variant: the variant's <c>Comment</c> value when it changes it
    /// (a <c>=Name</c> value is resolved through <see cref="GetParameterValue"/>), otherwise <see cref="PhysicalComponent.Comment"/>.
    /// </summary>
    public string? GetComment(PhysicalComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (!_parameters.TryGetValue((component.Designator, "Comment"), out var comment))
            return component.Comment;
        return comment.StartsWith('=') ? GetParameterValue(component, comment[1..]) ?? comment : comment;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Variant.Description} ({_variations.Count} variation(s))";

    private sealed class DesignatorParameterComparer : IEqualityComparer<(string Designator, string Parameter)>
    {
        public bool Equals((string Designator, string Parameter) x, (string Designator, string Parameter) y) =>
            string.Equals(x.Designator, y.Designator, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Parameter, y.Parameter, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Designator, string Parameter) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Designator),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Parameter));
    }
}
