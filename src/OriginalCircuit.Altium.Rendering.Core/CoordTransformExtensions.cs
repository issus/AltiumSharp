using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Rendering;

/// <summary>
/// Altium-specific extension methods for <see cref="CoordTransform"/>.
/// </summary>
public static class CoordTransformExtensions
{
    /// <summary>
    /// Maps an Altium schematic line-width index (<see cref="SchLineWidth"/>: 0=Smallest, 1=Small, 2=Medium,
    /// 3=Large) to a screen pixel width. Small, Medium and Large are real widths of 10, 30 and 50 mils scaled by
    /// the current zoom; Smallest is a hairline. Every width has a 1px floor so thin lines stay visible when zoomed out,
    /// as Altium draws them. An index outside 0-3 is drawn as Small.
    /// </summary>
    public static double MapLineWidthEnum(this CoordTransform transform, int lineWidthEnum)
    {
        double mils = lineWidthEnum switch
        {
            (int)SchLineWidth.Smallest => 0.0,
            (int)SchLineWidth.Medium => 30.0,
            (int)SchLineWidth.Large => 50.0,
            _ => 10.0
        };
        var px = transform.ScaleValue(Coord.FromMils(mils));
        return px < 1.0 ? 1.0 : px;
    }

    /// <summary>
    /// Maps an Altium schematic line width to a screen pixel width (see <see cref="MapLineWidthEnum"/>).
    /// </summary>
    public static double MapLineWidth(this CoordTransform transform, SchLineWidth lineWidth) =>
        transform.MapLineWidthEnum((int)lineWidth);
}
