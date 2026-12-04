using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// Compares a schematic library we wrote with the one Altium Designer wrote for the same content, apart from what
/// Altium Designer makes afresh each time it saves: the UniqueID it gives a record that has none (only its presence
/// is compared), the zlib bytes of the compressed streams (their inflated content is compared), and the storages'
/// class ids and time stamps (only streams are compared).
/// </summary>
internal static partial class AltiumResaveComparison
{
    private static readonly Encoding Ansi = CodePages();

    private static Encoding CodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    [GeneratedRegex(@"(\|UniqueID=)[A-Z]{8}", RegexOptions.IgnoreCase)]
    private static partial Regex UniqueId();

    /// <summary>The streams whose blocks hold zlib-compressed entries after a parameter-block header.</summary>
    private static bool IsCompressedStream(string name) => name == "Storage" || IsPinSideStream(name);

    /// <summary>Whether a stream is one of the pin side streams of a schematic library component.</summary>
    public static bool IsPinSideStream(string name) =>
        name is "PinFrac" or "PinDesc" or "PinMiscData" or "PinTextData" or "PinWideText" or "PinSymbolLineWidth"
            or "PinPackageLength" or "PinPropagationDelay" or "PinFunctionData" or "PinVerticalMarginData";

    /// <summary>
    /// Whether two streams of compressed entries hold the same header and the same entries once inflated: the zlib
    /// bytes Altium writes are not the ones .NET writes for the same content.
    /// </summary>
    public static bool SameCompressedEntries(byte[] a, byte[] b) => CompressedEntries(a).SequenceEqual(CompressedEntries(b));

    /// <summary>Every difference between <paramref name="expected"/> (Altium's) and <paramref name="actual"/> (ours).</summary>
    public static List<string> Differences(byte[] expected, byte[] actual)
    {
        var a = Streams(expected);
        var b = Streams(actual);
        var differences = new List<string>();
        foreach (var key in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!a.TryGetValue(key, out var x)) { differences.Add($"{key}: only in ours"); continue; }
            if (!b.TryGetValue(key, out var y)) { differences.Add($"{key}: missing from ours"); continue; }
            if (x.AsSpan().SequenceEqual(y)) continue;

            var leaf = key.Split('/')[^1];
            var p = IsCompressedStream(leaf) ? CompressedEntries(x) : Blocks(x);
            var q = IsCompressedStream(leaf) ? CompressedEntries(y) : Blocks(y);
            for (var i = 0; i < Math.Max(p.Count, q.Count); i++)
            {
                var pi = i < p.Count ? p[i] : "<none>";
                var qi = i < q.Count ? q[i] : "<none>";
                if (pi != qi)
                {
                    differences.Add($"{key} [{i}]:\n  Altium: {pi}\n  ours:   {qi}");
                    break;
                }
            }
        }
        return differences;
    }

    /// <summary>Every stream of a compound file, keyed by its '/'-joined path.</summary>
    public static Dictionary<string, byte[]> Streams(byte[] file)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var root = RootStorage.Open(new MemoryStream(file), StorageModeFlags.LeaveOpen);
        McdfTestExtensions.CollectStreams(root, "", result);
        return result;
    }

    // A stream of size-prefixed blocks: text blocks with their UniqueID values hidden, binary ones (pins) in hex, and
    // any bytes after the last block.
    private static List<string> Blocks(byte[] data)
    {
        var blocks = new List<string>();
        var pos = 0;
        while (pos + 4 <= data.Length)
        {
            var header = BitConverter.ToInt32(data, pos);
            var size = header & 0xFFFFFF;
            if (pos + 4 + size > data.Length) break;
            var content = data.AsSpan(pos + 4, size);
            blocks.Add(header >> 24 == 0
                ? UniqueId().Replace(Ansi.GetString(content).TrimEnd('\0'), "$1*")
                : "<binary " + Convert.ToHexString(content) + ">");
            pos += 4 + size;
        }
        if (pos < data.Length)
            blocks.Add("<tail " + Convert.ToHexString(data, pos, data.Length - pos) + ">");
        return blocks;
    }

    // A parameter-block header, then entries of 0xD0, a name, and a zlib-compressed payload: the header text, then
    // each entry's name and inflated payload.
    private static List<string> CompressedEntries(byte[] data)
    {
        var entries = new List<string>();
        var headerSize = BitConverter.ToInt32(data, 0) & 0xFFFFFF;
        entries.Add(Ansi.GetString(data, 4, headerSize).TrimEnd('\0'));
        for (var pos = 4 + headerSize; pos + 4 <= data.Length;)
        {
            var size = BitConverter.ToInt32(data, pos) & 0xFFFFFF;
            var entry = data.AsSpan(pos + 4, Math.Min(size, data.Length - pos - 4));
            var nameLength = entry[1];
            var name = Ansi.GetString(entry.Slice(2, nameLength));
            var compressedLength = BitConverter.ToInt32(entry[(2 + nameLength)..]);
            using var inflated = new MemoryStream();
            using (var zlib = new ZLibStream(new MemoryStream(entry.Slice(6 + nameLength, compressedLength).ToArray()),
                       CompressionMode.Decompress))
                zlib.CopyTo(inflated);
            entries.Add($"{entry[0]:X2} {name}: {Convert.ToHexString(inflated.ToArray())}");
            pos += 4 + size;
        }
        return entries;
    }
}
