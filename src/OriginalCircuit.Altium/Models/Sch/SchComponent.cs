using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic symbol/component.
/// </summary>
public sealed class SchComponent : ISchComponent
{
    /// <summary>
    /// Creates a component with the properties Altium Designer gives a new one: one part, a pale yellow body
    /// colour with a dark red outline, the part id locked, and a fresh <see cref="UniqueId"/>. Its designator and
    /// comment are written as Altium's two standard parameters (see <see cref="DesignatorPrefix"/> and
    /// <see cref="Comment"/>).
    /// </summary>
    public SchComponent()
    {
        AreaColor = 11599871;
        Color = 128;
        PartIdLocked = true;
        LibraryPath = SourceLibraryName = SheetPartFileName = TargetFileName = "*";
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a component with no defaults, for a reader to fill in from a file.</summary>
    internal SchComponent(Loaded _)
    {
        IsLoaded = true;
    }

    /// <summary>
    /// Whether this component was read from a file. The writer reproduces a loaded component's records as they were
    /// stored, and gives one built in code the records Altium would write for it (its designator and comment
    /// parameters, the drawing order of its children...).
    /// </summary>
    internal bool IsLoaded { get; }

    /// <summary>
    /// The class id of the storage the component is written to in a library: random for each component Altium
    /// creates, and kept as read for a loaded one. Empty until the writer first gives it one (a component built in
    /// code, or read from the older format, which stores none).
    /// </summary>
    internal Guid StorageClsid { get; set; }

    /// <summary>
    /// Whether the component was read from a library saved before Altium kept the vertical margins of custom pin text
    /// positions (one with no PinVerticalMarginData stream). Saving such a component leaves the stream out, as it was,
    /// while every vertical margin is zero; Altium Designer itself adds it.
    /// </summary>
    internal bool OmitsPinVerticalMargins { get; set; }

    /// <summary>
    /// The UniqueIDs given to the Designator and Comment parameters the writer makes for a component built in code
    /// (which has no parameters of its own for them), so they stay the same each time the component is saved. Null
    /// until the writer first makes them.
    /// </summary>
    internal string? DesignatorUniqueId { get; set; }

    /// <inheritdoc cref="DesignatorUniqueId"/>
    internal string? CommentUniqueId { get; set; }

    /// <summary>
    /// The component's position among the objects of the schematic sheet it was read from (its stored IndexInSheet).
    /// The writer numbers a component placed in code by its position instead.
    /// </summary>
    internal int IndexInSheet { get; set; }

    /// <summary>
    /// Every child record in order: for a loaded component its records in their on-disk order (pins, graphics,
    /// parameters and any record kept opaque), then each child added through the API in the order it was added.
    /// The writer emits the children in this order, so the order they are added in is their drawing (z-) order.
    /// </summary>
    internal List<object> OrderedChildren { get; } = new();

    // The children that were read from a file, whose stored bookkeeping (IndexInSheet...) is written back as read.
    private readonly HashSet<object> _loadedChildren = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether <paramref name="child"/> was read from a file rather than added through the API.</summary>
    internal bool IsLoadedChild(object child) => _loadedChildren.Contains(child);

    /// <summary>
    /// Counts modeled child primitives plus captured opaque records — the records that follow the
    /// component-definition record in the component's Data stream. Used to detect post-load edits.
    /// </summary>
    internal int CountChildPrimitives()
        => _pins.Count + _lines.Count + _rectangles.Count + _labels.Count + _arcs.Count
         + _polygons.Count + _polylines.Count + _wires.Count + _beziers.Count + _ellipses.Count
         + _roundedRectangles.Count + _pies.Count + _ellipticalArcs.Count + _parameters.Count
         + _netLabels.Count + _junctions.Count + _textFrames.Count + _images.Count + _symbols.Count
         + _powerObjects.Count + OrderedChildren.OfType<SchOpaqueRecord>().Count();

    private readonly List<SchPin> _pins = new();
    private readonly List<SchLine> _lines = new();
    private readonly List<SchRectangle> _rectangles = new();
    private readonly List<SchLabel> _labels = new();
    private readonly List<SchWire> _wires = new();
    private readonly List<SchPolyline> _polylines = new();
    private readonly List<SchPolygon> _polygons = new();
    private readonly List<SchArc> _arcs = new();
    private readonly List<SchBezier> _beziers = new();
    private readonly List<SchEllipse> _ellipses = new();
    private readonly List<SchRoundedRectangle> _roundedRectangles = new();
    private readonly List<SchPie> _pies = new();
    private readonly List<SchNetLabel> _netLabels = new();
    private readonly List<SchJunction> _junctions = new();
    private readonly List<SchParameter> _parameters = new();
    private readonly List<SchTextFrame> _textFrames = new();
    private readonly List<SchImage> _images = new();
    private readonly List<SchSymbol> _symbols = new();
    private readonly List<SchEllipticalArc> _ellipticalArcs = new();
    private readonly List<SchPowerObject> _powerObjects = new();

    /// <inheritdoc />
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public string? Description { get; set; }

    /// <summary>
    /// The component's comment: on read, the raw text of its <c>Comment</c> parameter. Altium
    /// usually stores a reference here, such as <c>=Value</c> or <c>=Part Number</c>; use
    /// <see cref="GetResolvedComment(SchDocument?, Project.AltiumProject?)"/> for the text Altium displays.
    /// </summary>
    public string? Comment { get; set; }

    /// <summary>
    /// The reference designator: the value of the <c>Designator</c> parameter (for example
    /// <c>"R1"</c>, or <c>"R?"</c> before annotation), or <c>null</c> when there is none. In a
    /// multi-channel design this is the logical designator shared by every channel; see
    /// <see cref="Project.ProjectHierarchy"/> for the physical one (e.g. <c>"R1_CH2"</c>).
    /// </summary>
    public string? Designator => GetParameterValue("Designator") is { Length: > 0 } designator ? designator : null;

    /// <summary>
    /// The designator a library symbol carries before annotation, such as <c>U?</c> — the text of its Designator
    /// parameter when it was read from a file. When a component built in code is written without a Designator
    /// parameter of its own, this becomes that parameter's text; a bare prefix made only of letters (such as
    /// <c>U</c>) is written in Altium's unannotated form, <c>U?</c>.
    /// </summary>
    public string? DesignatorPrefix { get; set; }

    /// <inheritdoc />
    public int PartCount { get; set; } = 1;

    /// <summary>
    /// Location of the component.
    /// </summary>
    public CoordPoint Location { get; set; }

    /// <summary>
    /// Component orientation (0=0, 1=90, 2=180, 3=270 degrees).
    /// </summary>
    public int Orientation { get; set; }

    /// <summary>
    /// Current part ID being displayed.
    /// </summary>
    public int CurrentPartId { get; set; } = 1;

    /// <summary>
    /// Number of display modes available.
    /// </summary>
    public int DisplayModeCount { get; set; } = 1;

    /// <summary>
    /// Current display mode.
    /// </summary>
    public int DisplayMode { get; set; }

    /// <summary>
    /// Whether hidden pins should be shown.
    /// </summary>
    public bool ShowHiddenPins { get; set; }

    /// <summary>
    /// Whether hidden fields should be shown.
    /// </summary>
    public bool ShowHiddenFields { get; set; }

    /// <summary>
    /// Library path reference: "*" (none) unless set. Not stored when null or empty, which Altium Designer reads as
    /// "*".
    /// </summary>
    public string? LibraryPath { get; set; }

    /// <summary>
    /// Source library name: "*" (none) unless set. Not stored when null or empty, which Altium Designer reads as "*".
    /// </summary>
    public string? SourceLibraryName { get; set; }

    /// <summary>
    /// Library reference name (component name in the library).
    /// </summary>
    public string? LibReference { get; set; }

    /// <summary>
    /// Design item ID (typically the manufacturer part number).
    /// </summary>
    public string? DesignItemId { get; set; }

    /// <summary>
    /// The legacy component kind (the <c>COMPONENTKIND</c> key; 0=Standard, 1=Mechanical, etc.).
    /// Newer Altium versions leave this at 0 and store the real kind in
    /// <see cref="ComponentKindVersion2"/>; read <see cref="ComponentType"/> for the effective value.
    /// </summary>
    public int ComponentKind { get; set; }

    /// <summary>
    /// The component kind from the <c>COMPONENTKINDVERSION2</c> key, or <c>null</c> when the record
    /// has none. Altium writes it for kinds the legacy key cannot hold, such as
    /// <see cref="Models.ComponentType.StandardNoBom"/>.
    /// </summary>
    public int? ComponentKindVersion2 { get; set; }

    /// <summary>
    /// The effective component type: <see cref="ComponentKindVersion2"/> when present, otherwise
    /// <see cref="ComponentKind"/>. Use <see cref="ComponentTypeExtensions.IsInBom"/> to decide BOM inclusion.
    /// </summary>
    public ComponentType ComponentType => (ComponentType)(ComponentKindVersion2 ?? ComponentKind);

    /// <summary>
    /// Whether colors are overridden.
    /// </summary>
    public bool OverrideColors { get; set; }

    /// <summary>
    /// Line color (RGB).
    /// </summary>
    public int Color { get; set; }

    /// <summary>
    /// Area/fill color (RGB).
    /// </summary>
    public int AreaColor { get; set; }

    /// <summary>
    /// Whether the designator is locked (cannot be auto-assigned).
    /// </summary>
    public bool DesignatorLocked { get; set; }

    /// <summary>
    /// Whether the part ID is locked.
    /// </summary>
    public bool PartIdLocked { get; set; }

    /// <summary>
    /// Symbol reference string.
    /// </summary>
    public string? SymbolReference { get; set; }

    /// <summary>
    /// Sheet part file name: "*" (none) unless set. Not stored when null or empty, which Altium Designer reads as "*".
    /// </summary>
    public string? SheetPartFileName { get; set; }

    /// <summary>
    /// Target file name: "*" (none) unless set. Not stored when null or empty, which Altium Designer reads as "*".
    /// </summary>
    public string? TargetFileName { get; set; }

    /// <summary>
    /// Alias list string.
    /// </summary>
    public string? AliasList { get; set; }

    /// <summary>
    /// Total pin count across all parts.
    /// </summary>
    public int AllPinCount { get; set; }

    /// <summary>
    /// Whether the component is graphically locked.
    /// </summary>
    public bool GraphicallyLocked { get; set; }

    /// <summary>
    /// Whether pins are moveable.
    /// </summary>
    public bool PinsMoveable { get; set; }

    /// <summary>
    /// Pin color override (RGB).
    /// </summary>
    public int PinColor { get; set; }

    /// <summary>
    /// Database library name for DBLib links.
    /// </summary>
    public string? DatabaseLibraryName { get; set; }

    /// <summary>
    /// Database table name for DBLib links.
    /// </summary>
    public string? DatabaseTableName { get; set; }

    /// <summary>
    /// Library identifier string.
    /// </summary>
    public string? LibraryIdentifier { get; set; }

    /// <summary>
    /// Vault GUID.
    /// </summary>
    public string? VaultGuid { get; set; }

    /// <summary>
    /// Item GUID for managed library reference.
    /// </summary>
    public string? ItemGuid { get; set; }

    /// <summary>
    /// Revision GUID for managed library reference.
    /// </summary>
    public string? RevisionGuid { get; set; }

    /// <summary>
    /// Whether the component is disabled.
    /// </summary>
    public bool Disabled { get; set; }

    /// <summary>
    /// Whether the component is dimmed.
    /// </summary>
    public bool Dimmed { get; set; }

    /// <summary>
    /// Configuration parameters string.
    /// </summary>
    public string? ConfigurationParameters { get; set; }

    /// <summary>
    /// Configurator name.
    /// </summary>
    public string? ConfiguratorName { get; set; }

    /// <summary>
    /// Not-used database table name.
    /// </summary>
    public string? NotUsedBTableName { get; set; }

    /// <summary>
    /// Owner part ID (for multi-part components).
    /// </summary>
    public int OwnerPartId { get; set; } = -1;

    /// <summary>
    /// Unique identifier for this primitive.
    /// </summary>
    public string? UniqueId { get; set; }

    /// <summary>
    /// Whether to display field names.
    /// </summary>
    public bool DisplayFieldNames { get; set; }

    /// <summary>
    /// Whether the component is mirrored.
    /// </summary>
    public bool IsMirrored { get; set; }

    /// <summary>
    /// Whether this is an unmanaged component.
    /// </summary>
    public bool IsUnmanaged { get; set; }

    /// <summary>
    /// Whether this component is user-configurable.
    /// </summary>
    public bool IsUserConfigurable { get; set; }

    /// <summary>
    /// Library identifier kind.
    /// </summary>
    public int LibIdentifierKind { get; set; }

    /// <summary>
    /// Display mode of the owning part.
    /// </summary>
    public int OwnerPartDisplayMode { get; set; }

    /// <summary>
    /// Revision details string.
    /// </summary>
    public string? RevisionDetails { get; set; }

    /// <summary>
    /// Revision human-readable ID.
    /// </summary>
    public string? RevisionHrid { get; set; }

    /// <summary>
    /// Revision state string.
    /// </summary>
    public string? RevisionState { get; set; }

    /// <summary>
    /// Revision status string.
    /// </summary>
    public string? RevisionStatus { get; set; }

    /// <summary>
    /// Symbol item GUID for managed library reference.
    /// </summary>
    public string? SymbolItemGuid { get; set; }

    /// <summary>
    /// Symbol items GUID for managed library reference.
    /// </summary>
    public string? SymbolItemsGuid { get; set; }

    /// <summary>
    /// Symbol revision GUID for managed library reference.
    /// </summary>
    public string? SymbolRevisionGuid { get; set; }

    /// <summary>
    /// Symbol vault GUID for managed library reference.
    /// </summary>
    public string? SymbolVaultGuid { get; set; }

    /// <summary>
    /// Whether to use database table name.
    /// </summary>
    public bool UseDbTableName { get; set; }

    /// <summary>
    /// Whether to use library name.
    /// </summary>
    public bool UseLibraryName { get; set; }

    /// <summary>
    /// Variant option for this component.
    /// </summary>
    public int VariantOption { get; set; }

    /// <summary>
    /// Vault human-readable ID.
    /// </summary>
    public string? VaultHrid { get; set; }

    /// <summary>
    /// Generic component template GUID.
    /// </summary>
    public string? GenericComponentTemplateGuid { get; set; }

    /// <summary>
    /// Font table from the owning library/document header (FontID table). Records reference
    /// entries by 1-based FontId. Populated on read; empty for components built from scratch.
    /// Used by the renderer to draw text with the correct font name, size and style.
    /// </summary>
    public IReadOnlyList<SchFontDefinition> Fonts { get; set; } = Array.Empty<SchFontDefinition>();

    /// <inheritdoc />
    public IReadOnlyList<ISchPin> Pins => _pins;

    /// <inheritdoc />
    public IReadOnlyList<ISchLine> Lines => _lines;

    /// <inheritdoc />
    public IReadOnlyList<ISchRectangle> Rectangles => _rectangles;

    /// <inheritdoc />
    public IReadOnlyList<ISchLabel> Labels => _labels;

    /// <inheritdoc />
    public IReadOnlyList<ISchWire> Wires => _wires;

    /// <inheritdoc />
    public IReadOnlyList<ISchPolyline> Polylines => _polylines;

    /// <inheritdoc />
    public IReadOnlyList<ISchPolygon> Polygons => _polygons;

    /// <inheritdoc />
    public IReadOnlyList<ISchArc> Arcs => _arcs;

    /// <inheritdoc />
    public IReadOnlyList<ISchCircle> Circles => Array.Empty<ISchCircle>();

    /// <inheritdoc />
    public IReadOnlyList<ISchBezier> Beziers => _beziers;

    /// <inheritdoc />
    public IReadOnlyList<ISchEllipse> Ellipses => _ellipses;

    /// <inheritdoc />
    public IReadOnlyList<ISchRoundedRectangle> RoundedRectangles => _roundedRectangles;

    /// <inheritdoc />
    public IReadOnlyList<ISchPie> Pies => _pies;

    /// <inheritdoc />
    public IReadOnlyList<ISchNetLabel> NetLabels => _netLabels;

    /// <inheritdoc />
    public IReadOnlyList<ISchJunction> Junctions => _junctions;

    /// <inheritdoc />
    public IReadOnlyList<ISchParameter> Parameters => _parameters;

    /// <inheritdoc />
    public IReadOnlyList<ISchTextFrame> TextFrames => _textFrames;

    /// <inheritdoc />
    public IReadOnlyList<ISchImage> Images => _images;

    /// <inheritdoc />
    public IReadOnlyList<ISchSymbol> Symbols => _symbols;

    /// <inheritdoc />
    public IReadOnlyList<ISchEllipticalArc> EllipticalArcs => _ellipticalArcs;

    /// <inheritdoc />
    public IReadOnlyList<ISchPowerObject> PowerObjects => _powerObjects;

    /// <summary>
    /// List of implementation links (e.g., footprint mappings).
    /// </summary>
    public IReadOnlyList<ISchImplementation> Implementations => _implementations;
    private readonly List<SchImplementation> _implementations = new();

    /// <summary>
    /// Adds an implementation link (e.g. a <c>PCBLIB</c> footprint model) to the component.
    /// </summary>
    public void AddImplementation(SchImplementation implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);
        _implementations.Add(implementation);
    }

