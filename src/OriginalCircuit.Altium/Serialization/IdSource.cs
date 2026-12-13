using System.Security.Cryptography;
using System.Text;
using OriginalCircuit.Altium.Models;

namespace OriginalCircuit.Altium.Serialization;

/// <summary>
/// Makes the ids a writer gives what has none: random ones, or, for a library with a deterministic seed, ids derived
/// from the seed and a label naming what the id is for (a storage path, a table and index), so the same library
/// writes the same bytes every time.
/// </summary>
/// <param name="seed">The library's deterministic seed, or null for random ids.</param>
internal readonly struct IdSource(string? seed)
{
    // The namespace of the name-based (version 5) UUIDs made from a seed.
    private static readonly Guid Namespace = new("8d2b6f0e-5c3a-4e71-9f4d-2a6b1c7e3d58");

    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>Whether ids are derived from a seed rather than random.</summary>
    public bool IsDeterministic => seed is not null;

    /// <summary>
    /// The time a deterministic write stamps on every storage: a zero FILETIME, which Altium Designer itself writes
    /// in some of these fields.
    /// </summary>
    public static DateTime FixedTime { get; } = DateTime.FromFileTimeUtc(0);

    /// <summary>A GUID for <paramref name="label"/>: a version 5 UUID of the seed and label, or a random one.</summary>
    public Guid Guid(string label)
    {
        if (seed is null) return System.Guid.NewGuid();

        var name = Encoding.UTF8.GetBytes(seed + "\u001F" + label);
        var input = new byte[16 + name.Length];
        Namespace.TryWriteBytes(input, bigEndian: true, out _);
        name.CopyTo(input, 16);
        var hash = SHA1.HashData(input);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);   // version 5
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);   // RFC 4122 variant
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>A GUID for <paramref name="label"/> that is not yet in <paramref name="used"/>, which it is added to.</summary>
    public Guid Guid(string label, HashSet<Guid> used)
    {
        var guid = Guid(label);
        for (var n = 1; !used.Add(guid); n++) guid = Guid(label + "#" + n);
        return guid;
    }

    /// <summary>An 8-letter Altium unique id for <paramref name="label"/>: derived from the seed and label, or random.</summary>
    public string UniqueId(string label)
    {
        if (seed is null) return AltiumUniqueId.New();

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed + "\u001F" + label));
        return string.Create(8, hash, static (span, h) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = Letters[(int)(BitConverter.ToUInt32(h, 4 * i) % Letters.Length)];
        });
    }

    /// <summary>An 8-letter unique id for <paramref name="label"/> that is not yet in <paramref name="used"/>, which it is added to.</summary>
    public string UniqueId(string label, HashSet<string> used)
    {
        var id = UniqueId(label);
        for (var n = 1; !used.Add(id); n++) id = UniqueId(label + "#" + n);
        return id;
    }
}
