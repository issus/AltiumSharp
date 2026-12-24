using System.Globalization;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;

namespace OriginalCircuit.Altium.Serialization;

/// <summary>
/// Pairs the embedded images of a schematic document or library with the entries of its Storage stream. Altium Designer
/// finds an image's data by name: the entry is named with the <c>FileName</c> of the image's record, images of the same
/// name share one entry, and an image turned by 90°, 180° or 270° has a further entry
/// (<c>FileName=…|Orientation=90 Degrees</c>) holding the turned picture. An image it finds no entry for is shown as
/// "Cannot open …" and loses its data the next time Altium Designer saves the file.
/// </summary>
internal static class SchImageStorage
{
    // Altium Designer cuts an entry's name to this many characters; its length is stored in one byte.
    private const int MaxNameLength = 254;

    /// <summary>
    /// An entry read from a Storage stream. <paramref name="Data"/> is null when it was left out: skipped, past a
    /// limit or damaged.
    /// </summary>
    internal sealed record Entry(string Name, byte[]? Data);

    /// <summary>
    /// Gives each embedded image the data of its entry, and warns of each image that has none.
    /// </summary>
    /// <param name="images">The embedded images, in the order their records are in the file.</param>
    /// <param name="asPaired">The same images in the order this library once paired them with entries by position.</param>
    /// <param name="entries">The entries of the Storage stream.</param>
    /// <param name="diagnostics">Takes the warnings.</param>
    internal static void Assign(List<SchImage> images, List<SchImage> asPaired, List<Entry> entries,
        List<AltiumDiagnostic> diagnostics)
    {
        if (images.Count == 0)
            return;

        var found = MatchByName(images, entries);
        if (IsNamedByIndex(entries) && found.Values.Distinct().Count() < entries.Count)
            found = MatchByPosition(images, asPaired, entries);

        foreach (var image in images)
        {
            if (found.TryGetValue(image, out var entry))
            {
                image.ImageData = entry.Data;
                // No data was reported (or asked to be left out) when the entry was read; an empty picture was not.
                if (entry.Data is not { Length: 0 })
                    continue;
            }
            diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning,
                $"The image '{image.Filename}' is marked as embedded, but the file holds no data for it", "Storage"));
        }
    }

    private static Dictionary<SchImage, Entry> MatchByName(List<SchImage> images, List<Entry> entries)
    {
        var exact = entries.ToLookup(e => e.Name, StringComparer.Ordinal);
        var anyCase = entries.ToLookup(e => e.Name, StringComparer.OrdinalIgnoreCase);

        // File names that differ only in characters the entry names cannot hold have entries of the same name, in the
        // order of the images.
        var fileNames = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var found = new Dictionary<SchImage, Entry>(ReferenceEqualityComparer.Instance);
        foreach (var image in images)
        {
            var fileName = image.Filename ?? string.Empty;
            var name = AsStored(fileName);
            if (!fileNames.TryGetValue(name, out var sharing))
                fileNames[name] = sharing = [];
            if (!sharing.Contains(fileName))
                sharing.Add(fileName);
            var at = sharing.IndexOf(fileName);

            var entry = image.Orientation == 0 ? null : Find(AsStored(RotatedName(fileName, image.Orientation)));
            if ((entry ?? Find(name)) is { } match)
                found[image] = match;

            Entry? Find(string key)
            {
                var matches = exact.Contains(key) ? exact[key] : anyCase[key];
                return matches.Skip(at).FirstOrDefault() ?? matches.FirstOrDefault();
            }
        }

        // Altium Designer writes entry names in the code page of the computer it runs on, so a name that is not plain
        // ASCII can read differently from the record's. Pair what is left in order when there is one entry for each name.
        var unmatched = images.Where(i => !found.ContainsKey(i) && !IsAscii(i.Filename)).ToList();
        var names = unmatched.Select(i => i.Filename!).Distinct(StringComparer.Ordinal).ToList();
        var used = new HashSet<Entry>(found.Values, ReferenceEqualityComparer.Instance);
        var left = entries.Where(e => !used.Contains(e) && !IsAscii(e.Name)
            && !e.Name.StartsWith("FileName=", StringComparison.Ordinal)).ToList();
        if (names.Count == left.Count)
        {
            foreach (var image in unmatched)
            {
                var entry = left[names.IndexOf(image.Filename!)];
                found[image] = entry;
                image.StoredName = (image.Filename!, entry.Name);
            }
        }
        return found;
    }

    // Versions of this library before 2.0.0-alpha.5 named the entries "0", "1", "2"…
    private static bool IsNamedByIndex(List<Entry> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Name != i.ToString(CultureInfo.InvariantCulture))
                return false;
        }
        return entries.Count > 0;
    }

    private static Dictionary<SchImage, Entry> MatchByPosition(List<SchImage> images, List<SchImage> asPaired,
        List<Entry> entries)
    {
        var found = new Dictionary<SchImage, Entry>(ReferenceEqualityComparer.Instance);

        // Fewer entries than images, but one for each name: the entries of a file Altium Designer wrote, renamed.
        var names = images.Select(i => i.Filename ?? string.Empty).Distinct(StringComparer.Ordinal).ToList();
        if (entries.Count < images.Count && entries.Count == names.Count)
        {
            foreach (var image in images)
                found[image] = entries[names.IndexOf(image.Filename ?? string.Empty)];
            return found;
        }

        for (var i = 0; i < asPaired.Count; i++)
        {
            if (i < entries.Count)
                found[asPaired[i]] = entries[i];
            else if (asPaired.Take(entries.Count).FirstOrDefault(o => (o.Filename ?? string.Empty) == (asPaired[i].Filename ?? string.Empty)
                         && o.Orientation == asPaired[i].Orientation) is { } same)
                found[asPaired[i]] = found[same];
        }
        return found;
    }

    /// <summary>
    /// Renames images that would share an entry though their pictures differ, such as two images built in code with no
    /// file name: one entry can hold only one of the pictures, so the later image takes the next free name
    /// (<c>logo (2).png</c>).
    /// </summary>
    internal static void GiveDistinctNames(IEnumerable<SchImage> embedded)
    {
        var images = embedded.Where(i => i.ImageData != null).ToList();
        var taken = new Dictionary<(string Name, int Orientation), byte[]>();
        HashSet<string>? names = null;
        foreach (var image in images)
        {
            var key = (EntryName(image), image.Orientation);
            if (taken.TryAdd(key, image.ImageData!) || SameData(taken[key], image.ImageData!))
                continue;

            names ??= images.Select(EntryName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fileName = string.IsNullOrEmpty(image.Filename) ? "Image" : image.Filename;
            var dot = fileName.LastIndexOf('.');
            if (dot <= fileName.LastIndexOfAny(['\\', '/']) + 1 || fileName.Length - dot > 16)
                dot = fileName.Length;
            for (var n = 2; ; n++)
            {
                var end = $" ({n.ToString(CultureInfo.InvariantCulture)}){fileName[dot..]}";
                var candidate = fileName[..Math.Min(dot, MaxNameLength - end.Length)] + end;
                if (!names.Add(AsStored(candidate)))
                    continue;
                image.Filename = candidate;
                break;
            }
            taken[(EntryName(image), image.Orientation)] = image.ImageData!;
        }
    }

    /// <summary>
    /// The entries Altium Designer writes for a file's embedded images, given in the order of their records: for each
    /// file name one entry with its picture (the upright one when there is one), then one for each way it is turned.
    /// An image with no data has none.
    /// </summary>
    internal static List<(string Name, byte[] Data)> EntriesFor(IEnumerable<SchImage> embedded)
    {
        var result = new List<(string, byte[])>();
        foreach (var sameName in embedded.Where(i => i.ImageData != null).GroupBy(EntryName, StringComparer.Ordinal))
        {
            var upright = sameName.FirstOrDefault(i => i.Orientation == 0) ?? sameName.First();
            result.Add((sameName.Key, upright.ImageData!));
            for (var turns = 1; turns <= 3; turns++)
            {
                if (sameName.FirstOrDefault(i => i.Orientation == turns) is { } turned)
                    result.Add((AsStored(RotatedName(turned.Filename ?? string.Empty, turns)), turned.ImageData!));
            }
        }
        return result;
    }

    // The name of an image's entry: the one it was read with while its file name is the one it was read with.
    private static string EntryName(SchImage image) =>
        image.StoredName is { } stored && stored.FileName == image.Filename
            ? stored.EntryName
            : AsStored(image.Filename ?? string.Empty);

    private static string RotatedName(string fileName, int quarterTurns) =>
        $"FileName={fileName}|Orientation={(quarterTurns * 90).ToString(CultureInfo.InvariantCulture)} Degrees";

    // A name as it reads back from an entry: cut to length, and in Windows-1252.
    private static string AsStored(string name)
    {
        var ansi = AltiumEncoding.Windows1252;
        return ansi.GetString(ansi.GetBytes(name.Length > MaxNameLength ? name[..MaxNameLength] : name));
    }

    private static bool IsAscii(string? text) => text is null || System.Text.Ascii.IsValid(text);

    private static bool SameData(byte[] a, byte[] b) => ReferenceEquals(a, b) || a.AsSpan().SequenceEqual(b);
}
