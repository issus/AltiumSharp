using OriginalCircuit.Altium.Serialization.Compound;

namespace OriginalCircuit.Altium;

/// <summary>A stream that differs between two Altium files.</summary>
/// <param name="Path">The stream's path in the file, such as <c>Vias6/Data</c>.</param>
/// <param name="FirstLength">Its length in the first file; null when that file does not have it.</param>
/// <param name="SecondLength">Its length in the second file; null when that file does not have it.</param>
/// <param name="FirstDifference">The offset of the first byte that differs, when both have it.</param>
public sealed record AltiumStreamDifference(string Path, int? FirstLength, int? SecondLength, int? FirstDifference)
{
    /// <inheritdoc/>
    public override string ToString() => this switch
    {
        { FirstLength: null } => $"{Path}: only in the second ({SecondLength} bytes)",
        { SecondLength: null } => $"{Path}: only in the first ({FirstLength} bytes)",
        _ => $"{Path}: {FirstLength} and {SecondLength} bytes, different from byte {FirstDifference}",
    };
}

/// <summary>
/// Compares two Altium files stream by stream, for finding what a program changed that it should not have, or did not
/// change that it should have.
/// </summary>
public static class AltiumFileComparison
{
    /// <summary>Compares two files (PcbDoc, PcbLib, SchDoc, SchLib: any compound file).</summary>
    /// <param name="first">One file. It is not closed.</param>
    /// <param name="second">The other. It is not closed.</param>
    /// <returns>The streams that differ or that only one file has, by path. Empty when the two hold the same.</returns>
    public static IReadOnlyList<AltiumStreamDifference> Compare(Stream first, Stream second)
    {
        var a = StreamsOf(first);
        var b = StreamsOf(second);
        var result = new List<AltiumStreamDifference>();
        foreach (var path in a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var one = a.GetValueOrDefault(path);
            var other = b.GetValueOrDefault(path);
            if (one is null || other is null)
                result.Add(new AltiumStreamDifference(path, one?.Length, other?.Length, null));
            else if (one.AsSpan().CommonPrefixLength(other) is var same && (same < one.Length || same < other.Length))
                result.Add(new AltiumStreamDifference(path, one.Length, other.Length, same));
        }
        return result;
    }

    /// <inheritdoc cref="Compare(Stream, Stream)"/>
    /// <param name="firstPath">One file's path.</param>
    /// <param name="secondPath">The other's.</param>
    public static IReadOnlyList<AltiumStreamDifference> Compare(string firstPath, string secondPath)
    {
        using var first = File.OpenRead(firstPath);
        using var second = File.OpenRead(secondPath);
        return Compare(first, second);
    }

    private static Dictionary<string, byte[]> StreamsOf(Stream file)
    {
        using var accessor = CompoundFileAccessor.Open(file, leaveOpen: true);
        var streams = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        void Read(CompoundStorage storage, string path)
        {
            foreach (var entry in accessor.EnumerateChildren(storage))
                if (entry.IsStorage) Read(entry.AsStorage(), path + entry.Name + "/");
                else streams[path + entry.Name] = entry.AsStream().GetData();
        }
        Read(accessor.RootStorage, "");
        return streams;
    }
}
