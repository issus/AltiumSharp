using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// One line of a board's ratsnest: a connection Altium Designer draws between two pieces of a net's copper that
/// the net's copper does not yet join. A board keeps them in its <c>Connections6</c> storage and Altium shows
/// them as it finds them there, so they have to follow the pads they join; see <see cref="PcbDocument.Connections"/>.
/// </summary>
public sealed class PcbConnection
{
    // The layer of the connection lines themselves, Altium's connect layer.
    private const byte ConnectLayer = 75;

    internal PcbConnection(string? net, ushort netIndex, CoordPoint start, int startLayer, CoordPoint end, int endLayer, byte[]? record = null)
    {
        Net = net;
        NetIndex = netIndex;
        Start = start;
        StartLayer = startLayer;
        End = end;
        EndLayer = endLayer;
        Record = record;
    }

    /// <summary>The net the connection is on.</summary>
    public string? Net { get; internal set; }

    /// <summary>Where it starts: the centre of a pad, or a point on the copper it starts from.</summary>
    public CoordPoint Start { get; }

    /// <summary>The layer of the copper it starts on (74 for a pad on every layer).</summary>
    public int StartLayer { get; }

    /// <summary>Where it ends.</summary>
    public CoordPoint End { get; }

    /// <summary>The layer of the copper it ends on.</summary>
    public int EndLayer { get; }

    /// <summary>The net's index as stored, for a connection on no net the board names.</summary>
    internal ushort NetIndex { get; }

    // The record as read (its fields past the ones modeled kept as they were).
    internal byte[]? Record { get; }

    /// <inheritdoc />
    public override string ToString() =>
        $"{Net ?? "No Net"}: ({Start.X.ToMils():0.##}, {Start.Y.ToMils():0.##}) to ({End.X.ToMils():0.##}, {End.Y.ToMils():0.##}) mil";

    // A record of Connections6: the common primitive head (connect layer, flags, net, no polygon or component),
    // the two ends, the layer of each end, and the same two layers as layer ids.
    internal static PcbConnection? FromRecord(byte[] record, Func<int, string?> netName)
    {
        if (record.Length < 31) return null;
        var net = BitConverter.ToUInt16(record, 3);
        return new PcbConnection(netName(net), net,
            new CoordPoint(Coord.FromRaw(BitConverter.ToInt32(record, 13)), Coord.FromRaw(BitConverter.ToInt32(record, 17))), record[29],
            new CoordPoint(Coord.FromRaw(BitConverter.ToInt32(record, 21)), Coord.FromRaw(BitConverter.ToInt32(record, 25))), record[30],
            record);
    }

    internal byte[] ToRecord(ushort netIndex)
    {
        if (Record is { } read)
        {
            var copy = (byte[])read.Clone();
            BitConverter.TryWriteBytes(copy.AsSpan(3), netIndex);
            return copy;
        }

        var r = new byte[43];
        r[0] = ConnectLayer;
        r[1] = 0x0C;                                             // the flags Altium gives every connection
        BitConverter.TryWriteBytes(r.AsSpan(3), netIndex);
        r.AsSpan(5, 8).Fill(0xFF);                               // no polygon, no component
        BitConverter.TryWriteBytes(r.AsSpan(13), Start.X.ToRaw());
        BitConverter.TryWriteBytes(r.AsSpan(17), Start.Y.ToRaw());
        BitConverter.TryWriteBytes(r.AsSpan(21), End.X.ToRaw());
        BitConverter.TryWriteBytes(r.AsSpan(25), End.Y.ToRaw());
        r[29] = (byte)StartLayer;
        r[30] = (byte)EndLayer;
        r[31] = 0x10;                                            // as Altium writes them
        r[33] = 0x03;
        r[34] = 0x01;
        BitConverter.TryWriteBytes(r.AsSpan(35), PcbLibWriter.V7LayerId(StartLayer));
        BitConverter.TryWriteBytes(r.AsSpan(39), PcbLibWriter.V7LayerId(EndLayer));
        return r;
    }
}
