using System.Globalization;
using System.Text.RegularExpressions;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    /// <summary>
    /// The board's layer stack: its signal layers, planes and dielectrics from the top copper to the bottom, and its
    /// solder masks, as Altium's Layer Stack Manager shows them. Change it and give it to <see cref="SetLayerStack"/>.
    /// Null when the board has no layer stack (a <c>new PcbDocument()</c>).
    /// </summary>
    public PcbLayerStackDefinition? GetLayerStack() => PcbLayerStackIO.Read(BoardParameterList());

    /// <summary>
    /// Gives the board the layer stack <paramref name="stack"/>, written as Altium's Layer Stack Manager writes one:
    /// the board's layer tables, its layer sets, its planes' nets and the Layer Stack Manager's own copy of the stack.
    /// Copper layers keep the ids their <see cref="PcbStackLayer.Layer"/> gives; the others take the next free ids in
    /// stack order (inner signal layers 2–31, planes 39–54).
    /// </summary>
    /// <exception cref="InvalidOperationException">The stack is not one Altium can hold (see
    /// <see cref="PcbLayerStackDefinition.Validate"/>); the board has no layer stack to replace (start from
    /// <see cref="AltiumLibrary.CreateBlankPcbDoc"/>); or primitives are on a copper layer the new stack does not have.</exception>
    public void SetLayerStack(PcbLayerStackDefinition stack)
    {
        ArgumentNullException.ThrowIfNull(stack);
        stack.Validate();
        var parameters = BoardParameterList();
        var resolved = PcbLayerStackIO.Resolve(stack);

        var kept = resolved.Where(r => r.Layer.IsCopper).Select(r => r.CopperId).ToHashSet();
        var lost = UsedCopperLayers().Where(l => !kept.Contains(l)).Order().ToList();
        if (lost.Count > 0)
            throw new InvalidOperationException(
                $"Primitives are on {string.Join(", ", lost.Select(l => $"{GetStackup()?.ForLayer(l)?.Name ?? PcbLayerNames.Of(l)} (layer {l})"))}, which the new stack does not have. Move or remove them first, or keep those layers (set PcbStackLayer.Layer).");

        var rewritten = PcbLayerStackIO.Write(parameters, stack, resolved);
        BoardParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in rewritten) BoardParameters[key] = value;
        if (BoardParametersOrdered is not null) BoardParametersOrdered = rewritten;
        _stackupCache = null;
        _mechanicalLayers = null;
    }

    // The board's parameters in order (the ordered view when there is one).
    private List<KeyValuePair<string, string>> BoardParameterList() =>
        BoardParametersOrdered?.ToList() ?? BoardParameters?.ToList() ?? new List<KeyValuePair<string, string>>();

    // The copper layers (2-31 and 39-54; the outer layers are always kept) that primitives are on.
    private HashSet<int> UsedCopperLayers()
    {
        var used = new HashSet<int>();
        void Add(int layer) { if (layer is >= 2 and <= 31 or >= 39 and <= 54) used.Add(layer); }
        foreach (var t in Tracks.Cast<PcbTrack>()) Add(t.Layer);
        foreach (var a in Arcs.Cast<PcbArc>()) Add(a.Layer);
        foreach (var f in Fills.Cast<PcbFill>()) Add(f.Layer);
        foreach (var r in Regions.Cast<PcbRegion>()) Add(r.Layer);
        foreach (var t in Texts.Cast<PcbText>()) Add(t.Layer);
        foreach (var p in Pads.Cast<PcbPad>()) Add(p.Layer);
        foreach (var p in Polygons.Cast<PcbPolygon>()) Add(p.Layer);
        foreach (var v in Vias.Cast<PcbVia>()) { Add(v.StartLayer); Add(v.EndLayer); }
        return used;
    }
}

/// <summary>Reads and writes a board's layer stack in its parameters, as Altium's Layer Stack Manager does.</summary>
internal static partial class PcbLayerStackIO
{
    // LAYERID values: copper 0x0100nnnn (the bottom 0xFFFF), planes 0x0101nnnn, dielectrics 0x0104nnnn.
    private const long CopperBase = 0x01000000, PlaneBase = 0x01010000, DielectricBase = 0x01040000;
    private const long TopPaste = 0x01030008, TopOverlay = 0x01030006, TopSolder = 0x0103000A;
    private const long BottomSolder = 0x0103000B, BottomOverlay = 0x01030007, BottomPaste = 0x01030009;

