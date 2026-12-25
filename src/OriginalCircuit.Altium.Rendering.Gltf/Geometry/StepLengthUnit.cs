using OriginalCircuit.Mech.STEP.Core;
using OriginalCircuit.Mech.STEP.Schema;

namespace OriginalCircuit.Altium.Rendering.Gltf.Geometry;

/// <summary>
/// The length unit of a STEP model. The tessellator gives points in the unit the file is written in,
/// which is usually, but not always, the millimetre.
/// </summary>
internal static class StepLengthUnit
{
    /// <summary>
    /// How many millimetres one unit of the model's coordinates is: 25.4 for a model in inches. The unit is that of
    /// the first representation holding a solid or a surface, else of the first with a unit. 1 when the file states none.
    /// </summary>
    public static double MillimetresPerUnit(StepModel model)
    {
        double? any = null;
        foreach (var representation in model.OfType<Representation>())
        {
            bool shape = representation.Items.Any(i => i is SolidModel or ShellBasedSurfaceModel or FaceBasedSurfaceModel);
            if (!shape && any is not null) continue;
            if (ContextUnit(model, representation) is not { } unit) continue;
            if (shape) return unit;
            any = unit;
        }
        return any ?? 1;
    }

    // A representation's context is a complex instance, of which one record lists the units.
    private static double? ContextUnit(StepModel model, Representation representation)
    {
        if (representation.Entity.Parameters.Count < 3 || representation.Entity.Parameters[2] is not StepReference context) return null;
        if (Record(model, context.Id, "GLOBAL_UNIT_ASSIGNED_CONTEXT") is not { } assigned) return null;
        return assigned.Parameters.OfType<StepList>().SelectMany(l => l.Items).OfType<StepReference>()
            .Select(unit => Millimetres(model, unit.Id, 0)).FirstOrDefault(mm => mm is not null);
    }

    private static double? Millimetres(StepModel model, long unitId, int depth)
    {
        if (depth > 4) return null;                                       // a unit defined by itself
        if (Record(model, unitId, "CONVERSION_BASED_UNIT") is { } conversion)
        {
            if (Record(model, unitId, "LENGTH_UNIT") is null || conversion.Parameters.Count < 2
                || conversion.Parameters[1] is not StepReference measureId || model.Resolve<MeasureWithUnit>(measureId.Id) is not { } measure
                || Number(measure.ValueComponent) is not { } factor || factor <= 0 || measure.UnitComponent is not StepReference of)
                return null;
            return factor * Millimetres(model, of.Id, depth + 1);
        }
        if (Record(model, unitId, "SI_UNIT") is not { Parameters.Count: >= 2 } si || si.Parameters[1] is not StepEnumeration { Name: "METRE" }) return null;
        return si.Parameters[0] is StepEnumeration prefix ? Prefix(prefix.Name) * 1000 : 1000;
    }

    private static StepSimpleRecord? Record(StepModel model, long id, string keyword) =>
        model.Resolve(id)?.Entity.Records.FirstOrDefault(r => r.Keyword == keyword);

    private static double? Number(StepValue? value) => value switch
    {
        StepReal real => real.Value,
        StepInteger integer => integer.Value,
        StepTypedValue { Parameters.Count: 1 } typed => Number(typed.Parameters[0]),
        _ => null,
    };

    private static double? Prefix(string name) => name switch
    {
        "KILO" => 1e3,
        "HECTO" => 1e2,
        "DECA" => 1e1,
        "DECI" => 1e-1,
        "CENTI" => 1e-2,
        "MILLI" => 1e-3,
        "MICRO" => 1e-6,
        "NANO" => 1e-9,
        _ => null,
    };
}
