using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Represents a PCB footprint/component.
/// </summary>
public sealed partial class PcbComponent : IPcbComponent
{
    private readonly List<PcbPad> _pads = new();
    private readonly List<PcbTrack> _tracks = new();
    private readonly List<PcbVia> _vias = new();
    private readonly List<PcbArc> _arcs = new();
    private readonly List<PcbText> _texts = new();
    private readonly List<PcbFill> _fills = new();
    private readonly List<PcbRegion> _regions = new();
    private readonly List<PcbComponentBody> _componentBodies = new();

    // Every primitive in the order it was added (read order for a loaded footprint). Altium writes a
    // footprint's primitives in creation order, interleaving types, and its PrimitiveGuids /
    // UniqueIDPrimitiveInformation tables address them by that overall position, so the writer emits
    // this order rather than grouping by type.
    private readonly List<IPrimitive> _primitiveOrder = new();

    /// <summary>
    /// The document this component belongs to, set when it is added via
    /// <see cref="PcbDocument.AddComponent(PcbComponent)"/>. Lets <see cref="TranslateBy"/> reach the
    /// component's document-level owned primitives (in a PcbDoc, only pads live in the component's own
    /// child collections; silk/copper/courtyard/3D-body primitives live in the document's flat lists,
    /// linked back by <c>ComponentIndex</c>). Null for a standalone footprint (e.g. a PcbLib component).
    /// </summary>
    internal PcbDocument? OwnerDocument { get; set; }

    /// <summary>The footprint library this footprint was last added to, whose <c>Models</c> hold its embedded 3D models.</summary>
    internal PcbLibrary? OwnerLibrary { get; set; }

    /// <inheritdoc />
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public string? Description { get; set; }

    /// <inheritdoc />
    public Coord Height { get; set; }

    /// <summary>
    /// The component's comment, its value (such as <c>10k</c>). On a board Altium shows it as the component's comment
    /// text (the <see cref="PcbText"/> with <see cref="PcbText.IsComment"/>), so it is that text when the component has
    /// one, and the stored comment otherwise. Setting it sets that text, and the stored comment when there is no
    /// such text or the stored one is not empty.
    /// </summary>
    public string? Comment
    {
        get => OwnedText(isComment: true) is { } text ? text.Text : StoredComment;
        set
        {
            var text = OwnedText(isComment: true);
            if (text is not null) text.Text = value ?? string.Empty;
            if (text is null || !string.IsNullOrEmpty(StoredComment)) StoredComment = value;
        }
    }

    /// <summary>The <c>COMMENT</c> value the component record holds (Altium usually leaves it empty on a board).</summary>
    internal string? StoredComment { get; set; }

    /// <summary>
    /// The component's designator, such as <c>R12</c>: the text of its designator text (the <see cref="PcbText"/>
    /// with <see cref="PcbText.IsDesignator"/>) when it has one, otherwise <see cref="SourceDesignator"/>. Setting it
    /// sets both.
    /// </summary>
    public string? Designator
    {
        get => OwnedText(isComment: false) is { Text.Length: > 0 } text ? text.Text : SourceDesignator;
        set
        {
            if (OwnedText(isComment: false) is { } text) text.Text = value ?? string.Empty;
            SourceDesignator = value;
        }
    }

    // The component's own designator or comment text, among the primitives it owns.
    private PcbText? OwnedText(bool isComment)
    {
        bool Matches(PcbText t) => isComment ? t.IsComment : t.IsDesignator;
        if (_texts.Find(Matches) is { } own) return own;
        if (OwnerDocument is not { } doc) return null;
        var index = doc.IndexOfComponent(this);
        if (index < 0) return null;
        foreach (var text in doc.Texts)
            if (text is PcbText t && t.ComponentIndex == index && Matches(t)) return t;
        return null;
    }

    /// <summary>
    /// Whether the comment is displayed.
    /// </summary>
    public bool CommentOn { get; set; }

    /// <summary>
    /// Comment auto-position mode (the optional <c>COMMENTAUTOPOSITION</c> key); null when absent.
    /// </summary>
    public int? CommentAutoPosition { get; set; }

    /// <summary>
    /// Component kind (the optional <c>COMPONENTKIND</c> key); null when absent (presence is not
    /// inferable from the value — 0 occurs both present and absent).
    /// </summary>
    public int? ComponentKind { get; set; }

    /// <summary>Second component-kind enum (the optional <c>COMPONENTKINDVERSION2</c> key); null when absent.</summary>
    public int? ComponentKindVersion2 { get; set; }

    /// <summary>
    /// The effective component type: <see cref="ComponentKindVersion2"/> when present, otherwise
    /// <see cref="ComponentKind"/>, otherwise <see cref="Models.ComponentType.Standard"/>.
    /// </summary>
    public ComponentType ComponentType => (ComponentType)(ComponentKindVersion2 ?? ComponentKind ?? 0);

    /// <summary>Selection flag (transient; FALSE on disk).</summary>
    public bool Selection { get; set; }

