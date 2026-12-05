using System.Globalization;
using System.Text.RegularExpressions;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Reads and writes <see cref="PcbMechanicalLayers"/> in a PCB header (the PcbLib <c>Library/Data</c> header).
/// <para>
/// Altium Designer keeps each mechanical layer's <c>NAME</c>, <c>MECHENABLED</c> and <c>MECHKIND</c> in four layer
/// tables — <c>V9_CACHE_LAYERn_</c>, <c>LAYER_V8_n</c> (both found by their <c>LAYERID</c>), the legacy
/// <c>LAYER57</c>–<c>LAYER72</c> (Mechanical 1–16) and <c>LAYERV7_n</c> (Mechanical 17–32) — with the pairs as
/// <c>MECHPAIRnL1</c>/<c>MECHPAIRnL2</c> after the layer sets. The enabled layers are also listed in the
/// "&amp;All Layers" and "&amp;Mechanical Layers" layer sets and, for Mechanical 17–32, in the 2D view
/// configuration's layer toggles. Written as Altium Designer (Develop 26.8) writes a library whose Layer
/// Stack Manager added component layer pairs.
/// </para>
/// </summary>
internal static partial class PcbMechanicalLayerHeader
{
    private const string AllLayersSet = "&All Layers";
    private const string MechanicalLayersSet = "&Mechanical Layers";
    private const string ToggleKey = "CFG2D.TOGGLELAYERS";
    private const string ToggleSetKey = "CFG2D.TOGGLELAYERS.SET";
    private const string MechanicalInclude = "Mechanical.Include~";

    // Bit position of Mechanical 17 in CFG2D.TOGGLELAYERS (positions 0–81 are the legacy layer ids 1–82).
    private const int FirstV7ToggleBit = 82;

    [GeneratedRegex(@"^(V9_CACHE_LAYER\d+_|LAYER_V8_\d+|LAYERV7_\d+)LAYERID$", RegexOptions.IgnoreCase)]
    private static partial Regex LayerIdKey();

    [GeneratedRegex(@"^MECHPAIR(\d+)L([12])$", RegexOptions.IgnoreCase)]
    private static partial Regex MechPairKey();

    [GeneratedRegex(@"^MECHANICAL\s*(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex MechanicalToken();

    /// <summary>The mechanical layers described by a header.</summary>
    public static PcbMechanicalLayers Parse(IReadOnlyList<KeyValuePair<string, string>> header)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in header) values.TryAdd(key, value);
        var prefixes = LayerPrefixes(header);

        var layers = new List<PcbMechanicalLayer>(PcbMechanicalLayers.Count);
        for (var n = 1; n <= PcbMechanicalLayers.Count; n++)
        {
            string? name = null, enabled = null, kind = null;
            foreach (var prefix in prefixes.GetValueOrDefault(n) ?? [])
            {
                name ??= values.GetValueOrDefault(prefix + "NAME");
                enabled ??= values.GetValueOrDefault(prefix + "MECHENABLED");
                kind ??= values.GetValueOrDefault(prefix + "MECHKIND");
            }
            layers.Add(new PcbMechanicalLayer(n, name ?? $"Mechanical {n}",
                string.Equals(enabled, "TRUE", StringComparison.OrdinalIgnoreCase), kind));
        }

        var halves = new SortedDictionary<int, (int? L1, int? L2)>();
        foreach (var (key, value) in header)
        {
            var m = MechPairKey().Match(key);
            if (!m.Success) continue;
            var index = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var number = ParseMechanical(value);
            var half = halves.GetValueOrDefault(index);
            halves[index] = m.Groups[2].Value == "1" ? (number, half.L2) : (half.L1, number);
        }
        var pairs = halves.Values
            .Where(h => h.L1 is >= 1 and <= PcbMechanicalLayers.Count && h.L2 is >= 1 and <= PcbMechanicalLayers.Count)
            .Select(h => new PcbMechanicalLayerPair(h.L1!.Value, h.L2!.Value));

        return new PcbMechanicalLayers(layers, pairs);
    }

