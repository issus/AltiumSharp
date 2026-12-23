using OriginalCircuit.Altium.Connectivity.Internal;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Sch;

namespace OriginalCircuit.Altium.Connectivity;

/// <summary>
/// Reconstructs a netlist from the primitive geometry of a single schematic document. This is the
/// per-sheet foundation; cross-sheet merging lives in <see cref="ProjectNetlistBuilder"/>.
/// </summary>
public static class SchematicNetlistBuilder
{
    /// <summary>
    /// Builds the netlist for one schematic document by reconstructing nets from wires, pins, net
    /// labels, power objects, junctions and ports.
    /// </summary>
    /// <param name="document">The schematic document to analyse.</param>
    /// <param name="options">Solver options; defaults are used when <see langword="null"/>.</param>
    /// <returns>The reconstructed <see cref="SchematicNetlist"/>.</returns>
    public static SchematicNetlist Build(SchDocument document, NetlistOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= NetlistOptions.Default;
        var diagnostics = new List<AltiumDiagnostic>();
        var tolRaw = options.Tolerance.ToRaw();

        var elements = new List<Element>();
        var sheet = new SheetGraph(document, sheetId: 0, document.FileName, elements, tolRaw);
        sheet.BuildIndexes();

        var uf = new UnionFind(elements.Count);
        sheet.ApplyRules(uf);

        var sheets = new[] { sheet };

        // Power nets unify globally by name. Net labels and ports unify within the single sheet.
        UnifyPower(sheets, uf);
        var labelReps = ComputeLabelReps(sheet, uf, diagnostics);
        MergeIdentifiers(sheets, labelReps, uf, labelsGlobal: false, portsGlobal: false);
        JoinLabelsToPower(sheets, labelReps, uf);

        if (options.ResolveHarnesses)
            HarnessResolver.Resolve(sheets, boundaries: [], uf, tolRaw, namesGlobal: false);

        var labelsByRoot = BindLabelsToRoots(labelReps, uf);

        var assembler = new NetlistAssembler(elements, uf, sheets, labelsByRoot, options, diagnostics);
        var result = assembler.Assemble();

        if (options.ExtractIntents)
            NetIntentExtractor.Extract(sheets, uf, result.RootToNet, options);

        return new SchematicNetlist(result.Nets, result.Unconnected, diagnostics, document.FileName);
    }

