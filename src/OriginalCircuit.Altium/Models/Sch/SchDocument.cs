using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Implementation of a schematic document (.SchDoc file).
/// Contains a flat list of primitives where components own their children
/// via OWNERINDEX relationships.
/// </summary>
public sealed class SchDocument : ISchDocument
{
    /// <summary>
    /// Diagnostics collected during file reading (warnings about skipped records, parse errors, etc.).
    /// </summary>
    public IReadOnlyList<AltiumDiagnostic> Diagnostics { get; internal set; } = Array.Empty<AltiumDiagnostic>();

    private readonly List<SchComponent> _components = new();
    private readonly List<SchWire> _wires = new();
    private readonly List<SchTemplate> _templates = new();
    private readonly List<SchNote> _notes = new();
    private readonly List<SchHyperlink> _hyperlinks = new();
    private readonly List<SchCompileMask> _compileMasks = new();
    private readonly List<SchHarnessConnector> _harnessConnectors = new();
    private readonly List<SchHarnessEntry> _harnessEntries = new();
    private readonly List<SchHarnessType> _harnessTypes = new();
    private readonly List<SchSignalHarness> _signalHarnesses = new();
    private readonly List<SchNetLabel> _netLabels = new();
    private readonly List<SchJunction> _junctions = new();
    private readonly List<SchPowerObject> _powerObjects = new();
    private readonly List<SchLabel> _labels = new();
    private readonly List<SchParameter> _parameters = new();
    private readonly List<SchLine> _lines = new();
    private readonly List<SchRectangle> _rectangles = new();
    private readonly List<SchPolygon> _polygons = new();
    private readonly List<SchPolyline> _polylines = new();
    private readonly List<SchArc> _arcs = new();
    private readonly List<SchBezier> _beziers = new();
    private readonly List<SchEllipse> _ellipses = new();
    private readonly List<SchRoundedRectangle> _roundedRectangles = new();
    private readonly List<SchPie> _pies = new();
    private readonly List<SchTextFrame> _textFrames = new();
    private readonly List<SchImage> _images = new();
    private readonly List<SchSymbol> _symbols = new();
    private readonly List<SchEllipticalArc> _ellipticalArcs = new();
    private readonly List<SchNoErc> _noErcs = new();
    private readonly List<SchBusEntry> _busEntries = new();
    private readonly List<SchBus> _buses = new();
    private readonly List<SchPort> _ports = new();
    private readonly List<SchSheetSymbol> _sheetSymbols = new();
    private readonly List<SchSheetEntry> _sheetEntries = new();
    private readonly List<SchBlanket> _blankets = new();
    private readonly List<SchParameterSet> _parameterSets = new();

    /// <summary>
    /// Document header parameters from the FileHeader record (RECORD=31 equivalent).
    /// Contains page size, font definitions, grid settings, and other document metadata.
    /// When null, defaults (HEADER + WEIGHT) are written for new files.
    /// </summary>
    public Dictionary<string, string>? HeaderParameters { get; set; }

    /// <summary>
    /// The document's UniqueID, stored in its file header: eight letters, fresh for a new document and as read for a
    /// loaded one (empty when its header has none).
    /// </summary>
    public string UniqueId { get; set; } = AltiumUniqueId.New();

    /// <summary>
    /// The UniqueIDs the writer gives the standard document parameters (Title, Author, Revision...) it adds to a
    /// document built in code, kept so they stay the same each time the document is saved.
    /// </summary>
    internal string[]? StandardParameterUniqueIds { get; set; }

    /// <summary>
    /// Sheet settings record (RECORD=31) containing font definitions, grid/border/title-block settings.
    /// Preserved as raw parameters for round-trip fidelity.
    /// </summary>
    public Dictionary<string, string>? SheetSettings { get; set; }

    /// <summary>
    /// Additional OLE storages/streams preserved for round-trip fidelity.
    /// Key format: "StreamName" for root streams, "StorageName/StreamName" for nested streams.
    /// </summary>
    public Dictionary<string, byte[]>? AdditionalStreams { get; set; }

    /// <summary>
    /// Opaque (unmodeled) records preserved for round-trip fidelity.
    /// Each entry is the raw parameter dictionary from an unrecognized record type.
    /// </summary>
    public List<Dictionary<string, string>> OpaqueRecords { get; } = new();

    /// <summary>
    /// The FileHeader document-header block as an ordered, authorable key/value list — the canonical
    /// representation, preserving key order and any duplicate keys the <see cref="HeaderParameters"/>
    /// dictionary collapses. Emitted verbatim when set; the typed model / <see cref="HeaderParameters"/>
    /// remain the from-scratch authoring surface.
    /// </summary>
    public List<KeyValuePair<string, string>>? HeaderParametersOrdered { get; set; }

