using System.Globalization;
using System.Text;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// A parameter of a component on a board: one of the schematic part's parameters that Altium copies
/// to the board when it updates the PCB (Value, Part Number, Manufacturer and the like).
/// </summary>
/// <param name="Name">The parameter's name.</param>
/// <param name="Value">Its value.</param>
/// <param name="IsImported">Whether it came from the schematic (Altium's <c>ISIMPORTED</c>), not typed on the board.</param>
public sealed record PcbComponentParameter(string Name, string Value, bool IsImported = true);

public sealed partial class PcbDocument
{
    // PrimitiveParameters holds, for each component, up to three groups: the footprint's parameters
    // (APPURTENANCE=Footprint), the system group (the schematic part's vault links) and the
    // schematic part's parameters (no APPURTENANCE, empty VARIANTGUID). Each group is a header record
    // with COUNT, then COUNT parameter records. Groups are kept in the order of their ID as text
    // (Component#0, Component#1, Component#10, ...) and the storage header counts the groups.
    private const string FootprintGroup = "Footprint";
    private const string SystemGroup = "System";

    /// <summary>
    /// The parameters the schematic gave a component on this board (Altium's component parameters, as the
    /// PCB's Properties panel lists them), in the order they are stored; empty when it has none.
    /// </summary>
    /// <param name="component">A component on this board.</param>
    public IReadOnlyList<PcbComponentParameter> GetComponentParameters(PcbComponent component)
    {
        var index = ComponentOnBoard(component);
        var groups = ReadParameterGroups();
        var group = groups.FirstOrDefault(g => g.Component == index && g.Kind.Length == 0);
        return group is null ? Array.Empty<PcbComponentParameter>() : group.Entries.Select(DecodeParameter).ToList();
    }

    /// <summary>
    /// Replaces the parameters of a component on this board with <paramref name="parameters"/>, sorted by
    /// name as Altium stores them. The component gets the footprint and system parameter groups Altium
    /// keeps for every part, empty, when it lacks them. Names are matched ignoring case; a later duplicate wins.
    /// </summary>
    /// <param name="component">A component on this board.</param>
    /// <param name="parameters">Its parameters.</param>
    public void SetComponentParameters(PcbComponent component, IEnumerable<PcbComponentParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var entries = parameters
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(EncodeParameter)
            .ToList();
        SetParameterGroup(component, string.Empty, entries);
    }

    /// <summary>
    /// Sets the system parameter group of a component (the schematic part's vault links:
    /// <c>Component.VaultGUID</c>, <c>Component.ItemGUID</c> and <c>Component.RevisionGUID</c>).
    /// </summary>
    internal void SetComponentSystemParameters(PcbComponent component, IEnumerable<PcbComponentParameter> parameters) =>
        SetParameterGroup(component, SystemGroup, parameters.Select(EncodeParameter).ToList());

    private void SetParameterGroup(PcbComponent component, string kind, List<PcbParameterRecord> entries)
    {
        var index = ComponentOnBoard(component);
        if (string.IsNullOrEmpty(component.UniqueId))
            component.UniqueId = AltiumUniqueId.New();
        var groups = ReadParameterGroups();
        foreach (var groupKind in new[] { FootprintGroup, SystemGroup, string.Empty })
        {
            if (groups.Any(g => g.Component == index && g.Kind == groupKind))
                continue;
            groups.Add(new ParameterGroup(index, groupKind, GroupHeader(component.UniqueId!, index, groupKind), new List<PcbParameterRecord>()));
        }
        var group = groups.First(g => g.Component == index && g.Kind == kind);
        group.Entries.Clear();
        group.Entries.AddRange(entries);
        WriteParameterGroups(groups);
    }

    // The header record of a group, with its keys in the order Altium writes them.
    private static PcbParameterRecord GroupHeader(string primitiveId, int component, string kind)
    {
        var ordered = new List<KeyValuePair<string, string>>
        {
            new("PRIMITIVEID", primitiveId),
            new("ID", ComponentGroupPrefix + component.ToString(CultureInfo.InvariantCulture)),
        };
        if (kind.Length > 0)
            ordered.Add(new("APPURTENANCE", kind));
        ordered.Add(new("VARIANTGUID", kind));
        ordered.Add(new("COUNT", "0"));
        return Record(ordered);
    }

    private static PcbParameterRecord Record(List<KeyValuePair<string, string>> ordered)
    {
        var record = new PcbParameterRecord { OrderedParameters = ordered };
        foreach (var (key, value) in ordered)
            record.Parameters.TryAdd(key, value);
        return record;
    }

    private int ComponentOnBoard(PcbComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var index = _components.IndexOf(component);
        if (index < 0)
            throw new ArgumentException("The component is not on this board.", nameof(component));
        return index;
    }