    /// <summary>
    /// Finds, for each net label, the conductor element it sits on (its representative id before any
    /// name merging). Labels not on a wire are reported as info diagnostics and skipped.
    /// </summary>
    internal static List<(SchNetLabel Label, int Rep, int SheetId)> ComputeLabelReps(
        SheetGraph sheet, UnionFind uf, List<AltiumDiagnostic> diagnostics)
    {
        var reps = new List<(SchNetLabel, int, int)>();
        foreach (var label in sheet.NetLabels)
        {
            // A ranged label (e.g. "D[0..7]") declares a bus; it is not itself a net name. Its members
            // are the individually-labelled wires (D0..D7), which bind normally.
            if (BusRange.IsRanged(label.Text))
                continue;

            int? rep = null;
            foreach (var elem in sheet.Points.Query(label.Location)) { rep = elem; break; }
            if (rep is null)
                foreach (var elem in sheet.Segments.ElementsAt(label.Location, interiorOnly: false)) { rep = elem; break; }

            if (rep is null)
            {
                diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Info,
                    $"Net label '{label.Text}' on {sheet.FileName} is not on any wire."));
                continue;
            }
            reps.Add((label, rep.Value, sheet.SheetId));
        }
        return reps;
    }

    /// <summary>
    /// Unifies power objects and hidden power pins that share a name. Power is global by name, as in
    /// Altium's Hierarchical scope. With <paramref name="powerIsLocal"/> (Strict Hierarchical), a power
    /// port joins only the same name on its own sheet instance (power ports and hidden pins there), so a
    /// channel's <c>5V</c> stays the channel's own unless a port carries it out; hidden pins stay
    /// global, as Altium keeps them.
    /// </summary>
    internal static void UnifyPower(IReadOnlyList<SheetGraph> sheets, UnionFind uf, bool powerIsLocal = false)
    {
        var byGlobalName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var bySheetName = new Dictionary<(int Sheet, string Name), int>();
        foreach (var sheet in sheets)
        {
            foreach (var e in sheet.Elements)
            {
                if (e.IntrinsicScope != NetScope.Power || string.IsNullOrEmpty(e.IntrinsicName))
                    continue;
                if (powerIsLocal)
                {
                    var key = (sheet.SheetId, e.IntrinsicName.ToUpperInvariant());
                    if (bySheetName.TryGetValue(key, out var first))
                        uf.Union(first, e.Id);
                    else
                        bySheetName[key] = e.Id;
                    if (e.Kind == ElementKind.Power)
                        continue;
                }
                Link(byGlobalName, e.IntrinsicName, e.Id, uf);
            }
        }
    }

    /// <summary>
    /// Unifies net labels and ports that share a name. Each is merged globally across all sheets or
    /// per-sheet depending on the active net-identifier scope.
    /// </summary>
    internal static void MergeIdentifiers(
        IReadOnlyList<SheetGraph> sheets,
        IReadOnlyList<(SchNetLabel Label, int Rep, int SheetId)> labelReps,
        UnionFind uf,
        bool labelsGlobal,
        bool portsGlobal)
    {
        var globalLabels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var globalPorts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheet in sheets)
        {
            var ports = portsGlobal ? globalPorts : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in sheet.Elements)
                if (e.Kind == ElementKind.Port && !string.IsNullOrEmpty(e.IntrinsicName))
                    Link(ports, e.IntrinsicName, e.Id, uf);

            var labels = labelsGlobal ? globalLabels : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (label, rep, sheetId) in labelReps)
                if (sheetId == sheet.SheetId)
                    Link(labels, label.Text, rep, uf);
        }
    }

    /// <summary>
    /// Joins each net label to the power port (or hidden power pin) of the same name on its sheet, as Altium does: a
    /// label named <c>GND</c> beside a <c>GND</c> power port is on the <c>GND</c> net.
    /// </summary>
    internal static void JoinLabelsToPower(
        IReadOnlyList<SheetGraph> sheets,
        IReadOnlyList<(SchNetLabel Label, int Rep, int SheetId)> labelReps,
        UnionFind uf)
    {
        foreach (var sheet in sheets)
        {
            var power = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in sheet.Elements)
                if (e.IntrinsicScope == NetScope.Power && !string.IsNullOrEmpty(e.IntrinsicName))
                    power.TryAdd(e.IntrinsicName, e.Id);
            if (power.Count == 0)
                continue;
            foreach (var (label, rep, sheetId) in labelReps)
                if (sheetId == sheet.SheetId && !string.IsNullOrEmpty(label.Text) && power.TryGetValue(label.Text, out var port))
                    uf.Union(rep, port);
        }
    }

    private static void Link(Dictionary<string, int> nameToRep, string? name, int elemId, UnionFind uf)
    {
        if (string.IsNullOrEmpty(name))
            return;
        if (nameToRep.TryGetValue(name, out var first))
            uf.Union(first, elemId);
        else
            nameToRep[name] = elemId;
    }

    /// <summary>Maps each net label to its net root after all merging, for naming.</summary>
    internal static Dictionary<int, List<NetLabelBinding>> BindLabelsToRoots(
        IReadOnlyList<(SchNetLabel Label, int Rep, int SheetId)> labelReps, UnionFind uf)
    {
        var result = new Dictionary<int, List<NetLabelBinding>>();
        foreach (var (label, rep, sheetId) in labelReps)
        {
            var root = uf.Find(rep);
            if (!result.TryGetValue(root, out var list))
                result[root] = list = new List<NetLabelBinding>();
            list.Add(new NetLabelBinding(label, sheetId));
        }
        return result;
    }
}

/// <summary>A net label bound to a net root, with the sheet it came from.</summary>
internal readonly record struct NetLabelBinding(SchNetLabel Label, int SheetId);
