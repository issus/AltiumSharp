using OriginalCircuit.Altium.Connectivity.Internal;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;

namespace OriginalCircuit.Altium.Connectivity;

/// <summary>
/// Reconstructs a project-wide netlist by solving each sheet instance and merging across the hierarchy:
/// port ↔ sheet-entry boundaries, global power nets, and net labels scoped per the project's
/// net-identifier-scope setting.
/// </summary>
public static class ProjectNetlistBuilder
{
    /// <summary>
    /// Builds the merged netlist for an entire project.
    /// </summary>
    /// <param name="project">The loaded Altium project.</param>
    /// <param name="options">Solver options; defaults are used when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<ProjectNetlist> BuildAsync(
        AltiumProject project, NetlistOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var hierarchy = await ProjectHierarchy.LoadAsync(project, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Build(hierarchy, options, cancellationToken);
    }

    /// <summary>
    /// Builds the merged netlist for a hierarchy whose documents are already in memory, for example
    /// one that <see cref="ProjectHierarchy"/> loaded through a document callback.
    /// </summary>
    /// <param name="hierarchy">The project's compiled sheet hierarchy.</param>
    /// <param name="options">Solver options; defaults are used when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static ProjectNetlist Build(
        ProjectHierarchy hierarchy, NetlistOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hierarchy);
        options ??= NetlistOptions.Default;
        var diagnostics = new List<AltiumDiagnostic>(hierarchy.Diagnostics);
        var tolRaw = options.Tolerance.ToRaw();

        if (hierarchy.Documents.Count == 0)
        {
            diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Error, "Project has no readable schematic documents."));
            return new ProjectNetlist(Array.Empty<SchematicNet>(), Array.Empty<NetPin>(),
                Array.Empty<ProjectSheetInstance>(), NetIdentifierScope.Automatic, diagnostics);
        }

        // --- Determine scope ---
        var rawScope = options.ScopeIsExplicit || hierarchy.Project is null
            ? options.Scope
            : NetIdentifierScopeReader.Read(hierarchy.Project);
        var hasSheetSymbols = hierarchy.Documents.Values.Any(d => d.SheetSymbols.Count > 0);
        var scope = NetIdentifierScopeReader.Resolve(rawScope, hasSheetSymbols);

        // --- Sheet instances and the parent -> child boundaries ---
        var (instances, boundaries) = ToSolverInstances(hierarchy);
        if (instances.Count == 0)
        {
            diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Error, "Could not determine a root schematic."));
            return new ProjectNetlist(Array.Empty<SchematicNet>(), Array.Empty<NetPin>(),
                Array.Empty<ProjectSheetInstance>(), scope, diagnostics);
        }

        // Surface multi-channel (repeated) sheets: each channel instance is solved with its own net
        // scope so a sheet-local net is distinct per channel; channel-aware lookups disambiguate them.
        foreach (var grp in instances.GroupBy(i => i.FileName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Info,
                $"Sheet '{grp.Key}' is instantiated {grp.Count()} times (multi-channel); each channel is a separate net scope."));

        // --- Build all sheet graphs (global element id space) ---
        var elements = new List<Element>();
        foreach (var inst in instances)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inst.Graph = new SheetGraph(inst.Doc, inst.Id, inst.FileName, elements, tolRaw);
        }

        var uf = new UnionFind(elements.Count);
        foreach (var inst in instances)
        {
            cancellationToken.ThrowIfCancellationRequested();
            inst.Graph!.BuildIndexes();
            inst.Graph!.ApplyRules(uf);
        }

        var graphs = instances.Select(i => i.Graph!).ToList();

        // --- Cross-sheet merging ---
        // Power ports are global by name, except under Strict Hierarchical, where each is local to its
        // sheet instance (each channel of a repeated sheet) and leaves it only through the boundary.
        SchematicNetlistBuilder.UnifyPower(graphs, uf, powerIsLocal: scope == NetIdentifierScope.StrictHierarchical);

        var labelReps = new List<(SchNetLabel Label, int Rep, int SheetId)>();
        foreach (var g in graphs)
            labelReps.AddRange(SchematicNetlistBuilder.ComputeLabelReps(g, uf, diagnostics));

        // Map (sheet, net-label name) -> representative element, used to bridge bus members across a
        // ranged bus port / sheet entry.
        var repByNameSheet = new Dictionary<(int, string), int>();
        foreach (var (label, rep, sheetId) in labelReps)
            repByNameSheet[(sheetId, label.Text)] = rep;

        MergeBoundaries(boundaries, uf, repByNameSheet);                     // ports ↔ sheet entries

        if (options.ResolveHarnesses)
            HarnessResolver.Resolve(graphs, uf, tolRaw);                     // harness-bundle members

        var labelsGlobal = scope is NetIdentifierScope.Flat or NetIdentifierScope.Global;
        var portsGlobal = scope is NetIdentifierScope.Flat or NetIdentifierScope.Global;
        SchematicNetlistBuilder.MergeIdentifiers(graphs, labelReps, uf, labelsGlobal, portsGlobal);

        var labelsByRoot = SchematicNetlistBuilder.BindLabelsToRoots(labelReps, uf);

        // --- Assemble ---
        var assembleOptions = new NetlistOptions
        {
            Scope = scope,
            Tolerance = options.Tolerance,
            ExpandBuses = options.ExpandBuses,
            ResolveHarnesses = options.ResolveHarnesses,
            ExtractIntents = options.ExtractIntents,
        };
        var assembler = new NetlistAssembler(elements, uf, graphs, labelsByRoot, assembleOptions, diagnostics);
        var result = assembler.Assemble();
        ApplyPhysicalNames(hierarchy, result.Nets, result.Unconnected);

        if (options.ExtractIntents)
            NetIntentExtractor.Extract(graphs, uf, result.RootToNet, assembleOptions);

        var publicSheets = instances
            .Select(i => new ProjectSheetInstance(i.Id, i.FileName, i.Designator, i.Path, i.ParentId,
                i.SymbolUidPath, i.ChannelName, i.ChannelIndex, i.IsRepeated))
            .ToList();

        return new ProjectNetlist(result.Nets, result.Unconnected, publicSheets, scope, diagnostics);
    }

    // Maps the hierarchy's sheet instances (parents first) onto the solver's, keeping the netlist's
    // own channel view: a channel is one of several instances of the same sheet under one parent,
    // numbered per parent (its Repeat index, or its position among duplicate symbols).
    private static (List<SheetInstanceInternal> Instances, List<Boundary> Boundaries) ToSolverInstances(ProjectHierarchy hierarchy)
    {
        var instances = new List<SheetInstanceInternal>(hierarchy.Sheets.Count);
        var boundaries = new List<Boundary>();
        foreach (var sheet in hierarchy.Sheets)
        {
            if (sheet.Parent is null || sheet.SheetSymbol is null)
            {
                instances.Add(new SheetInstanceInternal(sheet.Index, sheet.Document, sheet.FileName, designator: null,
                    Path.GetFileNameWithoutExtension(sheet.FileName), parentId: null, sheet.SymbolUniqueIds,
                    channelName: null, channelIndex: null, isRepeated: false));
                continue;
            }

            var parent = instances[sheet.Parent.Index];
            var sameFile = sheet.Parent.Children
                .Where(c => string.Equals(c.FileName, sheet.FileName, StringComparison.OrdinalIgnoreCase)).ToList();
            var isRepeated = sameFile.Count > 1;
            var ordinal = sameFile.IndexOf(sheet) + 1;
            var symbolName = string.IsNullOrEmpty(sheet.SheetSymbol.SheetName)
                ? Path.GetFileNameWithoutExtension(sheet.FileName)
                : sheet.SheetSymbol.SheetName;
            var channelName = sheet.RepeatIndex is null ? symbolName : sheet.SheetSymbol.Repeat.ChannelName;
            int? channelIndex = isRepeated ? sheet.RepeatIndex ?? ordinal : null;
            var path = $"{parent.Path}/{symbolName}{(isRepeated ? ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)}";

            var instance = new SheetInstanceInternal(sheet.Index, sheet.Document, sheet.FileName, symbolName, path,
                parent.Id, sheet.SymbolUniqueIds, channelName, channelIndex, isRepeated);
            instances.Add(instance);
            boundaries.Add(new Boundary(parent, sheet.SheetSymbol, instance));
        }
        return (instances, boundaries);
    }

    private static void MergeBoundaries(
        IReadOnlyList<Boundary> boundaries, UnionFind uf, Dictionary<(int, string), int> repByNameSheet)
    {
        foreach (var b in boundaries)
        {
            // Parent's entries for this sheet symbol.
            foreach (var (sym, entry, entryElem) in b.Parent.Graph!.SheetEntries)
            {
                if (!ReferenceEquals(sym, b.Symbol))
                    continue;

                // "Repeat(CS)" on a Repeat(...) symbol hands each channel one member of the bus it is wired to on
                // the parent: channel k's port CS joins the k-th member of CS[1..20], net CS<k>.
                if (RepeatedEntryName(entry.Name) is { } repeated)
                {
                    var repeat = b.Symbol.Repeat;
                    var position = (b.Child.ChannelIndex ?? repeat.FirstInstance) - repeat.FirstInstance;
                    var member = BusMember(b.Parent.Doc, repeated, position)
                        ?? repeated + (b.Child.ChannelIndex ?? repeat.FirstInstance).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (repByNameSheet.TryGetValue((b.Parent.Id, member), out var memberRep))
                        foreach (var (port, portElem) in b.Child.Graph!.Ports)
                            if (NameEq(port.Name, repeated))
                                uf.Union(memberRep, portElem.Id);
                    continue;
                }

                // A ranged entry (e.g. "D[0..7]") carries a bus bundle: bridge each member net (D0..D7)
                // between the parent and child sheets by name.
                if (BusRange.TryExpand(entry.Name, out var members))
                {
                    foreach (var member in members)
                    {
                        if (repByNameSheet.TryGetValue((b.Parent.Id, member), out var pRep) &&
                            repByNameSheet.TryGetValue((b.Child.Id, member), out var cRep))
                            uf.Union(pRep, cRep);
                    }
                }

                foreach (var (port, portElem) in b.Child.Graph!.Ports)
                {
                    if (NameEq(port.Name, entry.Name))
                        uf.Union(entryElem.Id, portElem.Id);
                }
            }
        }
    }

    // The port name in a "Repeat(name)" sheet entry, or null.
    private static string? RepeatedEntryName(string? entryName)
    {
        var name = (entryName ?? string.Empty).Trim();
        if (name.Length < 9 || !name.StartsWith("Repeat(", StringComparison.OrdinalIgnoreCase) || name[^1] != ')')
            return null;
        var inner = name[7..^1].Trim();
        return inner.Length == 0 || inner.Contains(',') ? null : inner;
    }

    // The member at a position of the parent's bus named after a repeated entry (CS[1..20]), or null with no such bus.
    private static string? BusMember(SchDocument parent, string busName, int position)
    {
        foreach (var label in parent.NetLabels.OfType<SchNetLabel>())
            if (label.Text is { } text && text.StartsWith(busName + "[", StringComparison.OrdinalIgnoreCase)
                && BusRange.TryExpand(text, out var members) && position >= 0 && position < members.Count)
                return members[position];
        return null;
    }

    private static bool NameEq(string? a, string? b) =>
        string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gives each pin its physical designator and each net the name Altium gives it on the board: a net
    /// that stays inside one channel of a multi-channel sheet takes the channel's room name after its own,
    /// and an automatically named net is named after the physical designator of its lowest pin.
    /// </summary>
    private static void ApplyPhysicalNames(ProjectHierarchy hierarchy, IReadOnlyList<SchematicNet> nets, IReadOnlyList<NetPin> unconnected)
    {
        var sheets = hierarchy.Sheets;
        foreach (var pin in nets.SelectMany(n => n.Pins).Concat(unconnected))
        {
            if (pin.SheetInstanceId >= 0 && pin.SheetInstanceId < sheets.Count
                && sheets[pin.SheetInstanceId].Parts.FirstOrDefault(p => ReferenceEquals(p.Component, pin.Component)) is { } part)
            {
                pin.PhysicalDesignator = part.PhysicalDesignator;
                pin.UniqueIdPath = part.UniqueIdPath;
            }
        }

        foreach (var net in nets)
        {
            if (net.Scope == NetScope.Auto)
            {
                if (net.Pins.Count > 0)
                {
                    var lowest = net.Pins.OrderBy(p => p.PhysicalKey, NaturalComparer.Instance).First();
                    net.PhysicalName = $"Net{lowest.PhysicalDesignator}_{lowest.PinDesignator}";
                }
                continue;
            }
            if (net.Scope is NetScope.Power or NetScope.GlobalLabel)
                continue;
            if (net.SheetInstanceIds.Count == 1 && net.SheetInstanceIds[0] < sheets.Count
                && sheets[net.SheetInstanceIds[0]] is { IsMultiChannel: true, RoomName: { Length: > 0 } room })
                net.PhysicalName = $"{net.Name}_{room}";
        }
    }
}
