namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>The layer a primitive moves to when its component is flipped to the other side.</summary>
internal static class PcbComponentFlip
{
    /// <summary>
    /// The angles of an arc mirrored left-right: it runs counter-clockwise from 180° − end to 180° − start,
    /// with the same sweep (a full circle stays a full circle).
    /// </summary>
    public static (double Start, double End) MirrorArc(double start, double end)
    {
        var sweep = end - start;
        sweep = sweep is > 0 and <= 360 ? sweep : PcbRotation.Normalize360(sweep);
        if (sweep == 0 && end != start) sweep = 360;
        var newStart = PcbRotation.Normalize360(180 - end);
        var newEnd = newStart + sweep;
        return (newStart, sweep < 360 && newEnd >= 360 ? newEnd - 360 : newEnd);
    }

    public static int OppositeLayer(int layer, PcbMechanicalLayers? mechanical) => layer switch
    {
        1 => 32, 32 => 1,     // top / bottom copper
        33 => 34, 34 => 33,   // overlay
        35 => 36, 36 => 35,   // paste
        37 => 38, 38 => 37,   // solder mask
        _ => PcbMechanicalLayer.NumberOf(layer) is { } number && mechanical?.PairOf(number) is { } pair
            ? pair.Opposite(layer) ?? layer
            : layer,
    };
}
