using System.Globalization;
using OriginalCircuit.Altium.Models.Project;

namespace OriginalCircuit.Altium.Connectivity.Internal;

/// <summary>
/// Reads Altium's net-identifier-scope setting from a project's <c>[Design]</c> section: the
/// <c>HierarchyMode</c> key, Altium's <c>TFlattenMode</c> (0 Automatic, 1 Flat, 2 Hierarchical, 3 Global,
/// 4 Strict Hierarchical), or a <c>NetIdentifierScope</c> key with the same values. Defaults to
/// <see cref="NetIdentifierScope.Automatic"/>. (<c>NameNetsHierarchically</c> is how nets are named, not
/// their scope.)
/// </summary>
internal static class NetIdentifierScopeReader
{
    public static NetIdentifierScope Read(AltiumProject project)
    {
        var design = project.GetSection("Design");
        if (design is null)
            return NetIdentifierScope.Automatic;

        foreach (var key in new[] { "HierarchyMode", "NetIdentifierScope" })
        {
            var raw = design.Get(key);
            if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                return FromFlattenMode(n);
        }

        return NetIdentifierScope.Automatic;
    }

    /// <summary>The scope for a <c>TFlattenMode</c> value; Automatic for one Altium does not define.</summary>
    public static NetIdentifierScope FromFlattenMode(int value) => value switch
    {
        1 => NetIdentifierScope.Flat,
        2 => NetIdentifierScope.Hierarchical,
        3 => NetIdentifierScope.Global,
        4 => NetIdentifierScope.StrictHierarchical,
        _ => NetIdentifierScope.Automatic,
    };

    /// <summary>
    /// Resolves <see cref="NetIdentifierScope.Automatic"/> to a concrete scope: hierarchical when the
    /// design uses sheet symbols, otherwise flat.
    /// </summary>
    public static NetIdentifierScope Resolve(NetIdentifierScope scope, bool hasSheetSymbols) =>
        scope != NetIdentifierScope.Automatic
            ? scope
            : hasSheetSymbols ? NetIdentifierScope.Hierarchical : NetIdentifierScope.Flat;
}
