using System.Globalization;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;

namespace OriginalCircuit.Altium.Connectivity.Internal;

/// <summary>
/// The project's net-naming options (Project Options » Options » Netlist Options), as the <c>[Design]</c> section
/// stores them. A project without the keys gets the values that name nets as Altium's defaults do.
/// </summary>
internal sealed record NetNamingOptions(
    bool AllowPortNetNames,
    bool AllowSheetEntryNetNames,
    bool AppendSheetNumberToLocalNets,
    bool HigherLevelNamesTakePriority,
    bool PowerPortNamesTakePriority)
{
    public static NetNamingOptions Default { get; } = new(true, true, false, false, false);

    public static NetNamingOptions Read(AltiumProject? project)
    {
        var design = project?.GetSection("Design");
        if (design is null)
            return Default;
        bool Flag(string key, bool fallback) =>
            int.TryParse(design.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n != 0 : fallback;
        return new NetNamingOptions(
            Flag("AllowPortNetNames", Default.AllowPortNetNames),
            Flag("AllowSheetEntryNetNames", Default.AllowSheetEntryNetNames),
            Flag("AppendSheetNumberToLocalNets", Default.AppendSheetNumberToLocalNets),
            Flag("NameNetsHierarchically", Default.HigherLevelNamesTakePriority),
            Flag("PowerPortNamesTakePriority", Default.PowerPortNamesTakePriority));
    }
}

/// <summary>
/// Names each net as Altium names it on the board (<see cref="SchematicNet.PhysicalName"/>), from the objects that
/// can name it and the project's naming options. Worked out from boards Altium updated, and checked net by net
/// against three of them (one with sheet numbers appended, ports not naming nets, harnesses, differential pairs
/// and repeated sheets inside repeated sheets):
/// <list type="number">
/// <item>The candidates are the net labels and harness members (<c>Bundle.Member</c>) on the net, the names its buses'
/// labels give it (<c>D3</c> of <c>D[0..7]</c>), its power ports
/// (and hidden power pins), its ports when ports may name nets, and its sheet entries when they may.</item>
/// <item>Net labels and harness members come first, then power ports (power ports first when they take priority),
/// then ports, then sheet entries. Among candidates of one kind the one on the highest sheet wins when higher-level
/// names take priority; then the first by name.</item>
/// <item>In a hierarchical design, a name from a net label, harness, port or sheet entry on a repeated sheet takes the channel's room name
/// (<c>_U_Analogue1</c>); elsewhere, when sheet numbers are appended to local nets, it takes the number of its
/// sheet (<c>_26</c>). Under strict hierarchical scope a power port is local too, and takes the room name on a
/// repeated sheet.</item>
/// <item>In a differential pair (a <c>DifferentialPair=True</c> directive) that suffix goes before the pair's
/// polarity suffix: <c>ADC0_26_N</c>, <c>CAN_22_H</c>; so it does before a trailing <c>_P</c> or <c>_N</c>
/// without the directive (<c>TC_TC7_P</c>).</item>
/// <item>A net nothing may name is named after the physical designator of its lowest pin: <c>NetJ3_1</c>.</item>
/// </list>
/// </summary>
internal static class PhysicalNetNamer
{
    private enum Kind { Label = 0, Power = 1, Port = 2, SheetEntry = 3 }

    private readonly record struct Candidate(string Name, Kind Kind, int SheetId, bool IsHarness = false);

    public static void Apply(
        ProjectHierarchy hierarchy,
        NetIdentifierScope scope,
        IReadOnlyList<Element> elements,
        UnionFind uf,
        Dictionary<int, SchematicNet> rootToNet,
        Dictionary<int, List<NetLabelBinding>> labelsByRoot,
        BusMembers busMembers)
    {
        var options = NetNamingOptions.Read(hierarchy.Project);
        var sheets = hierarchy.Sheets;
        var candidates = new Dictionary<SchematicNet, List<Candidate>>();
        List<Candidate> For(SchematicNet net) =>
            candidates.TryGetValue(net, out var list) ? list : candidates[net] = new List<Candidate>();

        foreach (var (root, labels) in labelsByRoot)
        {
            if (!rootToNet.TryGetValue(uf.Find(root), out var net))
                continue;
            foreach (var binding in labels)
                if (!string.IsNullOrEmpty(binding.Label.Text))
                    For(net).Add(new Candidate(binding.Label.Text, Kind.Label, binding.SheetId));
        }

        foreach (var (member, name, sheetId) in busMembers.Names)
            if (rootToNet.TryGetValue(uf.Find(member), out var net))
                For(net).Add(new Candidate(name, Kind.Label, sheetId));

        // The sheets a net leaves through a port to the sheet above: a name there is not local. Nor is a name a port or
        // sheet entry on the net shares, when those may name nets: it is the hierarchy's name for the net. Nor is a bus
        // member's, on either side of a sheet entry its bus goes through.
        var exported = new HashSet<(SchematicNet, int)>();
        var hierarchical = new HashSet<(SchematicNet, string)>(new NetNameComparer());
        foreach (var (member, sheetId) in busMembers.Hierarchical)
            if (rootToNet.TryGetValue(uf.Find(member), out var net))
                exported.Add((net, sheetId));
        foreach (var element in elements)
        {
            if (!rootToNet.TryGetValue(uf.Find(element.Id), out var net))
                continue;
            if (element.Kind == ElementKind.Port && element.SheetId >= 0 && element.SheetId < sheets.Count
                && sheets[element.SheetId].Parent is { } parent && net.SheetInstanceIds.Contains(parent.Index))
                exported.Add((net, element.SheetId));
            if ((element.Kind == ElementKind.Port && options.AllowPortNetNames || element.Kind == ElementKind.SheetEntry && options.AllowSheetEntryNetNames)
                && !string.IsNullOrEmpty(element.IntrinsicName))
                hierarchical.Add((net, element.IntrinsicName));
            if (element.HarnessName is { Length: > 0 } harness)
            {
                For(net).Add(new Candidate(harness, Kind.Label, element.SheetId, IsHarness: true));
                foreach (var above in HarnessAbove(harness, element.SheetId, net, sheets))
                    For(net).Add(new Candidate(harness, Kind.Label, above, IsHarness: true));
            }
            if (string.IsNullOrEmpty(element.IntrinsicName))
                continue;
            Kind? kind = element.IntrinsicScope == NetScope.Power ? Kind.Power
                : element.Kind == ElementKind.Port && options.AllowPortNetNames ? Kind.Port
                : element.Kind == ElementKind.SheetEntry && options.AllowSheetEntryNetNames ? Kind.SheetEntry
                : null;
            if (kind is { } k)
                For(net).Add(new Candidate(element.IntrinsicName, k, element.SheetId));
        }

        foreach (var net in rootToNet.Values)
        {
            if (!candidates.TryGetValue(net, out var list) || list.Count == 0)
            {
                if (net.Pins.Count > 0)
                {
                    var lowest = net.Pins
                        .OrderBy(p => options.HigherLevelNamesTakePriority ? Depth(p.SheetInstanceId, sheets) : 0)
                        .ThenBy(p => p.PhysicalKey, NaturalComparer.Instance).First();
                    net.PhysicalName = $"Net{lowest.PhysicalDesignator}_{lowest.PinDesignator}";
                    net.BoardNaming = NetNaming.None;
                }
                continue;
            }

            var chosen = list
                .OrderBy(c => Rank(c.Kind, options))
                .ThenBy(c => options.HigherLevelNamesTakePriority ? Depth(c.SheetId, sheets) : 0)
                .ThenBy(c => c.Name, StringComparer.InvariantCultureIgnoreCase)
                .ThenBy(c => c.SheetId)
                .First();
            var notLocal = exported.Contains((net, chosen.SheetId)) || hierarchical.Contains((net, chosen.Name));
            net.PhysicalName = WithSuffix(net, chosen, Suffix(chosen, sheets, scope, options, notLocal));
            net.BoardNaming = chosen switch
            {
                { IsHarness: true } => NetNaming.Bundle,
                { Kind: Kind.Label } => NetNaming.Label,
                { Kind: Kind.Power } => NetNaming.PowerSymbol,
                _ => NetNaming.Port,
            };
        }
    }

    private static int Depth(int sheetId, IReadOnlyList<HierarchySheetInstance> sheets) =>
        sheetId >= 0 && sheetId < sheets.Count ? sheets[sheetId].Depth : int.MaxValue;

    // The sheets above that a harness member reaches: through the harness sheet entry named after the bundle on the
    // sheet symbol of each sheet whose harness port carries it up, while the net goes on beyond that sheet.
    private static IEnumerable<int> HarnessAbove(string qualified, int sheetId, SchematicNet net, IReadOnlyList<HierarchySheetInstance> sheets)
    {
        var dot = qualified.IndexOf('.');
        if (dot <= 0 || sheetId < 0 || sheetId >= sheets.Count)
            yield break;
        var bundle = qualified[..dot];
        for (var sheet = sheets[sheetId]; sheet.Parent is { } parent; sheet = parent)
        {
            var carried = sheet.Document.Ports.OfType<SchPort>().Any(p => !string.IsNullOrEmpty(p.HarnessType)
                && string.Equals(p.Name, bundle, StringComparison.OrdinalIgnoreCase));
            var entry = sheet.SheetSymbol?.Entries.OfType<SchSheetEntry>().Any(e => !string.IsNullOrEmpty(e.HarnessType)
                && string.Equals(e.Name, bundle, StringComparison.OrdinalIgnoreCase)) ?? false;
            if (!carried || !entry || net.SheetInstanceIds.All(id => Within(id, sheet, sheets)))
                yield break;
            yield return parent.Index;
        }
    }

    private static bool Within(int sheetId, HierarchySheetInstance root, IReadOnlyList<HierarchySheetInstance> sheets)
    {
        for (var sheet = sheetId >= 0 && sheetId < sheets.Count ? sheets[sheetId] : null; sheet is not null; sheet = sheet.Parent)
            if (ReferenceEquals(sheet, root))
                return true;
        return false;
    }

    private sealed class NetNameComparer : IEqualityComparer<(SchematicNet Net, string Name)>
    {
        public bool Equals((SchematicNet Net, string Name) a, (SchematicNet Net, string Name) b) =>
            ReferenceEquals(a.Net, b.Net) && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((SchematicNet Net, string Name) x) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Net), StringComparer.OrdinalIgnoreCase.GetHashCode(x.Name));
    }

    private static int Rank(Kind kind, NetNamingOptions options) => kind switch
    {
        Kind.Label => options.PowerPortNamesTakePriority ? 1 : 0,
        Kind.Power => options.PowerPortNamesTakePriority ? 0 : 1,
        _ => (int)kind,
    };

    // The room name of a repeated sheet, or the sheet's number when sheet numbers are appended to local nets.
    private static string? Suffix(Candidate chosen, IReadOnlyList<HierarchySheetInstance> sheets, NetIdentifierScope scope, NetNamingOptions options, bool exported)
    {
        if (chosen.SheetId < 0 || chosen.SheetId >= sheets.Count)
            return null;
        var sheet = sheets[chosen.SheetId];
        // Net labels, ports and sheet entries are local to their sheet in a hierarchical design; power ports only
        // under strict hierarchical scope.
        var local = chosen.Kind == Kind.Power
            ? scope == NetIdentifierScope.StrictHierarchical
            : scope is NetIdentifierScope.Hierarchical or NetIdentifierScope.StrictHierarchical;
        if (!local)
            return null;
        if (sheet is { IsMultiChannel: true, RoomName: { Length: > 0 } room })
            return room;
        if (chosen.Kind == Kind.Power || exported || !options.AppendSheetNumberToLocalNets)
            return null;
        return SheetNumber(sheet.Document);
    }

    private static string? SheetNumber(SchDocument document) =>
        document.Parameters.OfType<SchParameter>()
            .FirstOrDefault(p => string.Equals(p.Name, "SheetNumber", StringComparison.OrdinalIgnoreCase))?.Value
            is { Length: > 0 } number && number != "*" ? number.Trim() : null;

    // The suffix goes after the name, or before a differential pair's polarity suffix (ADC0_26_N): the last part of a
    // name in a pair, and a trailing _P or _N whether or not the net is in a pair.
    private static string WithSuffix(SchematicNet net, Candidate chosen, string? suffix)
    {
        if (suffix is null)
            return chosen.Name;
        var underscore = chosen.Name.LastIndexOf('_');
        if (underscore > 0 && (IsPairMember(net) || chosen.Name.EndsWith("_P", StringComparison.OrdinalIgnoreCase)
            || chosen.Name.EndsWith("_N", StringComparison.OrdinalIgnoreCase)))
            return $"{chosen.Name[..underscore]}_{suffix}{chosen.Name[underscore..]}";
        return $"{chosen.Name}_{suffix}";
    }

    private static bool IsPairMember(SchematicNet net) =>
        net.Intents.Any(i => i.Kind == NetIntentKind.DiffPair
            && string.Equals(i.RawName.Trim(), "DifferentialPair", StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.RawValue.Trim(), "True", StringComparison.OrdinalIgnoreCase));
}