    private sealed record ParameterGroup(int Component, string Kind, PcbParameterRecord Header, List<PcbParameterRecord> Entries);

    // The groups in PrimitiveParameters; records outside any group are dropped (Altium writes none).
    private List<ParameterGroup> ReadParameterGroups()
    {
        var groups = new List<ParameterGroup>();
        for (int i = 0; i < PrimitiveParameters.Count; i++)
        {
            var record = PrimitiveParameters[i];
            if (!TryGetComponentGroupIndex(record, out var owner))
                continue;
            int count = int.TryParse(record.Parameters["COUNT"], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var entries = PrimitiveParameters.Skip(i + 1).Take(count).ToList();
            var kind = record.Parameters.TryGetValue("APPURTENANCE", out var a) ? a
                : record.Parameters.TryGetValue("VARIANTGUID", out var v) ? v : string.Empty;
            groups.Add(new ParameterGroup(owner, kind ?? string.Empty, record, entries));
            i += count;
        }
        return groups;
    }

    // Writes the groups back in Altium's order (by ID as text, each component's groups as they were),
    // with each header's COUNT and the storage header made to agree.
    private void WriteParameterGroups(List<ParameterGroup> groups)
    {
        var ordered = groups
            .Select((g, i) => (Group: g, Order: i))
            .OrderBy(x => ComponentGroupPrefix + x.Group.Component.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal)
            .ThenBy(x => KindOrder(x.Group.Kind))
            .ThenBy(x => x.Order)
            .Select(x => x.Group)
            .ToList();
        PrimitiveParameters.Clear();
        foreach (var group in ordered)
        {
            SetHeaderValue(group.Header, "COUNT", group.Entries.Count.ToString(CultureInfo.InvariantCulture));
            PrimitiveParameters.Add(group.Header);
            PrimitiveParameters.AddRange(group.Entries);
        }
        PrimitiveParametersHeader = ordered.Count;
    }

    private static int KindOrder(string kind) => kind switch { FootprintGroup => 0, SystemGroup => 1, _ => 2 };

    private static void SetHeaderValue(PcbParameterRecord record, string key, string value)
    {
        record.Parameters[key] = value;
        if (record.OrderedParameters is { } ordered)
        {
            var at = ordered.FindIndex(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) ordered[at] = new(ordered[at].Key, value);
            else ordered.Add(new(key, value));
        }
    }

    // Altium stores '=' in a parameter value as "{}" (the record is KEY=VALUE text), and text that is
    // not plain ASCII also as its code points, flagged UNICODE=EXISTS before and after.
    private static PcbParameterRecord EncodeParameter(PcbComponentParameter parameter)
    {
        static bool Ascii(string s) => s.All(c => c < 128);
        static string Codes(string s) => string.Join(",", s.Select(c => ((int)c).ToString(CultureInfo.InvariantCulture)));
        var name = parameter.Name ?? string.Empty;
        var value = parameter.Value ?? string.Empty;
        var unicode = !Ascii(name) || !Ascii(value);
        var ordered = new List<KeyValuePair<string, string>>();
        if (unicode) ordered.Add(new("UNICODE", "EXISTS"));
        ordered.Add(new("NAME", name.Replace("=", "{}", StringComparison.Ordinal)));
        ordered.Add(new("VALUE", value.Replace("=", "{}", StringComparison.Ordinal)));
        ordered.Add(new("ISIMPORTED", parameter.IsImported ? "TRUE" : "FALSE"));
        if (!Ascii(name)) ordered.Add(new("UNICODE__NAME", Codes(name)));
        if (!Ascii(value)) ordered.Add(new("UNICODE__VALUE", Codes(value)));
        if (unicode) ordered.Add(new("UNICODE", "EXISTS"));
        return Record(ordered);
    }

    private static PcbComponentParameter DecodeParameter(PcbParameterRecord record)
    {
        string Text(string key, string codesKey)
        {
            if (record.Parameters.TryGetValue(codesKey, out var codes) && codes.Length > 0)
            {
                var sb = new StringBuilder();
                foreach (var code in codes.Split(','))
                    if (int.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)) sb.Append((char)c);
                return sb.ToString();
            }
            return (record.Parameters.TryGetValue(key, out var text) ? text : string.Empty).Replace("{}", "=", StringComparison.Ordinal);
        }
        var imported = record.Parameters.TryGetValue("ISIMPORTED", out var flag) && string.Equals(flag, "TRUE", StringComparison.OrdinalIgnoreCase);
        return new PcbComponentParameter(Text("NAME", "UNICODE__NAME"), Text("VALUE", "UNICODE__VALUE"), imported);
    }
}
