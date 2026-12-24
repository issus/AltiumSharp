using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// Implementation of a PCB document (.PcbDoc file).
/// Contains flat lists of primitives organized by type.
/// </summary>
public sealed partial class PcbDocument : IPcbDocument
{
    /// <summary>
    /// Diagnostics collected during file reading (warnings about skipped records, parse errors, etc.).
    /// </summary>
    public IReadOnlyList<AltiumDiagnostic> Diagnostics { get; internal set; } = Array.Empty<AltiumDiagnostic>();

    private readonly List<PcbComponent> _components = new();
    private readonly List<PcbPad> _pads = new();
    private readonly List<PcbVia> _vias = new();
    private readonly List<PcbTrack> _tracks = new();
    private readonly List<PcbArc> _arcs = new();
    private readonly List<PcbText> _texts = new();
    private readonly List<PcbFill> _fills = new();
    private readonly List<PcbRegion> _regions = new();
    private readonly List<PcbComponentBody> _componentBodies = new();
    private readonly List<PcbPolygon> _polygons = new();
    private readonly List<PcbNet> _nets = new();
    private readonly List<PcbEmbeddedBoard> _embeddedBoards = new();
    private readonly List<PcbRule> _rules = new();
    private readonly List<PcbObjectClass> _classes = new();
    private readonly List<PcbDifferentialPair> _differentialPairs = new();
    private readonly List<PcbRoom> _rooms = new();

    /// <inheritdoc />
    public IReadOnlyList<IPcbComponent> Components => _components;

    /// <inheritdoc />
    public IReadOnlyList<IPcbPad> Pads => _pads;

    /// <inheritdoc />
    public IReadOnlyList<IPcbVia> Vias => _vias;

    /// <inheritdoc />
    public IReadOnlyList<IPcbTrack> Tracks => _tracks;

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

    /// <summary>
    /// All polygons (copper pours) in this document.
    /// </summary>
    public IReadOnlyList<PcbPolygon> Polygons => _polygons;

    /// <summary>
    /// All nets in this document.
    /// </summary>
    public IReadOnlyList<PcbNet> Nets => _nets;

    /// <summary>
    /// All embedded boards in this document.
    /// </summary>
    public IReadOnlyList<PcbEmbeddedBoard> EmbeddedBoards => _embeddedBoards;

    /// <summary>
    /// The file path this document was loaded from, when opened from a path (null for stream/in-memory
    /// documents). Lets relative references — such as a panel's embedded sub-board paths — be resolved
    /// against the document's own directory.
    /// </summary>
    public string? SourcePath { get; set; }

    /// <summary>
    /// All design rules in this document.
    /// </summary>
    public IReadOnlyList<PcbRule> Rules => _rules;

    /// <summary>
    /// All object classes in this document.
    /// </summary>
    public IReadOnlyList<PcbObjectClass> Classes => _classes;

    private readonly List<PcbSignalClass> _signalClasses = new();
    /// <summary>The document's xSignal / net classes (SignalClasses storage).</summary>
    public IReadOnlyList<PcbSignalClass> SignalClasses => _signalClasses;
    /// <summary>Adds a signal class.</summary>
    public void AddSignalClass(PcbSignalClass signalClass) => _signalClasses.Add(signalClass);

    private readonly List<PcbSmartUnion> _smartUnions = new();
    /// <summary>The document's union groupings (SmartUnions storage).</summary>
    public IReadOnlyList<PcbSmartUnion> SmartUnions => _smartUnions;
    /// <summary>Adds a smart union.</summary>
    public void AddSmartUnion(PcbSmartUnion union) => _smartUnions.Add(union);

    private readonly List<PcbUnionName> _unionNames = new();
    /// <summary>Named unions (UnionNames storage), keyed by union index.</summary>
    public IReadOnlyList<PcbUnionName> UnionNames => _unionNames;
    /// <summary>Adds a union name.</summary>
    public void AddUnionName(PcbUnionName name) => _unionNames.Add(name);

    private readonly List<PcbRegion> _boardRegions = new();
    /// <summary>Board-shape regions (BoardRegions storage) — same record format as ordinary regions.</summary>
    public IReadOnlyList<PcbRegion> BoardRegions => _boardRegions;
    /// <summary>Adds a board region.</summary>
    public void AddBoardRegion(PcbRegion region) => _boardRegions.Add(region);

    /// <summary>The document-level <c>PrimitiveGuids</c> object-GUID cache (typed records).</summary>
    public List<PcbPrimitiveGuid> PrimitiveGuids { get; } = new();

    /// <summary>Shape-based regions (ShapeBasedRegions6) — regions with arc-capable extended vertices.</summary>
    public List<PcbShapeBasedRegion> ShapeBasedRegions { get; } = new();

    /// <summary>
    /// Whether <see cref="ShapeBasedRegions"/> holds one twin per region, in region order, as every file Altium
    /// writes does: then a region added in code gets its twin when the board is saved. False for a file read
    /// with the two lists out of step, which is written back as it was.
    /// </summary>
    internal bool RegionTwinsAligned { get; set; } = true;

    /// <summary>Shape-based component bodies (ShapeBasedComponentBodies6) — same extended-vertex format.</summary>
    public List<PcbShapeBasedRegion> ShapeBasedComponentBodies { get; } = new();

    /// <summary>
    /// Whether <see cref="ShapeBasedComponentBodies"/> holds only the second copies of <see cref="ComponentBodies"/>,
    /// in their order: then a body added in code gets its copy when the board is saved. False for a file read with
    /// copies that match no body, which are written back as they were.
    /// </summary>
    internal bool BodyTwinsAligned { get; set; } = true;

    /// <summary>
    /// Whether the storages that name objects by index (see <see cref="Serialization.PcbStoredIndexes"/>) described
    /// the board when it was read; when not, the DRC markers, which cannot be matched to their objects, are left out.
    /// </summary>
    internal bool StoredIndexesUpToDate { get; set; } = true;

    /// <summary>The drill table kept in <see cref="AdditionalStreams"/>, tied to the pads and vias it lists; null when there is none.</summary>
    internal Serialization.PcbStoredIndexes.DrillTable? DrillTable { get; set; }

