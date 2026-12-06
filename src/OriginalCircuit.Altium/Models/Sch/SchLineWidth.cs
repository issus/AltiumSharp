namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// The line width of a schematic object, as Altium Designer offers it in the Properties panel and stores it in the
/// <c>LINEWIDTH</c> parameter (Altium's <c>TSize</c>: <c>eZeroSize</c>, <c>eSmall</c>, <c>eMedium</c>, <c>eLarge</c>).
/// </summary>
public enum SchLineWidth
{
    /// <summary>Smallest (value 0): a hairline, drawn one pixel wide at any zoom. The default for rectangles.</summary>
    Smallest = 0,

    /// <summary>Small (value 1): 10 mils, the width Altium also draws pins at. The default for lines, wires and arcs.</summary>
    Small = 1,

    /// <summary>Medium (value 2): 30 mils.</summary>
    Medium = 2,

    /// <summary>Large (value 3): 50 mils.</summary>
    Large = 3
}

/// <summary>Conversions for <see cref="SchLineWidth"/>.</summary>
public static class SchLineWidthExtensions
{
    /// <summary>
    /// The width Altium Designer draws a line of this width at: zero for <see cref="SchLineWidth.Smallest"/> (a
    /// hairline), 10, 30 and 50 mils for Small, Medium and Large. A value outside the four is drawn as Small.
    /// </summary>
    public static OriginalCircuit.Eda.Primitives.Coord ToCoord(this SchLineWidth width) =>
        AltiumLineWidthHelper.ToCoord(width);
}