    /// <summary>Writes the mechanical layers into a header, in place.</summary>
    public static void Apply(List<KeyValuePair<string, string>> header, PcbMechanicalLayers model)
    {
        var prefixes = LayerPrefixes(header);
        for (var n = 1; n <= PcbMechanicalLayers.Count; n++)
        {
            var layer = model[n];
            foreach (var prefix in prefixes.GetValueOrDefault(n) ?? [])
            {
                Set(header, prefix + "NAME", layer.Name);
                Set(header, prefix + "MECHENABLED", layer.Enabled ? "TRUE" : "FALSE");
                SetKind(header, prefix, layer.KindText);
            }
        }

        WritePairs(header, model.Pairs);

        var changed = Enumerable.Range(1, PcbMechanicalLayers.Count)
            .Where(n => model[n].Enabled != model.BaselineEnabled[n - 1]).ToList();
        if (changed.Count == 0) return;

        WriteLayerSets(header, model);
        for (var i = 0; i < header.Count; i++)
        {
            var (key, value) = header[i];
            if (key.Equals(ToggleKey, StringComparison.OrdinalIgnoreCase))
                header[i] = new(key, UpdateToggleBits(value, model, changed));
            else if (key.Equals(ToggleSetKey, StringComparison.OrdinalIgnoreCase))
                header[i] = new(key, UpdateToggleSet(value, model, changed));
            else if (value.Contains('`') && value.Contains(ToggleKey + "=", StringComparison.OrdinalIgnoreCase))
                header[i] = new(key, UpdateEmbeddedConfiguration(value, model, changed));
        }
    }

    /// <summary>
    /// The <c>LayerKindMapping</c> for the mechanical layers' types: the existing table's other entries kept, one
    /// entry (layer id, kind ordinal) per mechanical layer with a type, in layer order, and its signature.
    /// </summary>
    public static PcbLayerKindMapping BuildKindMapping(PcbMechanicalLayers model, PcbLayerKindMapping existing)
    {
        var mechanicalIds = Enumerable.Range(1, PcbMechanicalLayers.Count).Select(PcbMechanicalLayer.KindMappingId).ToHashSet();
        var mapping = new PcbLayerKindMapping { FormatVersion = existing.FormatVersion };
        mapping.Entries.AddRange(existing.Entries.Where(e => !mechanicalIds.Contains(e.LayerId)));
        foreach (var layer in model.Layers)
        {
            if (layer.KindText is null) continue;
            var id = PcbMechanicalLayer.KindMappingId(layer.Number);
            if (layer.Kind != PcbMechanicalLayerKind.NotSet)
                mapping.Entries.Add(new PcbLayerKindEntry(id, (uint)layer.Kind));
            else if (existing.Entries.FirstOrDefault(e => e.LayerId == id) is { LayerId: not 0 } kept)
                mapping.Entries.Add(kept); // a type this library does not know: keep the ordinal as read
        }
        mapping.Signature = mapping.ComputeSignature();
        return mapping;
    }