    /// <summary>
    /// Every FileHeader record (after the document header) captured in original record order, each
    /// <em>linked to its typed model object</em> (the primitive/component it produced, or a
    /// <see cref="SchRawRecord"/> holder for sheet/marker/opaque records). The writer walks this list to
    /// reproduce the exact on-disk order, emitting each record's captured ordered parameters so unmodeled
    /// parameters round-trip exactly. This replaces the former detached whole-document record blob: the
    /// captured parameters now live with the model object, matching the PCB and SchLib pattern. Null (or
    /// after binary-pin records) falls back to typed-model serialization that supports from-scratch authoring.
    /// This is the authorable, byte-faithful representation of the document's record stream.
    /// </summary>
    public List<SchOrderedRecord>? ReadOrderedRecords { get; set; }

    /// <summary>
    /// Count of modeled top-level primitives captured immediately after the document was read. The
    /// writer compares it against the live count to decide whether the byte-faithful
    /// <see cref="ReadOrderedRecords"/> fast path is still valid: if a primitive was added or removed after
    /// load the counts differ and the writer falls back to typed serialization so the edit is not
    /// dropped. Null for documents built from scratch.
    /// </summary>
    internal int? LoadedPrimitiveCount { get; set; }

    /// <summary>
    /// Font table parsed from the sheet settings (RECORD=31) FontID table, used for rendering text.
    /// </summary>
    public IReadOnlyList<SchFontDefinition> Fonts { get; internal set; } = Array.Empty<SchFontDefinition>();

    /// <summary>
    /// The document's system (default) font — a 1-based index into <see cref="Fonts"/>. Objects that
    /// don't carry their own FontId (pins, sheet entries) render with this font, not the first entry.
    /// From the <c>SystemFont</c> sheet-settings value; defaults to 1.
    /// </summary>
    public int SystemFont { get; set; } = 1;

    /// <summary>
    /// The records of the "Additional" stream as read, where Altium keeps the sheet's harness connectors (with their
    /// entries and type labels) and signal harnesses: in order, each linked to the object it made, as
    /// <see cref="ReadOrderedRecords"/> is for the FileHeader. Null for a document built in code or whose Additional
    /// stream could not be read (and is then kept in <see cref="AdditionalStreams"/> as it was).
    /// </summary>
    internal List<SchOrderedRecord>? ReadAdditionalRecords { get; set; }

    /// <summary>The header of the "Additional" stream as read, in order; null when there is none.</summary>
    internal List<KeyValuePair<string, string>>? AdditionalHeaderOrdered { get; set; }

    /// <summary>
    /// Parsed sheet (page) settings: paper size, orientation, border and title-block flags.
    /// Derived from <see cref="SheetSettings"/>; defaults to a landscape A4 sheet when absent.
    /// </summary>
    public SchSheetInfo SheetInfo => SchSheetInfo.Parse(SheetSettings);

    /// <summary>
    /// Source file name (e.g. <c>DAC.SchDoc</c>) when the document was read from a file.
    /// Used to resolve the <c>=DocumentName</c> title-block special string.
    /// </summary>
    public string? FileName { get; set; }

