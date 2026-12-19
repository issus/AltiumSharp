using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Connectivity.Internal;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Project;

/// <summary>The kind of a <see cref="PcbChange"/>.</summary>
public enum PcbChangeKind
{
    /// <summary>A schematic part is not on the board: place its footprint.</summary>
    AddComponent,
    /// <summary>A board part has no schematic part (applied only with <see cref="PcbUpdateOptions.RemoveComponentsNotInSchematic"/>).</summary>
    RemoveComponent,
    /// <summary>The board part's designator differs from the schematic's.</summary>
    ChangeDesignator,
    /// <summary>The board part's comment differs from the schematic's.</summary>
    ChangeComment,
    /// <summary>The schematic part names another footprint: replace it where the old one was.</summary>
    ChangeFootprint,
    /// <summary>The board part's parameters differ from the schematic part's.</summary>
    ChangeParameters,
    /// <summary>A net of the schematic is not on the board.</summary>
    AddNet,
    /// <summary>A pad is on another net than its pin, or on one when its pin is on none.</summary>
    ChangePadNet,
    /// <summary>A sheet's component class is not on the board.</summary>
    AddComponentClass,
    /// <summary>A part is not in its sheet's component class.</summary>
    AddClassMember,
}

/// <summary>
/// One difference between the schematics and the board, as Altium's Engineering Change Order lists it,
/// and whether <see cref="PcbUpdate.Apply"/> made it.
/// </summary>
public sealed class PcbChange
{
    internal PcbChange(PcbChangeKind kind, PhysicalComponent? component, PcbComponent? boardComponent, string? from, string? to, PcbPad? pad = null)
    {
        Kind = kind;
        Component = component;
        BoardComponent = boardComponent;
        From = from;
        To = to;
        Pad = pad;
    }

    /// <summary>What changes.</summary>
    public PcbChangeKind Kind { get; }

    /// <summary>The schematic part, when the change is about one.</summary>
    public PhysicalComponent? Component { get; }

    /// <summary>The board part: the one changed, or the one placed by an applied <see cref="PcbChangeKind.AddComponent"/>.</summary>
    public PcbComponent? BoardComponent { get; internal set; }

    /// <summary>The pad, for <see cref="PcbChangeKind.ChangePadNet"/>.</summary>
    public PcbPad? Pad { get; }

    /// <summary>The board's value before the change (a designator, comment, footprint or net name); null for none.</summary>
    public string? From { get; }

    /// <summary>The schematic's value (a designator, comment, footprint, net or class name); null for none.</summary>
    public string? To { get; }

    /// <summary>Whether <see cref="PcbUpdate.Apply"/> made the change.</summary>
    public bool IsApplied { get; internal set; }

    /// <summary>Why the change was not made, such as a footprint no library has; null when it was or was not attempted.</summary>
    public string? Error { get; internal set; }

    /// <inheritdoc/>
    public override string ToString()
    {
        var part = Component?.Designator ?? BoardComponent?.Designator;
        return Kind switch
        {
            PcbChangeKind.AddComponent => $"Add {part} ({To ?? "no footprint"})",
            PcbChangeKind.RemoveComponent => $"Remove {part}",
            PcbChangeKind.ChangeDesignator => $"Change designator {From} to {To}",
            PcbChangeKind.ChangeComment => $"Change comment of {part}: {From} to {To}",
            PcbChangeKind.ChangeFootprint => $"Change footprint of {part}: {From} to {To}",
            PcbChangeKind.ChangeParameters => $"Change parameters of {part}",
            PcbChangeKind.AddNet => $"Add net {To}",
            PcbChangeKind.ChangePadNet => $"Connect {BoardComponent?.Designator}.{Pad?.Designator} to {To ?? "no net"} (was {From ?? "no net"})",
            PcbChangeKind.AddComponentClass => $"Add component class {To}",
            PcbChangeKind.AddClassMember => $"Add {part} to component class {To}",
            _ => Kind.ToString(),
        };
    }
}