    /// <summary>Whether the component is locked (the <c>LOCKED</c> key).</summary>
    public bool Locked { get; set; }

    /// <summary>Channel-array count (the always-present <c>COUNT</c> key).</summary>
    public int Count { get; set; }

    /// <summary>Source component-library identifier kind (optional <c>SOURCECOMPLIBIDENTIFIERKIND</c>); null when absent.</summary>
    public int? SourceCompLibIdentifierKind { get; set; }

    /// <summary>Source component-library identifier (optional <c>SOURCECOMPLIBRARYIDENTIFIER</c>); null when absent.</summary>
    public string? SourceCompLibraryIdentifier { get; set; }

    /// <summary>Component area cache in internal units squared (the trailing optional <c>AREA</c> key);
    /// null when absent. Stored as decimal so the high-precision value round-trips exactly.</summary>
    public decimal? Area { get; set; }

    /// <summary>
    /// Whether the component is enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether pin swapping is enabled. <see langword="null"/> when the source file omitted the
    /// parameter; the writer then omits it (written immediately after <c>UNIONINDEX</c>).
    /// </summary>
    public bool? EnablePinSwapping { get; set; }

    /// <summary>
    /// Whether part swapping is enabled. <see langword="null"/> when the source file omitted the
    /// parameter; the writer then omits it (written immediately after <c>ENABLEPINSWAPPING</c>).
    /// </summary>
    public bool? EnablePartSwapping { get; set; }

    /// <summary>
    /// Whether the component is flipped on layer.
    /// </summary>
    public bool FlippedOnLayer { get; set; }

    /// <summary>
    /// Footprint description.
    /// </summary>
    public string? FootprintDescription { get; set; }

    /// <summary>
    /// Footprint configurable parameters (encoded).
    /// </summary>
    public string? FootprintConfigurableParametersEncoded { get; set; }

    /// <summary>
    /// Footprint configurator name.
    /// </summary>
    public string? FootprintConfiguratorName { get; set; }

    /// <summary>
    /// FPGA display mode.
    /// </summary>
    public int FPGADisplayMode { get; set; }

    /// <summary>
    /// Group number.
    /// </summary>
    public int GroupNum { get; set; }

    /// <summary>
    /// Whether this is a BGA component.
    /// </summary>
    public bool IsBGA { get; set; }

    /// <summary>
    /// Whether this is a keepout.
    /// </summary>
    public bool IsKeepout { get; set; }

    /// <summary>
    /// Whether this is an electrical primitive.
    /// </summary>
    public bool IsElectricalPrim { get; set; }

    /// <summary>
    /// Whether this is a pre-route.
    /// </summary>
    public bool IsPreRoute { get; set; }

    /// <summary>
    /// Whether tenting is applied.
    /// </summary>
    public bool IsTenting { get; set; }

    /// <summary>
    /// Whether top side is tented.
    /// </summary>
    public bool IsTentingTop { get; set; }

    /// <summary>
    /// Whether bottom side is tented.
    /// </summary>
    public bool IsTentingBottom { get; set; }

    /// <summary>
    /// Whether this is a top-side test point.
    /// </summary>
    public bool IsTestpointTop { get; set; }

    /// <summary>
    /// Whether this is a bottom-side test point.
    /// </summary>
    public bool IsTestpointBottom { get; set; }

    /// <summary>
    /// Whether this is a top assembly test point.
    /// </summary>
    public bool IsAssyTestpointTop { get; set; }

    /// <summary>
    /// Whether this is a bottom assembly test point.
    /// </summary>
    public bool IsAssyTestpointBottom { get; set; }

    /// <summary>
    /// Item GUID (vault reference).
    /// </summary>
    public string? ItemGUID { get; set; }

    /// <summary>
    /// Item revision GUID.
    /// </summary>
    public string? ItemRevisionGUID { get; set; }

    /// <summary>
    /// Whether jumpers are visible.
    /// </summary>
    public bool JumpersVisible { get; set; } = true;

    /// <summary>
    /// The side the component is on: 1 (top layer, the default) or 32 (bottom layer). <see cref="Flip"/>
    /// moves it to the other side with everything it owns.
    /// </summary>
    public int Layer { get; set; } = 1;

    /// <summary>
    /// Whether top layer is used.
    /// </summary>
    public bool LayerUsedTop { get; set; }

    /// <summary>
    /// Whether strings are locked.
    /// </summary>
    public bool LockStrings { get; set; }

    /// <summary>
    /// Model hash.
    /// </summary>
    public string? ModelHash { get; set; }

    /// <summary>
    /// Name auto-position mode.
    /// </summary>
    public int? NameAutoPosition { get; set; }

    /// <summary>
    /// Whether the name is displayed.
    /// </summary>
    public bool NameOn { get; set; }

    /// <summary>
    /// Package-specific hash.
    /// </summary>
    public string? PackageSpecificHash { get; set; }