    /// <summary>Removes an implementation link (a footprint, simulation or signal integrity model).</summary>
    /// <returns>Whether the component had it.</returns>
    public bool RemoveImplementation(SchImplementation implementation) => _implementations.Remove(implementation);

    /// <summary>
    /// Links the component to a PCB footprint, as Altium's library editor does when a footprint is added in the
    /// component's properties: the link becomes the current footprint unless the component already has one.
    /// </summary>
    /// <param name="footprintName">The footprint's name in its PCB library.</param>
    /// <param name="libraryPath">The PcbLib to take it from (for example <c>MyFootprints.PcbLib</c>), or <c>null</c> for
    /// any library Altium has available.</param>
    /// <param name="description">An optional description of the link.</param>
    /// <returns>The new link.</returns>
    public SchImplementation AddFootprint(string footprintName, string? libraryPath = null, string? description = null)
    {
        var footprint = SchImplementation.Footprint(footprintName, libraryPath, description);
        footprint.IsCurrent = !_implementations.Exists(i =>
            i.IsCurrent && string.Equals(i.ModelType, "PCBLIB", StringComparison.OrdinalIgnoreCase));
        AddImplementation(footprint);
        return footprint;
    }

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            var bounds = CoordRect.Empty;
            foreach (var pin in _pins) bounds = bounds.Union(pin.Bounds);
            foreach (var line in _lines) bounds = bounds.Union(line.Bounds);
            foreach (var rect in _rectangles) bounds = bounds.Union(rect.Bounds);
            foreach (var label in _labels) bounds = bounds.Union(label.Bounds);
            foreach (var wire in _wires) bounds = bounds.Union(wire.Bounds);
            foreach (var polyline in _polylines) bounds = bounds.Union(polyline.Bounds);
            foreach (var polygon in _polygons) bounds = bounds.Union(polygon.Bounds);
            foreach (var arc in _arcs) bounds = bounds.Union(arc.Bounds);
            foreach (var bezier in _beziers) bounds = bounds.Union(bezier.Bounds);
            foreach (var ellipse in _ellipses) bounds = bounds.Union(ellipse.Bounds);
            foreach (var roundedRect in _roundedRectangles) bounds = bounds.Union(roundedRect.Bounds);
            foreach (var pie in _pies) bounds = bounds.Union(pie.Bounds);
            foreach (var netLabel in _netLabels) bounds = bounds.Union(netLabel.Bounds);
            foreach (var junction in _junctions) bounds = bounds.Union(junction.Bounds);
            foreach (var param in _parameters) bounds = bounds.Union(param.Bounds);
            foreach (var textFrame in _textFrames) bounds = bounds.Union(textFrame.Bounds);
            foreach (var image in _images) bounds = bounds.Union(image.Bounds);
            foreach (var symbol in _symbols) bounds = bounds.Union(symbol.Bounds);
            foreach (var ellipticalArc in _ellipticalArcs) bounds = bounds.Union(ellipticalArc.Bounds);
            foreach (var powerObject in _powerObjects) bounds = bounds.Union(powerObject.Bounds);
            return bounds;
        }
    }

    /// <summary>
    /// Adds a child read from a file: kept in its typed collection and in record order, with none of the placement
    /// an API add applies, so its stored values are written back unchanged.
    /// </summary>
    internal void AddLoaded(object child)
    {
        if (AddUnplaced(child))
            _loadedChildren.Add(child);
    }

    /// <summary>
    /// Adds a child copied from a library component as it is, with none of the placement an API add applies (its part,
    /// accessibility and drawing order come from the library). It is written as a child built in code.
    /// </summary>
    internal void AddCopied(object child) => AddUnplaced(child);

    /// <summary>
    /// Adds a child to its typed collection and, unless it is an implementation (kept apart from the drawing order),
    /// to <see cref="OrderedChildren"/>. Returns whether it joined the drawing order.
    /// </summary>
    private bool AddUnplaced(object child)
    {
        switch (child)
        {
            case SchPin pin: _pins.Add(pin); break;
            case SchLine line: _lines.Add(line); break;
            case SchRectangle rect: _rectangles.Add(rect); break;
            case SchLabel label: _labels.Add(label); break;
            case SchWire wire: _wires.Add(wire); break;
            case SchPolyline polyline: _polylines.Add(polyline); break;
            case SchPolygon polygon: _polygons.Add(polygon); break;
            case SchArc arc: _arcs.Add(arc); break;
            case SchBezier bezier: _beziers.Add(bezier); break;
            case SchEllipse ellipse: _ellipses.Add(ellipse); break;
            case SchRoundedRectangle roundedRect: _roundedRectangles.Add(roundedRect); break;
            case SchPie pie: _pies.Add(pie); break;
            case SchNetLabel netLabel: _netLabels.Add(netLabel); break;
            case SchJunction junction: _junctions.Add(junction); break;
            case SchParameter param: _parameters.Add(param); break;
            case SchTextFrame textFrame: _textFrames.Add(textFrame); break;
            case SchImage image: _images.Add(image); break;
            case SchSymbol symbol: _symbols.Add(symbol); break;
            case SchEllipticalArc ellipticalArc: _ellipticalArcs.Add(ellipticalArc); break;
            case SchPowerObject powerObject: _powerObjects.Add(powerObject); break;
            case SchImplementation implementation: _implementations.Add(implementation); return false;
            case SchOpaqueRecord: break;
            default: throw new ArgumentException($"Unsupported component child {child.GetType().Name}.", nameof(child));
        }

        OrderedChildren.Add(child);
        return true;
    }

    /// <summary>
    /// Puts the children in a new order: <paramref name="order"/> must hold every child of
    /// <see cref="OrderedChildren"/> exactly once. The typed collections (<see cref="Pins"/>...) follow the same order.
    /// </summary>
    internal void ReorderChildren(IReadOnlyList<object> order)
    {
        if (order.Count != OrderedChildren.Count)
            throw new ArgumentException("The new order must hold every child exactly once.", nameof(order));
        var position = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < order.Count; i++)
            position.Add(order[i], i);
        if (!OrderedChildren.TrueForAll(position.ContainsKey))
            throw new ArgumentException("The new order must hold every child exactly once.", nameof(order));

        OrderedChildren.Clear();
        OrderedChildren.AddRange(order);
        void Sort<T>(List<T> list) where T : class => list.Sort((a, b) => position[a].CompareTo(position[b]));
        Sort(_pins); Sort(_lines); Sort(_rectangles); Sort(_labels); Sort(_wires); Sort(_polylines);
        Sort(_polygons); Sort(_arcs); Sort(_beziers); Sort(_ellipses); Sort(_roundedRectangles); Sort(_pies);
        Sort(_netLabels); Sort(_junctions); Sort(_parameters); Sort(_textFrames); Sort(_images); Sort(_symbols);
        Sort(_ellipticalArcs); Sort(_powerObjects);
    }

    private void AddChild<T>(T child, List<T> list) where T : class, ISchComponentChild
    {
        ArgumentNullException.ThrowIfNull(child);
        Place(child);
        list.Add(child);
        OrderedChildren.Add(child);
    }

    private bool RemoveChild<T>(T child, List<T> list) where T : class
    {
        if (!list.Remove(child))
            return false;
        OrderedChildren.Remove(child);
        _loadedChildren.Remove(child);
        return true;
    }

    /// <summary>
    /// Places a child the way Altium's library editor does when it is drawn into a component: a pin or graphic
    /// belongs to a part (part 1 unless it already names one) and cannot be selected apart from the component; a
    /// parameter belongs to the whole component and is left as it is. Part 0 is Altium's "part zero", whose pins
    /// and graphics are drawn in every part of a multi-part component, so a child already in part 0 stays there.
    /// </summary>
    private static void Place(ISchComponentChild child)
    {
        if (child is SchParameter)
            return;
        if (IsInNoPart(child))
            child.OwnerPartId = 1;
        child.IsNotAccessible = true;
    }

    /// <summary>
    /// Whether a child has not been given a part yet: -1, which every new pin, graphic and sheet object starts with.
    /// 0 is part zero for every type.
    /// </summary>
    private static bool IsInNoPart(ISchComponentChild child) => child.OwnerPartId < 0;

    /// <summary>
    /// Adds a pin to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddPin(SchPin pin) => AddChild(pin, _pins);

    /// <summary>
    /// Adds a line to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddLine(SchLine line) => AddChild(line, _lines);

    /// <summary>
    /// Adds a rectangle to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddRectangle(SchRectangle rectangle) => AddChild(rectangle, _rectangles);

    /// <summary>
    /// Adds a label to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddLabel(SchLabel label) => AddChild(label, _labels);

    /// <summary>
    /// Adds a wire to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddWire(SchWire wire) => AddChild(wire, _wires);

    /// <summary>
    /// Adds a polyline to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddPolyline(SchPolyline polyline) => AddChild(polyline, _polylines);

    /// <summary>
    /// Adds a polygon to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddPolygon(SchPolygon polygon) => AddChild(polygon, _polygons);

    /// <summary>
    /// Adds an arc to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddArc(SchArc arc) => AddChild(arc, _arcs);

    /// <summary>
    /// Adds a bezier curve to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddBezier(SchBezier bezier) => AddChild(bezier, _beziers);

    /// <summary>
    /// Adds an ellipse to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddEllipse(SchEllipse ellipse) => AddChild(ellipse, _ellipses);

    /// <summary>
    /// Adds a rounded rectangle to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddRoundedRectangle(SchRoundedRectangle roundedRect) => AddChild(roundedRect, _roundedRectangles);

    /// <summary>
    /// Adds a pie to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddPie(SchPie pie) => AddChild(pie, _pies);

    /// <summary>
    /// Adds a net label to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddNetLabel(SchNetLabel netLabel) => AddChild(netLabel, _netLabels);

    /// <summary>
    /// Adds a junction to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddJunction(SchJunction junction) => AddChild(junction, _junctions);

    /// <summary>
    /// Adds a parameter to the component.
    /// It is added after the component's other children, so it is drawn on top of them.
    /// </summary>
    public void AddParameter(SchParameter parameter) => AddChild(parameter, _parameters);

    /// <summary>
    /// Adds a text frame to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddTextFrame(SchTextFrame textFrame) => AddChild(textFrame, _textFrames);

    /// <summary>
    /// Adds an image to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddImage(SchImage image) => AddChild(image, _images);

    /// <summary>
    /// Adds a symbol reference to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddSymbol(SchSymbol symbol) => AddChild(symbol, _symbols);

    /// <summary>
    /// Adds an elliptical arc to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddEllipticalArc(SchEllipticalArc ellipticalArc) => AddChild(ellipticalArc, _ellipticalArcs);

    /// <summary>
    /// Adds a power object to the component.
    /// It is placed as Altium's library editor places one: in part 1 unless its <c>OwnerPartId</c> already names a
    /// part, not selectable apart from the component, and drawn on top of the children added before it.
    /// </summary>
    public void AddPowerObject(SchPowerObject powerObject) => AddChild(powerObject, _powerObjects);

    // Explicit interface implementations for ISchComponent
    void ISchComponent.AddPin(ISchPin pin)
    {
        if (pin is not SchPin p) throw new ArgumentException($"Expected {nameof(SchPin)}", nameof(pin));
        AddChild(p, _pins);
    }

    bool ISchComponent.RemovePin(ISchPin pin) => pin is SchPin p && RemoveChild(p, _pins);

    void ISchComponent.AddLine(ISchLine line)
    {
        if (line is not SchLine l) throw new ArgumentException($"Expected {nameof(SchLine)}", nameof(line));
        AddChild(l, _lines);
    }

    bool ISchComponent.RemoveLine(ISchLine line) => line is SchLine l && RemoveChild(l, _lines);

    void ISchComponent.AddRectangle(ISchRectangle rectangle)
    {
        if (rectangle is not SchRectangle r) throw new ArgumentException($"Expected {nameof(SchRectangle)}", nameof(rectangle));
        AddChild(r, _rectangles);
    }

    bool ISchComponent.RemoveRectangle(ISchRectangle rectangle) => rectangle is SchRectangle r && RemoveChild(r, _rectangles);

    void ISchComponent.AddLabel(ISchLabel label)
    {
        if (label is not SchLabel l) throw new ArgumentException($"Expected {nameof(SchLabel)}", nameof(label));
        AddChild(l, _labels);
    }

    bool ISchComponent.RemoveLabel(ISchLabel label) => label is SchLabel l && RemoveChild(l, _labels);

    void ISchComponent.AddWire(ISchWire wire)
    {
        if (wire is not SchWire w) throw new ArgumentException($"Expected {nameof(SchWire)}", nameof(wire));
        AddChild(w, _wires);
    }

    bool ISchComponent.RemoveWire(ISchWire wire) => wire is SchWire w && RemoveChild(w, _wires);

    void ISchComponent.AddPolyline(ISchPolyline polyline)
    {
        if (polyline is not SchPolyline p) throw new ArgumentException($"Expected {nameof(SchPolyline)}", nameof(polyline));
        AddChild(p, _polylines);
    }

    bool ISchComponent.RemovePolyline(ISchPolyline polyline) => polyline is SchPolyline p && RemoveChild(p, _polylines);

    void ISchComponent.AddPolygon(ISchPolygon polygon)
    {
        if (polygon is not SchPolygon p) throw new ArgumentException($"Expected {nameof(SchPolygon)}", nameof(polygon));
        AddChild(p, _polygons);
    }

    bool ISchComponent.RemovePolygon(ISchPolygon polygon) => polygon is SchPolygon p && RemoveChild(p, _polygons);

    void ISchComponent.AddArc(ISchArc arc)
    {
        if (arc is not SchArc a) throw new ArgumentException($"Expected {nameof(SchArc)}", nameof(arc));
        AddChild(a, _arcs);
    }

    bool ISchComponent.RemoveArc(ISchArc arc) => arc is SchArc a && RemoveChild(a, _arcs);

    void ISchComponent.AddCircle(ISchCircle circle) => throw new NotSupportedException("Altium schematic components do not support circles. Use ellipses instead.");

    bool ISchComponent.RemoveCircle(ISchCircle circle) => false;

    void ISchComponent.AddBezier(ISchBezier bezier)
    {
        if (bezier is not SchBezier b) throw new ArgumentException($"Expected {nameof(SchBezier)}", nameof(bezier));
        AddChild(b, _beziers);
    }

    bool ISchComponent.RemoveBezier(ISchBezier bezier) => bezier is SchBezier b && RemoveChild(b, _beziers);

    void ISchComponent.AddNetLabel(ISchNetLabel netLabel)
    {
        if (netLabel is not SchNetLabel nl) throw new ArgumentException($"Expected {nameof(SchNetLabel)}", nameof(netLabel));
        AddChild(nl, _netLabels);
    }

    bool ISchComponent.RemoveNetLabel(ISchNetLabel netLabel) => netLabel is SchNetLabel nl && RemoveChild(nl, _netLabels);

    void ISchComponent.AddJunction(ISchJunction junction)
    {
        if (junction is not SchJunction j) throw new ArgumentException($"Expected {nameof(SchJunction)}", nameof(junction));
        AddChild(j, _junctions);
    }

    bool ISchComponent.RemoveJunction(ISchJunction junction) => junction is SchJunction j && RemoveChild(j, _junctions);

    void ISchComponent.AddImage(ISchImage image)
    {
        if (image is not SchImage i) throw new ArgumentException($"Expected {nameof(SchImage)}", nameof(image));
        AddChild(i, _images);
    }

    bool ISchComponent.RemoveImage(ISchImage image) => image is SchImage i && RemoveChild(i, _images);

    void ISchComponent.AddParameter(ISchParameter parameter)
    {
        if (parameter is not SchParameter p) throw new ArgumentException($"Expected {nameof(SchParameter)}", nameof(parameter));
        AddChild(p, _parameters);
    }

    bool ISchComponent.RemoveParameter(ISchParameter parameter) => parameter is SchParameter p && RemoveChild(p, _parameters);

    /// <summary>
    /// Returns the first parameter with the given name (compared case-insensitively, as Altium
    /// does), or <c>null</c>.
    /// </summary>
    public SchParameter? FindParameter(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var parameter in _parameters)
        {
            if (string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase))
                return parameter;
        }
        return null;
    }

    /// <summary>
    /// Returns the raw value of the first parameter with the given name (case-insensitive), or
    /// <c>null</c> when the component has no such parameter.
    /// </summary>
    public string? GetParameterValue(string name) => FindParameter(name)?.Value;

    /// <summary>
    /// Returns a parameter's value with any parameter reference resolved (see
    /// <see cref="ResolveParameterText(string?, SchDocument?, Project.AltiumProject?)"/>), or <c>null</c> when the component has no such parameter.
    /// </summary>
    /// <param name="name">The parameter name (case-insensitive).</param>
    /// <param name="sheet">The sheet the component is placed on; its parameters are the second lookup scope.</param>
    /// <param name="project">The project; its parameters are the third lookup scope.</param>
    public string? GetResolvedParameterValue(string name, SchDocument? sheet = null, Project.AltiumProject? project = null) =>
        ResolveParameterText(GetParameterValue(name), sheet, project);

    /// <summary>
    /// Returns <see cref="Comment"/> (or, when it is unset, the <c>Comment</c> parameter) with its
    /// parameter reference resolved: a comment of <c>=Value</c> becomes the value of the
    /// component's <c>Value</c> parameter.
    /// </summary>
    /// <param name="sheet">The sheet the component is placed on; its parameters are the second lookup scope.</param>
    /// <param name="project">The project; its parameters are the third lookup scope.</param>
    public string? GetResolvedComment(SchDocument? sheet = null, Project.AltiumProject? project = null) =>
        ResolveParameterText(Comment ?? GetParameterValue("Comment"), sheet, project);

    /// <summary>
    /// Resolves an Altium parameter reference. A text of the form <c>=Name</c> stands for the value
    /// of the parameter called <c>Name</c>, looked up on this component, then among the
    /// <paramref name="sheet"/>'s parameters, then among the <paramref name="project"/>'s parameters
    /// (each case-insensitively). A referenced value that is itself a reference is followed. Any
    /// other text, or a reference that cannot be resolved, is returned unchanged.
    /// </summary>
    public string? ResolveParameterText(string? text, SchDocument? sheet = null, Project.AltiumProject? project = null) =>
        ParameterReference.Resolve(text, name =>
            GetParameterValue(name)
            ?? FindValue(sheet?.Parameters, name)
            ?? project?.Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Value);

    /// <summary>
    /// Returns a parameter's value with any parameter reference resolved against this component and
    /// then <paramref name="scope"/>, as <see cref="GetResolvedParameterValue(string, SchDocument?, Project.AltiumProject?)"/>
    /// does, but with the sheet's and project's parameters already indexed.
    /// </summary>
    public string? GetResolvedParameterValue(string name, ParameterScope scope) =>
        ResolveParameterText(GetParameterValue(name), scope);

    /// <summary>
    /// Returns the comment with its parameter reference resolved against this component and then
    /// <paramref name="scope"/>, as <see cref="GetResolvedComment(SchDocument?, Project.AltiumProject?)"/>
    /// does, but with the sheet's and project's parameters already indexed: build one
    /// <see cref="ParameterScope"/> per sheet to resolve many components.
    /// </summary>
    public string? GetResolvedComment(ParameterScope scope) =>
        ResolveParameterText(Comment ?? GetParameterValue("Comment"), scope);

    /// <summary>
    /// Resolves a parameter reference against this component and then <paramref name="scope"/>, as
    /// <see cref="ResolveParameterText(string?, SchDocument?, Project.AltiumProject?)"/> does.
    /// </summary>
    public string? ResolveParameterText(string? text, ParameterScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return ParameterReference.Resolve(text, name => GetParameterValue(name) ?? scope.Find(name));
    }

    private static string? FindValue(IReadOnlyList<ISchParameter>? parameters, string name)
    {
        if (parameters is null)
            return null;
        foreach (var parameter in parameters)
        {
            if (string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase))
                return parameter.Value;
        }
        return null;
    }

    /// <summary>
    /// Creates a fluent builder for a new component.
    /// </summary>
    public static SchComponentBuilder Create(string name) => new(name);
}

