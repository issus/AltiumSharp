using System.Globalization;
using System.Text.RegularExpressions;
using OriginalCircuit.Altium.Serialization;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// The library-level content Altium Designer writes for a PcbLib it creates, taken from a blank library that
/// Altium Designer Develop 26.8 saved for File &gt; New &gt; Library &gt; PCB Library and embedded in this assembly.
/// Only its machine's values were replaced: <c>FILENAME</c> emptied and <c>2DCONFIGFULLFILENAME</c> (the path of
/// the user's view configuration file) set to <c>(Not Saved)</c>, as Altium writes for the 3D one.
/// <para>
/// A library built in code is written with this header (2,000-odd keys: the layer stack, layer colours,
/// design rules, grids and view configurations), filled in the way Altium fills it on save: the file's
/// path, the date and time, its own set of GUIDs, and which layers the current footprint uses.
/// </para>
/// </summary>
internal static partial class PcbBlankLibrary
{
    private const string ResourceName = "OriginalCircuit.Altium.Templates.Blank.PcbLib";
    private const int TopLayer = 1, BottomLayer = 32, MultiLayer = 74;

    private static readonly Lazy<PcbLibrary> Blank = new(() =>
    {
        using var stream = typeof(PcbBlankLibrary).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded blank '{ResourceName}' is missing.");
        return (PcbLibrary)new PcbLibReader().Read(stream);
    });

    [GeneratedRegex(@"\{[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\}")]
    private static partial Regex GuidPattern();

    /// <summary>The blank library's header as Altium Designer saved it (before the per-save values are filled in).</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> TemplateHeader => Blank.Value.LibraryParametersOrdered!;

    /// <summary>
    /// The <c>Library/Data</c> header for a library built in code, as Altium writes it on save.
    /// </summary>
    /// <param name="library">The library being written; keeps its header GUIDs across saves.</param>
    /// <param name="fileName">The full path of the file being written, or null when unknown.</param>
    /// <param name="now">
    /// The save time (local), or null to keep the date and time Altium Designer saved the blank library with (a
    /// deterministic write).
    /// </param>
    internal static List<KeyValuePair<string, string>> CreateHeader(PcbLibrary library, string? fileName, DateTime? now)
    {
        var ids = new IdSource(library.DeterministicSeed);
        var template = Blank.Value.LibraryParametersOrdered!;
        var guids = library.HeaderGuids ??= new Dictionary<string, string>(StringComparer.Ordinal);
        var usedLayerIds = UsedLayerIds(library.Components.LastOrDefault() as PcbComponent);

        // A layer slot's USEDBYPRIMS flag sits beside its LAYERID: V9_STACK_LAYER1_USEDBYPRIMS /
        // V9_STACK_LAYER1_LAYERID, V9_CACHE_LAYER13_…, LAYER_V8_1USEDBYPRIMS / LAYER_V8_1LAYERID.
        var firstValue = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in template) firstValue.TryAdd(kvp.Key, kvp.Value);

        var header = new List<KeyValuePair<string, string>>(template.Count);
        foreach (var (key, value) in template)
        {
            var newValue = key switch
            {
                "FILENAME" => fileName ?? string.Empty,
                "DATE" when now is { } date => date.ToString("d", CultureInfo.CurrentCulture),
                "TIME" when now is { } time => time.ToString("T", CultureInfo.CurrentCulture),
                _ when key.EndsWith("USEDBYPRIMS", StringComparison.OrdinalIgnoreCase) =>
                    IsUsed(key, firstValue, usedLayerIds) ? "TRUE" : "FALSE",
                _ => GuidPattern().Replace(value, m =>
                {
                    if (!guids.TryGetValue(m.Value, out var fresh))
                        guids[m.Value] = fresh = "{" + ids.Guid("header:" + m.Value).ToString("D").ToUpperInvariant() + "}";
                    return fresh;
                }),
            };
            header.Add(new KeyValuePair<string, string>(key, newValue));
        }
        return header;
    }

    /// <summary>A copy of the <c>FileVersionInfo</c> version messages Altium writes in a new PcbLib.</summary>
    internal static PcbFileVersionInfo CreateFileVersionInfo()
    {
        var source = Blank.Value.FileVersionInfo;
        var info = new PcbFileVersionInfo
        {
            OrderedParameters = source.OrderedParameters is null ? null : new List<KeyValuePair<string, string>>(source.OrderedParameters),
            Present = true,
        };
        foreach (var kvp in source.Parameters) info.Parameters[kvp.Key] = kvp.Value;
        return info;
    }

    /// <summary>The <c>Library/EmbeddedFonts</c> stream of a new PcbLib (no embedded fonts).</summary>
    internal static byte[] CreateEmbeddedFonts() => new byte[4];

    private static bool IsUsed(string usedKey, Dictionary<string, string> values, HashSet<uint> usedLayerIds)
    {
        var slot = usedKey[..^"USEDBYPRIMS".Length];
        return values.TryGetValue(slot + "LAYERID", out var id)
            && uint.TryParse(id.TrimEnd('\r'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var layerId)
            && usedLayerIds.Contains(layerId);
    }

    // The layers the footprint's primitives are on. Altium flags these in the header for the footprint that
    // is current when it saves, which for a library it created is the last one added.
    private static HashSet<uint> UsedLayerIds(PcbComponent? component)
    {
        var ids = new HashSet<uint>();
        if (component is null) return ids;
        foreach (var primitive in component.PrimitivesInOrder)
        {
            var layer = primitive switch
            {
                PcbArc a => a.Layer,
                PcbPad p => p.Layer,
                PcbVia v => v.Layer,
                PcbTrack t => t.Layer,
                PcbText x => x.Layer,
                PcbFill f => f.Layer,
                PcbRegion r => r.Layer,
                PcbComponentBody b => PcbLibWriter.LayerNameToLayer(b.LayerName ?? "MECHANICAL1"),
                _ => -1,
            };
            if (layer <= 0) continue;
            ids.Add(PcbLibWriter.V7LayerId(layer));
            if (layer == MultiLayer)
            {
                // A multi-layer primitive also counts as using both outer copper layers.
                ids.Add(PcbLibWriter.V7LayerId(TopLayer));
                ids.Add(PcbLibWriter.V7LayerId(BottomLayer));
            }
        }
        return ids;
    }
}