    /// <summary>
    /// The footprint's name, which Altium stores on a board as the component's <c>PATTERN</c>: the same as
    /// <see cref="Name"/>.
    /// </summary>
    public string? Pattern
    {
        get => Name;
        set => Name = value ?? string.Empty;
    }

    /// <summary>
    /// Whether this is part of a polygon outline.
    /// </summary>
    public bool PolygonOutline { get; set; }

    /// <summary>
    /// Power plane clearance.
    /// </summary>
    public Coord PowerPlaneClearance { get; set; }

    /// <summary>
    /// Power plane connection style.
    /// </summary>
    public int PowerPlaneConnectStyle { get; set; }

    /// <summary>
    /// Power plane relief expansion.
    /// </summary>
    public Coord PowerPlaneReliefExpansion { get; set; }

    /// <summary>
    /// Whether primitives are locked.
    /// </summary>
    public bool PrimitiveLock { get; set; }

    /// <summary>
    /// Thermal relief air gap.
    /// </summary>
    public Coord ReliefAirGap { get; set; }

    /// <summary>
    /// Thermal relief conductor width.
    /// </summary>
    public Coord ReliefConductorWidth { get; set; }

    /// <summary>
    /// Number of thermal relief entries.
    /// </summary>
    public int ReliefEntries { get; set; }

    /// <summary>
    /// Rotation angle in degrees (counter-clockwise). This is metadata describing the footprint's
    /// orientation; the owned primitives are stored in absolute coordinates, so the setter is
    /// <see langword="internal"/> (used by the reader) to prevent silently desyncing the value from the
    /// geometry. Use <see cref="RotateBy"/> / <see cref="SetRotation"/> to change orientation — they rotate
    /// the geometry and update this together.
    /// </summary>
    public double Rotation { get; internal set; }

    /// <summary>
    /// Solder mask expansion.
    /// </summary>
    public Coord SolderMaskExpansion { get; set; }

    /// <summary>
    /// Source component design item ID.
    /// </summary>
    public string? SourceCompDesignItemID { get; set; }

    /// <summary>
    /// Source component library.
    /// </summary>
    public string? SourceComponentLibrary { get; set; }

    /// <summary>
    /// Source description.
    /// </summary>
    public string? SourceDescription { get; set; }

    /// <summary>
    /// Source designator.
    /// </summary>
    public string? SourceDesignator { get; set; }

    /// <summary>
    /// Source footprint library.
    /// </summary>
    public string? SourceFootprintLibrary { get; set; }

    /// <summary>
    /// Source hierarchical path.
    /// </summary>
    public string? SourceHierarchicalPath { get; set; }

    /// <summary>
    /// Source library reference.
    /// </summary>
    public string? SourceLibReference { get; set; }

    /// <summary>
    /// Source unique ID.
    /// </summary>
    public string? SourceUniqueId { get; set; }

    /// <summary>
    /// Whether this has a teardrop.
    /// </summary>
    public bool TearDrop { get; set; }

    /// <summary>
    /// Union index for grouped primitives.
    /// </summary>
    public int UnionIndex { get; set; }

    /// <summary>
    /// Unique identifier.
    /// </summary>
    public string? UniqueId { get; set; }

    /// <summary>
    /// Whether user routed.
    /// </summary>
    public bool UserRouted { get; set; }

    /// <summary>
    /// Vault GUID.
    /// </summary>
    public string? VaultGUID { get; set; }

    /// <summary>
    /// Component X location.
    /// </summary>
    public Coord X { get; set; }

    /// <summary>
    /// Component Y location.
    /// </summary>
    public Coord Y { get; set; }

    /// <summary>
    /// Default PCB 3D model.
    /// </summary>
    public string? DefaultPCB3DModel { get; set; }

    /// <summary>
    /// Number of axes.
    /// </summary>
    public int AxisCount { get; set; }

    /// <summary>
    /// Channel offset.
    /// </summary>
    public int? ChannelOffset { get; set; }

    /// <summary>
    /// Whether this component allows global editing.
    /// </summary>
    public bool AllowGlobalEdit { get; set; }

    /// <summary>
    /// Whether this component is moveable.
    /// </summary>
    public bool Moveable { get; set; }

    /// <summary>
    /// Paste mask expansion override.
    /// </summary>
    public Coord PasteMaskExpansion { get; set; }

    /// <summary>
    /// Additional component-level OLE streams preserved for round-trip fidelity.
    /// Known streams: "UniqueIdPrimitiveInformation" (primitive ID mapping),
    /// "PrimitiveGuids" (GUID mapping for primitives).
    /// Key format: "StreamName" or "SubStorageName/StreamName" -> byte data.
    /// Empty by default for from-scratch creation (these streams are optional).
    /// </summary>
    public Dictionary<string, byte[]>? AdditionalStreams { get; set; }

    /// <summary>
    /// The footprint's <c>PrimitiveGuids</c> per-primitive object-GUID table (the editor's identity
    /// cache). Modeled as typed records instead of an opaque stream; empty for from-scratch footprints
    /// (Altium regenerates the table on demand).
    /// </summary>
    public List<PcbPrimitiveGuid> PrimitiveGuids { get; } = new();

