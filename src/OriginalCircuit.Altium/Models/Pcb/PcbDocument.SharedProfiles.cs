using System.Globalization;
using OriginalCircuit.Eda.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

// The board's impedance profiles, from the V9_IMPEDANCEPROFILEn and V9_TRACEIMPEDANCEn keys of its parameters.
public sealed partial class PcbDocument
{
    IReadOnlyList<PcbImpedanceProfile> IPcbDocument.ImpedanceProfiles
    {
        get
        {
            var tracks = new Dictionary<string, Dictionary<int, PcbImpedanceTrack>>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; Board6($"V9_TRACEIMPEDANCE{i}_PROFILE_ID") is { } id; i++)
            {
                string? Of(string key) => Board6($"V9_TRACEIMPEDANCE{i}_{key}");
                if (!string.Equals(Of("ENABLED"), "TRUE", StringComparison.OrdinalIgnoreCase)
                    || !long.TryParse(Of("LAYER_V7ID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var layerId)
                    || PcbStackup.CopperId(layerId) is not { } layer || MilsOf(Of("TRACE_WIDTH")) is not { } width) continue;
                if (!tracks.TryGetValue(id, out var byLayer)) tracks[id] = byLayer = [];
                byLayer.TryAdd(layer, new PcbImpedanceTrack(width)
                {
                    Gap = MilsOf(Of("DIFF_PAIR_GAP")),
                    Impedance = NumberOf(Of("CALC_IMPEDANCE")),
                    // Named a speed, but kept as nanoseconds per inch.
                    Delay = NumberOf(Of("PROPAGATION_SPEED")) * 1000 / 25.4,
                    References = new[] { "REF_TOP_V7ID", "REF_BOT_V7ID" }
                        .Select(k => long.TryParse(Of(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out var other) ? PcbStackup.CopperId(other) : null).OfType<int>().ToList(),
                });
            }

            var profiles = new List<PcbImpedanceProfile>();
            for (var i = 0; Board6($"V9_IMPEDANCEPROFILE{i}_ID") is { } id; i++)
            {
                var isPair = string.Equals(Board6($"V9_IMPEDANCEPROFILE{i}_ISDIFFPAIR"), "TRUE", StringComparison.OrdinalIgnoreCase);
                var byLayer = tracks.GetValueOrDefault(id) ?? [];
                profiles.Add(new PcbImpedanceProfile(ProfileName(id)!, NumberOf(Board6($"V9_IMPEDANCEPROFILE{i}_IMPEDANCE")) ?? 0, isPair)
                {
                    ByLayer = isPair ? byLayer : byLayer.ToDictionary(t => t.Key, t => t.Value with { Gap = null }),
                });
            }
            return profiles;
        }
    }

    // The name of the impedance profile with an id; null when the board has none.
    private string? ProfileName(string id)
    {
        for (var i = 0; id.Length > 0 && Board6($"V9_IMPEDANCEPROFILE{i}_ID") is { } other; i++)
            if (string.Equals(id, other, StringComparison.OrdinalIgnoreCase))
                return Board6($"V9_IMPEDANCEPROFILE{i}_NAME") is { Length: > 0 } name ? name : id;
        return null;
    }

    private string? Board6(string key) => BoardParameters?.GetValueOrDefault(key);

    private static double? NumberOf(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    private static Coord? MilsOf(string? text) =>
        NumberOf(text?.Replace("mil", "", StringComparison.OrdinalIgnoreCase)) is { } mils and < 100000 ? Coord.FromMils(mils) : null;
}