/// <summary>
/// Fluent builder for creating schematic components.
/// </summary>
public sealed class SchComponentBuilder
{
    private readonly SchComponent _component = new();

    internal SchComponentBuilder(string name)
    {
        _component.Name = name;
    }

    /// <summary>
    /// Sets the component description.
    /// </summary>
    public SchComponentBuilder WithDescription(string description)
    {
        _component.Description = description;
        return this;
    }

    /// <summary>
    /// Sets the component comment/value.
    /// </summary>
    public SchComponentBuilder WithComment(string comment)
    {
        _component.Comment = comment;
        return this;
    }

    /// <summary>
    /// Sets the designator prefix.
    /// </summary>
    public SchComponentBuilder WithDesignatorPrefix(string prefix)
    {
        _component.DesignatorPrefix = prefix;
        return this;
    }

    /// <summary>
    /// Sets the part count for multi-part components.
    /// </summary>
    public SchComponentBuilder WithPartCount(int count)
    {
        _component.PartCount = count;
        return this;
    }

    /// <summary>
    /// Adds a pin using a builder action.
    /// </summary>
    public SchComponentBuilder AddPin(Action<PinBuilder> configure)
    {
        var builder = SchPin.Create();
        configure(builder);
        _component.AddPin(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a line using a builder action.
    /// </summary>
    public SchComponentBuilder AddLine(Action<LineBuilder> configure)
    {
        var builder = SchLine.Create();
        configure(builder);
        _component.AddLine(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a rectangle using a builder action.
    /// </summary>
    public SchComponentBuilder AddRectangle(Action<RectangleBuilder> configure)
    {
        var builder = SchRectangle.Create();
        configure(builder);
        _component.AddRectangle(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a label using a builder action.
    /// </summary>
    public SchComponentBuilder AddLabel(string text, Action<LabelBuilder> configure)
    {
        var builder = SchLabel.Create(text);
        configure(builder);
        _component.AddLabel(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a wire using a builder action.
    /// </summary>
    public SchComponentBuilder AddWire(Action<WireBuilder> configure)
    {
        var builder = SchWire.Create();
        configure(builder);
        _component.AddWire(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a polyline using a builder action.
    /// </summary>
    public SchComponentBuilder AddPolyline(Action<PolylineBuilder> configure)
    {
        var builder = SchPolyline.Create();
        configure(builder);
        _component.AddPolyline(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a polygon using a builder action.
    /// </summary>
    public SchComponentBuilder AddPolygon(Action<PolygonBuilder> configure)
    {
        var builder = SchPolygon.Create();
        configure(builder);
        _component.AddPolygon(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds an arc using a builder action.
    /// </summary>
    public SchComponentBuilder AddArc(Action<ArcBuilder> configure)
    {
        var builder = SchArc.Create();
        configure(builder);
        _component.AddArc(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a bezier curve using a builder action.
    /// </summary>
    public SchComponentBuilder AddBezier(Action<BezierBuilder> configure)
    {
        var builder = SchBezier.Create();
        configure(builder);
        _component.AddBezier(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds an ellipse using a builder action.
    /// </summary>
    public SchComponentBuilder AddEllipse(Action<EllipseBuilder> configure)
    {
        var builder = SchEllipse.Create();
        configure(builder);
        _component.AddEllipse(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a rounded rectangle using a builder action.
    /// </summary>
    public SchComponentBuilder AddRoundedRectangle(Action<RoundedRectangleBuilder> configure)
    {
        var builder = SchRoundedRectangle.Create();
        configure(builder);
        _component.AddRoundedRectangle(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a pie using a builder action.
    /// </summary>
    public SchComponentBuilder AddPie(Action<PieBuilder> configure)
    {
        var builder = SchPie.Create();
        configure(builder);
        _component.AddPie(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a net label using a builder action.
    /// </summary>
    public SchComponentBuilder AddNetLabel(string text, Action<NetLabelBuilder> configure)
    {
        var builder = SchNetLabel.Create(text);
        configure(builder);
        _component.AddNetLabel(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a junction using a builder action.
    /// </summary>
    public SchComponentBuilder AddJunction(Action<JunctionBuilder> configure)
    {
        var builder = SchJunction.Create();
        configure(builder);
        _component.AddJunction(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a parameter using a builder action.
    /// </summary>
    public SchComponentBuilder AddParameter(string name, Action<ParameterBuilder> configure)
    {
        var builder = SchParameter.Create(name);
        configure(builder);
        _component.AddParameter(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a text frame using a builder action.
    /// </summary>
    public SchComponentBuilder AddTextFrame(string text, Action<TextFrameBuilder> configure)
    {
        var builder = SchTextFrame.Create(text);
        configure(builder);
        _component.AddTextFrame(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds an image using a builder action.
    /// </summary>
    public SchComponentBuilder AddImage(Action<ImageBuilder> configure)
    {
        var builder = SchImage.Create();
        configure(builder);
        _component.AddImage(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a symbol reference using a builder action.
    /// </summary>
    public SchComponentBuilder AddSymbol(Action<SymbolBuilder> configure)
    {
        var builder = SchSymbol.Create();
        configure(builder);
        _component.AddSymbol(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds an elliptical arc using a builder action.
    /// </summary>
    public SchComponentBuilder AddEllipticalArc(Action<EllipticalArcBuilder> configure)
    {
        var builder = SchEllipticalArc.Create();
        configure(builder);
        _component.AddEllipticalArc(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a power object using a builder action.
    /// </summary>
    public SchComponentBuilder AddPowerObject(string netName, Action<PowerObjectBuilder> configure)
    {
        var builder = SchPowerObject.Create(netName);
        configure(builder);
        _component.AddPowerObject(builder.Build());
        return this;
    }

    /// <summary>
    /// Builds the component.
    /// </summary>
    public SchComponent Build() => _component;

    /// <summary>
    /// Implicit conversion to <see cref="SchComponent"/>.
    /// </summary>
    public static implicit operator SchComponent(SchComponentBuilder builder) => builder.Build();
}
