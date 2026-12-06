using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium;

/// <summary>
/// Converts an Altium schematic line width (<see cref="SchLineWidth"/>, stored as the <c>LINEWIDTH</c> index
/// 0=Smallest, 1=Small, 2=Medium, 3=Large) to the width it is drawn at: Smallest is a hairline (zero width, drawn at
/// the minimum a device can show), Small 10 mils, Medium 30 mils and Large 50 mils: 1, 3 and 5 schematic units.
/// </summary>
internal static class AltiumLineWidthHelper
{
    private static readonly Coord[] LineWidths =
    {
        Coord.Zero,         // 0 = Smallest (hairline)
        Coord.FromMils(10), // 1 = Small
        Coord.FromMils(30), // 2 = Medium
        Coord.FromMils(50)  // 3 = Large
    };

    /// <summary>
    /// Converts a <c>LINEWIDTH</c> index to the width it is drawn at. An index outside 0-3 is drawn as Small.
    /// </summary>
    public static Coord IndexToCoord(int index) =>
        index >= 0 && index < LineWidths.Length ? LineWidths[index] : LineWidths[(int)SchLineWidth.Small];

    /// <summary>Converts a <see cref="SchLineWidth"/> to the width it is drawn at.</summary>
    public static Coord ToCoord(SchLineWidth width) => IndexToCoord((int)width);
}