    /// <summary>
    /// The footprint's <c>UniqueIDPrimitiveInformation</c> short-id tokens (typed records). Empty for
    /// from-scratch footprints.
    /// </summary>
    public List<PcbPrimitiveUniqueId> PrimitiveUniqueIds { get; } = new();

    /// <summary>
    /// True for a footprint read from a PcbLib. Such a footprint keeps the identity tables and parameters
    /// it was stored with; one built in code is written as Altium writes a footprint it created (a blank
    /// <c>DESCRIPTION</c>, a fresh <c>PrimitiveGuids</c> table and a short id for every pad).
    /// </summary>
    internal bool IsLoadedFromLibrary { get; set; }

    /// <summary>
    /// The footprint's storage name when it was read from a storage whose name has characters outside the
    /// ANSI code page (the library's footprint list holds only the ANSI form); null otherwise.
    /// </summary>
    internal string? StorageName { get; set; }

    /// <summary>The name of the footprint's unique-id storage when read with other casing (older libraries).</summary>
    internal string? UniqueIdStorageName { get; set; }

    /// <summary>The footprint's parameter keys in the order they were read (null for one built in code).</summary>
    internal List<string>? ParameterKeyOrder { get; set; }

    /// <summary>The primitives the footprint had when it was read (null for one built in code).</summary>
    internal HashSet<IPrimitive>? PrimitivesAsRead { get; set; }

    /// <summary>
    /// Additional parameters from the Parameters stream that are not modeled as typed properties.
    /// Preserved for round-trip fidelity.
    /// </summary>
    public Dictionary<string, string>? AdditionalParameters { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<IPcbPad> Pads => _pads;

    CoordPoint IPcbComponent.Location => new(X, Y);

    // "\SHEETSYM\COMPONEN": Altium's ids of the sheet symbols from the top sheet down, then of the component. A repeated sheet
    // symbol has the channel's number before its id.
    IReadOnlyList<string> IPcbComponent.SchematicPath => SourceUniqueId?.Split('\\', StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <inheritdoc />
    public IReadOnlyList<IPcbTrack> Tracks => _tracks;

    /// <inheritdoc />
    public IReadOnlyList<IPcbVia> Vias => _vias;

    /// <inheritdoc />
    public IReadOnlyList<IPcbArc> Arcs => _arcs;

    /// <inheritdoc />
    public IReadOnlyList<IPcbText> Texts => _texts;

    /// <inheritdoc />
    public IReadOnlyList<IPcbFill> Fills => _fills;

    /// <inheritdoc />
    public IReadOnlyList<IPcbRegion> Regions => _regions;

    /// <inheritdoc />
    public IReadOnlyList<IPcbComponentBody> ComponentBodies => _componentBodies;

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            var bounds = CoordRect.Empty;
            foreach (var pad in _pads) bounds = bounds.Union(pad.Bounds);
            foreach (var track in _tracks) bounds = bounds.Union(track.Bounds);
            foreach (var via in _vias) bounds = bounds.Union(via.Bounds);
            foreach (var arc in _arcs) bounds = bounds.Union(arc.Bounds);
            foreach (var text in _texts) bounds = bounds.Union(text.Bounds);
            foreach (var fill in _fills) bounds = bounds.Union(fill.Bounds);
            foreach (var region in _regions) bounds = bounds.Union(region.Bounds);
            foreach (var body in _componentBodies) bounds = bounds.Union(body.Bounds);
            return bounds;
        }
    }

    /// <summary>
    /// Adds a pad to the component.
    /// </summary>
    public void AddPad(PcbPad pad) => AddOrdered(_pads, pad);

    /// <summary>
    /// Adds a track to the component.
    /// </summary>
    public void AddTrack(PcbTrack track) => AddOrdered(_tracks, track);

    /// <summary>
    /// Adds a via to the component.
    /// </summary>
    public void AddVia(PcbVia via) => AddOrdered(_vias, via);

    /// <summary>
    /// Adds an arc to the component.
    /// </summary>
    public void AddArc(PcbArc arc) => AddOrdered(_arcs, arc);

    /// <summary>
    /// Adds text to the component.
    /// </summary>
    public void AddText(PcbText text) => AddOrdered(_texts, text);

    /// <summary>
    /// Adds a fill to the component.
    /// </summary>
    public void AddFill(PcbFill fill) => AddOrdered(_fills, fill);

    /// <summary>
    /// Adds a region to the component.
    /// </summary>
    public void AddRegion(PcbRegion region) => AddOrdered(_regions, region);

    /// <summary>
    /// Adds a component body to the component.
    /// </summary>
    public void AddComponentBody(PcbComponentBody body) => AddOrdered(_componentBodies, body);

