using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Serialization;

/// <summary>
/// Keeps the PcbDoc storages that name board objects by their position in a list right when the board changes:
/// <list type="bullet">
/// <item><c>ViaInstancing</c>: every via again, grouped by stack, with its index in <c>Vias6</c>, net, component
/// and location. Where a board has it, Altium takes its vias from here and not from <c>Vias6</c>, so a copy left
/// as read brings back removed vias, loses added ones, and puts a footprint's vias on whichever component now has
/// the old component's number (which then shows as big as the distance between the two).</item>
/// <item><c>PadViaCacheLibraryLinksSection</c>: for every pad, then every via, the index of its template in
/// <c>PadViaLibraryCache</c>, which is the template whose id is the pad's or via's identity GUID.</item>
/// <item><c>CustomShapes</c>: the index of each pad whose copper is a region.</item>
/// <item><c>DrillManager</c>: the drill table's tools, each with the index of every pad and via it drills.</item>
/// <item>The DRC markers (<c>T...Violation</c> and <c>WaivedViolations</c>): the objects and rule of each.</item>
/// </list>
/// The first three are written from the board as it is; one that still describes the board is written back byte
/// for byte. Drill tools and markers are tied to their objects by <see cref="Attach"/> after a read and numbered again on a save.
/// The formats are as found in every board of a set of 27 saved by Altium.
/// </summary>
internal static class PcbStoredIndexes
{
    private const string ViaInstancing = "ViaInstancing";
    private const string TemplateLinks = "PadViaCacheLibraryLinksSection";
    private const string CustomShapes = "CustomShapes";
    private const string WaivedViolations = "WaivedViolations";
    private const string DrillManager = "DrillManager";

    // A via record (321 bytes): an instance entry holds its first 21 bytes (header and location), then bytes
    // 31-73; the bytes between and after are those of the group's template.
    private const int ViaRecordLength = 321, HeaderEnd = 21, StackEnd = 31, SettingsEnd = 74, TailStart = 308;
    private const int InstanceLength = HeaderEnd + (SettingsEnd - StackEnd);
    private const int EntryLength = 4 + 4 + InstanceLength + 4 + (ViaRecordLength - TailStart) + 4;
    private const int IdentityStart = 259, IdentityEnd = 275;