/// <summary>Where a new part goes on the board.</summary>
/// <param name="Location">The reference point's location.</param>
/// <param name="Rotation">Its rotation in degrees, counter-clockwise.</param>
/// <param name="BottomSide">Whether it goes on the bottom side, flipped.</param>
public sealed record PcbPlacement(CoordPoint Location, double Rotation = 0, bool BottomSide = false);

/// <summary>What <see cref="PcbUpdate.Apply"/> does.</summary>
public sealed class PcbUpdateOptions
{
    /// <summary>
    /// Finds the footprint of a part to place, or of a part whose footprint changed; usually
    /// <see cref="PcbFootprintFinder.Find(PhysicalComponent)"/>. Without it no part is placed or replaced.
    /// </summary>
    public Func<PhysicalComponent, PcbFootprintSource?>? FindFootprint { get; set; }

    /// <summary>
    /// Where a new part goes; null (or no function) puts it beside the board, as Altium does: in columns to
    /// the right of the board outline, from the top.
    /// </summary>
    public Func<PhysicalComponent, PcbPlacement?>? Place { get; set; }

    /// <summary>Remove board parts that have no schematic part. Off by default: fiducials and mounting holes are often placed on the board alone.</summary>
    public bool RemoveComponentsNotInSchematic { get; set; }

    /// <summary>Replace footprints that the schematic changed. On by default.</summary>
    public bool ReplaceFootprints { get; set; } = true;

    /// <summary>Copy the schematic parts' parameters to the board. On by default.</summary>
    public bool UpdateParameters { get; set; } = true;

    /// <summary>Keep a component class per sheet (and per multi-channel sheet a class of its channels), as Altium does. On by default.</summary>
    public bool UpdateComponentClasses { get; set; } = true;
}

/// <summary>
/// Updates a board from its schematics, as Altium's Design » Update PCB Document does: <see cref="Compare"/>
/// lists the differences (parts to add, designators, comments, footprints and parameters to change, nets
/// to add, pads to connect, component classes) and <see cref="Apply"/> makes them.
/// </summary>
/// <remarks>
/// <para>A board part belongs to the schematic part whose instance path its <c>SourceUniqueId</c> names,
/// so parts keep their link through renumbering and each channel of a repeated sheet is its own part.</para>
/// <para>A placed part gets what Altium gives it: its designator and comment, the links back to the
/// schematic (<c>SourceDesignator</c>, <c>SourceUniqueId</c>, <c>SourceHierarchicalPath</c>,
/// <c>SourceLibReference</c>, library names, <c>ChannelOffset</c>), the schematic part's parameters,
/// its pads on the nets of their pins (by pad designator), and membership of its sheet's component class.</para>
/// </remarks>
public sealed class PcbUpdate
{
    private readonly ProjectHierarchy _hierarchy;
    private readonly ProjectNetlist _netlist;
    private readonly PcbDocument _board;
    private readonly List<PcbChange> _changes = new();
    private readonly Dictionary<PhysicalComponent, Dictionary<string, string?>> _pinNets = new();

    private PcbUpdate(ProjectHierarchy hierarchy, ProjectNetlist netlist, PcbDocument board)
    {
        _hierarchy = hierarchy;
        _netlist = netlist;
        _board = board;
    }

    /// <summary>The differences found, in the order <see cref="Apply"/> makes them.</summary>
    public IReadOnlyList<PcbChange> Changes => _changes;

    /// <summary>
    /// Compares a board with the schematics: <paramref name="netlist"/> must be built from
    /// <paramref name="hierarchy"/> (<see cref="ProjectNetlistBuilder.Build(ProjectHierarchy, NetlistOptions?, CancellationToken)"/>).
    /// </summary>
    public static PcbUpdate Compare(ProjectHierarchy hierarchy, ProjectNetlist netlist, PcbDocument board)
    {
        ArgumentNullException.ThrowIfNull(hierarchy);
        ArgumentNullException.ThrowIfNull(netlist);
        ArgumentNullException.ThrowIfNull(board);
        var update = new PcbUpdate(hierarchy, netlist, board);
        update.Build();
        return update;
    }