    /// <summary>
    /// Adds a custom-shape pad: a pad whose copper is <paramref name="shape"/>, as Altium stores one. The pad
    /// becomes the 1 x 1 mil round pad Altium keeps at a custom pad's anchor (its location, which should lie
    /// inside the shape), and the shape is linked to it by <see cref="PcbRegion.CustomShapeOf"/>, from which the
    /// region's <c>PADINDEX</c> is written. Altium makes the pad's solder mask and paste from the shape with the
    /// pad's own expansions, so no mask or paste regions are needed. Either primitive may already be in the
    /// footprint; any that is not is added, the pad first.
    /// </summary>
    /// <param name="pad">The pad: its designator, location, layer, net and mask and paste expansions.</param>
    /// <param name="shape">The copper outline: a copper region on the pad's layer (for a multi-layer pad, on any signal layer).</param>
    /// <exception cref="ArgumentException">The shape is not a copper region on a layer the pad has copper on.</exception>
    public void AddCustomPad(PcbPad pad, PcbRegion shape)
    {
        ArgumentNullException.ThrowIfNull(pad);
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.Kind != 0 || shape.IsKeepout || shape.IsBoardCutout == true)
            throw new ArgumentException("A custom pad's shape must be a copper region (Kind 0, not a keepout or cutout).", nameof(shape));
        bool onPadLayer = pad.Layer == MultiLayer ? shape.Layer is >= TopLayer and <= BottomLayer : shape.Layer == pad.Layer;
        if (!onPadLayer)
            throw new ArgumentException($"A custom pad's shape must be on the pad's copper layer: the pad is on layer {pad.Layer}, the shape on layer {shape.Layer}.", nameof(shape));
        if (shape.CustomShapeOf is { } other && !ReferenceEquals(other, pad))
            throw new ArgumentException("The region is already the shape of another pad.", nameof(shape));

        var anchor = new CoordPoint(Coord.FromMils(1), Coord.FromMils(1));
        pad.SizeTop = pad.SizeMiddle = pad.SizeBottom = anchor;
        pad.ShapeTop = pad.ShapeMiddle = pad.ShapeBottom = PadShape.Round;
        shape.IsShapeBased = true;