    private static readonly Regex MarkerReference = new(@"\|PRIM(?<n>\d+)ID=(?<id>[^|\0]*)\|PRIM\k<n>INDEX=(?<index>\d+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MarkerRule = new(@"\|RULEINDEX=(?<index>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A DRC marker with the parameters that hold an index, and the object each names.</summary>
    internal sealed record Marker(string Text, List<(string Key, object Target)> References);

    /// <summary>A marker storage as read: its bytes, and its markers.</summary>
    internal sealed record MarkerStream(byte[] Source, List<Marker> Markers);

    /// <summary>A tool of the drill table as read: its parameters, and the pads and vias it drills with the hole each then had.</summary>
    internal sealed record DrillTool(byte[] Parameters, List<(PcbPad Pad, string Hole)> Pads, List<(PcbVia Via, string Hole)> Vias);

    /// <summary>The drill table's storage as read: its bytes, and its tools; none when they did not describe the board.</summary>
    internal sealed record DrillTable(byte[] Source, int Version, List<DrillTool>? Tools, byte[] Tail);

    private static bool IsMarkerStorage(string name) =>
        name.Length > 10 && name[0] == 'T' && name.EndsWith("Violation", StringComparison.OrdinalIgnoreCase);

    // ----- Reading -----

    /// <summary>
    /// Ties each DRC marker to its objects while the indexes read are still right. Returns whether they are: false
    /// when the via or template copy does not describe the board, as in a file changed and saved by a program that
    /// copied these storages as they were.
    /// </summary>
    public static bool Attach(PcbDocument document)
    {
        var upToDate = IsUpToDate(document);
        document.StoredIndexesUpToDate = upToDate;
        document.RecordObjectBaseline();
        if (document.AdditionalStreams?.TryGetValue(DrillManager + "/Data", out var drills) == true)
            document.DrillTable = ReadDrillTable(document, drills);

        foreach (var (key, data) in document.AdditionalStreams ?? [])
        {
            var slash = key.IndexOf('/');
            if (slash <= 0 || !key.EndsWith("/Data", StringComparison.OrdinalIgnoreCase) || !IsMarkerStorage(key[..slash])) continue;
            if (ReadBlocks(data) is not { } blocks) continue;
            document.MarkerStreams[key[..slash]] = new MarkerStream(data,
                blocks.Select(text => new Marker(text, References(document, text))).ToList());
        }
        foreach (var storage in document.NamedParameterStorages)
            if (IsMarkerStorage(storage.Name) || storage.Name.Equals(WaivedViolations, StringComparison.OrdinalIgnoreCase))
                foreach (var record in storage.Records)
                    document.MarkerRecords[record] = References(document, TextOf(record));
        return upToDate;
    }

    private static bool IsUpToDate(PcbDocument document)
    {
        if (document.AdditionalStreams is not { } streams) return true;
        if (streams.TryGetValue(ViaInstancing + "/Data", out var instancing)
            && !DescribesVias(instancing, document.Vias.Cast<PcbVia>().Select(PcbLibWriter.ViaRecord).ToList()))
            return false;
        return !streams.TryGetValue(TemplateLinks + "/Data", out var links)
            || TemplateIndexes(document) is not { } templates
            || BuildTemplateLinks(document, templates).AsSpan().SequenceEqual(links);
    }

    private static List<(string, object)> References(PcbDocument document, string text)
    {
        var references = new List<(string, object)>();
        foreach (Match m in MarkerReference.Matches(text))
            if (Collection(document, m.Groups["id"].Value) is { } list && At(list, m.Groups["index"].Value) is { } target)
                references.Add(($"PRIM{m.Groups["n"].Value}INDEX", target));
        if (MarkerRule.Match(text) is { Success: true } rule && At(document.Rules, rule.Groups["index"].Value) is { } named)
            references.Add(("RULEINDEX", named));
        return references;

        static object? At(IReadOnlyList<object> list, string index) =>
            int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < list.Count ? list[i] : null;
    }

    private static IReadOnlyList<object>? Collection(PcbDocument document, string objectId) => objectId switch
    {
        "Component" => document.Components,
        "Net" => document.Nets,
        "DifferentialPair" => document.DifferentialPairs,
        "Polygon" => document.Polygons,
        _ => PcbIdentityReconciler.ObjectIdCollection(document, objectId),
    };

    private static readonly string[] MarkerObjectIds =
        ["Arc", "Pad", "Via", "Track", "Text", "Fill", "Region", "ComponentBody", "Component", "Net", "DifferentialPair", "Polygon"];

    // ----- Writing -----

    /// <summary>
    /// Gives each pad and via whose template the board's pad and via cache lacks (one added in code, or from
    /// another library) the template of a pad or via of the board with the same stack, when there is one; and
    /// those added in code without a template GUID one GUID for each stack, as Altium does.
    /// </summary>
    public static void AssignTemplates(PcbDocument document)
    {
        var templates = TemplateIndexes(document) ?? [];
        Share(document.Pads.Cast<PcbPad>().ToList(), PcbLibWriter.PadStackKey, p => p.IdentityGuid, p => p.IsIdentityGuidSet,
            (to, from) => (to.IdentityGuid, to.IdentityGuidB) = (from.IdentityGuid, from.IdentityGuidB));
        Share(document.Vias.Cast<PcbVia>().ToList(), PcbLibWriter.ViaStackKey, v => v.IdentityGuid, v => v.IsIdentityGuidSet,
            (to, from) => (to.IdentityGuid, to.IdentityGuidB) = (from.IdentityGuid, from.IdentityGuidB));

        void Share<T>(List<T> all, Func<T, string> stackOf, Func<T, Guid> guid, Func<T, bool> isSet, Action<T, T> copy) where T : class
        {
            bool InCache(T item) => isSet(item) && templates.ContainsKey(guid(item));
            // Only a board with a cache says which GUIDs are templates; one without keeps those it has.
            var wanting = all.Where(item => !isSet(item) || (templates.Count > 0 && !InCache(item))).ToList();
            if (wanting.Count == 0) return;
            var known = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in all.Where(InCache).Concat(all.Where(i => isSet(i) && !InCache(i))))
                known.TryAdd(stackOf(item), item);
            foreach (var item in wanting)
            {
                var stack = stackOf(item);
                if (!known.TryGetValue(stack, out var same))
                {
                    copy(item, item);   // its own new GUID becomes the stack's
                    known[stack] = item;
                }
                else if (!ReferenceEquals(same, item) && (!isSet(item) || InCache(same)))
                    copy(item, same);
            }
        }
    }

    /// <summary>The document's additional streams, with those that hold indexes as the board now is.</summary>
    public static Dictionary<string, byte[]> StreamsToWrite(PcbDocument document)
    {
        var streams = new Dictionary<string, byte[]>(document.AdditionalStreams ?? [], StringComparer.OrdinalIgnoreCase);

        if (streams.TryGetValue(ViaInstancing + "/Data", out var instancing))
        {
            var records = document.Vias.Cast<PcbVia>().Select(PcbLibWriter.ViaRecord).ToList();
            if (records.Count == 0)
                RemoveStorage(streams, ViaInstancing);   // as in a board without vias
            else if (!DescribesVias(instancing, records))
            {
                streams[ViaInstancing + "/Data"] = BuildViaInstancing(records, out var groups);
                streams[ViaInstancing + "/Header"] = BitConverter.GetBytes(groups);
            }
        }

        if (streams.ContainsKey(TemplateLinks + "/Data") && TemplateIndexes(document) is { } templates)
        {
            var links = BuildTemplateLinks(document, templates);
            streams[TemplateLinks + "/Data"] = links;
            streams[TemplateLinks + "/Header"] = BitConverter.GetBytes(links.Length / TemplateLinkLength);
        }

        if (document.DrillTable is { } table && streams.TryGetValue(DrillManager + "/Data", out var drills) && ReferenceEquals(drills, table.Source))
        {
            // Without the storage Altium makes the table again, so one that cannot be put right is left out.
            if (BuildDrillTable(document, table) is { } rebuilt) streams[DrillManager + "/Data"] = rebuilt;
            else RemoveStorage(streams, DrillManager);
        }

        if (document.MarkerStreams.Count > 0)
        {
            var positions = Positions(document);
            foreach (var (name, markers) in document.MarkerStreams)
            {
                // Bytes the caller put there are the caller's.
                if (!streams.TryGetValue(name + "/Data", out var data) || !ReferenceEquals(data, markers.Source)) continue;
                var texts = document.StoredIndexesUpToDate
                    ? markers.Markers.Select(m => Renumber(m, positions)).OfType<string>().ToList()
                    : [];
                if (texts.Count == 0 && markers.Markers.Count > 0)
                {
                    RemoveStorage(streams, name);
                    continue;
                }
                if (texts.SequenceEqual(markers.Markers.Select(m => m.Text))) continue;
                streams[name + "/Data"] = WriteBlocks(texts);
                streams[name + "/Header"] = BitConverter.GetBytes(texts.Count);
            }
        }
        return streams;
    }

    /// <summary>The parameter storages to write, with those that hold indexes as the board now is.</summary>
    public static List<PcbNamedParameterStorage> ParameterStoragesToWrite(PcbDocument document)
    {
        var result = new List<PcbNamedParameterStorage>(document.NamedParameterStorages.Count + 1);
        Dictionary<object, int>? positions = null;
        var hasCustomShapes = false;
        foreach (var storage in document.NamedParameterStorages)
        {
            if (storage.Name.Equals(CustomShapes, StringComparison.OrdinalIgnoreCase))
            {
                hasCustomShapes = true;
                if (BuildCustomShapes(document, storage) is { } shapes) result.Add(shapes);
                continue;
            }

            var isMarkers = IsMarkerStorage(storage.Name);
            if (!isMarkers && !storage.Name.Equals(WaivedViolations, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(storage);
                continue;
            }

            var written = new PcbNamedParameterStorage { Name = storage.Name, Header = storage.Header };
            foreach (var record in storage.Records)
            {
                if (!document.MarkerRecords.TryGetValue(record, out var references))
                {
                    written.Records.Add(record);   // added by the caller
                    continue;
                }
                if (!document.StoredIndexesUpToDate)
                {
                    if (!isMarkers) written.Records.Add(record);   // a waiver is the user's; only markers can be made again
                    continue;
                }
                var text = TextOf(record);
                if (Renumber(new Marker(text, references), positions ??= Positions(document)) is not { } renumbered) continue;
                written.Records.Add(renumbered == text ? record : Parse(renumbered));
            }
            if (isMarkers && written.Records.Count == 0 && storage.Records.Count > 0) continue;
            if (storage.Header == storage.Records.Count) written.Header = written.Records.Count;
            result.Add(written);
        }

        if (!hasCustomShapes && BuildCustomShapes(document, null) is { } added) result.Add(added);
        return result;
    }

    // Positions of every object a marker can name.
    private static Dictionary<object, int> Positions(PcbDocument document)
    {
        var positions = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var list in MarkerObjectIds.Select(id => Collection(document, id)!).Append(document.Rules))
            for (var i = 0; i < list.Count; i++)
                positions[list[i]] = i;
        return positions;
    }

    // The marker's text with its objects' present indexes; null when one of them is no longer on the board.
    private static string? Renumber(Marker marker, Dictionary<object, int> positions)
    {
        var text = marker.Text;
        foreach (var (key, target) in marker.References)
        {
            if (!positions.TryGetValue(target, out var index)) return null;
            text = Regex.Replace(text, $@"(?<=\|{key}=)\d+", index.ToString(CultureInfo.InvariantCulture),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return text;
    }

    private static string TextOf(PcbParameterRecord record) =>
        string.Concat((record.OrderedParameters ?? record.Parameters.ToList()).Select(p => $"|{p.Key}={p.Value}"));

    private static PcbParameterRecord Parse(string text)
    {
        var ordered = Readers.PcbLibReader.ParseParametersOrdered(text);
        var record = new PcbParameterRecord { OrderedParameters = ordered, Parameters = new(StringComparer.OrdinalIgnoreCase) };
        foreach (var (key, value) in ordered) record.Parameters[key] = value;
        return record;
    }

    private static void RemoveStorage(Dictionary<string, byte[]> streams, string name)
    {
        foreach (var key in streams.Keys.Where(k => k.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase)).ToList())
            streams.Remove(key);
    }

    // ----- DrillManager -----

    private static readonly Regex ToolSize = new(@"\|TOOLSIZE=(?<mils>[\d.]+)mil", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string HoleOf(PcbPad p) => $"{p.HoleSize.ToRaw()}/{(int)p.HoleType}/{p.HoleSlotLength}/{p.IsPlated}";

    private static string HoleOf(PcbVia v) => $"{v.HoleSize.ToRaw()}/{v.StartLayer}-{v.EndLayer}/{v.IsPlated}";

    // [i32 version][i32 tools], then for each tool [i32 length][parameters][i32 pads][i32 index in Pads6]...[i32 vias]
    // [i32 index in Vias6]..., then four bytes. Null when the storage is not of that form.
    private static DrillTable? ReadDrillTable(PcbDocument document, byte[] data)
    {
        var at = 0;
        var fits = true;
        int Next()
        {
            if (at + 4 > data.Length) { fits = false; return 0; }
            at += 4;
            return BitConverter.ToInt32(data, at - 4);
        }
        var version = Next();
        var count = Next();
        var tools = new List<DrillTool>();
        var right = true;   // every index is of an object with the tool's hole
        for (var t = 0; t < count && fits; t++)
        {
            var length = Next();
            if (!fits || length < 0 || length > data.Length - at) return null;
            var parameters = data.AsSpan(at, length).ToArray();
            at += length;
            var size = ToolSize.Match(Encoding.Latin1.GetString(parameters)) is { Success: true } m
                ? double.Parse(m.Groups["mils"].Value, NumberStyles.Float, CultureInfo.InvariantCulture) : -1;
            bool Fits(Coord hole) => size < 0 || Math.Abs(hole.ToMils() - size) < 0.01;
            var tool = new DrillTool(parameters, [], []);
            for (var n = Next(); n > 0 && fits; n--)
            {
                var i = Next();
                if (i >= 0 && i < document.Pads.Count && document.Pads[i] is PcbPad p && Fits(p.HoleSize)) tool.Pads.Add((p, HoleOf(p)));
                else right = false;
            }
            for (var n = Next(); n > 0 && fits; n--)
            {
                var i = Next();
                if (i >= 0 && i < document.Vias.Count && document.Vias[i] is PcbVia v && Fits(v.HoleSize)) tool.Vias.Add((v, HoleOf(v)));
                else right = false;
            }
            tools.Add(tool);
        }
        if (!fits) return null;
        // The table lists every hole of the board, or none when it was never filled in.
        var listed = tools.Sum(t => t.Pads.Count + t.Vias.Count);
        right &= listed == 0 || listed == document.Pads.Cast<PcbPad>().Count(HasHole) + document.Vias.Count;
        return new DrillTable(data, version, right ? tools : null, data[at..]);
    }

    private static bool HasHole(PcbPad p) => p.HoleSize > Coord.Zero;

    // The drill table for the board as it is: each tool with the holes it had that are still as they were, and those
    // added or changed with the tool of a hole like them. Null when a hole has no such tool.
    private static byte[]? BuildDrillTable(PcbDocument document, DrillTable table)
    {
        if (table.Tools is not { } tools) return null;
        if (tools.All(t => t.Pads.Count + t.Vias.Count == 0)) return table.Source;
        var pads = Assign(document.Pads.Cast<PcbPad>().ToList(), HasHole, HoleOf, t => t.Pads);
        var vias = Assign(document.Vias.Cast<PcbVia>().ToList(), _ => true, HoleOf, t => t.Vias);
        if (pads is null || vias is null) return null;

        using var ms = new MemoryStream();
        void Add(int value) => ms.Write(BitConverter.GetBytes(value));
        var used = Enumerable.Range(0, tools.Count).Where(t => pads[t].Count + vias[t].Count > 0 || tools[t].Pads.Count + tools[t].Vias.Count == 0).ToList();
        Add(table.Version);
        Add(used.Count);
        foreach (var t in used)
        {
            Add(tools[t].Parameters.Length);
            ms.Write(tools[t].Parameters);
            Add(pads[t].Count);
            foreach (var i in pads[t]) Add(i);
            Add(vias[t].Count);
            foreach (var i in vias[t]) Add(i);
        }
        ms.Write(table.Tail);
        return ms.ToArray();

        List<int>[]? Assign<T>(List<T> objects, Func<T, bool> drilled, Func<T, string> holeOf, Func<DrillTool, List<(T, string)>> of) where T : class
        {
            var positions = new Dictionary<T, int>(ReferenceEqualityComparer.Instance);
            foreach (var o in objects) positions[o] = positions.Count;
            var toolOf = new Dictionary<string, int>(StringComparer.Ordinal);
            var result = tools.Select(_ => new List<int>()).ToArray();
            var placed = new HashSet<T>(ReferenceEqualityComparer.Instance);
            for (var t = 0; t < tools.Count; t++)
                foreach (var (o, hole) in of(tools[t]))
                {
                    toolOf.TryAdd(hole, t);
                    if (!positions.TryGetValue(o, out var i) || holeOf(o) != hole) continue;
                    result[t].Add(i);
                    placed.Add(o);
                }
            foreach (var o in objects.Where(o => drilled(o) && !placed.Contains(o)))
            {
                if (!toolOf.TryGetValue(holeOf(o), out var t)) return null;
                result[t].Add(positions[o]);
            }
            return result;
        }
    }

    // ----- What is not known -----

    // Storages kept as read that hold nothing about the board's objects: fonts, glyph outlines, the editor's settings.
    private static readonly HashSet<string> NoIndexes = new(StringComparer.OrdinalIgnoreCase)
        { "EmbeddedFonts6", "LettersGeometry", "ConstraintManager", "Texts", "Textures", "ModelsNoEmbed", "Embeddeds6" };

    /// <summary>
    /// The storages kept as read that are not known to be free of indexes and have something in them: they may name objects
    /// by their position in a list, which this library then does not keep right.
    /// </summary>
    public static IEnumerable<string> UnknownStorages(PcbDocument document) =>
        (document.AdditionalStreams ?? []).Where(s => s.Value.Length > 0 && !s.Key.EndsWith("/Header", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Key.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !NoIndexes.Contains(name) && !name.Equals(ViaInstancing, StringComparison.OrdinalIgnoreCase)
                && !name.Equals(TemplateLinks, StringComparison.OrdinalIgnoreCase)
                && !(name.Equals(DrillManager, StringComparison.OrdinalIgnoreCase) && document.DrillTable is not null)
                && !document.MarkerStreams.ContainsKey(name));

    // ----- CustomShapes -----

    // One record per pad with a custom shape, in the order read, then those added; null when there are none, as
    // Altium then writes no storage.
    private static PcbNamedParameterStorage? BuildCustomShapes(PcbDocument document, PcbNamedParameterStorage? asRead)
    {
        var positions = new Dictionary<PcbPad, int>(ReferenceEqualityComparer.Instance);
        foreach (var pad in document.Pads.Cast<PcbPad>()) positions[pad] = positions.Count;
        var shaped = document.Regions.Cast<PcbRegion>()
            .Where(r => r.CustomShapeOf is { } pad && positions.ContainsKey(pad)).Select(r => positions[r.CustomShapeOf!]).Distinct().ToList();

        var read = asRead?.Records.Select(r => r.Parameters.TryGetValue("PRIMITIVEINDEX", out var v)
            && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : -1).ToList() ?? [];
        if (asRead is not null && read.Count == shaped.Count && read.ToHashSet().SetEquals(shaped)) return asRead;
        if (shaped.Count == 0) return null;

        var storage = new PcbNamedParameterStorage { Name = CustomShapes, Header = shaped.Count };
        foreach (var index in shaped)
            storage.Records.Add(Parse("|PRIMITIVEINDEX=" + index.ToString(CultureInfo.InvariantCulture)));
        return storage;
    }

    // ----- PadViaCacheLibraryLinksSection -----

    private const int TemplateLinkLength = 10;

    // [0][u32 index in Pads6 or Vias6][object: 2 = pad, 3 = via][u32 index in PadViaLibraryCache]
    private static byte[] BuildTemplateLinks(PcbDocument document, Dictionary<Guid, int> templates)
    {
        using var ms = new MemoryStream();
        void Add(int index, byte objectId, Guid template)
        {
            if (!templates.TryGetValue(template, out var link)) return;   // no template in this board's cache
            ms.WriteByte(0);
            ms.Write(BitConverter.GetBytes(index));
            ms.WriteByte(objectId);
            ms.Write(BitConverter.GetBytes(link));
        }
        for (var i = 0; i < document.Pads.Count; i++) Add(i, 2, ((PcbPad)document.Pads[i]).IdentityGuid);
        for (var i = 0; i < document.Vias.Count; i++) Add(i, 3, ((PcbVia)document.Vias[i]).IdentityGuid);
        return ms.ToArray();
    }

    // The position of each template of PadViaLibraryCache by its id; null when the cache cannot be read.
    // The cache is a run of [object][u32 length][parameter text] templates.
    private static Dictionary<Guid, int>? TemplateIndexes(PcbDocument document)
    {
        if (document.PadViaLibraryCache?.TemplateCache is not { Length: > 0 } data) return null;
        var templates = new Dictionary<Guid, int>();
        var index = 0;
        for (var at = 0; at < data.Length; index++)
        {
            if (at + 5 > data.Length) return null;
            var length = BitConverter.ToInt32(data, at + 1);
            if (length <= 0 || length > data.Length - at - 5) return null;
            var text = Encoding.Latin1.GetString(data, at + 5, length);
            const string key = "|TEMPLATE.TEMPLATEID=";
            var start = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (start < 0) return null;
            start += key.Length;
            var end = text.IndexOf('|', start);
            if (!Guid.TryParse(end < 0 ? text[start..].TrimEnd('\0') : text[start..end], out var id)) return null;
            templates.TryAdd(id, index);
            at += 5 + length;
        }
        return templates;
    }

    // ----- ViaInstancing -----

    // Header: the number of groups. Data, per group: [3][u32 321][the first via's record][u32 count], then per via
    // [u32 index in Vias6][u32 64][instance bytes][u32 0][the record's last 13 bytes][u32 0]; [u32 0] at the end.
    private static byte[] BuildViaInstancing(List<byte[]> vias, out int groupCount)
    {
        var groups = new List<List<int>>();
        var byStack = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < vias.Count; i++)
        {
            var key = Convert.ToHexString([.. vias[i].AsSpan(HeaderEnd, StackEnd - HeaderEnd), .. vias[i].AsSpan(SettingsEnd)]);
            if (!byStack.TryGetValue(key, out var group))
            {
                byStack[key] = group = [];
                groups.Add(group);
            }
            group.Add(i);
        }

        using var ms = new MemoryStream();
        foreach (var group in groups)
        {
            ms.WriteByte(3);
            ms.Write(BitConverter.GetBytes(ViaRecordLength));
            ms.Write(vias[group[0]]);
            ms.Write(BitConverter.GetBytes(group.Count));
            foreach (var index in group) ms.Write(ViaEntry(index, vias[index]));
        }
        ms.Write(new byte[4]);
        groupCount = groups.Count;
        return ms.ToArray();
    }

    private static byte[] ViaEntry(int index, byte[] via)
    {
        var entry = new byte[EntryLength];
        BitConverter.GetBytes(index).CopyTo(entry, 0);
        BitConverter.GetBytes(InstanceLength).CopyTo(entry, 4);
        via.AsSpan(0, HeaderEnd).CopyTo(entry.AsSpan(8));
        via.AsSpan(StackEnd, SettingsEnd - StackEnd).CopyTo(entry.AsSpan(8 + HeaderEnd));
        via.AsSpan(TailStart).CopyTo(entry.AsSpan(8 + InstanceLength + 4));
        return entry;
    }

    // Whether the storage holds exactly the board's vias, each once and as it is. Altium puts vias whose template
    // GUIDs differ in one group, so the GUID is not compared with the group's.
    private static bool DescribesVias(byte[] data, List<byte[]> vias)
    {
        var seen = new HashSet<int>();
        var at = 0;
        while (at + 5 + ViaRecordLength + 4 <= data.Length)
        {
            if (data[at] != 3 || BitConverter.ToInt32(data, at + 1) != ViaRecordLength) return false;
            var template = data.AsSpan(at + 5, ViaRecordLength);
            at += 5 + ViaRecordLength;
            var count = BitConverter.ToInt32(data, at);
            at += 4;
            if (count < 0 || count > (data.Length - at) / EntryLength) return false;
            for (; count > 0; count--, at += EntryLength)
            {
                var index = BitConverter.ToInt32(data, at);
                if (index < 0 || index >= vias.Count || !seen.Add(index)) return false;
                var via = vias[index].AsSpan();
                if (!data.AsSpan(at, EntryLength).SequenceEqual(ViaEntry(index, vias[index]))
                    || !template[HeaderEnd..StackEnd].SequenceEqual(via[HeaderEnd..StackEnd])
                    || !template[SettingsEnd..IdentityStart].SequenceEqual(via[SettingsEnd..IdentityStart])
                    || !template[IdentityEnd..].SequenceEqual(via[IdentityEnd..]))
                    return false;
            }
        }
        return at == data.Length - 4 && seen.Count == vias.Count;
    }

    // ----- Parameter blocks: [u32 length][text] -----

    private static List<string>? ReadBlocks(byte[] data)
    {
        var blocks = new List<string>();
        for (var at = 0; at < data.Length;)
        {
            if (at + 4 > data.Length) return null;
            var length = BitConverter.ToInt32(data, at);
            if (length < 0 || length > data.Length - at - 4) return null;
            blocks.Add(Encoding.Latin1.GetString(data, at + 4, length));
            at += 4 + length;
        }
        return blocks;
    }

    private static byte[] WriteBlocks(List<string> blocks)
    {
        using var ms = new MemoryStream();
        foreach (var block in blocks)
        {
            ms.Write(BitConverter.GetBytes(block.Length));
            ms.Write(Encoding.Latin1.GetBytes(block));
        }
        return ms.ToArray();
    }
}