    /// <summary>The schematic parts that belong on a board: all but graphical ones.</summary>
    private IEnumerable<PhysicalComponent> BoardParts =>
        _hierarchy.Components.Where(c => c.ComponentType != ComponentType.Graphical);

    private void Build()
    {
        // Pins by part and pin designator: the net each pad of the part belongs on (null: no net).
        var partsByPath = new Dictionary<string, PhysicalComponent>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in BoardParts)
            foreach (var path in component.UniqueIdPaths)
                partsByPath.TryAdd(path, component);
        void Pin(NetPin pin, string? net)
        {
            if (pin.UniqueIdPath is null || !partsByPath.TryGetValue(pin.UniqueIdPath, out var component)) return;
            if (!_pinNets.TryGetValue(component, out var pins)) _pinNets[component] = pins = new(StringComparer.OrdinalIgnoreCase);
            if (net is not null || !pins.ContainsKey(pin.PinDesignator)) pins[pin.PinDesignator] = net;
        }
        foreach (var net in _netlist.Nets)
            foreach (var pin in net.Pins)
                Pin(pin, net.PhysicalName);
        foreach (var pin in _netlist.UnconnectedPins)
            Pin(pin, null);

        // Board parts and the schematic parts they came from.
        var onBoard = new Dictionary<PhysicalComponent, PcbComponent>();
        var unmatched = new List<PcbComponent>();
        foreach (var placed in _board.Components.OfType<PcbComponent>())
        {
            var source = placed.SourceUniqueId is { Length: > 0 } path ? _hierarchy.FindComponentByUniqueIdPath(path) : null;
            if (source is null || onBoard.ContainsKey(source)) unmatched.Add(placed);
            else onBoard[source] = placed;
        }

        foreach (var placed in unmatched)
            _changes.Add(new PcbChange(PcbChangeKind.RemoveComponent, null, placed, placed.Designator, null));

        foreach (var component in BoardParts)
        {
            var footprint = PcbFootprintFinder.FootprintName(component.Component);
            if (!onBoard.TryGetValue(component, out var placed))
            {
                _changes.Add(new PcbChange(PcbChangeKind.AddComponent, component, null, null, footprint));
                continue;
            }
            if (footprint is not null && !string.Equals(placed.Name, footprint, StringComparison.OrdinalIgnoreCase))
                _changes.Add(new PcbChange(PcbChangeKind.ChangeFootprint, component, placed, placed.Name, footprint));
            if (!string.Equals(placed.Designator, component.Designator, StringComparison.Ordinal))
                _changes.Add(new PcbChange(PcbChangeKind.ChangeDesignator, component, placed, placed.Designator, component.Designator));
            if (!string.Equals(placed.Comment ?? string.Empty, component.Comment ?? string.Empty, StringComparison.Ordinal))
                _changes.Add(new PcbChange(PcbChangeKind.ChangeComment, component, placed, placed.Comment, component.Comment));
            if (!SameParameters(_board.GetComponentParameters(placed), SchematicParameters(component)))
                _changes.Add(new PcbChange(PcbChangeKind.ChangeParameters, component, placed, null, null));
        }

