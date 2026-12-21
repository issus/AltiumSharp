namespace OriginalCircuit.Altium.Serialization.Writers;

/// <summary>
/// Shared utility methods for Altium file writers.
/// </summary>
internal static class WriterUtilities
{
    /// <summary>
    /// The storage name Altium Designer gives a library component: its name cut to the 31 characters a compound-file
    /// storage name can hold, with each character a storage name cannot contain (<c>/</c>, <c>\</c>, <c>:</c>,
    /// <c>!</c>) replaced by <c>_</c>. Altium writes <c>/</c> as <c>_</c>; the others are written the same way, and a
    /// library whose storage name differs from a component's name lists it in SectionKeys, so it is found either way.
    /// </summary>
    internal static string GetSectionKeyFromName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "_";

        var chars = name.AsSpan(0, Math.Min(name.Length, 31)).ToArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '/' or '\\' or ':' or '!')
                chars[i] = '_';
        }

        return new string(chars);
    }
}