    /// <summary>
    /// Source file full path when the document was read from a file.
    /// Used to resolve the <c>=DocumentFullPathAndName</c> title-block special string.
    /// </summary>
    public string? FilePath { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<ISchComponent> Components => _components;

    /// <inheritdoc />
    public IReadOnlyList<ISchWire> Wires => _wires;

    /// <summary>Sheet-template references (record type 39) applied to this document.</summary>
    public IReadOnlyList<SchTemplate> Templates => _templates;

    /// <summary>Design notes (record type 209) on this document.</summary>
    public IReadOnlyList<SchNote> Notes => _notes;

    /// <summary>Hyperlinks (record type 226) on this document.</summary>
    public IReadOnlyList<SchHyperlink> Hyperlinks => _hyperlinks;

    /// <summary>Compile masks (record type 211) on this document.</summary>
    public IReadOnlyList<SchCompileMask> CompileMasks => _compileMasks;

    /// <summary>Harness connectors (record type 215) on this document.</summary>
    public IReadOnlyList<SchHarnessConnector> HarnessConnectors => _harnessConnectors;

    /// <summary>Harness entries (record type 216) on this document; reference a connector by owner index.</summary>
    public IReadOnlyList<SchHarnessEntry> HarnessEntries => _harnessEntries;

    /// <summary>Harness type labels (record type 217) on this document; reference a connector by owner index.</summary>
    public IReadOnlyList<SchHarnessType> HarnessTypes => _harnessTypes;

    /// <summary>Signal harnesses (record type 218): the bundle wires connecting harness connectors.</summary>
    public IReadOnlyList<SchSignalHarness> SignalHarnesses => _signalHarnesses;

    /// <inheritdoc />
    public IReadOnlyList<ISchNetLabel> NetLabels => _netLabels;

    /// <inheritdoc />
    public IReadOnlyList<ISchJunction> Junctions => _junctions;

    /// <inheritdoc />
    public IReadOnlyList<ISchPowerObject> PowerObjects => _powerObjects;

    /// <inheritdoc />
    public IReadOnlyList<ISchLabel> Labels => _labels;

    /// <inheritdoc />
    public IReadOnlyList<ISchParameter> Parameters => _parameters;

    /// <summary>
    /// All lines in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchLine> Lines => _lines;

    /// <summary>
    /// All rectangles in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchRectangle> Rectangles => _rectangles;

    /// <summary>
    /// All polygons in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchPolygon> Polygons => _polygons;

    /// <summary>
    /// All polylines in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchPolyline> Polylines => _polylines;

    /// <summary>
    /// All arcs in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchArc> Arcs => _arcs;

    /// <summary>
    /// All beziers in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchBezier> Beziers => _beziers;

    /// <summary>
    /// All ellipses in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchEllipse> Ellipses => _ellipses;

    /// <summary>
    /// All rounded rectangles in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchRoundedRectangle> RoundedRectangles => _roundedRectangles;

    /// <summary>
    /// All pies in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchPie> Pies => _pies;

    /// <summary>
    /// All text frames in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchTextFrame> TextFrames => _textFrames;

    /// <summary>
    /// All images in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchImage> Images => _images;

    /// <summary>
    /// All symbols in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchSymbol> Symbols => _symbols;

    /// <summary>
    /// All elliptical arcs in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchEllipticalArc> EllipticalArcs => _ellipticalArcs;

    /// <summary>
    /// All No-ERC markers in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchNoErc> NoErcs => _noErcs;

    /// <inheritdoc />
    public IReadOnlyList<ISchNoConnect> NoConnects => _noErcs;

    /// <summary>
    /// All bus entries in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchBusEntry> BusEntries => _busEntries;

    /// <inheritdoc />
    IReadOnlyList<ISchBusEntry> ISchDocument.BusEntries => _busEntries;

    /// <summary>
    /// All buses in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchBus> Buses => _buses;

    /// <inheritdoc />
    IReadOnlyList<ISchBus> ISchDocument.Buses => _buses;

    /// <summary>
    /// All ports in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchPort> Ports => _ports;

    /// <summary>
    /// All sheet symbols in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchSheetSymbol> SheetSymbols => _sheetSymbols;

    /// <summary>
    /// All sheet entries in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchSheetEntry> SheetEntries => _sheetEntries;

    /// <summary>
    /// All blankets in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchBlanket> Blankets => _blankets;

    /// <summary>
    /// All parameter sets (directives) in this document (top-level).
    /// </summary>
    public IReadOnlyList<SchParameterSet> ParameterSets => _parameterSets;

    /// <inheritdoc />
    public CoordRect Bounds
    {
        get
        {
            // Start from the sheet rectangle so the rendered view fits the whole page (with its
            // border/title block) like Altium, even when the content occupies only part of the sheet.
            var bounds = SheetInfo.SheetRect;
            foreach (var comp in _components) bounds = bounds.Union(comp.Bounds);
            foreach (var wire in _wires) bounds = bounds.Union(wire.Bounds);
            foreach (var netLabel in _netLabels) bounds = bounds.Union(netLabel.Bounds);
            foreach (var junction in _junctions) bounds = bounds.Union(junction.Bounds);
            foreach (var power in _powerObjects) bounds = bounds.Union(power.Bounds);
            // Hidden labels and invisible parameters (e.g. read-only title-block fields) carry only a
            // coarse text-length bounds estimate; including them would inflate the page extent and
            // throw off auto-zoom, so skip anything that isn't actually drawn.
            foreach (var label in _labels) if (!label.IsHidden) bounds = bounds.Union(label.Bounds);
            foreach (var param in _parameters) if (param.IsVisible) bounds = bounds.Union(param.Bounds);
            foreach (var line in _lines) bounds = bounds.Union(line.Bounds);
            foreach (var rect in _rectangles) bounds = bounds.Union(rect.Bounds);
            foreach (var bus in _buses) bounds = bounds.Union(bus.Bounds);
            foreach (var busEntry in _busEntries) bounds = bounds.Union(busEntry.Bounds);
            foreach (var port in _ports) bounds = bounds.Union(port.Bounds);
            foreach (var sheet in _sheetSymbols) bounds = bounds.Union(sheet.Bounds);
            foreach (var noErc in _noErcs) bounds = bounds.Union(noErc.Bounds);
            foreach (var polyline in _polylines) bounds = bounds.Union(polyline.Bounds);
            foreach (var polygon in _polygons) bounds = bounds.Union(polygon.Bounds);
            foreach (var arc in _arcs) bounds = bounds.Union(arc.Bounds);
            foreach (var bezier in _beziers) bounds = bounds.Union(bezier.Bounds);
            foreach (var ellipse in _ellipses) bounds = bounds.Union(ellipse.Bounds);
            foreach (var roundedRect in _roundedRectangles) bounds = bounds.Union(roundedRect.Bounds);
            foreach (var pie in _pies) bounds = bounds.Union(pie.Bounds);
            foreach (var textFrame in _textFrames) bounds = bounds.Union(textFrame.Bounds);
            foreach (var image in _images) bounds = bounds.Union(image.Bounds);
            foreach (var ellipticalArc in _ellipticalArcs) bounds = bounds.Union(ellipticalArc.Bounds);
            return bounds;
        }
    }

    /// <summary>
    /// Adds a component to the document.
    /// </summary>
    public void AddComponent(SchComponent component) => _components.Add(component);

    /// <summary>
    /// Places a copy of a library component (from a <see cref="SchLibrary"/>) on the sheet, as Altium Designer places
    /// one: every part's pins and graphics are copied and moved to <paramref name="location"/>, rotated and mirrored as
    /// <paramref name="options"/> say, each with a fresh UniqueID; its fonts are added to the sheet's font table; its
    /// parameters and footprint links come with it; and the visible parameters Altium positions itself are put beside
    /// the body. The library component is left unchanged.
    /// </summary>
    /// <param name="symbol">The library component to place.</param>
    /// <param name="location">Where its origin goes on the sheet.</param>
    /// <param name="options">The rotation, mirroring, part, designator and source library; the defaults when null.</param>
    /// <returns>The placed component, which the document now holds.</returns>
    public SchComponent PlaceComponent(ISchComponent symbol, CoordPoint location, SchPlacementOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (symbol is not SchComponent component)
            throw new ArgumentException($"Expected {nameof(SchComponent)}", nameof(symbol));
        return SchComponentPlacement.Place(this, component, location, options ?? new SchPlacementOptions());
    }

    /// <summary>
    /// Places a part of a database library on the sheet, as Altium Designer places one from a DbLib: its symbol is
    /// placed as <see cref="PlaceComponent(ISchComponent, CoordPoint, SchPlacementOptions?)"/> places one and then
    /// given the part's database link (the DbLib as its source library, the table, and the key as its design item id),
    /// its description, its parameters (a parameter the symbol already has takes the database's value) and its
    /// footprints, which take the place of any the symbol links to.
    /// </summary>
    /// <param name="part">The database part, mapped from its row.</param>
    /// <param name="symbol">The part's symbol, from its schematic library (see <see cref="Database.DbLibComponent.ReadSymbolAsync(CancellationToken)"/>).</param>
    /// <param name="location">Where the symbol's origin goes on the sheet.</param>
    /// <param name="options">The rotation, mirroring, part and designator; its source library is the DbLib.</param>
    /// <returns>The placed component, which the document now holds.</returns>
    public SchComponent PlaceComponent(Database.DbLibComponent part, ISchComponent symbol, CoordPoint location,
        SchPlacementOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(symbol);
        if (symbol is not SchComponent component)
            throw new ArgumentException($"Expected {nameof(SchComponent)}", nameof(symbol));
        return SchComponentPlacement.Place(this, part, component, location, options ?? new SchPlacementOptions());
    }

    /// <summary>
    /// Numbers the sheet's unannotated parts, those whose designator ends in <c>?</c> (<c>IC?</c>, <c>C?</c>), as
    /// Altium's Annotate Schematics does by default: each prefix from 1, skipping numbers already on the sheet (or in
    /// <see cref="SchAnnotateOptions.Taken"/>), in rows from the top of the sheet, each from left to right. Parts with
    /// a designator are left as they are.
    /// </summary>
    /// <returns>The parts it numbered, in the order it numbered them.</returns>
    public IReadOnlyList<SchComponent> Annotate(SchAnnotateOptions? options = null) => SchAnnotation.Annotate(this, options);

    /// <summary>
    /// Finds a pin of the part a placed component shows: by its designator (<c>3</c>), or by its name (<c>VOUT</c>)
    /// when no pin has that designator.
    /// </summary>
    /// <exception cref="ArgumentException">The part has no such pin, or more than one pin has that name.</exception>
    public SchPin FindPin(SchComponent component, string pin) => SchPinConnections.FindPin(component, pin);

    /// <summary>
    /// Connects a pin to a power net: draws a wire out from the pin's end, along the pin, and puts a power port at
    /// the wire's end, pointing away from the part, so ports on neighbouring pins don't overlap.
    /// </summary>
    /// <param name="component">A component on this sheet.</param>
    /// <param name="pin">The pin's designator or name (see <see cref="FindPin"/>).</param>
    /// <param name="net">The power net, the port's text (<c>GND</c>, <c>3V3</c>).</param>
    /// <param name="options">The wire's length and the port's symbol; the defaults when null.</param>
    /// <returns>The power port, which the sheet now holds with its wire.</returns>
    public SchPowerObject ConnectPower(SchComponent component, string pin, string net, SchConnectOptions? options = null) =>
        SchPinConnections.ConnectPower(this, component, pin, net, options);

    /// <summary>
    /// Connects a pin to a net by name: draws a wire out from the pin's end, along the pin and long enough for the
    /// name, and puts a net label on it, reading left to right (or bottom to top).
    /// </summary>
    /// <param name="component">A component on this sheet.</param>
    /// <param name="pin">The pin's designator or name (see <see cref="FindPin"/>).</param>
    /// <param name="net">The net's name.</param>
    /// <param name="options">The wire's shortest length; the defaults when null.</param>
    /// <returns>The net label, which the sheet now holds with its wire.</returns>
    public SchNetLabel ConnectNetLabel(SchComponent component, string pin, string net, SchConnectOptions? options = null) =>
        SchPinConnections.ConnectNetLabel(this, component, pin, net, options);

    /// <summary>
    /// Returns the id of a font in the sheet's font table, adding it when the table has no font with the same name
    /// (compared case-insensitively), size and style. Text placed on the sheet refers to its font by this id (the
    /// <c>FontId</c> of a label, parameter or text frame).
    /// </summary>
    /// <param name="name">The font family, for example <c>Arial</c>.</param>
    /// <param name="size">The size in points.</param>
    /// <param name="bold">Whether the font is bold.</param>
    /// <param name="italic">Whether the font is italic.</param>
    /// <param name="underline">Whether the font is underlined.</param>
    /// <returns>The font's 1-based id.</returns>
    public int AddFont(string name, double size, bool bold = false, bool italic = false, bool underline = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (SheetSettings is not { Count: > 0 })
        {
            // A sheet built in code is written with the settings Altium gives a new sheet: its one font comes first.
            SheetSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in SchDocRecords.NewSheet())
            {
                if (!string.Equals(key, "RECORD", StringComparison.OrdinalIgnoreCase))
                    SheetSettings[key] = value;
            }
            Fonts = Serialization.Readers.SchLibReader.ParseFontTable(SheetSettings);
        }

        foreach (var font in Fonts)
        {
            if (string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase) && font.Size == size
                && font.Bold == bold && font.Italic == italic && font.Underline == underline)
                return font.FontId;
        }