    /// <summary>The DRC marker storages kept in <see cref="AdditionalStreams"/>, by name, tied to their objects.</summary>
    internal Dictionary<string, Serialization.PcbStoredIndexes.MarkerStream> MarkerStreams { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The objects each DRC marker or waiver in <see cref="NamedParameterStorages"/> names.</summary>
    internal Dictionary<PcbParameterRecord, List<(string Key, object Target)>> MarkerRecords { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Per-component user parameter groups (PrimitiveParameters), as typed param records.</summary>
    public List<PcbParameterRecord> PrimitiveParameters { get; } = new();
    /// <summary>The PrimitiveParameters storage header: the number of parameter groups.</summary>
    internal int PrimitiveParametersHeader { get; set; }

    /// <summary>Per-primitive solder/paste-mask expansion overrides (ExtendedPrimitiveInformation).</summary>
    public List<PcbExtendedPrimitiveInfo> ExtendedPrimitiveInfo { get; } = new();

    /// <summary>
    /// Editor/DRC parameter-block storages (Design Rule Checker Options6, Advanced Placer Options6,
    /// Pin Swap Options6, SimbeorCacheSection, TMatchedNetLengthsViolation, CustomShapes,
    /// WaivedViolations, PinPairsSection), modeled as typed parameter records.
    /// </summary>
    public List<PcbNamedParameterStorage> NamedParameterStorages { get; } = new();

    /// <summary>The document-level <c>UniqueIDPrimitiveInformation</c> short-id tokens (typed records).</summary>
    public List<PcbPrimitiveUniqueId> PrimitiveUniqueIds { get; } = new();

    /// <summary>The root <c>FileVersionInfo</c> version-message cache, modeled as a typed record.</summary>
    public PcbFileVersionInfo FileVersionInfo { get; set; } = new();

    /// <summary>The root <c>LayerKindMapping</c> (typed; null when the source had none).</summary>
    public PcbLayerKindMapping? LayerKindMapping { get; set; }

    /// <summary>The root <c>PadViaLibrary</c> identity (typed; null when absent).</summary>
    public PcbPadViaLibrary? PadViaLibrary { get; set; }

    /// <summary>The root <c>PadViaLibraryCache</c> (param block + opaque binary template cache).</summary>
    public PcbPadViaLibrary? PadViaLibraryCache { get; set; }

    /// <summary>
    /// All differential pairs in this document.
    /// </summary>
    public IReadOnlyList<PcbDifferentialPair> DifferentialPairs => _differentialPairs;

    /// <summary>
    /// All rooms in this document.
    /// </summary>
    public IReadOnlyList<PcbRoom> Rooms => _rooms;

    /// <summary>
    /// Board-level parameters from the Board6 storage.
    /// Contains layer stacks, board outline, and other board metadata.
    /// When null, Board6 is not written (optional for basic documents).
    /// </summary>
    public Dictionary<string, string>? BoardParameters { get; set; }

    /// <summary>
    /// The physical board outline as a closed polygon of world-space points, parsed from the
    /// Board6 parameter block (arc edges are tessellated). Empty when no outline is defined. It is read
    /// afresh on each call, so it follows <see cref="SetBoardOutline(IEnumerable{CoordPoint})"/> and edits
    /// to <see cref="BoardParameters"/>.
    /// </summary>
    public IReadOnlyList<CoordPoint> GetBoardOutline()
        => PcbBoardOutline.Parse(BoardParameters);

    /// <summary>
    /// Sets the board outline to the polygon through <paramref name="corners"/>, with straight edges.
    /// The outline is written to both <see cref="BoardParameters"/> and <see cref="BoardParametersOrdered"/>,
    /// and the board's layer-stack region (its only <see cref="BoardRegions"/> entry, when it has one)
    /// takes the same shape.
    /// </summary>
    /// <exception cref="ArgumentException">Fewer than three corners.</exception>
    public void SetBoardOutline(IEnumerable<CoordPoint> corners)
    {
        ArgumentNullException.ThrowIfNull(corners);
        var points = corners.ToList();
        if (points.Count >= 2 && points[0] == points[^1])
            points.RemoveAt(points.Count - 1);
        if (points.Count < 3)
            throw new ArgumentException("A board outline needs at least three corners.", nameof(corners));
        WriteBoardOutline(points.Select(p => PcbBoardOutline.Edge.Line(p)).ToList());
    }

    /// <summary>
    /// The board's origin: the point Altium's status bar, reports and output files measure from. Coordinates in this
    /// model are absolute, so a place Altium shows at (10, 5) is here at the origin plus (10, 5).
    /// </summary>
    public CoordPoint Origin
    {
        get
        {
            Coord Read(string key) => (BoardParametersOrdered?.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value
                ?? BoardParameters?.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value) is { } text && Coord.TryParse(text, out var value) ? value : Coord.Zero;
            return new CoordPoint(Read("ORIGINX"), Read("ORIGINY"));
        }
    }

    /// <summary>
    /// The document's UniqueID, stored in its board record (<c>UNIQUEID</c>): eight letters, fresh for a blank board
    /// and as read for one read. A project lists it as the document's <c>DocumentUniqueId</c>
    /// (see <see cref="Models.Project.AltiumProject.AddDocument(string, string?)"/>). Null when the board record has none.
    /// </summary>
    public string? UniqueId
    {
        get => BoardParametersOrdered?.FirstOrDefault(kv => kv.Key.Equals("UNIQUEID", StringComparison.OrdinalIgnoreCase)).Value
            ?? (BoardParameters is { } parameters && parameters.TryGetValue("UNIQUEID", out var id) ? id : null);
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            BoardParameters ??= new Dictionary<string, string>();
            BoardParameters["UNIQUEID"] = value;
            if (BoardParametersOrdered is { } ordered)
            {
                var at = ordered.FindIndex(kv => kv.Key.Equals("UNIQUEID", StringComparison.OrdinalIgnoreCase));
                if (at >= 0) ordered[at] = new KeyValuePair<string, string>(ordered[at].Key, value);
                else ordered.Add(new KeyValuePair<string, string>("UNIQUEID", value));
            }
        }
    }

    /// <summary>
    /// Sets the board outline to <paramref name="rectangle"/>, its corners rounded to
    /// <paramref name="cornerRadius"/> (arc edges, as Altium draws a rounded board). See
    /// <see cref="SetBoardOutline(IEnumerable{CoordPoint})"/> for what is updated.
    /// </summary>
    /// <exception cref="ArgumentException">An empty rectangle, or a radius over half its shorter side.</exception>
    public void SetBoardOutline(CoordRect rectangle, Coord cornerRadius = default)
    {
        if (rectangle.Width <= Coord.Zero || rectangle.Height <= Coord.Zero)
            throw new ArgumentException("The board rectangle is empty.", nameof(rectangle));
        if (cornerRadius < Coord.Zero || cornerRadius.ToRaw() * 2L > Math.Min(rectangle.Width.ToRaw(), rectangle.Height.ToRaw()))
            throw new ArgumentException("The corner radius must be between zero and half the shorter side.", nameof(cornerRadius));
        WriteBoardOutline(PcbBoardOutline.RoundedRectangle(rectangle, cornerRadius));
    }

    /// <summary>
    /// Sets the board outline to <paramref name="edges"/>, straight or arcs (see <see cref="PcbOutlineEdge"/>), as
    /// Altium draws a board shape. See <see cref="SetBoardOutline(IEnumerable{CoordPoint})"/> for what is updated.
    /// </summary>
    /// <example><code>
    /// board.SetBoardOutline(new[]
    /// {
    ///     PcbOutlineEdge.Line(Mm(0, 0)), PcbOutlineEdge.Line(Mm(40, 0)),
    ///     PcbOutlineEdge.Arc(Mm(40, 20), center: Mm(30, 20)),        // a half-round end, anticlockwise to (20, 20)
    ///     PcbOutlineEdge.Line(Mm(20, 20)), PcbOutlineEdge.Line(Mm(0, 20)),
    /// });
    /// </code></example>
    /// <exception cref="ArgumentException">Fewer than three corners (two with an arc), or an arc whose ends are not the
    /// same distance from its centre.</exception>
    public void SetBoardOutline(IEnumerable<PcbOutlineEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        WriteBoardOutline(PcbOutlineEdges.ToAltium(edges.ToList()));
    }

    /// <summary>
    /// The board outline's edges as stored, with its arcs (<see cref="GetBoardOutline"/> gives it as points). Empty
    /// when no outline is defined.
    /// </summary>
    public IReadOnlyList<PcbOutlineEdge> GetBoardOutlineEdges() => PcbBoardOutline.ParseEdges(BoardParameters);

    private void WriteBoardOutline(IReadOnlyList<PcbBoardOutline.Edge> edges)
    {
        var entries = PcbBoardOutline.ToParameters(edges);

        BoardParameters ??= new Dictionary<string, string>();
        foreach (var key in BoardParameters.Keys.Where(PcbBoardOutline.IsOutlineKey).ToList())
            BoardParameters.Remove(key);
        foreach (var (key, value) in entries)
            BoardParameters[key] = value;

        if (BoardParametersOrdered is { } ordered)
        {
            int at = ordered.FindIndex(kv => PcbBoardOutline.IsOutlineKey(kv.Key));
            if (at < 0)
            {
                int after = ordered.FindIndex(kv => kv.Key.Equals("MINPRIMLENGTH", StringComparison.OrdinalIgnoreCase));
                int record = ordered.FindIndex(kv => kv.Key.Equals("RECORD", StringComparison.OrdinalIgnoreCase));
                at = after >= 0 ? after + 1 : record >= 0 ? record : ordered.Count;
            }
            ordered.RemoveAll(kv => PcbBoardOutline.IsOutlineKey(kv.Key));
            ordered.InsertRange(Math.Min(at, ordered.Count), entries);
        }

        if (_boardRegions.Count == 1)
            _boardRegions[0].SetOutline(GetBoardOutline());
    }

    /// <summary>
    /// Whether <paramref name="point"/> is on the board: inside the outline (its edge included) and not
    /// inside a board cut-out region. False when the board has no outline.
    /// </summary>
    public bool IsOnBoard(CoordPoint point)
    {
        var outline = GetBoardOutline();
        if (!PcbGeometry.IsInside(outline, point))
            return false;
        foreach (var region in _regions)
        {
            if (region.IsBoardCutout == true && PcbGeometry.IsInside(region.Outline, point)
                && !PcbGeometry.IsOnEdge(region.Outline, point))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Board-level parameters as an ordered key/value list — the canonical, authorable representation
    /// of the Board6 record. It preserves key order and the duplicate keys that <see cref="BoardParameters"/>
    /// (a flat dictionary convenience view) collapses: the block concatenates a main board-parameter
    /// section, a board-region sub-block, and repeated <c>RECORD=</c>-delimited layer-stack/split-plane
    /// sub-records, so several keys (the common <c>SELECTION..UNIONINDEX</c> prefix, <c>SPLITLINECOUNT</c>,
    /// <c>RECORD</c>) appear more than once. When non-null this list is written verbatim (byte-faithful
    /// round-trip); set it to author a Board6 with exact ordering/duplicates. When null, the writer
    /// falls back to <see cref="BoardParameters"/>.
    /// </summary>
    public List<KeyValuePair<string, string>>? BoardParametersOrdered { get; set; }

    /// <summary>
    /// Names of root storages that were present in the source file, so the writer can reproduce
    /// known storages that exist but are empty (e.g. an empty DifferentialPairs6) rather than
    /// omitting them.
    /// </summary>
    internal HashSet<string> PresentStorages { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Per-document GUID from the modern <c>FileHeaderSix</c> stream. Round-tripped from a loaded
    /// document; a freshly created document defaults to a new GUID so it is authored with the
    /// identity Altium expects. Set to <c>null</c> only when a loaded document had no
    /// <c>FileHeaderSix</c> stream (so the writer reproduces its absence exactly).
    /// </summary>
    public Guid? FileGuid { get; set; } = Guid.NewGuid();

    private PcbLayerStack? _layerStackCache;

    /// <summary>
    /// Layer stack parsed from Board6 parameters.
    /// Lazily computed on first access. Returns null if no layer data is present.
    /// </summary>
    public PcbLayerStack? LayerStack => _layerStackCache ??= PcbLayerStack.FromBoardParameters(BoardParameters);

    private PcbStackup? _stackupCache;

    /// <summary>
    /// The physical board stack-up — an ordered (top-to-bottom) list of copper, dielectric, solder-mask
    /// and silkscreen layers with true millimetre thicknesses and absolute Z positions — parsed from the
    /// modern <c>V9_STACK_LAYER</c> Board6 parameters. Lazily computed; returns <see langword="null"/>
    /// when the file carries no usable stack data (callers can fall back to
    /// <see cref="PcbStackup.CreateDefault"/>). Unlike <see cref="LayerStack"/>, this models the
    /// dielectric cores and exposes per-layer thickness, which is what 3D rendering needs.
    /// </summary>
    public PcbStackup? GetStackup() => _stackupCache ??= PcbStackup.FromBoardParameters(BoardParameters);

    /// <summary>
    /// Additional OLE storages/streams preserved for round-trip fidelity.
    /// Key format: "StorageName/StreamName" -> byte data.
    /// </summary>
    public Dictionary<string, byte[]>? AdditionalStreams { get; set; }

    /// <summary>
    /// Embedded 3D STEP models referenced by component bodies (via <see cref="PcbComponentBody.ModelId"/>),
    /// modeled from the root <c>Models</c> storage (<c>Models/Data</c> metadata + numbered
    /// <c>Models/&lt;n&gt;</c> zlib STEP payloads). Mirrors <see cref="PcbLibrary.Models"/>.
    /// <para>
    /// Populated by the reader and reconstructed by the writer, so models added here are written to the
    /// file. The metadata round-trips byte-for-byte; the numbered STEP streams round-trip their decoded
    /// content (the zlib bytes themselves may differ, the accepted library-wide limitation). Empty when
    /// the document carries no embedded models.
    /// </para>
    /// </summary>
    public List<PcbModel> Models { get; } = new();

    /// <summary>True when the source file carried a <c>Models</c> storage (so the writer reproduces it
    /// even when empty). Set by the reader.</summary>
    internal bool ModelsStoragePresent { get; set; }

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            var bounds = CoordRect.Empty;
            foreach (var pad in _pads) bounds = bounds.Union(pad.Bounds);
            foreach (var via in _vias) bounds = bounds.Union(via.Bounds);
            foreach (var track in _tracks) bounds = bounds.Union(track.Bounds);
            foreach (var arc in _arcs) bounds = bounds.Union(arc.Bounds);
            foreach (var text in _texts) bounds = bounds.Union(text.Bounds);
            foreach (var fill in _fills) bounds = bounds.Union(fill.Bounds);
            foreach (var region in _regions) bounds = bounds.Union(region.Bounds);
            foreach (var body in _componentBodies) bounds = bounds.Union(body.Bounds);
            // Components carry most of a board's primitives, so include them too.
            foreach (var component in _components) bounds = bounds.Union(component.Bounds);
            // Embedded board placements (panels): include the full array extent.
            foreach (var eb in _embeddedBoards)
            {
                if (eb.X1Location == eb.X2Location && eb.Y1Location == eb.Y2Location) continue;
                var dx = Coord.FromRaw(eb.ColSpacing.ToRaw() * Math.Max(0, eb.ColCount - 1));
                var dy = Coord.FromRaw(eb.RowSpacing.ToRaw() * Math.Max(0, eb.RowCount - 1));
                bounds = bounds.Union(new CoordRect(
                    new CoordPoint(eb.X1Location, eb.Y1Location),
                    new CoordPoint(eb.X2Location + dx, eb.Y2Location + dy)));
            }
            return bounds;
        }
    }

    /// <summary>
    /// The world-space rectangle a renderer should frame the whole board to when auto-zooming.
    /// Unlike <see cref="Bounds"/> (which measures only placed/free primitives and components),
    /// this also folds in the physical board outline from <see cref="GetBoardOutline"/>, so the
    /// board edge — which usually extends past the outermost copper (edge clearance, mounting
    /// margins, tabs) — is fully visible rather than cropped.
    /// </summary>
    /// <remarks>
    /// Falls back to <see cref="Bounds"/> when the document has no Board6 outline, so boards built
    /// from primitives alone still frame correctly. When an outline is present the result is always
    /// non-degenerate, which also fixes the outline-only board that would otherwise render tiny
    /// (<see cref="CoordRect.Empty"/> makes <c>CoordTransform.AutoZoom</c> early-return).
    /// <para>
    /// Primitives lying <em>entirely</em> outside the board outline — off-board notes, title blocks
    /// and (auto-placed) hidden component designators/comments — are excluded, so a board that carries
    /// such off-sheet clutter still frames tightly to the physical board instead of zooming far out.
    /// Content that touches the board (the usual edge overhang: clearance, tabs, mounting margins) is
    /// kept, since its bounding box still intersects the outline's.
    /// </para>
    /// </remarks>
    public CoordRect GetFramingBounds()
    {
        var outline = GetBoardOutline();
        if (outline.Count == 0) return Bounds;

        // Seed from the outline points (Union(IEnumerable) avoids the origin-sentinel pull), then widen
        // to include only content on or at the board — anything whose bounds touch the outline's box.
        var outlineBounds = CoordRect.Union(outline.Select(p => new CoordRect(p, p)));
        var result = outlineBounds;
        void Fold(CoordRect r) { if (r.Intersects(outlineBounds)) result = result.Union(r); }

        foreach (var pad in _pads) Fold(pad.Bounds);
        foreach (var via in _vias) Fold(via.Bounds);
        foreach (var track in _tracks) Fold(track.Bounds);
        foreach (var arc in _arcs) Fold(arc.Bounds);
        foreach (var text in _texts) Fold(text.Bounds);
        foreach (var fill in _fills) Fold(fill.Bounds);
        foreach (var region in _regions) Fold(region.Bounds);
        foreach (var body in _componentBodies) Fold(body.Bounds);
        foreach (var component in _components) Fold(component.Bounds);
        // Embedded-board placements (panels): the tiled sub-board array is real board content, so fold in
        // its full extent the same way the Bounds getter does (filtered, so a stray off-panel placement
        // still can't blow up the frame).
        foreach (var eb in _embeddedBoards)
        {
            if (eb.X1Location == eb.X2Location && eb.Y1Location == eb.Y2Location) continue;
            var dx = Coord.FromRaw(eb.ColSpacing.ToRaw() * Math.Max(0, eb.ColCount - 1));
            var dy = Coord.FromRaw(eb.RowSpacing.ToRaw() * Math.Max(0, eb.RowCount - 1));
            Fold(new CoordRect(
                new CoordPoint(eb.X1Location, eb.Y1Location),
                new CoordPoint(eb.X2Location + dx, eb.Y2Location + dy)));
        }
        return result;
    }

    /// <summary>
    /// Adds a component to the document.
    /// </summary>
    public void AddComponent(PcbComponent component)
    {
        component.OwnerDocument = this;
        _components.Add(component);
    }

    /// <summary>
    /// Removes a placed component and everything it owns: its pads, silkscreen, courtyard, 3D bodies,
    /// designator and comment text, its parameter groups and its membership of component classes.
    /// The components after it move down one place, and their primitives' <c>ComponentIndex</c> values
    /// are renumbered to match, so the board stays consistent when saved.
    /// </summary>
    /// <returns><see langword="true"/> if the component was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveComponent(IPcbComponent component)
    {
        if (component is not PcbComponent c) return false;
        var index = _components.IndexOf(c);
        if (index < 0) return false;

        RemoveOwnedPrimitives(index);
        _components.RemoveAt(index);
        RenumberComponentIndexes(index);
        RemoveComponentParameterGroups(index);
        RemoveFromComponentClasses(c);
        c.OwnerDocument = null;
        return true;
    }

    private static bool IsCustomPadOf(PcbRegion region, int componentIndex) => region.ComponentIndex < 0 && region.CustomShapeOf?.ComponentIndex == componentIndex;

    // Removes every document-level primitive that names the component at index as its owner.
    private void RemoveOwnedPrimitives(int index)
    {
        // The copper of its custom pads goes with them.
        foreach (var region in _regions.Where(r => IsCustomPadOf(r, index)).ToList()) RemoveRegion(region);
        var pads = _pads.Where(p => p.ComponentIndex == index).ToList();
        foreach (var pad in pads) RemovePad(pad);
        _vias.RemoveAll(v => v.ComponentIndex == index);
        _tracks.RemoveAll(t => t.ComponentIndex == index);
        _arcs.RemoveAll(a => a.ComponentIndex == index);
        _texts.RemoveAll(t => t.ComponentIndex == index);
        _fills.RemoveAll(f => f.ComponentIndex == index);
        _regions.RemoveAll(r => r.ComponentIndex == index);
        _componentBodies.RemoveAll(b => b.ComponentIndex == index);
        _polygons.RemoveAll(p => p.ComponentIndex == index);
        ShapeBasedRegions.RemoveAll(r => r.ComponentIndex == index);
        ShapeBasedComponentBodies.RemoveAll(r => r.ComponentIndex == index);
    }

    // Moves every owner index above the removed one down by one, so each primitive still names its component.
    private void RenumberComponentIndexes(int removed)
    {
        static int Shift(int i, int removed) => i > removed ? i - 1 : i;
        foreach (var p in _pads) p.ComponentIndex = Shift(p.ComponentIndex, removed);
        foreach (var v in _vias) v.ComponentIndex = Shift(v.ComponentIndex, removed);
        foreach (var t in _tracks) t.ComponentIndex = Shift(t.ComponentIndex, removed);
        foreach (var a in _arcs) a.ComponentIndex = Shift(a.ComponentIndex, removed);
        foreach (var t in _texts) t.ComponentIndex = Shift(t.ComponentIndex, removed);
        foreach (var f in _fills) f.ComponentIndex = Shift(f.ComponentIndex, removed);
        foreach (var r in _regions) r.ComponentIndex = Shift(r.ComponentIndex, removed);
        foreach (var b in _componentBodies) b.ComponentIndex = Shift(b.ComponentIndex, removed);
        foreach (var p in _polygons) p.ComponentIndex = Shift(p.ComponentIndex, removed);
        foreach (var r in ShapeBasedRegions.Concat(ShapeBasedComponentBodies))
            if (r.ComponentIndex != 0xFFFF && r.ComponentIndex > removed) r.ComponentIndex--;
    }

    // PrimitiveParameters holds, per component, group headers (ID=Component#n, with COUNT parameter
    // records after each) in component order. Drop the removed component's groups and renumber the rest.
    private void RemoveComponentParameterGroups(int removed)
    {
        if (PrimitiveParameters.Count == 0) return;
        var kept = new List<PcbParameterRecord>(PrimitiveParameters.Count);
        int removedHeaders = 0;
        for (int i = 0; i < PrimitiveParameters.Count; i++)
        {
            var record = PrimitiveParameters[i];
            if (!TryGetComponentGroupIndex(record, out var owner))
            {
                kept.Add(record);
                continue;
            }

            int count = record.Parameters.TryGetValue("COUNT", out var c) && int.TryParse(c, out var n) ? n : 0;
            if (owner == removed)
            {
                removedHeaders++;
                i += count;
                continue;
            }

            if (owner > removed) SetComponentGroupIndex(record, owner - 1);
            kept.Add(record);
        }

        if (removedHeaders == 0) return;
        PrimitiveParameters.Clear();
        PrimitiveParameters.AddRange(kept);
        PrimitiveParametersHeader = Math.Max(0, PrimitiveParametersHeader - removedHeaders);
        // Renumbering moves groups out of Altium's order (by ID as text: Component#10 becoming #9
        // now sorts after #89); put them back in order.
        WriteParameterGroups(ReadParameterGroups());
    }

    private const string ComponentGroupPrefix = "Component#";

    private static bool TryGetComponentGroupIndex(PcbParameterRecord record, out int index)
    {
        index = -1;
        return record.Parameters.TryGetValue("ID", out var id)
            && record.Parameters.ContainsKey("COUNT")
            && id.StartsWith(ComponentGroupPrefix, StringComparison.Ordinal)
            && int.TryParse(id.AsSpan(ComponentGroupPrefix.Length), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out index);
    }

    private static void SetComponentGroupIndex(PcbParameterRecord record, int index)
    {
        var id = ComponentGroupPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        record.Parameters["ID"] = id;
        if (record.OrderedParameters is { } ordered)
            for (int i = 0; i < ordered.Count; i++)
                if (string.Equals(ordered[i].Key, "ID", StringComparison.OrdinalIgnoreCase))
                    ordered[i] = new KeyValuePair<string, string>(ordered[i].Key, id);
    }

    // Component classes (kind 1) list their members by designator: drop the removed one, unless
    // another component still carries the same designator.
    private void RemoveFromComponentClasses(PcbComponent component)
    {
        var designator = component.SourceDesignator;
        if (string.IsNullOrEmpty(designator)) return;
        if (_components.Any(c => string.Equals(c.SourceDesignator, designator, StringComparison.OrdinalIgnoreCase))) return;
        foreach (var cls in _classes.Where(k => k.Kind == "1"))
            cls.Members.RemoveAll(m => string.Equals(m, designator, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Removes a pad from the document.</summary>
    /// <returns><see langword="true"/> if the pad was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemovePad(IPcbPad pad)
    {
        if (pad is not PcbPad p || !_pads.Remove(p)) return false;
        // A region that shaped the removed pad stays as plain copper.
        foreach (var region in _regions.Where(r => ReferenceEquals(r.CustomShapeOf, p)))
        {
            region.CustomShapeOf = null;
            region.PadIndex = null;
        }

        return true;
    }

    /// <summary>Removes a via from the document.</summary>
    /// <returns><see langword="true"/> if the via was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveVia(IPcbVia via) => via is PcbVia v && _vias.Remove(v);

    /// <summary>Removes a track from the document.</summary>
    /// <returns><see langword="true"/> if the track was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveTrack(IPcbTrack track) => track is PcbTrack t && _tracks.Remove(t);

    /// <summary>Removes an arc from the document.</summary>
    /// <returns><see langword="true"/> if the arc was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveArc(IPcbArc arc) => arc is PcbArc a && _arcs.Remove(a);

    /// <summary>Removes a text object from the document.</summary>
    /// <returns><see langword="true"/> if the text was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveText(IPcbText text) => text is PcbText t && _texts.Remove(t);

    /// <summary>Removes a region from the document.</summary>
    /// <returns><see langword="true"/> if the region was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveRegion(IPcbRegion region)
    {
        if (region is not PcbRegion r || !_regions.Remove(r)) return false;
        if (r.ShapeBasedTwin is { } twin) ShapeBasedRegions.Remove(twin);
        return true;
    }

    /// <summary>Removes a fill from the document.</summary>
    /// <returns><see langword="true"/> if the fill was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveFill(IPcbFill fill) => fill is PcbFill f && _fills.Remove(f);

    /// <summary>Removes a component body from the document.</summary>
    /// <returns><see langword="true"/> if the body was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveComponentBody(IPcbComponentBody body)
    {
        if (body is not PcbComponentBody b || !_componentBodies.Remove(b)) return false;
        if (b.ShapeBasedTwin is { } twin) ShapeBasedComponentBodies.Remove(twin);
        return true;
    }

    /// <summary>Removes a polygon (copper pour) from the document.</summary>
    /// <returns><see langword="true"/> if the polygon was found and removed; otherwise <see langword="false"/>.</returns>
    /// <remarks>The copper Altium poured for it goes too, and later polygons' copper is renumbered to match.</remarks>
    public bool RemovePolygon(PcbPolygon polygon)
    {
        var index = _polygons.IndexOf(polygon);
        if (index < 0) return false;
        _polygons.RemoveAt(index);
        foreach (var region in _regions.Where(r => r.PolygonIndex == index).ToList()) RemoveRegion(region);
        foreach (var region in _regions.Where(r => r.PolygonIndex != 0xFFFF && r.PolygonIndex > index))
        {
            region.PolygonIndex--;
            if (region.ShapeBasedTwin is { } twin) twin.PolygonIndex = region.PolygonIndex;
        }
        foreach (var twin in ShapeBasedRegions.Where(t => t.PolygonIndex != 0xFFFF && t.PolygonIndex > index && !_regions.Any(r => r.ShapeBasedTwin == t)))
            twin.PolygonIndex--;
        return true;
    }

    /// <summary>
    /// Removes every primitive of type <typeparamref name="T"/> matching <paramref name="predicate"/>
    /// from the document's primitive list and returns the number removed. This is the bulk form of the
    /// per-primitive <c>Remove*</c> methods — e.g. <c>doc.RemoveAll&lt;PcbTrack&gt;(t =&gt; t.IsFreePrimitive)</c>
    /// to unroute every free track in one call.
    /// </summary>
    /// <typeparam name="T">The primitive type. Supported: <see cref="PcbComponent"/>, <see cref="PcbPad"/>,
    /// <see cref="PcbVia"/>, <see cref="PcbTrack"/>, <see cref="PcbArc"/>, <see cref="PcbText"/>,
    /// <see cref="PcbFill"/>, <see cref="PcbRegion"/>, <see cref="PcbComponentBody"/>, <see cref="PcbPolygon"/>.</typeparam>
    /// <param name="predicate">Selects which primitives to remove.</param>
    /// <returns>The number of primitives removed.</returns>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a supported primitive type.</exception>
    public int RemoveAll<T>(Func<T, bool> predicate) where T : class
    {
        ArgumentNullException.ThrowIfNull(predicate);
        if (typeof(T) == typeof(PcbComponent))
        {
            // Components own primitives by position, so remove them one at a time to keep the rest consistent.
            var doomed = _components.Where(c => predicate((T)(object)c)).ToList();
            foreach (var component in doomed) RemoveComponent(component);
            return doomed.Count;
        }
        if (typeof(T) == typeof(PcbPolygon) || typeof(T) == typeof(PcbRegion))
        {
            // A polygon takes its poured copper and renumbers the rest; a region takes its shape-based twin.
            var doomed = GetPrimitiveBackingList<T>().Where(predicate).ToList();
            foreach (var item in doomed)
                if (item is PcbPolygon polygon) RemovePolygon(polygon); else RemoveRegion((PcbRegion)(object)item);
            return doomed.Count;
        }

        return GetPrimitiveBackingList<T>().RemoveAll(x => predicate(x));
    }

    private List<T> GetPrimitiveBackingList<T>() where T : class
    {
        if (typeof(T) == typeof(PcbComponent)) return (List<T>)(object)_components;
        if (typeof(T) == typeof(PcbPad)) return (List<T>)(object)_pads;
        if (typeof(T) == typeof(PcbVia)) return (List<T>)(object)_vias;
        if (typeof(T) == typeof(PcbTrack)) return (List<T>)(object)_tracks;
        if (typeof(T) == typeof(PcbArc)) return (List<T>)(object)_arcs;
        if (typeof(T) == typeof(PcbText)) return (List<T>)(object)_texts;
        if (typeof(T) == typeof(PcbFill)) return (List<T>)(object)_fills;
        if (typeof(T) == typeof(PcbRegion)) return (List<T>)(object)_regions;
        if (typeof(T) == typeof(PcbComponentBody)) return (List<T>)(object)_componentBodies;
        if (typeof(T) == typeof(PcbPolygon)) return (List<T>)(object)_polygons;
        throw new NotSupportedException(
            $"RemoveAll<{typeof(T).Name}> is not supported. Supported primitive types: PcbComponent, " +
            "PcbPad, PcbVia, PcbTrack, PcbArc, PcbText, PcbFill, PcbRegion, PcbComponentBody, PcbPolygon.");
    }

    void IPcbDocument.AddComponent(IPcbComponent component)
    {
        if (component is not PcbComponent c) throw new ArgumentException($"Expected {nameof(PcbComponent)}", nameof(component));
        AddComponent(c);
    }

    void IPcbDocument.AddPad(IPcbPad pad)
    {
        if (pad is not PcbPad p) throw new ArgumentException($"Expected {nameof(PcbPad)}", nameof(pad));
        _pads.Add(p);
    }

    void IPcbDocument.AddVia(IPcbVia via)
    {
        if (via is not PcbVia v) throw new ArgumentException($"Expected {nameof(PcbVia)}", nameof(via));
        _vias.Add(v);
    }

    void IPcbDocument.AddTrack(IPcbTrack track)
    {
        if (track is not PcbTrack t) throw new ArgumentException($"Expected {nameof(PcbTrack)}", nameof(track));
        _tracks.Add(t);
    }

    void IPcbDocument.AddArc(IPcbArc arc)
    {
        if (arc is not PcbArc a) throw new ArgumentException($"Expected {nameof(PcbArc)}", nameof(arc));
        _arcs.Add(a);
    }

    void IPcbDocument.AddText(IPcbText text)
    {
        if (text is not PcbText t) throw new ArgumentException($"Expected {nameof(PcbText)}", nameof(text));
        _texts.Add(t);
    }

    void IPcbDocument.AddRegion(IPcbRegion region)
    {
        if (region is not PcbRegion r) throw new ArgumentException($"Expected {nameof(PcbRegion)}", nameof(region));
        _regions.Add(r);
    }

    /// <summary>
    /// Adds a pad to the document.
    /// </summary>
    public void AddPad(PcbPad pad) => _pads.Add(pad);

    /// <summary>
    /// Adds a via to the document.
    /// </summary>
    public void AddVia(PcbVia via) => _vias.Add(via);

    /// <summary>
    /// Adds a track to the document.
    /// </summary>
    public void AddTrack(PcbTrack track) => _tracks.Add(track);

    /// <summary>
    /// Adds an arc to the document.
    /// </summary>
    public void AddArc(PcbArc arc) => _arcs.Add(arc);

    /// <summary>
    /// Adds a text object to the document.
    /// </summary>
    public void AddText(PcbText text) => _texts.Add(text);

    /// <summary>
    /// Adds a fill to the document.
    /// </summary>
    public void AddFill(PcbFill fill) => _fills.Add(fill);

    /// <summary>
    /// Adds a region to the document.
    /// </summary>
    public void AddRegion(PcbRegion region) => _regions.Add(region);

    /// <summary>
    /// Adds a component body to the document.
    /// </summary>
    public void AddComponentBody(PcbComponentBody body) => _componentBodies.Add(body);

    /// <summary>
    /// Adds a polygon to the document.
    /// </summary>
    public void AddPolygon(PcbPolygon polygon) => _polygons.Add(polygon);

    /// <summary>
    /// Adds a net to the document.
    /// </summary>
    public void AddNet(PcbNet net) => _nets.Add(net);

    /// <summary>
    /// Adds an embedded board to the document.
    /// </summary>
    public void AddEmbeddedBoard(PcbEmbeddedBoard board) => _embeddedBoards.Add(board);

    /// <summary>
    /// Adds a rule to the document.
    /// </summary>
    public void AddRule(PcbRule rule) => _rules.Add(rule);

    /// <summary>Removes a rule from the document (for example one of a blank document's default rules).</summary>
    /// <returns><see langword="true"/> if the rule was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveRule(PcbRule rule) => _rules.Remove(rule);

    /// <summary>
    /// Adds an object class to the document.
    /// </summary>
    public void AddClass(PcbObjectClass objectClass) => _classes.Add(objectClass);

    /// <summary>
    /// Adds a differential pair to the document.
    /// </summary>
    public void AddDifferentialPair(PcbDifferentialPair pair) => _differentialPairs.Add(pair);

    /// <summary>
    /// Adds a room to the document.
    /// </summary>
    public void AddRoom(PcbRoom room) => _rooms.Add(room);

    /// <summary>
    /// Moves a placed component and every primitive it owns by the given offset, keeping the footprint
    /// internally consistent. Equivalent to <see cref="PcbComponent.TranslateBy"/>; provided on the
    /// document for discoverability.
    /// </summary>
    /// <param name="component">The component to move (must belong to this document).</param>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    public void TranslateComponent(PcbComponent component, Coord dx, Coord dy)
    {
        ArgumentNullException.ThrowIfNull(component);
        component.TranslateBy(dx, dy);
    }

    /// <summary>
    /// Moves a placed component so its reference point sits at <paramref name="origin"/>, shifting every
    /// primitive it owns by the same offset. Equivalent to <see cref="PcbComponent.MoveTo"/>.
    /// </summary>
    /// <param name="component">The component to move (must belong to this document).</param>
    /// <param name="origin">The new component reference point.</param>
    public void MoveComponentTo(PcbComponent component, CoordPoint origin)
    {
        ArgumentNullException.ThrowIfNull(component);
        component.MoveTo(origin);
    }

    /// <summary>
    /// Rotates a placed component and every primitive it owns counter-clockwise by
    /// <paramref name="degrees"/> about <paramref name="center"/> (the component reference point by
    /// default), keeping geometry and metadata consistent. Equivalent to <see cref="PcbComponent.RotateBy"/>.
    /// </summary>
    /// <param name="component">The component to rotate (must belong to this document).</param>
    /// <param name="degrees">The rotation angle in degrees (counter-clockwise).</param>
    /// <param name="center">The pivot to rotate about; defaults to the component reference point.</param>
    public void RotateComponent(PcbComponent component, double degrees, CoordPoint? center = null)
    {
        ArgumentNullException.ThrowIfNull(component);
        component.RotateBy(degrees, center);
    }

    /// <summary>
    /// Turns a placed component over to the other side of the board with everything it owns, as
    /// Altium Designer's flip does. Equivalent to <see cref="PcbComponent.Flip"/>.
    /// </summary>
    public void FlipComponent(PcbComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        component.Flip(MechanicalLayers);
    }

    /// <summary>
    /// Places a copy of a library footprint on the board in one call: the copy (see
    /// <see cref="PcbComponent.Copy"/>) and every primitive it holds join the board, a designator text
    /// (and a hidden comment text, when <paramref name="comment"/> is given) is added on the overlay, the
    /// 3D models its bodies show are added to <see cref="Models"/>, and the part is turned to
    /// <paramref name="rotation"/>, flipped to the bottom when <paramref name="bottomSide"/>, and moved so
    /// its reference point is at <paramref name="location"/>.
    /// </summary>
    /// <param name="footprint">A footprint from a library (left unchanged), with its reference point at the origin.</param>
    /// <param name="designator">The designator, such as <c>U1</c>.</param>
    /// <param name="location">Where the reference point goes.</param>
    /// <param name="rotation">The part's rotation in degrees, counter-clockwise, as Altium shows it.</param>
    /// <param name="bottomSide">Place it on the bottom side, flipped.</param>
    /// <param name="comment">The comment (value), such as <c>10k</c>; no comment text when null or empty.</param>
    /// <returns>The placed component.</returns>
    public PcbComponent PlaceFootprint(PcbComponent footprint, string designator, CoordPoint location,
        double rotation = 0, bool bottomSide = false, string? comment = null)
    {
        ArgumentNullException.ThrowIfNull(footprint);
        ArgumentException.ThrowIfNullOrEmpty(designator);

        var part = footprint.Copy();
        var models = part.OwnerLibrary?.Models ?? new List<PcbModel>();
        part.OwnerLibrary = null;
        // Measured as shown: a .Designator special string is as wide as the designator, not the word.
        var extent = part.Children.Select(c => c is PcbText text ? text.BoundsOn(designator, comment) : c.Bounds)
            .Where(b => b.Width > Coord.Zero || b.Height > Coord.Zero).ToList();
        var box = extent.Count > 0 ? CoordRect.Union(extent) : new CoordRect(Coord.Zero, Coord.Zero, Coord.Zero, Coord.Zero);

        AddComponent(part);
        var index = _components.Count - 1;
        part.Layer = 1;
        part.SourceDesignator = designator;
        part.NameOn = true;

        foreach (var pad in part.Pads.Cast<PcbPad>()) { pad.ComponentIndex = index; AddPad(pad); }
        foreach (var via in part.Vias.Cast<PcbVia>()) { via.ComponentIndex = index; AddVia(via); }
        foreach (var track in part.Tracks.Cast<PcbTrack>()) { track.ComponentIndex = index; AddTrack(track); }
        foreach (var arc in part.Arcs.Cast<PcbArc>()) { arc.ComponentIndex = index; AddArc(arc); }
        foreach (var text in part.Texts.Cast<PcbText>()) { text.ComponentIndex = index; AddText(text); }
        foreach (var fill in part.Fills.Cast<PcbFill>()) { fill.ComponentIndex = index; AddFill(fill); }
        foreach (var region in part.Regions.Cast<PcbRegion>()) { region.ComponentIndex = index; AddRegion(region); }
        foreach (var body in part.ComponentBodies.Cast<PcbComponentBody>()) { body.ComponentIndex = index; AddComponentBody(body); }
        // Altium locks a placed part's primitives to it and marks it user-placed.
        part.PrimitiveLock = true;
        part.UserRouted = true;

        foreach (var model in models)
            if (!Models.Any(m => string.Equals(m.Id, model.Id, StringComparison.OrdinalIgnoreCase))
                && part.ComponentBodies.Cast<PcbComponentBody>().Any(b => string.Equals(b.ModelId, model.Id, StringComparison.OrdinalIgnoreCase)))
                Models.Add(model);
        // The board now holds the primitives; the part keeps its pads, as a part read from a board does.
        part.KeepOnlyPadsOwned();

        // Altium's default designator and comment text: 60 mil high, 10 mil stroke, on the top overlay,
        // the designator above the part and the comment below it.
        var textHeight = Coord.FromMils(60);
        if (!part.Children.OfType<PcbText>().Any(t => t.IsDesignator))
            AddText(new PcbText
            {
                Text = designator, IsDesignator = true, ComponentIndex = index, Layer = 33,
                Height = textHeight, StrokeWidth = Coord.FromMils(10),
                Location = new CoordPoint(box.Min.X, box.Max.Y + Coord.FromMils(10)),
            });
        if (!string.IsNullOrEmpty(comment) && !part.Children.OfType<PcbText>().Any(t => t.IsComment))
            AddText(new PcbText
            {
                Text = comment, IsComment = true, ComponentIndex = index, Layer = 33,
                Height = textHeight, StrokeWidth = Coord.FromMils(10),
                Location = new CoordPoint(box.Min.X, box.Min.Y - Coord.FromMils(10) - textHeight),
            });
        if (!string.IsNullOrEmpty(comment))
            part.Comment = comment;
        part.Designator = designator;

        part.X = Coord.Zero;
        part.Y = Coord.Zero;
        if (bottomSide)
            part.Flip(MechanicalLayers);
        part.SetRotation(rotation);
        part.MoveTo(location);
        return part;
    }

    /// <summary>
    /// The index of the net called <paramref name="name"/> in <see cref="Nets"/>, adding a net of that
    /// name (with a new unique id) when the board has none. Net names are matched exactly, as Altium does.
    /// </summary>
    /// <param name="name">The net's name.</param>
    /// <returns>The net's index, which is what a primitive's <c>NetIndex</c> holds.</returns>
    public ushort GetOrAddNet(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var index = _nets.FindIndex(n => string.Equals(n.Name, name, StringComparison.Ordinal));
        if (index < 0)
        {
            if (_nets.Count >= 0xFFFF) throw new InvalidOperationException("A board holds at most 65535 nets.");
            _nets.Add(new PcbNet { Name = name });
            index = _nets.Count - 1;
        }
        return (ushort)index;
    }

    // The index of the net of that name, or 0xFFFF (no net) when the board has none.
    internal ushort NetIndexOf(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 0xFFFF;
        var index = _nets.FindIndex(n => string.Equals(n.Name, name, StringComparison.Ordinal));
        if (index < 0) index = _nets.FindIndex(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? (ushort)0xFFFF : (ushort)index;
    }

    /// <summary>The name of the net at <paramref name="netIndex"/>, or null for no net (0xFFFF) or an index past the net list.</summary>
    public string? GetNetName(int netIndex) => netIndex >= 0 && netIndex < _nets.Count ? _nets[netIndex].Name : null;

    /// <summary>
    /// Puts every primitive whose <c>Net</c> name was set or changed since the board was read on the net
    /// of that name (adding the net when the board has none), so its <c>NetIndex</c> matches. Saving a
    /// board does this first; call it to read the indexes back before saving.
    /// </summary>
    public void ResolveNetNames()
    {
        // A changed name moves the primitive to that net; otherwise its index stands. Either way the
        // name is then the index's net's name, so the two agree until the next change.
        ushort Resolve(string? net, string? asRead, ushort index) =>
            string.IsNullOrEmpty(net) || net == asRead ? index : GetOrAddNet(net);
        string? NameOf(ushort index, string? net) => index == 0xFFFF ? (string.IsNullOrEmpty(net) ? net : null) : GetNetName(index) ?? net;
        foreach (var p in _pads) { p.NetIndex = Resolve(p.Net, p.NetAsRead, p.NetIndex); p.Net = p.NetAsRead = NameOf(p.NetIndex, p.Net); }
        foreach (var v in _vias) { v.NetIndex = Resolve(v.Net, v.NetAsRead, v.NetIndex); v.Net = v.NetAsRead = NameOf(v.NetIndex, v.Net); }
        foreach (var t in _tracks) { t.NetIndex = Resolve(t.Net, t.NetAsRead, t.NetIndex); t.Net = t.NetAsRead = NameOf(t.NetIndex, t.Net); }
        foreach (var a in _arcs) { a.NetIndex = Resolve(a.Net, a.NetAsRead, a.NetIndex); a.Net = a.NetAsRead = NameOf(a.NetIndex, a.Net); }
        foreach (var f in _fills) { f.NetIndex = Resolve(f.Net, f.NetAsRead, f.NetIndex); f.Net = f.NetAsRead = NameOf(f.NetIndex, f.Net); }
        foreach (var r in _regions) { r.NetIndex = Resolve(r.Net, r.NetAsRead, r.NetIndex); r.Net = r.NetAsRead = NameOf(r.NetIndex, r.Net); }
        foreach (var p in _polygons)
        {
            // A pour's NET is the index as text: a name the board lacks that is not a number becomes a new net.
            if (!string.IsNullOrEmpty(p.Net) && p.Net != p.NetAsRead
                && !_nets.Exists(n => n.Name == p.Net) && !int.TryParse(p.Net, out _))
                GetOrAddNet(p.Net);
            p.NetAsRead = p.Net;
        }
    }

    /// <summary>The text saved as a pour's <c>NET</c>: the index of the net its <see cref="PcbPolygon.Net"/> names.</summary>
    internal string PolygonNetText(PcbPolygon polygon)
    {
        if (string.IsNullOrEmpty(polygon.Net)) return string.Empty;
        var index = _nets.FindIndex(n => string.Equals(n.Name, polygon.Net, StringComparison.Ordinal));
        return index >= 0 ? index.ToString(System.Globalization.CultureInfo.InvariantCulture) : polygon.Net;
    }

    /// <summary>Gives every primitive read from a board the name of the net its index names.</summary>
    internal void NameNetsFromIndexes()
    {
        string? Name(ushort index, string? current) => GetNetName(index == 0xFFFF ? -1 : index) ?? current;
        foreach (var p in _pads) p.Net = p.NetAsRead = Name(p.NetIndex, p.Net);
        foreach (var v in _vias) v.Net = v.NetAsRead = Name(v.NetIndex, v.Net);
        foreach (var t in _tracks) t.Net = t.NetAsRead = Name(t.NetIndex, t.Net);
        foreach (var a in _arcs) a.Net = a.NetAsRead = Name(a.NetIndex, a.Net);
        foreach (var f in _fills) f.Net = f.NetAsRead = Name(f.NetIndex, f.Net);
        foreach (var r in _regions) r.Net = r.NetAsRead = Name(r.NetIndex, r.Net);
        foreach (var p in _polygons)
            if (int.TryParse(p.Net, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i) && GetNetName(i) is { } name)
                p.Net = p.NetAsRead = name;
            else
                p.NetAsRead = p.Net;
    }

    /// <summary>The zero-based index of a component, matching the <c>ComponentIndex</c> stored on its
    /// owned primitives; -1 when the component is not in this document.</summary>
    internal int IndexOfComponent(PcbComponent component) => _components.IndexOf(component);

    /// <summary>
    /// Yields every document-level primitive whose <c>ComponentIndex</c> equals
    /// <paramref name="componentIndex"/>, skipping any already in <paramref name="seen"/> (so component
    /// pads, which are shared between the document list and the component's own
    /// <see cref="PcbComponent.Pads"/> view, are reported once). Covers the flat primitive storages plus
    /// the shape-based region/body storages (where modern boards keep footprint courtyards and 3D bodies).
    /// Backs <see cref="PcbComponent.Children"/>.
    /// </summary>
    internal IEnumerable<IPrimitive> EnumerateOwnedPrimitives(int componentIndex, HashSet<object> seen)
    {
        foreach (var p in _pads) if (p.ComponentIndex == componentIndex && seen.Add(p)) yield return p;
        foreach (var v in _vias) if (v.ComponentIndex == componentIndex && seen.Add(v)) yield return v;
        foreach (var t in _tracks) if (t.ComponentIndex == componentIndex && seen.Add(t)) yield return t;
        foreach (var a in _arcs) if (a.ComponentIndex == componentIndex && seen.Add(a)) yield return a;
        foreach (var t in _texts) if (t.ComponentIndex == componentIndex && seen.Add(t)) yield return t;
        foreach (var f in _fills) if (f.ComponentIndex == componentIndex && seen.Add(f)) yield return f;
        foreach (var r in _regions) if (r.ComponentIndex == componentIndex && seen.Add(r)) yield return r;
        foreach (var b in _componentBodies) if (b.ComponentIndex == componentIndex && seen.Add(b)) yield return b;
        foreach (var r in ShapeBasedRegions) if (r.ComponentIndex == componentIndex && seen.Add(r)) yield return r;
        // A board may keep the copper of a custom pad apart from the component: only the pad it shapes tells whose it is.
        foreach (var r in _regions)
        {
            if (!IsCustomPadOf(r, componentIndex)) continue;
            if (seen.Add(r)) yield return r;
            if (r.ShapeBasedTwin is { } twin && seen.Add(twin)) yield return twin;
        }
        foreach (var r in ShapeBasedComponentBodies) if (r.ComponentIndex == componentIndex && seen.Add(r)) yield return r;
    }

    /// <inheritdoc />
    public async ValueTask SaveAsync(string path, OriginalCircuit.Eda.Models.SaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        await new PcbDocWriter().WriteAsync(this, path, overwrite: true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask SaveAsync(Stream stream, OriginalCircuit.Eda.Models.SaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        var writer = new PcbDocWriter();
        await writer.WriteAsync(this, stream, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