    [GeneratedRegex(@"^V9_STACK_LAYER(\d+)_(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex StackKey();

    [GeneratedRegex(@"^V9_CACHE_LAYER(\d+)_(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex CacheKey();

    [GeneratedRegex(@"^LAYER_V8_(\d+)_?(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex V8Key();

    [GeneratedRegex(@"^LAYER(\d+)(NAME|PREV|NEXT|COPTHICK|DIELTYPE|DIELCONST|DIELHEIGHT|DIELMATERIAL)$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyKey();

    /// <summary>A stack layer with its board ids worked out.</summary>
    public sealed record Resolved(PcbStackLayer Layer, string Name, int CopperId, long LayerId);

    /// <summary>One row of a layer table: its entries after the row prefix, in order.</summary>
    private sealed class Row
    {
        public List<(string Suffix, string Value)> Entries { get; } = new();
        public string? this[string suffix] => Entries.FirstOrDefault(e => e.Suffix.Equals(suffix, StringComparison.OrdinalIgnoreCase)).Value?.TrimEnd('\r', '\n');
        public long LayerId => long.TryParse(this["LAYERID"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;
    }

    public static string Mils(Coord value) =>
        (value.ToRaw() / 10000.0).ToString("0.####", CultureInfo.InvariantCulture) + "mil";

    private static string Number3(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);

    public static bool TryParseLength(string? text, out Coord value)
    {
        value = Coord.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        double scale;
        if (s.EndsWith("mil", StringComparison.OrdinalIgnoreCase)) { s = s[..^3]; scale = 10000; }
        else if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) { s = s[..^2]; scale = 393700; }
        else if (s.EndsWith("um", StringComparison.OrdinalIgnoreCase)) { s = s[..^2]; scale = 393.7; }
        else if (s.EndsWith('m')) { s = s[..^1]; scale = 393700000; }
        else scale = 10000;
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;
        value = Coord.FromRaw(checked((int)Math.Round(number * scale)));
        return true;
    }

    private static Coord Length(string? text) => TryParseLength(text, out var value) ? value : Coord.Zero;

    private static double Number(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // The rows of a table, by index, from the keys the pattern matches.
    private static SortedDictionary<int, Row> Rows(IEnumerable<KeyValuePair<string, string>> parameters, Regex pattern)
    {
        var rows = new SortedDictionary<int, Row>();
        foreach (var (key, value) in parameters)
        {
            var m = pattern.Match(key);
            if (!m.Success) continue;
            var index = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (!rows.TryGetValue(index, out var row)) rows[index] = row = new Row();
            row.Entries.Add((m.Groups[2].Value, value));
        }
        return rows;
    }

    private static PcbStackLayerKind? KindOf(Row row) => (row.LayerId >> 16) switch
    {
        0x100 => PcbStackLayerKind.Signal,
        0x101 => PcbStackLayerKind.Plane,
        0x104 => row["DIELTYPE"] switch { "1" => PcbStackLayerKind.Core, "2" => PcbStackLayerKind.Prepreg, _ => PcbStackLayerKind.Dielectric },
        _ => null,
    };

    private static int CopperIdOf(long layerId)
    {
        var low = (int)(layerId & 0xFFFF);
        return (layerId >> 16) == 0x101 ? 38 + low : low == 0xFFFF ? 32 : low;
    }

    public static PcbLayerStackDefinition? Read(List<KeyValuePair<string, string>> parameters)
    {
        var rows = Rows(parameters, StackKey()).Values.ToList();
        if (rows.Count == 0) return null;
        var values = Dictionary(parameters);
        var stack = new PcbLayerStackDefinition();
        foreach (var row in rows)
        {
            if (row.LayerId is TopSolder or BottomSolder)
            {
                var mask = row.LayerId == TopSolder ? stack.TopSolderMask : stack.BottomSolderMask;
                mask.Thickness = Length(row["DIELHEIGHT"]);
                mask.DielectricConstant = Number(row["DIELCONST"]);
                mask.Material = row["DIELMATERIAL"] ?? mask.Material;
                continue;
            }
            if (KindOf(row) is not { } kind) continue;
            var layer = new PcbStackLayer { Kind = kind, Name = row["NAME"] };
            if (layer.IsCopper)
            {
                layer.Thickness = Length(row["COPTHICK"]);
                layer.Layer = CopperIdOf(row.LayerId);
                layer.Orientation = row["COPPERORIENTATION"] == "1";
                if (kind == PcbStackLayerKind.Plane)
                {
                    layer.Pullback = Length(row["PULLBACKDISTANCE"] ?? "20mil");
                    var net = values.GetValueOrDefault($"PLANE{layer.Layer - 38}NETNAME")?.TrimEnd('\r', '\n');
                    layer.Net = string.IsNullOrEmpty(net) || net == "(No Net)" ? null : net;
                }
            }
            else
            {
                layer.Thickness = Length(row["DIELHEIGHT"]);
                layer.Material = row["DIELMATERIAL"];
                layer.DielectricConstant = Number(row["DIELCONST"]);
                layer.LossTangent = row["DIELLOSSTANGENT"] is { } df ? Number(df) : null;
                layer.DielectricNumber = (int)(row.LayerId & 0xFFFF);
            }
            stack.Layers.Add(layer);
        }
        return stack;
    }

    private static Dictionary<string, string> Dictionary(IEnumerable<KeyValuePair<string, string>> parameters)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in parameters) values.TryAdd(key, value);
        return values;
    }

    /// <summary>The stack's layers with names and ids: given ids kept, the rest the next free in stack order.</summary>
    public static List<Resolved> Resolve(PcbLayerStackDefinition stack)
    {
        var signals = stack.Layers.Where(l => l.Kind == PcbStackLayerKind.Signal).ToList();
        var taken = stack.CopperLayers.Select(l => l.Layer).OfType<int>().ToHashSet();
        var takenDielectric = stack.Layers.Where(l => l.IsDielectric).Select(l => l.DielectricNumber).OfType<int>()
            .GroupBy(n => n).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        int NextFree(int from, int to, HashSet<int> used)
        {
            for (var id = from; id <= to; id++) if (used.Add(id)) return id;
            throw new InvalidOperationException("The stack has more layers than Altium has ids for.");
        }

        var result = new List<Resolved>();
        int inner = 0, plane = 0, core = 0, dielectric = 0;
        foreach (var layer in stack.Layers)
        {
            switch (layer.Kind)
            {
                case PcbStackLayerKind.Signal:
                {
                    var isTop = ReferenceEquals(layer, signals[0]);
                    var isBottom = ReferenceEquals(layer, signals[^1]);
                    var id = isTop ? 1 : isBottom ? 32 : layer.Layer ?? NextFree(2, 31, taken);
                    if (!isTop && !isBottom) inner++;
                    var name = layer.Name ?? (isTop ? "Top Layer" : isBottom ? "Bottom Layer" : $"Layer {inner}");
                    result.Add(new Resolved(layer, name, id, CopperBase + (id == 32 ? 0xFFFF : id)));
                    break;
                }
                case PcbStackLayerKind.Plane:
                {
                    plane++;
                    var id = layer.Layer ?? NextFree(39, 54, taken);
                    result.Add(new Resolved(layer, layer.Name ?? $"Plane {plane}", id, PlaneBase + (id - 38)));
                    break;
                }
                default:
                {
                    var name = layer.Name ?? (layer.Kind == PcbStackLayerKind.Core ? $"Core {++core}" : $"Dielectric {++dielectric}");
                    result.Add(new Resolved(layer, name, 0, 0));
                    break;
                }
            }
        }
        // Dielectrics: the number each was read with when distinct, the next free in stack order otherwise (1 first:
        // Altium keeps Dielectric 1's place in its layer cache).
        var numbers = new HashSet<int>(takenDielectric);
        for (var i = 0; i < result.Count; i++)
        {
            if (!result[i].Layer.IsDielectric) continue;
            var number = result[i].Layer.DielectricNumber is { } n && takenDielectric.Contains(n) ? n : NextFree(1, 0xFFFF, numbers);
            result[i] = result[i] with { LayerId = DielectricBase + number };
        }
        return result;
    }

    /// <summary>The parameters with the stack written into them.</summary>
    public static List<KeyValuePair<string, string>> Write(List<KeyValuePair<string, string>> parameters, PcbLayerStackDefinition stack, List<Resolved> resolved)
    {
        var stackRows = Rows(parameters, StackKey());
        if (stackRows.Count == 0)
            throw new InvalidOperationException("The board has no layer stack to replace: start from AltiumLibrary.CreateBlankPcbDoc().");
        var cacheRows = Rows(parameters, CacheKey());
        var v8Rows = Rows(parameters, V8Key());
        var values = Dictionary(parameters);

        // The sub-stack every stack row names in its context keys.
        var subStack = values.GetValueOrDefault("V9_SUBSTACK0_ID")
            ?? stackRows.Values.SelectMany(r => r.Entries).Select(e => e.Suffix).FirstOrDefault(s => s.StartsWith('{'))?.Split('}')[0] + "}"
            ?? "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";

        // GUIDs and USEDBYPRIMS flags of the layers the board has now, by LAYERID.
        var old = stackRows.Values.GroupBy(r => r.LayerId).ToDictionary(g => g.Key, g => g.First());
        string GuidOf(long layerId) => old.TryGetValue(layerId, out var row) && row["ID"] is { } id ? id : NewGuid();

        // The rows of the new stack, top paste to bottom paste, in the stack table's form.
        var rows = new List<(string Name, long LayerId, List<(string, string)> Body, PcbStackupDocument.Layer? Xml)>();
        void Add(string name, long layerId, List<(string, string)> body, string? xmlType, List<(string, string, string?)>? xmlProperties)
        {
            var guid = GuidOf(layerId);
            var context = old.TryGetValue(layerId, out var row) ? row : null;
            var entries = new List<(string, string)>
            {
                (subStack + "CONTEXT", "0"),
                (subStack + "USEDBYPRIMS", context?[subStack + "USEDBYPRIMS"] ?? "FALSE"),
                ("ID", guid), ("NAME", name), ("LAYERID", layerId.ToString(CultureInfo.InvariantCulture)),
                ("USEDBYPRIMS", context?["USEDBYPRIMS"] ?? "FALSE"),
            };
            entries.AddRange(body);
            rows.Add((name, layerId, entries, xmlType is null ? null : new PcbStackupDocument.Layer(guid, xmlType, name, xmlProperties!)));
        }
        List<(string, string)> Mask(PcbSolderMaskCoat mask) =>
            [("DIELTYPE", "3"), ("DIELCONST", Number3(mask.DielectricConstant)), ("DIELHEIGHT", Mils(mask.Thickness)),
             ("DIELMATERIAL", mask.Material), ("COVERLAY_EXPANSION", "0mil")];
        List<(string, string, string?)> MaskXml(PcbSolderMaskCoat mask) =>
            [PcbStackupDocument.Length("Thickness", mask.Thickness), PcbStackupDocument.Text("Material", mask.Material),
             PcbStackupDocument.Number("DielectricConstant", mask.DielectricConstant), ("CoverlayExpansion", "LengthValue", "0mil")];

        Add(old.GetValueOrDefault(TopPaste)?["NAME"] ?? "Top Paste", TopPaste, [], null, null);
        Add(old.GetValueOrDefault(TopOverlay)?["NAME"] ?? "Top Overlay", TopOverlay, [], PcbStackupDocument.OverlayType, []);
        Add(old.GetValueOrDefault(TopSolder)?["NAME"] ?? "Top Solder", TopSolder, Mask(stack.TopSolderMask), PcbStackupDocument.SolderMaskType, MaskXml(stack.TopSolderMask));
        for (var i = 0; i < resolved.Count; i++)
        {
            var (layer, name, copperId, layerId) = resolved[i];
            switch (layer.Kind)
            {
                case PcbStackLayerKind.Signal:
                {
                    var placement = copperId == 1 ? 1 : copperId == 32 ? 2 : 0;
                    // A layer made in code: on the bottom, or on top of a core, the foil faces down (as the Layer Stack
                    // Manager sets it); a layer read from a board keeps what it had.
                    var below = i + 1 < resolved.Count ? resolved[i + 1].Layer : null;
                    var orientation = layer.Orientation is { } read ? (read ? 1 : 0)
                        : copperId == 32 || (placement == 0 && below?.Kind == PcbStackLayerKind.Core) ? 1 : 0;
                    var body = new List<(string, string)> { ("COPTHICK", Mils(layer.Thickness)) };
                    if (orientation == 1) body.Add(("COPPERORIENTATION", "1"));
                    body.Add(("COMPONENTPLACEMENT", placement.ToString(CultureInfo.InvariantCulture)));
                    Add(name, layerId, body, PcbStackupDocument.SignalType,
                        [PcbStackupDocument.Length("Thickness", layer.Thickness),
                         PcbStackupDocument.Placement(placement switch { 1 => "BodyUp", 2 => "BodyDown", _ => "None" }),
                         PcbStackupDocument.Int("CopperOrientation", orientation)]);
                    break;
                }
                case PcbStackLayerKind.Plane:
                    Add(name, layerId, [("COPTHICK", Mils(layer.Thickness)), ("PULLBACKDISTANCE", Mils(layer.Pullback))], PcbStackupDocument.PlaneType,
                        [PcbStackupDocument.Length("Thickness", layer.Thickness), PcbStackupDocument.Length("PullbackDistance", layer.Pullback)]);
                    break;
                default:
                {
                    var type = layer.Kind switch { PcbStackLayerKind.Core => "1", PcbStackLayerKind.Prepreg => "2", _ => "0" };
                    var body = new List<(string, string)>
                    {
                        ("DIELTYPE", type), ("DIELCONST", Number3(layer.DielectricConstant)), ("DIELHEIGHT", Mils(layer.Thickness)),
                        ("DIELMATERIAL", layer.Material ?? ""),
                    };
                    if (layer.LossTangent is { } df) body.Add(("DIELLOSSTANGENT", Number3(df)));
                    Add(name, layerId, body,
                        layer.Kind switch { PcbStackLayerKind.Core => PcbStackupDocument.CoreType, PcbStackLayerKind.Prepreg => PcbStackupDocument.PrepregType, _ => PcbStackupDocument.DielectricType },
                        [PcbStackupDocument.Length("Thickness", layer.Thickness), PcbStackupDocument.Text("Material", layer.Material ?? ""),
                         PcbStackupDocument.Number("DielectricConstant", layer.DielectricConstant),
                         layer.LossTangent is { } loss ? PcbStackupDocument.Number("LossTangent", loss) : ("LossTangent", "DimensionlessValue", null)]);
                    break;
                }
            }
        }
        Add(old.GetValueOrDefault(BottomSolder)?["NAME"] ?? "Bottom Solder", BottomSolder, Mask(stack.BottomSolderMask), PcbStackupDocument.SolderMaskType, MaskXml(stack.BottomSolderMask));
        Add(old.GetValueOrDefault(BottomOverlay)?["NAME"] ?? "Bottom Overlay", BottomOverlay, [], PcbStackupDocument.OverlayType, []);
        Add(old.GetValueOrDefault(BottomPaste)?["NAME"] ?? "Bottom Paste", BottomPaste, [], null, null);
        var byLayerId = rows.ToDictionary(r => r.LayerId);

        // The stack table: the rows as they are.
        var stackBlock = rows.SelectMany((r, i) => r.Body.Select(e => Entry($"V9_STACK_LAYER{i}_", e))).ToList();

        // The layer cache: every layer Altium knows. Stack rows replace their entries; mid-layer and plane slots the
        // stack does not use go back to Altium's defaults; dielectric 1 keeps its place and the others follow the rest.
        var cache = new List<List<(string, string)>>();
        var cached = new HashSet<long>();
        foreach (var row in cacheRows.Values)
        {
            var id = row.LayerId;
            cached.Add(id);
            if (byLayerId.TryGetValue(id, out var stackRow)) { cache.Add(stackRow.Body); continue; }
            var wasUsed = old.ContainsKey(id);
            var guid = wasUsed ? NewGuid() : row["ID"] ?? NewGuid();
            if ((id >> 16) == 0x100 && (id & 0xFFFF) is >= 2 and <= 31 && (wasUsed || row["NAME"] is null))
                cache.Add([("ID", guid), ("NAME", $"Mid-Layer {(id & 0xFFFF) - 1}"), ("LAYERID", Id(id)), ("USEDBYPRIMS", "FALSE"), ("COPTHICK", "1.4mil"), ("COMPONENTPLACEMENT", "0")]);
            else if ((id >> 16) == 0x101 && (wasUsed || row["NAME"] is null))
                cache.Add([("ID", guid), ("NAME", $"Internal Plane {id & 0xFFFF}"), ("LAYERID", Id(id)), ("USEDBYPRIMS", "FALSE"), ("COPTHICK", "1.4mil"), ("PULLBACKDISTANCE", "20mil")]);
            else cache.Add(row.Entries);
        }
        foreach (var row in rows.Where(r => !cached.Contains(r.LayerId)).OrderBy(r => r.LayerId))
            cache.Add(row.Body);
        var cacheBlock = cache.SelectMany((entries, i) => entries.Select(e => Entry($"V9_CACHE_LAYER{i}_", e))).ToList();

        // The V8 table: the stack rows (without copper orientation, which it does not keep), then its other layers.
        var stackIds = rows.Select(r => r.LayerId).ToHashSet();
        var v8 = rows.Select(r => r.Body.Where(e => !e.Item1.Equals("COPPERORIENTATION", StringComparison.OrdinalIgnoreCase)).ToList()).ToList();
        v8.AddRange(v8Rows.Values.Where(r => !stackIds.Contains(r.LayerId) && (r.LayerId >> 16) is not (0x100 or 0x101 or 0x104)).Select(r => r.Entries));
        var v8Block = v8.SelectMany((entries, i) => entries.Select(e => V8Entry(i, e))).ToList();

        var result = Replace(parameters, StackKey(), stackBlock);
        result = Replace(result, CacheKey(), cacheBlock);
        result = Replace(result, V8Key(), v8Block);
        var before = old.Keys.Where(id => (id >> 16) is 0x100 or 0x101).Select(CopperIdOf).ToHashSet();
        result = WriteLegacy(result, resolved, before);
        result = WriteLayerSets(result, resolved);
        result = WritePlaneNets(result, resolved);
        return WriteDocument(result, subStack, rows.Where(r => r.Xml is not null).Select(r => r.Xml!).ToList(), resolved, stack);
    }

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static string NewGuid() => "{" + System.Guid.NewGuid().ToString().ToUpperInvariant() + "}";

    private static KeyValuePair<string, string> Entry(string prefix, (string Suffix, string Value) e) => new(prefix + e.Suffix, e.Value);

    // V8 keys put an underscore only before a braced suffix: LAYER_V8_5ID, LAYER_V8_5_{...}CONTEXT.
    private static KeyValuePair<string, string> V8Entry(int index, (string Suffix, string Value) e) =>
        new($"LAYER_V8_{index}{(e.Suffix.StartsWith('{') ? "_" : "")}{e.Suffix}", e.Value);

    // The keys the pattern matches replaced by the block, where the first of them was.
    private static List<KeyValuePair<string, string>> Replace(List<KeyValuePair<string, string>> parameters, Regex pattern, List<KeyValuePair<string, string>> block)
    {
        var at = parameters.FindIndex(kv => pattern.IsMatch(kv.Key));
        var result = parameters.Where(kv => !pattern.IsMatch(kv.Key)).ToList();
        if (block.Count > 0) result.InsertRange(at < 0 ? result.Count : Math.Min(at, result.Count), block);
        return result;
    }

    private static void Set(List<KeyValuePair<string, string>> parameters, string key, string value)
    {
        var at = parameters.FindIndex(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) parameters[at] = new(parameters[at].Key, WithLineEnd(parameters[at].Value, value));
        else parameters.Add(new(key, value));
    }

    /// <summary>
    /// <paramref name="value"/> with the line break <paramref name="old"/> ends with: Altium breaks a board record's
    /// text into lines, the break kept on the value before it.
    /// </summary>
    public static string WithLineEnd(string old, string value)
    {
        var end = old.Length - old.TrimEnd('\r', '\n').Length;
        return end == 0 ? value : value + old[^end..];
    }

    // The legacy per-layer table (LAYERn): copper layers chained top to bottom by PREV/NEXT, each with the dielectric
    // below it; the layers not in the stack back to Altium's defaults.
    private static List<KeyValuePair<string, string>> WriteLegacy(List<KeyValuePair<string, string>> parameters, List<Resolved> resolved, HashSet<int> before)
    {
        var result = parameters.ToList();
        var present = result.Where(kv => LegacyKey().IsMatch(kv.Key)).Select(kv => int.Parse(LegacyKey().Match(kv.Key).Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
        var copper = resolved.Where(r => r.Layer.IsCopper).ToList();
        foreach (var id in Enumerable.Range(1, 32).Concat(Enumerable.Range(39, 16)))
        {
            if (!present.Contains(id)) continue;
            var at = copper.FindIndex(r => r.CopperId == id);
            if (at < 0 && !before.Contains(id)) continue;      // Altium leaves layers out of both stacks as they were
            if (at < 0)
            {
                Set(result, $"LAYER{id}NAME", id >= 39 ? $"Internal Plane {id - 38}" : $"Mid-Layer {id - 1}");
                Set(result, $"LAYER{id}PREV", "0");
                Set(result, $"LAYER{id}NEXT", "0");
                Set(result, $"LAYER{id}COPTHICK", "1.4mil");
                SetDielectric(result, id, null);
                continue;
            }
            var self = copper[at];
            Set(result, $"LAYER{id}NAME", self.Name);
            Set(result, $"LAYER{id}PREV", at == 0 ? "0" : Id(copper[at - 1].CopperId));
            Set(result, $"LAYER{id}NEXT", at == copper.Count - 1 ? "0" : Id(copper[at + 1].CopperId));
            Set(result, $"LAYER{id}COPTHICK", Mils(self.Layer.Thickness));
            var below = resolved.Skip(resolved.IndexOf(self) + 1).TakeWhile(r => r.Layer.IsDielectric).Select(r => r.Layer).ToList();
            SetDielectric(result, id, below);
        }
        return result;
    }

    // The dielectric under a copper layer: one as it is; several as Altium's "Composite dielectric", their heights
    // added and the first one's type and constant; none (the bottom) as Altium's defaults.
    private static void SetDielectric(List<KeyValuePair<string, string>> parameters, int id, List<PcbStackLayer>? below)
    {
        var first = below is { Count: > 0 } ? below[0] : null;
        Set(parameters, $"LAYER{id}DIELTYPE", first is null ? "0" : first.Kind switch { PcbStackLayerKind.Core => "1", PcbStackLayerKind.Prepreg => "2", _ => "0" });
        Set(parameters, $"LAYER{id}DIELCONST", first is null ? "4.800" : Number3(first.DielectricConstant));
        Set(parameters, $"LAYER{id}DIELHEIGHT", first is null ? "12.6mil" : Mils(Coord.FromRaw(below!.Sum(l => l.Thickness.ToRaw()))));
        Set(parameters, $"LAYER{id}DIELMATERIAL", first is null ? "FR-4" : below!.Count > 1 ? "Composite dielectric" : first.Material ?? "");
    }

    // The layer sets listing copper: &All Layers and &Signal Layers name the inner signal layers (MidLayer{id-1}) after
    // the outer ones, &Plane Layers the planes (InternalPlane{n}).
    private static List<KeyValuePair<string, string>> WriteLayerSets(List<KeyValuePair<string, string>> parameters, List<Resolved> resolved)
    {
        var result = parameters.ToList();
        var mids = resolved.Where(r => r.Layer.Kind == PcbStackLayerKind.Signal && r.CopperId is >= 2 and <= 31)
            .OrderBy(r => r.CopperId).Select(r => $"MidLayer{r.CopperId - 1}").ToList();
        var planes = resolved.Where(r => r.Layer.Kind == PcbStackLayerKind.Plane).OrderBy(r => r.CopperId).Select(r => $"InternalPlane{r.CopperId - 38}").ToList();
        static bool IsCopperToken(string t) => t.StartsWith("MidLayer", StringComparison.OrdinalIgnoreCase) || t.StartsWith("InternalPlane", StringComparison.OrdinalIgnoreCase);
        for (var i = 0; i < result.Count; i++)
        {
            var m = Regex.Match(result[i].Key, @"^LAYERSET(\d+)NAME$", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            var name = result[i].Value;
            var layersKey = $"LAYERSET{m.Groups[1].Value}LAYERS";
            var at = result.FindIndex(kv => kv.Key.Equals(layersKey, StringComparison.OrdinalIgnoreCase));
            if (at < 0) continue;
            var tokens = result[at].Value.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            List<string> insert;
            string after;
            if (name.Equals("&All Layers", StringComparison.OrdinalIgnoreCase)) { insert = mids.Concat(planes).ToList(); after = "BottomPaste"; }
            else if (name.Equals("&Signal Layers", StringComparison.OrdinalIgnoreCase)) { insert = mids; after = "BottomLayer"; }
            else if (name.Equals("&Plane Layers", StringComparison.OrdinalIgnoreCase))
            {
                result[at] = new(result[at].Key, string.Join(",", planes));
                var active = $"LAYERSET{m.Groups[1].Value}ACTIVELAYER.7";
                var activeAt = result.FindIndex(kv => kv.Key.Equals(active, StringComparison.OrdinalIgnoreCase));
                if (activeAt >= 0) result[activeAt] = new(result[activeAt].Key, planes.Count == 0 ? "UNKNOWN" : $"PLANE{resolved.Where(r => r.Layer.Kind == PcbStackLayerKind.Plane).Min(r => r.CopperId) - 38}");
                continue;
            }
            else continue;
            // The copper tokens that stay keep their places; those gone go; new ones follow the last copper token
            // (or the outer layer's token).
            var wanted = insert.ToHashSet(StringComparer.OrdinalIgnoreCase);
            tokens.RemoveAll(t => IsCopperToken(t) && !wanted.Contains(t));
            var missing = insert.Where(t => !tokens.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
            if (missing.Count > 0)
            {
                var position = tokens.FindLastIndex(IsCopperToken) + 1;
                if (position == 0) position = tokens.FindIndex(t => t.Equals(after, StringComparison.OrdinalIgnoreCase)) + 1;
                if (position <= 0) position = tokens.Count;
                tokens.InsertRange(position, missing);
            }
            result[at] = new(result[at].Key, string.Join(",", tokens));
        }
        return result;
    }

    private static List<KeyValuePair<string, string>> WritePlaneNets(List<KeyValuePair<string, string>> parameters, List<Resolved> resolved)
    {
        var result = parameters.ToList();
        for (var n = 1; n <= PcbLayerStackDefinition.MaxPlanes; n++)
        {
            // Only the stack's planes: Altium leaves the net of a plane taken out of the stack where it was.
            var plane = resolved.FirstOrDefault(r => r.Layer.Kind == PcbStackLayerKind.Plane && r.CopperId == 38 + n);
            if (plane is not null) Set(result, $"PLANE{n}NETNAME", plane.Layer.Net ?? "(No Net)");
        }
        return result;
    }

    // The Layer Stack Manager's copy of the stack, when the board has one, made to match.
    private static List<KeyValuePair<string, string>> WriteDocument(List<KeyValuePair<string, string>> parameters, string subStack,
        List<PcbStackupDocument.Layer> layers, List<Resolved> resolved, PcbLayerStackDefinition stack)
    {
        var at = parameters.FindIndex(kv => kv.Key.Equals("V9_STACKCUSTOMDATA", StringComparison.OrdinalIgnoreCase));
        if (at < 0 || PcbStackupDocument.Decode(parameters[at].Value) is not { } document) return parameters;
        var copper = resolved.Where(r => r.Layer.IsCopper).ToList();
        var top = layers.First(l => l.Name == copper[0].Name && l.TypeId == PcbStackupDocument.SignalType).Id;
        var bottom = layers.Last(l => l.Name == copper[^1].Name && l.TypeId == PcbStackupDocument.SignalType).Id;
        PcbStackupDocument.Update(document, subStack.Trim('{', '}'), layers, top, bottom, copper.Count, IsSymmetric(stack));
        var result = parameters.ToList();
        result[at] = new(result[at].Key, PcbStackupDocument.Encode(document));
        return result;
    }

    // Whether the stack reads the same from the bottom up: kinds, thicknesses and materials mirrored, and the masks alike.
    private static bool IsSymmetric(PcbLayerStackDefinition stack)
    {
        var layers = stack.Layers;
        for (int i = 0, j = layers.Count - 1; i < j; i++, j--)
            if (layers[i].Kind != layers[j].Kind || layers[i].Thickness != layers[j].Thickness
                || !string.Equals(layers[i].Material, layers[j].Material, StringComparison.Ordinal)
                || Math.Abs(layers[i].DielectricConstant - layers[j].DielectricConstant) > 1e-9)
                return false;
        return stack.TopSolderMask.Thickness == stack.BottomSolderMask.Thickness
            && Math.Abs(stack.TopSolderMask.DielectricConstant - stack.BottomSolderMask.DielectricConstant) < 1e-9;
    }

    /// <summary>Renames a layer in the Layer Stack Manager's copy, when the board has one.</summary>
    public static void Rename(List<KeyValuePair<string, string>> parameters, string layerGuid, string name)
    {
        var at = parameters.FindIndex(kv => kv.Key.Equals("V9_STACKCUSTOMDATA", StringComparison.OrdinalIgnoreCase));
        if (at < 0 || PcbStackupDocument.Decode(parameters[at].Value) is not { } document) return;
        PcbStackupDocument.Rename(document, layerGuid, name);
        parameters[at] = new(parameters[at].Key, PcbStackupDocument.Encode(document));
    }
}