        var id = Fonts.Count + 1;
        var suffix = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var added = new List<KeyValuePair<string, string>>
        {
            new("Size" + suffix, size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        if (italic) added.Add(new("Italic" + suffix, "T"));
        if (bold) added.Add(new("Bold" + suffix, "T"));
        if (underline) added.Add(new("Underline" + suffix, "T"));
        added.Add(new("FontName" + suffix, name));

        // Altium lists the fonts after the count, in id order, before the sheet's other settings: the new font goes
        // after the last one. The dictionary is rebuilt in place, as the record read from the file shares it.
        var settings = SheetSettings.ToList();
        var countKey = settings.FindIndex(p => string.Equals(p.Key, "FontIdCount", StringComparison.OrdinalIgnoreCase));
        var last = settings.FindLastIndex(p => IsFontKey(p.Key));
        var insertAt = last >= 0 ? last + 1 : countKey >= 0 ? countKey + 1 : 0;
        settings.InsertRange(insertAt, added);
        if (countKey >= 0)
            settings[countKey] = new(settings[countKey].Key, suffix);
        else
            settings.Insert(0, new("FontIdCount", suffix));

        SheetSettings.Clear();
        foreach (var (key, value) in settings)
            SheetSettings[key] = value;

        var fonts = new List<SchFontDefinition>(Fonts) { new(id, name, size, bold, italic, underline) };
        Fonts = fonts;
        return id;

        static bool IsFontKey(string key)
        {
            foreach (var prefix in FontKeyPrefixes)
            {
                if (key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && key.AsSpan(prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0)
                    return true;
            }
            return false;
        }
    }

    // The keys of a font table entry, each followed by the font's id.
    private static readonly string[] FontKeyPrefixes = ["Size", "Rotation", "Italic", "Bold", "Underline", "Strikeout", "FontName"];

    void ISchDocument.AddComponent(ISchComponent component)
    {
        if (component is not SchComponent c) throw new ArgumentException($"Expected {nameof(SchComponent)}", nameof(component));
        _components.Add(c);
    }

    bool ISchDocument.RemoveComponent(ISchComponent component) => RemovePrimitive(component);

    void ISchDocument.AddWire(ISchWire wire)
    {
        if (wire is not SchWire w) throw new ArgumentException($"Expected {nameof(SchWire)}", nameof(wire));
        _wires.Add(w);
    }

    bool ISchDocument.RemoveWire(ISchWire wire) => RemovePrimitive(wire);

    void ISchDocument.AddNetLabel(ISchNetLabel netLabel)
    {
        if (netLabel is not SchNetLabel nl) throw new ArgumentException($"Expected {nameof(SchNetLabel)}", nameof(netLabel));
        _netLabels.Add(nl);
    }

    bool ISchDocument.RemoveNetLabel(ISchNetLabel netLabel) => RemovePrimitive(netLabel);

    void ISchDocument.AddJunction(ISchJunction junction)
    {
        if (junction is not SchJunction j) throw new ArgumentException($"Expected {nameof(SchJunction)}", nameof(junction));
        _junctions.Add(j);
    }

    bool ISchDocument.RemoveJunction(ISchJunction junction) => RemovePrimitive(junction);

    void ISchDocument.AddPowerObject(ISchPowerObject powerObject)
    {
        if (powerObject is not SchPowerObject po) throw new ArgumentException($"Expected {nameof(SchPowerObject)}", nameof(powerObject));
        _powerObjects.Add(po);
    }

    bool ISchDocument.RemovePowerObject(ISchPowerObject powerObject) => RemovePrimitive(powerObject);

    void ISchDocument.AddLabel(ISchLabel label)
    {
        if (label is not SchLabel l) throw new ArgumentException($"Expected {nameof(SchLabel)}", nameof(label));
        _labels.Add(l);
    }

    bool ISchDocument.RemoveLabel(ISchLabel label) => RemovePrimitive(label);

    void ISchDocument.AddNoConnect(ISchNoConnect noConnect)
    {
        if (noConnect is not SchNoErc ne) throw new ArgumentException($"Expected {nameof(SchNoErc)}", nameof(noConnect));
        _noErcs.Add(ne);
    }

    bool ISchDocument.RemoveNoConnect(ISchNoConnect noConnect) => RemovePrimitive(noConnect);

    void ISchDocument.AddBus(ISchBus bus)
    {
        if (bus is not SchBus b) throw new ArgumentException($"Expected {nameof(SchBus)}", nameof(bus));
        _buses.Add(b);
    }

    bool ISchDocument.RemoveBus(ISchBus bus) => RemovePrimitive(bus);

    void ISchDocument.AddBusEntry(ISchBusEntry busEntry)
    {
        if (busEntry is not SchBusEntry be) throw new ArgumentException($"Expected {nameof(SchBusEntry)}", nameof(busEntry));
        _busEntries.Add(be);
    }

    bool ISchDocument.RemoveBusEntry(ISchBusEntry busEntry) => RemovePrimitive(busEntry);

    /// <summary>
    /// Adds a top-level primitive to the document.
    /// </summary>
    public void AddPrimitive(object primitive)
    {
        switch (primitive)
        {
            case SchWire wire: _wires.Add(wire); break;
            case SchNetLabel netLabel: _netLabels.Add(netLabel); break;
            case SchJunction junction: _junctions.Add(junction); break;
            case SchPowerObject power: _powerObjects.Add(power); break;
            case SchLabel label: _labels.Add(label); break;
            case SchParameter param: _parameters.Add(param); break;
            case SchLine line: _lines.Add(line); break;
            case SchRectangle rect: _rectangles.Add(rect); break;
            case SchPolygon polygon: _polygons.Add(polygon); break;
            case SchPolyline polyline: _polylines.Add(polyline); break;
            case SchArc arc: _arcs.Add(arc); break;
            case SchBezier bezier: _beziers.Add(bezier); break;
            case SchEllipse ellipse: _ellipses.Add(ellipse); break;
            case SchRoundedRectangle roundedRect: _roundedRectangles.Add(roundedRect); break;
            case SchPie pie: _pies.Add(pie); break;
            case SchTextFrame textFrame: _textFrames.Add(textFrame); break;
            case SchImage image: _images.Add(image); break;
            case SchSymbol symbol: _symbols.Add(symbol); break;
            case SchEllipticalArc ellipticalArc: _ellipticalArcs.Add(ellipticalArc); break;
            case SchNoErc noErc: _noErcs.Add(noErc); break;
            case SchBusEntry busEntry: _busEntries.Add(busEntry); break;
            case SchBus bus: _buses.Add(bus); break;
            case SchPort port: _ports.Add(port); break;
            case SchSheetSymbol sheetSymbol: _sheetSymbols.Add(sheetSymbol); break;
            case SchSheetEntry sheetEntry: _sheetEntries.Add(sheetEntry); break;
            case SchBlanket blanket: _blankets.Add(blanket); break;
            case SchParameterSet parameterSet: _parameterSets.Add(parameterSet); break;
            case SchComponent comp: _components.Add(comp); break;
            case SchTemplate template: _templates.Add(template); break;
            case SchNote note: _notes.Add(note); break;
            case SchHyperlink hyperlink: _hyperlinks.Add(hyperlink); break;
            case SchCompileMask compileMask: _compileMasks.Add(compileMask); break;
            case SchHarnessConnector harnessConnector: _harnessConnectors.Add(harnessConnector); break;
            case SchHarnessEntry harnessEntry: _harnessEntries.Add(harnessEntry); break;
            case SchHarnessType harnessType: _harnessTypes.Add(harnessType); break;
            case SchSignalHarness signalHarness: _signalHarnesses.Add(signalHarness); break;
        }
    }

    /// <summary>
    /// Removes an object from the document: any kind <see cref="AddPrimitive"/> adds, a sheet entry of one of its sheet
    /// symbols, or an entry or type label of one of its harness connectors. What the object holds goes with it: a sheet
    /// symbol's entries and labels, a harness connector's entries and type label, and the parameters a loaded object
    /// owns on the sheet (a port's, for example). Wires and signal harnesses that met it stay where they are.
    /// </summary>
    /// <param name="primitive">The object to remove.</param>
    /// <returns><c>true</c> when the document held it; <c>false</c> when it did not, and nothing was changed.</returns>
    public bool RemovePrimitive(object primitive)
    {
        ArgumentNullException.ThrowIfNull(primitive);
        var removed = primitive switch
        {
            SchWire wire => _wires.Remove(wire),
            SchNetLabel netLabel => _netLabels.Remove(netLabel),
            SchJunction junction => _junctions.Remove(junction),
            SchPowerObject power => _powerObjects.Remove(power),
            SchLabel label => _labels.Remove(label),
            SchParameter param => _parameters.Remove(param),
            SchLine line => _lines.Remove(line),
            SchRectangle rect => _rectangles.Remove(rect),
            SchPolygon polygon => _polygons.Remove(polygon),
            SchPolyline polyline => _polylines.Remove(polyline),
            SchArc arc => _arcs.Remove(arc),
            SchBezier bezier => _beziers.Remove(bezier),
            SchEllipse ellipse => _ellipses.Remove(ellipse),
            SchRoundedRectangle roundedRect => _roundedRectangles.Remove(roundedRect),
            SchPie pie => _pies.Remove(pie),
            SchTextFrame textFrame => _textFrames.Remove(textFrame),
            SchImage image => _images.Remove(image),
            SchSymbol symbol => _symbols.Remove(symbol),
            SchEllipticalArc ellipticalArc => _ellipticalArcs.Remove(ellipticalArc),
            SchNoErc noErc => _noErcs.Remove(noErc),
            SchBusEntry busEntry => _busEntries.Remove(busEntry),
            SchBus bus => _buses.Remove(bus),
            SchPort port => _ports.Remove(port),
            SchSheetSymbol sheetSymbol => _sheetSymbols.Remove(sheetSymbol),
            SchBlanket blanket => _blankets.Remove(blanket),
            SchParameterSet parameterSet => _parameterSets.Remove(parameterSet),
            SchComponent comp => _components.Remove(comp),
            SchTemplate template => _templates.Remove(template),
            SchNote note => _notes.Remove(note),
            SchHyperlink hyperlink => _hyperlinks.Remove(hyperlink),
            SchCompileMask compileMask => _compileMasks.Remove(compileMask),
            SchSignalHarness signalHarness => _signalHarnesses.Remove(signalHarness),
            SchSheetEntry sheetEntry => _sheetEntries.Remove(sheetEntry) | _sheetSymbols.Exists(s => s.RemoveEntry(sheetEntry)),
            SchHarnessConnector harnessConnector => RemoveConnector(harnessConnector),
            SchHarnessEntry harnessEntry => _harnessEntries.Remove(harnessEntry) | _harnessConnectors.Exists(c => c.Entries.Remove(harnessEntry)),
            SchHarnessType harnessType => RemoveTypeLabel(harnessType),
            _ => false,
        };
        if (removed)
        {
            foreach (var owned in OwnedOnSheet(primitive))
                RemovePrimitive(owned);
        }
        return removed;
    }

    /// <summary>Removes a port, with the parameters it owns (see <see cref="RemovePrimitive"/>).</summary>
    /// <returns><c>true</c> when the document held it.</returns>
    public bool RemovePort(SchPort port) => RemovePrimitive(port);

    /// <summary>
    /// Removes a sheet symbol, with its entries and labels (see <see cref="RemovePrimitive"/>). The sheet it refers to
    /// is left alone, and stays in the project.
    /// </summary>
    /// <returns><c>true</c> when the document held it.</returns>
    public bool RemoveSheetSymbol(SchSheetSymbol sheetSymbol) => RemovePrimitive(sheetSymbol);

    /// <summary>Removes a sheet entry from the sheet symbol that holds it (see <see cref="RemovePrimitive"/>).</summary>
    /// <returns><c>true</c> when one of the document's sheet symbols held it.</returns>
    public bool RemoveSheetEntry(SchSheetEntry sheetEntry) => RemovePrimitive(sheetEntry);

    /// <summary>Removes a harness connector, with its entries and type label (see <see cref="RemovePrimitive"/>).</summary>
    /// <returns><c>true</c> when the document held it.</returns>
    public bool RemoveHarnessConnector(SchHarnessConnector harnessConnector) => RemovePrimitive(harnessConnector);

    /// <summary>Removes a harness entry from the connector that holds it (see <see cref="RemovePrimitive"/>).</summary>
    /// <returns><c>true</c> when the document held it.</returns>
    public bool RemoveHarnessEntry(SchHarnessEntry harnessEntry) => RemovePrimitive(harnessEntry);

    /// <summary>Removes a signal harness (see <see cref="RemovePrimitive"/>).</summary>
    /// <returns><c>true</c> when the document held it.</returns>
    public bool RemoveSignalHarness(SchSignalHarness signalHarness) => RemovePrimitive(signalHarness);

    private bool RemoveConnector(SchHarnessConnector connector)
    {
        if (!_harnessConnectors.Remove(connector))
            return false;
        // A loaded connector's entries and type label are in the document's own lists too, and would be written to
        // the first connector if they were left there.
        _harnessEntries.RemoveAll(connector.Entries.Contains);
        if (connector.TypeLabel is { } label)
            _harnessTypes.Remove(label);
        return true;
    }

    private bool RemoveTypeLabel(SchHarnessType label)
    {
        var removed = _harnessTypes.Remove(label);
        foreach (var connector in _harnessConnectors.Where(c => ReferenceEquals(c.TypeLabel, label)))
        {
            connector.TypeLabel = null;
            removed = true;
        }
        return removed;
    }

    // The objects read onto the sheet with an owner that does not hold them itself (a port's parameters), by owner.
    private (List<SchOrderedRecord> Records, Dictionary<object, List<object>> Owned)? _ownedOnSheet;

    private IReadOnlyList<object> OwnedOnSheet(object owner)
    {
        if (ReadOrderedRecords is not { Count: > 0 } records)
            return [];
        if (_ownedOnSheet is not { } cache || !ReferenceEquals(cache.Records, records))
        {
            var byIndex = new Dictionary<int, object>();
            foreach (var record in records)
                if (record.RecordIndex >= 0)
                    byIndex[record.RecordIndex] = record.Model;
            var owned = new Dictionary<object, List<object>>(ReferenceEqualityComparer.Instance);
            foreach (var parameter in records.Where(r => r.Model is SchParameter))
            {
                var index = parameter.OrderedParams.Find(p => string.Equals(p.Key.TrimStart('|'), "OwnerIndex", StringComparison.OrdinalIgnoreCase)).Value;
                if (!int.TryParse(index, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var at)
                    || !byIndex.TryGetValue(at, out var model))
                    continue;
                if (!owned.TryGetValue(model, out var list))
                    owned[model] = list = [];
                list.Add(parameter.Model);
            }
            _ownedOnSheet = cache = (records, owned);
        }
        return cache.Owned.GetValueOrDefault(owner) ?? [];
    }

    /// <summary>
    /// Counts the modeled primitives the writer is responsible for: document-level primitives, components,
    /// container children (component children, sheet-symbol entries, parameter-set and blanket parameters)
    /// and preserved opaque records. Used to detect structural edits made after a document was loaded (see
    /// <see cref="LoadedPrimitiveCount"/>); including container children means adding or removing one trips
    /// the captured-order fast path and falls back to typed serialization so the edit is not dropped.
    /// </summary>
    internal int CountModeledPrimitives()
        => _components.Count + _wires.Count + _netLabels.Count + _junctions.Count + _powerObjects.Count
         + _labels.Count + _parameters.Count + _lines.Count + _rectangles.Count + _polygons.Count
         + _polylines.Count + _arcs.Count + _beziers.Count + _ellipses.Count + _roundedRectangles.Count
         + _pies.Count + _textFrames.Count + _images.Count + _symbols.Count + _ellipticalArcs.Count
         + _noErcs.Count + _busEntries.Count + _buses.Count + _ports.Count + _sheetSymbols.Count
         + _sheetEntries.Count + _blankets.Count + _parameterSets.Count + _templates.Count + _notes.Count
         + _hyperlinks.Count + _compileMasks.Count + _harnessConnectors.Count + _harnessEntries.Count
         + _harnessTypes.Count + _signalHarnesses.Count + OpaqueRecords.Count
         + _components.OfType<SchComponent>().Sum(c => c.CountChildPrimitives())
         + _components.Sum(c => c.Pins.OfType<SchPin>().Sum(p => p.OwnedParameters.Count))
         + _components.Sum(c => c.Implementations.OfType<SchImplementation>()
             .Sum(i => 1 + i.MapDefiners.Count + i.OwnedParameters.Count))
         + _sheetSymbols.Sum(s => s.Entries.Count)
         + _parameterSets.Sum(p => p.Parameters.Count)
         + _blankets.Sum(b => b.Parameters.Count)
         + _templates.Sum(t => t.OwnedPrimitives.Count);

    /// <inheritdoc />
    public async ValueTask SaveAsync(string path, OriginalCircuit.Eda.Models.SaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        await new SchDocWriter().WriteAsync(this, path, overwrite: true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask SaveAsync(Stream stream, OriginalCircuit.Eda.Models.SaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        await new SchDocWriter().WriteAsync(this, stream, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
