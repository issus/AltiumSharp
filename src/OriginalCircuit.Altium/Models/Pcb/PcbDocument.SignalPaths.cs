using System.Globalization;
using OriginalCircuit.Eda.Models.Pcb;

namespace OriginalCircuit.Altium.Models.Pcb;

// The board's xSignals, from the PINPAIR... keys of its parameters; their classes are in SignalClasses.
public sealed partial class PcbDocument
{
    private const string PinPair = "PINPAIR", PinPairCount = "PINPAIRCOUNT", AllSignals = "All xSignals";
    private static readonly string[] PinPairKeys = ["NAME", "COLOR", "OVERRIDECOLORFORDRAW", "PINS", "PINUNIQUEIDS", "GUID"];

    /// <summary>
    /// The board's xSignals: each the way of a signal from one pad to another, through the components in series with it.
    /// Rules name them with <c>InxSignal</c> and <c>InxSignalClass</c>.
    /// </summary>
    public IReadOnlyList<PcbSignalPath> SignalPaths
    {
        get
        {
            var paths = new List<PcbSignalPath>();
            for (var i = 0; Board6($"{PinPair}NAME{i}") is { } name; i++)
                paths.Add(new PcbSignalPath(name.Trim(), (Board6($"{PinPair}PINS{i}") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
            return paths;
        }
    }

    /// <summary>Adds an xSignal to the board, in place of one of the same name.</summary>
    /// <param name="path">Its name, and the pads it goes by in order.</param>
    /// <exception cref="ArgumentException">It has fewer than two pads, one the board lacks, or a name Altium cannot have.</exception>
    public void AddSignalPath(PcbSignalPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(path.Name);
        if (path.Name.AsSpan().ContainsAny('|', '\'', ',')) throw new ArgumentException($"Altium cannot have an xSignal named {path.Name}.", nameof(path));
        if (path.Pads.Count < 2) throw new ArgumentException($"The signal path {path.Name} needs a pad to start at and one to end at.", nameof(path));
        var ids = path.Pads.Select(p => IdOf(PadNamed(p) ?? throw new ArgumentException($"The board has no pad {p}, which the signal path {path.Name} goes by.", nameof(path)))).ToList();

        var all = PinPairBlocks();
        var at = all.FindIndex(b => string.Equals(b[0], path.Name, StringComparison.OrdinalIgnoreCase));
        // As Altium writes a new one, with its usual colour.
        var made = at >= 0 ? all[at] : [path.Name, "7709086", "FALSE", "", "", Guid.NewGuid().ToString("B").ToUpperInvariant()];
        (made[3], made[4]) = (string.Join(',', path.Pads), string.Join(',', ids));
        if (at < 0) all.Add(made);
        WritePinPairs(all);
        if (_signalClasses.Count == 0) _signalClasses.Add(new PcbSignalClass { Name = AllSignals, UniqueId = AltiumUniqueId.New() });
    }

    /// <summary>Removes an xSignal from the board, and from the classes it is in.</summary>
    /// <returns><c>true</c> if there was one; otherwise <c>false</c>.</returns>
    public bool RemoveSignalPath(string name)
    {
        var all = PinPairBlocks();
        if (all.RemoveAll(b => string.Equals(b[0], name, StringComparison.OrdinalIgnoreCase)) == 0) return false;
        WritePinPairs(all);
        foreach (var c in _signalClasses) c.Members.RemoveAll(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    private PcbPad? PadNamed(string name)
    {
        // A designator may have hyphens itself, and so may a pad's.
        foreach (var pad in _pads)
            if (pad.ComponentIndex >= 0 && pad.ComponentIndex < _components.Count && _components[pad.ComponentIndex].Designator is { } part
                && name.Length == part.Length + 1 + (pad.Designator?.Length ?? 0) && name[part.Length] == '-'
                && name.StartsWith(part, StringComparison.OrdinalIgnoreCase) && name.EndsWith(pad.Designator ?? "", StringComparison.OrdinalIgnoreCase)) return pad;
        return null;
    }

    // The short id the file knows a pad by; a pad without one gets one.
    private string IdOf(PcbPad pad)
    {
        if (PrimitiveUniqueIds.Find(u => ReferenceEquals(u.BoundPrimitive, pad)) is { UniqueId.Length: > 0 } own) return own.UniqueId;
        var made = new PcbPrimitiveUniqueId { PrimitiveIndex = _pads.IndexOf(pad), ObjectId = "Pad", UniqueId = AltiumUniqueId.New(), BoundPrimitive = pad };
        PrimitiveUniqueIds.Add(made);
        return made.UniqueId;
    }

    // Each xSignal's values, in the order of PinPairKeys.
    private List<string[]> PinPairBlocks()
    {
        var all = new List<string[]>();
        for (var i = 0; Board6($"{PinPair}NAME{i}") is not null; i++) all.Add(PinPairKeys.Select(k => (Board6($"{PinPair}{k}{i}") ?? "").Trim()).ToArray());
        return all;
    }

    private void WritePinPairs(List<string[]> all)
    {
        var keys = new List<KeyValuePair<string, string>> { new(PinPairCount, all.Count.ToString(CultureInfo.InvariantCulture)) };
        for (var i = 0; i < all.Count; i++)
            for (var k = 0; k < PinPairKeys.Length; k++) keys.Add(new($"{PinPair}{PinPairKeys[k]}{i}", all[i][k]));

        static bool IsPinPair(string key) => key.StartsWith(PinPair, StringComparison.OrdinalIgnoreCase);
        BoardParameters ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in BoardParameters.Keys.Where(IsPinPair).ToList()) BoardParameters.Remove(key);
        foreach (var (key, value) in keys) BoardParameters[key] = value;
        if (BoardParametersOrdered is not { } ordered) return;
        // Where they were; for a board without any, after its own id, as Altium has them.
        var at = ordered.FindIndex(kv => IsPinPair(kv.Key));
        ordered.RemoveAll(kv => IsPinPair(kv.Key));
        if (at < 0) at = ordered.FindIndex(kv => kv.Key.Equals("UNIQUEID", StringComparison.OrdinalIgnoreCase)) + 1;
        ordered.InsertRange(at > 0 ? at : ordered.Count, keys);
    }
}