        // Nets the board lacks, then the pads of parts already on the board that are on the wrong net.
        var boardNets = _board.Nets.Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in _netlist.Nets.Where(n => n.Pins.Count > 0).Select(n => n.PhysicalName).Distinct(StringComparer.Ordinal).Order(NaturalComparer.Instance))
            if (!boardNets.Contains(name))
                _changes.Add(new PcbChange(PcbChangeKind.AddNet, null, null, null, name));
        foreach (var (component, placed) in onBoard)
        {
            if (!_pinNets.TryGetValue(component, out var pins)) continue;
            foreach (var pad in placed.Pads.OfType<PcbPad>())
            {
                if (string.IsNullOrEmpty(pad.Designator) || !pins.TryGetValue(pad.Designator, out var want)) continue;
                var have = _board.GetNetName(pad.NetIndex);
                if (!string.Equals(have, want, StringComparison.Ordinal))
                    _changes.Add(new PcbChange(PcbChangeKind.ChangePadNet, component, placed, have, want, pad));
            }
        }

        // A component class per sheet, named by its room (the top sheet by its document), holding its parts'
        // designators; a multi-channel sheet also gets a class of its channels. Only for designs of more than one sheet.
        if (_hierarchy.Sheets.Count > 1)
        {
            var classes = _board.Classes.Where(c => c.Kind is "1").ToDictionary(c => c.Name, StringComparer.Ordinal);
            var newClasses = new HashSet<string>(StringComparer.Ordinal);
            foreach (var component in BoardParts)
            {
                var name = SheetClassName(component.Sheet);
                if (!classes.ContainsKey(name) && newClasses.Add(name))
                    _changes.Add(new PcbChange(PcbChangeKind.AddComponentClass, null, null, null, name));
                if (!classes.TryGetValue(name, out var existing) || !existing.Members.Contains(component.Designator, StringComparer.Ordinal))
                    _changes.Add(new PcbChange(PcbChangeKind.AddClassMember, component, onBoard.GetValueOrDefault(component), null, name));
            }
        }
    }

    /// <summary>
    /// Makes the changes: removes parts not in the schematic (when asked), replaces changed footprints,
    /// places new parts, renames, recomments, copies parameters, adds nets, connects pads and fills the
    /// component classes. Each change records whether it was made (<see cref="PcbChange.IsApplied"/>) and why not.
    /// </summary>
    public void Apply(PcbUpdateOptions? options = null)
    {
        options ??= new PcbUpdateOptions();
        var placer = new SidePlacer(_board);

        foreach (var change in _changes.Where(c => c.Kind == PcbChangeKind.RemoveComponent))
            if (options.RemoveComponentsNotInSchematic)
                change.IsApplied = _board.RemoveComponent(change.BoardComponent!);

        foreach (var change in _changes.Where(c => c.Kind == PcbChangeKind.ChangeFootprint))
        {
            if (!options.ReplaceFootprints) continue;
            var old = change.BoardComponent!;
            if (Footprint(change, options) is not { } source) continue;
            var placement = new PcbPlacement(new CoordPoint(old.X, old.Y), old.Rotation, old.Layer == 32);
            var nets = old.Pads.OfType<PcbPad>().Where(p => !string.IsNullOrEmpty(p.Designator))
                .GroupBy(p => p.Designator!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => _board.GetNetName(g.First().NetIndex), StringComparer.OrdinalIgnoreCase);
            // Removing a part takes it out of its component classes: the new one joins them again.
            var classes = _board.Classes.Where(c => c.Kind is "1" && c.Members.Contains(old.Designator, StringComparer.OrdinalIgnoreCase)).ToList();
            _board.RemoveComponent(old);
            var placed = Place(change.Component!, source, placement, options);
            foreach (var pad in placed.Pads.OfType<PcbPad>())
                if (pad.Designator is { } d && nets.TryGetValue(d, out var net) && net is not null) pad.Net = net;
            var designator = placed.Designator ?? change.Component!.Designator;
            foreach (var objectClass in classes)
                if (!objectClass.Members.Contains(designator, StringComparer.OrdinalIgnoreCase)) objectClass.Members.Add(designator);
            Redirect(old, placed);
            change.IsApplied = true;
        }

        foreach (var change in _changes.Where(c => c.Kind == PcbChangeKind.AddComponent))
        {
            if (Footprint(change, options) is not { } source) continue;
            var placement = options.Place?.Invoke(change.Component!);
            var placed = Place(change.Component!, source, placement ?? new PcbPlacement(CoordPoint.Zero), options);
            if (placement is null) placer.Put(placed);
            change.BoardComponent = placed;
            change.IsApplied = true;
        }

        foreach (var change in _changes)
        {
            var placed = change.BoardComponent;
            switch (change.Kind)
            {
                case PcbChangeKind.ChangeDesignator when placed is not null:
                    RenameClassMembers(placed.Designator ?? change.From ?? string.Empty, change.To!);
                    placed.Designator = change.To!;
                    placed.SourceDesignator = change.Component!.LogicalDesignator;
                    change.IsApplied = true;
                    break;
                case PcbChangeKind.ChangeComment when placed is not null:
                    placed.Comment = change.To ?? string.Empty;
                    change.IsApplied = true;
                    break;
                case PcbChangeKind.ChangeParameters when placed is not null && options.UpdateParameters:
                    _board.SetComponentParameters(placed, SchematicParameters(change.Component!));
                    change.IsApplied = true;
                    break;
                case PcbChangeKind.AddNet:
                    _board.GetOrAddNet(change.To!);
                    change.IsApplied = true;
                    break;
                case PcbChangeKind.ChangePadNet when change.Pad is { } pad:
                    pad.Net = change.To;
                    if (change.To is null) pad.NetIndex = 0xFFFF;
                    change.IsApplied = true;
                    break;
            }
        }

        if (options.UpdateComponentClasses)
            ApplyClasses();
        _board.ResolveNetNames();
    }

    private PcbFootprintSource? Footprint(PcbChange change, PcbUpdateOptions options)
    {
        if (options.FindFootprint is null) { change.Error = "No footprint finder was given."; return null; }
        var source = options.FindFootprint(change.Component!);
        if (source is null) change.Error = $"Footprint '{change.To ?? "(none)"}' was not found.";
        return source;
    }

    // Places a part and connects its pads to the nets of its pins.
    private PcbComponent Place(PhysicalComponent component, PcbFootprintSource source, PcbPlacement placement, PcbUpdateOptions options)
    {
        var placed = _board.PlaceComponent(component, source.Footprint, placement.Location, placement.Rotation, placement.BottomSide, source.LibraryPath, options.UpdateParameters);
        if (_pinNets.TryGetValue(component, out var pins))
            foreach (var pad in placed.Pads.OfType<PcbPad>())
                if (pad.Designator is { } d && pins.TryGetValue(d, out var net) && net is not null)
                    pad.Net = net;
        return placed;
    }

    // Later changes about a part whose footprint was replaced act on the new part.
    private void Redirect(PcbComponent old, PcbComponent placed)
    {
        foreach (var change in _changes.Where(c => ReferenceEquals(c.BoardComponent, old)))
            change.BoardComponent = placed;
    }

    private void RenameClassMembers(string from, string to)
    {
        foreach (var objectClass in _board.Classes.Where(c => c.Kind is "1"))
            for (int i = 0; i < objectClass.Members.Count; i++)
                if (string.Equals(objectClass.Members[i], from, StringComparison.Ordinal))
                    objectClass.Members[i] = to;
    }

    private void ApplyClasses()
    {
        foreach (var change in _changes.Where(c => c.Kind is PcbChangeKind.AddComponentClass or PcbChangeKind.AddClassMember))
        {
            var objectClass = _board.Classes.FirstOrDefault(c => c.Kind is "1" && c.Name == change.To);
            if (objectClass is null)
            {
                objectClass = new PcbObjectClass { Name = change.To!, Kind = "1" };
                _board.AddClass(objectClass);
            }
            if (change.Kind == PcbChangeKind.AddClassMember)
            {
                if (change.Component is { } component && (change.BoardComponent is not null || _board.Components.OfType<PcbComponent>().Any(c => string.Equals(c.SourceUniqueId, component.BoardUniqueIdPath, StringComparison.OrdinalIgnoreCase))))
                {
                    if (!objectClass.Members.Contains(component.Designator, StringComparer.Ordinal)) objectClass.Members.Add(component.Designator);
                    change.IsApplied = true;
                }
            }
            else change.IsApplied = true;
        }

        // A multi-channel sheet's channels (its rooms), in a class named after the sheet's document.
        foreach (var group in _hierarchy.Sheets.Where(s => s.IsMultiChannel && s.RoomName is not null).GroupBy(s => Path.GetFileNameWithoutExtension(s.FileName), StringComparer.Ordinal))
        {
            var objectClass = _board.Classes.FirstOrDefault(c => c.Kind is "5" && c.Name == group.Key);
            if (objectClass is null)
            {
                objectClass = new PcbObjectClass { Name = group.Key, Kind = "5" };
                _board.AddClass(objectClass);
            }
            foreach (var room in group.Select(s => s.RoomName!).Order(StringComparer.Ordinal))
                if (!objectClass.Members.Contains(room, StringComparer.Ordinal)) objectClass.Members.Add(room);
        }
    }

    /// <summary>The component class Altium makes for a sheet: its room name, or for a top sheet its document's name.</summary>
    internal static string SheetClassName(HierarchySheetInstance sheet) =>
        sheet.Parent is null || string.IsNullOrEmpty(sheet.RoomName) ? Path.GetFileNameWithoutExtension(sheet.FileName) : sheet.RoomName;

    /// <summary>The parameters Altium copies to the board: every parameter of the part but its designator and comment.</summary>
    internal static List<PcbComponentParameter> SchematicParameters(PhysicalComponent component) =>
        component.Component.Parameters.OfType<SchParameter>()
            .Where(p => !string.IsNullOrEmpty(p.Name) && !string.Equals(p.Name, "Designator", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(p.Name, "Comment", StringComparison.OrdinalIgnoreCase))
            .Select(p => new PcbComponentParameter(p.Name!, p.Value ?? string.Empty))
            .ToList();

    // Parameters agree when they have the same names (ignoring case, as Altium does) and values.
    private static bool SameParameters(IReadOnlyList<PcbComponentParameter> board, List<PcbComponentParameter> schematic)
    {
        var a = board.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        var b = schematic.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        return a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && string.Equals(v, kv.Value, StringComparison.Ordinal));
    }

    // Puts new parts beside the board, as Altium does: in columns right of the board outline, top down.
    private sealed class SidePlacer
    {
        private static readonly Coord Gap = Coord.FromMm(2);
        private readonly Coord _top, _bottom;
        private Coord _x, _y, _columnWidth;

        public SidePlacer(PcbDocument board)
        {
            var outline = board.GetBoardOutline();
            var points = outline.Count > 0 ? outline : board.Components.OfType<PcbComponent>().SelectMany(c => new[] { c.Bounds.Min, c.Bounds.Max }).ToList();
            if (points.Count == 0) points = new List<CoordPoint> { CoordPoint.Zero, new(Coord.FromMm(50), Coord.FromMm(50)) };
            _top = points.Max(p => p.Y);
            _bottom = points.Min(p => p.Y);
            _x = points.Max(p => p.X) + Coord.FromMm(5);
            _y = _top;
        }

        public void Put(PcbComponent part)
        {
            var box = part.Bounds;
            if (_y - box.Height < _bottom && _y != _top)
            {
                _x += _columnWidth + Gap;
                _y = _top;
                _columnWidth = Coord.Zero;
            }
            // Move the part so its box's top-left corner is at (_x, _y).
            part.MoveTo(new CoordPoint(part.X + (_x - box.Min.X), part.Y + (_y - box.Max.Y)));
            _y -= box.Height + Gap;
            if (box.Width > _columnWidth) _columnWidth = box.Width;
        }
    }
}
