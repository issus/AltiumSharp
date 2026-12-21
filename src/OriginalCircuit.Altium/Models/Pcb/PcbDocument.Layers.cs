using System.Globalization;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    private PcbMechanicalLayers? _mechanicalLayers;

    /// <summary>
    /// The board's mechanical layers — names, whether enabled, layer types (<see cref="PcbMechanicalLayerKind"/>)
    /// and component layer pairs — as the board's parameters describe them. Changes are written to the board's
    /// layer tables (and its <c>LayerKindMapping</c>) when the board is saved, as Altium Designer writes them.
    /// </summary>
    public PcbMechanicalLayers MechanicalLayers => _mechanicalLayers ??= PcbMechanicalLayerHeader.Parse(
        BoardParametersOrdered
            ?? (IReadOnlyList<KeyValuePair<string, string>>?)BoardParameters?.ToList()
            ?? new List<KeyValuePair<string, string>>());

    /// <summary>The mechanical layers when they were changed since being read (null when untouched).</summary>
    internal PcbMechanicalLayers? ModifiedMechanicalLayers => _mechanicalLayers is { IsModified: true } m ? m : null;

    /// <summary>
    /// Names copper layer <paramref name="layer"/> (1 top, 2–31 inner, 32 bottom, 39–54 Internal Plane 1–16) as
    /// Altium's Layer Stack Manager does, such as <c>L2-GND</c>: in every layer table the board keeps for it.
    /// <see cref="GetStackup"/>, <see cref="GetLayerStack"/> and Altium show the new name.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not a copper layer.</exception>
    /// <exception cref="ArgumentException">An empty name, or a layer the board's stack does not have.</exception>
    public void SetLayerName(int layer, string name)
    {
        if (layer is < 1 or > 32 and < 39 or > 54)
            throw new ArgumentOutOfRangeException(nameof(layer), layer, "Copper layers are 1 to 32, internal planes 39 to 54.");
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var id = (layer > 32 ? 0x01010000L + layer - 38 : 0x01000000L + (layer == 32 ? 0xFFFF : layer)).ToString(CultureInfo.InvariantCulture);
        var parameters = (IEnumerable<KeyValuePair<string, string>>?)BoardParametersOrdered ?? BoardParameters ?? new Dictionary<string, string>();
        var prefixes = parameters
            .Where(kv => kv.Key.EndsWith("LAYERID", StringComparison.OrdinalIgnoreCase) && kv.Value.Trim() == id)
            .Select(kv => kv.Key[..^"LAYERID".Length]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!prefixes.Any(p => p.StartsWith("V9_STACK_LAYER", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"The board's layer stack has no copper layer {layer}.", nameof(layer));
        foreach (var prefix in prefixes) SetBoardParameter(prefix + "NAME", name);
        SetBoardParameter($"LAYER{layer}NAME", name);

        // The Layer Stack Manager's own copy names the layer by the stack row's GUID.
        var stackPrefix = prefixes.First(p => p.StartsWith("V9_STACK_LAYER", StringComparison.OrdinalIgnoreCase));
        if (parameters.FirstOrDefault(kv => kv.Key.Equals(stackPrefix + "ID", StringComparison.OrdinalIgnoreCase)).Value is { } guid
            && parameters.FirstOrDefault(kv => kv.Key.Equals("V9_STACKCUSTOMDATA", StringComparison.OrdinalIgnoreCase)).Value is { } data)
        {
            var list = new List<KeyValuePair<string, string>> { new("V9_STACKCUSTOMDATA", data) };
            PcbLayerStackIO.Rename(list, guid.Trim().Trim('{', '}').ToLowerInvariant(), name);
            SetBoardParameter("V9_STACKCUSTOMDATA", list[0].Value);
        }
        _stackupCache = null;
    }

    // Sets a board parameter in both views, in place when it exists (appended when not).
    private void SetBoardParameter(string key, string value)
    {
        BoardParameters ??= new Dictionary<string, string>();
        var existing = BoardParameters.Keys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? key;
        BoardParameters[existing] = BoardParameters.TryGetValue(existing, out var old) ? PcbLayerStackIO.WithLineEnd(old, value) : value;
        if (BoardParametersOrdered is { } ordered)
        {
            var at = ordered.FindIndex(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) ordered[at] = new KeyValuePair<string, string>(ordered[at].Key, PcbLayerStackIO.WithLineEnd(ordered[at].Value, value));
            else ordered.Add(new KeyValuePair<string, string>(key, value));
        }
    }
}