        if (!_pads.Contains(pad)) AddPad(pad);
        if (!_regions.Contains(shape)) AddRegion(shape);
        shape.CustomShapeOf = pad;
        shape.PadIndex = _primitiveOrder.IndexOf(pad) + 1;
    }

    /// <summary>The regions that are the copper shape of <paramref name="pad"/> (empty for an ordinary pad).</summary>
    public IReadOnlyList<PcbRegion> GetCustomPadShapes(PcbPad pad)
    {
        ArgumentNullException.ThrowIfNull(pad);
        return _regions.Where(r => ReferenceEquals(r.CustomShapeOf, pad)).ToList();
    }

    private const int TopLayer = 1, BottomLayer = 32, MultiLayer = 74;

    /// <summary>
    /// The component's own primitives in the order they were added (for a loaded footprint, the order
    /// Altium stored them). The writer emits footprint primitives in this order.
    /// </summary>
    internal IReadOnlyList<IPrimitive> PrimitivesInOrder => _primitiveOrder;

    private void AddOrdered<T>(List<T> list, T primitive) where T : IPrimitive
    {
        list.Add(primitive);
        _primitiveOrder.Add(primitive);
    }

    private bool RemoveOrdered<T>(List<T> list, T primitive) where T : class, IPrimitive
    {
        if (!list.Remove(primitive)) return false;
        var i = _primitiveOrder.FindIndex(x => ReferenceEquals(x, primitive));
        if (i >= 0) _primitiveOrder.RemoveAt(i);
        return true;
    }

    // Explicit interface implementations for IPcbComponent
    void IPcbComponent.AddPad(IPcbPad pad)
    {
        if (pad is not PcbPad p) throw new ArgumentException($"Expected {nameof(PcbPad)}", nameof(pad));
        AddOrdered(_pads, p);
    }

    bool IPcbComponent.RemovePad(IPcbPad pad)
    {
        if (pad is not PcbPad p || !RemoveOrdered(_pads, p)) return false;
        // A region that shaped the removed pad stays as plain copper.
        foreach (var region in _regions.Where(r => ReferenceEquals(r.CustomShapeOf, p)))
        {
            region.CustomShapeOf = null;
            region.PadIndex = null;
        }

        return true;
    }

    void IPcbComponent.AddTrack(IPcbTrack track)
    {
        if (track is not PcbTrack t) throw new ArgumentException($"Expected {nameof(PcbTrack)}", nameof(track));
        AddOrdered(_tracks, t);
    }

    bool IPcbComponent.RemoveTrack(IPcbTrack track) => track is PcbTrack t && RemoveOrdered(_tracks, t);

    void IPcbComponent.AddVia(IPcbVia via)
    {
        if (via is not PcbVia v) throw new ArgumentException($"Expected {nameof(PcbVia)}", nameof(via));
        AddOrdered(_vias, v);
    }

    bool IPcbComponent.RemoveVia(IPcbVia via) => via is PcbVia v && RemoveOrdered(_vias, v);

    void IPcbComponent.AddArc(IPcbArc arc)
    {
        if (arc is not PcbArc a) throw new ArgumentException($"Expected {nameof(PcbArc)}", nameof(arc));
        AddOrdered(_arcs, a);
    }

    bool IPcbComponent.RemoveArc(IPcbArc arc) => arc is PcbArc a && RemoveOrdered(_arcs, a);

    void IPcbComponent.AddText(IPcbText text)
    {
        if (text is not PcbText t) throw new ArgumentException($"Expected {nameof(PcbText)}", nameof(text));
        AddOrdered(_texts, t);
    }

    bool IPcbComponent.RemoveText(IPcbText text) => text is PcbText t && RemoveOrdered(_texts, t);

    void IPcbComponent.AddRegion(IPcbRegion region)
    {
        if (region is not PcbRegion r) throw new ArgumentException($"Expected {nameof(PcbRegion)}", nameof(region));
        AddOrdered(_regions, r);
    }

    bool IPcbComponent.RemoveRegion(IPcbRegion region) => region is PcbRegion r && RemoveOrdered(_regions, r);

    /// <summary>
    /// Every primitive this component owns, as a single de-duplicated sequence: pads, tracks, vias, arcs,
    /// text, fills, courtyard regions and 3D bodies — the typed primitives plus the shape-based
    /// regions/bodies (where modern boards keep footprint courtyards and 3D bodies).
    /// </summary>
    /// <remarks>
    /// This is a <em>computed view</em>, not stored state: it gathers the component's own child
    /// collections together with the document-level primitives linked back to it by <c>ComponentIndex</c>.
    /// A loaded PcbDoc keeps everything but pads in the document's flat lists, so this is the only complete
    /// way to enumerate a placed footprint's geometry — e.g.
    /// <c>component.Children.OfType&lt;PcbComponentBody&gt;()</c> for its 3D bodies, or
    /// <c>CoordRect.Union(component.Children.Select(c =&gt; c.Bounds))</c> for its true extent. Re-evaluated
    /// on each enumeration, so it always reflects the current document. Each primitive appears once, even
    /// when it is present in both the child collection and the document's flat list (component pads).
    /// </remarks>
    public IEnumerable<IPrimitive> Children
    {
        get
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var pad in _pads) if (seen.Add(pad)) yield return pad;
            foreach (var track in _tracks) if (seen.Add(track)) yield return track;
            foreach (var via in _vias) if (seen.Add(via)) yield return via;
            foreach (var arc in _arcs) if (seen.Add(arc)) yield return arc;
            foreach (var text in _texts) if (seen.Add(text)) yield return text;
            foreach (var fill in _fills) if (seen.Add(fill)) yield return fill;
            foreach (var region in _regions) if (seen.Add(region)) yield return region;
            foreach (var body in _componentBodies) if (seen.Add(body)) yield return body;

            if (OwnerDocument is { } doc)
            {
                var index = doc.IndexOfComponent(this);
                if (index >= 0)
                    foreach (var primitive in doc.EnumerateOwnedPrimitives(index, seen))
                        yield return primitive;
            }
        }
    }

    /// <summary>
    /// Once a footprint's primitives have joined a board (which then holds them, with this part's
    /// <c>ComponentIndex</c>), keeps only the pads in the part's own lists, as a part read from a board has.
    /// </summary>
    internal void KeepOnlyPadsOwned()
    {
        _tracks.Clear(); _vias.Clear(); _arcs.Clear(); _texts.Clear();
        _fills.Clear(); _regions.Clear(); _componentBodies.Clear();
    }

    /// <summary>
    /// Moves the whole footprint by the given offset: shifts the component reference point
    /// (<see cref="X"/>/<see cref="Y"/>) and every primitive in <see cref="Children"/> — pads, tracks,
    /// vias, arcs, text, fills, courtyard regions and 3D bodies — so the footprint stays internally
    /// consistent. Net and component assignments are preserved.
    /// </summary>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    public void TranslateBy(Coord dx, Coord dy)
    {
        X += dx;
        Y += dy;
        // Children is the single, de-duplicated owned set; translating it keeps the move and the view in
        // lock-step (anything Children exposes, the move shifts). Children doesn't surface Translate on
        // IPrimitive, so dispatch per concrete type.
        foreach (var primitive in Children)
            ApplyTranslate(primitive, dx, dy);
    }

    /// <summary>
    /// Moves the whole footprint so its reference point (<see cref="X"/>/<see cref="Y"/>) sits at
    /// <paramref name="origin"/>, shifting every owned primitive by the same offset. See
    /// <see cref="TranslateBy"/>.
    /// </summary>
    /// <param name="origin">The new component reference point.</param>
    public void MoveTo(CoordPoint origin) => TranslateBy(origin.X - X, origin.Y - Y);

    /// <summary>
    /// Rotates the whole footprint counter-clockwise by <paramref name="degrees"/> about
    /// <paramref name="center"/> (the component reference point <see cref="X"/>/<see cref="Y"/> by default):
    /// turns every primitive in <see cref="Children"/> — positions <em>and</em> per-primitive orientation
    /// (pad/text/fill spin, arc angles, 3D-model 2D/Z rotation) — and updates <see cref="Rotation"/>, so the
    /// geometry and the metadata stay consistent. Net and component assignments are preserved.
    /// </summary>
    /// <param name="degrees">The rotation angle in degrees (counter-clockwise).</param>
    /// <param name="center">The pivot to rotate about; defaults to the component reference point.</param>
    public void RotateBy(double degrees, CoordPoint? center = null)
    {
        var pivot = center ?? new CoordPoint(X, Y);
        foreach (var primitive in Children)
            ApplyRotate(primitive, degrees, pivot);

        // Rotate the reference point about the pivot too (a no-op for the default pivot = (X, Y)).
        var origin = new CoordPoint(X, Y).RotateAround(pivot, degrees);
        X = origin.X;
        Y = origin.Y;
        Rotation = PcbRotation.Normalize360(Rotation + degrees);
    }

    /// <summary>
    /// A deep copy of this footprint and everything it holds — pads, silkscreen, regions, 3D bodies — as
    /// new objects, so one library footprint can be placed many times or changed without touching the
    /// library. The copy carries the embedded 3D models its bodies show: adding it to a library
    /// (<see cref="PcbLibrary.Add"/>) or placing it (<see cref="PcbDocument.PlaceFootprint"/>) brings them along.
    /// </summary>
    /// <exception cref="InvalidOperationException">The component is placed on a board; copy the library
    /// footprint it came from instead.</exception>
    public PcbComponent Copy()
    {
        if (OwnerDocument is not null)
            throw new InvalidOperationException("A component placed on a board cannot be copied; copy the library footprint instead.");

        // Written to a library of its own and read back: every primitive comes back as a new object with
        // all it holds, as a library round-trip keeps it.
        var owner = OwnerLibrary;
        var scratch = new PcbLibrary();
        try
        {
            scratch.Add(this);   // brings the models this footprint's bodies show from its own library
        }
        finally
        {
            OwnerLibrary = owner;
        }
        using var stream = new MemoryStream();
        new Serialization.Writers.PcbLibWriter().Write(scratch, stream);
        stream.Position = 0;
        var copy = (PcbComponent)new Serialization.Readers.PcbLibReader().Read(stream).Components[0];
        return copy;   // its OwnerLibrary is the library just read, which holds the models
    }

    /// <summary>
    /// Turns the component over to the other side of the board, as Altium Designer's flip does: every
    /// primitive it owns is mirrored left-right about the reference point (<see cref="X"/>/<see cref="Y"/>)
    /// and moved to the opposite layer — top and bottom copper, overlay, paste and solder mask, and each
    /// mechanical layer to its pair's other layer (from the board's or library's
    /// <c>MechanicalLayers</c>, or <paramref name="mechanicalLayers"/>). Text reads mirrored, 3D bodies are
    /// projected from the other side, <see cref="Layer"/> changes between 1 and 32, and
    /// <see cref="Rotation"/> becomes 180° minus itself, as Altium stores a part on the bottom.
    /// </summary>
    /// <param name="mechanicalLayers">The mechanical layer pairs to swap between; defaults to the owner's.</param>
    public void Flip(PcbMechanicalLayers? mechanicalLayers = null)
    {
        var mechanical = mechanicalLayers ?? OwnerDocument?.MechanicalLayers ?? OwnerLibrary?.MechanicalLayers;
        int Opposite(int layer) => PcbComponentFlip.OppositeLayer(layer, mechanical);
        var axis = X;
        foreach (var primitive in Children.ToList())
        {
            switch (primitive)
            {
                case PcbPad pad: pad.MirrorX(axis); pad.Layer = Opposite(pad.Layer); break;
                case PcbVia via:
                    via.MirrorX(axis);
                    (via.StartLayer, via.EndLayer) = (Opposite(via.EndLayer), Opposite(via.StartLayer));
                    break;
                case PcbTrack track: track.MirrorX(axis); track.Layer = Opposite(track.Layer); break;
                case PcbArc arc: arc.MirrorX(axis); arc.Layer = Opposite(arc.Layer); break;
                case PcbText text: text.MirrorX(axis); text.Layer = Opposite(text.Layer); break;
                case PcbFill fill: fill.MirrorX(axis); fill.Layer = Opposite(fill.Layer); break;
                case PcbRegion region: region.MirrorX(axis); region.Layer = Opposite(region.Layer); break;
                case PcbComponentBody body: body.MirrorX(axis); body.Layer = Opposite(body.Layer); break;
                case PcbShapeBasedRegion shape: shape.MirrorX(axis); shape.SetLayer(Opposite(shape.NamedLayer)); break;
            }
        }
        Layer = Layer == 32 ? 1 : 32;
        Rotation = PcbRotation.Normalize360(180 - Rotation);
    }

    /// <summary>
    /// Sets the footprint's absolute orientation to <paramref name="degrees"/> by rotating it about the
    /// reference point by the delta from its current <see cref="Rotation"/>. See <see cref="RotateBy"/>.
    /// </summary>
    /// <param name="degrees">The target rotation in degrees (counter-clockwise).</param>
    public void SetRotation(double degrees) => RotateBy(degrees - Rotation);

    private static void ApplyTranslate(IPrimitive primitive, Coord dx, Coord dy)
    {
        switch (primitive)
        {
            case PcbPad pad: pad.Translate(dx, dy); break;
            case PcbVia via: via.Translate(dx, dy); break;
            case PcbTrack track: track.Translate(dx, dy); break;
            case PcbArc arc: arc.Translate(dx, dy); break;
            case PcbText text: text.Translate(dx, dy); break;
            case PcbFill fill: fill.Translate(dx, dy); break;
            // propagateTwin:false — the twin is moved on its own below (it is an owned primitive too).
            case PcbRegion region: region.Translate(dx, dy, propagateTwin: false); break;
            case PcbComponentBody body: body.Translate(dx, dy, propagateTwin: false); break;
            case PcbShapeBasedRegion shape: shape.Translate(dx, dy); break;
        }
    }

    private static void ApplyRotate(IPrimitive primitive, double degrees, CoordPoint pivot)
    {
        switch (primitive)
        {
            case PcbPad pad: pad.Rotate(degrees, pivot); break;
            case PcbVia via: via.Rotate(degrees, pivot); break;
            case PcbTrack track: track.Rotate(degrees, pivot); break;
            case PcbArc arc: arc.Rotate(degrees, pivot); break;
            case PcbText text: text.Rotate(degrees, pivot); break;
            case PcbFill fill: fill.Rotate(degrees, pivot); break;
            // propagateTwin:false — the twin is rotated on its own below (it is an owned primitive too).
            case PcbRegion region: region.Rotate(degrees, pivot, propagateTwin: false); break;
            case PcbComponentBody body: body.Rotate(degrees, pivot, propagateTwin: false); break;
            case PcbShapeBasedRegion shape: shape.Rotate(degrees, pivot); break;
        }
    }

    /// <summary>
    /// Creates a fluent builder for a new component.
    /// </summary>
    public static ComponentBuilder Create(string name) => new(name);
}