    // The table prefixes of each mechanical layer: the V9 cache, V8 and V7 tables by their LAYERID, and the
    // legacy LAYER57–LAYER72 for Mechanical 1–16.
    private static Dictionary<int, List<string>> LayerPrefixes(IReadOnlyList<KeyValuePair<string, string>> header)
    {
        var result = new Dictionary<int, List<string>>();
        foreach (var (key, value) in header)
        {
            var m = LayerIdKey().Match(key);
            if (!m.Success || !int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
            if (id <= PcbMechanicalLayer.V7MechanicalBase || id > PcbMechanicalLayer.V7MechanicalBase + PcbMechanicalLayers.Count) continue;
            var n = id - PcbMechanicalLayer.V7MechanicalBase;
            if (!result.TryGetValue(n, out var list)) result[n] = list = new List<string>();
            if (!list.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) list.Add(m.Groups[1].Value);
        }
        for (var n = 1; n <= 16; n++)
        {
            if (!result.TryGetValue(n, out var list)) result[n] = list = new List<string>();
            list.Add($"LAYER{56 + n}");
        }
        return result;
    }

    private static int IndexOf(List<KeyValuePair<string, string>> header, string key, int start = 0)
    {
        for (var i = start; i < header.Count; i++)
            if (header[i].Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static void Set(List<KeyValuePair<string, string>> header, string key, string value)
    {
        var i = IndexOf(header, key);
        if (i >= 0) header[i] = new(header[i].Key, value);
    }

    // MECHKIND follows COPTHICK in the legacy tables (LAYER57…, LAYERV7_n) and MECHENABLED in the others.
    private static void SetKind(List<KeyValuePair<string, string>> header, string prefix, string? kindText)
    {
        var i = IndexOf(header, prefix + "MECHKIND");
        if (kindText is null)
        {
            if (i >= 0) header.RemoveAt(i);
            return;
        }
        if (i >= 0)
        {
            header[i] = new(header[i].Key, kindText);
            return;
        }
        var anchor = IndexOf(header, prefix + "COPTHICK");
        if (anchor < 0) anchor = IndexOf(header, prefix + "MECHENABLED");
        if (anchor >= 0) header.Insert(anchor + 1, new(prefix + "MECHKIND", kindText));
    }

    // MECHPAIRnL1/L2 in pair order, where they were or else after the layer sets.
    private static void WritePairs(List<KeyValuePair<string, string>> header, IReadOnlyList<PcbMechanicalLayerPair> pairs)
    {
        var at = -1;
        for (var i = header.Count - 1; i >= 0; i--)
        {
            if (!MechPairKey().IsMatch(header[i].Key)) continue;
            header.RemoveAt(i);
            at = i;
        }
        if (at < 0)
        {
            for (var i = 0; i < header.Count; i++)
                if (header[i].Key.StartsWith("LAYERSET", StringComparison.OrdinalIgnoreCase)) at = i + 1;
            if (at < 0) at = header.Count;
        }
        var entries = new List<KeyValuePair<string, string>>(pairs.Count * 2);
        for (var p = 0; p < pairs.Count; p++)
        {
            entries.Add(new($"MECHPAIR{p}L1", $"MECHANICAL{pairs[p].TopNumber}"));
            entries.Add(new($"MECHPAIR{p}L2", $"MECHANICAL{pairs[p].BottomNumber}"));
        }
        header.InsertRange(at, entries);
    }

    // "&All Layers" lists the enabled Mechanical 1–16 before DrillDrawing and 17–32 after it;
    // "&Mechanical Layers" lists the enabled mechanical layers.
    private static void WriteLayerSets(List<KeyValuePair<string, string>> header, PcbMechanicalLayers model)
    {
        var enabled = model.Layers.Where(l => l.Enabled).Select(l => l.Number).ToList();
        string Token(int n) => $"Mechanical{n}";

        for (var i = 0; i < header.Count; i++)
        {
            var (key, name) = header[i];
            if (!key.StartsWith("LAYERSET", StringComparison.OrdinalIgnoreCase) || !key.EndsWith("NAME", StringComparison.OrdinalIgnoreCase)) continue;
            var layersKey = key[..^"NAME".Length] + "LAYERS";
            var at = IndexOf(header, layersKey);
            if (at < 0) continue;

            if (name == MechanicalLayersSet)
            {
                header[at] = new(header[at].Key, string.Join(',', enabled.Select(Token)));
            }
            else if (name == AllLayersSet)
            {
                var tokens = header[at].Value.Split(',').ToList();
                var insertAt = tokens.FindIndex(t => ParseMechanical(t) is not null);
                tokens.RemoveAll(t => ParseMechanical(t) is not null);
                var drill = tokens.FindIndex(t => t.Equals("DrillDrawing", StringComparison.OrdinalIgnoreCase));
                if (insertAt < 0 || insertAt > tokens.Count) insertAt = drill >= 0 ? drill : tokens.Count;
                tokens.InsertRange(insertAt, enabled.Where(n => n <= 16).Select(Token));
                drill = tokens.FindIndex(t => t.Equals("DrillDrawing", StringComparison.OrdinalIgnoreCase));
                var after = drill >= 0 ? drill + 1 : insertAt + enabled.Count(n => n <= 16);
                tokens.InsertRange(after, enabled.Where(n => n > 16).Select(Token));
                header[at] = new(header[at].Key, string.Join(',', tokens));
            }
        }
    }

    // One bit per layer; Mechanical 17 onwards from bit 82. Mechanical 1–16 stay as they are (Altium leaves them
    // shown whether or not they are enabled).
    private static string UpdateToggleBits(string bits, PcbMechanicalLayers model, List<int> changed)
    {
        var chars = bits.ToCharArray();
        foreach (var n in changed)
        {
            if (n <= 16) continue;
            var bit = FirstV7ToggleBit + n - 17;
            if (bit < chars.Length && (chars[bit] is '0' or '1')) chars[bit] = model[n].Enabled ? '1' : '0';
        }
        return new string(chars);
    }

    // The "Mechanical.Include" layer hash lists Mechanical 1–16 and the enabled Mechanical 17–32 by layer id.
    private static string UpdateToggleSet(string value, PcbMechanicalLayers model, List<int> changed)
    {
        var start = value.IndexOf(MechanicalInclude, StringComparison.Ordinal);
        if (start < 0) return value;
        start += MechanicalInclude.Length;
        var end = value.IndexOf('_', start);
        if (end < 0) end = value.Length;

        var items = value[start..end].Split(',').ToList();
        foreach (var n in changed)
        {
            if (n <= 16) continue;
            var id = (PcbMechanicalLayer.V7MechanicalBase + n).ToString(CultureInfo.InvariantCulture);
            items.RemoveAll(item => item.StartsWith(id + "=", StringComparison.Ordinal));
            if (!model[n].Enabled) continue;
            var insertAt = items.Count;
            for (var i = 0; i < items.Count; i++)
            {
                var eq = items[i].IndexOf('=');
                if (eq > 0 && long.TryParse(items[i].AsSpan(0, eq), NumberStyles.Integer, CultureInfo.InvariantCulture, out var other)
                    && other > PcbMechanicalLayer.V7MechanicalBase + n)
                {
                    insertAt = i;
                    break;
                }
            }
            items.Insert(insertAt, id + "=1");
        }
        return value[..start] + string.Join(',', items) + value[end..];
    }

    // A view configuration stored as one value of backtick-separated KEY=VALUE pairs (2DCONFIGURATION).
    private static string UpdateEmbeddedConfiguration(string value, PcbMechanicalLayers model, List<int> changed)
    {
        var parts = value.Split('`');
        for (var i = 0; i < parts.Length; i++)
        {
            var eq = parts[i].IndexOf('=');
            if (eq <= 0) continue;
            var key = parts[i][..eq];
            if (key.Equals(ToggleKey, StringComparison.OrdinalIgnoreCase))
                parts[i] = key + "=" + UpdateToggleBits(parts[i][(eq + 1)..], model, changed);
            else if (key.Equals(ToggleSetKey, StringComparison.OrdinalIgnoreCase))
                parts[i] = key + "=" + UpdateToggleSet(parts[i][(eq + 1)..], model, changed);
        }
        return string.Join('`', parts);
    }

    private static int? ParseMechanical(string token)
    {
        var m = MechanicalToken().Match(token.Trim());
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