/// <summary>
/// Fluent builder for creating PCB components.
/// </summary>
public sealed class ComponentBuilder
{
    private readonly PcbComponent _component = new();

    internal ComponentBuilder(string name)
    {
        _component.Name = name;
    }

    /// <summary>
    /// Sets the component description.
    /// </summary>
    public ComponentBuilder WithDescription(string description)
    {
        _component.Description = description;
        return this;
    }

    /// <summary>
    /// Sets the component height.
    /// </summary>
    public ComponentBuilder WithHeight(Coord height)
    {
        _component.Height = height;
        return this;
    }

    /// <summary>
    /// Adds a pad to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddPad(Action<PadBuilder> configure)
    {
        var builder = PcbPad.Create();
        configure(builder);
        _component.AddPad(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a pad to the component.
    /// </summary>
    public ComponentBuilder AddPad(PcbPad pad)
    {
        _component.AddPad(pad);
        return this;
    }

    /// <summary>
    /// Adds a track to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddTrack(Action<TrackBuilder> configure)
    {
        var builder = PcbTrack.Create();
        configure(builder);
        _component.AddTrack(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a track to the component.
    /// </summary>
    public ComponentBuilder AddTrack(PcbTrack track)
    {
        _component.AddTrack(track);
        return this;
    }

    /// <summary>
    /// Adds a via to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddVia(Action<ViaBuilder> configure)
    {
        var builder = PcbVia.Create();
        configure(builder);
        _component.AddVia(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds an arc to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddArc(Action<ArcBuilder> configure)
    {
        var builder = PcbArc.Create();
        configure(builder);
        _component.AddArc(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds text to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddText(string text, Action<TextBuilder> configure)
    {
        var builder = PcbText.Create(text);
        configure(builder);
        _component.AddText(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a fill to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddFill(Action<FillBuilder> configure)
    {
        var builder = PcbFill.Create();
        configure(builder);
        _component.AddFill(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a region to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddRegion(Action<RegionBuilder> configure)
    {
        var builder = PcbRegion.Create();
        configure(builder);
        _component.AddRegion(builder.Build());
        return this;
    }

    /// <summary>
    /// Adds a component body to the component using a builder action.
    /// </summary>
    public ComponentBuilder AddComponentBody(Action<ComponentBodyBuilder> configure)
    {
        var builder = PcbComponentBody.Create();
        configure(builder);
        _component.AddComponentBody(builder.Build());
        return this;
    }

    /// <summary>
    /// Builds the component.
    /// </summary>
    public PcbComponent Build() => _component;

    /// <summary>
    /// Implicit conversion to PcbComponent.
    /// </summary>
    public static implicit operator PcbComponent(ComponentBuilder builder) => builder.Build();
}
